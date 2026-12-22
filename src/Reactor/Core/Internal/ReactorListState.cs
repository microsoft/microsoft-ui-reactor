using System.Collections.ObjectModel;
using System.Diagnostics;

namespace Microsoft.UI.Reactor.Core.Internal;

/// <summary>
/// Stable identity carrier inside the internally-owned
/// <see cref="ObservableCollection{T}"/> backing a templated items control.
/// Reference type by design: WinUI's <c>INotifyCollectionChanged</c>
/// consumers use object identity to track items across the event stream,
/// so reusing the same <see cref="ReactorRow"/> instance for surviving keys
/// is what lets WinUI distinguish "this item moved" from
/// "removed + inserted." See spec 042 §4.
/// </summary>
[DebuggerDisplay("{DebugDescription,nq}")]
internal sealed class ReactorRow
{
    /// <summary>
    /// Current zero-based position in the visible source. Kept in sync with
    /// the <see cref="ReactorListState.Source"/> index after every diff op.
    /// </summary>
    public int Index { get; set; }

    /// <summary>
    /// Key produced by the user's <c>KeySelector</c> for this row's data.
    /// Stable across reorder; never null after construction.
    /// </summary>
    public string Key { get; set; } = "";

    /// <summary>
    /// One-shot animation intent stamped by <see cref="KeyedListDiff"/> when the
    /// row is freshly inserted under an active <see cref="AmbientAnimation"/>.
    /// Consumed (and cleared) by the templated control's
    /// <c>ContainerContentChanging</c> handler when WinUI realizes the container
    /// — at that point the enter transition is applied to the freshly-realized
    /// visual. Stays <see langword="null"/> for survivors and rows mounted
    /// outside an <see cref="Animations.Animate"/> transaction. (spec 042 §6)
    /// </summary>
    public AnimationKind? PendingEnterAnimation { get; set; }

    /// <summary>
    /// Human-readable identity for debugger watch windows, the
    /// <see cref="DebuggerDisplayAttribute"/> on this type, and diagnostic
    /// logging. Deliberately kept off <see cref="ToString"/> — see the
    /// remarks there.
    /// </summary>
    public string DebugDescription => $"Row[{Index}]={Key}";

    /// <summary>
    /// Deliberately empty — this string reaches assistive technology.
    /// </summary>
    /// <remarks>
    /// <para>Rows are the items of the <see cref="ObservableCollection{T}"/>
    /// bound to a templated <c>ListView</c> / <c>GridView</c>, so WinUI builds
    /// one <c>ItemAutomationPeer</c> (<c>ListViewItemDataAutomationPeer</c> /
    /// <c>GridViewItemDataAutomationPeer</c>) per row <em>from the data item</em>.
    /// That peer resolves its UIA <c>Name</c> as: the container peer's name when
    /// non-empty, otherwise the data item's string representation. A container
    /// peer composes a name only when the realized item view has plain text at
    /// its root (a bare <c>TextBlock</c>); for a composite item view — a stack,
    /// a border, a card — the container name is empty and the data item's
    /// string representation becomes the announced name.</para>
    /// <para>Returning the old <c>$"Row[{Index}]={Key}"</c> debug form therefore
    /// made every item in a keyed list announce Reactor's internal bookkeeping,
    /// down to a raw GUID when the author's key selector produced one
    /// (issue #951). An empty string leaves the item unnamed, so assistive
    /// technology falls through to the item's own content — the same behaviour
    /// an author gets from a plain WinUI list whose data item has no string
    /// representation. Use <see cref="DebugDescription"/> for diagnostics.</para>
    /// </remarks>
    public override string ToString() => string.Empty;
}

/// <summary>
/// Per-mounted-control state that backs the internal
/// <see cref="ObservableCollection{T}"/> delta channel for ListView /
/// GridView / ItemsRepeater. Owned by the reconciler; attached to the
/// host control via <see cref="Reconciler.GetListState"/> /
/// <see cref="Reconciler.SetListState"/>. See spec 042 §4 for the model.
/// </summary>
internal sealed class ReactorListState
{
    /// <summary>
    /// The collection WinUI binds to. Mutations on this collection raise
    /// <c>CollectionChanged</c>, which is what drives incremental container
    /// add / remove / move animations.
    /// </summary>
    public ReactorRowCollection Source { get; }

