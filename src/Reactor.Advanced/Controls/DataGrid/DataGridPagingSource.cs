using Microsoft.UI.Reactor.Data;

namespace Microsoft.UI.Reactor.Controls;

/// <summary>
/// The source a <see cref="DataGridState{T}"/> pages through: the grid's own
/// <see cref="IDataSource{T}"/>, plus the client-side sort and filter fallback for sources that
/// can't do them server-side.
/// </summary>
/// <remarks>
/// <para>A request whose sorts and filters the source declares as
/// <see cref="DataSourceCapabilities.ServerSort"/> / <see cref="DataSourceCapabilities.ServerFilter"/>
/// goes straight to the source, one page at a time.</para>
/// <para>Otherwise the source can't produce the rows in the order or subset the grid shows, so
/// the first page of each query loads up to <see cref="DataGridState{T}.MaxClientFallbackPageSize"/>
/// rows in one request, with only the parts the source can do server-side (search only with
/// <see cref="DataSourceCapabilities.ServerSearch"/>), then filters and sorts them here. That first
/// page returns the whole result, so every row is loaded at once, as it is for an in-memory list;
/// a later page of the same query, should one be asked for, is a slice of it. The first page
/// always reloads, so a refresh or a new query never reads an old result.</para>
/// </remarks>
internal sealed class DataGridPagingSource<T> : IDataSource<T>
{
    private readonly IDataSource<T> _inner;
    private IReadOnlyList<FieldDescriptor> _columns;
    private readonly Lock _lock = new();
    private Materialized? _current;
    private List<(string Field, bool Declared)>? _queryFields;

    private sealed record Materialized(
        IReadOnlyList<SortDescriptor>? Sort,
        IReadOnlyList<FilterDescriptor>? Filters,
        string? SearchQuery,
        global::System.Globalization.CultureInfo? Culture,
        Task<T[]> Rows);

    public DataGridPagingSource(IDataSource<T> inner, IReadOnlyList<FieldDescriptor> columns)
    {
        _inner = inner;
        _columns = columns;
    }

    /// <summary>Version of the declared-column matches used by the active client-side query.</summary>
    internal int QueryVersion { get; private set; }

    /// <summary>Updates columns and tracks whether active client-side fields have declared columns.</summary>
    internal void SetColumns(IReadOnlyList<FieldDescriptor> columns,
        IReadOnlyList<SortDescriptor>? sorts = null, IReadOnlyList<FilterDescriptor>? filters = null)
    {
        // Track fields only for operations the grid must perform locally.
        var caps = _inner.Capabilities;
        var sortCount = !caps.HasFlag(DataSourceCapabilities.ServerSort) ? sorts?.Count ?? 0 : 0;
        var filterCount = !caps.HasFlag(DataSourceCapabilities.ServerFilter) ? filters?.Count ?? 0 : 0;
        var count = sortCount + filterCount;
        var changed = (_queryFields?.Count ?? 0) != count;
        if (count == 0)
        {
            _queryFields = null;
        }
        else
        {
            var fields = _queryFields ??= new(count);
            for (var i = 0; i < count; i++)
            {
                var field = i < sortCount ? sorts![i].Field : filters![i - sortCount].Field;
                // Equivalent parent renders can create different closures; track presence only.
                var current = (field, FindGetter(columns, field) is not null);
                if (i == fields.Count)
                {
                    fields.Add(current);
                }
                else if (fields[i] != current)
                {
                    fields[i] = current;
                    changed = true;
                }
            }
            if (fields.Count > count)
                fields.RemoveRange(count, fields.Count - count);
        }
        _columns = columns;
        if (changed) QueryVersion++;
    }

    /// <summary>The grid's own source.</summary>
    public IDataSource<T> Inner => _inner;

    public DataSourceCapabilities Capabilities => _inner.Capabilities;

    public RowKey GetRowKey(T item) => _inner.GetRowKey(item);

