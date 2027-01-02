using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Zelvo.Data.Localization;
using Zelvo.Data.Runbooks;
using Zelvo.Scripts;

namespace Zelvo.Api.Runbooks;

/// <summary>What a runbook step does (module 29, decision 9 of the Phase 4 plan: only APIs Zelvo already governs).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RunbookStepType>))]
public enum RunbookStepType
{
    /// <summary>An approved version of an X1 script.</summary>
    Script,

    /// <summary>An operation of a REST connector (E7, X3).</summary>
    Connector,

    /// <summary>A tool of a customer's MCP server (E6).</summary>
    Mcp,

    /// <summary>A job on the customer's automation platform: started, then followed until it ends.</summary>
    Automation,

    /// <summary>A condition on an earlier step's output or the alert's state.</summary>
    Check,

    /// <summary>A pause.</summary>
    Wait,

    /// <summary>A person confirms before the run goes on.</summary>
    Confirm,
}

/// <summary>How a condition compares.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RunbookOperator>))]
public enum RunbookOperator
{
    /// <summary>The same text or number.</summary>
    Equals,

    /// <summary>Not the same.</summary>
    NotEquals,

    /// <summary>Has the text in it.</summary>
    Contains,

    /// <summary>Does not have the text in it.</summary>
    NotContains,

    /// <summary>A larger number.</summary>
    GreaterThan,

    /// <summary>A smaller number.</summary>
    LessThan,

    /// <summary>No value.</summary>
    Empty,

    /// <summary>Any value.</summary>
    NotEmpty,
}

/// <summary>The script version a step runs, pinned when the step is saved (decision 10).</summary>
public sealed record RunbookScriptStep(Guid ScriptId, Guid? VersionId = null);

/// <summary>The connector operation a step calls.</summary>
/// <param name="ConnectorId">The REST connector.</param>
/// <param name="Operation">Key of its operation.</param>
/// <param name="Pin">Hash of the operation when the step was saved; a changed operation stops the run.</param>
public sealed record RunbookConnectorStep(Guid ConnectorId, string Operation, string? Pin = null);

/// <summary>The tool of a customer's MCP server a step calls.</summary>
/// <param name="ServerId">The server.</param>
/// <param name="Tool">The tool.</param>
/// <param name="ChangesData">Whether the administrator marked the tool as changing data (kept as it was when the step was saved).</param>
/// <param name="Pin">Hash of the tool's schema when the step was saved.</param>
public sealed record RunbookMcpStep(Guid ServerId, string Tool, bool ChangesData = true, string? Pin = null);

/// <summary>A job on an automation platform, through operations of a REST connector (task R3 ships packages with them).</summary>
/// <param name="ConnectorId">The connector.</param>
/// <param name="Start">Operation that starts the job; its external reference is the job's id.</param>
/// <param name="Status">Operation that reads the job's state, with <c>{{input.jobId}}</c> in its path.</param>
/// <param name="Output">Operation that reads the job's output once it ended, if any.</param>
/// <param name="StatusResult">The value of the status operation that holds the state.</param>
/// <param name="Succeeded">States that mean it worked.</param>
/// <param name="Failed">States that mean it failed.</param>
/// <param name="PollSeconds">Seconds between two looks (5–600).</param>
/// <param name="Pin">Hash of the operations when the step was saved.</param>
public sealed record RunbookAutomationStep(
    Guid ConnectorId, string Start, string Status, string? Output = null, string StatusResult = "status", IReadOnlyList<string>? Succeeded = null, IReadOnlyList<string>? Failed = null,
    int PollSeconds = 15, string? Pin = null);

/// <summary>A condition.</summary>
/// <param name="Source"><c>alert.state</c>, <c>step.&lt;key&gt;.&lt;output&gt;</c> (checks) or an output's key (when a step counts as failed).</param>
/// <param name="Operator">Comparison.</param>
/// <param name="Value">What it is compared with (placeholders allowed).</param>
public sealed record RunbookCondition(string Source, RunbookOperator Operator, string? Value = null);

