using System.Net;
using System.Text.Json;

namespace Zelvo.Sdk;

/// <summary>
/// A request the API refused, with its problem details (RFC 9457): the HTTP status, Zelvo's stable
/// <see cref="Code"/> (for example <c>validation-failed</c>, <c>version-mismatch</c>,
/// <c>rate-limited</c>, <c>module-not-licensed</c>), the title and, for validation, the errors per field.
/// </summary>
public sealed class ZelvoApiException : Exception
{
    /// <summary>A refusal.</summary>
    public ZelvoApiException(HttpStatusCode status, string? code, string? title, string? detail, IReadOnlyDictionary<string, string[]> errors, string? body)
        : base($"{(int)status} {code ?? "error"}: {title ?? detail ?? "The request was refused."}")
    {
        Status = status;
        Code = code;
        Title = title;
        Detail = detail;
        Errors = errors;
        Body = body;
    }

    /// <summary>The HTTP status.</summary>
    public HttpStatusCode Status { get; }

    /// <summary>Zelvo's problem code, when the API sent problem details.</summary>
    public string? Code { get; }

    /// <summary>The problem's title.</summary>
    public string? Title { get; }

    /// <summary>The problem's detail.</summary>
    public string? Detail { get; }

    /// <summary>Validation errors by field.</summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    /// <summary>The answer's body (at most 64 KB).</summary>
    public string? Body { get; }

    /// <summary>The answer was 412: the record changed since its ETag was read.</summary>
    public bool IsVersionMismatch => Status == HttpStatusCode.PreconditionFailed;

    internal static async Task<ZelvoApiException> FromResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (text.Length > 64 * 1024)
            {
                text = text[..(64 * 1024)];
            }

            string? code = null, title = null, detail = null;
            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            try
            {
                using var json = JsonDocument.Parse(text);
                var root = json.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    code = Text(root, "code") ?? Text(root, "error");
                    title = Text(root, "title") ?? Text(root, "error_description");
                    detail = Text(root, "detail");
                    if (root.TryGetProperty("errors", out var list) && list.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var field in list.EnumerateObject())
                        {
                            errors[field.Name] = field.Value.ValueKind == JsonValueKind.Array
                                ? [.. field.Value.EnumerateArray().Select(e => e.ToString())]
                                : [field.Value.ToString()];
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Not JSON: the status is enough.
            }

            return new ZelvoApiException(response.StatusCode, code, title, detail, errors, text.Length == 0 ? null : text);
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
