using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zelvo.Api.Installation;
using Zelvo.Api.Tenancy;
using Zelvo.Connectors;
using Zelvo.Data;
using Zelvo.Data.Apps;
using Zelvo.Data.Auditing;
using Zelvo.Data.Connectors;
using Zelvo.Data.Integrations;
using Zelvo.Data.Localization;
using Zelvo.Data.Tenancy;
using Zelvo.Integrations;
using Zelvo.Secrets;

namespace Zelvo.Api.Library;

/// <summary>What reading a lookup's items gave.</summary>
/// <param name="Ok">The items were read.</param>
/// <param name="Items">How many items the list offers now.</param>
/// <param name="Error">Why not.</param>
internal sealed record LookupRefresh(bool Ok, int Items, string? Error);

/// <summary>
/// Form-field lookups (task X3; product owner decision 21): a data list (K3) whose items the API
/// reads from a GET operation of an E7 REST connector, never the browser. The items are kept for
/// the lookup's minutes and read again by <see cref="LookupJobs"/>; dropdown and radio fields that
/// take their options from the list offer them, and answers are checked against them again at
/// submission (K3's <c>DataListOptions</c>). Items that are no longer offered are switched off,
/// never deleted, so earlier answers keep their label. Every call is in the integration log.
/// </summary>
internal sealed class FieldLookups(ZelvoDbContext db, IConnectorClients clients, ISecretProtector secrets, IAuditLog audit, TimeProvider time)
{
    /// <summary>Reads <paramref name="list"/>'s items now; saves.</summary>
    public async Task<LookupRefresh> RefreshAsync(DataList list, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(list);
        var now = time.GetUtcNow();
        var connector = list.LookupConnectorId is { } id ? await db.Connectors.SingleOrDefaultAsync(c => c.Id == id, cancellationToken).ConfigureAwait(false) : null;
        var settings = connector is null ? null : ConnectorSettings.Read(connector.Settings).Rest;
        var operation = settings?.Operations.FirstOrDefault(o => o.Key == list.LookupOperation);
        if (connector is not { Active: true, Kind: ConnectorKind.Rest } || settings is null || operation is not { Method: "GET" })
        {
            return await FailAsync(list, now, "The lookup's connector is switched off or its GET operation is gone.", cancellationToken).ConfigureAwait(false);
        }

        // No ticket: placeholders are empty except the organisation's name.
        var values = RestSettings.Placeholders.ToDictionary(p => p, _ => (string?)null, StringComparer.Ordinal);
        var path = RestSettings.Render(operation.Path, values, Uri.EscapeDataString);
        var baseUrl = new Uri(settings.BaseUrl.TrimEnd('/') + "/");
        var url = new Uri(baseUrl, path.TrimStart('/'));
        if (!string.Equals(url.Host, baseUrl.Host, StringComparison.OrdinalIgnoreCase) || !url.AbsolutePath.StartsWith(baseUrl.AbsolutePath, StringComparison.Ordinal))
        {
            return await FailAsync(list, now, "The operation's path leaves the connector's address.", cancellationToken).ConfigureAwait(false);
        }

        var log = new ExchangeLog();
        RestAnswer? answer = null;
        string? error = null;
        try
        {
            answer = await clients.CallAsync(connector, settings, await ConnectorSecrets.ReadAsync(secrets, connector, cancellationToken).ConfigureAwait(false),
                new RestCall("GET", url, settings.Headers, null), log, cancellationToken).ConfigureAwait(false);
        }
        catch (ConnectorException ex)
        {
            error = ex.Summary;
        }

        Log(connector, log, now);
        if (answer is not { Status: >= 200 and < 300 })
        {
            return await FailAsync(list, now, error ?? (answer is null ? "The call failed." : $"{url.Host} answered {answer.Status}."), cancellationToken).ConfigureAwait(false);
        }

        JsonNode? json;
        try
        {
            json = JsonNode.Parse(answer.Body);
        }
        catch (JsonException)
        {
            json = null;
        }

        if (Node(json, list.LookupItemsPath) is not JsonArray array)
        {
            return await FailAsync(list, now, "The answer has no list at the lookup's path.", cancellationToken).ConfigureAwait(false);
        }

        var read = new List<(string Key, LocalizedText Label)>();
        foreach (var item in array.Take(DataList.MaxItems))
        {
            var key = Text(Node(item, list.LookupValuePath));
            if (key is null || key.Length > DataListItem.KeyMaxLength || read.Any(r => r.Key == key))
            {
                continue;
            }

            var en = Cut(Text(Node(item, list.LookupLabelPath)));
            var ar = list.LookupLabelArPath is { Length: > 0 } arPath ? Cut(Text(Node(item, arPath))) : null;
            read.Add((key, new LocalizedText(en ?? (ar is null ? key : null), ar)));
        }

        var existing = await db.DataListItems.Where(i => i.DataListId == list.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var byKey = existing.ToDictionary(i => i.Key, StringComparer.Ordinal);
        for (var n = 0; n < read.Count; n++)
        {
            var (key, label) = read[n];
            if (byKey.TryGetValue(key, out var item))
            {
                item.Label = label;
                item.Active = true;
                item.Position = n + 1;
            }
            else
            {
                db.DataListItems.Add(new DataListItem { DataListId = list.Id, Key = key, Label = label, Position = n + 1 });
            }
        }

        // Items no longer offered are switched off, never deleted (earlier answers keep their label).
        var keys = read.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var item in existing.Where(i => !keys.Contains(i.Key)))
        {
            item.Active = false;
        }

        list.LookupRefreshedAt = now;
        list.LookupError = null;
        list.UpdatedAt = now;
        audit.Add(AuditCategory.Change, "library.lookup.refreshed", "data_list", list.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["key"] = list.Key, ["items"] = read.Count, ["connectorId"] = connector.Id });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new LookupRefresh(true, read.Count, null);
    }

    private async Task<LookupRefresh> FailAsync(DataList list, DateTimeOffset now, string error, CancellationToken cancellationToken)
    {
        // A failed read keeps the items read before; it is tried again after the lookup's minutes.
        list.LookupRefreshedAt = now;
        list.LookupError = error.Length <= 500 ? error : error[..500];
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new LookupRefresh(false, await db.DataListItems.CountAsync(i => i.DataListId == list.Id && i.Active, cancellationToken).ConfigureAwait(false), list.LookupError);
    }

    private void Log(Connector connector, ExchangeLog log, DateTimeOffset now)
    {
        foreach (var exchange in log.Exchanges)
        {
            var target = new Uri(exchange.Url);
            db.IntegrationLog.Add(new IntegrationLogEntry
            {
                TenantId = connector.TenantId,
                OccurredAt = now,
                Direction = IntegrationDirection.Outgoing,
                EventType = "connector.rest.lookup",
                Method = exchange.Method,
                Target = Cut(target.GetLeftPart(UriPartial.Path) + PersonalDataMasker.MaskQueryString(target.Query), IntegrationLogEntry.TargetMaxLength)!,
                StatusCode = exchange.Status,
                DurationMs = exchange.DurationMs,
                RequestBody = null,
                ResponseBody = PersonalDataMasker.MaskBody(exchange.ResponseBody, exchange.ResponseType, IntegrationLogEntry.BodyMaxLength),
                Error = exchange.Error is null ? null : Cut(PersonalDataMasker.MaskText(exchange.Error), IntegrationLogEntry.ErrorMaxLength),
                CorrelationId = System.Diagnostics.Activity.Current?.TraceId.ToString(),
            });
        }
    }

    internal static JsonNode? Node(JsonNode? root, string? path)
    {
        var node = root;
        foreach (var part in (path ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            node = node switch
            {
                JsonObject o => o.TryGetPropertyValue(part, out var child) ? child : null,
                JsonArray a when int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < a.Count => a[i],
                _ => null,
            };
        }

        return node;
    }

    private static string? Text(JsonNode? node) => node switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim(),
        JsonValue v => v.ToJsonString(),
        _ => null,
    };

    private static string? Cut(string? text, int max = DataListItem.LabelMaxLength) => text is null ? null : text.Length <= max ? text : text[..max];
}