/// <summary>A check: a condition tried several times.</summary>
/// <param name="Condition">The condition.</param>
/// <param name="Attempts">Tries (1–60).</param>
/// <param name="DelaySeconds">Seconds between tries (5–3,600). A new try reads the value again when the step it comes from only reads.</param>
public sealed record RunbookCheckStep(RunbookCondition Condition, int Attempts = 1, int DelaySeconds = 30);

/// <summary>A step of a runbook.</summary>
public sealed record RunbookStep
{
    /// <summary>Key: a letter, then letters and digits.</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>What it does.</summary>
    public RunbookStepType Type { get; init; }

    /// <summary>Name in English and Arabic.</summary>
    public LocalizedText Name { get; init; } = new(null, null);

    /// <summary>Longest time it may take; null: the type's default.</summary>
    public int? TimeoutSeconds { get; init; }

    /// <summary>Input key → text with placeholders.</summary>
    public Dictionary<string, string> Inputs { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Script steps.</summary>
    public RunbookScriptStep? Script { get; init; }

    /// <summary>Connector steps.</summary>
    public RunbookConnectorStep? Connector { get; init; }

    /// <summary>MCP tool steps.</summary>
    public RunbookMcpStep? Mcp { get; init; }

    /// <summary>Automation jobs.</summary>
    public RunbookAutomationStep? Automation { get; init; }

    /// <summary>Checks.</summary>
    public RunbookCheckStep? Check { get; init; }

    /// <summary>Waits: seconds (1–86,400).</summary>
    public int? WaitSeconds { get; init; }

    /// <summary>Confirm: what the person is asked.</summary>
    public LocalizedText? Message { get; init; }

    /// <summary>The step failed when this is true of its outputs, although the call itself worked.</summary>
    public RunbookCondition? FailWhen { get; init; }

    /// <summary>Go on with the next step when this one fails.</summary>
    public bool ContinueOnFailure { get; init; }

    /// <summary>Undoes this step when a later one fails.</summary>
    public RunbookStep? Rollback { get; init; }

    /// <summary>Output a dry run uses for steps it does not carry out.</summary>
    public Dictionary<string, string> SampleOutput { get; init; } = new(StringComparer.Ordinal);

    /// <summary>The time limit with the type's default.</summary>
    [JsonIgnore]
    public int EffectiveTimeout => TimeoutSeconds ?? Type switch
    {
        RunbookStepType.Script or RunbookStepType.Connector or RunbookStepType.Mcp => 60,
        RunbookStepType.Automation => 3600,
        _ => 24 * 3600,
    };
}

/// <summary>An input of a runbook: X1's field with where its value comes from.</summary>
public sealed record RunbookInput
{
    /// <summary>Key.</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>Label in English and Arabic.</summary>
    public LocalizedText Label { get; init; } = new(null, null);

    /// <summary>Type.</summary>
    public ScriptFieldType Type { get; init; } = ScriptFieldType.Text;

    /// <summary>A run is refused without it.</summary>
    public bool Required { get; init; }

    /// <summary>Its value unless the person gives one, with placeholders such as <c>{{alert.host}}</c>.</summary>
    public string? Default { get; init; }
}

/// <summary>A problem of a runbook's draft.</summary>
/// <param name="Step">Key of the step, if it is one's.</param>
/// <param name="Code">Code the editor words in the person's language.</param>
/// <param name="Detail">What it is about.</param>
public sealed record RunbookProblem(string? Step, string Code, string? Detail = null);

/// <summary>Reading, checking and rendering the JSON of runbooks.</summary>
public static partial class RunbookDocuments
{
    /// <summary>Longest value kept of one output.</summary>
    public const int ValueMaxLength = 4000;

    /// <summary>JSON as stored and returned.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Values of the alert group a template may use.</summary>
    public static IReadOnlyList<string> AlertValues { get; } = ["id", "title", "severity", "state", "host"];

    /// <summary>Values of the incident a template may use.</summary>
    public static IReadOnlyList<string> IncidentValues { get; } = ["id", "number", "title", "priority", "state"];

    /// <summary>Values of the configuration item a template may use (its attributes as <c>item.&lt;key&gt;</c>).</summary>
    public static IReadOnlyList<string> ItemValues { get; } = ["id", "number", "name"];

