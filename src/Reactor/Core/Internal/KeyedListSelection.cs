using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace Microsoft.UI.Reactor.Core.Internal;

/// <summary>
/// Keeps a keyed <c>ListView</c> / <c>GridView</c> / <c>ItemsView</c> selection on its rows across
/// a keyed diff (issue #1955).
/// </summary>
/// <remarks>
/// <para>A <see cref="ListViewBase"/> clears its whole selection on any <c>CollectionChanged</c>
/// <c>Move</c>, even when the moved row isn't selected (it treats the move like a <c>Reset</c>), and
/// on a <c>Reset</c>. A <c>Remove</c> plus an <c>Insert</c> would keep the other rows selected, but
/// the moved row would still lose its selection. An <c>ItemsView</c>'s selection model has no
/// <c>Move</c> case, so it keeps the old indices and ends up on other rows. So the diff keeps its
/// moves, and the selected rows are read by key before it runs and selected again afterwards.</para>
/// <para>While the diff and the restore run, <see cref="ReactorListState.KeepingSelection"/> keeps
/// WinUI's deselect and the reselect out of the owner's selection callbacks. Afterwards the caller
/// reports what really changed: every callback when a selected row left the list, otherwise the
/// index callback alone when the selected row's index changed.</para>
/// </remarks>
internal struct KeyedListSelection
{
    private string? _singleKey;
    private string[]? _keys;
    private int _index;
    private ReactorListState? _state;

    private readonly bool Captured => _state is not null;

    /// <summary>
    /// Reads the keys of the selected rows and, when a row is selected, sets
    /// <paramref name="state"/>'s <see cref="ReactorListState.KeepingSelection"/>;
    /// <see cref="End"/> clears it.
    /// </summary>
    internal static KeyedListSelection Capture(ListViewBase lvb, ReactorListState state)
    {
        var selection = default(KeyedListSelection);
        int index = lvb.SelectedIndex;
        if (index < 0) return selection;
        if (lvb.SelectionMode == ListViewSelectionMode.Single)
        {
            if (lvb.SelectedItem is not ReactorRow row) return selection;
            selection._singleKey = row.Key;
        }
        else
        {
            var items = lvb.SelectedItems;
            var keys = new List<string>(items.Count);
            foreach (var item in items)
                if (item is ReactorRow row) keys.Add(row.Key);
            if (keys.Count == 0) return selection;
            selection._keys = keys.ToArray();
        }
        selection._index = index;
        selection.Begin(state);
        return selection;
    }

    /// <summary>
    /// Reads the keys of an <c>ItemsView</c>'s selected rows and, when a row is selected, sets
    /// <paramref name="state"/>'s <see cref="ReactorListState.KeepingSelection"/>;
    /// <see cref="End"/> clears it.
    /// </summary>
    internal static KeyedListSelection Capture(ItemsView iv, ReactorListState state)
    {
        var selection = default(KeyedListSelection);
        if (iv.SelectedItem is null) return selection;
        var items = iv.SelectedItems;
        var keys = new List<string>(items.Count);
        foreach (var item in items)
            if (item is ReactorRow row) keys.Add(row.Key);
        if (keys.Count == 0) return selection;
        selection._keys = keys.ToArray();
        selection.Begin(state);
        return selection;
    }

    private void Begin(ReactorListState state)
    {
        state.KeepingSelection = true;
        _state = state;
    }

    /// <summary>Clears the flag a <c>Capture</c> set, if any.</summary>
    internal readonly void End()
    {
        if (_state is { } state) state.KeepingSelection = false;
    }

    /// <summary>
    /// When <paramref name="reordered"/> (the diff moved rows or rebuilt the list), selects again
    /// every captured row still in the list that the diff left unselected. Returns
    /// <see langword="true"/> when a captured row is no longer in the list.
    /// </summary>
    internal readonly bool Restore(ListViewBase lvb, bool reordered)
    {
        if (!Captured) return false;
        var byKey = _state!.ByKey;
        if (_singleKey is { } key)
        {
            if (!byKey.TryGetValue(key, out var row)) return true;
            if (reordered && !ReferenceEquals(lvb.SelectedItem, row)) lvb.SelectedItem = row;
            return false;
        }

        bool left = false;
        HashSet<ReactorRow>? selected = null;
        foreach (var k in _keys!)
        {
            if (!byKey.TryGetValue(k, out var row))
            {
                left = true;
                continue;
            }
            if (!reordered) continue;
            if (selected is null)
            {
                selected = new HashSet<ReactorRow>(ReferenceEqualityComparer.Instance);
                foreach (var item in lvb.SelectedItems)
                    if (item is ReactorRow current) selected.Add(current);
            }
            if (!selected.Contains(row)) lvb.SelectRange(new ItemIndexRange(row.Index, 1));
        }
        return left;
    }

    /// <summary>
    /// Puts an <c>ItemsView</c>'s selection back on the captured rows still in the list when
    /// <paramref name="reordered"/>. Its selection model keeps indices across a <c>Move</c>, so it
    /// would select whatever row now sits at the old index. Returns <see langword="true"/> when a
    /// captured row is no longer in the list.
    /// </summary>
    internal readonly bool Restore(ItemsView iv, bool reordered)
    {
        if (!Captured) return false;
        var byKey = _state!.ByKey;
        bool left = false;
        if (reordered) iv.DeselectAll();
        foreach (var k in _keys!)
        {
            if (!byKey.TryGetValue(k, out var row)) left = true;
            else if (reordered) iv.Select(row.Index);
        }
        return left;
    }

    /// <summary>
    /// Reports the selection to <paramref name="owner"/> after the diff. Every callback runs when
    /// <paramref name="rowLeft"/>; otherwise only the index callback, and only when the selected
    /// row's index changed (the selected rows themselves are the same).
    /// </summary>
    internal readonly void Report(ListViewBase lvb, TemplatedListElementBase owner, bool rowLeft)
    {
        if (rowLeft) Dispatch(lvb, owner);
        else if (Captured && lvb.SelectedIndex is var index && index != _index) owner.InvokeSelectionChanged(index);
    }

    /// <summary>
    /// Raises <paramref name="owner"/>'s selection callbacks with the control's current
    /// selection: the single-index callback, then the multi-select snapshot when one is wired.
    /// </summary>
    internal static void Dispatch(ListViewBase lvb, TemplatedListElementBase owner)
    {
        owner.InvokeSelectionChanged(lvb.SelectedIndex);
        if (!owner.HasMultiSelectionCallback) return;
        var items = lvb.SelectedItems;
        var snapshot = new List<int>(items.Count);
        foreach (var item in items)
        {
            // Items are ReactorRow under the keyed path; an int comes from a legacy source.
            if (item is ReactorRow row) snapshot.Add(row.Index);
            else if (item is int i) snapshot.Add(i);
        }
        owner.InvokeMultiSelectionChanged(snapshot);
    }

    /// <summary>
    /// Raises <paramref name="owner"/>'s selection callback with the <c>ItemsView</c>'s current
    /// selection.
    /// </summary>
    internal static void Dispatch(ItemsView iv, ItemsViewElementBase owner)
    {
        var items = iv.SelectedItems;
        if (items is null || items.Count == 0)
        {
            owner.InvokeSelectionChanged(global::System.Array.Empty<int>());
            return;
        }
        var indices = new List<int>(items.Count);
        foreach (var item in items)
            if (item is ReactorRow row) indices.Add(row.Index);
        owner.InvokeSelectionChanged(indices);
    }
}
