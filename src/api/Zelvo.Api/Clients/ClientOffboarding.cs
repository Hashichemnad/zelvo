using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Options;
using Npgsql;
using Zelvo.Api.Catalog;
using Zelvo.Api.Cmdb;
using Zelvo.Api.Identity;
using Zelvo.Api.Knowledge;
using Zelvo.Data;
using Zelvo.Data.Auditing;
using Zelvo.Data.Clients;
using Zelvo.Data.Connectors;
using Zelvo.Data.Tenancy;
using Zelvo.Data.Tickets;
using Zelvo.Search;
using Zelvo.Tickets;

namespace Zelvo.Api.Clients;

/// <summary>A record outside the client still refers to one of its rows; nothing was erased.</summary>
internal sealed class ClientStillReferencedException(string? table, Exception inner) : Exception("Records outside the client refer to its rows.", inner)
{
    /// <summary>The table that refers to the client.</summary>
    public string? Table { get; } = table;
}

/// <summary>
/// Task T2: what a client leaves with and what it leaves behind. Which rows are a client's comes
/// from the partition of task T1: rows with the client on them, and rows that hang on those
/// (<see cref="ClientPartition.HangsOn"/>), so a table a later task adds is covered by its policy.
/// </summary>
internal static partial class ClientRows
{
    /// <summary>Tables a copy for the client leaves out: credentials, the organisation's own work and technical copies of what is there already.</summary>
    internal static IReadOnlySet<string> NotExported { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "account_setup_links", "push_subscriptions", "push_deliveries", "notifications", "notification_deliveries", "notification_preferences",
        "ticket_attachment_contents", "cobrowse_events", "alert_inbox", "ai_jobs", "ai_ticket_insights", "ai_triage_suggestions", "ai_duplicate_candidates",
        "problem_suggestions", "problem_suggestion_incidents", "mcp_actions", "document_exports", "payment_attempts", "outbound_emails", "status_deliveries",
        "report_deliveries", "script_runs", "runbook_runs", "runbook_run_steps", "runbook_suggestions", "time_timers", "connector_calls", "client_access", "sla_alerts", "ci_review_items", "cab_votes", "cab_agenda_items",
    };

    [GeneratedRegex("ciphertext|hash$|token|secret|private_key|encrypted|oauth|credential", RegexOptions.CultureInvariant)]
    private static partial Regex SecretColumn();

