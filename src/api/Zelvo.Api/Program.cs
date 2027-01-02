using System.Text.Json.Serialization;
using OpenTelemetry.Trace;
using Zelvo.Api;
using Zelvo.Api.Ai;
using Zelvo.Api.Apps;
using Zelvo.Api.Assets;
using Zelvo.Api.Auditing;
using Zelvo.Api.Branding;
using Zelvo.Api.Catalog;
using Zelvo.Api.Changes;
using Zelvo.Api.Channels;
using Zelvo.Api.Clients;
using Zelvo.Api.Cmdb;
using Zelvo.Api.Cobrowse;
using Zelvo.Api.Commands;
using Zelvo.Api.Connectors;
using Zelvo.Api.Conventions;
using Zelvo.Api.Conversations;
using Zelvo.Api.Demo;
using Zelvo.Api.Events;
using Zelvo.Api.Forms;
using Zelvo.Api.Health;
using Zelvo.Api.Identity;
using Zelvo.Api.Improvement;
using Zelvo.Api.Incidents;
using Zelvo.Api.Installation;
using Zelvo.Api.Integrations;
using Zelvo.Api.Knowledge;
using Zelvo.Api.Library;
using Zelvo.Api.Localization;
using Zelvo.Api.Mcp;
using Zelvo.Api.Notifications;
using Zelvo.Api.OpenApi;
using Zelvo.Api.Payments;
using Zelvo.Api.Platform;
using Zelvo.Api.Portal;
using Zelvo.Api.Privacy;
using Zelvo.Api.Problems;
using Zelvo.Api.Recording;
using Zelvo.Api.Records;
using Zelvo.Api.Reports;
using Zelvo.Api.Reviews;
using Zelvo.Api.Runbooks;
using Zelvo.Api.Scripts;
using Zelvo.Api.Search;
using Zelvo.Api.Security;
using Zelvo.Api.Security.RateLimiting;
using Zelvo.Api.ServiceDesk;
using Zelvo.Api.Settings;
using Zelvo.Api.Setup;
using Zelvo.Api.Sla;
using Zelvo.Api.StatusPage;
using Zelvo.Api.Tenancy;
using Zelvo.Api.Voice;
using Zelvo.Api.Wellbeing;
using Zelvo.Api.Workflows;
using Zelvo.Api.Workspace;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Licensing;
using Zelvo.Observability;
using Zelvo.Search;
using Zelvo.Secrets;
using Zelvo.Tickets;
using Zelvo.Workflows;
using Zelvo.Workflows.Engine;

if (args is ["migrate", ..])
{
    return await MigrateCommand.RunAsync(args[1..]);
}

if (args is ["rewrap-keys", ..])
{
    return await RewrapKeysCommand.RunAsync(args[1..]);
}

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// Traces, metrics and logs over OTLP when OTEL_EXPORTER_OTLP_ENDPOINT is set (A5).
builder.AddZelvoTelemetry("zelvo-api",
    tracing => tracing.AddAspNetCoreInstrumentation(http =>
    {
        // Probes are not traced; request spans carry the route, never the query string.
        http.Filter = context => !context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase);
        http.EnrichWithHttpRequest = (activity, _) => activity.SetTag("url.query", null);
    }),
    metrics => metrics.AddMeter("Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Server.Kestrel", "Microsoft.AspNetCore.Diagnostics"));

builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ApiProblem.Customize);
builder.Services.AddExceptionHandler<ClientExceptionHandler>();
builder.Services.AddValidation();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddZelvoOpenApi();
// A modified component refuses to start (module 12 tamper detection, task F6).
builder.Services.AddZelvoReleaseIntegrity("api", monitorOthers: true);
builder.Services.AddZelvoLicensing();
builder.Services.AddZelvoHealthChecks(builder.Configuration);
builder.Services.AddZelvoIdentity(builder.Configuration);

