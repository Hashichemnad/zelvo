using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Zelvo.Api.Events;
using Zelvo.Api.Runbooks;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Connectors;
using Zelvo.Data.Identity;
using Zelvo.Data.Integrations;
using Zelvo.Data.Localization;
using Zelvo.Data.Runbooks;
using Zelvo.Data.Scripts;
using Zelvo.Data.Workflows;
using Zelvo.Scripts;
using Zelvo.Workflows.Rules;

namespace Zelvo.Api.Demo;

/// <summary>
/// Task R1 (module 29): two approved runbooks, each with its dry run. "Clear temporary files" (low
/// risk) runs a script against the demo directory mock and checks the free space, with a finished
/// run on the incident of the sample alert. "Restart the web service" (high risk, recorded as the
/// standard change of task H3) starts a job on the demo automation mock
/// (<c>automation.demo.zelvo.test:8100</c>), follows it and reads the service's health.
/// </summary>
internal sealed class DemoRunbooksSeeder : IDemoSeeder
{
    /// <summary>The demo automation platform's address (a network alias of the Compose service).</summary>
    public const string AutomationUrl = "http://automation.demo.zelvo.test:8100";

    public string Key => "r1-runbooks";

    public int Order => 340;

    private static LocalizedText T(string en, string ar) => new(en, ar);

    private const string ClearCode = """
        /**
         * Clears temporary files on a server and returns the free space afterwards.
         * @param {{ host: string }} input
         */
        function run(input) {
          const answer = zelvo.http.post('http://directory.demo.zelvo.test:8099/servers/' + encodeURIComponent(input.host) + '/temporary-files/clear', {});
          if (!answer.ok) {
            throw new Error('The server answered ' + answer.status);
          }
          const result = JSON.parse(answer.body);
          zelvo.log.info('Freed', result.freedGb, 'GB on', input.host);
          return { freedGb: result.freedGb, freePercent: result.freePercent };
        }
        """;

