using System.Runtime.CompilerServices;

namespace Zelvo.Sdk;

/// <summary>
/// Every item of a paged list. Zelvo's lists take <c>page</c> (from 1) and <c>pageSize</c> (at most
/// 100) and answer <c>{ items, page, pageSize, totalCount }</c>.
/// </summary>
/// <example>
/// <code>
/// await foreach (var incident in ZelvoPaging.AllAsync(
///     (page, size, ct) => zelvo.V1.Incidents.GetAsync(r => { r.QueryParameters.Page = page; r.QueryParameters.PageSize = size; }, ct),
///     p => p.Items, p => p.TotalCount))
/// { … }
/// </code>
/// </example>
public static class ZelvoPaging
{
    /// <summary>Largest page the API gives.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Fetches page after page until every item was returned.</summary>
    public static async IAsyncEnumerable<TItem> AllAsync<TPage, TItem>(
        Func<int, int, CancellationToken, Task<TPage?>> fetch,
        Func<TPage, IEnumerable<TItem>?> items,
        Func<TPage, long?> totalCount,
        int pageSize = MaxPageSize,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
        where TPage : class
    {
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(totalCount);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        long seen = 0;
        for (var page = 1; ; page++)
        {
            var result = await fetch(page, pageSize, cancellationToken).ConfigureAwait(false);
            if (result is null)
            {
                yield break;
            }

            var count = 0;
            foreach (var item in items(result) ?? [])
            {
                count++;
                yield return item;
            }

            seen += count;
            var total = totalCount(result);
            if (count < pageSize || count == 0 || (total is { } t && seen >= t))
            {
                yield break;
            }
        }
    }
}
