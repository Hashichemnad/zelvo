namespace Zelvo.Licensing;

/// <summary>Module identifiers as numbered in <c>docs/requirements.md</c>.</summary>
public static class LicensedModules
{
    public const string Incidents = "m01-incidents";
    public const string ServiceCatalog = "m02-service-catalog";
    public const string CustomerVoice = "m03-customer-voice";
    public const string Portal = "m04-portal";
    public const string AgentWorkspace = "m05-agent-workspace";
    public const string Omnichannel = "m06-omnichannel";
    public const string KnowledgeBase = "m07-knowledge";
    public const string Sla = "m08-sla";
    public const string Ai = "m09-ai";
    public const string NotificationsReporting = "m10-notifications-reporting";
    public const string Branding = "m11-branding";
    public const string Licensing = "m12-licensing";
    public const string UpdatePackages = "m13-updates";
    public const string Integrations = "m14-integrations";
    public const string Payments = "m15-payments";

    // Task M3 (decision 22 of the Phase 3 plan): the Phase 2 modules are licensed separately too.
    public const string Problems = "m16-problems";
    public const string Changes = "m17-changes";
    public const string CmdbAssets = "m18-cmdb-assets";
    public const string InstallableApp = "m19-installable-app";
    public const string WorkflowAutomation = "m20-workflow-automation";
    public const string Wellbeing = "m21-wellbeing";

    // Phase 3 modules, each gated in its own task (decision 22 of the Phase 3 plan).
    public const string EventManagement = "m22-event-management";
    /// <summary>Task X1 (module 28): sandboxed server-side scripts.</summary>
    public const string DeveloperExtensions = "m28-developer-extensions";

    /// <summary>Module 23: the virtual agent on every channel, with FAQs, status checks and handover (task V1), requests and approved actions (task V2).</summary>
    public const string VirtualAgent = "m23-virtual-agent";

    /// <summary>Module 25: customer voice themes, the continual improvement register (task P2), surveys and experience targets (task P3).</summary>
    public const string ContinualImprovement = "m25-continual-improvement";

    /// <summary>Module 26: the public status page and the portal's outage notice (task N3), subscriptions and the static copy (task N4).</summary>
    public const string StatusPage = "m26-status-page";

    /// <summary>Module 24: AI post-incident reviews (task P1).</summary>
    public const string PostIncidentReviews = "m24-post-incident-reviews";

    /// <summary>Module 27: the integration library of signed connector packages (task X3).</summary>
    public const string IntegrationLibrary = "m27-integration-library";

    /// <summary>29: self-healing runbooks and their automatic runs (tasks R1 to R3).</summary>
    public const string Runbooks = "m29-runbooks";

    /// <summary>Module 31: screen and voice recording (task S1) and co-browse of the portal (task S2).</summary>
    public const string RecordingCobrowse = "m31-recording-cobrowse";

    /// <summary>Module 30: multi-client (MSP) mode (tasks T1 to T3), with a maximum number of active clients.</summary>
    public const string MultiClient = "m30-multi-client";

    /// <summary>Module 32: ISO/IEC 20000-1 evidence reports (task Q2) and the records certification asks for (task Q3).</summary>
    public const string CertificationEvidence = "m32-certification-evidence";

    /// <summary>All Phase 1 modules.</summary>
    public static IReadOnlyList<string> Phase1 { get; } =
    [
        Incidents, ServiceCatalog, CustomerVoice, Portal, AgentWorkspace, Omnichannel, KnowledgeBase,
        Sla, Ai, NotificationsReporting, Branding, Licensing, UpdatePackages, Integrations, Payments,
    ];

    /// <summary>All Phase 2 modules (task M3).</summary>
    public static IReadOnlyList<string> Phase2 { get; } = [Problems, Changes, CmdbAssets, InstallableApp, WorkflowAutomation, Wellbeing];

    /// <summary>The Phase 3 modules built so far (task N1: event management; tasks V1 and V2: module 23; task P1: module 24; tasks P2 and P3: module 25; task N3: module 26; task X3: module 27; task X1: module 28).</summary>
    public static IReadOnlyList<string> Phase3 { get; } = [EventManagement, VirtualAgent, PostIncidentReviews, ContinualImprovement, StatusPage, IntegrationLibrary, DeveloperExtensions];

    /// <summary>The Phase 4 modules built so far, each gated in its own task (decision 24 of the Phase 4 plan; tasks R1 to R3: module 29; T1 to T3: module 30; S1 and S2: module 31; Q2: module 32).</summary>
    public static IReadOnlyList<string> Phase4 { get; } = [Runbooks, MultiClient, RecordingCobrowse, CertificationEvidence];

    /// <summary>Every module a license can name: the development, demo and test licenses include all of them.</summary>
    public static IReadOnlyList<string> All { get; } = [.. Phase1, .. Phase2, .. Phase3, .. Phase4];
}