    /// <summary>Whether these sorts or filters need the client fallback.</summary>
    public bool NeedsClientFallback(IReadOnlyList<SortDescriptor>? sort, IReadOnlyList<FilterDescriptor>? filters)
    {
        var caps = _inner.Capabilities;
        return (!caps.HasFlag(DataSourceCapabilities.ServerSort) && sort is { Count: > 0 })
            || (!caps.HasFlag(DataSourceCapabilities.ServerFilter) && filters is { Count: > 0 });
    }

    public Task<DataPage<T>> GetPageAsync(DataRequest request, CancellationToken cancellationToken = default)
    {
        if (NeedsClientFallback(request.Sort, request.Filters))
            return GetFallbackPageAsync(request, cancellationToken);

        // Back to paging from the source: release the last client-side result, which can hold
        // MaxClientFallbackPageSize rows.
        lock (_lock) _current = null;
        return _inner.GetPageAsync(request, cancellationToken);
    }

    private async Task<DataPage<T>> GetFallbackPageAsync(DataRequest request, CancellationToken cancellationToken)
    {
        Materialized materialized;
        lock (_lock)
        {
            // The first page of a query always reloads: it is what a refresh or a new query asks
            // for first. Later pages reuse that load, unless it failed or was cancelled.
            if (request.ContinuationToken is null
                || _current is null
                || !IsSameQuery(_current, request.Sort, request.Filters, request.SearchQuery, request.Culture)
                || _current.Rows.IsFaulted
                || _current.Rows.IsCanceled)
            {
                _current = new Materialized(
                    request.Sort, request.Filters, request.SearchQuery, request.Culture,
                    LoadAllAsync(request, cancellationToken));
            }
            materialized = _current;
        }

        var rows = await materialized.Rows.ConfigureAwait(false);
        if (request.ContinuationToken is null)
            return new DataPage<T>(rows, null, rows.Length);

        var offset = int.TryParse(request.ContinuationToken, global::System.Globalization.NumberStyles.Integer,
                global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, 0, rows.Length)
            : 0;
        var count = Math.Min(Math.Max(1, request.PageSize), rows.Length - offset);
        var end = offset + count;
        return new DataPage<T>(
            new ArraySegment<T>(rows, offset, count),
            end < rows.Length ? end.ToString(global::System.Globalization.CultureInfo.InvariantCulture) : null,
            rows.Length);
    }

    private async Task<T[]> LoadAllAsync(DataRequest request, CancellationToken cancellationToken)
    {
        // Copy descriptors before awaiting so in-place column replacements cannot change this query.
        var columns = _columns.ToArray();
        var caps = _inner.Capabilities;
        var serverSort = caps.HasFlag(DataSourceCapabilities.ServerSort);
        var serverFilter = caps.HasFlag(DataSourceCapabilities.ServerFilter);
        var serverSearch = caps.HasFlag(DataSourceCapabilities.ServerSearch);

        // SECURITY (TASK-097): cap the "load all rows" request. Without this, mounting against a
        // source that doesn't support server sort/filter triggers a SELECT * with no LIMIT — OOM
        // territory. Apps that need more rows can raise MaxClientFallbackPageSize.
        var page = await _inner.GetPageAsync(new DataRequest
        {
            PageSize = DataGridState<T>.MaxClientFallbackPageSize,
            Sort = serverSort && request.Sort is { Count: > 0 } ? request.Sort : null,
            Filters = serverFilter && request.Filters is { Count: > 0 } ? request.Filters : null,
            SearchQuery = serverSearch ? request.SearchQuery : null,
            Select = request.Select,
            Culture = request.Culture,
        }, cancellationToken).ConfigureAwait(false);

        // Filter and sort in the query's culture, not whatever is current after the await, so
        // a language switch mid-fetch can't split the query.
        IReadOnlyList<T> rows = page.Items;
        if (!serverFilter && request.Filters is { Count: > 0 } filters)
            rows = ApplyClientFilters(rows, filters, columns, request.Culture);
        if (!serverSort && request.Sort is { Count: > 0 } sorts)
            rows = ApplyClientSort(rows, sorts, columns, request.Culture);
        return rows as T[] ?? rows.ToArray();
    }

