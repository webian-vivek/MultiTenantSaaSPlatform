# MultiTenantSaaSPlatform

![ci](https://github.com/webian-vivek/MultiTenantSaaSPlatform/actions/workflows/ci.yml/badge.svg)

A backend for a simple team task tracker sold as SaaS. Organisations sign up, invite their users,
pick a plan and pay through Razorpay in test mode. Each organisation (tenant) sees only its own projects and tasks.
The task tracker is deliberately basic: the real subject is multi-tenancy, security and subscriptions.

The project was built in eight steps, one pull request each, and every step comes with unit and integration tests.

## Features

- Organisation sign-up that creates the tenant and its first Owner user in one database transaction.
- Tenant isolation with EF Core global query filters, so no API call can return another tenant's rows.
- Owner, Admin and Member roles, with policies such as `CanManageBilling` and `CanManageUsers`.
- User invites by email, sent through [DistributedNotificationService](https://github.com/webian-vivek/DistributedNotificationService).
- Free and Pro plans with user and project limits.
- Razorpay subscriptions and webhooks in test mode, and a daily job that downgrades expired subscriptions.
- Per-tenant usage counters in Redis, cached plan lookups and per-tenant rate limiting.
- Admin endpoints for the platform owner.
- Structured logs with a correlation id, and `/health/live` and `/health/ready` checks.

## Tech stack

ASP.NET Core (.NET 10), EF Core 10, SQL Server, ASP.NET Core Identity with JWT, Razorpay (test mode), Redis, Docker. Free and open-source packages only.

## Architecture

```mermaid
flowchart LR
    user["Tenant user"] -->|"JWT with tenant_id claim"| api["SaaSPlatform.Api"]
    subgraph pipeline["Request pipeline"]
        direction TB
        corr["Correlation id"] --> auth["JWT auth + role policies"] --> rl["Per-tenant rate limit"]
    end
    api --- pipeline
    api -->|"EF Core, global query filter<br/>WHERE TenantId = current"| sql[("SQL Server")]
    api <-->|"usage counters,<br/>cached plan lookups"| redis[("Redis")]
    api -->|"create subscription"| rzp["Razorpay (test mode)"]
    rzp -->|"signed webhook"| api
    api -->|"invite emails"| notif["DistributedNotificationService"]
    jobs["Hangfire daily job"] -->|"downgrade expired Pro tenants"| sql
```

## Run it locally

You need the .NET 10 SDK and Docker.

```bash
docker compose up -d      # SQL Server on localhost:1435, Redis on localhost:6380
dotnet run --project src/SaaSPlatform.Api
```

Or run the API in Docker too (it then listens on http://localhost:8081 instead of 5130):

```bash
docker compose --profile api up -d --build
```

The Docker setup is meant for a local demo: it runs as `Development`, applies the migrations on start and uses a local-only JWT key. A real deployment would run the migrations as a separate step and set its own `Jwt__SigningKey`.

Check the API is up:

```bash
curl http://localhost:5130/health/live
```

PowerShell:

```powershell
Invoke-RestMethod http://localhost:5130/health/live
```

It returns `Healthy`. In development the API applies the EF Core migrations on start, so the database is created for you.

### Demo data (development only)

When the API runs as `Development` (which is the default for `dotnet run` and for the Docker setup), it creates sample data on start, so you can try everything without signing up first.
It is safe to restart: anything that exists is left alone, and a deleted demo user comes back.

| Email | Password | What it is |
|---|---|---|
| `owner@demo.test` | `Demo_Passw0rd!` | Owner of "Demo Organisation" (Free plan, 2 sample projects with tasks) |
| `admin@demo.test` | `Demo_Passw0rd!` | Admin in the same organisation |
| `member@demo.test` | `Demo_Passw0rd!` | Member in the same organisation |
| `owner@globex.test` | `Demo_Passw0rd!` | Owner of a second organisation, "Globex Demo", to try tenant isolation |
| `platform@demo.test` | `Demo_Passw0rd!` | The platform admin for the `/api/admin` endpoints |

It never runs in production: it needs the `Development` environment **and** `DemoData:Enabled=true` (set only in `appsettings.Development.json`). The passwords are public, so never use this setup anywhere that is reachable from the internet.
Set `DemoData:Enabled` to `false` to turn it off.

### Sign up an organisation and log in

Every endpoint needs a token except the health checks, `/api/auth/signup`, `/api/auth/login`, `/api/auth/accept-invite` and the Razorpay webhook.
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
The application code uses `IgnoreQueryFilters()` in only two places, both explained under "Places where tenant isolation is not automatic" below. The tests also use it, to look at what was really stored.

```mermaid
sequenceDiagram
    participant B as Tenant B user
    participant A as API
    participant T as ITenantProvider
    participant E as AppDbContext
    participant D as SQL Server
    B->>A: GET /api/projects/{id of tenant A's project}
    A->>T: read tenant_id from the signed JWT
    T-->>E: current tenant = B
    E->>D: SELECT ... WHERE Id = @id AND TenantId = B
    D-->>E: no rows
    A-->>B: 404 Not Found, same as an id that does not exist
```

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
`CanManageUsers` (Owner or Admin) guards `/api/users` and `/api/invitations`, and `CanManageBilling` (Owner only) guards the billing endpoints.
The rules about who may change whose role are plain functions in `RoleRules.cs`, unit tested without a database:
only an Owner can grant, take away or remove the Owner role, and the last Owner can't be demoted or removed.

A user's role is read from the token, so a role change shows at their next login. A removed user's token keeps working until it expires (60 minutes).

### Inviting people

An Owner or Admin invites someone by email. The email is sent by [DistributedNotificationService](https://github.com/webian-vivek/DistributedNotificationService),
with retries and an `Idempotency-Key`, so a retry after a timeout can't send it twice. The email holds a one-time code
that is valid for 7 days. Only its SHA-256 hash is stored, so reading the database doesn't reveal a usable code.
If the email can't be sent, the invitation is kept and the response says `"emailSent": false`.

By default `Notifications:Enabled` is `false`, and the email is written to the API's console log instead, so you can try this
without running DistributedNotificationService. To send real emails, set `Notifications__Enabled=true` and `Notifications__BaseUrl` to where that service runs.

```bash
curl -X POST http://localhost:5130/api/invitations -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"email":"ravi@acme.test","role":"Member"}'

# the invited person copies the code from the email (or from the API log) and chooses a password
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
The rules are in `PlanLimits.cs`. Two requests at the same moment could slip one item past a
limit, which is fine for a soft limit like this. A hard limit would need a database constraint or a lock.

## Billing with Razorpay (test mode)

The Owner upgrades from Free to Pro by paying for a monthly subscription on Razorpay's hosted page. Test mode is free, and no real money moves.

**How it works**

1. `POST /api/billing/checkout` (Owner only) creates a subscription at Razorpay for the Pro plan and returns a `paymentUrl`.
   The subscription id is saved on the tenant, but **the plan does not change yet**: the customer may close the page without paying.
2. The Owner pays on that page.
3. Razorpay calls `POST /api/billing/webhook`. The call has no login, so the proof it is really Razorpay is its signature:
   an HMAC-SHA256 of the raw body made with the webhook secret, sent in `X-Razorpay-Signature`. It is compared in constant time. A bad or missing signature gets 400.
4. The event is matched to a tenant by **subscription id**, never by anything inside the message that a client could influence.
5. The tenant's plan changes, and the event id is saved, in one transaction.

| Event | What happens |
|---|---|
| `subscription.charged`, `subscription.activated` | Pro, paid until the end of the billing period (`current_end`). Every renewal moves that date forward. |
| `subscription.halted` | Razorpay gave up retrying a failed payment: back to Free. The subscription is kept, so a later successful charge restores Pro. |
| `subscription.cancelled`, `subscription.completed` | Back to Free, and the subscription is unlinked so the tenant can subscribe again. |
| anything else (for example `subscription.pending`, a failed attempt that will be retried) | Recorded and ignored. |

**Why it is safe to receive the same event twice.** Razorpay can send an event more than once, and its `X-Razorpay-Event-Id` is the same each time.
The ids of handled events are stored in `ProcessedWebhookEvents`. A repeated id is answered with 200 and skipped. If two copies arrive at the very same moment,
the primary key on the id lets only one save, and the other's changes are rolled back. `BillingTests.The_same_event_sent_twice_is_applied_once` replays an old "charged" event after a "halted" one and checks the tenant stays on Free.
Razorpay's signature has no timestamp, so this event id is also what stops an old captured message from being replayed.

**Downgrading does not delete anything.** Existing users and projects stay. The tenant just can't add more until it is under the Free limits.

```mermaid
sequenceDiagram
    participant O as Owner
    participant A as API
    participant R as Razorpay
    participant D as SQL Server
    O->>A: POST /api/billing/checkout
    A->>R: create Pro subscription
    A->>D: save subscription id (plan still Free)
    A-->>O: paymentUrl
    O->>R: pay on hosted page
    R->>A: POST /api/billing/webhook + X-Razorpay-Signature
    A->>A: verify HMAC-SHA256 signature
    alt event id already processed
        A-->>R: 200, skipped
    else new event
        A->>D: change plan + save event id, one transaction
        A-->>R: 200
    end
```

### Set it up

1. Sign up at [razorpay.com](https://razorpay.com) and switch the dashboard to **Test Mode**.
2. Generate a test **API key**. You get a Key Id (starts `rzp_test_`) and a Key Secret.
3. Under **Subscriptions → Plans**, create a monthly plan called "Pro" with the price you like. Copy its plan id (starts `plan_`). The price lives in Razorpay, not in the code.
4. Keep the secrets out of the repository. PowerShell:

```powershell
cd src\SaaSPlatform.Api
dotnet user-secrets set "Razorpay:KeyId" "rzp_test_..."
dotnet user-secrets set "Razorpay:KeySecret" "..."
dotnet user-secrets set "Razorpay:ProPlanId" "plan_..."
dotnet user-secrets set "Razorpay:WebhookSecret" "pick-any-long-random-string"
```

bash:

```bash
export Razorpay__KeyId=rzp_test_... Razorpay__KeySecret=... Razorpay__ProPlanId=plan_... Razorpay__WebhookSecret=pick-any-long-random-string
```

5. Under **Webhooks**, add `https://<public-url>/api/billing/webhook`, use the same webhook secret, and tick `subscription.activated`, `subscription.charged`,
   `subscription.halted`, `subscription.cancelled` and `subscription.completed`. Razorpay can't reach `localhost`, so use a free tunnel such as zrok, ngrok or cloudflared.
   No tunnel? Use the simulated webhook below.

### Try the upgrade

```bash
curl -X POST http://localhost:5130/api/billing/checkout -H "Authorization: Bearer $TOKEN"
# open the paymentUrl in a browser and pay with one of Razorpay's test payment methods
curl http://localhost:5130/api/billing -H "Authorization: Bearer $TOKEN"     # plan, planExpiresAt
curl http://localhost:5130/api/tenant -H "Authorization: Bearer $TOKEN"      # limits are now Pro's
```

PowerShell:

```powershell
$checkout = Invoke-RestMethod "$api/api/billing/checkout" -Method Post -Headers $auth
$checkout.paymentUrl            # open this in a browser and pay with a Razorpay test payment method
Invoke-RestMethod "$api/api/billing" -Headers $auth
Invoke-RestMethod "$api/api/tenant" -Headers $auth
```

### Simulate the webhook without a tunnel

This is what the integration tests do: build the message, sign it with the webhook secret and post it. Use the `subscriptionId` from the checkout response.

```powershell
$secret = "pick-any-long-random-string"   # your Razorpay:WebhookSecret
$body = '{"event":"subscription.charged","payload":{"subscription":{"entity":{"id":"' + $checkout.subscriptionId + '","current_end":1893456000}}}}'
$hmac = [System.Security.Cryptography.HMACSHA256]::new([Text.Encoding]::UTF8.GetBytes($secret))
$signature = -join ($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes($body)) | ForEach-Object { $_.ToString("x2") })
Invoke-RestMethod "$api/api/billing/webhook" -Method Post -ContentType "application/json" -Body $body `
  -Headers @{ "X-Razorpay-Signature" = $signature; "X-Razorpay-Event-Id" = "evt_manual_1" }
```

```bash
SECRET=pick-any-long-random-string
BODY='{"event":"subscription.charged","payload":{"subscription":{"entity":{"id":"sub_...","current_end":1893456000}}}}'
SIGNATURE=$(printf '%s' "$BODY" | openssl dgst -sha256 -hmac "$SECRET" | awk '{print $NF}')
curl -X POST http://localhost:5130/api/billing/webhook -H "Content-Type: application/json" \
  -H "X-Razorpay-Signature: $SIGNATURE" -H "X-Razorpay-Event-Id: evt_manual_1" -d "$BODY"
```

Send it again with the same `X-Razorpay-Event-Id`: the answer is still 200, and nothing changes.

| Endpoint | Who | What it does |
|---|---|---|
| `POST /api/billing/checkout` | Owner | Starts an upgrade. 409 if already Pro, 502 if Razorpay can't be reached, 503 if billing isn't configured. |
| `GET /api/billing` | Owner | Plan, and until when Pro is paid for. |
| `POST /api/billing/webhook` | Razorpay (signed) | Applies payment events. |

### Places where tenant isolation is not automatic

- **Users.** Login, sign-up and accepting an invitation must find a user before any tenant is known, so `AppUser` has no query filter.
  `TenantUserService` names the tenant in every query instead, and `UserAndInvitationIsolationTests` proves another tenant gets "not found".
- **Accepting an invitation.** The person has no login yet, so there is no current tenant and the filter would hide every invitation.
  `InvitationService.AcceptAsync` uses `IgnoreQueryFilters()` (the other place is `AdminService`). It looks the invitation up by the hash of its secret code,
  and the new user gets the tenant stored on that invitation.
- **Admin reads.** `AdminService` reads every tenant on purpose and is only reachable with the `PlatformAdmin` policy.
- **Usage counts.** `TenantDailyUsage` is written by the hourly job, which has no tenant, so it has no query filter. `UsageService.GetRecentAsync` names the tenant
  in its query, and `UsageTests` checks that tenants are counted separately.

## Background jobs, usage and the plan cache

### Daily expiry job (Hangfire)

A paid plan normally renews through the Razorpay webhook. If the webhook never arrives (a missed event, a card that kept failing),
a tenant would stay on Pro forever. Hangfire runs `ExpireSubscriptionsJob` every day at 02:00 UTC as a safety net:
a Pro tenant whose paid-until date passed **more than 2 days ago** goes back to Free. The 2 days are a grace period, because Razorpay
can be a little late with a renewal. The subscription id is kept, so a late "charged" webhook still brings Pro back.

The email to the Owner is a separate Hangfire job (`ExpiryEmailJob`). If DistributedNotificationService is down, Hangfire retries only
the email, and the downgrade is already saved. The email carries the same idempotency key on every retry, so nobody gets it twice.

`FlushUsageJob` runs every hour (see below). Hangfire keeps its jobs and schedules in SQL Server. There is no Hangfire dashboard on purpose,
because it would need its own login. Set `Hangfire:Enabled` to `false` to run without Hangfire (the tests do this).

### Usage counters (Redis)

Every authenticated API call adds 1 to a counter for the caller's tenant and day (`HINCRBY` on the hash `usage:yyyy-MM-dd`, which is atomic, so many API
instances can count at the same time). Counting never breaks a request: if Redis is down, a warning is logged and the call goes on.
Once an hour the counters are copied into the `TenantDailyUsage` table. The job writes absolute totals and never lowers a saved number,
so running it twice, or Redis losing its data, can't make the history wrong. Without a Redis connection string an in-memory counter is used.

`GET /api/usage?days=7` (Owner or Admin, 1 to 90 days) returns the tenant's calls per day, newest first, with 0 for quiet days.

### Cached plan lookups

A tenant's plan is read on almost every request and rarely changes, so `TenantPlanCache` caches it with HybridCache:
a copy in memory (1 minute) and, with Redis, a shared copy (10 minutes). The billing webhook and the expiry job clear the entry when the plan changes.
If the cache fails, the plan is read from SQL Server. One limit to know about: clearing the cache on one API instance can't clear the in-memory copies
on the other instances, so with several instances a plan change can take up to 1 minute to reach all of them.

### Try it

```bash
TOKEN=...   # the accessToken from login
curl -H "Authorization: Bearer $TOKEN" "http://localhost:5130/api/usage?days=7"
```

PowerShell:

```powershell
Invoke-RestMethod "http://localhost:5130/api/usage?days=7" -Headers @{ Authorization = "Bearer $token" }
```

To see the jobs, run the API with SQL Server up and open the `Hangfire.Job` and `Hangfire.Set` tables (the schedules are in `Hangfire.Set` under
`recurring-jobs`). To count calls in Redis: `docker compose exec redis redis-cli HGETALL usage:2026-12-18` (use today's date).

## Platform admin and rate limiting

### Admin endpoints (for the platform owner)

These are for whoever runs the platform, not for a tenant's Owner. A user is a platform admin when their email is in `Platform:AdminEmails`.
At login the token then gets a `platform_admin` claim, and the `PlatformAdmin` policy checks it. A tenant's Owner has no access.

```bash
export Platform__AdminEmails__0=you@example.com   # then sign up with that email and log in
```

PowerShell: `$env:Platform__AdminEmails__0 = "you@example.com"`

Sign up with the admin email yourself before the API is public. There is no email confirmation, so anyone who registered it first would get the claim.

| Endpoint | What it returns |
|---|---|
| `GET /api/admin/tenants?skip=0&take=50` | Every tenant: plan, paid-until date, users, projects, and calls in the last 7 days (as saved by the hourly job). `take` is 1 to 200. |
| `GET /api/admin/tenants/{id}` | One tenant, plus its usage for the last 7 days. |
| `GET /api/admin/billing-events?take=50` | The latest Razorpay webhook events handled, newest first. They have no tenant column, so they are not per tenant. |

```powershell
Invoke-RestMethod "http://localhost:5130/api/admin/tenants" -Headers @{ Authorization = "Bearer $token" }
```

`AdminService` is the one place that reads across tenants. Its project count switches the query filter off with `IgnoreQueryFilters()`, limited to the ids on the page.
Other tenants' Owners get 403, which `AdminTests` checks.

### Rate limiting

ASP.NET Core's built-in rate limiter allows a number of calls per minute per tenant, so all users of a tenant share one limit and a noisy tenant can't slow the others.
The limit depends on the plan (from the cached plan lookup): Free 60, Pro 600. Calls without a token (sign-up, login) are limited per IP address, 30 a minute, which slows down password guessing.
`/health/*` and the Razorpay webhook are never limited. A refused call gets `429` and a `Retry-After` header. Change the numbers under `RateLimiting` in `appsettings.json`.

Two limits to know about: the counters live in each API instance's memory, so with 3 instances a tenant can make up to 3 times the limit.
(A shared counter in Redis would fix that.) And behind a load balancer the IP address would be the balancer's, so forwarded headers would have to be switched on first.

## Logging and health checks

**Logs** are written by Serilog. Every request gets a correlation id: the caller's `X-Correlation-Id` if it is short and safe (letters, digits, `-`, `_`, up to 64 characters),
otherwise a new one. It is sent back in the response header, written on every log line of that request, and added to error responses as `correlationId`.
Once the caller is logged in, the lines also carry `TenantId` and `UserId`, so you can filter the logs of one tenant. The request line has the method, path (never the query string), status and time taken.
Log levels and the output format are in the `Serilog` section of `appsettings.json`. The properties are structured, so switching the console to JSON is a one-line change in that section.

```powershell
Invoke-WebRequest http://localhost:5130/health/live -Headers @{ "X-Correlation-Id" = "my-test-1" } | Select-Object -ExpandProperty Headers
```

**Health checks** (no token needed):

| Endpoint | Meaning |
|---|---|
| `GET /health/live` | The process is running. It checks nothing else, so a database outage never makes an orchestrator restart a healthy process. |
| `GET /health/ready` | Can the API do its work? SQL Server must be reachable (otherwise 503). Redis is checked too when it is configured, but the API still works without it, so a Redis failure only shows as `Degraded` and the API stays ready. |

The ready answer lists each check and its status. It never includes an exception message, so it can't leak connection details.

## Multi-tenancy: three ways to do it

This project uses the first one. The others are real options, and the choice is the main design decision in a SaaS backend.

| | Shared database, `TenantId` column (this project) | One schema per tenant | One database per tenant |
|---|---|---|---|
| Isolation | By code: every query must be filtered. One missed filter leaks data. | By the database: a tenant's tables are separate. A wrong query still can't read another schema without naming it. | Strongest: separate files, separate permissions and backups. |
| Cost per tenant | Lowest. A new tenant is one row. | Medium. A new tenant needs new tables. | Highest. A new tenant needs a new database. |
| Onboarding | Instant. | Needs a script that creates the schema. | Needs a script that creates and migrates a database. |
| Schema changes | One migration for everyone. | Run the migration once per schema. | Run the migration once per database. |
| Cross-tenant reports | Easy (this is what the admin endpoints do). | Possible, but needs a query over many schemas. | Hard. |
| Noisy neighbour | A busy tenant slows the others, so rate limits matter. | Same server, same problem. | Can be moved to its own server. |
| Backup or delete one tenant | Needs queries. | Easier. | Easy: back up or drop the database. |
| Good fit | Many small tenants, such as a team task tracker. | A few hundred tenants with some compliance needs. | Few, large tenants, or strict rules about where data lives. |

Why shared: this product has many small tenants on a Free plan, so the cost and onboarding of the other two would not make sense.
The risk of the shared model is a forgotten filter, so the app makes it hard to forget: global query filters, the tenant stamped in `SaveChanges`, a fallback policy that needs login,
and tests that try to read another tenant's data through the tenant-owned endpoints (verified by temporarily removing the filters and seeing those tests fail).

## Key decisions

- **Tenant comes from the signed token, never from the request.** A client can't name another tenant, because the `tenant_id` claim can't be changed without breaking the signature.
- **Roles are checked in one place** (`RoleRules`, plain functions with unit tests), so the rules are easy to read and the last Owner can never be removed.
- **Invitation codes are stored hashed.** A leaked database does not leak working invitations.
- **Razorpay webhooks are verified and idempotent.** The signature is checked on the raw body in constant time, and each event id is stored in the same transaction as its effect, so a repeated event does nothing.
- **A paid plan is never trusted forever.** The webhook sets "paid until", and a daily job is the safety net if a webhook is missed. A 2-day grace period avoids downgrading someone because Razorpay was late.
- **Caches and counters may fail without breaking requests.** Redis down means a warning in the log, plans read from SQL Server and counting paused. Billing and isolation never depend on Redis.
- **Limits per plan, in one table** (`PlanLimits`), used by sign-up checks, invitations, rate limiting and the API, so a limit is changed in one line.
- **Simple, readable code.** Controllers call small services. There is no mediator, no generic repository and no AutoMapper, because for this size they would hide the logic instead of helping.
- **Free and open-source packages only.** Hangfire (core), Serilog, StackExchange.Redis, Polly and the EF Core SQL Server provider.

## What I would do next

- **Run the rate limiter and the plan cache on Redis only**, so limits are exact across many API instances and a plan change reaches every instance at once (today: up to 1 minute).
- **Email confirmation and password reset**, and a short-lived access token with a refresh token. Today a removed user's token works until it expires (60 minutes).
- **Row-level security in SQL Server** as a second wall behind the EF Core filters, so even a raw SQL query can't cross tenants.
- **Tenant id on the payment events table** and a real payments list per tenant (the admin endpoint shows events only).
- **Per-tenant data export and deletion** (a GDPR-style request), and soft delete for tenants.
- **OpenTelemetry traces and metrics** next to the logs, and a dashboard for the usage numbers.
- **Run the migrations as a separate deployment step**, and a staging environment that pays with Razorpay test keys in CI.
- **Tests against real SQL Server and Redis** (for example with Testcontainers). Today the integration tests use SQLite and an in-memory counter, so the SQL Server migrations and the Hangfire schedule are only checked by hand.

## Test it with Postman

`postman/MultiTenantSaaSPlatform.postman_collection.json` has a request for every endpoint, in folders: health, auth, projects and tasks, tenant/invitations/users, billing, usage and platform admin.

1. In Postman choose **Import** and select the file.
2. Start the API (see "Run it locally"). The `baseUrl` variable is `http://localhost:5130`. Use `http://localhost:8081` if you run the API in Docker.
3. Run **Auth > Login**. It uses the demo owner from "Demo data" above and saves the token in a collection variable, and every other request uses it. (**Sign up** also works: it answers 409 if the demo owner already exists, which the collection accepts.)
4. Run **Projects and tasks > Create project**, then the task requests. Each one saves the ids it needs (`projectId`, `taskId`), so you can run them in order.

To see tenant isolation, run **Projects and tasks > List projects**, copy a project id, then change the `email` variable to `owner@globex.test`, run **Login** and ask for that project id: you get 404.

Notes:
- Requests that need setup you have not done are **skipped** instead of failing, so a full run of the collection should show no failures. In the runner a skipped request shows as "No response / Request could not be sent" with its `{{variables}}` unresolved. That is expected, it only means the request was skipped.
- You can run the collection again: **Sign up** and **Invite a user** accept 409 ("already exists") on a second run. To start clean, change the `email` variable.
- **Invitations:** with `Notifications:Enabled=false` the invitation email is written to the API console. Copy the code into the `inviteToken` variable, then run **Accept invitation**. After that, **List users** picks the new user, and **Change a user's role** and **Remove a user** work on them. The API refuses to change or remove the only Owner (409), so those two are skipped until a second user exists.
- **Billing:** the real checkout needs the Razorpay settings (see "Billing with Razorpay"). Without them **Start checkout** answers 503 ("billing is not configured"), which the collection accepts. To test without a public URL, set the `webhookSecret` variable to your `Razorpay__WebhookSecret` (the API needs the same value), run **Start checkout**, then **Simulate webhook (charged)**. Its pre-request script signs the body the same way Razorpay does.
- **Platform admin:** the demo platform admin (`platform@demo.test`) is already set up, so **Admin login** and the admin requests run as they are. If you turned the demo data off, start the API with `Platform__AdminEmails__0` set, sign up with that email, put it in the `adminEmail` variable and run them again.

## Project layout

```
src/
  SaaSPlatform.Api/            ASP.NET Core Web API (controllers)
  SaaSPlatform.Core/           entities, interfaces and business rules (no framework dependencies)
  SaaSPlatform.Infrastructure/ EF Core, Redis, Razorpay
tests/
  SaaSPlatform.UnitTests/        business rules, without a database
  SaaSPlatform.IntegrationTests/ the real API in memory, called over HTTP
postman/                         Postman collection for trying every endpoint
```

Dependencies point inward: `Api` uses `Core` and `Infrastructure`, `Infrastructure` uses `Core`, and `Core` uses nothing.

## Tests

```bash
dotnet test
```