    /// <summary>Values of the person who started the run.</summary>
    public static IReadOnlyList<string> PersonValues { get; } = ["name", "email"];

    [GeneratedRegex(@"\{\{\s*([a-zA-Z][a-zA-Z0-9._:/-]{0,199})\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    /// <summary>Steps from their stored JSON.</summary>
    public static List<RunbookStep> ReadSteps(string? json) => Read<List<RunbookStep>>(json) ?? [];

    /// <summary>Inputs from their stored JSON.</summary>
    public static List<RunbookInput> ReadInputs(string? json) => Read<List<RunbookInput>>(json) ?? [];

    /// <summary>A string map from its stored JSON.</summary>
    public static Dictionary<string, string?> ReadValues(string? json) => Read<Dictionary<string, string?>>(json) ?? new(StringComparer.Ordinal);

    /// <summary>As stored.</summary>
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);

    private static T? Read<T>(string? json)
        where T : class
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>When a version may start by itself (task R2); null when it says nothing.</summary>
    public static RunbookAutomatic? ReadAutomatic(string? json) =>
        json is null || json.Trim() is "" or "{}" ? null : Read<RunbookAutomatic>(json);

    /// <summary>SHA-256 of what a version does; a change of any of it needs a new dry run.</summary>
    public static string Hash(RunbookVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        // Read and written again, so JSON as the database reformatted it hashes the same.
        var content = Write(new
        {
            steps = ReadSteps(version.Steps),
            inputs = ReadInputs(version.Inputs),
            classes = version.ClassIds.Order().ToArray(),
            items = version.ItemIds.Order().ToArray(),
            groups = version.GroupIds.Order().ToArray(),
            version.ChangesSystems,
            version.ChangeTemplateId,
            automatic = ReadAutomatic(version.Automatic),
        });
        return HashText(content);
    }

    /// <summary>SHA-256 of <paramref name="text"/> in hexadecimal.</summary>
    public static string HashText(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The placeholder names in <paramref name="template"/>.</summary>
    public static IEnumerable<string> PlaceholdersIn(string? template) =>
        template is null ? [] : Placeholder().Matches(template).Select(m => m.Groups[1].Value);

    /// <summary>
    /// Puts <paramref name="values"/> into <paramref name="template"/> once: values are data, so
    /// placeholders inside them are never filled in turn. Unknown ones become empty.
    /// </summary>
    public static string Fill(string? template, IReadOnlyDictionary<string, string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return template is null ? string.Empty : Placeholder().Replace(template, m => values.GetValueOrDefault(m.Groups[1].Value) ?? string.Empty);
    }

    /// <summary>Whether <paramref name="condition"/> holds for <paramref name="actual"/>.</summary>
    public static bool Holds(RunbookOperator op, string? actual, string? expected)
    {
        var a = actual?.Trim() ?? string.Empty;
        var e = expected?.Trim() ?? string.Empty;
        var numbers = decimal.TryParse(a, NumberStyles.Number, CultureInfo.InvariantCulture, out var x) & decimal.TryParse(e, NumberStyles.Number, CultureInfo.InvariantCulture, out var y);
        return op switch
        {
            RunbookOperator.Equals => numbers ? x == y : a.Equals(e, StringComparison.OrdinalIgnoreCase),
            RunbookOperator.NotEquals => numbers ? x != y : !a.Equals(e, StringComparison.OrdinalIgnoreCase),
            RunbookOperator.Contains => a.Contains(e, StringComparison.OrdinalIgnoreCase),
            RunbookOperator.NotContains => !a.Contains(e, StringComparison.OrdinalIgnoreCase),
            RunbookOperator.GreaterThan => numbers && x > y,
            RunbookOperator.LessThan => numbers && x < y,
            RunbookOperator.Empty => a.Length == 0,
            RunbookOperator.NotEmpty => a.Length > 0,
            _ => false,
        };
    }

    /// <summary>The key of the step a check reads from (<c>step.&lt;key&gt;.&lt;output&gt;</c>), if any.</summary>
    public static string? SourceStep(string? source) =>
        source?.Split('.') is ["step", { Length: > 0 } key, ..] ? key : null;

    /// <summary>A step's values as its output shown and kept: at most <see cref="ValueMaxLength"/> characters each.</summary>
    public static Dictionary<string, string?> Cut(IEnumerable<KeyValuePair<string, string?>> values) =>
        values.ToDictionary(v => v.Key, v => v.Value is { Length: > ValueMaxLength } text ? string.Concat(text.AsSpan(0, ValueMaxLength - 1), "…") : v.Value, StringComparer.Ordinal);

    /// <summary>
    /// What is wrong with the shape of <paramref name="inputs"/> and <paramref name="steps"/>:
    /// keys, required parts, ranges and placeholders. Whether the scripts, connectors and tools
    /// exist is checked by <see cref="RunbookParts"/>.
    /// </summary>
    public static List<RunbookProblem> Check(IReadOnlyList<RunbookInput> inputs, IReadOnlyList<RunbookStep> steps)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(steps);
        var problems = new List<RunbookProblem>();
        foreach (var problem in ScriptDocuments.CheckFields([.. inputs.Select(i => new ScriptField { Key = i.Key, Label = i.Label ?? new(null, null), Type = i.Type, Required = i.Required })]))
        {
            problems.Add(new(null, "input-invalid", problem));
        }

        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            foreach (var name in PlaceholdersIn(input.Default).Where(n => !Known(n, [], new HashSet<string>(StringComparer.Ordinal)) || n.StartsWith("step.", StringComparison.Ordinal)))
            {
                problems.Add(new(null, "placeholder-unknown", $"{input.Key}: {name}"));
            }

            if (input.Default is { Length: > 1000 })
            {
                problems.Add(new(null, "text-too-long", input.Key));
            }
        }

        if (steps.Count == 0)
        {
            problems.Add(new(null, "no-steps"));
        }
        else if (steps.Count > RunbookVersion.MaxSteps)
        {
            problems.Add(new(null, "too-many-steps", RunbookVersion.MaxSteps.ToString(CultureInfo.InvariantCulture)));
        }

        var keys = inputs.Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var step in steps)
        {
            if (step.Key is null || !ScriptDocuments.FieldKey().IsMatch(step.Key))
            {
                problems.Add(new(step.Key, "key-invalid", step.Key));
            }
            else if (known.Contains(step.Key))
            {
                problems.Add(new(step.Key, "key-twice", step.Key));
            }

            CheckStep(step, keys, known, problems);
            if (step.Key is not null)
            {
                known.Add(step.Key);
            }

            if (step.Rollback is { } undo)
            {
                if (undo.Type is not (RunbookStepType.Script or RunbookStepType.Connector or RunbookStepType.Mcp or RunbookStepType.Automation) || undo.Rollback is not null)
                {
                    problems.Add(new(step.Key, "rollback-type"));
                }
                else
                {
                    CheckStep(undo with { Key = step.Key ?? string.Empty }, keys, known, problems);
                }
            }
        }

