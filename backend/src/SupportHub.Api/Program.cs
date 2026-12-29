using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Hangfire;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Polly;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Application.Billing;
using SupportHub.Api.Application.Notifications;
using SupportHub.Api.Authorization;
using SupportHub.Api.Domain.Events;
using SupportHub.Api.Infrastructure.Caching;
using SupportHub.Api.Infrastructure.DomainEvents;
using SupportHub.Api.Infrastructure.Identity;
using SupportHub.Api.Infrastructure.Identity.Options;
using SupportHub.Api.Infrastructure.Messaging;
using SupportHub.Api.Infrastructure.Messaging.Options;
using SupportHub.Api.Infrastructure.Notifications;
using SupportHub.Api.Infrastructure.Observability;
using SupportHub.Api.Infrastructure.Payments;
using SupportHub.Api.Infrastructure.Payments.Options;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Infrastructure.Storage;
using SupportHub.Api.Infrastructure.Tenancy;
using SupportHub.Api.Middleware;
using Serilog;

// Community license: free for individuals/orgs under $1M annual revenue (covers this personal
// portfolio project) - required since QuestPDF 2023's relicensing away from plain MIT. Must be
// set before the first GeneratePdf() call, so it happens here rather than inside
// TicketReportPdfGenerator itself.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, loggerConfig) =>
{
    loggerConfig
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("ServiceName", "SupportHub.Api")
        .MinimumLevel.Information()
        .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
        .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
        .WriteTo.Console(
            outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [{ServiceName}] [Corr:{CorrelationId}] [Trace:{TraceId}] {Message:lj}{NewLine}{Exception}");
});

var isTesting = builder.Environment.IsEnvironment("Testing");
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

if (!isTesting)
{
    // Must happen before AddHangfire(...UseSqlServerStorage...) below - Hangfire connects and
    // installs its own schema as soon as it's configured, which is NOT lazy the way EF Core's own
    // DbContext is, and happens as part of this builder.Services call, before this app's own
    // later db.Database.MigrateAsync() (which only runs after app.Build()) has had a chance to
    // run. If the database doesn't exist yet at this point, Hangfire's connection attempt fails.
    // A throwaway, manually-constructed DbContext (DI isn't built yet) does the real migration
    // early enough - same fix 05-report-jobs' own Hangfire setup already needed and documented.
    try
    {
        using var bootstrapContext = new SupportHubDbContext(
            new DbContextOptionsBuilder<SupportHubDbContext>().UseSqlServer(connectionString).Options,
            new CurrentTenantService());
        bootstrapContext.Database.Migrate();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Warning: could not migrate the database before startup: {ex.Message}");
    }
}

builder.Services.AddHttpContextAccessor();
builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

// The Angular dev server (localhost:4200) and the deployed Static Web App origin are different
// origins from this API, so every fetch from the frontend is cross-origin - confirmed live: with
// no CORS policy at all, the browser blocked even the pre-auth GET /api/tenants call with "No
// 'Access-Control-Allow-Origin' header is present", before the frontend ever got a chance to send
// a request the backend itself would've rejected for any auth reason. AllowCredentials isn't
// needed - the frontend sends the JWT as an Authorization header, not a cookie.
const string FrontendCorsPolicy = "Frontend";
var allowedCorsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddPolicy(FrontendCorsPolicy, policy =>
        policy.WithOrigins(allowedCorsOrigins).AllowAnyHeader().AllowAnyMethod());
});

// OpenTelemetry - ready to connect, not pre-connected, same pattern as every other optional
// integration here: OTLP export only turns on once an endpoint is actually configured, and the
// console exporter is an opt-in local-dev convenience. Ported from 10-microservices, where the
// same tracing+metrics shape is proven across all 5 services.
var otlpEndpoint = builder.Configuration["OpenTelemetry:OtlpEndpoint"];
var useConsoleExporter = builder.Configuration.GetValue<bool>("OpenTelemetry:UseConsoleExporter");
builder.Services.AddMetrics();
builder.Services.AddSingleton<SupportHubMetrics>();
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("SupportHub.Api"))
    .WithTracing(tracing =>
    {
        tracing
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation();

        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            tracing.AddOtlpExporter(opt => opt.Endpoint = new Uri(otlpEndpoint));
        }

        if (useConsoleExporter)
        {
            tracing.AddConsoleExporter();
        }
    })
    .WithMetrics(metrics =>
    {
        metrics
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddRuntimeInstrumentation()
            .AddMeter(SupportHubMetrics.MeterName);

        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            metrics.AddOtlpExporter(opt => opt.Endpoint = new Uri(otlpEndpoint));
        }

        if (useConsoleExporter)
        {
            metrics.AddConsoleExporter();
        }
    });

