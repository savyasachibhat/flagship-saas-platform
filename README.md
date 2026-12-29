# Project 11 — SupportHub (Multi-Tenant SaaS Platform)

A multi-tenant customer support ticketing backend. This is project 11 of the [backend portfolio](../ROADMAP.md) — added after the original 10 projects and two production-hardening passes, in response to a final gap-check covering multi-tenancy, common SaaS business features, search, DDD, and GraphQL. See `../ROADMAP.md`'s "Remaining gap-check topics" section for how this project's scope was decided (and why the other items from that gap-check — SSO, SQL depth, gRPC/saga, frontend production topics, language internals — live elsewhere, not here).

**Multi-tenancy is the architectural spine, not one feature among many.** Every other topic bundled into this project is framed as "what a tenant's support team actually needs": file attachments on tickets, Excel import of a customer list, a CSV export and a PDF report for a manager, email notifications when a ticket closes, an audit trail of who did what, search across a tenant's own tickets, and a GraphQL query surface for an admin dashboard. None of these are bolted on for coverage's sake — a real multi-tenant SaaS support product needs all of them.

## What this project demonstrates

- **Multi-tenancy**: shared-schema isolation via a generic, reflection-driven EF Core global query filter — verified against a real relational engine (Sqlite, not EF Core's InMemory provider) that it's genuinely fail-closed (no tenant resolved = no data, never every tenant's data)
- **DDD tactical patterns**: `Ticket` as a real aggregate root with behavior-rich methods and domain events, strongly-typed ids, a validated value object, child entities reachable only through their aggregate
- **A hand-rolled domain event dispatcher** (not MediatR — already demonstrated in `10-microservices`, for portfolio breadth) and a from-scratch EF Core `SaveChangesInterceptor` pipeline: automatic audit logging, soft delete, domain-event dispatch after commit
- **Common SaaS business features**: file attachments (local-disk / Azure Blob), Excel import (ClosedXML) tolerant of bad rows, CSV export with real quoting, PDF reports (QuestPDF), simulated email/SMS/push notifications, audit logs, soft deletes
- **Search**: a real, tested SQL-based default plus an Elasticsearch implementation (written, not live-verified — no Docker here)
- **GraphQL** (HotChocolate) alongside the REST API, as a complementary query style, not a replacement
- **Five genuine bugs found and fixed before/while shipping**, not just features that happened to work — see "Real bugs found" below

## Architecture

```
11-saas-platform/
  backend/
    src/SupportHub.Api/
      Domain/
        Abstractions/     Entity<TId>, AggregateRoot<TId>, IDomainEvent, ITenantScoped, ISoftDeletable
        Entities/          Tenant, Customer, Ticket (aggregate root), TicketComment, TicketAttachment,
                            AuditLogEntry, NotificationRecord
        ValueObjects/      TenantId, TicketId, CustomerId, EmailAddress, TicketStatus, TicketPriority
        Events/            TicketCreated/Resolved/Closed/Reopened/CommentAdded/EscalatedDomainEvent
      Application/
        Abstractions/      ICurrentTenantService, ICurrentUserService, IDomainEventHandler<T>,
                            IDomainEventDispatcher, INotificationSender, ITicketSearchIndex
        Notifications/     TicketClosedNotificationHandler, TicketEscalatedNotificationHandler
      Infrastructure/
        Persistence/       SupportHubDbContext, Audit/SoftDelete/DomainEventDispatch interceptors
        Tenancy/           CurrentTenantService, CurrentUserService
        Storage/           IAttachmentStorage - local disk (default) / Azure Blob
        ImportExport/      CustomerExcelImporter (ClosedXML), TicketCsvExporter (hand-written)
        Pdf/               TicketReportPdfGenerator (QuestPDF)
        Notifications/     SimulatedNotificationSender
        Search/            SqlLikeTicketSearchIndex (default) / ElasticsearchTicketSearchIndex
        BackgroundJobs/     TicketEscalationSweepService
      GraphQL/             Query, Types/ - read-only, alongside the REST API
      Controllers/         Tenants, Customers, Tickets, Notifications
      Middleware/          TenantResolutionMiddleware
    tests/SupportHub.Tests/
      Domain/              TicketTests - pure unit tests, no database
      Infrastructure/      MultiTenancyIsolationTests, AuditAndDomainEventTests (Sqlite)
      Integration/         Full HTTP-level tests via WebApplicationFactory
  docker-compose.yml       Elasticsearch, for the search feature specifically (not run - no Docker)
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

## Real bugs found (not just features that happened to work)

Five genuine bugs, each found by actually running something and checking, not by assuming a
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

## API reference

| Method | Route | Notes |
|---|---|---|
| POST | `/api/tenants` | Not tenant-scoped (exempt from `X-Tenant-Slug`) — creates a new tenant |
| GET / POST | `/api/customers` | List / create customers |
| DELETE | `/api/customers/{id}` | Soft delete |
| POST | `/api/customers/import` | Excel (.xlsx) import — tolerant of individual bad rows |
| GET / POST | `/api/tickets` | List / create tickets |
| GET | `/api/tickets/{id}` | Single ticket, with comments + attachments |
| POST | `/api/tickets/{id}/comments` | Add a comment |
| POST | `/api/tickets/{id}/resolve` \| `/close` \| `/reopen` | Status transitions |
| DELETE | `/api/tickets/{id}` | Soft delete |
| POST | `/api/tickets/{id}/attachments` | File upload (multipart) |
| GET | `/api/tickets/{id}/attachments/{attachmentId}` | File download |
| GET | `/api/tickets/export` | CSV export of all tickets |
| GET | `/api/tickets/{id}/report.pdf` | PDF ticket summary report |
| GET | `/api/tickets/search?q=` | Full-text search (SQL-LIKE default, or Elasticsearch if configured) |
| GET | `/api/notifications` | Read-only — see what notifications were actually sent |
| POST | `/graphql` | GraphQL query surface — `tickets`, `ticket(id)`, `customers` |

Every endpoint except `POST /api/tenants` requires an `X-Tenant-Slug` header. An optional
`X-User-Name` header attributes audit log entries (defaults to `"anonymous"`).

## Running it locally

```bash
cd backend/src/SupportHub.Api
dotnet run
```
Uses SQL Server LocalDB by default (connection string in `appsettings.json`), applies migrations and
seeds nothing automatically — create your first tenant via `POST /api/tenants`. Swagger at
`/swagger`, GraphQL (Banana Cake Pop IDE) at `/graphql` in the browser.

```bash
cd backend/tests/SupportHub.Tests
dotnet test
```
41 tests, no external dependencies needed — unit tests for the `Ticket` aggregate, Sqlite-backed
tests for multi-tenancy/audit/domain-event behavior, and full HTTP-level integration tests
(`WebApplicationFactory`, in-memory database) covering every feature above, including file
upload/download byte-for-byte round-tripping, CSV quoting, Excel import error handling, real PDF
generation, real notification delivery, and the GraphQL DI-scope fix.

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

## Tools, packages & software

**Software & runtime**

| Item | Version | Why it's used |
|---|---|---|
| .NET SDK / ASP.NET Core | `net11.0` | Builds and runs the API |
| SQL Server LocalDB | Local dev | Primary datastore |
| Elasticsearch | Not run (no Docker) | Real full-text search, once `Elasticsearch:Uri` is configured |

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
