using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Microsoft.UI.Reactor.Core.Internal;

/// <summary>
/// The <see cref="ObservableCollection{T}"/> a keyed templated items control binds to
/// (<see cref="ReactorListState.Source"/>), plus a bulk replace that raises a single
/// <see cref="NotifyCollectionChangedAction.Reset"/>.
/// </summary>
/// <remarks>
/// <para><see cref="ObservableCollection{T}"/> has no bulk operation: rebuilding or reordering
/// it raises one event per row, and every event crosses into WinRT and is handled
/// synchronously by the bound control, so reversing a 1,000-row list cost about 10 ms
/// (issue #1919). <see cref="ReplaceAll"/> writes the protected backing list directly and
/// raises one <c>Reset</c>.</para>
/// <para>Top-level and <c>partial</c> so the CsWinRT generator emits its WinRT vtable: an
/// <c>ItemsSource</c> it has no vtable for is rejected with "Argument 'source' is not a
/// supported vector".</para>
/// <para>Deliberately not an <c>IKeyIndexMapping</c>. With one, an <c>ItemsRepeater</c> would
/// hand its realized elements back by unique id after a <c>Reset</c> instead of realizing the
/// rows again, but its stable-reset path puts a focused element from its pinned pool in the
/// reset pool without taking it out of the pinned pool, so the element can be recycled twice
/// or while it is still laid out; it also throws on a repeated id and cuts ids at a NUL.
/// <see cref="ElementFactory{T}"/> keeps the rows a <c>Reset</c> recycles itself instead
/// (issue #1950, see <see cref="ResetInProgress"/>).</para>
/// </remarks>
internal sealed partial class ReactorRowCollection : ObservableCollection<ReactorRow>
{
    private static readonly PropertyChangedEventArgs CountChanged = new("Count");
    private static readonly PropertyChangedEventArgs IndexerChanged = new("Item[]");
    private static readonly NotifyCollectionChangedEventArgs ResetArgs = new(NotifyCollectionChangedAction.Reset);

    /// <summary>
    /// Replaces the contents with <paramref name="rows"/> (kept by reference, so a row that
    /// was already in the collection keeps its identity) and raises one <c>Reset</c>.
    /// Does not touch <see cref="ReactorRow.Index"/>; the caller owns it.
    /// </summary>
    internal void ReplaceAll(ReadOnlySpan<ReactorRow> rows)
    {
        CheckReentrancy();
        var items = Items;
        int oldCount = items.Count;
        if (items is List<ReactorRow> list)
        {
            list.Clear();
            list.AddRange(rows);
        }
        else
        {
            items.Clear();
            foreach (var row in rows) items.Add(row);
        }

        if (oldCount != rows.Length)
            OnPropertyChanged(CountChanged);
        OnPropertyChanged(IndexerChanged);
        ResetInProgress = true;
        ResetCount++;
        try
        {
            OnCollectionChanged(ResetArgs);
        }
        finally
        {
            ResetInProgress = false;
        }
    }

    /// <summary>
    /// True while <see cref="ReplaceAll"/> raises its <c>Reset</c>. An <c>ItemsRepeater</c> hands
    /// every realized element back to its element factory synchronously from that event, which
    /// is how <see cref="ElementFactory{T}"/> tells those recycles apart from scrolling ones.
    /// </summary>
    internal bool ResetInProgress { get; private set; }

    /// <summary>The number of <c>Reset</c>s <see cref="ReplaceAll"/> has raised.</summary>
    internal int ResetCount { get; private set; }
}