    [GeneratedRegex("^[a-z_][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    /// <summary>Every table with rows of clients, children before the tables they refer to, with the condition that picks one client's ({0} is its id).</summary>
    internal static IReadOnlyList<(string Table, string Condition)> Tables(IModel model)
    {
        var direct = Direct(model);
        return [.. Demo.DemoReset.TablesToEmpty(model).Where(t => direct.ContainsKey(t) || ClientPartition.HangsOn.ContainsKey(t))
            .Select(t => (t, Condition(t, "x", direct, 0)))];
    }

    // The column that names the client, by table.
    private static Dictionary<string, string> Direct(IModel model)
    {
        var tables = model.GetEntityTypes().Where(e => typeof(IClientOwned).IsAssignableFrom(e.ClrType) || e.ClrType == typeof(ClientAccess))
            .ToDictionary(e => e.GetTableName()!, _ => "client_id", StringComparer.Ordinal);
        tables["mailboxes"] = "served_client_id";
        tables["clients"] = "id";
        return tables;
    }

    private static string Condition(string table, string alias, Dictionary<string, string> direct, int depth)
    {
        if (!Name().IsMatch(table) || depth > 6)
        {
            throw new InvalidOperationException($"Unexpected table '{table}'.");
        }

        if (direct.TryGetValue(table, out var column))
        {
            return $"{alias}.{column} = {{0}}";
        }

        var parents = ClientPartition.HangsOn[table].Where(p => p.Table != table);
        return "(" + string.Join(" OR ", parents.Select((p, i) =>
        {
            var parent = $"{alias}{i}";
            return $"EXISTS (SELECT 1 FROM \"{p.Table}\" {parent} WHERE {parent}.{p.Key} = {alias}.{p.Column} AND {Condition(p.Table, parent, direct, depth + 1)})";
        })) + ")";
    }

    /// <summary>The columns of <paramref name="table"/> a copy leaves out: binary content and everything that looks like a secret.</summary>
    internal static string[] HiddenColumns(IModel model, string table) =>
        [.. model.GetEntityTypes().Where(e => e.GetTableName() == table).SelectMany(e => e.GetProperties())
            .Where(p => p.ClrType == typeof(byte[]) || SecretColumn().IsMatch(p.GetColumnName()))
            .Select(p => p.GetColumnName()).Append("tenant_id").Distinct(StringComparer.Ordinal)];
}

/// <summary>
/// Writes everything a client may take along as a ZIP (task T2): one JSON file per kind of record
/// with every field except secrets, and the files. The organisation's internal notes and its own
/// work around the client are left out; people of the organisation appear only as ids.
/// </summary>
internal sealed class ClientExport(ZelvoDbContext db, IAttachmentStore attachments)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    // What the organisation wrote for itself.
    private static readonly Dictionary<string, string> Without = new(StringComparer.Ordinal)
    {
        ["ticket_comments"] = "x.visibility <> 'Internal'",
        ["ticket_attachments"] = "NOT EXISTS (SELECT 1 FROM ticket_comments n WHERE n.id = x.comment_id AND n.visibility = 'Internal')",
    };

    /// <summary>Writes the ZIP of <paramref name="client"/> to <paramref name="output"/>.</summary>
    public async Task WriteAsync(ClientOrganisation client, Stream output, CancellationToken cancellationToken)
    {
        // One moment in time for every table.
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken);
        await using var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8, cancellationToken);
        var counts = new JsonObject();
        foreach (var (table, condition) in ClientRows.Tables(db.Model).Where(t => !ClientRows.NotExported.Contains(t.Table)).OrderBy(t => t.Table, StringComparer.Ordinal))
        {
            var hidden = ClientRows.HiddenColumns(db.Model, table);
            if (table == "time_entries")
            {
                // What people of the organisation wrote for each other about their work.
                hidden = [.. hidden, "note"];
            }

            var where = Without.TryGetValue(table, out var extra) ? $"{condition} AND {extra}" : condition;
            // Table names come from the model and are checked; the client and the columns are parameters.
            var sql = $"SELECT (to_jsonb(x) - {{1}})::text AS \"Value\" FROM \"{table}\" x WHERE {where}";
            var count = 0;
            await using (var stream = await zip.CreateEntry($"data/{table}.json", CompressionLevel.Optimal).OpenAsync(cancellationToken))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                await writer.WriteAsync('[');
#pragma warning disable EF1002 // Names of the model only, checked by ClientRows.
                await foreach (var row in db.Database.SqlQueryRaw<string>(sql, client.Id, hidden).AsAsyncEnumerable().WithCancellation(cancellationToken))
#pragma warning restore EF1002
                {
                    await writer.WriteAsync(count++ == 0 ? "\n" : ",\n");
                    await writer.WriteAsync(row.AsMemory(), cancellationToken);
                }

                await writer.WriteAsync("\n]\n");
            }

