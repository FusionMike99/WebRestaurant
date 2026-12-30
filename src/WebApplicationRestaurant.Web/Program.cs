using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.WebEncoders;
using WebApplicationRestaurant.Application;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Infrastructure;
using WebApplicationRestaurant.Infrastructure.Data;
using WebApplicationRestaurant.Infrastructure.Observability;
using WebApplicationRestaurant.Infrastructure.Seeding;
using WebApplicationRestaurant.Web.Middleware;
using WebApplicationRestaurant.Web.Security;
using WebApplicationRestaurant.Web.Session;
using IPNetwork = System.Net.IPNetwork;

var builder = WebApplication.CreateBuilder(args);

var migrateOnly = args.Contains("--migrate", StringComparer.OrdinalIgnoreCase);
var seedOnly = args.Contains("--seed", StringComparer.OrdinalIgnoreCase);

builder.AddRestaurantObservability();

builder.Services.Configure<HostOptions>(options =>
{
    options.ShutdownTimeout = TimeSpan.FromSeconds(25);
});

builder.Services.Configure<ReservationOptions>(
    builder.Configuration.GetSection(ReservationOptions.SectionName));

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = Math.Max(1, builder.Configuration.GetValue("ForwardedHeaders:ForwardLimit", 1));

    var configuredNetworks = builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
    foreach (var rawNetwork in configuredNetworks)
    {
        if (string.IsNullOrWhiteSpace(rawNetwork))
        {
            continue;
        }

        if (!IPNetwork.TryParse(rawNetwork.Trim(), out var network))
        {
            throw new InvalidOperationException(
                $"Invalid CIDR value '{rawNetwork}' in ForwardedHeaders:KnownNetworks.");
        }

        options.KnownIPNetworks.Add(network);
    }

    var configuredProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
    foreach (var rawProxy in configuredProxies)
    {
        if (string.IsNullOrWhiteSpace(rawProxy))
        {
            continue;
        }

        if (!IPAddress.TryParse(rawProxy.Trim(), out var proxy))
        {
            throw new InvalidOperationException(
                $"Invalid IP address '{rawProxy}' in ForwardedHeaders:KnownProxies.");
        }

        options.KnownProxies.Add(proxy);
    }
});

builder.Services.Configure<FormOptions>(options =>
{
    options.ValueCountLimit = 4096;
});

builder.Services.Configure<SecurityStampValidatorOptions>(options =>
{
    options.ValidationInterval = TimeSpan.FromMinutes(1);
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, _) =>
    {
        var loggerFactory = context.HttpContext.RequestServices.GetService<ILoggerFactory>();
        loggerFactory?.CreateLogger("WebApplicationRestaurant.Web.RateLimiting").LoginRateLimited("in_memory");
        RestaurantTelemetry.AuthLogins.Add(1, new KeyValuePair<string, object?>("outcome", "rate_limited"));
        return ValueTask.CompletedTask;
    };

    options.AddPolicy("login", httpContext =>
    {
        var config = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var permitLimit = Math.Max(1, config.GetValue("RateLimiting:LoginPermitLimit", 15));
        var windowSeconds = Math.Max(1, config.GetValue("RateLimiting:LoginWindowSeconds", 60));

        return RateLimitPartition.GetSlidingWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromSeconds(windowSeconds),
                SegmentsPerWindow = 4,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

builder.Services.AddApplication(builder.Configuration["Restaurant:TimeZoneId"]);
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment, isMigrationJob: migrateOnly || seedOnly);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ISessionCartStore, SessionCartStore>();

builder.Services.Configure<WebEncoderOptions>(options =>
{
    options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.BasicLatin, UnicodeRanges.Cyrillic);
});

var cookieSecurePolicy = builder.Environment.IsDevelopment()
    ? CookieSecurePolicy.SameAsRequest
    : CookieSecurePolicy.Always;

builder.Services.AddAntiforgery(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = cookieSecurePolicy;
});

builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
});

builder.Services.Configure<CookieTempDataProviderOptions>(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = cookieSecurePolicy;
});

builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build())
    .AddPolicy(AppPolicies.AdminIS, policy => policy.RequireRole(AppRoles.AdminIS))
    .AddPolicy(AppPolicies.AdminRes, policy => policy.RequireRole(AppRoles.AdminRes))
    .AddPolicy(AppPolicies.Waiter, policy => policy.RequireRole(AppRoles.Waiter))
    .AddPolicy(AppPolicies.Cooker, policy => policy.RequireRole(AppRoles.Cooker));

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = cookieSecurePolicy;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.Events.OnValidatePrincipal = async context =>
    {
        await SecurityStampValidator.ValidatePrincipalAsync(context);
        if (context.Principal?.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var userId = context.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var db = context.HttpContext.RequestServices.GetRequiredService<ApplicationContext>();
        var isActive = !string.IsNullOrWhiteSpace(userId)
            && await db.Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => (bool?)u.IsActive)
                .FirstOrDefaultAsync(context.HttpContext.RequestAborted) == true;
        if (!isActive)
        {
            context.RejectPrincipal();
            var signInManager = context.HttpContext.RequestServices.GetRequiredService<SignInManager<User>>();
            await signInManager.SignOutAsync();
        }
    };
});

builder.Services.AddSession(options =>
{
    options.Cookie.Name = ".WebRestaurant.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = cookieSecurePolicy;
    options.IdleTimeout = TimeSpan.FromMinutes(30);
});

var app = builder.Build();

await using (var validationScope = app.Services.CreateAsyncScope())
{
    var db = validationScope.ServiceProvider.GetRequiredService<ApplicationContext>();
    if (string.IsNullOrWhiteSpace(db.Database.GetConnectionString()))
    {
        throw new InvalidOperationException(
            "Database connection string is not configured. Set ConnectionStrings:DefaultConnection (or ConnectionStrings:MigrationsConnection for --migrate).");
    }

    var startupLogger = validationScope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    if (!app.Environment.IsDevelopment() &&
        string.Equals(app.Configuration["AllowedHosts"], "*", StringComparison.Ordinal))
    {
        startupLogger.LogWarning("AllowedHosts is set to '*' in a non-development environment. Restrict AllowedHosts to expected hostnames.");
    }

    if (!app.Environment.IsDevelopment()
        && !app.Configuration.GetValue("HttpsRedirection:Enabled", true)
        && (app.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>()?.Length ?? 0) == 0
        && (app.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>()?.Length ?? 0) == 0)
    {
        startupLogger.LogWarning(
            "HttpsRedirection is disabled in a non-development environment while ForwardedHeaders KnownNetworks and KnownProxies are both empty. Configure trusted proxy CIDRs/IPs to avoid collapsing client IPs and breaking HSTS.");
    }

    if (!migrateOnly && !seedOnly && string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Redis")))
    {
        startupLogger.LogWarning(
            "ConnectionStrings:Redis is not configured; using in-process DistributedMemoryCache fallback (suitable only for local development or single-replica mode).");
    }
}

var runStartupSeeding = builder.Configuration.GetValue("Seeding:RunOnStartup", false);
var applyMigrationsOnStartup = builder.Configuration.GetValue("Seeding:ApplyMigrationsOnStartup", false);

if (migrateOnly || seedOnly || runStartupSeeding || applyMigrationsOnStartup)
{
    await using var scope = app.Services.CreateAsyncScope();
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        await initializer.InitializeAsync(applyMigrations: migrateOnly || applyMigrationsOnStartup);
    }
    catch (Exception ex)
    {
        logger.DatabaseSeedFailed(ex);
        throw;
    }

    if (migrateOnly || seedOnly)
    {
        return;
    }
}

app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

if (app.Configuration.GetValue("HttpsRedirection:Enabled", true))
{
    app.UseWhen(
        context => !context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase),
        branch => branch.UseHttpsRedirection());
}

var ukCulture = new CultureInfo("uk-UA");
ukCulture.NumberFormat.NumberDecimalSeparator = ".";
CultureInfo.DefaultThreadCurrentCulture = ukCulture;
CultureInfo.DefaultThreadCurrentUICulture = ukCulture;

app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(ukCulture),
    SupportedCultures = [ukCulture],
    SupportedUICultures = [ukCulture]
});

app.UseRouting();
app.UseMiddleware<RedisLoginRateLimitMiddleware>();
app.UseRateLimiter();

app.UseAuthentication();
app.UseMiddleware<TelemetryContextMiddleware>();
app.UseAuthorization();
app.UseSession();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live")
}).AllowAnonymous();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).AllowAnonymous();

app.MapStaticAssets();

app.MapControllerRoute(
        name: "areas",
        pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

await app.RunAsync();

public partial class Program;
