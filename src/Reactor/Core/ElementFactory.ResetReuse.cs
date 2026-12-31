using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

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
// instead of adopting while the list's live containers stay within the pool's base capacity,
// which leaves a realized window of headroom for ordinary recycles (past it, containers parked
// before the Reset are adopted first).
// FlushAfterReset then parks what that layout didn't realize again and trims with one realized
// window of slack: the repeater realizes its cache region in later passes by adopting from the
// pool, and a trimmed container stays a repeater child for good.
//
// Focus: a Reset clears the focused element to the factory too, and the repeater then moves
// focus to the next element it still holds, which the same Reset clears next. Focus walks down
// the old rows and stops on the last one, wherever that row's container is realized again.
// So the first recycle of a Reset records which row holds focus, and FlushAfterReset puts focus
// back on the element that had it when it's still in that row and fully visible, otherwise on
// that item's row or the nearest visible row (MoveFocusOffStaleContainer's rules). While
// another window of this process is active, moving focus would activate the list's window, so
// the restore waits for activation and the container holding focus stays unparked until then.
//
// This replaces the IKeyIndexMapping route, which would have the repeater keep realized
// elements itself: its stable-reset path is unsafe for Reactor's rows (see the
// ReactorRowCollection remarks).
public sealed partial class ElementFactory<T>
{
    private ItemsRepeater? _afterResetRepeater;
    private EventHandler<object>? _afterResetFlush;
    private int _realizedSinceReset;

    // The focus a Reset took from a row: the first Reset recycle probes it once
    // (_focusProbedReset), and FlushAfterReset or, while the window is inactive, the focused
    // container check after activation restores it.
    private int _focusProbedReset = -1;
    private UIElement? _resetFocusedChild;
    private ResetFocus? _resetFocus;
    // The container holding focus while a restore waits for activation: it isn't parked, adopted
    // or evicted until then, since collapsing or unmounting it would move focus.
    private UIElement? _focusHolder;
    // The element focus was on when the restore was deferred: focus moved anywhere since, even
    // within the same row, is the user's and wins over the restore.
    private object? _focusedAtDeferral;
    private sealed record ResetFocus(string? Key, WeakReference<UIElement>? Element, FocusState State);

    // Between a Reset's recycles and the end of the layout that realizes rows after it.
    private bool AfterResetPending => _afterResetFlush is not null;

    // The pool size TrimPool keeps whatever the shape mix.
    private int PoolBaseCapacity => global::System.Math.Max(32, _maxRealized * 2);

    // Test seam: unparked containers waiting for FlushAfterReset.
    internal int DebugUnparkedPoolCount => _recyclePool.Count(static entry => entry.Unparked);

    // Called from RecycleElement for each container a Reset clears.
    private void PoolAfterReset(UIElement control, ItemsRepeater repeater, string? key)
    {
        // WinUI moves focus off a cleared element only after this call returns, so focus is
        // still where it was before the Reset when its first recycle probes it. A restore still
        // waiting for the window's activation is kept: by now focus sits wherever WinUI moved it.
        var resetCount = _listState!.Source.ResetCount;
        if (_focusProbedReset != resetCount && _resetFocus is not { Key: not null })
        {
            _focusProbedReset = resetCount;
            _resetFocusedChild = null;
            if (repeater.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is UIElement focused
                && FindFocusedChild(repeater) is { } child)
            {
                _resetFocusedChild = child;
                var state = focused is Control { FocusState: not FocusState.Unfocused } focusedControl
                    ? focusedControl.FocusState
                    : FocusState.Programmatic;
                _resetFocus = new ResetFocus(null, ReferenceEquals(focused, child) ? null : new WeakReference<UIElement>(focused), state);
            }
        }
        if (_resetFocusedChild is not null && ReferenceEquals(_resetFocusedChild, control))
        {
            _resetFocusedChild = null;
            _resetFocus = key is null ? null : _resetFocus! with { Key = key };
        }

        _recyclePool.Add(new PoolEntry(control, default,
            _reconciler.SuspendPendingRowRefreshes(control), Unparked: true));

        _realizedSinceReset = 0;
        if (_afterResetFlush is null) FlushAfterNextLayout(repeater);
    }