// Scoped: one CurrentTenantService/CurrentUserService instance per request, set once by
// TenantResolutionMiddleware and read by SupportHubDbContext's global query filters and
// AuditSaveChangesInterceptor for the rest of that same request.
builder.Services.AddScoped<CurrentTenantService>();
builder.Services.AddScoped<ICurrentTenantService>(sp => sp.GetRequiredService<CurrentTenantService>());
builder.Services.AddScoped<CurrentUserService>();
builder.Services.AddScoped<ICurrentUserService>(sp => sp.GetRequiredService<CurrentUserService>());

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
    ?? throw new InvalidOperationException("Missing 'Jwt' configuration section.");

builder.Services.Configure<ExternalAuthOptions>(builder.Configuration.GetSection(ExternalAuthOptions.SectionName));
var externalAuthOptions = builder.Configuration.GetSection(ExternalAuthOptions.SectionName).Get<ExternalAuthOptions>()
    ?? new ExternalAuthOptions();

builder.Services.AddScoped<IPasswordHasher, PasswordHasher>();
builder.Services.AddSingleton<ITokenService, TokenService>();
builder.Services.AddScoped<IExternalLoginService, ExternalLoginService>();

builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(Policies.CanDeleteTickets, p => p.Requirements.Add(new PermissionRequirement(Permissions.TicketsDelete)));
    options.AddPolicy(Policies.CanDeleteCustomers, p => p.Requirements.Add(new PermissionRequirement(Permissions.CustomersDelete)));
    options.AddPolicy(Policies.CanManageTenant, p => p.Requirements.Add(new PermissionRequirement(Permissions.TenantManage)));
});

// JwtBearer stays the one real authentication scheme for protecting normal API endpoints - the
// external-provider schemes below only ever write to a short-lived ExternalCookie, which never
// authenticates a protected endpoint on its own. See AuthController.ExternalLoginCallback for
// how an external sign-in still ends up producing a real JWT.
var authBuilder = builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SecretKey)),
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    })
    .AddCookie(AuthSchemes.ExternalCookie, options =>
    {
        options.Cookie.Name = "SupportHub.ExternalLogin";
    });

// Ready to connect, not pre-connected (same pattern as Blob Storage/Elasticsearch config above) -
// each provider is only registered once its own credentials are actually configured, so a blank
// appsettings.json doesn't produce a provider that's wired up but guaranteed to fail.
if (!string.IsNullOrEmpty(externalAuthOptions.Google.ClientId))
{
    authBuilder.AddGoogle(AuthSchemes.Google, options =>
    {
        options.SignInScheme = AuthSchemes.ExternalCookie;
        options.ClientId = externalAuthOptions.Google.ClientId;
        options.ClientSecret = externalAuthOptions.Google.ClientSecret;
    });
}

if (!string.IsNullOrEmpty(externalAuthOptions.GitHub.ClientId))
{
    authBuilder.AddGitHub(AuthSchemes.GitHub, options =>
    {
        options.SignInScheme = AuthSchemes.ExternalCookie;
        options.ClientId = externalAuthOptions.GitHub.ClientId;
        options.ClientSecret = externalAuthOptions.GitHub.ClientSecret;
        // GitHub's /user endpoint only returns a private email if this scope is explicitly
        // granted - without it ExternalLoginService falls back to a synthetic placeholder email.
        options.Scope.Add("user:email");
    });
}

if (!string.IsNullOrEmpty(externalAuthOptions.Oidc.Authority))
{
    authBuilder.AddOpenIdConnect(AuthSchemes.Oidc, externalAuthOptions.Oidc.DisplayName, options =>
    {
        options.SignInScheme = AuthSchemes.ExternalCookie;
        options.Authority = externalAuthOptions.Oidc.Authority;
        options.ClientId = externalAuthOptions.Oidc.ClientId;
        options.ClientSecret = externalAuthOptions.Oidc.ClientSecret;
        options.ResponseType = "code";
        options.SaveTokens = true;
        // Both Keycloak and Microsoft Entra ID are standards-compliant OIDC providers - the same
        // generic handler and config shape works for either, only Authority/ClientId/
        // ClientSecret above actually differ.
    });
}