    private static bool IsSameQuery(
        Materialized m,
        IReadOnlyList<SortDescriptor>? sort,
        IReadOnlyList<FilterDescriptor>? filters,
        string? searchQuery,
        global::System.Globalization.CultureInfo? culture)
        => SameList(m.Sort, sort)
            && SameList(m.Filters, filters)
            && string.Equals(m.SearchQuery, searchQuery, StringComparison.Ordinal)
            && Equals(m.Culture, culture);

    private static bool SameList<TItem>(IReadOnlyList<TItem>? a, IReadOnlyList<TItem>? b)
    {
        if (ReferenceEquals(a, b)) return true;
        var countA = a?.Count ?? 0;
        if (countA != (b?.Count ?? 0)) return false;
        for (int i = 0; i < countA; i++)
        {
            if (!EqualityComparer<TItem>.Default.Equals(a![i], b![i])) return false;
        }
        return true;
    }

    // ── Client-side sort/filter ──────────────────────────────────

    private static Func<object, object?>? FindGetter(IReadOnlyList<FieldDescriptor> columns, string field)
    {
        // Include hidden columns and keep the first declaration, as DataGridState does.
        for (var i = 0; i < columns.Count; i++)
            if (string.Equals(columns[i].Name, field, StringComparison.Ordinal)) return columns[i].GetValue;
        return null;
    }

    private static IReadOnlyList<T> ApplyClientSort(IReadOnlyList<T> items, IReadOnlyList<SortDescriptor> sorts,
        IReadOnlyList<FieldDescriptor> columns, global::System.Globalization.CultureInfo? culture)
    {
        if (sorts.Count == 0 || items.Count == 0) return items;

        var comparer = DataGridText.SortComparer(culture);
        IOrderedEnumerable<T>? ordered = null;
        foreach (var sort in sorts)
        {
            if (FindGetter(columns, sort.Field) is not { } getValue) continue;

            if (ordered is null)
            {
                ordered = sort.Direction == SortDirection.Ascending
                    ? items.OrderBy(x => getValue(x!), comparer)
                    : items.OrderByDescending(x => getValue(x!), comparer);
            }
            else
            {
                ordered = sort.Direction == SortDirection.Ascending
                    ? ordered.ThenBy(x => getValue(x!), comparer)
                    : ordered.ThenByDescending(x => getValue(x!), comparer);
            }
        }

        return ordered?.ToArray() ?? items;
    }

    private static IReadOnlyList<T> ApplyClientFilters(IReadOnlyList<T> items, IReadOnlyList<FilterDescriptor> filters,
        IReadOnlyList<FieldDescriptor> columns, global::System.Globalization.CultureInfo? culture)
    {
        if (filters.Count == 0 || items.Count == 0) return items;

        IEnumerable<T> query = items;
        foreach (var filter in filters)
        {
            if (FindGetter(columns, filter.Field) is not { } getValue) continue;

            query = filter.Operator switch
            {
                FilterOperator.Equals => query.Where(x => Equals(getValue(x!), filter.Value)),
                FilterOperator.NotEquals => query.Where(x => !Equals(getValue(x!), filter.Value)),
                FilterOperator.Contains => query.Where(x => getValue(x!)?.ToString() is { } s
                    && DataGridText.Contains(s, filter.Value?.ToString() ?? "", culture)),
                FilterOperator.GreaterThan => query.Where(x => x is not null && SafeCompare(getValue(x), filter.Value, culture) > 0),
                FilterOperator.LessThan => query.Where(x => x is not null && SafeCompare(getValue(x), filter.Value, culture) < 0),
                FilterOperator.IsNull => query.Where(x => getValue(x!) is null),
                FilterOperator.IsNotNull => query.Where(x => getValue(x!) is not null),
                _ => query,
            };
        }

        return query.ToArray();
    }

    private static int SafeCompare(object? a, object? b, global::System.Globalization.CultureInfo? culture)
    {
        if (a is string sa && b is string sb)
            return (culture ?? global::System.Globalization.CultureInfo.CurrentCulture).CompareInfo.Compare(sa, sb);
        if (a is IComparable ca && b is not null)
        {
            try { return ca.CompareTo(Convert.ChangeType(b, a.GetType())); }
            catch { return 0; }
        }
        return 0;
    }
}
