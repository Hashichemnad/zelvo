using Zelvo.Data.Tickets;

namespace Zelvo.Api.Conventions;

/// <summary>
/// The order of the ticket core's staff lists (UI redesign task U2: the lists' sortable column
/// headers sort the whole list, not only the page shown): <c>created</c>, <c>updated</c>,
/// <c>number</c> or <c>title</c>, ascending, or descending with a leading <c>-</c>. Without one,
/// newest first. Ties are broken by id so pages never overlap.
/// </summary>
public static class TicketSort
{
    /// <summary>The values the list endpoints accept (also documented in their OpenAPI parameters).</summary>
    public const string Pattern = "^-?(created|updated|number|title)$";

    /// <summary>The tickets in the asked order, newest first when <paramref name="sort"/> is empty or unknown.</summary>
    public static IOrderedQueryable<Ticket> Apply(IQueryable<Ticket> tickets, string? sort)
    {
        var descending = sort?.StartsWith('-') == true;
        var field = descending ? sort![1..] : sort;
        return field switch
        {
            "created" => descending
                ? tickets.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id)
                : tickets.OrderBy(t => t.CreatedAt).ThenBy(t => t.Id),
            "updated" => descending
                ? tickets.OrderByDescending(t => t.UpdatedAt).ThenByDescending(t => t.Id)
                : tickets.OrderBy(t => t.UpdatedAt).ThenBy(t => t.Id),
            "number" => descending
                ? tickets.OrderByDescending(t => t.Sequence).ThenByDescending(t => t.Id)
                : tickets.OrderBy(t => t.Sequence).ThenBy(t => t.Id),
            "title" => descending
                ? tickets.OrderByDescending(t => t.Title).ThenByDescending(t => t.Id)
                : tickets.OrderBy(t => t.Title).ThenBy(t => t.Id),
            _ => tickets.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id),
        };
    }
}