builder.Services.AddScoped<AuditSaveChangesInterceptor>();
builder.Services.AddSingleton<SoftDeleteSaveChangesInterceptor>();
builder.Services.AddScoped<DomainEventDispatchInterceptor>();
builder.Services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();

// Simulated (writes a real NotificationRecord, no real email/SMS/push provider connected - see
// INotificationSender's own doc comment). Each handler reacts to exactly one domain event type;
// both create their own DI scope before touching the database, never the DbContext instance
// that's still mid-SaveChangesAsync - see SimulatedNotificationSender's doc comment for the
// infinite-recursion bug this specifically avoids.
builder.Services.AddScoped<INotificationSender, SimulatedNotificationSender>();
builder.Services.AddScoped<IDomainEventHandler<TicketClosedDomainEvent>, TicketClosedNotificationHandler>();
builder.Services.AddScoped<IDomainEventHandler<TicketEscalatedDomainEvent>, TicketEscalatedNotificationHandler>();

// Ready-to-connect, same pattern as attachment storage and Blob config - the SQL-LIKE fallback
// is a real, working, tested search path with zero extra infrastructure; Elasticsearch takes
// over once a URI is actually configured, for real full-text relevance ranking at a scale SQL
// LIKE stops being a good fit at.
var elasticsearchUri = builder.Configuration["Elasticsearch:Uri"];
if (!string.IsNullOrEmpty(elasticsearchUri))
{
    builder.Services.AddSingleton(new Elastic.Clients.Elasticsearch.ElasticsearchClient(new Uri(elasticsearchUri)));
    builder.Services.AddScoped<ITicketSearchIndex, SupportHub.Api.Infrastructure.Search.ElasticsearchTicketSearchIndex>();
}
else
{
    builder.Services.AddScoped<ITicketSearchIndex, SupportHub.Api.Infrastructure.Search.SqlLikeTicketSearchIndex>();
}

// Not registered during Testing - the sweep's own logic is a thin wrapper around
// Ticket.EscalateIfOverdue, already covered directly by TicketTests; running a real 60-second
// timer inside the test host would only add test-suite wall-clock time and cross-test timing
// flakiness without adding real coverage.
if (!isTesting)
{
    builder.Services.AddHostedService<SupportHub.Api.Infrastructure.BackgroundJobs.TicketEscalationSweepService>();
}

