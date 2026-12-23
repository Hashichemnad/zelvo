using System.Diagnostics;
using Zelvo.Data;
using Zelvo.Data.Connectors;
using Zelvo.Data.Integrations;
using Zelvo.Integrations;

namespace Zelvo.Connectors;

/// <summary>Writes the calls of a connector made outside its queue (virtual agent actions, runbook steps) in the integration log, personal data masked.</summary>
public static class ExchangeRecorder
{
    /// <summary>Stages an entry for each exchange of <paramref name="log"/>; saved by the caller.</summary>
    public static void Record(ZelvoDbContext db, Connector connector, string operation, ExchangeLog log, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(connector);
        ArgumentNullException.ThrowIfNull(log);
        foreach (var exchange in log.Exchanges)
        {
            var url = new Uri(exchange.Url);
            db.IntegrationLog.Add(new IntegrationLogEntry
            {
                TenantId = connector.TenantId,
                OccurredAt = now,
                Direction = IntegrationDirection.Outgoing,
                EventType = $"connector.rest.{operation}",
                Method = exchange.Method,
                Target = Cut(url.GetLeftPart(UriPartial.Path) + PersonalDataMasker.MaskQueryString(url.Query), IntegrationLogEntry.TargetMaxLength),
                StatusCode = exchange.Status,
                DurationMs = exchange.DurationMs,
                RequestBody = PersonalDataMasker.MaskBody(exchange.RequestBody, exchange.RequestType ?? "application/json", IntegrationLogEntry.BodyMaxLength),
                ResponseBody = PersonalDataMasker.MaskBody(exchange.ResponseBody, exchange.ResponseType, IntegrationLogEntry.BodyMaxLength),
                Error = exchange.Error is null ? null : Cut(PersonalDataMasker.MaskText(exchange.Error), IntegrationLogEntry.ErrorMaxLength),
                CorrelationId = Activity.Current?.TraceId.ToString(),
            });
        }
    }

    private static string Cut(string value, int max) => value.Length <= max ? value : string.Concat(value.AsSpan(0, max - 1), "…");
}