            counts[table] = count;
        }

        var files = await FilesAsync(client.Id, cancellationToken);
        var list = new JsonArray();
        foreach (var file in files)
        {
            var path = $"files/{file.Id:N}-{Privacy.PersonalDataExport.SafeName(file.Name)}";
            var content = await attachments.ReadAsync(file.Id, cancellationToken);
            list.Add(new JsonObject { ["id"] = file.Id, ["name"] = file.Name, ["path"] = content is null ? null : path });
            if (content is null)
            {
                continue;
            }

            await using var stream = await zip.CreateEntry(path, CompressionLevel.Fastest).OpenAsync(cancellationToken);
            await stream.WriteAsync(content, cancellationToken);
        }

        var document = new JsonObject
        {
            ["format"] = "zelvo-client-data/1",
            ["generatedAt"] = DateTimeOffset.UtcNow,
            ["client"] = new JsonObject { ["id"] = client.Id, ["key"] = client.Key, ["name"] = new JsonObject { ["en"] = client.Name.En, ["ar"] = client.Name.Ar } },
            ["records"] = counts,
            ["files"] = list,
        };
        await using (var stream = await zip.CreateEntry("client.json", CompressionLevel.Optimal).OpenAsync(cancellationToken))
        {
            await JsonSerializer.SerializeAsync(stream, document, Json, cancellationToken);
        }
    }

    private async Task<List<FileRow>> FilesAsync(Guid client, CancellationToken cancellationToken)
    {
        var condition = ClientRows.Tables(db.Model).Single(t => t.Table == "ticket_attachments").Condition;
#pragma warning disable EF1002 // Names of the model only, checked by ClientRows.
        return await db.Database.SqlQueryRaw<FileRow>(
            $"SELECT x.id, x.file_name AS name FROM ticket_attachments x WHERE {condition} AND {Without["ticket_attachments"]} AND x.scan_status IN ('Clean', 'NotScanned') ORDER BY x.uploaded_at", client)
            .ToListAsync(cancellationToken);
#pragma warning restore EF1002
    }

    private sealed record FileRow(Guid Id, string Name);
}

