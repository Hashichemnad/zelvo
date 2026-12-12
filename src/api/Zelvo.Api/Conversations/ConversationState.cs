using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zelvo.Api.Conversations;

/// <summary>
/// What the virtual agent collected in a conversation (task V1), kept as JSON in
/// <c>chat_sessions.collected</c> and given to the member of staff at handover: the services it
/// answered about, the ticket numbers the person mentioned (their own only), its one-line summary
/// and the files sent. Task V2 adds the request being filled in and the action being asked for.
/// </summary>
internal sealed record ConversationState
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Services the virtual agent answered about (cited), oldest first.</summary>
    public List<Guid> Services { get; init; } = [];

    /// <summary>Numbers of the person's own tickets they mentioned.</summary>
    public List<string> Tickets { get; init; } = [];

    /// <summary>The virtual agent's one-line summary of what the person needs (from the handover).</summary>
    public string? Summary { get; set; }

    /// <summary>Files the person sent in the chat.</summary>
    public int Files { get; set; }

    /// <summary>Task V2: the catalog request being filled in.</summary>
    public RequestDraft? Request { get; set; }

    /// <summary>Task V2: the approved action being asked for.</summary>
    public ActionDraft? Action { get; set; }

    public static ConversationState Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ConversationState();
        }

        try
        {
            return JsonSerializer.Deserialize<ConversationState>(json, Json) ?? new ConversationState();
        }
        catch (JsonException)
        {
            return new ConversationState();
        }
    }

    public string Write() => JsonSerializer.Serialize(this, Json);

    /// <summary>Adds <paramref name="id"/> once.</summary>
    public void AddService(Guid id)
    {
        if (!Services.Contains(id) && Services.Count < 20)
        {
            Services.Add(id);
        }
    }

    /// <summary>Adds <paramref name="number"/> once.</summary>
    public void AddTicket(string number)
    {
        if (!Tickets.Contains(number, StringComparer.Ordinal) && Tickets.Count < 20)
        {
            Tickets.Add(number);
        }
    }
}

/// <summary>Task V2: a catalog request asked question by question.</summary>
internal sealed record RequestDraft
{
    /// <summary>The service.</summary>
    public Guid ServiceId { get; init; }

    /// <summary>The published form version the questions come from (none: title and description only).</summary>
    public Guid? FormVersionId { get; init; }

    /// <summary>Answers so far, by field key (as the form engine takes them).</summary>
    public Dictionary<string, JsonElement> Answers { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Optional fields and documents (<c>doc:</c> prefix) the person skipped.</summary>
    public List<string> Skipped { get; init; } = [];

    /// <summary>Required documents uploaded so far: document key → attachment ids.</summary>
    public Dictionary<string, List<Guid>> Documents { get; init; } = new(StringComparer.Ordinal);

    /// <summary>The field or document being asked (<c>doc:</c> prefix for documents); null when the summary waits for confirmation.</summary>
    public string? Asking { get; set; }

    /// <summary>Title and description the person gave (services without a form).</summary>
    public string? Details { get; set; }

    /// <summary>The summary was shown and waits for yes or no.</summary>
    public bool Confirming { get; set; }
}

/// <summary>Task V2: an approved action being asked for.</summary>
internal sealed record ActionDraft
{
    /// <summary>The action.</summary>
    public Guid ActionId { get; init; }

    /// <summary>Inputs so far.</summary>
    public Dictionary<string, string> Inputs { get; init; } = new(StringComparer.Ordinal);

    /// <summary>The input being asked; null when inputs are complete.</summary>
    public string? Asking { get; set; }

    /// <summary>SHA-256 of the one-time code sent to the person's email (sensitive actions on WhatsApp, SMS and Teams).</summary>
    public string? CodeHash { get; set; }

    /// <summary>When the code stops working.</summary>
    public DateTimeOffset? CodeExpiresAt { get; set; }

    /// <summary>Wrong codes so far.</summary>
    public int CodeAttempts { get; set; }

    /// <summary>
    /// Task M4 (decision 22): SHA-256 of the secret of the one-time sign-in link sent with the code;
    /// opening it and signing in as the conversation's person proves who they are. Expires with the code.
    /// </summary>
    public string? LinkHash { get; set; }

    /// <summary>The person's identity was proven for this action.</summary>
    public bool Verified { get; set; }

    /// <summary>The summary was shown and waits for yes or no.</summary>
    public bool Confirming { get; set; }
}