    /// <summary>
    /// Key → row lookup. Rebuilt incrementally during each diff so the
    /// next diff can find survivors in O(1).
    /// </summary>
    public Dictionary<string, ReactorRow> ByKey { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Snapshot of the keys present after the last successful diff (in
    /// visual order). Used to drive the lockstep prefix walk in
    /// <see cref="KeyedListDiff"/>.
    /// </summary>
    public List<string> LastKeys { get; } = new();

    /// <summary>
    /// Reusable working dictionary for the diff's "remaining old rows"
    /// step. Cleared at end of each diff so allocations don't accumulate.
    /// </summary>
    internal Dictionary<string, ReactorRow> Scratch { get; } = new(StringComparer.Ordinal);

    // Set only after the LazyStack lifecycle seeds/diffs VirtualList's immutable
    // index range with its built-in selector. Never inferred from custom keys.
    internal bool HasDefaultPositionalKeys { get; set; }

    /// <summary>
    /// Set whenever <see cref="Source"/> changes structurally; read only by the ListView /
    /// GridView path (the ItemsRepeater factory reads <see cref="PinnedIndicesMayBeStale"/>).
    /// Cleared by the reconciler's
    /// realized-container pass, which then checks the containers after the next layout pass
    /// that lays the list out (<see cref="PostLayoutSweep"/>): that pass can park a container
    /// offscreen without raising its recycle <c>ContainerContentChanging</c>.
    /// </summary>
    internal bool StructureChanged { get; set; }

    /// <summary>The pending sweep's one-shot <c>LayoutUpdated</c> handler, if one is scheduled.</summary>
    internal EventHandler<object>? PostLayoutSweep { get; set; }

    /// <summary>
    /// The list's one-shot <c>EffectiveViewportChanged</c> handler while a sweep waits for the
    /// collapsed list to be laid out again.
    /// </summary>
    internal global::Windows.Foundation.TypedEventHandler<Microsoft.UI.Xaml.FrameworkElement, Microsoft.UI.Xaml.EffectiveViewportChangedEventArgs>? ShownWatch { get; set; }

    /// <summary>
    /// The list's one-shot <c>Loaded</c> handler while a sweep waits for the list to enter the
    /// tree again.
    /// </summary>
    internal Microsoft.UI.Xaml.RoutedEventHandler? LoadedWatch { get; set; }

    /// <summary>
    /// Set by a <c>Move</c>, <c>Remove</c> or <c>Reset</c> on <see cref="Source"/>; read only by
    /// the <c>ItemsRepeater</c> factory (<see cref="StructureChanged"/> is the ListView/GridView
    /// counterpart, and also covers <c>Add</c> / <c>Replace</c>). An <c>ItemsRepeater</c> doesn't
    /// update its element indices for a <c>Move</c> at all, and keeps a focused element that is
    /// already in its pinned pool at its old index across a <c>Remove</c> or <c>Reset</c>
    /// (spec 042 §4 "ItemsRepeater specifics", microsoft/microsoft-ui-xaml#12659). Cleared by the factory when it
    /// schedules its post-layout check of the focused container.
    /// </summary>
    internal bool PinnedIndicesMayBeStale { get; set; }

    /// <summary>
    /// Lets <see cref="KeyedListDiff"/> apply a reorder that would take many <c>Move</c>s as one
    /// <c>Reset</c> that keeps every surviving <see cref="ReactorRow"/> (issue #1919). Set by the
    /// <c>ItemsRepeater</c> hosts, which re-place their realized rows after a <c>Reset</c>. Left
    /// off for <c>ListView</c> / <c>GridView</c> / <c>ItemsView</c>, whose selection, focus and
    /// scroll anchoring a <c>Reset</c> would drop.
    /// </summary>
    internal bool ReorderWithReset { get; set; }

    /// <summary>
    /// Set while the keyed diff of a <c>ListView</c> / <c>GridView</c> / <c>ItemsView</c> with a
    /// selection runs and puts that selection back on its rows (<see cref="KeyedListSelection"/>,
    /// issue #1955). The controls' <c>SelectionChanged</c> handlers drop the events raised
    /// meanwhile; the diff's caller reports the real change afterwards.
    /// </summary>
    internal bool KeepingSelection { get; set; }

    public ReactorListState()
    {
        Source = new ReactorRowCollection();
        Source.CollectionChanged += (_, e) =>
        {
            StructureChanged = true;
            HasDefaultPositionalKeys = false;
            if (e.Action is not (global::System.Collections.Specialized.NotifyCollectionChangedAction.Add
                or global::System.Collections.Specialized.NotifyCollectionChangedAction.Replace))
                PinnedIndicesMayBeStale = true;
        };
    }

    /// <summary>
    /// Reset the state to a fresh set of (index, key) pairs. Used during
    /// mount and during bulk-replace bailout when the entire list is being
    /// rebuilt from scratch.
    /// </summary>
    /// <param name="rows">
    /// Sequence of (index, key) pairs in visual order. Indices are not
    /// trusted — this method assigns them positionally so the input only
    /// needs to be in the desired output order.
    /// </param>
    public void Reset(IEnumerable<(int Index, string Key)> rows)
    {
        ByKey.Clear();
        LastKeys.Clear();

        var built = new List<ReactorRow>(rows.TryGetNonEnumeratedCount(out var count) ? count : 0);
        foreach (var (_, key) in rows)
        {
            var row = new ReactorRow { Index = built.Count, Key = key };
            built.Add(row);
            // Preserve the first-occurrence row when the caller passes
            // duplicate keys; the diff's bailout path handles that case
            // by rebuilding state via this method, so we must remain
            // tolerant. ByKey then points at the canonical (first) row.
            ByKey.TryAdd(key, row);
            LastKeys.Add(key);
        }

        // One Reset rather than a Clear plus one Add per row: each event crosses into WinRT and
        // is handled synchronously by the bound control (issue #1919).
        Source.ReplaceAll(global::System.Runtime.InteropServices.CollectionsMarshal.AsSpan(built));
    }
}
