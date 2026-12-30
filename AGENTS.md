# AGENTS.md

Guidance for AI coding agents working in this repository.

## Project Overview

**WebApplicationRestaurant** is an ASP.NET Core 11 (`net11.0`, C# 15) MVC web application for restaurant operations management (UI text, `[Display]` attributes, and validation messages are in Ukrainian), organized as a multi-project Clean Architecture solution (`WebApplicationRestaurant.slnx`).

- **Lifecycle status**: Active development (pre-production — not yet deployed to production). Breaking schema changes and regenerating/squashing EF Core migrations (`InitialCreate`) are acceptable without backward-compatible production data migrations until the first production release.
- **Framework**: ASP.NET Core MVC 11, Entity Framework Core 11.0.1 (PostgreSQL via `Npgsql.EntityFrameworkCore.PostgreSQL` 11.0.0 + `EFCore.NamingConventions` 11.0.0), ASP.NET Core Identity
- **Observability**: OpenTelemetry (`OpenTelemetry.Extensions.Hosting` 1.21.0, `OpenTelemetry.Exporter.OpenTelemetryProtocol` 1.21.0, `OpenTelemetry.Instrumentation.AspNetCore`/`Http`/`Runtime` 1.21.0, `Npgsql.OpenTelemetry` 11.0.0) across logs, metrics, and traces
- **Language settings**: Shared in `Directory.Build.props` (`net11.0`, `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`, `<WarningsAsErrors>nullable;NU1902;NU1903</WarningsAsErrors>`, file-scoped namespaces, primary constructors, collection expressions `[...]`)
- **Client libraries**: Bootstrap 5.3.3, jQuery 3.7.1, jQuery Validation 1.21.0, jQuery Validation Unobtrusive 4.0.0 (managed via `src/WebApplicationRestaurant.Web/libman.json`, served via `MapStaticAssets()` / `.WithStaticAssets()`)

## Solution Structure

- `Directory.Build.props`: Shared target framework, solution version, and nullable settings across all projects.
- `Directory.Packages.props`: Central Package Management (CPM) for all NuGet dependencies.
- `global.json`: Configures `dotnet test` to run in native `Microsoft.Testing.Platform` (MTP) mode for TUnit.
- `CodeCoverage.xml`: Microsoft.Testing.Extensions.CodeCoverage exclusion rules (`Migrations/`, `*.cshtml`, `*.g.cs`, `*.generated.cs`, `[GeneratedCodeAttribute]`) used in CI via `--coverage-settings CodeCoverage.xml`.
- `src/WebApplicationRestaurant.Domain/`: Pure domain entities (`Category`, `Dish`, `DishUnit`, `Ingredient`, `IngredientUnit`, `RecipeItem`, `MenuPlan`, `Place`, `Reservation`, `Schedule`, `Order`, `OrderItem`, `OrderIngredients`, `OrderIngredientsItem`, `User`), workflow status enums (`DishPreparationStatus`, `CustomerOrderStatus`, `IngredientOrderStatus` including `Cancelled`) + transition rules (`DishPreparationStatusTransitions`), and role/policy constants (`AppRoles`, `AppPolicies`).
- `src/WebApplicationRestaurant.Application/`: Use-case services (`LookupService<T>`, `DishService`, `IngredientService`, `MenuPlanService`, `ScheduleService`, `TableReservationService`, `CartService`, `OrderService`, `KitchenService`, `IngredientOrderService`), DTOs with `DataAnnotations` validation, abstractions (`IApplicationDbContext`, `ISessionCartStore`, `IUserManagementService`), `Result`/`PagedResult`/`CollectionSyncHelper`/`QuantityValidation`/`ReservationOptions`, and PII-free OpenTelemetry definitions (`RestaurantTelemetry`, `LogEvents`).
- `src/WebApplicationRestaurant.Infrastructure/`: `ApplicationContext` (`IdentityDbContext<User>`) with modular `IEntityTypeConfiguration<T>` mappings (`Data/Configurations/`), PostgreSQL migrations (`Migrations/`), `UserManagementService` (with `IsActive` deactivation), idempotent `DatabaseInitializer`, `OpenTelemetryExtensions`, mandatory Redis distributed cache outside Development (`ConnectionStrings:Redis`), and HealthChecks (`AddDbContextCheck<ApplicationContext>`).
- `src/WebApplicationRestaurant.Web/`: ASP.NET Core MVC host, `Program.cs`, `SecurityHeadersMiddleware`, PII-free `TelemetryContextMiddleware`, `RedisLoginRateLimitMiddleware`, `SessionCartStore`, thin controllers across Root + 4 role-protected Areas (`Administration`, `RestaurantAdministration` including `OrdersController`, `Waiter` with shift handover, `Cooker`), and Bootstrap 5 Razor views.
- `tests/WebApplicationRestaurant.UnitTests/`: TUnit unit tests (on Microsoft.Testing.Platform) for Domain entities/state machines, Application services, `UserManagementService` (real Identity + SQLite), and Web helpers/middleware.
- `tests/WebApplicationRestaurant.IntegrationTests/`: TUnit integration tests using `WebApplicationFactory<Program>` verifying authentication, RBAC, CSRF protection, GET mutation rejection, security headers, health checks, IDOR prevention, PostgreSQL schema/GiST/`xmin` constraints, Redis rate limiting, and multi-role end-to-end workflows.
- `tests/WebApplicationRestaurant.PerformanceTests/`: TUnit performance and SQL plan tests executing real PostgreSQL `EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)` assertions on seeded hot queries, concurrent row-locking/deadlock tests, Redis atomic cart tests, and mixed HTTP load bursts.

## Build, Run & Test Commands

```bash
# Restore & build entire solution
dotnet build WebApplicationRestaurant.slnx

# Run all unit, integration & performance tests (native Microsoft.Testing.Platform)
dotnet test --solution WebApplicationRestaurant.slnx

# Apply EF Core migrations against PostgreSQL
dotnet ef database update \
  --project src/WebApplicationRestaurant.Infrastructure/WebApplicationRestaurant.Infrastructure.csproj \
  --startup-project src/WebApplicationRestaurant.Web/WebApplicationRestaurant.Web.csproj

# Run migration + seeding as a one-shot init command
dotnet run --project src/WebApplicationRestaurant.Web/WebApplicationRestaurant.Web.csproj -- --migrate

# Run the web app (HTTPS: https://localhost:5001, HTTP: http://localhost:5000)
dotnet run --project src/WebApplicationRestaurant.Web/WebApplicationRestaurant.Web.csproj

# Optional: full local stack (PostgreSQL + Redis + Web)
docker compose up --build

# Optional: standalone .NET Aspire Dashboard (UI: http://localhost:18888, OTLP gRPC: 4317)
docker compose -f docker-compose.telemetry.yml up -d
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317 dotnet run --project src/WebApplicationRestaurant.Web/WebApplicationRestaurant.Web.csproj
```

## Security & Architecture Conventions

- **Authorization**: `FallbackPolicy` requires an authenticated user globally (`[AllowAnonymous]` only on `Account/Login`, `Account/AccessDenied`, `Home/Privacy`, `Home/Error`, `/health/live`, `/health/ready`). All 4 Areas enforce role policies (`AppPolicies.AdminIS`, `AppPolicies.AdminRes`, `AppPolicies.Waiter`, `AppPolicies.Cooker`). Open orders can be handed over between active waiters (`Waiter/ChangingOrderStatuses/ReassignOrder`), and `adminRes` can view, reassign, close, and cancel customer orders (`RestaurantAdministration/Orders`). Deactivated users (`User.IsActive == false`) cannot log in and have existing cookies rejected immediately in `OnValidatePrincipal` via a non-tracking scalar projection.
- **CSRF & HTTP verbs**: Global `AutoValidateAntiforgeryTokenAttribute` is enabled. All state-changing actions (`Logout`, cart mutations, status transitions, order handover/closing/cancelling, reservation cancellation, user deactivation, deletes) are `[HttpPost]` only.
- **DTOs & Validation**: Controllers bind exclusively to dedicated DTOs/ViewModels (`SuppressImplicitRequiredAttributeForNonNullableReferenceTypes` is NOT disabled). Never bind EF entities directly in POST actions. `CreateOrderDto` and `CreateIngredientOrderDto` carry `IdempotencyKey` (`Guid?`) scoped per `(user_id, idempotency_key)` to prevent duplicate order submission on retries/double-clicks.
- **Database schema**: Monetary fields use `decimal` (`numeric(18,2)`), quantities/weights use `decimal` (`numeric(12,3)` validated via `QuantityValidation`), calendar dates use `DateOnly` (`date`), timestamps use `DateTimeOffset` (`timestamp with time zone`). Workflow statuses are stored as integer-backed C# enums (`CustomerOrderStatus` includes `Open`, `Closed`, `Cancelled`; `IngredientOrderStatus` includes `Open`, `Closed`, `Cancelled`; guarded by PostgreSQL `CHECK` constraints). Optimistic concurrency uses PostgreSQL `xmin` (`IsRowVersion()`) on `Category`, `DishUnit`, `IngredientUnit`, `Schedule`, `Dish`, `MenuPlan`, `Place`, `Reservation`, `Order`, `OrderItem`, `OrderIngredients`, and `Ingredient`, with `Version` (and `ConcurrencyStamp` on `User` / role edits) round-tripped via hidden fields on Edit forms. `menu_plans` enforces non-overlapping dates via `ex_menu_plans_no_overlap`; `reservations` enforces non-overlapping half-open `[reserve_time, reserve_blocked_until)` intervals (slot duration + configurable cleaning buffer via `Restaurant:ReservationDurationMinutes` / `Restaurant:ReservationBufferMinutes`, default `120` + `15` min) via `ex_reservations_no_overlap`, backed by `btree_gist` and a partial covering index `ix_reservations_active_place_end_time`. Catalog unique indexes are partial (`WHERE is_archived = false`) on maintained `normalized_name` columns across all 5 lookup/catalog tables. `DataProtectionKeys` are persisted in PostgreSQL (`IDataProtectionKeyContext`) and encrypted with a certificate (`DataProtection:CertificatePath` or `DataProtection:CertificateBase64` + `DataProtection:CertificatePassword`); non-development startup fails fast unless a certificate is configured (or `DataProtection:AllowUnencryptedKeys=true` is explicitly set).
- **Kubernetes & Resilience**: `appsettings.json` disables startup seeding (`Seeding:RunOnStartup=false`) — run migrations/seeding as a dedicated pre-upgrade K8s `Job` (`--migrate`, optionally using `ConnectionStrings:MigrationsConnection` without retry policies) protected by a PostgreSQL advisory lock with `SET lock_timeout = '30s'`. `ForwardedHeaders` fails fast on invalid CIDRs/IPs and trusts only explicitly configured `KnownNetworks`/`KnownProxies`. `ShutdownTimeout` (25s), `Npgsql.EnableRetryOnFailure`, `ExecutionStrategy`-wrapped transactions (`ChangeTracker.Clear()` on retry/catch, canonical sorted row-level `FOR UPDATE` locking via `LockOrderRowAsync`/`LockIngredientOrderRowAsync`/`LockIngredientsAsync`/`LockRoleRowAsync`), endpoint-metadata-matched Redis Sliding Window Log login rate limiting (running ahead of the in-memory `SlidingWindowRateLimiter`), and `IRestaurantClock` (`Restaurant:TimeZoneId`, default `Europe/Kyiv`) are configured for multi-replica Kubernetes deployments.
- **Caching & Session carts**: `ConnectionStrings:Redis` is **mandatory** outside `Development` (except during `--migrate`/`--seed` jobs or when `Cache:AllowInMemoryFallback=true` is explicitly set for single-replica setups). `SessionCartStore` uses atomic Redis Hash Lua scripts with 30-min sliding TTL (keyed by `Cache:InstanceName`, default `"WebRestaurant:"`) and falls back to `ISession` only when Redis is disabled/unavailable. Session state is cleared and the `.WebRestaurant.Session` cookie is deleted on `Login` and `Logout`.
- **Observability & PII**: Prefer source-generated `[LoggerMessage]` methods in `Application/Observability/LogEvents.cs` and `RestaurantTelemetry`. Never log passwords, emails, usernames, tokens, or PII — log `UserId` only.
- **Seeding**: `DatabaseInitializer` seeds Ukrainian lookup data and roles idempotently. Demo accounts (`adminIS1`/`Admin123`, `adminRes1`/`Admin123`, `waiter1`/`Waiter123`, `cooker1`/`Cooker123`) are seeded ONLY in `Development` (or when `Seeding:SeedDemoUsers=true`). Production supports one-time bootstrap admin via `BootstrapAdmin:UserName` / `BootstrapAdmin:Password` environment variables (skipped if any `adminIS` account already exists).

## Git Workflow

This repository uses a `develop`-first promotion flow across four long-lived branches (`develop`, `test`, `staging`, `main`):

1. **Feature branches**: Always branch new work from `develop` using `feature/<short-kebab-name>`, and open pull requests targeting **`develop`** — never open feature PRs directly against `main`.
2. **Environment promotion**: After merging into `develop`, promote `develop` through environment branches via PRs (`develop` → `test`, `develop` → `staging`, `develop` → `main`).