        return problems;
    }

    private static void CheckStep(RunbookStep step, HashSet<string> inputs, HashSet<string> earlier, List<RunbookProblem> problems)
    {
        void Add(string code, string? detail = null) => problems.Add(new(step.Key, code, detail));
        if (step.Name is not { HasAnyValue: true } || step.Name.En?.Length > 200 || step.Name.Ar?.Length > 200)
        {
            Add("name-required");
        }

        var limit = step.Type switch
        {
            RunbookStepType.Script or RunbookStepType.Connector or RunbookStepType.Mcp => 300,
            RunbookStepType.Automation => 24 * 3600,
            _ => 7 * 24 * 3600,
        };
        if (step.TimeoutSeconds is { } timeout && (timeout < 1 || timeout > limit))
        {
            Add("timeout-range", limit.ToString(CultureInfo.InvariantCulture));
        }

        switch (step.Type)
        {
            case RunbookStepType.Script when step.Script is null || step.Script.ScriptId == Guid.Empty:
                Add("script-required");
                break;
            case RunbookStepType.Connector when step.Connector is null || step.Connector.ConnectorId == Guid.Empty || string.IsNullOrWhiteSpace(step.Connector.Operation):
                Add("connector-required");
                break;
            case RunbookStepType.Mcp when step.Mcp is null || step.Mcp.ServerId == Guid.Empty || string.IsNullOrWhiteSpace(step.Mcp.Tool):
                Add("tool-required");
                break;
            case RunbookStepType.Automation:
                if (step.Automation is not { } job || job.ConnectorId == Guid.Empty || string.IsNullOrWhiteSpace(job.Start) || string.IsNullOrWhiteSpace(job.Status)
                    || string.IsNullOrWhiteSpace(job.StatusResult) || job.Succeeded is not { Count: > 0 and <= 20 } || job.Failed is { Count: > 20 })
                {
                    Add("automation-required");
                }
                else if (job.PollSeconds is < 5 or > 600)
                {
                    Add("poll-range");
                }

                break;
            case RunbookStepType.Check:
                if (step.Check?.Condition is not { } condition || string.IsNullOrWhiteSpace(condition.Source))
                {
                    Add("check-required");
                    break;
                }

                if (condition.Source != "alert.state" && (SourceStep(condition.Source) is not { } source || !earlier.Contains(source) || condition.Source.Split('.').Length != 3))
                {
                    Add("check-source", condition.Source);
                }

                if (step.Check.Attempts is < 1 or > 60 || step.Check.DelaySeconds is < 5 or > 3600)
                {
                    Add("check-range");
                }

                break;
            case RunbookStepType.Wait when step.WaitSeconds is not (>= 1 and <= 86_400):
                Add("wait-range");
                break;
            case RunbookStepType.Confirm when step.Message is not { HasAnyValue: true } || step.Message.En?.Length > 1000 || step.Message.Ar?.Length > 1000:
                Add("message-required");
                break;
        }

        if (step.Inputs is { Count: > ScriptField.MaxFields } || step.SampleOutput is { Count: > ScriptField.MaxFields })
        {
            Add("too-many-inputs");
        }

        foreach (var (key, template) in step.Inputs ?? [])
        {
            if (template is { Length: > 4000 })
            {
                Add("text-too-long", key);
            }
        }

        var texts = (step.Inputs ?? []).Values.Append(step.Check?.Condition?.Value).Append(step.FailWhen?.Value).Append(step.Message?.En).Append(step.Message?.Ar);
        foreach (var name in texts.SelectMany(PlaceholdersIn).Distinct(StringComparer.Ordinal))
        {
            if (!Known(name, inputs, earlier))
            {
                Add("placeholder-unknown", name);
            }
        }
    }

