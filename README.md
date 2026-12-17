# MultiTenantSaaSPlatform

![ci](https://github.com/webian-vivek/MultiTenantSaaSPlatform/actions/workflows/ci.yml/badge.svg)

A backend for a simple team task tracker sold as SaaS. Organisations sign up, invite their users,
pick a plan and pay through Stripe in test mode. Each organisation (tenant) sees only its own projects and tasks.
The task tracker is deliberately basic: the real subject is multi-tenancy, security and subscriptions.

**Status: work in progress.** Built step by step, one pull request per step.

## Planned features

- Organisation sign-up that creates the tenant and its first Owner user in one database transaction.
- Tenant isolation with EF Core global query filters, so no API call can return another tenant's rows.
- Owner, Admin and Member roles, with policies such as `CanManageBilling` and `CanManageUsers`.
- User invites by email, sent through [DistributedNotificationService](https://github.com/webian-vivek/DistributedNotificationService).
- Free and Pro plans with user and project limits.
- Stripe Checkout and webhooks in test mode, and a daily job that downgrades expired subscriptions.
- Per-tenant usage counters in Redis, cached plan lookups and per-tenant rate limiting.
- Admin endpoints for the platform owner.

## Tech stack

ASP.NET Core (.NET 10), EF Core 10, SQL Server, Redis, Docker. Free and open-source packages only.

## Run it locally

You need the .NET 10 SDK and Docker.

```bash
docker compose up -d      # SQL Server on localhost:1435, Redis on localhost:6380
dotnet run --project src/SaaSPlatform.Api
```

Check the API is up:

```bash
curl http://localhost:5130/health/live
```

PowerShell:

```powershell
Invoke-RestMethod http://localhost:5130/health/live
```

It returns `Healthy`.

## Project layout

```
src/
  SaaSPlatform.Api/            ASP.NET Core Web API (controllers)
  SaaSPlatform.Core/           entities, interfaces and business rules (no framework dependencies)
  SaaSPlatform.Infrastructure/ EF Core, Redis, Stripe
tests/
  SaaSPlatform.UnitTests/        business rules, without a database
  SaaSPlatform.IntegrationTests/ the real API in memory, called over HTTP
```

Dependencies point inward: `Api` uses `Core` and `Infrastructure`, `Infrastructure` uses `Core`, and `Core` uses nothing.

## Tests

```bash
dotnet test
```
