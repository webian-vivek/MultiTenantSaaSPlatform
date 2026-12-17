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

ASP.NET Core (.NET 10), EF Core 10, SQL Server, ASP.NET Core Identity with JWT, Redis, Docker. Free and open-source packages only.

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

It returns `Healthy`. In development the API applies the EF Core migrations on start, so the database is created for you.

### Sign up an organisation and log in

Every endpoint except `/health/live`, `/api/auth/signup` and `/api/auth/login` needs a token.
Sign-up creates the organisation (tenant) on the Free plan and makes you its Owner, in one database transaction.

```bash
curl -X POST http://localhost:5130/api/auth/signup -H "Content-Type: application/json" \
  -d '{"organisationName":"Acme Ltd","email":"owner@acme.test","password":"Owner_Passw0rd!"}'

TOKEN=$(curl -s -X POST http://localhost:5130/api/auth/login -H "Content-Type: application/json" \
  -d '{"email":"owner@acme.test","password":"Owner_Passw0rd!"}' | jq -r .accessToken)

curl http://localhost:5130/api/auth/me -H "Authorization: Bearer $TOKEN"
```

PowerShell:

```powershell
$api = "http://localhost:5130"
Invoke-RestMethod "$api/api/auth/signup" -Method Post -ContentType "application/json" `
  -Body '{"organisationName":"Acme Ltd","email":"owner@acme.test","password":"Owner_Passw0rd!"}'

$login = Invoke-RestMethod "$api/api/auth/login" -Method Post -ContentType "application/json" `
  -Body '{"email":"owner@acme.test","password":"Owner_Passw0rd!"}'
$auth = @{ Authorization = "Bearer $($login.accessToken)" }

Invoke-RestMethod "$api/api/auth/me" -Headers $auth
```

`/api/auth/me` shows your user id, email, `tenantId` and roles, all read from the token.

| Endpoint | Who | What it does |
|---|---|---|
| `POST /api/auth/signup` | anyone | Creates a tenant and its Owner. 409 if the organisation name or email is taken, 400 for a weak password. |
| `POST /api/auth/login` | anyone | Returns a JWT with `sub`, `email`, `tenant_id` and `role` claims. Five wrong passwords lock the account for 15 minutes. |
| `GET /api/auth/me` | logged in | Shows what the token says about you. |

The JWT signing key in `appsettings.Development.json` is for local use only. Anywhere else, set `Jwt__SigningKey`
as an environment variable or with `dotnet user-secrets`.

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