builder.Services.AddDbContext<SupportHubDbContext>((sp, options) =>
{
    if (isTesting)
    {
        var testDatabaseName = builder.Configuration["TestDatabaseName"] ?? Guid.NewGuid().ToString();
        options.UseInMemoryDatabase(testDatabaseName);
    }
    else
    {
        // QuerySplittingBehavior.SplitQuery as the explicit default - confirmed live that EF
        // Core's "no QuerySplittingBehavior has been configured" warning is a *model-level*
        // check, logged once at startup if the model has any entity with 2+ collection
        // navigations (Ticket's Comments + Attachments) and no default is set - NOT a per-query
        // warning. Adding .AsSplitQuery() to every individual query in TicketsController (which
        // is still worth doing, for the same reason explained there) did not suppress this on
        // its own; only setting the global default here did, verified by re-running the app and
        // confirming the warning is actually gone from the startup log, not just assumed fixed
        // after the first attempt.
        options.UseSqlServer(connectionString, sqlServerOptions =>
            sqlServerOptions.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
    }

    // Interceptors resolved from DI (not `new`'d here) so AuditSaveChangesInterceptor's own
    // dependency on ICurrentUserService gets the real, per-request scoped instance.
    options.AddInterceptors(
        sp.GetRequiredService<AuditSaveChangesInterceptor>(),
        sp.GetRequiredService<SoftDeleteSaveChangesInterceptor>(),
        sp.GetRequiredService<DomainEventDispatchInterceptor>());
});

builder.Services.Configure<StripeOptions>(builder.Configuration.GetSection(StripeOptions.SectionName));

// AbortConnect=false (in the connection string, see appsettings.json) only stops the *initial*
// connect from throwing at startup - it does NOT stop an individual cache operation from
// throwing once actually attempted against an unreachable Redis (confirmed live - see
// CacheResiliencePipeline's own doc comment for the real bug this caused). The resilience
// pipeline below is what actually makes Redis being down safe to run with; both cache
// implementations also catch and swallow failures as a defense-in-depth fallback.
// CustomWebApplicationFactory swaps IDistributedCache for AddDistributedMemoryCache() in tests -
// a real implementation with the same TTL semantics, no live Redis needed to run `dotnet test`.
builder.Services.AddStackExchangeRedisCache(options =>
{
    options.Configuration = builder.Configuration.GetConnectionString("Redis");
    options.InstanceName = "supporthub:";
});
builder.Services.AddResiliencePipeline(CacheResiliencePipelineNames.Default, CacheResiliencePipeline.Configure);
builder.Services.AddScoped<ITenantLookupCache, DistributedTenantLookupCache>();
builder.Services.AddScoped<ISubscriptionPlanCatalogCache, DistributedSubscriptionPlanCatalogCache>();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<SupportHubDbContext>("database")
    .AddCheck<StripeConfigurationHealthCheck>("stripe-configuration");

builder.Services.AddScoped<BillingCheckoutService>();
builder.Services.AddScoped<BillingWebhookService>();

// The webhook signature check is always real - that's the whole point of this feature. Only the
// outbound "create a Checkout Session" call (which needs a live Stripe key and a real network
// call) gets swapped out for a fake one in tests.
builder.Services.AddScoped<IStripeWebhookVerifier, StripeWebhookVerifier>();

if (isTesting)
{
    builder.Services.AddScoped<IStripeCheckoutClient, FakeStripeCheckoutClient>();
}
else
{
    // Resilience (Polly, via Microsoft.Extensions.Http.Resilience): without this, a single
    // dropped connection or a transient Stripe 5xx/429 fails the whole checkout request
    // immediately. Retry only covers genuinely transient conditions; a permanent 4xx (bad
    // request, invalid API key) is correctly left alone.
    builder.Services.AddHttpClient("Stripe", client =>
    {
        client.BaseAddress = new Uri("https://api.stripe.com/");
        client.Timeout = TimeSpan.FromSeconds(20);
    })
    .AddResilienceHandler("stripe-pipeline", StripeResiliencePipeline.Configure);

    builder.Services.AddScoped<IStripeCheckoutClient, StripeCheckoutClient>();
}

// Outbox + message bus (see OutboxMessage's own doc comment for the dual-write problem this
// solves). InMemorySubscriptionEventPublisher/SubscriptionEventConsumer are a fully functional
// local substitute, not a disabled/degraded mode, used whenever ServiceBus:ConnectionString is
// blank - same pattern 06-order-events uses for its InMemoryEventBus.
builder.Services.Configure<ServiceBusOptions>(builder.Configuration.GetSection(ServiceBusOptions.SectionName));
builder.Services.AddSingleton<InMemoryMessageChannel>();
var serviceBusConnectionString = builder.Configuration[$"{ServiceBusOptions.SectionName}:ConnectionString"];
if (!string.IsNullOrEmpty(serviceBusConnectionString))
{
    builder.Services.AddSingleton<ISubscriptionEventPublisher, AzureServiceBusSubscriptionEventPublisher>();
}
else
{
    builder.Services.AddSingleton<ISubscriptionEventPublisher, InMemorySubscriptionEventPublisher>();
}

// Tests shouldn't need to wait multiple real seconds for the outbox to drain.
if (isTesting)
{
    OutboxDispatcher.PollInterval = TimeSpan.FromMilliseconds(100);
}

builder.Services.AddHostedService<OutboxDispatcher>();
builder.Services.AddHostedService<SubscriptionEventConsumer>();

builder.Services.AddScoped<SupportHub.Api.Infrastructure.BackgroundJobs.TenantDigestJob>();

builder.Services.AddHangfire(config =>
{
    config.SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
        .UseSimpleAssemblyNameTypeSerializer()
        .UseRecommendedSerializerSettings();

    if (isTesting)
    {
        config.UseInMemoryStorage();
    }
    else
    {
        config.UseSqlServerStorage(connectionString);
    }

    config.UseFilter(new AutomaticRetryAttribute
    {
        Attempts = 5,
        DelaysInSeconds = isTesting ? [1, 1, 1, 1, 1] : [30, 60, 120, 300, 600],
    });
});

builder.Services.AddHangfireServer(options =>
{
    if (isTesting)
    {
        options.SchedulePollingInterval = TimeSpan.FromMilliseconds(100);
    }
});

// Ready-to-connect, not pre-connected (same pattern as 08-payments-webhooks' Stripe keys and
// the cloud portfolio's own Blob Storage config) - local disk needs zero setup and is what
// every test and local dev run actually exercises; a real Blob Storage connection string
// switches this to the real cloud implementation with no other code change.
var blobConnectionString = builder.Configuration["BlobStorage:ConnectionString"];
if (!string.IsNullOrEmpty(blobConnectionString))
{
    builder.Services.AddSingleton(new Azure.Storage.Blobs.BlobServiceClient(blobConnectionString));
    builder.Services.AddScoped<IAttachmentStorage, AzureBlobAttachmentStorage>();
}
else
{
    builder.Services.AddScoped<IAttachmentStorage, LocalDiskAttachmentStorage>();
}

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = Microsoft.OpenApi.SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = Microsoft.OpenApi.ParameterLocation.Header,
        Description = "Paste only the access token (no 'Bearer ' prefix).",
    });
    options.AddSecurityRequirement(_ => new Microsoft.OpenApi.OpenApiSecurityRequirement
    {
        [new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Bearer", null)] = [],
    });
});

