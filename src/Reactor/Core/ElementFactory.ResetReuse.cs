using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.Core;

// ── Reusing the rows a Reset recycled (issue #1950) ──────────────────────
//
// A large reorder reaches an ItemsRepeater as one Reset (issue #1919). Without an
// IKeyIndexMapping the repeater hands every realized element back to this factory from the
// Reset itself, and the next layout realizes the rows in view through GetElement again.
// Two things made that layout slow:
//
// - Each container was parked (collapsed) on recycle and restored on reuse, which invalidates
//   the measure of its whole subtree even when the row comes back unchanged.
// - The rows in view after a reorder are often other items (reversing a long list shows its
//   tail). GetElement adopted the just-recycled containers for them, re-rendering every row,
//   and so used up the containers that the next reorder back would have matched by key.
//
// So the containers a Reset recycles go into the pool unparked, and until the layout after the
// Reset has run GetElement takes only exact matches from the pool, mounting a new container
// instead of adopting while the pool is within its base capacity. FlushAfterReset then parks
// what that layout didn't realize again and trims the pool as usual, which bounds the
// repeater's children the same way scrolling does.
//
// Focus: a Reset clears the focused element to the factory too, and the repeater then moves
// focus to the next element it still holds, which the same Reset clears next. Focus walks down
// the old rows and stops on the last one, wherever that row's container is realized again.
// So RecycleElement remembers the key whose row had focus, and FlushAfterReset puts focus back
// on that item's row when it's on screen (MoveFocusOffStaleContainer's rules), before parking.
//
// This replaces the IKeyIndexMapping route, which would have the repeater keep realized
// elements itself: its stable-reset path is unsafe for Reactor's rows (see the
// ReactorRowCollection remarks).
public sealed partial class ElementFactory<T>
{
    private ItemsRepeater? _afterResetRepeater;
    private EventHandler<object>? _afterResetFlush;
    private int _realizedSinceReset;
    private string? _resetFocusKey;

    // Between a Reset's recycles and the end of the layout that realizes rows after it.
    private bool AfterResetPending => _afterResetFlush is not null;

    // The pool size TrimPool keeps whatever the shape mix.
    private int PoolBaseCapacity => global::System.Math.Max(32, _maxRealized * 2);

    // Test seam: unparked containers waiting for FlushAfterReset.
    internal int DebugUnparkedPoolCount
    {
        get
        {
            var count = 0;
            foreach (var entry in _recyclePool)
                if (entry.Unparked) count++;
            return count;
        }
    }

    // Called from RecycleElement for each container a Reset clears.
    private void PoolAfterReset(UIElement control, ItemsRepeater repeater, string? key)
    {
        // WinUI moves focus off the focused element only after this call returns, so the first
        // container found holding focus is the row that had it before the Reset.
        if (_resetFocusKey is null && key is not null && ReferenceEquals(FindFocusedChild(repeater), control))
            _resetFocusKey = key;

        _recyclePool.Add(new PoolEntry(control, default,
            _reconciler.SuspendPendingRowRefreshes(control), Unparked: true));

        _realizedSinceReset = 0;
        if (_afterResetFlush is not null) return;
        EventHandler<object> handler = (_, _) =>
        {
            // A LayoutUpdated raised for a pass that ran before the repeater realized its rows
            // again would park the very containers that pass is about to reuse.
            if (_realizedSinceReset == 0 && _listState is { Source.Count: > 0 }) return;
            FlushAfterReset();
        };
        _afterResetRepeater = repeater;
        _afterResetFlush = handler;
        repeater.LayoutUpdated += handler;
    }

    private void FlushAfterReset()
    {
        var repeater = _afterResetRepeater;
        if (repeater is not null && _afterResetFlush is { } handler)
            repeater.LayoutUpdated -= handler;
        _afterResetRepeater = null;
        _afterResetFlush = null;

        // Before parking: collapsing the container focus walked onto would move focus again.
        if (_resetFocusKey is { } focusKey)
        {
            _resetFocusKey = null;
            if (repeater is not null)
                RestoreFocusAfterReset(repeater, focusKey);
        }

        for (var i = _recyclePool.Count - 1; i >= 0; i--)
        {
            var entry = _recyclePool[i];
            if (!entry.Unparked) continue;
            if (TryParkForPool(entry.Control, out var restore))
            {
                _recyclePool[i] = entry with { ParkedVisibility = restore, Unparked = false };
            }
            else
            {
                // Bound Visibility: can't be parked reversibly (see RecycleElement).
                _recyclePool.RemoveAt(i);
                RetireContainer(entry.Control);
            }
        }

        TrimPool();
    }

    private void RestoreFocusAfterReset(ItemsRepeater repeater, string key)
    {
        // Focus that has left the list was moved by someone else; leave it there.
        if (!ReferenceEquals(repeater.ItemTemplate, this) || FindFocusedChild(repeater) is not { } focused)
            return;
        if (_keyByControl.TryGetValue(focused, out var focusedKey) && focusedKey == key)
            return;
        if (FocusWouldStealActivation(repeater))
            return;
        int index = _listState is not null && _listState.ByKey.TryGetValue(key, out var row)
            ? row.Index
            : repeater.GetElementIndex(focused);
        MoveFocusOffStaleContainer(repeater, focused, key, index);
    }
}
