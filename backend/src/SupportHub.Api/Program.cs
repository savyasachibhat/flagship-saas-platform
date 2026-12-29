using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Application.Notifications;
using SupportHub.Api.Domain.Events;
using SupportHub.Api.Infrastructure.DomainEvents;
using SupportHub.Api.Infrastructure.Notifications;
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
            outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [{ServiceName}] {Message:lj}{NewLine}{Exception}");
});

var isTesting = builder.Environment.IsEnvironment("Testing");
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

builder.Services.AddHttpContextAccessor();
builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

// Scoped: one CurrentTenantService/CurrentUserService instance per request, set once by
// TenantResolutionMiddleware and read by SupportHubDbContext's global query filters and
// AuditSaveChangesInterceptor for the rest of that same request.
builder.Services.AddScoped<CurrentTenantService>();
builder.Services.AddScoped<ICurrentTenantService>(sp => sp.GetRequiredService<CurrentTenantService>());
builder.Services.AddScoped<CurrentUserService>();
builder.Services.AddScoped<ICurrentUserService>(sp => sp.GetRequiredService<CurrentUserService>());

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

builder.Services.AddHealthChecks().AddDbContextCheck<SupportHubDbContext>("database");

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
builder.Services.AddSwaggerGen();

builder.Services.AddGraphQLServer()
    .AddQueryType<SupportHub.Api.GraphQL.Query>()
    .ModifyRequestOptions(o => o.IncludeExceptionDetails = builder.Environment.IsDevelopment() || isTesting);

var app = builder.Build();

if (!isTesting)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
    db.Database.EnsureCreated();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseMiddleware<TenantResolutionMiddleware>();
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
app.MapGraphQL(); // tenant-scoped like everything else - TenantResolutionMiddleware runs before this too

app.Run();

public partial class Program;
