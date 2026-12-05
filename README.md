# WebApplicationRestaurant

An ASP.NET Core 11 MVC web application for managing day-to-day restaurant operations: menu and recipe catalogs, staff schedules, table reservations, customer order taking, kitchen dish preparation workflows, and ingredient supply procurement.

The application UI and validation messages are localized in Ukrainian (`uk-UA`).

## Architecture

The solution (`WebApplicationRestaurant.slnx`) follows a layered Clean Architecture structure:

```text
WebRestaurant/
├── Directory.Build.props                    # Shared net11.0 & strict nullable settings
├── global.json                              # Native Microsoft.Testing.Platform runner config
├── CodeCoverage.xml                         # Coverage exclusions (Migrations, Razor, generated code)
├── WebApplicationRestaurant.slnx
├── Dockerfile                               # Multi-stage non-root container image
├── docker-compose.yml                       # Local stack: PostgreSQL 17 + Redis 7 + Web
├── docker-compose.telemetry.yml             # Optional standalone .NET Aspire Dashboard
├── .github/workflows/ci.yml                 # GitHub Actions CI (restore, build, test, TRX, coverage)
├── src/
│   ├── WebApplicationRestaurant.Domain/         # Entities, workflow enums, role/policy constants
│   ├── WebApplicationRestaurant.Application/    # Use-case services, DTOs, abstractions, telemetry
│   ├── WebApplicationRestaurant.Infrastructure/ # EF Core 11/PostgreSQL, migrations, Identity, seeding, OTel
│   └── WebApplicationRestaurant.Web/            # ASP.NET Core MVC host, middleware, Areas, Bootstrap 5 views
└── tests/
    ├── WebApplicationRestaurant.UnitTests/      # Domain & Application service unit tests (TUnit)
    └── WebApplicationRestaurant.IntegrationTests/ # WebApplicationFactory HTTP, RBAC, CSRF, IDOR tests (TUnit)
```

## Features by Role

- **IS Administrator (`adminIS` — `Areas/Administration`)**
  - Manage categories, dish/ingredient units (with soft-archive protection), dishes, and recipes with ingredient quantities
  - Manage ingredient inventory and close ingredient procurement orders (atomically replenishing stock)
  - Manage users (preserving distinct login/email, token-based admin password reset) and Identity roles
- **Restaurant Administrator (`adminRes` — `Areas/RestaurantAdministration`)**
  - Manage non-overlapping date-ranged menu plans and dish assignments
  - Manage waiter shift schedules and table assignments
  - Manage restaurant hall tables (`Places`) with protection against archiving tables with open orders or active bookings
- **Waiter (`waiter` — `Areas/Waiter`)**
  - View today's assigned tables on the home dashboard (supports multi-role accounts)
  - View hall tables and manage multi-slot table reservations with cancellation history (GiST non-overlapping 2-hour slots)
  - Take customer orders on any active table with active `MenuPlan` validation, user-scoped async session cart, and server-side price/total calculation
  - Track kitchen preparation progress, cancel unstarted (`Awaiting`) orders, and close completed orders (ownership-enforced)
- **Cook (`cooker` — `Areas/Cooker`)**
  - View dish tech cards (recipes) and advance ordered dish preparation statuses (`Awaiting` → `Accepted` → `Ready`) with state-machine validation, cook assignment enforcement, and atomic ingredient stock deduction on `Accepted`
  - Submit ingredient procurement orders via user-scoped async session cart

## Tech Stack

- **Framework:** ASP.NET Core 11 MVC (`net11.0`, C# 15, strict nullable reference types)
- **Data Access:** EF Core 11.0.0 + PostgreSQL (`Npgsql.EntityFrameworkCore.PostgreSQL` 11.0.0, `EFCore.NamingConventions` `snake_case`, `numeric` money/quantities, `date`/`timestamptz`, `xmin` optimistic concurrency, `UNIQUE`/`CHECK`/GiST constraints)
- **Security:** ASP.NET Core Identity (strong password policy + account lockout), `FallbackPolicy`, per-Area role policies, global `AutoValidateAntiforgeryTokenAttribute`, POST-only state mutations, security headers (`CSP`, `X-Frame-Options`, `X-Content-Type-Options`)
- **Frontend:** Razor Views, Bootstrap 5.3.3, jQuery 3.7.1, jQuery Validation 1.21.0 (`MapStaticAssets()`)
- **Caching & Session:** Optional Redis (`ConnectionStrings:Redis`) with automatic `DistributedMemoryCache` fallback
- **Observability & Ops:** OpenTelemetry (logs, traces, metrics, opt-in OTLP), PII-free `[LoggerMessage]` events, `/health/live` & `/health/ready` endpoints

## Getting Started

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- [PostgreSQL](https://www.postgresql.org/) 15+ (or Docker via `docker compose up`)
- [Docker](https://www.docker.com/) (optional, for local stack / Aspire Dashboard)

### 1. Configure Connection Strings

`src/WebApplicationRestaurant.Web/appsettings.Development.json` provides a default local PostgreSQL connection string. For non-development environments, supply credentials via User Secrets or environment variables:

```bash
export ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=dbrestaurant;Username=postgres;Password=<secret>"
# Optional Redis distributed session store:
export ConnectionStrings__Redis="localhost:6379"
```

### 2. Apply Migrations & Seed Data

```bash
# Via EF Core CLI
dotnet ef database update \
  --project src/WebApplicationRestaurant.Infrastructure/WebApplicationRestaurant.Infrastructure.csproj \
  --startup-project src/WebApplicationRestaurant.Web/WebApplicationRestaurant.Web.csproj

# Or as a one-shot init job (applies migrations + seeds reference data & roles)
dotnet run --project src/WebApplicationRestaurant.Web/WebApplicationRestaurant.Web.csproj -- --migrate
```

### 3. Build, Test & Run

```bash
dotnet build WebApplicationRestaurant.slnx
dotnet test --solution WebApplicationRestaurant.slnx
dotnet run --project src/WebApplicationRestaurant.Web/WebApplicationRestaurant.Web.csproj
```

Or launch the full containerized stack (PostgreSQL + Redis + Web on `http://localhost:8080`):

```bash
docker compose up --build
```

## Development Demo Accounts

Seeded **only in `Development`** (or when `Seeding:SeedDemoUsers=true`). For Production, set `BootstrapAdmin:UserName` and `BootstrapAdmin:Password` environment variables.

| Role | Username | Password |
| :--- | :--- | :--- |
| `adminIS` | `adminIS1` | `Admin123` |
| `adminRes` | `adminRes1` | `Admin123` |
| `waiter` | `waiter1` | `Waiter123` |
| `cooker` | `cooker1` | `Cooker123` |
