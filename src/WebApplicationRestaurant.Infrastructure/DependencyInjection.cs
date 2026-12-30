using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using StackExchange.Redis;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Infrastructure.Data;
using WebApplicationRestaurant.Infrastructure.Identity;
using WebApplicationRestaurant.Infrastructure.Observability;
using WebApplicationRestaurant.Infrastructure.Seeding;

namespace WebApplicationRestaurant.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        bool isMigrationJob = false)
    {
        var migrationsConnection = configuration.GetConnectionString("MigrationsConnection");
        var connectionString = isMigrationJob && !string.IsNullOrWhiteSpace(migrationsConnection)
            ? migrationsConnection
            : configuration.GetConnectionString("DefaultConnection");

        services.AddDbContext<ApplicationContext>(options =>
        {
            options.UseNpgsql(connectionString, npgsql =>
                {
                    npgsql.MigrationsAssembly(typeof(ApplicationContext).Assembly.GetName().Name);
                    if (!isMigrationJob)
                    {
                        npgsql.EnableRetryOnFailure(
                            maxRetryCount: 3,
                            maxRetryDelay: TimeSpan.FromSeconds(5),
                            errorCodesToAdd: null);
                    }
                })
                .UseSnakeCaseNamingConvention();
        });

        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<ApplicationContext>());

        var dpBuilder = services.AddDataProtection()
            .SetApplicationName("WebApplicationRestaurant")
            .PersistKeysToDbContext<ApplicationContext>();

        var certPath = configuration["DataProtection:CertificatePath"];
        var certBase64 = configuration["DataProtection:CertificateBase64"];
        var certPassword = configuration["DataProtection:CertificatePassword"];
        var allowUnencrypted = configuration.GetValue("DataProtection:AllowUnencryptedKeys", false);

        if (!string.IsNullOrWhiteSpace(certPath))
        {
            var cert = X509CertificateLoader.LoadPkcs12FromFile(certPath, certPassword);
            dpBuilder.ProtectKeysWithCertificate(cert);
        }
        else if (!string.IsNullOrWhiteSpace(certBase64))
        {
            var certBytes = Convert.FromBase64String(certBase64);
            var cert = X509CertificateLoader.LoadPkcs12(certBytes, certPassword);
            dpBuilder.ProtectKeysWithCertificate(cert);
        }
        else if (!environment.IsDevelopment() && !allowUnencrypted)
        {
            throw new InvalidOperationException(
                "DataProtection certificate must be configured in non-development environments via DataProtection:CertificatePath or DataProtection:CertificateBase64.");
        }

        services.AddIdentity<User, IdentityRole>(options =>
        {
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireNonAlphanumeric = false;

            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);

            options.User.RequireUniqueEmail = true;
        })
        .AddEntityFrameworkStores<ApplicationContext>()
        .AddDefaultTokenProviders();

        var redisConnectionString = configuration.GetConnectionString("Redis");
        var useRedis = !string.IsNullOrWhiteSpace(redisConnectionString);
        var allowInMemoryFallback = configuration.GetValue("Cache:AllowInMemoryFallback", false);
        var cacheInstanceName = configuration["Cache:InstanceName"];
        if (string.IsNullOrWhiteSpace(cacheInstanceName))
        {
            cacheInstanceName = "WebRestaurant:";
        }

        if (!isMigrationJob && !useRedis && !environment.IsDevelopment() && !allowInMemoryFallback)
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Redis must be configured in non-development environments (or explicitly set Cache:AllowInMemoryFallback=true for single-replica deployments).");
        }

        if (useRedis)
        {
            var redisOptions = ConfigurationOptions.Parse(redisConnectionString!);
            redisOptions.AbortOnConnectFail = false;
            redisOptions.ConnectTimeout = 2000;
            redisOptions.SyncTimeout = 2000;
            redisOptions.AsyncTimeout = 2000;

            services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisOptions));
            services.AddStackExchangeRedisCache(_ => { });
            services.AddOptions<RedisCacheOptions>()
                .Configure<IConnectionMultiplexer>((options, multiplexer) =>
                {
                    options.ConnectionMultiplexerFactory = () => Task.FromResult(multiplexer);
                    options.InstanceName = cacheInstanceName;
                });
        }
        else
        {
            services.AddDistributedMemoryCache();
        }

        services.AddScoped<IUserManagementService, UserManagementService>();
        services.AddScoped<DatabaseInitializer>();

        var healthChecks = services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
            .AddDbContextCheck<ApplicationContext>("database", tags: ["ready"]);

        if (useRedis)
        {
            healthChecks.AddCheck<DistributedCacheHealthCheck>("redis", tags: ["ready"], timeout: TimeSpan.FromSeconds(3));
        }

        return services;
    }
}
