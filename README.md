# SupportHub — multi-tenant SaaS support platform (flagship)

A multi-tenant customer support ticketing backend. This started as project 11 of the
[backend learning-lab portfolio](https://github.com/savyasachibhat) (multi-tenancy, common SaaS
business features, search, DDD, GraphQL) and is now being extended here, in its own standalone
repo, into one of a small set of flagship projects meant to be deployed live and put on a resume —
adding real authentication/RBAC/SSO, payments, caching, queues/background jobs, resilience,
observability, a frontend, Docker, CI/CD, and Azure IaC on top of that original foundation. The
original, un-extended version stays in the learning-lab repo as the simpler reference point.

**Multi-tenancy is the architectural spine, not one feature among many.** Every other topic bundled into this project is framed as "what a tenant's support team actually needs": file attachments on tickets, Excel import of a customer list, a CSV export and a PDF report for a manager, email notifications when a ticket closes, an audit trail of who did what, search across a tenant's own tickets, and a GraphQL query surface for an admin dashboard. None of these are bolted on for coverage's sake — a real multi-tenant SaaS support product needs all of them.

## What this project demonstrates

- **Multi-tenancy**: shared-schema isolation via a generic, reflection-driven EF Core global query filter — verified against a real relational engine (Sqlite, not EF Core's InMemory provider) that it's genuinely fail-closed (no tenant resolved = no data, never every tenant's data)
- **DDD tactical patterns**: `Ticket` as a real aggregate root with behavior-rich methods and domain events, strongly-typed ids, a validated value object, child entities reachable only through their aggregate
- **A hand-rolled domain event dispatcher** (not MediatR — already demonstrated in `10-microservices`, for portfolio breadth) and a from-scratch EF Core `SaveChangesInterceptor` pipeline: automatic audit logging, soft delete, domain-event dispatch after commit
- **Common SaaS business features**: file attachments (local-disk / Azure Blob), Excel import (ClosedXML) tolerant of bad rows, CSV export with real quoting, PDF reports (QuestPDF), simulated email/SMS/push notifications, audit logs, soft deletes
- **Search**: a real, tested SQL-based default plus an Elasticsearch implementation (written, not live-verified — no Docker here)
- **GraphQL** (HotChocolate) alongside the REST API, as a complementary query style, not a replacement
- **Authentication, RBAC, and SSO**: JWT access + refresh tokens, a tenant-scoped `User`/`Role`/`Permission` model, and Google/GitHub/OIDC (Keycloak or Entra ID) external login — every business endpoint derives its tenant exclusively from the signed JWT, never a client-suppliable header (see "Authentication, RBAC, and SSO" below)
- **Billing**: real Stripe Checkout + webhook signature verification + a retry/circuit-breaker/timeout resilience pipeline, ported from `08-payments-webhooks` and adapted to a per-tenant plan-upgrade flow — see "Billing" below
- **Redis distributed caching**: cache-aside over the hottest read path in the API (tenant-by-slug resolution) and the plan catalog, deliberately **not** applied to ticket search (genuinely volatile data) — ported from `04-url-shortener-caching`, see "Caching" below
- **Queues and background jobs**: the outbox pattern + a message bus (Azure Service Bus, ready to connect, with a fully functional in-memory default) for subscription-activated welcome notifications, ported from `10-microservices`; a Hangfire recurring job (daily tenant digest), a deliberately different tool than the existing `TicketEscalationSweepService` timer loop — see "Queues and background jobs" below
- **Observability**: OpenTelemetry tracing + metrics (ASP.NET Core/HttpClient/.NET runtime auto-instrumentation plus custom business counters), correlation IDs tying logs and traces together, ported from `10-microservices` — see "Observability" below
- **An Angular admin dashboard**: zoneless, standalone-component frontend covering auth (signup/login/JWT refresh), tickets (list/search/detail/comments/attachments/status transitions/CSV export/PDF report), customers (list/create/delete/Excel import), and billing (plan catalog/subscription status/checkout) — see "Frontend" below
- **A full local Docker stack**: multi-stage Dockerfiles for the API and the frontend, plus SQL Server/Redis/Elasticsearch, wired together with `docker-compose.yml` — see "Docker" below
- **A real GitHub Actions CI/CD pipeline**: build/test both apps, build and run the full Docker stack and a genuine Playwright `e2e/` suite against it (the first environment able to actually do that — GitHub's runners have Docker, this dev environment doesn't), Trivy image scanning, and an OIDC-based Azure deploy pipeline (staging slot → manual-approval gate → production swap) — see "CI/CD" below
- **A real Infrastructure as Code pass**: Bicep and Terraform both provisioning App Service, Azure SQL, Blob Storage, Redis, Service Bus, Key Vault, a Container Registry, and a Static Web App — see "Infrastructure as Code" below
- **Sixteen genuine bugs found and fixed before/while shipping**, not just features that happened to work — see "Real bugs found" below

## Architecture

### Deployed topology

```
                         ┌───────────────────────────┐
                         │   Browser (Angular SPA)    │
                         └──────────────┬─────────────┘
                                         │ HTTPS
                     ┌───────────────────┴───────────────────┐
                     │                                        │
         Local / docker-compose:                   Deployed to Azure:
         nginx (frontend container)                 Static Web App
         reverse-proxies /api, /graphql,             (its own origin; CORS
         /hangfire, /health - same origin,           wired via Cors:AllowedOrigins
         no CORS needed                              - see bug #13)
                     │                                        │
                     └───────────────────┬────────────────────┘
                                         ▼
                      ┌──────────────────────────────────┐
                      │        SupportHub.Api              │
                      │      (ASP.NET Core, .NET 11)        │
                      │  REST controllers · GraphQL (/graphql)
                      │  Hangfire dashboard (/hangfire)     │
                      │  Hosted services: OutboxDispatcher, │
                      │  SubscriptionEventConsumer,         │
                      │  TicketEscalationSweepService        │
                      │  Deployed as a container (App        │
                      │  Service + ACR - see bug #16)         │
                      └───┬─────────┬─────────┬─────────┬───┘
                          │         │         │         │
              ┌───────────┘         │         │         └───────────┐
              ▼                     ▼         ▼                     ▼
      ┌──────────────┐      ┌─────────────┐ ┌───────────────┐ ┌───────────────┐
      │  Azure SQL    │      │ Redis Cache │ │ Service Bus    │ │ Blob Storage   │
      │ (SupportHubDb,│      │ (tenant-slug│ │ namespace +    │ │ (ticket        │
      │  serverless)  │      │ + plan      │ │ queue (outbox  │ │  attachments)  │
      │               │      │ catalog     │ │ → consumer)    │ │                │
      │               │      │ cache-aside)│ │                │ │                │
      └──────────────┘      └─────────────┘ └───────────────┘ └───────────────┘

      Every connection string/secret above (plus the JWT signing key and both Stripe keys)
      is written to a Key Vault and read back by the App Service via a
      @Microsoft.KeyVault(...) app-setting reference, resolved through its own
      system-assigned managed identity - never a raw secret in an app setting.
```

### Repository layout

```
saas-platform/
  DEPLOY.md                Self-contained Azure deploy walkthrough - see "Infrastructure as Code" below
  backend/
    src/SupportHub.Api/
      Domain/
        Abstractions/     Entity<TId>, AggregateRoot<TId>, IDomainEvent, ITenantScoped, ISoftDeletable
        Entities/          Tenant, Customer, Ticket (aggregate root), TicketComment, TicketAttachment,
                            AuditLogEntry, NotificationRecord
        Entities/Identity/ User, Role, Permission, UserRole, RolePermission, RefreshToken, ExternalLogin
        Entities/Billing/  SubscriptionPlan, TenantSubscription, IdempotentRequest, ProcessedWebhookEvent
        Entities/Messaging/ OutboxMessage (see bugs #11-12 for the Hangfire wiring, not this entity)
        ValueObjects/      TenantId, TicketId, CustomerId, UserId, EmailAddress, TicketStatus, TicketPriority
        Events/            TicketCreated/Resolved/Closed/Reopened/CommentAdded/EscalatedDomainEvent
      Application/
        Abstractions/      ICurrentTenantService, ICurrentUserService, IDomainEventHandler<T>,
                            IDomainEventDispatcher, INotificationSender, ITicketSearchIndex,
                            IPasswordHasher, ITokenService, IExternalLoginService,
                            IStripeCheckoutClient, IStripeWebhookVerifier, ISubscriptionEventPublisher
        Notifications/     TicketClosedNotificationHandler, TicketEscalatedNotificationHandler
        Billing/           BillingCheckoutService, BillingWebhookService
        Billing/Events/    SubscriptionActivatedMessage (the outbox/bus payload)
      Authorization/       Permissions, Policies, PermissionRequirement/Handler, AuthSchemes
      Infrastructure/
        Persistence/       SupportHubDbContext, Audit/SoftDelete/DomainEventDispatch interceptors
        Tenancy/           CurrentTenantService, CurrentUserService
        Identity/          PasswordHasher (BCrypt), TokenService (JWT), ExternalLoginService, IdentitySeeder
        Payments/          StripeCheckoutClient (lazy, see bug #8) / FakeStripeCheckoutClient,
                            StripeWebhookVerifier, StripeResiliencePipeline, BillingSeeder
        Caching/           ITenantLookupCache / ISubscriptionPlanCatalogCache (Redis via
                            IDistributedCache), CacheResiliencePipeline (see bugs #9-10)
        Messaging/         OutboxDispatcher, SubscriptionEventConsumer, InMemoryMessageChannel /
                            AzureServiceBusSubscriptionEventPublisher
        Observability/     SupportHubMetrics (OpenTelemetry custom business counters)
        Storage/           IAttachmentStorage - local disk (default) / Azure Blob
        ImportExport/      CustomerExcelImporter (ClosedXML), TicketCsvExporter (hand-written)
        Pdf/               TicketReportPdfGenerator (QuestPDF)
        Notifications/     SimulatedNotificationSender
        Search/            SqlLikeTicketSearchIndex (default) / ElasticsearchTicketSearchIndex
        BackgroundJobs/     TicketEscalationSweepService (timer loop), TenantDigestJob (Hangfire,
                            see bugs #11-12)
      GraphQL/             Query, Types/ - read-only, alongside the REST API, RequireAuthorization()
      Controllers/         Tenants, Auth, Customers, Tickets, Notifications, Billing, Webhooks
      Middleware/          TenantResolutionMiddleware - header pre-auth, JWT claim once authenticated;
                            CorrelationIdMiddleware - runs first, ties logs + traces together
      Migrations/          EF Core migrations (InitialCreate, AddBilling, AddOutbox) - not
                            EnsureCreated(), see bug #6 below
      Dockerfile           Multi-stage: dotnet SDK (restore + publish) -> aspnet runtime
    tests/SupportHub.Tests/
      Domain/              TicketTests - pure unit tests, no database
      Infrastructure/      MultiTenancyIsolationTests, AuditAndDomainEventTests (Sqlite)
      Integration/         Full HTTP-level tests via WebApplicationFactory, incl. AuthTests, BillingTests,
                            MessagingTests (outbox->bus->consumer end to end), TenantDigestJobTests,
                            CorrelationIdTests, TestAuthHelper, StripeTestEvents (genuine Stripe-
                            signed test payloads)
  docker-compose.yml       Full local stack: api, frontend, sqlserver, redis, elasticsearch (not
                           run - no Docker in this environment, see "Docker" below)
  .github/workflows/
    ci-cd.yml              build -> test -> docker build/up -> e2e -> Trivy scan -> deploy (staging,
                           then a manual-approval-gated production slot swap) - see "CI/CD" below
  e2e/
    tests/core-flow.spec.ts  Playwright: signup -> customer -> ticket -> search -> comment ->
                             full Resolve/Close/Reopen lifecycle (the bug #14 regression test) ->
                             PDF download -> billing -> logout, against a real running app
  infra/
    bicep/                 main.bicep + modules/ (storage, sql, redis, serviceBus, keyVault, acr,
                           appService, staticWebApp) - see "Infrastructure as Code" below
    terraform/             Same resources, Terraform - main.tf/variables.tf/outputs.tf/providers.tf
  frontend/
    Dockerfile             Multi-stage: node (npm ci + ng build --configuration docker) -> nginx
    nginx.conf             Serves the SPA, reverse-proxies /api, /graphql, /hangfire, /health
    src/app/
      core/
        models/            TypeScript interfaces mirroring the backend's DTOs (auth/ticket/customer/billing)
        services/           AuthService, TicketsService, CustomersService, BillingService, ErrorNotifier
        interceptors/        authInterceptor (tenant-slug header pre-auth / JWT bearer post-auth, silent
                             refresh-then-retry-once on 401), errorInterceptor (global error banner)
        guards/              authGuard (functional CanActivateFn)
        utils/               jwt.ts (claim decode/normalize), download.ts (blob-download trigger)
      layout/app-shell/      Sidebar + topbar shell, wraps every authenticated route
      features/
        login/ signup/       Tenant + first-admin signup, login
        tickets/              ticket-list (search, create, CSV export), ticket-detail (comments,
                              attachments, status transitions, PDF report)
        customers/            customer-list (create, delete, Excel import)
        billing/              Plan catalog, current subscription, checkout
```

Dependency direction: `Domain` depends on nothing. `Application` depends only on `Domain` and its own
abstractions. `Infrastructure` implements those abstractions and is the only layer that knows about
EF Core, Azure Blob, ClosedXML, QuestPDF, or Elasticsearch. Controllers and GraphQL depend on
`Application`/`Infrastructure` abstractions, never concrete infrastructure directly — same layering
style as `08-payments-webhooks`' production-hardening pass, applied from the start here instead of
retrofitted.

This is folder/namespace layering within one project, not separate assemblies with compiler-enforced
boundaries — the same deliberate scope decision `08-payments-webhooks` made and documented, for the
same reason (a single bounded API this size doesn't earn the ceremony of a multi-project split).

## Multi-tenancy: the actual tradeoff

Two real strategies exist for isolating tenant data; this project implements one of them fully and
documents the other rather than half-building both:

**Implemented: shared schema, `TenantId` column + global query filter.** Every tenant-scoped entity
(`Customer`, `Ticket`, `AuditLogEntry`, `NotificationRecord`) implements `ITenantScoped`.
`SupportHubDbContext.OnModelCreating` discovers every such entity via reflection and applies a
`HasQueryFilter` combining the tenant check and (where applicable) the soft-delete check into one
expression per entity — EF Core only supports one `HasQueryFilter` call per entity type; calling it
twice silently replaces the first rather than combining them, so both conditions are ANDed together
in a single generic method invoked once per discovered type, rather than two separate calls.

- **Pros**: one database to operate/back up/monitor, cheap (no per-tenant infrastructure cost),
  cross-tenant analytics are a single query away if ever needed (with explicit `IgnoreQueryFilters()`).
- **Cons**: a bug in the query filter (or a raw SQL query that bypasses it) leaks across every tenant
  at once — the "blast radius" of a mistake is every customer, not one. Noisy-neighbor performance
  issues are possible (one tenant's huge ticket volume shares the same tables/indexes as everyone
  else's).

**Documented, not built: database-per-tenant** (or schema-per-tenant). Each tenant gets its own
database/connection string, resolved per-request the same way `TenantResolutionMiddleware` resolves
a `TenantId` today, but used to pick a connection string instead. Stronger isolation (a bug in one
tenant's queries literally cannot touch another tenant's storage) and easier "delete everything for
this tenant" compliance requests (drop one database) — at the cost of real operational overhead
(migrations have to run N times, not once; connection pooling gets more complex; infrastructure cost
scales with tenant count, not data volume). The right choice for a regulated or enterprise-tier SaaS
product where isolation is a compliance requirement, not just an engineering preference — genuinely
not needed for most SaaS products, which is why shared-schema is what got built here.

**Verified live, not just unit-tested**: `MultiTenancyIsolationTests` runs against real Sqlite
(not EF Core's InMemory provider — a different project in this portfolio, `08-payments-webhooks`,
found InMemory doesn't enforce unique constraints the way a real relational engine does; the
equivalent risk here would be InMemory silently evaluating a query filter expression client-side
even if the same expression wouldn't actually translate to real SQL). Three things proven, not
assumed: tenant A's queries never return tenant B's rows, a request with no tenant resolved returns
**nothing** rather than leaking every tenant's data (fail-closed), and a soft-deleted ticket is
excluded even for its own, correctly-resolved tenant.

## DDD tactical patterns

`Ticket` is the aggregate root: `Open()`/`AddComment()`/`Resolve()`/`Close()`/`Reopen()`/
`EscalateIfOverdue()` are real methods with real invariants (you cannot comment on a closed ticket,
cannot resolve an already-resolved-or-closed ticket, cannot reopen a ticket that isn't closed), not
a bag of public setters a controller mutates directly. `Comments` and `Attachments` are child
entities reached only through the aggregate (both collections are exposed as `IReadOnlyList`,
mapped to their private backing fields via EF Core's convention-based field access) — the aggregate
boundary is enforced by the type system, not just a comment asking developers to be careful.

`TenantId`/`TicketId`/`CustomerId` are strongly-typed ids (`readonly record struct` wrapping a
`Guid`) specifically because every tenant-scoped entity has both a `TenantId` and its own `Id`, both
otherwise bare `Guid`s — a method taking both as plain `Guid` parameters would let the compiler
happily accept them swapped, silently scoping a query to the wrong tenant. `EmailAddress` is a
validated value object; the only way to get one is through its constructor, so every other layer
can trust its `.Value` is well-formed without re-validating it.

Domain events (`TicketCreatedDomainEvent`, `TicketClosedDomainEvent`, etc.) are raised on the
aggregate, collected, and dispatched by `DomainEventDispatchInterceptor` only after `SaveChangesAsync`
actually commits — a notification can never go out for a change that got rolled back. Dispatch
itself is hand-rolled (`DomainEventDispatcher`, resolving `IDomainEventHandler<TEvent>` by the
event's runtime type via `IServiceProvider.GetServices`), not MediatR — `10-microservices` already
demonstrates that library elsewhere in this portfolio; a different technique here shows breadth
instead of redundant coverage of the same package twice.

## Authentication, RBAC, and SSO

SupportHub originally had **no authentication at all** — tenant resolution trusted a plain
`X-Tenant-Slug` header, fine for a learning-lab project but not for something meant to be live and
public. Ported in and adapted from this portfolio's `01-auth-rbac` project, with one real design
change the multi-tenancy requirement forced:

**Every business endpoint derives its tenant exclusively from the signed JWT, never from a
header.** `TenantResolutionMiddleware` now has two paths, and the split is a real security
boundary, not a convenience: `/api/auth/*` (register/login/refresh/revoke/external-login) still
reads `X-Tenant-Slug`, because there's genuinely no JWT yet at that point in the flow; every other,
`[Authorize]`-protected endpoint reads the `tenant_id` claim off the authenticated `ClaimsPrincipal`
instead. A client presenting a valid JWT for Tenant A alongside an `X-Tenant-Slug` header for
Tenant B still only ever sees Tenant A's data — proven directly by a dedicated test
(`ATenantsJwtCannotBeUsedToReadAnotherTenantsData_EvenWithThatTenantsHeaderAlsoSet`) that sends
exactly that mismatched combination and asserts the header is simply ignored.

**Users are tenant-scoped like everything else.** `User` implements the same `ITenantScoped`
interface `Customer`/`Ticket` already did, so it picks up the identical generic, reflection-driven
query filter in `SupportHubDbContext` automatically — no separate isolation mechanism for auth data
than for business data. The first person to register for a brand new tenant becomes its
`TenantAdmin`; everyone after that gets the default `Agent` role (a deliberate scope
simplification — a real product would let an existing admin invite teammates explicitly instead).
`Role`/`Permission` stay a shared, platform-wide catalog (`TenantAdmin`/`Agent`/`Viewer`, mapped to
`tickets.*`/`customers.*`/`tenant.manage` permissions) — what varies per user is which tenant they
belong to, not the catalog itself.

**SSO**: the same "ready to connect, not pre-connected" pattern as Blob Storage/Elasticsearch —
Google, GitHub, and one generic OIDC handler (shared by Keycloak and Microsoft Entra ID) are only
registered if their own config is non-empty. External sign-in never authenticates an API request
directly; it only signs a short-lived `ExternalCookie`, which `AuthController`'s callback endpoint
exchanges for the same JWT/refresh pair `/api/auth/login` issues. The same external account (e.g.
one Google user) can be linked to a *different* `User` in each tenant it's invited into — the
unique index is `(Provider, ProviderKey, TenantId)`, not just `(Provider, ProviderKey)`.

## Billing

Ported and adapted from `08-payments-webhooks`'s real Stripe integration (not a mock-only
payments demo). `Order` → `TenantSubscription`, tenant-scoped like every other tenant entity (it
implements `ITenantScoped`, so it picks up the same generic query filter automatically); `Product`
→ `SubscriptionPlan`, a small seeded catalog (`Pro`, `Enterprise`) shared across all tenants.

- **Real Stripe Checkout**, not a stub: `POST /api/billing/checkout` creates a pending
  `TenantSubscription` and a real Stripe Checkout Session via the official `Stripe.net` SDK, mode
  `"payment"` (a one-time charge — real recurring subscription billing via Stripe's
  subscription-mode Checkout and the `invoice.paid`/`customer.subscription.updated` webhook
  family is a deliberate scope cut, not attempted here).
- **Idempotency**: a client-supplied `Idempotency-Key` header is required and honored end to end
  — both at this API's own level (an `IdempotentRequest` row replays the first response on a
  retry) and passed through to Stripe's own idempotency key, so a crash between "order saved" and
  "Stripe session created" can't silently create two sessions for one attempt.
- **Real webhook signature verification**: `POST /api/webhooks/stripe` uses Stripe's own
  `EventUtility.ConstructEvent`, verified in tests with genuinely Stripe-signed payloads (built
  and signed with Stripe.net's own test helper, not hand-rolled), not an unsigned fake. An invalid
  signature is rejected with a 400 and never touches the subscription. The same event id
  delivered twice (Stripe's own retry behavior) is recognized and only processed once.
- **A retry + circuit breaker + timeout resilience pipeline** (Polly, via
  `Microsoft.Extensions.Http.Resilience`) wraps the outbound "Stripe" `HttpClient` — only retries
  genuinely transient failures (429, 5xx, network errors), never a permanent 4xx. Stripe.net's own
  built-in retries are explicitly disabled (`maxNetworkRetries: 0`) so this pipeline is the one
  and only retry authority, not two retry layers multiplying real API traffic.
- **RBAC applied to billing itself**: only `TenantAdmin` (via the `tenant.manage` permission) can
  start a checkout — proven by a dedicated test that registers a second, `Agent`-role user in the
  same tenant and confirms a 403.
- **No live Stripe account connected** (`Stripe:SecretKey`/`WebhookSecret` deliberately blank, same
  "ready to connect" pattern as Blob Storage/Elasticsearch/SSO) — `StripeConfigurationHealthCheck`
  reports `/health` as `Degraded`, not `Unhealthy`, specifically when checkout can't function
  because the keys aren't set, which is the honest, actionable condition to surface.

## Caching

Ported and adapted from `04-url-shortener-caching`'s `IDistributedCache`/Redis cache-aside
pattern. Two deliberately simple, genuinely safe things are cached - and one deliberately
**isn't**, which is as much the point as the caching itself:

- **Tenant-by-slug resolution** (`ITenantLookupCache`) - the single hottest read in the whole API.
  `TenantResolutionMiddleware` resolves tenant from this lookup on *every* `/api/auth/*` request
  (register/login/refresh/revoke/external-login), since there's no JWT yet to read a `tenant_id`
  claim from at that point. Tenants have no update/rename endpoint, so a 10-minute TTL alone is a
  complete, safe invalidation story.
- **The plan catalog** (`ISubscriptionPlanCatalogCache`) - `GET /api/billing/plans`. Seeded once
  at startup with no plan-management endpoint at all; the simplest possible cache-aside case.
- **Ticket search is deliberately NOT cached.** Tickets change constantly (new tickets, status
  transitions, comments) - caching search results would mean either a real invalidation story
  (bust the cache on every write that could affect any cached query, which is most writes) or
  accepting staleness that's hard to bound and explain. Both read endpoints above are cached
  specifically *because* they don't have this problem - immutable-once-created data, not
  something constantly changing underneath the cache.

Both proven to actually be read from, not just "wired in and nothing broke": a dedicated test
deletes the underlying database row immediately after the first call (which populates the cache)
and confirms a second call still succeeds - if the cache weren't genuinely being read, that
second call would 404 (tenant) or return an empty list (plans), since the row is really gone.

**Two real bugs found live, both only reachable by actually running the app with no Redis
instance at all** (this environment has no Docker, so no Redis container either - see `docker-
compose.yml`); the 59-test suite swaps Redis for an in-memory `IDistributedCache` for `dotnet
test`, so neither bug could have been caught there:

## Queues and background jobs

Two genuinely different tools for two different problems, deliberately not the same one
everywhere:

**The outbox pattern + a message bus**, ported and adapted from `10-microservices`'s
`OutboxMessage`/`OutboxDispatcher`. When a Stripe webhook activates a tenant's subscription,
`BillingWebhookService` writes an `OutboxMessage` row in the *same transaction* as the status
change - not a direct call to the message bus, which would reintroduce the exact dual-write
problem the outbox pattern exists to avoid (a broker outage at the moment of activation would
otherwise mean the subscription is Active but nobody ever gets notified). `OutboxDispatcher`
(a `BackgroundService` polling every 2 seconds, 100ms in Testing) picks up unpublished rows and
publishes them; a consumer (`SubscriptionEventConsumer`) reacts by sending a real welcome
notification through the existing `INotificationSender`. Targets **Azure Service Bus** (ready to
connect via `ServiceBus:ConnectionString`, not RabbitMQ - this flagship is meant for Azure, where
Service Bus is the native, pay-per-operation option with no broker container to keep running) -
`InMemorySubscriptionEventPublisher`/an in-memory `Channel<string>` is the default and is what
every test actually exercises, a fully functional local substitute, not a disabled mode, same
spirit as `06-order-events`'s `InMemoryEventBus`. Proven end to end, not just per-piece: a
dedicated test runs a real checkout + a genuinely Stripe-signed webhook, then polls
`/api/notifications` until the welcome message shows up - proving the whole
outbox → dispatcher → bus → consumer chain actually delivers, not just that each class compiles.

**A Hangfire recurring job** (`TenantDigestJob`, `Cron.Daily`, SQL Server storage) - a daily digest
per tenant counting tickets opened/closed in the last 24 hours, emailed to that tenant's
`TenantAdmin`. Deliberately a different tool than the existing `TicketEscalationSweepService`
(a plain `BackgroundService` with a `PeriodicTimer`), not a replacement for it: a raw timer loop
is the right amount of machinery for "check something every N seconds, no real scheduling story
needed"; a proper job scheduler earns its keep once you want cron-style scheduling, a dashboard,
and retries - real Hangfire features, not re-implemented by hand. The Hangfire dashboard itself is
**actually behind authentication** here (`RequireAuthorization()`), unlike `05-report-jobs`'s own
dashboard (deliberately left wide open there, documented as "local demo, not production") - this
project has real auth to use, so leaving it open wouldn't have been honest. The job logic itself
is tested by calling `TenantDigestJob.RunAsync()` directly, bypassing Hangfire's own scheduler
entirely - same reasoning as `05-report-jobs` testing its own job classes directly: the job's
logic is what's worth proving, not Hangfire's ability to eventually call a method, and a real
`Cron.Daily` schedule would make a test wait a day.

## Observability

Ported from `10-microservices`, where the same tracing + metrics shape is already proven across
all 5 services:

- **OpenTelemetry tracing** - `AddAspNetCoreInstrumentation()` + `AddHttpClientInstrumentation()`
  auto-instrument every incoming request and every outbound HTTP call (Stripe, Redis via its own
  client, etc.) with real distributed-tracing spans, no manual span creation needed for the common
  case. OTLP export only turns on once `OpenTelemetry:OtlpEndpoint` is actually configured (same
  "ready to connect, not pre-connected" pattern as every other optional integration here); a
  console exporter is an opt-in local-dev convenience.
- **OpenTelemetry metrics** - ASP.NET Core/HttpClient/.NET runtime auto-instrumentation (request
  rates, GC, thread pool, exception counts) plus `SupportHubMetrics`, custom business counters on
  the events that actually matter: tickets created/closed/escalated, checkouts created,
  subscriptions activated, outbox publish successes/failures. "Requests per second" doesn't tell
  you "are tenants actually using the product" - these do.
- **Correlation IDs** (`CorrelationIdMiddleware`) - every request gets an `X-Correlation-Id`
  (round-tripped if the caller sent one, freshly minted otherwise), pushed into Serilog's log
  context alongside the real OpenTelemetry trace id. A single request's logs and traces can be
  tied together by either value.

**Verified live, with a real console exporter, not just "it compiles":** ran the app with
`OpenTelemetry:UseConsoleExporter=true` and confirmed genuine `Activity` spans print to the
console for real HTTP requests (correct `service.name`, `http.route`, status code, and a real W3C
trace id) - then sent a request with a custom `X-Correlation-Id` header and confirmed the exact
same request's log line carries both that correlation id *and* the matching real trace id,
proving logs and traces are genuinely correlated, not just two independent identifiers that
happen to both exist.

## Frontend

An Angular 22 admin dashboard — zoneless (no `zone.js` anywhere, signals for state), standalone
components, `@for`/`@if` control-flow syntax, functional interceptors/guards. No component
library and no SCSS: plain CSS, global shared classes (`.btn`/`.card`/`.field`/badges) in
`src/styles.css`, matching this portfolio's own convention — deliberately not reusing the other
projects' vendored `ui-kit`, to keep this standalone repo free of an unnecessary dependency.

- **Auth**: signup (creates a tenant + its first `TenantAdmin` user in one flow:
  `POST /api/tenants` → `POST /api/auth/register` → `/login`, chained via RxJS `switchMap`),
  login, and a silent-refresh-then-retry-once interceptor — a 401 triggers one `POST
  /api/auth/refresh` attempt before falling back to `/login`, mirrored by the backend's own
  access/refresh token design.
- **The same tenant-resolution split the backend enforces is mirrored client-side, not just
  trusted to work by accident**: `authInterceptor` attaches `X-Tenant-Slug` only to
  `/api/auth/*`/`/api/tenants` (pre-authentication, no JWT yet) and a `Bearer` token to every
  other request — the exact same two-path split as `TenantResolutionMiddleware` on the backend.
- **Tickets**: list + search (switches between `GET /api/tickets` and `/search?q=` based on
  whether the query box is non-empty), create, a detail view with comments, attachment
  upload/download, status transitions (Resolve/Close/Reopen — see bug #14 below for the real
  lifecycle bug this surfaced), a PDF report download, and a CSV export of the whole list.
- **Customers**: list, create, delete (gated behind the `customers.delete` permission from the
  JWT, same permission the backend's own `[Authorize(Policy = Policies.CanDeleteCustomers)]`
  enforces — hiding the button client-side is a UX nicety, not a security boundary; the backend
  still enforces it either way), and Excel import with a per-row error summary.
- **Billing**: the plan catalog, current subscription status (a 404 is the normal "still on the
  free Starter plan" case, mapped to `null` in `BillingService`, not treated as an error), and a
  checkout flow that attaches a fresh `Idempotency-Key: crypto.randomUUID()` header per attempt —
  honestly surfaces "Checkout could not reach Stripe" rather than a raw 500 when (as in this
  environment) no live Stripe account is configured.
- **File downloads go through `HttpClient`, never a plain `<a href>`.** A bearer token cannot be
  attached to a plain anchor navigation — the browser sends no custom headers on a simple link
  click or download. Every "download" (ticket attachments, the PDF report, the CSV export) is a
  normal authenticated `HttpClient` request with `responseType: 'blob'` (so the auth interceptor
  applies exactly like any other request), then a browser download is triggered manually via
  `URL.createObjectURL(blob)` + a dynamically created, immediately-clicked `<a>` +
  `URL.revokeObjectURL()` — encapsulated once in `triggerBlobDownload()`, not reimplemented per
  feature.

**Verified live against the real running backend, not just `ng build`/the scaffolded test host**:
started both `dotnet run` (port 5280) and `ng serve` (port 4200) and drove the app with a
real headless-Chromium Playwright script (not just manual clicking) through: signup → tenant +
admin creation → login redirect → create a customer → create a ticket → search for it → add a
comment → upload an attachment → download the PDF report → export tickets to CSV → Resolve →
Close → Reopen → Close again → delete the customer → log out. This is what actually found bugs
#13 and #14 below — the scaffolded `WebApplicationFactory`-based backend test suite runs
same-origin by construction and has no browser in the loop, so neither bug was reachable from
`dotnet test` at all.

## Docker

A full local stack — API, frontend, SQL Server, Redis, and Elasticsearch — wired together with
one `docker-compose.yml` at the repo root. Honest caveat up front, same as the rest of this
project's "ready to connect, not pre-connected" integrations: **this has not been built or run —
no Docker in this environment.** Every Dockerfile and `docker-compose.yml` env var was written by
reading the real, already-live-verified `Program.cs`/`appsettings.json` config keys directly
(`ConnectionStrings:DefaultConnection`/`:Redis`, `Elasticsearch:Uri`, `Cors:AllowedOrigins`), not
guessed — and the exact commands each Dockerfile runs (`dotnet publish -c Release`, `npm ci`,
`ng build --configuration docker`) were all run directly on the host and confirmed to succeed, the
closest verification available without Docker itself. Building and actually running the compose
stack is a documented gap, not a hidden one.

- **`backend/src/SupportHub.Api/Dockerfile`**: multi-stage — `dotnet restore`/`publish -c Release`
  on the full SDK image, copied into the much smaller `aspnet` runtime-only image for the final
  stage. `ASPNETCORE_URLS=http://+:8080` matches `docker-compose.yml`'s own `8080:8080` mapping.
- **`frontend/Dockerfile`**: multi-stage — `npm ci` + `ng build --configuration docker` on a node
  image, copied into an `nginx` image for the final stage (no Node runtime shipped).
- **A third Angular build configuration, `docker`** (`angular.json`), alongside the existing
  `development`/`production` ones — swaps in a new `environment.docker.ts`
  (`apiBaseUrl: ''`) via `fileReplacements`. `frontend/nginx.conf` reverse-proxies `/api`,
  `/graphql`, `/hangfire`, and `/health` to the `api` container on the *same* origin the frontend
  is served from, so every request the frontend's own services build is same-origin inside
  docker-compose — no CORS configuration needed for this path at all, unlike the Angular dev
  server (`localhost:4200`) talking to `dotnet run` (`localhost:5280`), which is genuinely
  cross-origin (see bug #13).
- **Found while wiring this up: the `production` Angular build configuration had no
  `fileReplacements` entry at all**, so it was silently still shipping `localhost:5280` baked into
  what was supposed to be a deployable production bundle — see bug #15 below.
- **Stripe, Azure Service Bus, and Azure Blob Storage are deliberately not containerized.** No
  local emulator is adopted for any of them here — they stay exactly as documented elsewhere in
  this README ("ready to connect, not pre-connected"): blank config, a fully functional local
  substitute used instead (in-memory message channel, local disk attachment storage). Nothing
  about running in Docker changes that story.

## CI/CD

`.github/workflows/ci-cd.yml`, GitHub Actions. **Genuinely different verification status per job,
stated honestly rather than glossed over:**

- **`backend-test`** and **`frontend-test`** are fully real and already proven on this very host:
  restore/format-check/build/test the .NET solution and publish the API; `npm ci`, the Vitest
  suite, and a `production`-configuration Angular build. Every single command in both jobs was run
  directly, outside the workflow, before being put in it — not written on faith.
- **`docker-e2e`** is the one job this local dev environment genuinely could not run or verify
  before now — **GitHub's own hosted runners have Docker preinstalled**, so this is the first
  place `docker-compose.yml` and both Dockerfiles actually get built and started, not just
  written. The job builds both images, brings up the full stack, polls `/health` until
  Healthy/Degraded, confirms nginx is actually serving the frontend, then runs the real `e2e/`
  Playwright suite (see below) against the *containerized* stack — a genuinely different code
  path than running it against `ng serve`/`dotnet run`, since nginx's reverse proxy is doing the
  work the dev-mode CORS policy does locally. Both images are then scanned with Trivy
  (report-only — `exit-code: 0`, since this is a portfolio project, not a gated production
  pipeline with a security team attached to it). The stack is torn down afterward either way.
- **`deploy-staging`** / **`promote-to-production`** are written against this portfolio's already-
  established convention (OIDC federated credentials, no publish profiles or long-lived secrets —
  see `cloud projects/01-report-jobs`, which pioneered it here) but **cannot run yet**: the IaC
  (`infra/bicep`/`infra/terraform`, see "Infrastructure as Code" below) exists and validates clean,
  but nothing has actually been deployed — no Azure account/`az` CLI in this environment. `DEPLOY.md`
  is the walkthrough for provisioning the real App Service/Static Web App and wiring their
  names/tokens into the secrets `.github/workflows/README.md` documents.
  `promote-to-production`'s manual-approval gate is a required
  reviewer configured on the `production` GitHub Environment itself, not anything bespoke in the
  YAML.

### End-to-end tests (`e2e/`)

A real Playwright suite (`@playwright/test`, not a one-off script) - `signup` → `creates a
customer` → `creates a ticket, searches for it, and adds a comment` → the full
Resolve→Close→Reopen→Close→Reopen lifecycle (the dedicated regression test for bug #14, asserting
the *correct* button is visible at every single step, not just that the final state looks right) →
downloads the PDF report through the authenticated blob path → billing shows plans and honestly
surfaces the non-connected-Stripe message on checkout → logs out. Every test shares one browser
context created once in `beforeAll`, not Playwright's own default per-test isolated context —
the session from signup has to survive into every later step, the same way a real admin's login
would. **Verified live, twice, against two different real running stacks**: first against
`ng serve` + `dotnet run` directly on this host (all 7 tests passed), and the exact same spec
runs unmodified against the docker-compose stack in CI (`E2E_BASE_URL` is the only thing that
changes between the two).

## Infrastructure as Code

`infra/bicep/` and `infra/terraform/` provision the same infrastructure twice, deliberately, in
both tools — the same "why both" reasoning this portfolio's own `cloud projects/01-report-jobs`
already established (Bicep first to learn the concepts cleanly, Terraform second as a smaller,
stronger-resume-keyword follow-up): an App Service Plan + Linux Web App (API, with a `staging`
slot), a Static Web App (frontend), Azure SQL (serverless), Blob Storage (ticket attachments),
**Azure Cache for Redis, an Azure Service Bus namespace + queue, an Azure Container Registry, and
a Key Vault holding every secret these need from day one** — the four new pieces this phase added,
plus one it added that wasn't originally planned (the registry — see below).

- **Key Vault from the start, not retrofitted later.** Every connection string and secret (SQL,
  Blob Storage, Redis, Service Bus, the JWT signing key, both Stripe keys) is generated by its own
  module and written into Key Vault; the App Service reads every one of them via a
  `@Microsoft.KeyVault(SecretUri=...)` app-setting reference, resolved through its own
  system-assigned managed identity (granted the built-in "Key Vault Secrets User" role — get+list
  only). No raw secret value is ever placed directly into an App Service app setting. This is a
  deliberate upgrade over `01-report-jobs`'s own documented starting point, where secrets began as
  plain app settings and Key Vault was a later milestone.
- **The deployed frontend's CORS origin is wired automatically, not left as a manual step** — the
  API's `Cors:AllowedOrigins` app setting is set to the Static Web App's own real output hostname
  (`https://${staticWebApp.outputs.defaultHostname}` / `${azurerm_static_web_app.frontend
  .default_host_name}`), computed by the template itself. Skipping this would have reproduced bug
  #13 (no CORS policy) in a new, real-deployment-specific shape — a deployed frontend that can
  talk to every origin except its own backend.
- **A real deployment blocker, found by Terraform's schema validation, that Bicep's own more
  permissive validation let through silently** — see bug #16 below.

**`DEPLOY.md`** (repo root) is the complete, self-contained walkthrough for actually running any
of this against a real Azure subscription — tool installs, account setup, `az`/Bicep/Terraform
commands in order, pushing the built image to the registry before the App Service can start, and
wiring the CI/CD pipeline's OIDC secrets. Written for a personal machine with `az` CLI and Docker,
neither of which exist in the environment this repo itself was built in.

## Real bugs found (not just features that happened to work)

Sixteen genuine bugs, each found by actually running something and checking, not by assuming a
plausible-sounding pattern was correct:

1. **Infinite recursion in SaveChangesInterceptor, caught before it shipped.** A throwaway console
   repro (`SaveChangesInterceptor.SavedChangesAsync` calling `SaveChangesAsync` again on the *same*
   `DbContext` instance) produced a real, reproducible `StackOverflowException` — `SavedChangesAsync`
   fires again after the nested save completes, which saves again, forever. `SimulatedNotificationSender`
   and the notification domain-event handlers all create their own fresh DI scope (and with it, a
   genuinely independent `DbContext` instance) instead, specifically because of this.
2. **A TOCTOU-shaped case-sensitivity bug in search, found by a failing test, not written correctly
   the first time.** `SqlLikeTicketSearchIndex`'s first version used plain `t.Subject.Contains(query)`
   — searching "printer" didn't match a ticket subjected "Printer won't turn on" against EF Core's
   InMemory provider (case-sensitive ordinal comparison), and would have depended entirely on
   database collation against real SQL Server. Fixed with `.ToLower()` on both sides, which EF Core
   translates to SQL's `LOWER()` function — collation-independent, predictable on every provider.
3. **HotChocolate resolvers run in their own internal DI scope, not ASP.NET Core's per-request
   scope.** Every GraphQL query returned "No tenant resolved" even with a correct `X-Tenant-Slug`
   header, because `TenantResolutionMiddleware`'s `CurrentTenantService.Set()` call was invisible to
   whatever instance HotChocolate injected into the resolver. Confirmed directly (enabled
   `IncludeExceptionDetails` to see the real exception and stack trace, not guessed) before fixing
   it: resolvers now take `IHttpContextAccessor` and explicitly pull `SupportHubDbContext`/
   `ICurrentTenantService` from the *real* `HttpContext.RequestServices` — the one the middleware
   actually set state on.
4. **A project-wide namespace collision**, the moment HotChocolate was added: `HotChocolate.Path`
   collides with `System.IO.Path` via an implicit global using HotChocolate's own package ships,
   breaking every unrelated file that used `Path.Combine`/`Path.GetFileName` (the attachment storage
   implementations). Fixed with an explicit `using Path = System.IO.Path;` alias in both files.
5. **EF Core's "no `QuerySplittingBehavior` configured" warning is a model-level check, not a
   per-query one** — adding `.AsSplitQuery()` to every individual multi-collection-include query in
   `TicketsController` (worth doing regardless, and still done) did **not** silence the startup
   warning on its own; only setting the global default (`UseQuerySplittingBehavior(SplitQuery)` in
   `Program.cs`) did. Confirmed by re-running the live app and checking the startup log was actually
   clean — the first fix attempt looked complete after a successful test run, but the warning was
   still there until checked live a second time.
6. **`EnsureCreated()` silently does nothing against a database that already exists**, even if the
   current model has since gained entirely new tables — caught only by actually running the app
   against a real, persisted SQL Server LocalDB database (the 47-test suite's InMemory/Sqlite
   providers both always start from nothing, so neither could have caught this). Adding the whole
   auth schema and starting the API against the LocalDB database that already existed from before
   produced `Invalid object name 'Roles'` the instant `IdentitySeeder` queried it — the new tables
   were never created at all. Fixed properly, not papered over: switched to real EF Core
   migrations (`dotnet ef migrations add InitialCreate` + `Database.MigrateAsync()`), which is also
   the only approach that keeps working once this has real tenant data in it.
7. **Comparing `.Value` on a converted value-object property inside a `WHERE` predicate doesn't
   translate to SQL Server**, even though the exact same comparison compiles fine and passes every
   test. `u.Email.Value == request.Email` (comparing a validated `EmailAddress` value object's own
   property) works against EF Core's InMemory provider — which evaluates expressions far more
   leniently — and in a `SELECT` projection, but threw `could not be translated` against real SQL
   Server inside `AnyAsync`/`FirstOrDefaultAsync`, found only by actually calling `/api/auth/register`
   and `/api/auth/login` against the live app. Fixed by comparing the whole converted value
   (`u.Email == new EmailAddress(request.Email)`) instead — EF's registered `HasConversion` already
   knows how to translate that; reaching into `.Value` first does not.
8. **An eagerly-constructed Stripe client crashed an endpoint that never touches Stripe at all.**
   `StripeCheckoutClient`'s constructor built a real `StripeClient` immediately, which throws
   ("API key cannot be the empty string") the moment `Stripe:SecretKey` is blank - the correct,
   documented default for this "ready to connect" project. The bug: `BillingController`
   constructor-injects `BillingCheckoutService` (which depends on `IStripeCheckoutClient`) for
   *every* action on that controller, so DI had to build the whole dependency graph just to
   instantiate the controller at all - a plain `GET /api/billing/plans`, which never calls Stripe,
   500'd with a Stripe-client stack trace. Found by actually curling the live, running app (the
   test suite never could have caught this - it swaps in `FakeStripeCheckoutClient`, which has no
   eager Stripe client to construct). Fixed by deferring the real `StripeClient` construction into
   a `Lazy<SessionService>`, evaluated only when a checkout is actually attempted - browsing plans
   with no Stripe key configured now works; attempting checkout with no key still correctly fails,
   but only at the point that genuinely needs Stripe.
9. **`abortConnect=false` only prevents the *startup* connection from throwing - not an individual
   cache operation.** Caching was added, the app built and passed all 59 tests, and then curling
   the live app with no Redis running crashed `POST /api/auth/register` with a real
   `RedisConnectionException` from inside `TenantResolutionMiddleware` - the "ready to connect"
   design that every other optional dependency (Blob Storage, Elasticsearch, Stripe) already got
   right was broken for Redis specifically. Root cause: `abortConnect=false` only stops
   `ConnectionMultiplexer.Connect()` itself from throwing; a command issued while genuinely
   disconnected still throws once attempted. Fixed with a resilience pipeline plus a try/catch in
   both cache implementations that treats any failure as a cache miss / no-op - a caching layer
   must never be allowed to become the reason a request fails.
10. **Polly v8's `AddTimeout` is cooperative cancellation only - it cannot forcibly abort a call
    that doesn't observe the token, which StackExchange.Redis's blocking connection wait doesn't.**
    The first fix for bug #9 added `AddTimeout(300ms)` to the pipeline, expecting that to bound
    the wait. It didn't - curling the live app again showed the call still blocking for 5-14 real
    seconds (Redis's own internal timeout), not 300ms, because Polly's timeout only races a
    `Task.Delay` against the callback and returns early; it can't actually interrupt an operation
    that isn't itself cancellation-aware (Polly v8 deliberately removed the old thread-abandoning
    "pessimistic" timeout strategy that could do this, since it leaked resources). The real fix
    was the Redis *client's own* `connectTimeout`/`syncTimeout` settings (set to 1 second in the
    connection string) - only the client's own timeout genuinely bounds a blocking socket
    operation; Polly's timeout is a backstop on top of that, never a substitute for it. Re-verified
    live: register/login now complete in low single-digit seconds with Redis fully unreachable
    (not 500, not 14 seconds), and the circuit breaker opens after a handful of failures so
    further calls in the same outage fail in under 200ms instead of paying even the 1-second
    client timeout each time.
11. **Hangfire's SQL Server storage connects and installs its own schema as soon as it's
    configured** - not lazy the way EF Core's own `DbContext` is - **which happens before this
    app's own `db.Database.MigrateAsync()` call ever runs**, since `AddHangfire(...)` is a service
    registration (necessarily before `builder.Build()`) while the migration only runs after. On a
    genuinely fresh database this meant Hangfire's own connection attempt could fail before the
    schema it needs even exists. Caught by reasoning about the exact same thing
    `05-report-jobs` already found and documented for its own Hangfire setup, not independently
    rediscovered the hard way - fixed the identical way: a throwaway, manually-constructed
    `DbContext` runs the real migration before `AddHangfire(...)` is ever called.
12. **The static `RecurringJob.AddOrUpdate` helper crashed on startup against real SQL Server
    storage** - `System.InvalidOperationException: Current JobStorage instance has not been
    initialized yet`, even though `AddHangfire(...UseSqlServerStorage...)` was already registered.
    Found only by actually running the app (the test suite's `UseInMemoryStorage()` path never hit
    this), confirmed by Hangfire's own exception message, which names the fix directly: use the
    service-based `IRecurringJobManager` (resolved from DI, which genuinely has the configured
    storage) instead of the static `RecurringJob`/`JobStorage.Current` globals, which aren't
    reliably set in every hosting configuration. Re-verified live: the app starts cleanly, the
    recurring job is genuinely registered in SQL Server storage (confirmed via Hangfire's own
    `/hangfire/recurring` page), and the dashboard itself correctly 401s without a JWT and 200s
    with one.
13. **No CORS policy existed at all, found the moment a real browser (not `dotnet test`, not
    curl) called the API from a different origin.** The Angular dev server runs on
    `localhost:4200`, the API on `localhost:5280` — genuinely cross-origin. The very first
    Playwright run of the frontend against the live backend failed at the signup screen with
    `Access to fetch at 'http://localhost:5280/api/tenants' from origin 'http://localhost:4200'
    has been blocked by CORS policy: ... No 'Access-Control-Allow-Origin' header is present`,
    before the backend ever got a chance to accept or reject the request for any auth reason —
    every single API call from the browser was blocked, the backend's 59 backend tests never
    exercise a real browser so this was invisible to the whole test suite. Fixed by registering
    a named CORS policy (`builder.Services.AddCors(...)`, origins read from the new
    `Cors:AllowedOrigins` config section, defaulting to `http://localhost:4200`) and
    `app.UseCors(...)` placed before `UseAuthentication()`/`UseAuthorization()` — re-verified
    live immediately after: the same Playwright run proceeded past signup with zero CORS errors
    in the browser console.
14. **The ticket-detail page offered "Reopen" on a `Resolved` ticket and hid "Close" — exactly
    backwards from what the backend's own `Ticket` aggregate allows**, found by a second,
    deliberately more thorough Playwright pass that actually exercised the full status lifecycle
    (not just Resolve once and stop). Clicking "Reopen" on a Resolved ticket 409'd
    (`Ticket {id} is not closed, so it cannot be reopened` — `Ticket.Reopen()` only accepts
    `Closed`, confirmed by reading the domain entity directly, not guessed from the symptom) and
    the status visibly never changed, with an uncaught `HttpErrorResponse` logged to the browser
    console on top (the global error banner still showed a message — `errorInterceptor` reports
    every non-401 failure — but the `.subscribe()` call in `TicketDetail.reopen()` has no local
    error handler, so RxJS additionally logs the unhandled subscribe error by default). The
    domain truth, read directly from `Ticket.cs`: `Resolve()` only accepts `Open`/`InProgress`,
    `Close()` accepts `Open`/`InProgress`/**`Resolved`**, and `Reopen()` only accepts `Closed` —
    the template's conditionals had `Close` gated to `Open`/`InProgress` only and `Reopen` gated
    to `Closed`/`Resolved` both, the exact inverse of what `Close()`/`Reopen()` actually allow.
    Fixed by correcting the three conditionals to match the aggregate's real transition rules;
    re-verified live with a Playwright run that drives the complete cycle (Open → Resolve →
    Close → Reopen → Open) and asserts the correct button is visible at every single step, not
    just that the final state looks right — this exact regression is now also covered by a
    dedicated `ticket-detail.spec.ts` unit test, so it can't silently return.
15. **The `production` Angular build configuration had no `fileReplacements` entry at all**,
    found while wiring up the Docker build (which needed a *third* configuration, `docker`, and
    that work is what prompted actually checking whether `production` did what it claimed).
    `ng build --configuration production` was silently still importing the *dev*
    `environment.ts` (`apiBaseUrl: 'http://localhost:5280'`), not `environment.prod.ts` — the
    file existed, was correctly named, and was never wired in. Confirmed directly, not assumed:
    grepped the built `main-*.js` bundle and found the literal string `localhost:5280` baked into
    what was supposed to be a deployable production bundle. Fixed by adding the missing
    `fileReplacements` entry to the `production` configuration in `angular.json`; re-verified by
    rebuilding and grepping again — the bundle now contains `api-origin-placeholder` (the correct,
    honest "replace me at real deploy time" value) instead, and a separate grep against the new
    `docker` configuration's own bundle confirmed neither string leaks in there either (empty
    `apiBaseUrl`, as intended for the nginx-reverse-proxied path). Left as originally written,
    this would have shipped a "production" frontend that only ever worked from the laptop it was
    built on.
16. **Azure App Service's Linux runtime stack list doesn't yet include .NET 11 as a built-in,
    code-based deployment option — and Bicep's own validation let this slip through silently,
    where Terraform's didn't.** Both `infra/bicep/main.bicep` and `infra/terraform/main.tf`
    started out deploying the API as code (`linuxFxVersion: 'DOTNETCORE|11.0'` / `application_stack
    { dotnet_version = "11.0" }`), matching the app's real target framework (`net11.0`). `bicep
    build` compiled this with zero complaint — `linuxFxVersion` is just a free-form string to
    Bicep's compiler, so there's no schema to validate it against. Running `terraform validate` on
    the equivalent Terraform resource immediately rejected it: `expected
    site_config.0.application_stack.0.dotnet_version to be one of ["3.1" "5.0" "6.0" "7.0" "8.0"
    "9.0" "10.0"], got 11.0` — the azurerm provider's schema reflects what Azure's platform
    actually, currently supports for code-based deploys, and .NET 11 isn't on that list yet.
    Pinning `10.0` instead would have been factually wrong, not a style choice — the published
    binaries genuinely require the .NET 11 ASP.NET Core runtime, and the app would fail to start
    on real Azure under a 10.0 runtime stack. Fixed by deploying the API as a **container**
    instead, in both tools — a new `infra/bicep/modules/acr.bicep` / `azurerm_container_registry`
    resource, with the App Service pulling via its own managed identity (`AcrPull` role, never an
    admin username/password), running the *exact same image* already built and CI-verified in
    `backend/src/SupportHub.Api/Dockerfile` and `.github/workflows/ci-cd.yml`'s `docker-e2e` job —
    not a new, separately-maintained deployment artifact. Re-verified: `bicep build` still compiles
    clean and `terraform validate`/`terraform fmt -check` both pass against the corrected,
    container-based configuration.

## API reference

| Method | Route | Notes |
|---|---|---|
| POST | `/api/tenants` | Not tenant-scoped (exempt from `X-Tenant-Slug`) — creates a new tenant |
| POST | `/api/auth/register` | Tenant resolved via `X-Tenant-Slug` header (no JWT yet) — first user in a tenant becomes `TenantAdmin`, everyone after that `Agent` |
| POST | `/api/auth/login` \| `/refresh` \| `/revoke` | JWT access + refresh token issuance/rotation/revocation |
| GET | `/api/auth/external-login/{provider}` | Kicks off the Google/GitHub/OIDC redirect — 500s if that provider isn't configured |
| GET | `/api/auth/external-login-callback` | Exchanges a completed external sign-in for the same JWT/refresh pair `/login` issues |
| GET / POST | `/api/customers` | List / create customers — `[Authorize]` |
| DELETE | `/api/customers/{id}` | Soft delete — requires `customers.delete` permission |
| POST | `/api/customers/import` | Excel (.xlsx) import — tolerant of individual bad rows |
| GET / POST | `/api/tickets` | List / create tickets — `[Authorize]` |
| GET | `/api/tickets/{id}` | Single ticket, with comments + attachments |
| POST | `/api/tickets/{id}/comments` | Add a comment |
| POST | `/api/tickets/{id}/resolve` \| `/close` \| `/reopen` | Status transitions |
| DELETE | `/api/tickets/{id}` | Soft delete — requires `tickets.delete` permission |
| POST | `/api/tickets/{id}/attachments` | File upload (multipart) |
| GET | `/api/tickets/{id}/attachments/{attachmentId}` | File download |
| GET | `/api/tickets/export` | CSV export of all tickets |
| GET | `/api/tickets/{id}/report.pdf` | PDF ticket summary report |
| GET | `/api/tickets/search?q=` | Full-text search (SQL-LIKE default, or Elasticsearch if configured) |
| GET | `/api/notifications` | Read-only — see what notifications were actually sent |
| POST | `/graphql` | GraphQL query surface — `tickets`, `ticket(id)`, `customers` — `RequireAuthorization()` |
| GET | `/api/billing/plans` | List the seeded plan catalog (`Pro`, `Enterprise`) — `[Authorize]` |
| GET | `/api/billing/subscription` | This tenant's latest subscription attempt — 404 if still on the free Starter plan |
| POST | `/api/billing/checkout` | Creates a pending subscription + real Stripe Checkout Session — requires `tenant.manage` (`TenantAdmin` only) and an `Idempotency-Key` header |
| POST | `/api/webhooks/stripe` | Stripe's own server-to-server callback — not `[Authorize]`, not tenant-scoped; verified by Stripe signature instead (see "Billing" above) |
| GET | `/hangfire` | Recurring-job dashboard — `RequireAuthorization()` (any valid JWT), see "Queues and background jobs" above for the honest caveat about browser access |

`POST /api/tenants` and every `/api/auth/*` endpoint resolve tenant from an `X-Tenant-Slug`
header (there's no JWT yet). Every other endpoint is `[Authorize]`-protected and derives tenant
**exclusively** from the authenticated JWT's `tenant_id` claim — a header is never trusted for
tenant identity once a JWT exists, see "Authentication, RBAC, and SSO" above for why.
`/api/webhooks/*` and `/hangfire` are the deliberate exceptions to both rules - the former because
it's Stripe calling back, not a tenant's own user; the latter because it's a platform-internal
admin tool, not tenant data at all.

## Running it locally

```bash
cd backend/src/SupportHub.Api
dotnet run
```
Uses SQL Server LocalDB by default (connection string in `appsettings.json`), applies EF Core
migrations on startup, and installs Hangfire's own SQL Server schema (bootstrap-migrated first -
see bug #11). No Redis running is completely fine - every cache operation fails safe and falls
through to the database (see bugs #9-10) - but if you have one locally, it'll be used
automatically at `localhost:6379`. No Azure Service Bus configured is also completely fine - an
in-memory message channel is used instead, fully functional, not a disabled mode. Create a tenant
(`POST /api/tenants`), then register its first user (`POST /api/auth/register` with an
`X-Tenant-Slug` header — becomes `TenantAdmin` automatically), then log in
(`POST /api/auth/login`) to get a JWT for every other endpoint. Swagger (with a "paste your access
token" Bearer auth box) at `/swagger`, GraphQL (Banana Cake Pop IDE) at `/graphql`, the Hangfire
dashboard (needs the same bearer token attached - see "Queues and background jobs" above) at
`/hangfire`, in the browser. Set `OpenTelemetry:UseConsoleExporter` to `true` to see real trace
spans printed to the console for every request.

```bash
cd backend/tests/SupportHub.Tests
dotnet test
```
64 tests, no external dependencies needed — unit tests for the `Ticket` aggregate, Sqlite-backed
tests for multi-tenancy/audit/domain-event behavior, and full HTTP-level integration tests
(`WebApplicationFactory`, in-memory database, `AddDistributedMemoryCache()` instead of Redis,
`UseInMemoryStorage()` for Hangfire) covering every feature above plus the full auth flow
(register/login/refresh/revoke, RBAC enforcement, the cross-tenant-JWT-vs-header isolation proof),
the full billing flow (checkout, idempotency, genuinely Stripe-signed webhook delivery,
invalid-signature rejection, duplicate-event dedup, and the `TenantAdmin`-only enforcement on
checkout), the two caching proofs (deleting the underlying row right after the first call and
confirming a second call still succeeds from cache), the full outbox → dispatcher → in-memory bus
→ consumer → notification pipeline (polled for, since it's now genuinely asynchronous),
`TenantDigestJob.RunAsync()` called directly (bypassing Hangfire's scheduler, same reasoning as
`05-report-jobs`), and the correlation id header round-trip, including file upload/download
byte-for-byte round-tripping, CSV quoting, Excel import error handling, real PDF generation, real
notification delivery, and the GraphQL DI-scope fix.

To exercise checkout against a *real* Stripe account: create a free test-mode account, set
`Stripe:SecretKey`/`Stripe:WebhookSecret` (via user secrets, not `appsettings.json`), and use the
[Stripe CLI](https://docs.stripe.com/stripe-cli) (`stripe listen --forward-to localhost:5280/api/webhooks/stripe`)
to forward real webhook events to this running app locally.

### Frontend

```bash
cd frontend
npm install
npm start      # ng serve, http://localhost:4200
```
Expects the backend running at `http://localhost:5280` (`src/environments/environment.ts`). Sign
up a new tenant at `/signup` (creates the tenant + its first `TenantAdmin` user in one flow), or
log in an existing one at `/login`.

```bash
cd frontend
npm test       # ng test, Vitest - no browser/Docker needed
```
8 tests: the JWT-claim decode/normalize utility (single-claim-vs-array-claim shape, malformed
tokens), the `App` root component, and `ticket-detail.spec.ts`'s three-case coverage of exactly
which action button (Resolve/Close/Reopen) is correct for each ticket status — the dedicated
regression test for bug #14.

### Docker (full stack)

```bash
docker compose up --build
```
Builds and starts everything: `sqlserver`, `redis`, `elasticsearch`, the `api` (port `8080`,
Swagger at `/swagger`, waits on `sqlserver`'s healthcheck before starting), and the `frontend`
(port `8081`, nginx reverse-proxying `/api`/`/graphql`/`/hangfire`/`/health` to `api` on the same
origin — open `http://localhost:8081` and sign up, no CORS config needed for this path at all).
**Not run in this environment — no Docker here** (see "Docker" above for exactly what was and
wasn't possible to verify without it).

### End-to-end tests

```bash
cd e2e
npm install
npx playwright install chromium
```
Against `ng serve` + `dotnet run` (both already running on their default ports):
```bash
npx playwright test
```
Against the Docker stack (`docker compose up` already running):
```bash
E2E_BASE_URL=http://localhost:8081 npx playwright test
```
7 tests, ~5 seconds, real Chromium — see "CI/CD" above for exactly what each one covers.

## What's verified live vs. not

| Feature | Verified | Not yet verified |
|---|---|---|
| Multi-tenancy, soft delete, audit log, domain events | Sqlite-backed tests + live run against real SQL Server (full ticket lifecycle, cross-tenant isolation, notification delivery) | — |
| File attachments | Byte-for-byte round trip (local disk) via real HTTP upload/download | Azure Blob Storage implementation itself — no Azure account connected |
| Excel import / CSV export | Real `.xlsx` built with ClosedXML round-tripped through the real import endpoint; CSV quoting of commas/quotes verified | — |
| PDF reports | Real `%PDF`-header output confirmed, generated via a real HTTP request | Visual layout/rendering quality (not opened in a PDF viewer during this build) |
| Notifications | Real end-to-end flow: close a ticket → domain event → handler → `NotificationRecord` row, queryable via the API | Real email/SMS/push delivery — simulated by design, no provider account connected |
| Search (SQL fallback) | Case-insensitive substring match, tenant-isolated, verified via real HTTP requests | — |
| Search (Elasticsearch) | Compiles against the real installed client package | Actual indexing/query behavior — no Docker/Elasticsearch instance in this environment |
| GraphQL | Real query execution verified live against real SQL Server, after fixing the DI-scope bug | Mutations (deliberately REST-only, not attempted) |
| JWT auth + RBAC | Full register → login → protected-endpoint → refresh → revoke flow, verified live against real SQL Server (not just the in-memory test host) — includes the cross-tenant JWT-vs-header isolation proof and role-based 403 on delete | — |
| SSO (Google/GitHub/OIDC) | The unregistered-provider failure mode verified live (500 with an explicit, actionable error — confirmed exactly matches `01-auth-rbac`'s own documented behavior); the account-linking logic (`ExternalLoginService`) is unit-tested directly with simulated claims | A full real OAuth consent-screen round trip — needs a real registered Google/GitHub/Keycloak app, not available in this environment |
| Billing — checkout, idempotency, RBAC enforcement | Full flow tested end to end; `GET /api/billing/plans` and the Stripe-configuration health check verified live against real SQL Server with no Stripe key configured (this is exactly what caught bug #8) | A real Stripe Checkout Session itself — no Stripe account connected in this environment |
| Billing — webhook signature verification | Verified with genuinely Stripe-signed payloads (`EventUtility.GenerateSignatureHeader`, Stripe's own test helper) for both the valid and invalid-signature cases, plus duplicate-event dedup | A real webhook delivered by Stripe's own servers — needs the Stripe CLI or a live account forwarding real events |
| Billing — Polly resilience pipeline | Pipeline registered and compiles against the real `Microsoft.Extensions.Http.Resilience` package, same configuration proven to work in `08-payments-webhooks`'s own `StripeResilienceTests` | Triggering an actual retry/circuit-break against real Stripe traffic — no live account to generate real 429/5xx responses against |
| Caching — cache-aside correctness | Proven, not assumed: dedicated tests delete the underlying DB row right after the first call and confirm a second call still succeeds from cache | — |
| Caching — resilience when Redis is unreachable | **Fully live-verified, and this is what found bugs #9-10**: ran the real app with zero Redis anywhere in this environment, confirmed `register`/`login` crashed with a real `RedisConnectionException` before the fix, confirmed the fix survives (register/login succeed in low single-digit seconds, then under 200ms once the circuit opens) after it | A real Redis instance actually serving cached data end-to-end — no Redis/Docker in this environment, only the fail-safe-when-absent path was exercised live |
| Outbox → message bus → consumer pipeline | **Fully end to end**: a dedicated test runs a real checkout + a genuinely Stripe-signed webhook, then polls `/api/notifications` until the welcome message appears, proving the whole chain actually delivers through the in-memory bus | The real Azure Service Bus implementation — no Azure Service Bus namespace connected in this environment, same category as Elasticsearch/Azure Blob |
| Hangfire (dashboard, recurring job registration, startup against real SQL Server) | **Fully live-verified, and this is what found bugs #11-12**: ran the real app against real SQL Server LocalDB from a fresh database, confirmed the dashboard 401s without a JWT and 200s with one, confirmed the recurring job is genuinely registered in SQL Server storage (`/hangfire/recurring`) | A real `Cron.Daily` firing on its own schedule - `TenantDigestJob.RunAsync()` is verified directly instead, which is what actually proves the job's own logic |
| OpenTelemetry tracing | **Fully live-verified**: ran the app with a real console exporter and confirmed genuine `Activity` spans print for real HTTP requests, with correct `service.name`/`http.route`/status code and a real W3C trace id | OTLP export to a real collector (Jaeger, Azure Monitor, etc.) — no collector running in this environment |
| OpenTelemetry metrics | Runtime instrumentation confirmed live (real `dotnet.exceptions` counts observed reacting to the Redis circuit-breaker activity); business counters (`SupportHubMetrics`) are exercised by every ticket/billing test but not independently asserted on | The periodic metrics console/OTLP export itself (default ~60s flush interval) — not waited out live in this environment |
| Correlation IDs | **Fully live-verified**: sent a custom `X-Correlation-Id`, confirmed it round-trips in the response header, and confirmed that exact request's log line carries both that correlation id and the real matching OpenTelemetry trace id | — |
| Frontend — auth, tickets, customers, billing UI | **Fully live-verified with a real headless-Chromium Playwright script against both the real running backend and frontend** (not the scaffolded test host, not manual clicking): signup → login redirect → create customer → create ticket → search → comment → attachment upload/download → PDF report → CSV export → the full Resolve/Close/Reopen lifecycle → delete customer → logout — this is what found bugs #13 and #14 | A real OAuth consent screen for SSO login from the frontend (same caveat as the backend's own SSO row) |
| Frontend — CORS | **Fully live-verified**: confirmed the pre-fix failure mode directly (`No 'Access-Control-Allow-Origin' header`, every request blocked) and confirmed the fix with a clean Playwright run afterward | A real deployed origin (Azure Static Web App) calling the real deployed API — not deployed yet |
| Frontend — checkout | Honest degraded-mode message ("Checkout could not reach Stripe") verified live against the real backend with no Stripe key configured | A real Stripe-hosted checkout redirect — no Stripe account connected, same caveat as the backend's own billing row |
| Frontend — production/docker build configs | **Fully verified, and this is what found bug #15**: grepped the built bundle for each of the three configurations (`development`/`production`/`docker`) and confirmed each one embeds exactly the environment file it's supposed to, not the dev default | A real browser loading the `docker`-configuration bundle through nginx's reverse proxy — no Docker in this environment |
| Docker (`backend` + `frontend` Dockerfiles, `docker-compose.yml`) | The exact commands each Dockerfile runs (`dotnet restore`/`publish -c Release`, `npm ci`, `ng build --configuration docker`) all run directly on the host and confirmed to succeed; the compose file's YAML syntax and env var shapes checked with a YAML parser | Actually building the images or running the compose stack — no Docker in this environment at all; will be exercised for real by the `docker-e2e` CI job on first push |
| `e2e/` Playwright suite | **Fully live-verified against a real running stack**: all 7 tests pass against `ng serve` + `dotnet run` on this host (~5s) | Running against the actual docker-compose stack (same spec, `E2E_BASE_URL` swapped) — no Docker here; this is exactly what the CI `docker-e2e` job exists to do |
| CI/CD — `backend-test` / `frontend-test` jobs | Every command in both jobs (`dotnet restore`/`format`/`build`/`test`/`publish`, `npm ci`/`test`/`build`) run directly on this host first, individually, and confirmed to succeed before being put in the workflow | The workflow file actually executing on GitHub's runners — not pushed yet |
| CI/CD — `docker-e2e` job | The workflow YAML parses correctly and every step's underlying command was verified in isolation (Docker build commands via direct `dotnet publish`/`npm ci`/`ng build`, the e2e suite against the equivalent dev-server stack) | The job itself running — needs GitHub's Docker-equipped runners, not available in this environment |
| CI/CD — `deploy-staging` / `promote-to-production` jobs | YAML structure matches this portfolio's own already-proven OIDC convention (`cloud projects/01-report-jobs`) | Actually deploying anything — no Azure account/`az` CLI in this environment to provision the IaC below against |
| IaC — Bicep (`infra/bicep/`) | `bicep build main.bicep` compiles clean, zero errors/warnings, with the standalone `bicep.exe` CLI (no installer needed) | Actually deploying — no Azure account/`az` CLI in this environment; `bicep build` catches syntax/schema mistakes, not Azure-side rejections |
| IaC — Terraform (`infra/terraform/`) | **`terraform init` + `terraform validate` + `terraform fmt -check` all pass against the real `azurerm` provider (4.81.0) — and this is exactly what caught bug #16** (a real deployment blocker Bicep's own looser validation missed entirely) | `terraform plan`/`apply` — need real Azure credentials this environment doesn't have |

## Tools, packages & software

**Software & runtime**

| Item | Version | Why it's used |
|---|---|---|
| .NET SDK / ASP.NET Core | `net11.0` | Builds and runs the API |
| SQL Server LocalDB | Local dev | Primary datastore |
| Elasticsearch | Not run (no Docker) | Real full-text search, once `Elasticsearch:Uri` is configured |
| Redis | Not run (no Docker) | Distributed cache — the app runs correctly without it (see bugs #9-10); real caching behavior itself isn't exercised live here |
| Azure Service Bus | Not connected (no Azure account) | Message bus for the outbox pattern — a fully functional in-memory channel is used instead, exercised by every test |
| Docker / Docker Compose | Not available in this environment | Containerizes the full stack (`backend`/`frontend` Dockerfiles + `docker-compose.yml`) — written and host-verified command-by-command, not build/run-verified, see "Docker" above |

**Backend packages**

| Package | Version | Why it's used |
|---|---|---|
| `Microsoft.EntityFrameworkCore.SqlServer` | `11.0.1` | Primary database provider |
| `Microsoft.EntityFrameworkCore.InMemory` | `11.0.1` | Testing environment |
| `Microsoft.EntityFrameworkCore.Design` | `11.0.1` | EF Core CLI tooling |
| `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore` | `11.0.1` | `/health` DB check |
| `Serilog.AspNetCore` | `11.0.1` | Structured logging |
| `Swashbuckle.AspNetCore` | `11.0.1` | Swagger UI |
| `Azure.Storage.Blobs` | `12.30.2` | Attachment storage — Blob Storage path |
| `ClosedXML` | `0.105.1` | Excel (.xlsx) import — MIT licensed |
| `QuestPDF` | `2026.9.2` | PDF report generation — Community license (free under $1M annual revenue, covers this personal project; verified directly against its 2026 relicensing, not assumed from an older MIT-era recollection) |
| `Elastic.Clients.Elasticsearch` | `9.6.2` | Official Elastic client — Apache 2.0 |
| `HotChocolate.AspNetCore` | `16.8.3` | GraphQL server — MIT licensed (verified directly, given this portfolio's prior experience with a different library's 2025 relicensing) |
| `Microsoft.AspNetCore.Authentication.JwtBearer` | `11.0.1` | JWT bearer authentication |
| `Microsoft.AspNetCore.Authentication.Google` / `AspNet.Security.OAuth.GitHub` / `Microsoft.AspNetCore.Authentication.OpenIdConnect` | `11.0.1` each | SSO — Google, GitHub, and the generic OIDC handler shared by Keycloak/Entra ID |
| `BCrypt.Net-Next` | `4.2.0` | Password hashing |
| `Stripe.net` | `53.3.0` | Official Stripe .NET SDK — real Checkout Sessions + webhook signature verification |
| `Microsoft.Extensions.Http.Resilience` | `11.1.0` | Polly-based retry/circuit-breaker/timeout pipeline for the outbound Stripe `HttpClient` |
| `Microsoft.Extensions.Caching.StackExchangeRedis` | `11.0.1` | `IDistributedCache` backed by Redis |
| `Microsoft.Extensions.Resilience` | `11.1.0` | Non-HTTP Polly resilience pipeline (circuit breaker + timeout) for cache operations |
| `Azure.Messaging.ServiceBus` | `7.21.0` | Official Azure Service Bus SDK — real message publishing/consumption |
| `Hangfire.AspNetCore` / `Hangfire.SqlServer` / `Hangfire.InMemory` | `1.8.25` / `1.8.25` / `1.0.0` | Recurring job scheduler, dashboard, SQL Server-backed storage (in-memory for tests) |
| `OpenTelemetry.Extensions.Hosting` | `1.22.0` | OpenTelemetry SDK wiring (`AddOpenTelemetry()`) |
| `OpenTelemetry.Instrumentation.AspNetCore` / `.Http` / `.Runtime` | `1.22.0` each | Auto-instrumentation for incoming requests, outbound HTTP calls, and .NET runtime metrics |
| `OpenTelemetry.Exporter.OpenTelemetryProtocol` / `.Console` | `1.22.0` each | OTLP export (ready to connect) / console export (local-dev opt-in) |

**Backend testing packages**

| Package | Version | Why it's used |
|---|---|---|
| `xunit` / `xunit.runner.visualstudio` | `2.9.3` / `3.1.4` | Test runner |
| `FluentAssertions` | `7.2.0` | Readable assertions |
| `Microsoft.NET.Test.Sdk` | `17.14.1` | Test platform |
| `Microsoft.AspNetCore.Mvc.Testing` | `11.0.1` | Full HTTP-level integration tests |
| `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.1` | A real relational engine for multi-tenancy/audit tests — InMemory doesn't enforce what these tests need to prove |
| `ClosedXML` | `0.105.1` | Building real test `.xlsx` files in-memory |
| `coverlet.collector` | `6.0.4` | Code coverage |

**Frontend packages**

| Package | Version | Why it's used |
|---|---|---|
| `@angular/core` / `common` / `compiler` / `forms` / `platform-browser` / `router` | `^22.3.0` | Angular, zoneless — signals for state, standalone components, `@for`/`@if` control flow |
| `rxjs` | `~7.8.0` | `HttpClient` observables, the `switchMap`-chained signup flow, the silent-refresh-then-retry interceptor |
| `@angular/cli` / `@angular/build` | `^22.3.2` | Build tooling (esbuild-based) |
| `vitest` | `^5.0.0` | Angular 22's own default test runner (replaces Karma) — no browser/Docker needed, runs against `jsdom` |

The original browser verification that found bugs #13 and #14 used a one-off Playwright script
run outside this repo; it's since been rewritten as `e2e/tests/core-flow.spec.ts`, a real, checked-
in, repeatable test suite — see "CI/CD" above.

**`e2e/` packages**

| Package | Version | Why it's used |
|---|---|---|
| `@playwright/test` | `^1.49.0` | Drives a real Chromium browser against the real running app — the only way to catch bugs like #13/#14, which are invisible to both the backend's `WebApplicationFactory` tests and the frontend's own Vitest/jsdom tests |

**CI/CD**

| Tool | Why it's used |
|---|---|
| GitHub Actions | `.github/workflows/ci-cd.yml` — build/test/docker/e2e on every push/PR; staging/production deploy on `main` |
| `aquasecurity/trivy-action` | Container vulnerability scanning for both built images (report-only) |
| `azure/login` (OIDC) | Passwordless Azure authentication for the deploy jobs — no publish profiles, no long-lived secrets, matching `cloud projects/01-report-jobs`'s own established convention |

**Infrastructure as Code**

| Tool | Version | Why it's used |
|---|---|---|
| Bicep CLI | `0.50.24` | Compiles/validates `infra/bicep/main.bicep` — standalone binary, no installer, same bypass this portfolio's `cloud projects` leg already established |
| Terraform CLI | `1.14.0` | `init`/`validate`/`fmt` for `infra/terraform/` — same standalone-binary approach |
| `hashicorp/azurerm` provider | `4.81.0` | Every Azure resource in the Terraform config — its schema validation is what actually caught bug #16 |
| `hashicorp/random` provider | `3.9.1` | The 8-char suffix every globally-unique resource name (storage account, Key Vault, SQL server, Redis, Service Bus, ACR) is built from |
