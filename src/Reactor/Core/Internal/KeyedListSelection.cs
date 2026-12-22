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
/// <para>While the diff and the restore run, the control's echo-suppression scope keeps
/// WinUI's deselect and the reselect out of the owner's selection callbacks. A pure reorder
/// therefore raises none, as WinUI raises none when an insert or remove shifts a selected row.
/// When a selected row left the list the selection really changed, and the caller raises the
/// callbacks once after the diff.</para>
/// </remarks>
internal struct KeyedListSelection
{
    private string? _singleKey;
    private string[]? _keys;
    private Reconciler.ReactorState? _scope;

    /// <summary>
    /// Reads the keys of the selected rows. When <paramref name="suppress"/> is set and a row is
    /// selected, opens the control's echo-suppression scope; <see cref="End"/> closes it.
    /// </summary>
    internal static KeyedListSelection Capture(ListViewBase lvb, bool suppress)
    {
        var selection = default(KeyedListSelection);
        if (lvb.SelectedIndex < 0) return selection;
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

        if (suppress)
        {
            var state = Reconciler.GetOrCreateReactorState(lvb);
            state.EchoSuppressScopeDepth++;
            selection._scope = state;
        }
        return selection;
    }

    /// <summary>
    /// Selects again every captured row still in <paramref name="state"/> that the diff left
    /// unselected. Returns <see langword="true"/> when a captured row is no longer in the list.
    /// </summary>
    internal readonly bool Restore(ListViewBase lvb, ReactorListState state)
    {
        if (_singleKey is { } key)
        {
            if (!state.ByKey.TryGetValue(key, out var row)) return true;
            if (!ReferenceEquals(lvb.SelectedItem, row)) lvb.SelectedItem = row;
            return false;
        }
        if (_keys is not { } keys) return false;

        bool left = false;
        HashSet<ReactorRow>? selected = null;
        foreach (var k in keys)
        {
            if (!state.ByKey.TryGetValue(k, out var row))
            {
                left = true;
                continue;
            }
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

    /// <summary>Closes the echo-suppression scope a <c>Capture</c> opened, if any.</summary>
    internal readonly void End()
    {
        if (_scope is { } state) state.EchoSuppressScopeDepth--;
    }

    /// <summary>
    /// Reads the keys of an <c>ItemsView</c>'s selected rows and opens its echo-suppression
    /// scope; <see cref="End"/> closes it.
    /// </summary>
    internal static KeyedListSelection Capture(ItemsView iv)
    {
        var selection = default(KeyedListSelection);
        if (iv.SelectedItem is null) return selection;
        var items = iv.SelectedItems;
        var keys = new List<string>(items.Count);
        foreach (var item in items)
            if (item is ReactorRow row) keys.Add(row.Key);
        if (keys.Count == 0) return selection;
        selection._keys = keys.ToArray();
        var state = Reconciler.GetOrCreateReactorState(iv);
        state.EchoSuppressScopeDepth++;
        selection._scope = state;
        return selection;
    }

    /// <summary>
    /// Puts an <c>ItemsView</c>'s selection back on the captured rows still in
    /// <paramref name="state"/> when <paramref name="reordered"/> (the diff moved rows or
    /// rebuilt the list). Its selection model keeps indices across a <c>Move</c>, so it would
    /// select whatever row now sits at the old index. Returns <see langword="true"/> when a
    /// captured row is no longer in the list.
    /// </summary>
    internal readonly bool Restore(ItemsView iv, ReactorListState state, bool reordered)
    {
        if (_keys is not { } keys) return false;
        bool left = false;
        if (reordered) iv.DeselectAll();
        foreach (var k in keys)
        {
            if (!state.ByKey.TryGetValue(k, out var row)) left = true;
            else if (reordered) iv.Select(row.Index);
        }
        return left;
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
}