builder.Services.AddGraphQLServer()
    .AddQueryType<SupportHub.Api.GraphQL.Query>()
    .ModifyRequestOptions(o => o.IncludeExceptionDetails = builder.Environment.IsDevelopment() || isTesting);

var app = builder.Build();

if (!isTesting)
{
    // Migrations, not EnsureCreated() - this project originally used EnsureCreated() when its
    // only job was the initial schema, but EnsureCreated() does nothing at all against a
    // database that already exists, even if the current model has since gained new tables. That
    // was caught live: adding the whole Identity/auth schema and then starting the API against a
    // LocalDB database that already existed from before produced "Invalid object name 'Roles'"
    // the moment IdentitySeeder tried to query it - the new tables were simply never created.
    // MigrateAsync() applies exactly the schema changes a model gained, which is also the only
    // approach that works at all once this ships and already has real tenant data in it.
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
    await db.Database.MigrateAsync();
}

using (var seedScope = app.Services.CreateScope())
{
    var seedDb = seedScope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
    await IdentitySeeder.SeedAsync(seedDb);
    await BillingSeeder.SeedAsync(seedDb);
}

if (!isTesting)
{
    // The static RecurringJob.AddOrUpdate helper crashed live on startup -
    // "Current JobStorage instance has not been initialized yet" - even though
    // AddHangfire(...UseSqlServerStorage...) was already registered; Hangfire's own exception
    // message points at exactly the fix applied here: the service-based IRecurringJobManager API,
    // resolved from DI (which genuinely has the configured storage), instead of the static
    // RecurringJob/JobStorage.Current globals, which aren't reliably set in every hosting setup.
    using var recurringJobScope = app.Services.CreateScope();
    var recurringJobManager = recurringJobScope.ServiceProvider.GetRequiredService<IRecurringJobManager>();
    recurringJobManager.AddOrUpdate<SupportHub.Api.Infrastructure.BackgroundJobs.TenantDigestJob>(
        "tenant-daily-digest", j => j.RunAsync(CancellationToken.None), Cron.Daily);
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseCors(FrontendCorsPolicy);
app.UseAuthentication();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseAuthorization();
app.UseSerilogRequestLogging();

app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResponseWriter = (context, report) =>
    {
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(System.Text.Json.JsonSerializer.Serialize(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.Select(e => new { name = e.Key, status = e.Value.Status.ToString() }),
        }));
    }
});

app.MapControllers();
app.MapGraphQL().RequireAuthorization(); // tenant-scoped like everything else - derives tenant from the caller's JWT, same as any other protected endpoint

// Unlike 05-report-jobs' own Hangfire dashboard (deliberately left wide open there, documented as
// "local demo project, not production"), this one is actually behind real authentication, since
// this project has real auth to use. RequireAuthorization() means a valid JWT bearer token is
// required - a real improvement over wide-open, but an honest, partial one: a plain browser visit
// to /hangfire has no bearer token to attach and will 401, since JWT bearer auth isn't itself a
// browser-session login flow. Reaching it in practice means a tool that can attach the header
// (curl, Postman, an API client), not a bare browser tab.
app.MapHangfireDashboard("/hangfire").RequireAuthorization();

app.Run();

public partial class Program;
