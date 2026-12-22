using Microsoft.UI.Reactor.Data;
using Advanced = global::Microsoft.UI.Reactor.Advanced;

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
    // Small queries favor direct scans; larger queries amortize building the field index.
    private const int QueryIndexThreshold = 16;
    private readonly IDataSource<T> _inner;
    private IReadOnlyList<FieldDescriptor> _columns;
    private readonly Lock _lock = new();
    private Materialized? _current;
    private List<(string Field, Delegate? Accessor)>? _queryAccessors;
    private Dictionary<string, int>? _queryColumnIndices;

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

    /// <summary>Version of the field resolutions used by the active client-side query.</summary>
    internal int QueryVersion { get; private set; }

    /// <summary>Updates columns and tracks accessor changes used by the current client-side query.</summary>
    internal void SetColumns(IReadOnlyList<FieldDescriptor> columns,
        IReadOnlyList<SortDescriptor>? sorts = null, IReadOnlyList<FilterDescriptor>? filters = null)
    {
        // Track column accessors only for operations the grid must perform locally.
        var caps = _inner.Capabilities;
        var sortCount = !caps.HasFlag(DataSourceCapabilities.ServerSort) ? sorts?.Count ?? 0 : 0;
        var filterCount = !caps.HasFlag(DataSourceCapabilities.ServerFilter) ? filters?.Count ?? 0 : 0;
        var count = sortCount + filterCount;
        // A different condition count invalidates the query, including when it drops to zero.
        // Equal counts still need the field/accessor comparison below.
        var changed = (_queryAccessors?.Count ?? 0) != count;
        if (count == 0)
        {
            // Drop tracked accessors and retain the cleared index dictionary for reuse.
            _queryAccessors = null;
            _queryColumnIndices?.Clear();
        }
        else
        {
            Dictionary<string, int>? indices = null;
            if (count >= QueryIndexThreshold && columns.Count >= QueryIndexThreshold)
            {
                // Resolve only the queried fields, keeping the first declaration of each.
                // Rebuild positions even for the same array: callers can replace its columns.
                indices = _queryColumnIndices ??= new(count, StringComparer.Ordinal);
                indices.Clear();
                for (var i = 0; i < count; i++)
                    indices.TryAdd(i < sortCount ? sorts![i].Field : filters![i - sortCount].Field, -1);
                var remaining = indices.Count;
                for (var i = 0; i < columns.Count && remaining > 0; i++)
                {
                    var name = columns[i].Name;
                    if (name is not null && indices.TryGetValue(name, out var index) && index < 0)
                    {
                        indices[name] = i;
                        remaining--;
                    }
                }
            }
            else
            {
                _queryColumnIndices?.Clear();
            }

            // Retain field names and accessor identities for comparison on the next render.
            var accessors = _queryAccessors ??= new(count);
            for (var i = 0; i < count; i++)
            {
                var field = i < sortCount ? sorts![i].Field : filters![i - sortCount].Field;
                // Resolve by scanning or by column index; an undeclared field has no getter.
                var getter = indices is null ? FindGetter(columns, field)
                    : indices[field] is var columnIndex && columnIndex >= 0 ? columns[columnIndex].GetValue : null;
                // Compare the original delegate so recreating a factory adapter does not invalidate the query.
                Delegate? identity = getter?.Target is Advanced.IColumnAccessor adapter
                    && ReferenceEquals(getter, adapter.GetValue) ? adapter.Accessor : getter;
                var current = (field, identity);
                if (i == accessors.Count) // Append a newly tracked condition.
                {
                    accessors.Add(current);
                }
                else if (accessors[i] != current) // The field name or accessor has changed.
                {
                    accessors[i] = current;
                    changed = true;
                }
            }
            // Remove obsolete entries so the next render compares against the current query.
            if (accessors.Count > count)
                accessors.RemoveRange(count, accessors.Count - count);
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