    public async Task SeedAsync(DemoSeedContext context, CancellationToken cancellationToken)
    {
        var db = context.Get<ZelvoDbContext>();
        if (await db.Runbooks.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var users = await db.Users.ToListAsync(cancellationToken).ConfigureAwait(false);
        UserAccount? Persona(string persona) =>
            context.Organisation.User(persona) is { } demo ? users.SingleOrDefault(u => u.Email == context.Organisation.UsernameOf(demo)) : null;
        var admin = Persona("admin");
        var agent = Persona("agent");
        var government = context.Organisation.Kind == DemoOrganisationKind.Government;
        var classes = await db.CiClasses.AsNoTracking().Where(c => c.Key == "server" || c.Key == "virtual-machine").Select(c => c.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var restart = await db.ChangeTemplates.AsNoTracking().Where(t => t.Name.En == "Scheduled restart of an application server").Select(t => (Guid?)t.Id)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;

        var scriptId = await SeedScriptAsync(db, admin, now, cancellationToken).ConfigureAwait(false);
        var platform = new Connector
        {
            Name = government ? "منصة الأتمتة (تجريبية)" : "Automation platform (demo)",
            Kind = ConnectorKind.Rest,
            Active = true,
            Settings = new ConnectorSettings { Rest = new RestSettings { BaseUrl = AutomationUrl, Auth = RestAuth.None, Operations = Operations() } }.Write(),
        };
        db.Connectors.Add(platform);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var host = new RunbookInput { Key = "host", Label = T("Server", "الخادم"), Required = true, Default = "{{item.hostName}}" };
        var clear = await AddAsync(
            1, "clear-temporary-files", T("Clear temporary files", "مسح الملفات المؤقتة"),
            T("Removes temporary files on a server whose disk is slow or full, then checks that enough space is free.", "يحذف الملفات المؤقتة من خادم قرصه بطيء أو ممتلئ، ثم يتحقق من توفر مساحة كافية."),
            [host, new RunbookInput { Key = "minimumFree", Label = T("Free space needed (%)", "المساحة الحرة المطلوبة (%)"), Type = ScriptFieldType.Number, Required = true, Default = "20" }],
            [
                new RunbookStep
                {
                    Key = "clear", Type = RunbookStepType.Script, Name = T("Clear the temporary files", "مسح الملفات المؤقتة"), Script = new RunbookScriptStep(scriptId),
                    Inputs = new(StringComparer.Ordinal) { ["host"] = "{{input.host}}" }, SampleOutput = new(StringComparer.Ordinal) { ["freedGb"] = "18", ["freePercent"] = "42" },
                },
                new RunbookStep
                {
                    Key = "enough", Type = RunbookStepType.Check, Name = T("Enough space is free", "توفّر مساحة كافية"),
                    Check = new RunbookCheckStep(new RunbookCondition("step.clear.freePercent", RunbookOperator.GreaterThan, "{{input.minimumFree}}"), 1, 30),
                },
            ],
            RunbookRisk.Low, null,
            // Task R2: high alerts about a disk start it by themselves.
            new RunbookAutomatic
            {
                StartItself = true,
                Triggers =
                [
                    new RunbookTriggerRule(RunbookTriggerKind.Alert, ConditionMatch.All,
                        [new WorkflowCondition { Field = EventConditions.Severity, Op = RuleOperators.Gte, Value = "High" }, new WorkflowCondition { Field = EventConditions.Title, Op = RuleOperators.Contains, Value = "disk" }]),
                ],
            }).ConfigureAwait(false);

        var job = new RunbookAutomationStep(platform.Id, "restart-service", "job-status", "job-output", "status", ["successful"], ["failed", "error", "canceled"], 5);
        var vars = new Dictionary<string, string>(StringComparer.Ordinal) { ["host"] = "{{input.host}}", ["service"] = "{{input.service}}" };
        await AddAsync(
            2, "restart-web-service", T("Restart the web service", "إعادة تشغيل خدمة الويب"),
            T("Restarts the web service of a server through the automation platform and checks its health.", "يعيد تشغيل خدمة الويب على خادم عبر منصة الأتمتة ويتحقق من سلامتها."),
            [host, new RunbookInput { Key = "service", Label = T("Service", "الخدمة"), Required = true, Default = "nginx" }],
            [
                new RunbookStep
                {
                    Key = "restart", Type = RunbookStepType.Automation, Name = T("Restart the service", "إعادة تشغيل الخدمة"), TimeoutSeconds = 600, Automation = job, Inputs = vars,
                    SampleOutput = new(StringComparer.Ordinal) { ["status"] = "successful" },
                    Rollback = new RunbookStep
                    {
                        Key = "restart", Type = RunbookStepType.Automation, Name = T("Start the service again", "بدء الخدمة من جديد"), TimeoutSeconds = 600, Automation = job with { Start = "start-service" }, Inputs = vars,
                    },
                },
                new RunbookStep
                {
                    Key = "health", Type = RunbookStepType.Connector, Name = T("Read the service's health", "قراءة حالة الخدمة"), Connector = new RunbookConnectorStep(platform.Id, "health"),
                    Inputs = vars, SampleOutput = new(StringComparer.Ordinal) { ["status"] = "healthy" },
                },
                new RunbookStep
                {
                    Key = "healthy", Type = RunbookStepType.Check, Name = T("The service is healthy", "الخدمة سليمة"),
                    Check = new RunbookCheckStep(new RunbookCondition("step.health.status", RunbookOperator.Equals, "healthy"), 3, 10),
                },
            ],
            restart is null ? RunbookRisk.Medium : RunbookRisk.High, restart).ConfigureAwait(false);

        // A finished run on the incident the sample alert raised.
        var alerts = await db.AlertGroups.AsNoTracking().Where(g => g.TicketId != null && g.RootConfigurationItemId != null).OrderBy(g => g.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var item = alerts?.RootConfigurationItemId is { } root ? await db.ConfigurationItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == root, cancellationToken).ConfigureAwait(false) : null;
        AddRun(db, clear, dry: false, agent, now.AddMinutes(-20), alerts?.TicketId, alerts?.Id, item?.Id, item?.Name ?? "srv-web-01");
        // The next runbook an administrator makes is number 3.
        db.RunbookNumberSequences.Add(new RunbookNumberSequence { LastValue = 2 });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        async Task<(Runbook Runbook, RunbookVersion Version)> AddAsync(
            int sequence, string key, LocalizedText name, LocalizedText description, List<RunbookInput> inputs, List<RunbookStep> steps, RunbookRisk risk, Guid? template,
            RunbookAutomatic? automatic = null)
        {
            var runbook = new Runbook
            {
                Number = $"{Runbook.NumberPrefix}-{sequence.ToString("D6", CultureInfo.InvariantCulture)}", Sequence = sequence, Key = key, Name = name, Description = description, CreatedById = admin?.Id,
            };
            // Steps are pinned to the script version and the connector as they are now, as when a draft is saved.
            var parts = await RunbookParts.LoadAsync(db, steps, cancellationToken).ConfigureAwait(false);
            var version = new RunbookVersion
            {
                RunbookId = runbook.Id, Number = 1, State = RunbookVersionState.Approved, ClassIds = classes, Inputs = RunbookDocuments.Write(inputs), Steps = RunbookDocuments.Write(steps.Select(parts.Pin).ToList()),
                ChangesSystems = template is not null, ChangeTemplateId = template, ProposedRisk = risk, Risk = risk, CreatedById = admin?.Id, UpdatedById = admin?.Id, ApprovedById = admin?.Id, ApprovedAt = now,
            };
            if (automatic is not null)
            {
                (version.Automatic, runbook.HasTriggers) = (RunbookDocuments.Write(automatic), true);
            }

            version.ContentHash = RunbookDocuments.Hash(version);
            db.Runbooks.Add(runbook);
            db.RunbookVersions.Add(version);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            runbook.CurrentVersionId = version.Id;
            AddRun(db, (runbook, version), dry: true, admin, now.AddHours(-2), null, null, null, government ? "srv-web-01" : "vm-billing-01");
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return (runbook, version);
        }
    }

    /// <summary>A run that ended well, as the engine leaves it.</summary>
    internal static RunbookRun AddRun(ZelvoDbContext db, (Runbook Runbook, RunbookVersion Version) of, bool dry, UserAccount? person, DateTimeOffset at, Guid? ticketId, Guid? alertGroupId, Guid? itemId, string server,
        RunbookTrigger trigger = RunbookTrigger.Manual, Guid? ruleId = null)
    {
        var run = new RunbookRun
        {
            RunbookId = of.Runbook.Id, VersionId = of.Version.Id, Number = $"{of.Runbook.Number}/{++of.Runbook.LastRunNumber}", Trigger = dry ? RunbookTrigger.DryRun : trigger, RuleId = ruleId, DryRun = dry,
            Status = RunbookRunStatus.Succeeded, TicketId = ticketId, AlertGroupId = alertGroupId, ConfigurationItemId = itemId, ContentHash = of.Version.ContentHash, RequestedById = person?.Id,
            Input = of.Runbook.Key == "restart-web-service" ? RunbookDocuments.Write(new { host = server, service = "nginx" }) : RunbookDocuments.Write(new { host = server, minimumFree = 20 }),
            CreatedAt = at, StartedAt = at, FinishedAt = at.AddSeconds(4),
        };
        db.RunbookRuns.Add(run);
        var position = 0;
        foreach (var step in RunbookDocuments.ReadSteps(of.Version.Steps))
        {
            db.RunbookRunSteps.Add(new RunbookRunStep
            {
                RunId = run.Id, Phase = RunbookPhase.Forward, Position = position++, StepKey = step.Key, Status = RunbookStepStatus.Succeeded, Attempts = 1, StartedAt = at, FinishedAt = at.AddSeconds(position),
                Request = step.Type switch
                {
                    RunbookStepType.Script => $$"""clear-temporary-files v1{{"\n"}}{"host":"{{server}}"}""",
                    RunbookStepType.Automation => $$$"""POST {{{AutomationUrl}}}/api/v2/job_templates/7/launch/{{{"\n"}}}{"extra_vars":{"host":"{{{server}}}","service":"nginx"}}""",
                    RunbookStepType.Connector => $"GET {AutomationUrl}/servers/{server}/health?service=nginx",
                    _ => step.Key == "enough" ? "step.clear.freePercent GreaterThan 20" : "step.health.status Equals healthy",
                },
                Output = step.Type == RunbookStepType.Check ? RunbookDocuments.Write(new Dictionary<string, string> { ["value"] = step.Key == "enough" ? "42" : "healthy" }) : RunbookDocuments.Write(step.SampleOutput),
            });
        }

        if (!dry)
        {
            of.Runbook.LastRunAt = run.FinishedAt;
        }

        return run;
    }

    private static async Task<Guid> SeedScriptAsync(ZelvoDbContext db, UserAccount? admin, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var agentRole = await db.Roles.SingleAsync(r => r.Key == BuiltInRoles.Agent, cancellationToken).ConfigureAwait(false);
        var identity = new ApiClient
        {
            Kind = ApiClientKind.Script, Name = "Script: clear-temporary-files", Description = "The identity of a script (Settings → Scripts).", RoleId = agentRole.Id, Scopes = ["incidents.read"],
        };
        var script = new Script
        {
            Key = "clear-temporary-files", Name = T("Clear temporary files", "مسح الملفات المؤقتة"),
            Description = T("Used by the runbook of the same name.", "يستخدمه دليل التشغيل الذي يحمل الاسم نفسه."), ApiClientId = identity.Id, CreatedById = admin?.Id,
        };
        db.ApiClients.Add(identity);
        db.Scripts.Add(script);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var version = new ScriptVersion
        {
            ScriptId = script.Id, Number = 1, Code = ClearCode,
            Inputs = ScriptDocuments.WriteFields([new ScriptField { Key = "host", Type = ScriptFieldType.Text, Required = true, Label = T("Server", "الخادم") }]),
            Outputs = ScriptDocuments.WriteFields(
            [
                new ScriptField { Key = "freedGb", Type = ScriptFieldType.Number, Label = T("Space freed (GB)", "المساحة المحررة (غيغابايت)") },
                new ScriptField { Key = "freePercent", Type = ScriptFieldType.Number, Label = T("Free space (%)", "المساحة الحرة (%)") },
            ]),
            Hosts = [DemoScriptsSeeder.DirectoryHost], RoleId = agentRole.Id, Scopes = ["incidents.read"], TimeoutSeconds = 10, State = ScriptVersionState.Approved, ApprovedById = admin?.Id, ApprovedAt = now,
        };
        db.ScriptVersions.Add(version);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        script.CurrentVersionId = version.Id;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return script.Id;
    }

    private static List<RestOperation> Operations()
    {
        RestOperation Launch(string key, LocalizedText name, int template) => new()
        {
            Key = key, Name = name, Method = "POST", Path = $"/api/v2/job_templates/{template.ToString(CultureInfo.InvariantCulture)}/launch/",
            Body = """{"extra_vars":{"host":"{{input.host}}","service":"{{input.service}}"}}""", ExternalRefPath = "job",
            Results = [new RestResultField("status", T("Status", "الحالة"), "status")],
        };
        return
        [
            Launch("restart-service", T("Restart a service", "إعادة تشغيل خدمة"), 7),
            Launch("start-service", T("Start a service", "بدء خدمة"), 8),
            new RestOperation { Key = "job-status", Name = T("Job status", "حالة المهمة"), Method = "GET", Path = "/api/v2/jobs/{{input.jobId}}/", Results = [new RestResultField("status", T("Status", "الحالة"), "status")] },
            new RestOperation { Key = "job-output", Name = T("Job output", "مخرجات المهمة"), Method = "GET", Path = "/api/v2/jobs/{{input.jobId}}/stdout/?format=json", Results = [new RestResultField("output", T("Output", "المخرجات"), "content")] },
            new RestOperation
            {
                Key = "health", Name = T("Service health", "سلامة الخدمة"), Method = "GET", Path = "/servers/{{input.host}}/health?service={{input.service}}",
                Results = [new RestResultField("status", T("Status", "الحالة"), "status")],
            },
        ];
    }
}
