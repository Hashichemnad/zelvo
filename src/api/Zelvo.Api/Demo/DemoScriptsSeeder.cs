using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Zelvo.Data;
using Zelvo.Data.Identity;
using Zelvo.Data.Integrations;
using Zelvo.Data.Localization;
using Zelvo.Data.Scripts;
using Zelvo.Data.Tickets;
using Zelvo.Data.Workflows;
using Zelvo.Scripts;
using Zelvo.Workflows.Rules;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task X1 (module 28): the script "Employee directory lookup", approved by the demo administrator,
/// which asks the fictional staff directory (the Compose <c>directory-mock</c>, approved host
/// <c>directory.demo.zelvo.test:8099</c>) about a new incident's requester and fills the incident
/// form's employee number with the answer, with an internal note of what it found; a workflow rule
/// runs it on every new incident. No secret is stored (seeding runs without the key store): the
/// script reads DIRECTORY_TOKEN when an administrator sets it, and the demo directory accepts any token.
/// </summary>
internal sealed class DemoScriptsSeeder : IDemoSeeder
{
    /// <summary>The demo directory's address (a network alias of the Compose service).</summary>
    public const string DirectoryHost = "directory.demo.zelvo.test:8099";

    public string Key => "x1-scripts";

    public int Order => 305;

    private static LocalizedText T(string en, string ar) => new(en, ar);

    private const string Code = """
        /**
         * Looks the requester up in the staff directory and returns what it knows.
         * @param {{ email: string, ticket?: { id: string, number: string } }} input
         */
        function run(input) {
          // Set DIRECTORY_TOKEN under Secrets; the demo directory accepts any token.
          const token = zelvo.secrets.get('DIRECTORY_TOKEN') || 'demo';
          const answer = zelvo.http.get('http://directory.demo.zelvo.test:8099/people?email=' + encodeURIComponent(input.email),
            { Authorization: 'Bearer ' + token });
          if (!answer.ok) {
            zelvo.log.warn('The directory answered', answer.status);
            return { found: false };
          }
          const person = JSON.parse(answer.body);
          zelvo.log.info('Found', person.employeeNumber, 'in', person.department);
          return {
            found: true,
            employeeNumber: person.employeeNumber,
            department: person.department,
            costCentre: person.costCentre,
          };
        }
        """;

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        if (await db.Scripts.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var users = await db.Users.ToListAsync(cancellationToken).ConfigureAwait(false);
        UserAccount? Persona(string persona) =>
            context.Organisation.User(persona) is { } demo ? users.SingleOrDefault(u => u.Email == context.Organisation.UsernameOf(demo)) : null;
        var admin = Persona("admin");
        var agentRole = await db.Roles.SingleAsync(r => r.Key == BuiltInRoles.Agent, cancellationToken).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;

        var identity = new ApiClient
        {
            Kind = ApiClientKind.Script, Name = "Script: employee-lookup", Description = "The identity of a script (Settings → Scripts).",
            RoleId = agentRole.Id, Scopes = ["incidents.read"],
        };
        var script = new Script
        {
            Key = "employee-lookup",
            Name = T("Employee directory lookup", "البحث في دليل الموظفين"),
            Description = T("Fills in a new incident's employee number from the staff directory.", "يعبّئ الرقم الوظيفي في البلاغ الجديد من دليل الموظفين."),
            ApiClientId = identity.Id,
            CreatedById = admin?.Id,
        };
        db.ApiClients.Add(identity);
        db.Scripts.Add(script);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var version = new ScriptVersion
        {
            ScriptId = script.Id, Number = 1, Code = Code,
            Inputs = ScriptDocuments.WriteFields([new ScriptField { Key = "email", Type = ScriptFieldType.Text, Required = true, Label = T("Requester's email", "البريد الإلكتروني لمقدّم الطلب") }]),
            Outputs = ScriptDocuments.WriteFields(
            [
                new ScriptField { Key = "employeeNumber", Label = T("Employee number", "الرقم الوظيفي") },
                new ScriptField { Key = "department", Label = T("Department", "الإدارة") },
                new ScriptField { Key = "costCentre", Label = T("Cost centre", "مركز التكلفة") },
            ]),
            Hosts = [DirectoryHost], RoleId = agentRole.Id, Scopes = ["incidents.read"], TimeoutSeconds = 5,
            State = ScriptVersionState.Approved, ApprovedById = admin?.Id, ApprovedAt = now,
        };
        db.ScriptVersions.Add(version);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        script.CurrentVersionId = version.Id;

        var position = (await db.WorkflowRules.MaxAsync(r => (int?)r.Position, cancellationToken).ConfigureAwait(false) ?? -1) + 1;
        db.WorkflowRules.Add(new WorkflowRule
        {
            Name = T("Look up new requesters in the staff directory", "البحث عن مقدّمي البلاغات الجدد في دليل الموظفين"),
            Description = T("Runs the script Employee directory lookup: the employee number goes on the form, the rest in a note.",
                "يشغّل البرنامج النصي «البحث في دليل الموظفين»: يُكتب الرقم الوظيفي في النموذج والباقي في ملاحظة."),
            Position = position,
            Trigger = WorkflowTrigger.TicketCreated,
            RecordType = TicketType.Incident,
            Conditions = RuleDocuments.Write<WorkflowCondition>([]),
            Actions = RuleDocuments.Write<WorkflowAction>(
            [
                new ScriptAction
                {
                    ScriptId = script.Id,
                    Inputs = new Dictionary<string, string>(StringComparer.Ordinal) { ["email"] = "{{requester.email}}" },
                    Note = true,
                    Fields = new Dictionary<string, string>(StringComparer.Ordinal) { ["employeeNumber"] = "employeeNumber" },
                },
            ]),
            CreatedById = admin?.Id,
        });

        // One earlier test run, so Settings → Scripts shows what a run looks like.
        db.ScriptRuns.Add(new ScriptRun
        {
            ScriptId = script.Id, VersionId = version.Id, Trigger = ScriptRunTrigger.Test, DryRun = true, Status = ScriptRunStatus.Succeeded, RequestedById = admin?.Id,
            Input = new JsonObject { ["email"] = "[masked]" }.ToJsonString(),
            Output = new JsonObject { ["found"] = true, ["employeeNumber"] = "E-04217", ["department"] = "Information Technology", ["costCentre"] = "CC-2200" }.ToJsonString(),
            Log = new JsonArray(new JsonObject { ["level"] = "info", ["message"] = "Found E-04217 in Information Technology", ["atMs"] = 41 }).ToJsonString(),
            DurationMs = 58, MemoryBytes = 412_000, HostCalls = 2, CreatedAt = now.AddMinutes(-5), StartedAt = now.AddMinutes(-5), FinishedAt = now.AddMinutes(-5),
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