    private void FlushAfterNextLayout(ItemsRepeater repeater)
    {
        // Weak, like the focus watchers: a replaced template must not be kept alive by its
        // repeater's handler list.
        var self = new WeakReference<ElementFactory<T>>(this);
        EventHandler<object> handler = null!;
        handler = (_, _) =>
        {
            if (!self.TryGetTarget(out var factory))
            {
                repeater.LayoutUpdated -= handler;
                return;
            }
            // A LayoutUpdated raised for a pass that ran before the repeater realized its rows
            // again would park the very containers that pass is about to reuse. A repeater that
            // left the tree, or took another template, won't realize them through this factory.
            bool live = repeater.IsLoaded && ReferenceEquals(repeater.ItemTemplate, factory);
            if (live && factory._realizedSinceReset == 0 && factory._listState is { Source.Count: > 0 }) return;
            factory.FlushAfterReset(restoreFocus: live);
        };
        _afterResetRepeater = repeater;
        _afterResetFlush = handler;
        repeater.LayoutUpdated += handler;
    }

    private void FlushAfterReset(bool restoreFocus)
    {
        var repeater = _afterResetRepeater;
        if (repeater is not null && _afterResetFlush is { } handler)
            repeater.LayoutUpdated -= handler;
        _afterResetRepeater = null;
        _afterResetFlush = null;
        _resetFocusedChild = null;

        // Before parking: collapsing the container focus walked onto would move focus again.
        if (_resetFocus is { Key: not null } && restoreFocus && repeater is not null)
        {
            if (FocusWouldStealActivation(repeater))
            {
                _focusHolder = FindFocusedChild(repeater);
                _focusedAtDeferral = repeater.XamlRoot is { } deferralRoot ? FocusManager.GetFocusedElement(deferralRoot) : null;
                WaitForActivation(repeater);
            }
            else
            {
                RestoreResetFocus(repeater);
            }
        }
        else
        {
            _resetFocus = null;
        }

        ParkUnparked();
    }

    private void ParkUnparked()
    {
        for (var i = _recyclePool.Count - 1; i >= 0; i--)
        {
            var entry = _recyclePool[i];
            if (!entry.Unparked || ReferenceEquals(entry.Control, _focusHolder)) continue;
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
        // The repeater realizes the rest of its cache region in the passes after this one by adopting
        // from the pool, and a container trimmed now would be retired for good, so trim with one
        // realized window of slack. Rows that can't be adopted (GetElement mounts new containers for
        // them) still can't grow the pool past that across repeated Resets.
        TrimPool(slack: _maxRealized);
    }

    // From RunFocusedContainerCheck: a restore FlushAfterReset deferred to the window's activation.
    private bool TryRestoreDeferredResetFocus(ItemsRepeater repeater)
    {
        if (_resetFocus is null || AfterResetPending) return false;
        if (FocusWouldStealActivation(repeater))
        {
            WaitForActivation(repeater);
            return true;
        }
        // Focus that moved since the restore was deferred (say the user clicked another row, or
        // another control of the same row, to activate the window) is newer than the Reset's:
        // keep it.
        var focusedAtDeferral = _focusedAtDeferral;
        _focusedAtDeferral = null;
        if (_focusHolder is not null
            && !ReferenceEquals(repeater.XamlRoot is { } restoreRoot ? FocusManager.GetFocusedElement(restoreRoot) : null, focusedAtDeferral))
        {
            _resetFocus = null;
            _focusHolder = null;
        }
        else
        {
            RestoreResetFocus(repeater);
        }
        ParkUnparked();
        return true;
    }

    private void RestoreResetFocus(ItemsRepeater repeater)
    {
        var focus = _resetFocus!;
        var key = focus.Key!;
        _resetFocus = null;
        _focusHolder = null;
        // Focus that has left the list was moved by someone else; leave it there.
        if (!ReferenceEquals(repeater.ItemTemplate, this) || FindFocusedChild(repeater) is not { } focused)
            return;

        var viewport = FindViewport(repeater);
        bool itemInList = _listState is not null && _listState.ByKey.ContainsKey(key);
        if (itemInList && _controlByKey.TryGetValue(key, out var row) && repeater.GetElementIndex(row) >= 0)
        {
            // The element that had focus, when its row's container came back with it.
            if (focus.Element is { } weak && weak.TryGetTarget(out var element)
                && IsDescendantOf(element, row) && IsFullyInViewport(element, viewport)
                && (ReferenceEquals(FocusManager.GetFocusedElement(repeater.XamlRoot), element)
                    || FocusWithoutScrolling(element, focus.State)))
                return;
            if (ReferenceEquals(focused, row) && IsFullyInViewport(row, viewport))
                return;
        }
        // The item left the list: any fully visible row focus walked onto is as good as another.
        if (!itemInList && repeater.GetElementIndex(focused) >= 0 && IsFullyInViewport(focused, viewport))
            return;

        int index = itemInList ? _listState!.ByKey[key].Index : repeater.GetElementIndex(focused);
        MoveFocusOffStaleContainer(repeater, focused, key, index);
    }
}