    private static bool Known(string name, HashSet<string> inputs, HashSet<string> steps)
    {
        var parts = name.Split('.', 3);
        return parts switch
        {
            ["input", var key] => inputs.Contains(key),
            ["alert", "label", { Length: > 0 }] => true,
            ["alert", var value] => AlertValues.Contains(value, StringComparer.Ordinal),
            ["incident", var value] => IncidentValues.Contains(value, StringComparer.Ordinal),
            ["person", var value] => PersonValues.Contains(value, StringComparer.Ordinal),
            // Attributes differ per class: an item without the attribute gives an empty value.
            ["item", { Length: > 0 }] => true,
            ["runbook" or "run", "number"] or ["run", "id"] => true,
            ["step", var key, { Length: > 0 }] => steps.Contains(key),
            _ => false,
        };
    }

    /// <summary>A text as the JSON type a tool's schema asks for (numbers and true/false), else as text.</summary>
    public static JsonNode? ForSchema(JsonElement? schema, string key, string text)
    {
        if (schema is { ValueKind: JsonValueKind.Object } s && s.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object
            && properties.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.Object && property.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String)
        {
            return type.GetString() switch
            {
                "integer" or "number" => ScriptDocuments.Typed(ScriptFieldType.Number, text),
                "boolean" => ScriptDocuments.Typed(ScriptFieldType.Boolean, text),
                "object" or "array" => ScriptDocuments.Typed(ScriptFieldType.Json, text),
                _ => JsonValue.Create(text),
            };
        }

        return JsonValue.Create(text);
    }
}
