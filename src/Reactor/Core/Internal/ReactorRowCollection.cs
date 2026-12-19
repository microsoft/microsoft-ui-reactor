using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.Core.Internal;

/// <summary>
/// The <see cref="ObservableCollection{T}"/> a keyed templated items control binds to
/// (<see cref="ReactorListState.Source"/>), plus a bulk replace that raises a single
/// <see cref="NotifyCollectionChangedAction.Reset"/>, and the row keys as
/// <see cref="IKeyIndexMapping"/> unique ids.
/// </summary>
/// <remarks>
/// <para><see cref="ObservableCollection{T}"/> has no bulk operation: rebuilding or reordering
/// it raises one event per row, and every event crosses into WinRT and is handled
/// synchronously by the bound control, so reversing a 1,000-row list cost about 8 ms
/// (issue #1919). <see cref="ReplaceAll"/> writes the protected backing list directly and
/// raises one <c>Reset</c>.</para>
/// <para>An <c>ItemsRepeater</c> whose source has an <see cref="IKeyIndexMapping"/> keeps its
/// realized elements across a <c>Reset</c> and hands each back for the index its unique id
/// now has, instead of recycling them all through the element factory and realizing the rows
/// again. Ids are the row keys, so a rebuild that mints new rows for the same keys (the churn
/// bailout) keeps them too. <c>ListView</c> / <c>GridView</c> don't read the mapping.</para>
/// <para>Top-level and <c>partial</c> so the CsWinRT generator emits its WinRT vtable: an
/// <c>ItemsSource</c> it has no vtable for is rejected with "Argument 'source' is not a
/// supported vector".</para>
/// </remarks>
internal sealed partial class ReactorRowCollection : ObservableCollection<ReactorRow>, IKeyIndexMapping
{
    private static readonly PropertyChangedEventArgs CountChanged = new("Count");
    private static readonly PropertyChangedEventArgs IndexerChanged = new("Item[]");
    private static readonly NotifyCollectionChangedEventArgs ResetArgs = new(NotifyCollectionChangedAction.Reset);

    // Unique-id forms that no state key takes: state keys starting with '\0' continue with a
    // digit (null-key sentinel) or a second '\0' (escaped authored key); see KeyedListDiff.StateKey.
    private const string EmptyKeyId = "\0#";
    private const string DuplicateIdPrefix = "\0#d";

    private static int s_nextDuplicateSerial;

    private readonly ReactorListState _owner;

    internal ReactorRowCollection(ReactorListState owner) => _owner = owner;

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
        OnCollectionChanged(ResetArgs);
    }

    /// <summary>
    /// The row's unique id: its key, or, while the list holds duplicate keys (a duplicate-key
    /// bailout keeps every row), an id of the row instance. The repeater pools elements by id
    /// across a <c>Reset</c>, and in that state the element factory's key → control map can't
    /// tell the duplicate rows' controls apart, so reusing one by key after the list recovers
    /// would hand the factory a control it no longer tracks. An empty key maps to a non-empty id.
    /// </summary>
    /// <remarks>
    /// <see cref="ReactorListState.ByKey"/> holds one row per distinct key, so it is smaller
    /// than the collection exactly when keys repeat. (A diff updates it after inserting a row,
    /// but the repeater reads ids while it realizes rows during layout, not mid-diff.)
    /// </remarks>
    internal string IdOf(ReactorRow row)
    {
        if (_owner.ByKey.Count < Count)
        {
            if (row.DuplicateSerial == 0)
                row.DuplicateSerial = Interlocked.Increment(ref s_nextDuplicateSerial);
            return DuplicateIdPrefix + row.DuplicateSerial.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
        }
        return row.Key.Length == 0 ? EmptyKeyId : row.Key;
    }

    string IKeyIndexMapping.KeyFromIndex(int index) => IdOf(this[index]);

    int IKeyIndexMapping.IndexFromKey(string key)
    {
        if (key.StartsWith(DuplicateIdPrefix, StringComparison.Ordinal))
        {
            for (int i = 0; i < Count; i++)
                if (IdOf(this[i]) == key) return i;
            return -1;
        }

        if (!_owner.ByKey.TryGetValue(key == EmptyKeyId ? "" : key, out var row))
            return -1;
        // Index can lag while a diff is mid-way through its moves.
        int index = row.Index;
        return (uint)index < (uint)Count && ReferenceEquals(this[index], row) ? index : IndexOf(row);
    }
}
