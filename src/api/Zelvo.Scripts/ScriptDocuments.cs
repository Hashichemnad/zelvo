using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Zelvo.Data.Localization;

namespace Zelvo.Scripts;

/// <summary>The type of an input or output of a script.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ScriptFieldType>))]
public enum ScriptFieldType
{
    /// <summary>A string.</summary>
    Text,

    /// <summary>A number.</summary>
    Number,

    /// <summary>true or false.</summary>
    Boolean,

    /// <summary>Any JSON value (objects, lists).</summary>
    Json,
}

/// <summary>An input or output of a script (a small schema; task X1).</summary>
public sealed record ScriptField
{
    /// <summary>Most inputs or outputs.</summary>
    public const int MaxFields = 30;

    /// <summary>Key: a letter, then letters and digits.</summary>
    public required string Key { get; init; }

    /// <summary>Label in English and Arabic.</summary>
    public LocalizedText Label { get; init; } = new(null, null);

    /// <summary>Its type.</summary>
    public ScriptFieldType Type { get; init; } = ScriptFieldType.Text;

    /// <summary>Inputs only: the run is refused without it.</summary>
    public bool Required { get; init; }
}

/// <summary>Tenant settings of scripts (<c>scripts.settings</c>; decision 3).</summary>
/// <param name="SelfApproval">Authors may approve their own versions (for organisations with one administrator); off by default.</param>
/// <param name="RunsPerMinute">Most runs of the tenant's scripts started in a minute (1–600, default 60).</param>
public sealed record ScriptSettingsValue(bool SelfApproval, int RunsPerMinute)
{
    /// <summary>The setting's key.</summary>
    public const string Key = "scripts.settings";

    /// <summary>Until an administrator changes them.</summary>
    public static ScriptSettingsValue Default { get; } = new(false, 60);

    /// <summary>Whether the values are in range.</summary>
    public bool IsValid() => RunsPerMinute is >= 1 and <= 600;
}

/// <summary>
/// The workflow action "Run a script" (task X1, decision 2): which script, its inputs (text with
/// the connectors' placeholders, such as <c>{{ticket.number}}</c>), and what happens to its
/// outputs: an internal note on the ticket and, optionally, answers on the ticket's form.
/// </summary>
public sealed record ScriptActionDocument
{
    /// <summary>The script.</summary>
    public Guid ScriptId { get; init; }

    /// <summary>Input key → text with placeholders.</summary>
    public Dictionary<string, string> Inputs { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Write the outputs as an internal note (on by default).</summary>
    public bool Note { get; init; } = true;

    /// <summary>Output key → key of a field of the ticket's form whose answer it fills.</summary>
    public Dictionary<string, string> Fields { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>Reading and checking the JSON of scripts.</summary>
public static partial class ScriptDocuments
{
    /// <summary>JSON as the API writes it.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);

    /// <summary>A key of an input, output or form field.</summary>
    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9]{0,39}$", RegexOptions.CultureInvariant)]
    public static partial Regex FieldKey();

    /// <summary>A secret's name.</summary>
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
    public static partial Regex SecretName();

    /// <summary>A host name <c>zelvo.http</c> may call (exact, no wildcards, optional port).</summary>
    [GeneratedRegex(@"^(?=.{1,253}(:\d{1,5})?$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{0,61}[a-z0-9](:\d{1,5})?$", RegexOptions.CultureInvariant)]
    public static partial Regex HostName();

    [GeneratedRegex(@"\{\{\s*([a-zA-Z]+\.[a-zA-Z]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    /// <summary>Fields from their stored JSON (empty when unreadable).</summary>
    public static List<ScriptField> ReadFields(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<ScriptField>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Fields as stored JSON.</summary>
    public static string WriteFields(IEnumerable<ScriptField> fields) => JsonSerializer.Serialize(fields, Json);

    /// <summary>Problems of a list of inputs or outputs (empty when acceptable).</summary>
    public static List<string> CheckFields(IReadOnlyList<ScriptField>? fields)
    {
        var problems = new List<string>();
        if (fields is null)
        {
            return problems;
        }

        if (fields.Count > ScriptField.MaxFields)
        {
            problems.Add($"At most {ScriptField.MaxFields} fields.");
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            if (field.Key is null || !FieldKey().IsMatch(field.Key))
            {
                problems.Add($"'{field.Key}' is not a key: a letter, then letters and digits.");
            }
            else if (!keys.Add(field.Key))
            {
                problems.Add($"'{field.Key}' is there twice.");
            }

            if (field.Label is { } label && (label.En?.Length > 200 || label.Ar?.Length > 200))
            {
                problems.Add($"The label of '{field.Key}' is longer than 200 characters.");
            }
        }

        return problems;
    }

    /// <summary>The workflow action from a run's stored JSON.</summary>
    public static ScriptActionDocument? ReadAction(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ScriptActionDocument>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Checks <paramref name="input"/> against <paramref name="fields"/>: required inputs present,
    /// values of the right type, no unknown keys except <c>ticket</c> (workflow runs). Returns problems.
    /// </summary>
    public static List<string> CheckInput(IReadOnlyList<ScriptField> fields, JsonObject input)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        foreach (var field in fields)
        {
            var value = input[field.Key];
            if (value is null)
            {
                if (field.Required)
                {
                    problems.Add($"{field.Key}: required.");
                }

                continue;
            }

            var ok = field.Type switch
            {
                ScriptFieldType.Text => value is JsonValue v && v.GetValueKind() == JsonValueKind.String,
                ScriptFieldType.Number => value is JsonValue n && n.GetValueKind() == JsonValueKind.Number,
                ScriptFieldType.Boolean => value is JsonValue b && b.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
                _ => true,
            };
            if (!ok)
            {
                problems.Add($"{field.Key}: must be {field.Type.ToString().ToLowerInvariant()}.");
            }
        }

        foreach (var (key, _) in input)
        {
            if (key != "ticket" && fields.All(f => f.Key != key))
            {
                problems.Add($"{key}: not an input of this script.");
            }
        }

        return problems;
    }

    /// <summary>Fills <c>{{placeholders}}</c> in <paramref name="template"/> from <paramref name="values"/> (unknown ones become empty).</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, string?> values) =>
        Placeholder().Replace(template ?? string.Empty, m => values.TryGetValue(m.Groups[1].Value, out var value) ? value ?? string.Empty : string.Empty);

    /// <summary>A filled-in text as the input's type (numbers and true/false parsed; text as it is).</summary>
    public static JsonNode? Typed(ScriptFieldType type, string text) => type switch
    {
        ScriptFieldType.Number when decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) => JsonValue.Create(number),
        ScriptFieldType.Number => null,
        ScriptFieldType.Boolean => JsonValue.Create(text.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)),
        ScriptFieldType.Json => TryParse(text),
        _ => JsonValue.Create(text),
    };

    /// <summary>A short text of an output value, for notes and form answers.</summary>
    public static string? Text(JsonNode? value) => value switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        _ => value.ToJsonString(Json),
    };

    private static JsonNode? TryParse(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return JsonValue.Create(text);
        }
    }
}
