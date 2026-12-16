namespace Microsoft.UI.Reactor.Data;

/// <summary>
/// Describes a data fetch request with paging, sorting, filtering, and search.
/// </summary>
public record DataRequest
{
    /// <summary>Number of items per page. Default 50.</summary>
    public int PageSize { get; init; } = 50;

    /// <summary>Token for fetching the next page. Null for the first page.</summary>
    public string? ContinuationToken { get; init; }

    /// <summary>Sort operations to apply.</summary>
    public IReadOnlyList<SortDescriptor>? Sort { get; init; }

    /// <summary>Filter operations to apply (AND-ed together).</summary>
    public IReadOnlyList<FilterDescriptor>? Filters { get; init; }

    /// <summary>Free-text search query.</summary>
    public string? SearchQuery { get; init; }

    /// <summary>
    /// Culture for text search, the string filters and string sorts, or null to let the source
    /// decide (<see cref="Providers.ListDataSource{T}"/> then reads
    /// <see cref="global::System.Globalization.CultureInfo.CurrentCulture"/> for each page). Set it once
    /// when a query starts so all of its pages, including ones a cache refetches later, share
    /// one order and one set of matches. The DataGrid sets it to the current culture.
    /// </summary>
    public global::System.Globalization.CultureInfo? Culture { get; init; }

    /// <summary>Fields to include in the result (projection). Null = all fields.</summary>
    public IReadOnlyList<string>? Select { get; init; }
}
