using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using Microsoft.UI.Reactor.Core.Internal;

namespace Microsoft.UI.Reactor.Data.Providers;

/// <summary>
/// In-memory data source backed by a list. Supports client-side sorting,
/// filtering, text search, paging, and CRUD mutations. Text search, the
/// <c>Contains</c>/<c>StartsWith</c>/<c>EndsWith</c> filters and string sorts follow
/// <see cref="DataRequest.Culture"/>, or <see cref="CultureInfo.CurrentCulture"/> on the thread
/// that calls <see cref="GetPageAsync"/> when the request doesn't set one: matching is
/// case-insensitive by the culture's casing rules and treats canonically equivalent text as
/// equal, and strings sort in the culture's collation order. Set <see cref="DataRequest.Culture"/>
/// when paging so every page of a query shares one order (the DataGrid does). Windows sets that culture from the user's region and language settings;
/// <c>LocaleProvider</c> does not change it, so an app that switches language in-app sets
/// <c>CultureInfo.CurrentCulture</c> and <c>CultureInfo.DefaultThreadCurrentCulture</c>
/// itself. <c>Equals</c>, <c>NotEquals</c> and <c>In</c> stay exact.
/// </summary>
public class ListDataSource<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T> : IDataSource<T>, IMutableDataSource<T>
{
    private readonly List<T> _items;
    private readonly Func<T, RowKey> _getRowKey;
    private readonly Lock _lock = new();

    public ListDataSource(IEnumerable<T> items, Func<T, RowKey> getRowKey)
    {
        _items = new List<T>(items);
        _getRowKey = getRowKey;
    }

    /// <summary>For subclasses that manage their own item list.</summary>
    protected ListDataSource(List<T> items, Func<T, RowKey> getRowKey, bool directReference)
    {
        _items = items;
        _getRowKey = getRowKey;
    }

    /// <summary>Direct access to the backing list for subclasses.</summary>
    protected List<T> Items => _items;

    public DataSourceCapabilities Capabilities =>
        DataSourceCapabilities.ServerSort |
        DataSourceCapabilities.ServerFilter |
        DataSourceCapabilities.ServerSearch |
        DataSourceCapabilities.ServerCount |
        DataSourceCapabilities.Mutate;

    public RowKey GetRowKey(T item) => _getRowKey(item);

    public Task<DataPage<T>> GetPageAsync(DataRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<T> snapshot;
        lock (_lock)
        {
            snapshot = new List<T>(_items);
        }

        var offset = 0;
        if (request.ContinuationToken is not null && int.TryParse(request.ContinuationToken, out var parsed))
            offset = parsed;

        // A query that sets its culture keeps one order across all its pages; otherwise the
        // culture is read now, for this page.
        var culture = request.Culture ?? CultureInfo.CurrentCulture;

        IEnumerable<T> query = snapshot;

        // Apply filters
        if (request.Filters is { Count: > 0 })
        {
            foreach (var filter in request.Filters)
            {
                cancellationToken.ThrowIfCancellationRequested();
                query = ApplyFilter(query, filter, culture);
            }
        }

        // Apply search
        if (!string.IsNullOrWhiteSpace(request.SearchQuery))
        {
            var searchQuery = request.SearchQuery;
            query = ApplySearch(query, searchQuery, culture);
        }

        var filtered = query.ToList();
        var totalCount = filtered.Count;

        // Apply sort
        if (request.Sort is { Count: > 0 })
        {
            filtered = ApplySort(filtered, request.Sort, culture);
        }

        // Apply paging
        var pageSize = request.PageSize;
        var pageItems = filtered.Skip(offset).Take(pageSize).ToList();
        var nextOffset = offset + pageItems.Count;
        var continuationToken = nextOffset < filtered.Count ? nextOffset.ToString() : null;

        return Task.FromResult(new DataPage<T>(pageItems, continuationToken, totalCount));
    }