/// <summary>
/// Reads lookups again when their minutes are up (task X3): every minute (<c>Library:Lookups:Interval</c>)
/// in the tenants with lookups (<c>zelvo_library_lookup_tenants()</c>), under an advisory lock per
/// tenant. Does nothing without module 27 in the license.
/// </summary>
internal sealed partial class LookupJobs(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<LookupJobs> logger, TimeProvider time) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Library:Lookups:Enabled", true))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                foreach (var (id, slug) in (scopes.ModuleLicensed(Zelvo.Licensing.LicensedModules.IntegrationLibrary) ? await TenantsAsync(stoppingToken) : []))
                {
                    await RunTenantAsync(id, slug, stoppingToken);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception);
            }

            try
            {
                await Task.Delay(configuration.GetValue("Library:Lookups:Interval", TimeSpan.FromMinutes(1)), time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One tenant's run (tests call it): the lookups read again, or null when another run holds the lock.</summary>
    public async Task<int?> RunTenantAsync(Guid tenantId, string slug, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId, slug);
        scope.ServiceProvider.GetRequiredService<AuditContext>().SetActor(AuditActorType.System, "library.lookups", "Form-field lookups");
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (!await LockAsync(db, tenantId, "SELECT pg_try_advisory_lock(hashtext('zelvo.lookups'), hashtext(@tenant))", cancellationToken))
            {
                return null;
            }

            try
            {
                var now = time.GetUtcNow();
                var lookups = scope.ServiceProvider.GetRequiredService<FieldLookups>();
                var due = (await db.DataLists.Where(l => l.LookupConnectorId != null).ToListAsync(cancellationToken))
                    .Where(l => l.LookupRefreshedAt is null || l.LookupRefreshedAt.Value.AddMinutes(l.LookupCacheMinutes ?? 15) <= now).Take(50).ToList();
                foreach (var list in due)
                {
                    await lookups.RefreshAsync(list, cancellationToken);
                }

                return due.Count;
            }
            finally
            {
                await LockAsync(db, tenantId, "SELECT pg_advisory_unlock(hashtext('zelvo.lookups'), hashtext(@tenant))", CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<bool> LockAsync(ZelvoDbContext db, Guid tenantId, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, (NpgsqlConnection)db.Database.GetDbConnection());
        command.Parameters.AddWithValue("tenant", tenantId.ToString());
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private async Task<List<(Guid Id, string Slug)>> TenantsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZelvoDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id, slug FROM zelvo_library_lookup_tenants()", (NpgsqlConnection)db.Database.GetDbConnection());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tenants = new List<(Guid, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tenants.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        return tenants;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The form-field lookup job failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