/// <summary>
/// Erases a client (task T2): every row of the client, in one transaction, children first; its
/// people's Keycloak users and its directory sign-in; its search documents. The audit log stays
/// unchanged as the legal record, with one entry that says what was erased.
/// </summary>
internal sealed class ClientEraser(
    ZelvoDbContext db, ITenantContext tenant, IKeycloakAdmin keycloak, IOptions<IdentityOptions> identity, IAuditLog audit, ISearchIndexer search)
{
    private static readonly string[] ElsaChildren =
        ["Bookmarks", "BookmarkQueueItems", "WorkflowInboxMessages", "ActivityExecutionRecords", "WorkflowExecutionLogRecords"];

    /// <summary>Erases <paramref name="client"/>, which the caller checked is inactive. Saves and commits; the rows removed per table.</summary>
    public async Task<IReadOnlyDictionary<string, int>> EraseAsync(ClientOrganisation client, CancellationToken cancellationToken)
    {
        var id = client.Id;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var subjects = await db.Users.Where(u => u.ClientId == id).Select(u => u.Subject).ToListAsync(cancellationToken);
        var directories = await db.Connectors.Where(c => c.ClientId == id && (c.Kind == ConnectorKind.EntraId || c.Kind == ConnectorKind.Ldap)).Select(c => c.Kind).Distinct().ToListAsync(cancellationToken);
        await RemoveDocumentsAsync(id, cancellationToken);
        var approvals = await db.ApprovalProcesses.Where(p => p.EngineInstanceId != null && db.Tickets.Any(t => t.Id == p.TicketId && t.ClientId == id))
            .Select(p => p.EngineInstanceId!).ToArrayAsync(cancellationToken);

        await db.Database.ExecuteSqlAsync($"""
            DELETE FROM ai_translations WHERE source_id IN (SELECT id FROM tickets WHERE client_id = {id})
                OR source_id IN (SELECT c.id FROM ticket_comments c JOIN tickets t ON t.id = c.ticket_id WHERE t.client_id = {id})
                OR source_id IN (SELECT m.id FROM chat_messages m JOIN chat_sessions s ON s.id = m.session_id WHERE s.client_id = {id})
            """, cancellationToken);

        // The organisation's catalogs, services and articles offered to this client only are offered to nobody (an empty list would mean everyone).
        foreach (var table in new[] { "service_catalogs", "catalog_services", "kb_articles" })
        {
            await RunAsync($"UPDATE \"{table}\" SET offered_to = NULLIF(array_remove(offered_to, {{0}}), '{{{{}}}}'::uuid[]) WHERE {{0}} = ANY(offered_to)", id, cancellationToken);
        }

        await db.Database.ExecuteSqlAsync($"UPDATE api_clients SET client_ids = array_remove(client_ids, {id}) WHERE {id} = ANY(client_ids)", cancellationToken);
        await db.Database.ExecuteSqlAsync($"UPDATE webhook_subscriptions SET client_ids = array_remove(client_ids, {id}) WHERE {id} = ANY(client_ids)", cancellationToken);

        var erased = new SortedDictionary<string, int>(StringComparer.Ordinal);
        try
        {
            foreach (var (table, condition) in ClientRows.Tables(db.Model))
            {
                var count = await RunAsync($"DELETE FROM \"{table}\" x WHERE {condition}", id, cancellationToken);
                if (count > 0)
                {
                    erased[table] = count;
                }
            }
        }
        catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation)
        {
            throw new ClientStillReferencedException(exception.TableName, exception);
        }

        foreach (var table in ElsaChildren)
        {
            await RunAsync($"DELETE FROM \"Elsa\".\"{table}\" WHERE \"WorkflowInstanceId\" = ANY({{0}})", approvals, cancellationToken);
        }

        await RunAsync("DELETE FROM \"Elsa\".\"WorkflowInstances\" WHERE \"Id\" = ANY({0})", approvals, cancellationToken);

        db.ChangeTracker.Clear();
        audit.Add(AuditCategory.Delete, "client.erased", "client", id.ToString(), new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["key"] = client.Key, ["nameEn"] = client.Name.En, ["nameAr"] = client.Name.Ar, ["rows"] = erased, ["people"] = subjects.Count,
        });
        await db.SaveChangesAsync(cancellationToken);

        // Keycloak last: if it fails, the erasure is not committed and can be tried again.
        var realm = identity.Value.RealmFor(tenant.Slug!);
        foreach (var kind in directories)
        {
            await keycloak.ApplyDirectorySignInAsync(realm, kind == ConnectorKind.EntraId ? DirectorySignInKind.Entra : DirectorySignInKind.Ldap, null, client.Key, cancellationToken);
        }

        foreach (var subject in subjects.Where(s => Guid.TryParse(s, out _)))
        {
            await keycloak.DeleteUserAsync(realm, subject, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return erased;
    }

    // Statements are made of names of the model (checked by ClientRows) and constants; values are parameters.
#pragma warning disable EF1002
    private Task<int> RunAsync(string sql, object value, CancellationToken cancellationToken) => db.Database.ExecuteSqlRawAsync(sql, [value], cancellationToken);
#pragma warning restore EF1002

    private async Task RemoveDocumentsAsync(Guid client, CancellationToken cancellationToken)
    {
        void Remove(string type, IEnumerable<Guid> ids)
        {
            foreach (var id in ids)
            {
                search.Delete(type, id.ToString());
            }
        }

        foreach (var type in (await db.Tickets.Where(t => t.ClientId == client).Select(t => new { t.Id, t.Type }).ToListAsync(cancellationToken)).GroupBy(t => t.Type))
        {
            Remove(type.Key switch
            {
                TicketType.Incident => IncidentSearch.Type,
                TicketType.ServiceRequest => RequestSearch.Type,
                TicketType.Problem => ProblemSearch.Type,
                TicketType.Change => ChangeSearch.Type,
                TicketType.Custom => RecordSearch.Type,
                _ => VoiceSearch.Type,
            }, type.Select(t => t.Id));
        }

        Remove(ProblemSearch.KnownErrorType, await db.KnownErrors.Where(k => db.Tickets.Any(t => t.Id == k.ProblemId && t.ClientId == client)).Select(k => k.Id).ToListAsync(cancellationToken));
        Remove(CmdbSearch.Type, await db.ConfigurationItems.Where(i => i.ClientId == client).Select(i => i.Id).ToListAsync(cancellationToken));
        Remove(CatalogSearch.Type, await db.CatalogServices.Where(s => s.ClientId == client).Select(s => s.Id).ToListAsync(cancellationToken));
        Remove(KnowledgeSearch.Type, await db.KbArticles.Where(a => a.ClientId == client).Select(a => a.Id).ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
    }
}