var postgres = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Configuration value 'ConnectionStrings:Postgres' is required.");
builder.Services.AddZelvoData(postgres);
// Task C3: workflow rules run with every save (before notifications and webhooks see the
// changes), and approval processes run on the embedded Elsa engine.
builder.Services.AddZelvoWorkflowRules();
builder.Services.AddZelvoWorkflowEngine(postgres);
builder.Services.AddMemoryCache();
builder.Services.AddScoped<TenantResolver>();
builder.Services.AddScoped<TenantSettingsStore>();
builder.Services.AddSingleton<IMissingTranslationSource, TenantMissingTranslations>();
builder.Services.AddZelvoSearch(builder.Configuration);
builder.Services.AddZelvoTickets(builder.Configuration);
builder.Services.AddSingleton<IMissingTranslationSource, IncidentMissingTranslations>();
builder.Services.AddSingleton<IMissingTranslationSource, DirectoryMissingTranslations>();
builder.Services.AddSingleton<IMissingTranslationSource, SlaMissingTranslations>();
builder.Services.AddSingleton<IMissingTranslationSource, FormMissingTranslations>();
builder.Services.AddZelvoSecrets(builder.Configuration);
builder.Services.AddZelvoRateLimiting(builder.Configuration);
builder.Services.AddZelvoDemo();
builder.Services.AddZelvoApiIntegrations(builder.Configuration);
builder.Services.AddZelvoApiAi(builder.Configuration);
builder.Services.AddZelvoKnowledge();
builder.Services.AddZelvoCmdb();
builder.Services.AddZelvoAssets();
builder.Services.AddZelvoProblems();
builder.Services.AddSingleton<Zelvo.Data.Localization.IMissingTranslationSource, Zelvo.Api.Clients.TimeMissingTranslations>();
builder.Services.AddZelvoImprovement();
builder.Services.AddZelvoVirtualAgent();
builder.Services.AddZelvoReviews();
// Task S2: co-browse sessions that waited or were idle too long end.
builder.Services.AddSingleton<Zelvo.Api.Cobrowse.CobrowseJobs>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Zelvo.Api.Cobrowse.CobrowseJobs>());
builder.Services.AddZelvoRunbooks();
builder.Services.AddZelvoLibrary();
builder.Services.AddZelvoChanges();
builder.Services.AddZelvoEvents();
// Task N3: the public status page (module 26).
builder.Services.AddZelvoStatusPage();
builder.Services.AddZelvoRecords();
builder.Services.AddZelvoAppBuilder();
// Task X1 (module 28): sandboxed server-side scripts, run by the script-runner service.
builder.Services.AddZelvoApiScripts(builder.Configuration);
builder.Services.AddZelvoCatalog();
// Online payments (module 15, task E8).
builder.Services.AddZelvoPayments(builder.Configuration);
builder.Services.AddZelvoPrivacy();
// Agent wellbeing (module 21, task K4).
builder.Services.AddZelvoWellbeing();
builder.Services.AddZelvoCustomerVoice();
builder.Services.AddZelvoApiWorkflows();
builder.Services.AddZelvoMcpServer();
builder.Services.AddZelvoApiNotifications(builder.Configuration);
// Agent workspace (task B4): live updates over SignalR.
builder.Services.AddZelvoLiveUpdates();
builder.Services.AddZelvoApiChannels(builder.Configuration);
builder.Services.AddZelvoConnectors(builder.Configuration);
builder.Services.AddZelvoBranding(builder.Configuration);
builder.Services.AddZelvoReports();
// Task F4: where update packages are kept, and the running version.
builder.Services.AddZelvoUpdateOptions(builder.Configuration);
builder.Services.AddSingleton<InstalledVersionProvider>();
// Task M1: malware definitions imported in Settings and served to ClamAV.
builder.Services.AddZelvoMalwareDefinitions(builder.Configuration);

var app = builder.Build();

// Client address and scheme from trusted proxies only (Network:TrustedProxies).
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseZelvoEnvironmentHeader();

// The tenant comes first: tokens are checked against the tenant's own Keycloak realm.
app.UseMiddleware<TenantResolutionMiddleware>();
// Demo mode: while "Reset demo" replaces the sample data, the sample organisations wait.
app.UseMiddleware<Zelvo.Api.Demo.DemoResetGuardMiddleware>();
app.UseAuthentication();
app.UseMiddleware<RateLimitingMiddleware>();
app.UseMiddleware<AuditContextMiddleware>();
// Task F7: refused calls (401, 403) as security events in the service log and the audit log.
app.UseMiddleware<SecurityEventMiddleware>();
app.UseMiddleware<CurrentUserMiddleware>();
// Task X1: test runs of scripts change nothing.
app.UseMiddleware<Zelvo.Api.Scripts.ScriptDryRunMiddleware>();
// Task F3: activation mode and module gating.
app.UseMiddleware<LicenseEnforcementMiddleware>();
app.UseMiddleware<IntegrationLogMiddleware>();
app.UseZelvoMcpAccess();
app.UseAuthorization();

app.MapZelvoOpenApi();
app.MapZelvoHealthChecks();

var v1 = app.MapGroup("/api/v1");
v1.MapSystemEndpoints();
v1.MapTenantEndpoints();
v1.MapAuditEndpoints();
v1.MapTranslationEndpoints();
v1.MapMeEndpoints();
v1.MapUserEndpoints();
v1.MapRoleEndpoints();
v1.MapIdentitySettingsEndpoints();
// Task J3: passkeys.
v1.MapPasskeyEndpoints();
// Task M2: the first administrator's one-time setup link (hardened installs).
v1.MapAccountSetupEndpoints();
v1.MapUaePassEndpoints();
v1.MapPreferenceEndpoints();
v1.MapSettingsEndpoints();
v1.MapSearchEndpoints();
v1.MapDemoEndpoints();
v1.MapTreeEndpoints();
v1.MapGroupEndpoints();
v1.MapAssignmentRuleEndpoints();
v1.MapDepartmentEndpoints();
v1.MapFormEndpoints();
v1.MapFieldSetEndpoints();
v1.MapFormBindingEndpoints();
v1.MapFormUploadEndpoints();
// Task F5: UAE privacy law (GOV-5) applies whatever the license includes.
v1.MapPrivacyEndpoints();
v1.MapDataSubjectRequestEndpoints();
// Task K4: agent wellbeing (module 21; licensed separately since task M3, like the other Phase 2 modules).
v1.ForModule(LicensedModules.Wellbeing).MapWellbeingEndpoints();
v1.MapZelvoWorkflowEndpoints();
v1.MapNotificationEndpoints();
// Task J2: web push devices and test notifications (module 19).
v1.ForModule(LicensedModules.InstallableApp).MapPushEndpoints();
v1.MapSetupEndpoints();
// Task F3: the license screens; the rest of each module answers only when the license includes it.
v1.MapLicenseEndpoints();
// Task F4: offline update packages.
v1.MapUpdateEndpoints();
// Task M1: Settings → Updates → Malware definitions, and the private mirror ClamAV reads.
v1.MapMalwareDefinitionEndpoints();
// Task G1 (module 18), H1 (16), H3 (17), K2 and K3 (20); licensed separately since task M3.
v1.ForModule(LicensedModules.CmdbAssets).MapZelvoCmdbEndpoints();
v1.ForModule(LicensedModules.CmdbAssets).MapZelvoAssetEndpoints();
v1.ForModule(LicensedModules.Problems).MapZelvoProblemEndpoints();
// Task P2 (module 25): customer voice themes and the continual improvement register.
v1.ForModule(LicensedModules.ContinualImprovement).MapZelvoImprovementEndpoints();
// Task P1 (module 24): post-incident reviews.
v1.ForModule(LicensedModules.PostIncidentReviews).MapZelvoReviewEndpoints();
// Task X3 (module 27): the integration library of connector packages and form-field lookups.
v1.ForModule(LicensedModules.IntegrationLibrary).MapZelvoLibraryEndpoints();
v1.ForModule(LicensedModules.Changes).MapZelvoChangeEndpoints();
v1.ForModule(LicensedModules.EventManagement).MapZelvoEventEndpoints();
// Task N3 (module 26): the public status page, its components and notices, and the portal's outage notice.
v1.ForModule(LicensedModules.StatusPage).MapZelvoStatusPageEndpoints();
// Task S1 (module 31): screen recording options, Settings → Recording and co-browse, and agents' requests for a recording.
v1.ForModule(LicensedModules.RecordingCobrowse).MapRecordingEndpoints();
v1.ForModule(LicensedModules.RecordingCobrowse).MapCobrowseEndpoints();
// Task T1: multi-client (MSP) mode, the clients and who serves them (module 30).
v1.ForModule(LicensedModules.MultiClient).MapClientEndpoints();
v1.ForModule(LicensedModules.MultiClient).MapClientAssignmentEndpoints();
// Task T3: time entries and the timer, contracted hours and billing reports.
v1.ForModule(LicensedModules.MultiClient).MapTimeEndpoints().MapClientBillingEndpoints();
v1.ForModule(LicensedModules.Runbooks).MapRunbookEndpoints();
v1.ForModule(LicensedModules.Runbooks).MapRunbookAutomationEndpoints();
v1.ForModule(LicensedModules.WorkflowAutomation).MapZelvoRecordEndpoints();
v1.ForModule(LicensedModules.WorkflowAutomation).MapAppBuilderEndpoints();
v1.ForModule(LicensedModules.DeveloperExtensions).MapScriptEndpoints();
v1.ForModule(LicensedModules.DeveloperExtensions).MapScriptRuntimeEndpoints();
app.MapMalwareDefinitionMirror();
v1.ForModule(LicensedModules.Incidents).MapIncidentEndpoints();
v1.ForModule(LicensedModules.Incidents).MapIncidentSettingsEndpoints();
v1.ForModule(LicensedModules.Sla).MapSlaEndpoints();
v1.ForModule(LicensedModules.Integrations).MapIntegrationEndpoints();
v1.ForModule(LicensedModules.Ai).MapAiEndpoints();
v1.ForModule(LicensedModules.Ai).MapAiFeatureEndpoints();
v1.ForModule(LicensedModules.Ai).MapZelvoMcp();
v1.ForModule(LicensedModules.Ai).MapMcpEndpoints();
v1.ForModule(LicensedModules.Ai, LicensedModules.Runbooks).MapAutomationApprovalEndpoints();
v1.ForModule(LicensedModules.Ai).MapMcpServerEndpoints();
v1.ForModule(LicensedModules.VirtualAgent).MapVirtualAgentActionEndpoints();
v1.ForModule(LicensedModules.KnowledgeBase).MapZelvoKnowledgeEndpoints();
v1.ForModule(LicensedModules.ServiceCatalog).MapZelvoCatalogEndpoints();
v1.ForModule(LicensedModules.Payments).MapPaymentEndpoints();
v1.ForModule(LicensedModules.CustomerVoice).MapZelvoCustomerVoiceEndpoints();
v1.ForModule(LicensedModules.Portal).MapPortalEndpoints();
v1.ForModule(LicensedModules.AgentWorkspace).MapWorkspaceEndpoints();
v1.ForModule(LicensedModules.NotificationsReporting).MapZelvoReportEndpoints();
app.MapZelvoLiveUpdates();
v1.ForModule(LicensedModules.Omnichannel).MapZelvoChannels();
// Task E7: identity, CRM and REST connectors and monitoring alerts (module 14).
v1.ForModule(LicensedModules.Integrations).MapConnectorEndpoints();
app.MapBrandingEndpoints(v1);
// Task M3: the breached-password range address of Keycloak's zelvoBreachedPassword policy (internal only).
app.MapBreachedPasswordEndpoints();
// Task J1: the installable web app (module 19): app icon sizes and offline data.
v1.MapAppEndpoints();

await app.RunAsync();
return 0;

namespace Zelvo.Api
{
    /// <summary>Entry point marker for integration tests.</summary>
    public partial class Program;
}