    public Task<T> CreateAsync(T item, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            _items.Add(item);
        }
        return Task.FromResult(item);
    }

    public Task<T> UpdateAsync(RowKey key, T item, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var index = IndexOfKeyLocked(key);
            if (index < 0) throw new KeyNotFoundException($"Row key '{key}' not found.");
            _items[index] = item;
        }
        return Task.FromResult(item);
    }

    public Task DeleteAsync(RowKey key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var index = IndexOfKeyLocked(key);
            if (index < 0) throw new KeyNotFoundException($"Row key '{key}' not found.");
            _items.RemoveAt(index);
        }
        return Task.CompletedTask;
    }

    private int IndexOfKeyLocked(RowKey key)
    {
        for (int i = 0; i < _items.Count; i++)
            if (_getRowKey(_items[i]).Equals(key)) return i;
        return -1;
    }

    // ── Filter application ──────────────────────────────────────

    private static IEnumerable<T> ApplyFilter(IEnumerable<T> items, FilterDescriptor filter, CultureInfo culture)
    {
        var prop = typeof(T).GetProperty(filter.Field, BindingFlags.Public | BindingFlags.Instance);
        if (prop is null) return items;

        return filter.Operator switch
        {
            FilterOperator.Equals => items.Where(x => Equals(prop.GetValue(x), filter.Value)),
            FilterOperator.NotEquals => items.Where(x => !Equals(prop.GetValue(x), filter.Value)),
            FilterOperator.Contains => items.Where(x => StringContains(prop.GetValue(x), filter.Value, culture)),
            FilterOperator.StartsWith => items.Where(x => StringStartsWith(prop.GetValue(x), filter.Value, culture)),
            FilterOperator.EndsWith => items.Where(x => StringEndsWith(prop.GetValue(x), filter.Value, culture)),
            FilterOperator.GreaterThan => items.Where(x => Compare(prop.GetValue(x), filter.Value, culture) > 0),
            FilterOperator.GreaterThanOrEqual => items.Where(x => Compare(prop.GetValue(x), filter.Value, culture) >= 0),
            FilterOperator.LessThan => items.Where(x => Compare(prop.GetValue(x), filter.Value, culture) < 0),
            FilterOperator.LessThanOrEqual => items.Where(x => Compare(prop.GetValue(x), filter.Value, culture) <= 0),
            FilterOperator.Between => items.Where(x =>
                Compare(prop.GetValue(x), filter.Value, culture) >= 0 &&
                Compare(prop.GetValue(x), filter.ValueTo, culture) <= 0),
            FilterOperator.In => items.Where(x => InCollection(prop.GetValue(x), filter.Value)),
            FilterOperator.IsNull => items.Where(x => prop.GetValue(x) is null),
            FilterOperator.IsNotNull => items.Where(x => prop.GetValue(x) is not null),
            _ => items,
        };
    }

    // Search, filter and sort follow the user's culture (CultureTextComparison):
    // canonically equivalent text matches, casing follows the culture, and strings
    // sort in the culture's collation order.
    private static bool StringContains(object? value, object? search, CultureInfo culture)
        => value?.ToString() is { } s && CultureTextComparison.Contains(s, search?.ToString() ?? "", culture);

    private static bool StringStartsWith(object? value, object? search, CultureInfo culture)
        => value?.ToString() is { } s && CultureTextComparison.StartsWith(s, search?.ToString() ?? "", culture);

    private static bool StringEndsWith(object? value, object? search, CultureInfo culture)
        => value?.ToString() is { } s && CultureTextComparison.EndsWith(s, search?.ToString() ?? "", culture);

    // Strings compare in the query's culture, like the sort, so a range filter keeps the
    // same rows on every page; other values convert with that culture too.
    private static int Compare(object? a, object? b, CultureInfo culture)
    {
        if (a is string s && b is not null)
            return culture.CompareInfo.Compare(s, Convert.ToString(b, culture));
        if (a is IComparable ca && b is not null)
            return ca.CompareTo(Convert.ChangeType(b, a.GetType(), culture));
        return 0;
    }

    private static bool InCollection(object? value, object? collection)
    {
        if (collection is IEnumerable enumerable)
        {
            foreach (var item in enumerable)
                if (Equals(value, item)) return true;
        }
        return false;
    }

    // ── Search ──────────────────────────────────────────────────

    private static IEnumerable<T> ApplySearch(IEnumerable<T> items, string query, CultureInfo culture)
    {
        var stringProps = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(string) && p.CanRead)
            .ToArray();

        if (stringProps.Length == 0) return items;

        return items.Where(item =>
            stringProps.Any(p =>
                p.GetValue(item)?.ToString() is { } s && CultureTextComparison.Contains(s, query, culture)));
    }

    // ── Sort ────────────────────────────────────────────────────

    private static List<T> ApplySort(List<T> items, IReadOnlyList<SortDescriptor> sorts, CultureInfo culture)
    {
        if (sorts.Count == 0) return items;

        var comparer = CultureTextComparison.SortComparer(culture);
        IOrderedEnumerable<T>? ordered = null;
        foreach (var sort in sorts)
        {
            var prop = typeof(T).GetProperty(sort.Field, BindingFlags.Public | BindingFlags.Instance);
            if (prop is null) continue;

            if (ordered is null)
            {
                ordered = sort.Direction == SortDirection.Ascending
                    ? items.OrderBy(x => prop.GetValue(x), comparer)
                    : items.OrderByDescending(x => prop.GetValue(x), comparer);
            }
            else
            {
                ordered = sort.Direction == SortDirection.Ascending
                    ? ordered.ThenBy(x => prop.GetValue(x), comparer)
                    : ordered.ThenByDescending(x => prop.GetValue(x), comparer);
            }
        }

        return ordered?.ToList() ?? items;
    }
}
