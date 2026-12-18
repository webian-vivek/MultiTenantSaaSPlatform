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

## How tenant isolation works

This is the core of the project. A user from one organisation can never read or change another organisation's data.

1. At login the API puts a signed `tenant_id` claim in the JWT. A client can't change it without breaking the signature.
2. `HttpContextTenantProvider` (an `ITenantProvider`) reads that claim on every request.
3. `Project` and `TaskItem` implement `ITenantEntity`, which has a `TenantId`.
4. In `AppDbContext`, a global query filter adds `WHERE TenantId = <current tenant>` to every query on those tables.
   Controllers never mention the tenant, so there is nothing to forget.
5. `SaveChanges` is overridden. It stamps the current tenant on every new row (replacing whatever the caller set),
   and refuses to move an existing row to another tenant or to save a row when there is no tenant.
6. With no tenant at all the filter matches nothing, so a missing tenant can never leak data.

Another tenant's project is answered with the same `404` as an id that doesn't exist, so it doesn't even confirm that the id exists.

**The proof:** [`TenantIsolationTests.cs`](tests/SaaSPlatform.IntegrationTests/TenantIsolationTests.cs). Tenant A and tenant B sign up,
A creates a project and a task, and B tries to read, list, change, delete and add to them. Every attempt must return 404.
Removing the query filters makes six of these tests fail.

**Where a global filter does not protect you:** raw SQL queries and `IgnoreQueryFilters()` skip it. Use those carefully and review them.
The only place this repo uses `IgnoreQueryFilters()` is in tests, to look at what was really stored.

### Try projects and tasks

Log in first (see above), then:

```bash
curl -X POST http://localhost:5130/api/projects -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"name":"Website","description":"New company site"}'

# use the "id" from the response
curl -X POST http://localhost:5130/api/projects/<projectId>/tasks -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"title":"Design homepage"}'

curl http://localhost:5130/api/projects -H "Authorization: Bearer $TOKEN"
```

PowerShell:

```powershell
$project = Invoke-RestMethod "$api/api/projects" -Method Post -Headers $auth -ContentType "application/json" `
  -Body '{"name":"Website","description":"New company site"}'

Invoke-RestMethod "$api/api/projects/$($project.id)/tasks" -Method Post -Headers $auth -ContentType "application/json" `
  -Body '{"title":"Design homepage"}'

Invoke-RestMethod "$api/api/projects" -Headers $auth
```

To see isolation yourself, sign up a second organisation, log in as it, and request the first one's project id. You get 404.

| Endpoint | What it does |
|---|---|
| `GET/POST /api/projects` | List or create projects in your tenant. |
| `GET/PUT/DELETE /api/projects/{id}` | Read, change or delete one project. Deleting also deletes its tasks. |
| `GET/POST /api/projects/{projectId}/tasks` | List or create tasks. `status` is `Todo`, `InProgress` or `Done`. |
| `GET/PUT/DELETE /api/projects/{projectId}/tasks/{id}` | Read, change or delete one task. |

## Roles, invitations and plan limits

### Roles and policies

| Role | Can do |
|---|---|
| Owner | Everything, including billing. Every tenant always has at least one. |
| Admin | Manage users and invitations (not Owners), and use projects and tasks. |
| Member | Use projects and tasks. |

Two authorization policies, defined once in `Program.cs` and named in `Policies.cs`:
`CanManageUsers` (Owner or Admin) guards `/api/users` and `/api/invitations`, and `CanManageBilling` (Owner only) guards the billing endpoints added with Stripe.
The rules about who may change whose role are plain functions in `RoleRules.cs`, unit tested without a database:
only an Owner can grant, take away or remove the Owner role, and the last Owner can't be demoted or removed.

A user's role is read from the token, so a role change shows at their next login. A removed user's token keeps working until it expires (60 minutes).

### Inviting people

An Owner or Admin invites someone by email. The email is sent by [DistributedNotificationService](https://github.com/webian-vivek/DistributedNotificationService)
(Project 1), with retries and an `Idempotency-Key`, so a retry after a timeout can't send it twice. The email holds a one-time code
that is valid for 7 days. Only its SHA-256 hash is stored, so reading the database doesn't reveal a usable code.
If the email can't be sent, the invitation is kept and the response says `"emailSent": false`.

By default `Notifications:Enabled` is `false`, and the email is written to the API's console log instead, so you can try this
without running Project 1. To use Project 1, set `Notifications__Enabled=true` and `Notifications__BaseUrl` to where it runs.

```bash
curl -X POST http://localhost:5130/api/invitations -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"email":"ravi@acme.test","role":"Member"}'

# the person copies the code from the email (or from the API log) and chooses a password
curl -X POST http://localhost:5130/api/auth/accept-invite -H "Content-Type: application/json" \
  -d '{"token":"<code from the email>","password":"Ravi_Passw0rd!"}'
```

PowerShell:

```powershell
Invoke-RestMethod "$api/api/invitations" -Method Post -Headers $auth -ContentType "application/json" `
  -Body '{"email":"ravi@acme.test","role":"Member"}'

Invoke-RestMethod "$api/api/auth/accept-invite" -Method Post -ContentType "application/json" `
  -Body '{"token":"<code from the email>","password":"Ravi_Passw0rd!"}'
```

Then Ravi logs in at `/api/auth/login` like anyone else and lands in your tenant with the role you chose.

| Endpoint | Who | What it does |
|---|---|---|
| `POST /api/invitations` | Owner, Admin | Invite by email. 409 if the email is registered or already invited, or the plan is full. |
| `GET /api/invitations` | Owner, Admin | Invitations not yet accepted (expired ones are marked). |
| `DELETE /api/invitations/{id}` | Owner, Admin | Cancel one. Its code stops working and its seat is freed. |
| `POST /api/auth/accept-invite` | anyone with a code | Creates the user. The same 400 for an unknown, expired or used code. |
| `GET /api/users` | Owner, Admin | The users of your tenant and their roles. |
| `PUT /api/users/{id}/role` | Owner, Admin | Change a role, within the rules above. |
| `DELETE /api/users/{id}` | Owner, Admin | Remove a user. |
| `GET /api/tenant` | any member | Your plan and how much of it you have used. |

### Plan limits

| | Users | Projects |
|---|---|---|
| Free | 3 | 5 |
| Pro | 25 | unlimited |

Pending invitations count as users, so you can't send more invitations than you have room for. Going over a limit returns `409` with a message.
The rules are in `PlanLimits.cs`. Moving to Pro through Stripe comes in the next steps. Two requests at the same moment could slip one item past a
limit, which is fine for a soft limit like this. A hard limit would need a database constraint or a lock.

### Two places where tenant isolation is not automatic

- **Users.** Login, sign-up and accepting an invitation must find a user before any tenant is known, so `AppUser` has no query filter.
  `TenantUserService` names the tenant in every query instead, and `UserAndInvitationIsolationTests` proves another tenant gets "not found".
- **Accepting an invitation.** The person has no login yet, so there is no current tenant and the filter would hide every invitation.
  `InvitationService.AcceptAsync` is the only `IgnoreQueryFilters()` in the application code. It looks the invitation up by the hash of its secret code,
  and the new user gets the tenant stored on that invitation.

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
