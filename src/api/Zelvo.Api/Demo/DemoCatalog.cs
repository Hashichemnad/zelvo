using Zelvo.Data.Identity;
using Zelvo.Data.Localization;

namespace Zelvo.Api.Demo;

/// <summary>What kind of organisation a sample tenant shows.</summary>
public enum DemoOrganisationKind
{
    /// <summary>A UAE government entity serving citizens and residents.</summary>
    Government,

    /// <summary>A private company with internal IT and customer service.</summary>
    Company,

    /// <summary>A managed service provider with clients of its own (module 30, task T2).</summary>
    ServiceProvider,
}

/// <summary>A sample client of the sample service provider (task T2).</summary>
/// <param name="Key">The client's key.</param>
/// <param name="Name">Name in English and Arabic (fictional).</param>
/// <param name="EmailDomain">The client's reserved .example email domain.</param>
/// <param name="Language">The language its people work in.</param>
internal sealed record DemoClient(string Key, LocalizedText Name, string EmailDomain, string Language);

/// <summary>A ready-made demo user of a sample organisation: one per persona.</summary>
/// <param name="Persona">Short persona key used in addresses and the demo panel, for example <c>agent</c>.</param>
/// <param name="RoleKey">The built-in role the user holds.</param>
/// <param name="FirstName">Given name (fictional).</param>
/// <param name="LastName">Family name (fictional).</param>
/// <param name="Client">Key of the client they belong to; null for the organisation's own people (task T2).</param>
internal sealed record DemoUser(string Persona, string RoleKey, string FirstName, string LastName, string? Client = null)
{
    public string DisplayName => $"{FirstName} {LastName}";
}

/// <summary>A sample organisation of the demo installation: one tenant.</summary>
internal sealed record DemoOrganisation(
    string Slug,
    DemoOrganisationKind Kind,
    LocalizedText Name,
    string EmailDomain,
    string DefaultLanguage,
    CalendarSystem DefaultCalendar,
    DigitSystem DefaultDigits,
    IReadOnlyList<DemoUser> Users)
{
    /// <summary>Its sample clients (task T2); none for organisations that serve only themselves.</summary>
    public IReadOnlyList<DemoClient> Clients { get; init; } = [];

    public DemoClient? ClientOf(DemoUser user) => Clients.FirstOrDefault(c => c.Key == user.Client);

    /// <summary>Username (and email) of a demo user in Keycloak.</summary>
    public string UsernameOf(DemoUser user) => $"{user.Persona}@{ClientOf(user)?.EmailDomain ?? EmailDomain}";

    public DemoUser? User(string persona) => Users.FirstOrDefault(u => string.Equals(u.Persona, persona, StringComparison.Ordinal));
}

/// <summary>
/// The sample organisations of a demo installation (demo mode, <c>docs/requirements.md</c>):
/// a government entity, a private company (product owner decision 2026-11-18) and a managed
/// service provider with two clients (task T2), with fictional names and people. Email addresses use the reserved <c>.example</c> domain, so nothing is
/// ever sent to a real mailbox. Later modules add their sample data through
/// <see cref="IDemoSeeder"/>s, not here.
/// </summary>
internal static class DemoCatalog
{
    /// <summary>Persona keys in the order the demo panel shows them.</summary>
    public static IReadOnlyList<(string Persona, string RoleKey)> Personas { get; } =
    [
        ("requester", BuiltInRoles.Requester),
        ("agent", BuiltInRoles.Agent),
        ("lead", BuiltInRoles.TeamLead),
        ("approver", BuiltInRoles.Approver),
        ("admin", BuiltInRoles.TenantAdmin),
        ("executive", BuiltInRoles.ExecutiveAuditor),
    ];

    public static DemoOrganisation Government { get; } = new(
        "demo-municipality",
        DemoOrganisationKind.Government,
        new LocalizedText("Department of Municipal Services", "دائرة الخدمات البلدية"),
        "municipality.example",
        LocalizedText.Arabic,
        CalendarSystem.Gregorian,
        DigitSystem.Western,
        [
            new("requester", BuiltInRoles.Requester, "Mariam", "Al Suwaidi"),
            new("agent", BuiltInRoles.Agent, "Hamad", "Al Ketbi"),
            new("lead", BuiltInRoles.TeamLead, "Noura", "Al Mansoori"),
            new("approver", BuiltInRoles.Approver, "Saeed", "Al Nuaimi"),
            new("admin", BuiltInRoles.TenantAdmin, "Fatima", "Al Hammadi"),
            new("executive", BuiltInRoles.ExecutiveAuditor, "Abdullah", "Al Shamsi"),
        ]);

    public static DemoOrganisation Company { get; } = new(
        "demo-company",
        DemoOrganisationKind.Company,
        new LocalizedText("Gulf Horizon Trading", "أفق الخليج للتجارة"),
        "gulfhorizon.example",
        LocalizedText.English,
        CalendarSystem.Gregorian,
        DigitSystem.Western,
        [
            new("requester", BuiltInRoles.Requester, "Priya", "Nair"),
            new("agent", BuiltInRoles.Agent, "Daniel", "Mathew"),
            new("lead", BuiltInRoles.TeamLead, "Sara", "Haddad"),
            new("approver", BuiltInRoles.Approver, "Youssef", "Karam"),
            new("admin", BuiltInRoles.TenantAdmin, "Elena", "Petrova"),
            new("executive", BuiltInRoles.ExecutiveAuditor, "Rashid", "Al Marri"),
        ]);

    /// <summary>
    /// A managed service provider with two clients (module 30, task T2): a clinic whose people work
    /// in Arabic and a logistics company whose people work in English.
    /// </summary>
    public static DemoOrganisation ServiceProvider { get; } = new(
        "demo-msp",
        DemoOrganisationKind.ServiceProvider,
        new LocalizedText("Falcon Managed Services", "فالكون للخدمات المدارة"),
        "falconmsp.example",
        LocalizedText.English,
        CalendarSystem.Gregorian,
        DigitSystem.Western,
        [
            new("agent", BuiltInRoles.Agent, "Omar", "Farouk"),
            new("lead", BuiltInRoles.TeamLead, "Lina", "Aziz"),
            new("admin", BuiltInRoles.TenantAdmin, "Thomas", "Reid"),
            new("executive", BuiltInRoles.ExecutiveAuditor, "Huda", "Al Zaabi"),
            new("clinic-admin", BuiltInRoles.ClientAdmin, "Salma", "Al Ali", "palm-clinic"),
            new("clinic-requester", BuiltInRoles.Requester, "Khalid", "Al Mazrouei", "palm-clinic"),
            new("logistics-admin", BuiltInRoles.ClientAdmin, "Marco", "Silva", "marina-logistics"),
            new("logistics-requester", BuiltInRoles.Requester, "Anita", "Joseph", "marina-logistics"),
        ])
    {
        Clients =
        [
            new("palm-clinic", new LocalizedText("Palm Family Clinic", "عيادة النخلة العائلية"), "palmclinic.example", LocalizedText.Arabic),
            new("marina-logistics", new LocalizedText("Marina Logistics", "مارينا للخدمات اللوجستية"), "marinalogistics.example", LocalizedText.English),
        ],
    };

    public static IReadOnlyList<DemoOrganisation> Organisations { get; } = [Government, Company, ServiceProvider];

    public static DemoOrganisation? Find(string slug) =>
        Organisations.FirstOrDefault(o => string.Equals(o.Slug, slug, StringComparison.Ordinal));
}
