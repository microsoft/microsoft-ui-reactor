using System;
using System.Collections.Generic;
using Microsoft.UI.Reactor.Core;

namespace Microsoft.UI.Reactor.Hooks;

/// <summary>
/// Cell-level memoization hook for high-frequency list / grid bodies.
/// Reuses element references for cells whose item value (and declared
/// dependencies) haven't changed since the previous render. The reconciler
/// short-circuits on <see cref="object.ReferenceEquals(object?, object?)"/>,
/// so reused cells skip diffing entirely.
/// </summary>
/// <remarks>
/// <para>
/// Spec 034 §C. The signature deliberately matches <c>UseMemo</c> /
/// <c>UseEffect</c> / <c>UseCallback</c>: deps are trailing
/// <c>params</c>. The closure-capture correctness problem (a builder that
/// closes over <c>theme</c> / <c>selection</c> without listing them as
/// deps and silently renders stale) is caught at compile time by the
/// <c>REACTOR_HOOKS_007</c> Roslyn analyzer that ships with the framework.
/// Indirect captures through helper methods are a documented blind spot —
/// no static fix is available without whole-program analysis.
/// </para>
/// <para>
/// <b>When to use:</b> tickers, log tables, observability dashboards, file
/// lists, and other large readonly grids whose cell content is a pure
/// function of each item value plus a small set of declared
/// deps. <b>When not to use:</b> rows whose chrome depends on focus /
/// drag / selection / hover state that you aren't capturing in deps.
/// </para>
/// <para>
/// <b>gen2 trade-off:</b> memo trades short-lived gen0 churn for
/// longer-lived gen1/gen2 retention. Many memoized lists across an app
/// can compound gen2 pressure. Profile before deciding.
/// </para>
/// </remarks>
public static class UseMemoCellsExtensions
{
    /// <summary>
    /// Memoize cell construction for <paramref name="items"/>. On the first
    /// render the builder runs for every index; on subsequent renders, an
    /// item that compares <see cref="object.Equals(object?, object?)"/>
    /// against the previous render's value at the same index reuses the
    /// previous element. Any change to <paramref name="dependencies"/>
    /// invalidates the entire cache and rebuilds every cell.
    /// </summary>
    /// <typeparam name="T">Item type.</typeparam>
    /// <param name="ctx">The render context.</param>
    /// <param name="items">Source items, one cell per item.</param>
    /// <param name="builder">Builder for a single cell. Must be a pure
    /// function of <c>(item, index)</c> plus <paramref name="dependencies"/>.
    /// Closure captures missing from the deps list are flagged by the
    /// <c>REACTOR_HOOKS_007</c> analyzer.</param>
    /// <param name="dependencies">Trailing-<c>params</c> list of values
    /// the builder closes over. Equivalent semantics to <c>UseMemo</c>:
    /// any change invalidates the entire memo.</param>
    /// <example>
    /// <code>
    /// var scheme = ctx.UseColorScheme();
    /// var children = ctx.UseMemoCells(
    ///     stocks,
    ///     (item, i) =&gt; Cell(item, scheme),
    ///     scheme);   // ← deps; framework invalidates on change
    /// </code>
    /// </example>
    /// <remarks>Spec 034 §C.</remarks>
    public static Element[] UseMemoCells<T>(
        this RenderContext ctx,
        IReadOnlyList<T> items,
        Func<T, int, Element> builder,
        params object[] dependencies)
        where T : notnull
    {
        if (ctx is null) throw new ArgumentNullException(nameof(ctx));
        if (items is null) throw new ArgumentNullException(nameof(items));
        if (builder is null) throw new ArgumentNullException(nameof(builder));
        if (dependencies is null) throw new ArgumentNullException(nameof(dependencies));

        var stateRef = ctx.UseRef<MemoCellsState<T>?>(null);
        var prev = stateRef.Current;
        // Equality checks and builders can run user code. A nested render must
        // not overwrite the snapshot an outer pass is still comparing against.
        if (prev is not null) prev.Readers++;
        try
        {
            return BuildCells(stateRef, prev, items, builder, dependencies);
        }
        finally
        {
            if (prev is not null) prev.Readers--;
        }
    }

    private static Element[] BuildCells<T>(
        Ref<MemoCellsState<T>?> stateRef, MemoCellsState<T>? prev, IReadOnlyList<T> items,
        Func<T, int, Element> builder, object[] dependencies) where T : notnull
    {
        var depsChanged = prev is null || !RenderContext.DepsEqual(prev.Deps, dependencies);
        var count = items.Count;

        // Issue #659 (#47), hardened per review: full-cache-hit fast path.
        // Returns the prior children array with ZERO new allocations when deps are
        // unchanged, every item compares equal to the previous snapshot (same
        // count), AND no prior cell was theme-sensitive.
        //
        // The theme-sensitivity gate is LOAD-BEARING. Returning a reference-equal
        // Children array makes the container element ShallowEquals-skip its whole
        // subtree (Element.ShallowEquals reference-compares Children — Element.cs
        // ~622-699; Reconciler.Update then keeps the control and re-applies ONLY the
        // container's OWN ThemeBindings/ResourceOverrides, never the children's). A
        // theme-sensitive descendant would then never re-resolve its brush on a
        // theme change. When any child is theme-sensitive we fall through to the
        // fresh-array path so the container recurses and the theme re-applies —
        // matching the pre-optimization "fresh array every render" behavior. The
        // equality predicate matches the per-cell reuse loop below exactly
        // (object.Equals).
        if (!depsChanged && !prev!.AnyThemeSensitive && prev.Items.Length == count
            && AllItemsEqual(items, prev.Items, count))
            return prev.Children;

        var children = new Element[count];
        bool anyThemeSensitive = false;

        if (depsChanged)
        {
            for (int i = 0; i < count; i++)
            {
                var built = builder(items[i], i);
                children[i] = built;
                if (ChildDiffHints.IsThemeSensitive(built)) anyThemeSensitive = true;
            }
        }
        else
        {
            var prevItems = prev!.Items;
            var prevChildren = prev.Children;
            var prevLen = prevItems.Length;
            for (int i = 0; i < count; i++)
            {
                var item = items[i];
                Element cell = (i < prevLen && Equals(item, prevItems[i]))
                    ? prevChildren[i]
                    : builder(item, i);
                children[i] = cell;
                if (ChildDiffHints.IsThemeSensitive(cell)) anyThemeSensitive = true;
            }
        }

        // Recycle only a private input buffer, after all callbacks have succeeded.
        // A general list's indexer can throw partway through taking its snapshot.
        var source = items as T[];
        bool reuse = source is not null && prev is { Readers: 1 } && prev.Items.Length == count;
        var next = new MemoCellsState<T>(reuse ? prev!.Items : SnapshotItems(items), children, SnapshotDeps(dependencies))
        {
            AnyThemeSensitive = anyThemeSensitive,
        };
        if (reuse) Array.Copy(source!, next.Items, count);
        stateRef.Current = next;
        return children;
    }

    /// <summary>
    /// Memoize cell construction keyed by <paramref name="keySelector"/>.
    /// Cells are reused when both the item's key and value match the
    /// previous render. Keys that recur with mutated content rebuild that
    /// cell only. Reordered keys reuse cells (the reconciler's keyed-
    /// children path keeps the underlying control without unmount/remount).
    /// </summary>
    /// <param name="ctx">The render context.</param>
    /// <param name="items">Source items.</param>
    /// <param name="keySelector">Stable identity per item. Duplicate
    /// keys collapse to last-write-wins (later items overwrite earlier
    /// items in the lookup table).</param>
    /// <param name="builder">Cell builder; same contract as
    /// <see cref="UseMemoCells{T}"/>.</param>
    /// <param name="dependencies">Trailing-<c>params</c> deps.</param>
    /// <remarks>Spec 034 §C.</remarks>
    public static Element[] UseMemoCellsByKey<T, TKey>(
        this RenderContext ctx,
        IReadOnlyList<T> items,
        Func<T, TKey> keySelector,
        Func<T, int, Element> builder,
        params object[] dependencies)
        where T : notnull
        where TKey : notnull
    {
        if (ctx is null) throw new ArgumentNullException(nameof(ctx));
        if (items is null) throw new ArgumentNullException(nameof(items));
        if (keySelector is null) throw new ArgumentNullException(nameof(keySelector));
        if (builder is null) throw new ArgumentNullException(nameof(builder));
        if (dependencies is null) throw new ArgumentNullException(nameof(dependencies));

        var stateRef = ctx.UseRef<MemoCellsByKeyState<T, TKey>?>(null);
        var prev = stateRef.Current;
        var depsChanged = prev is null || !RenderContext.DepsEqual(prev.Deps, dependencies);
        var count = items.Count;
        var children = new Element[count];
        var keyToIndex = depsChanged ? null : prev!.KeyToIndex;

        for (int i = 0; i < count; i++)
        {
            var item = items[i];
            if (keyToIndex is not null
                && keyToIndex.TryGetValue(keySelector(item), out var prevIdx)
                && Equals(item, prev!.Items[prevIdx]))
            {
                children[i] = prev!.Children[prevIdx];
            }
            else
            {
                children[i] = builder(item, i);
            }
        }

        var snapshotItems = SnapshotItems(items);
        var snapshotKeyMap = new Dictionary<TKey, int>(count);
        for (int i = 0; i < count; i++)
        {
            // Last-write-wins on duplicate keys.
            snapshotKeyMap[keySelector(snapshotItems[i])] = i;
        }
        stateRef.Current = new MemoCellsByKeyState<T, TKey>(snapshotItems, children, SnapshotDeps(dependencies), snapshotKeyMap);
        return children;
    }

    /// <summary>
    /// Memoize cell construction when the data source already knows which
    /// indices changed. Skips the per-cell <see cref="object.Equals(object?, object?)"/>
    /// scan entirely; the builder runs only for indices in
    /// <paramref name="changedIndices"/>. When the item count changes
    /// between renders the overload falls back to a full rebuild
    /// (<paramref name="changedIndices"/> is treated as
    /// "rebuild everything") because the index space no longer matches
    /// the prior render. Callers whose lists grow or shrink frequently
    /// will get better incremental reuse from <see cref="UseMemoCells{T}"/>
    /// or <see cref="UseMemoCellsByKey{T,TKey}"/>, both of which can
    /// short-circuit per-cell on value or key equality across length
    /// changes.
    /// <para>
    /// On the steady-state path (unchanged count) the returned array reuses
    /// the previous render's element instance for every index NOT named in
    /// <paramref name="changedIndices"/>, and publishes a positional
    /// structural-skip hint (Spec 034 §C) keyed by reference on that array so
    /// the reconciler can update only the changed cells and skip the
    /// reference-equal remainder. The returned array is therefore the hook's
    /// retained memoized state AND the key of that hint: treat it as immutable
    /// and declare every change through a subsequent render's
    /// <paramref name="changedIndices"/> (React-style immutability — see
    /// AGENTS.md "Never mutate"). Mutating an unchanged slot in place both
    /// corrupts the memo's view of the previous render and can cause the
    /// reconciler to skip the mutated cell.
    /// </para>
    /// </summary>
    /// <param name="ctx">The render context.</param>
    /// <param name="items">Source items.</param>
    /// <param name="changedIndices">Indices whose item differs from the
    /// previous render. Negative indices and indices >= <c>items.Count</c>
    /// throw <see cref="ArgumentOutOfRangeException"/>. Duplicate indices are a
    /// caller-contract violation but are tolerated: they are de-duplicated
    /// before the named cells are rebuilt, so each cell is rebuilt exactly once
    /// and the structural-skip hint's theme tally stays exact.</param>
    /// <param name="builder">Cell builder; same contract as
    /// <see cref="UseMemoCells{T}"/>.</param>
    /// <param name="dependencies">Trailing-<c>params</c> deps.</param>
    /// <remarks>Spec 034 §C. A cell is "theme-sensitive" when it carries
    /// ThemeBindings or a ThemeRef-backed ResourceOverride; the hook tracks how
    /// many cells are theme-sensitive (carried forward incrementally) so the
    /// reconciler falls back to the full walk — which re-resolves themed brushes
    /// against the current effective theme — instead of structurally skipping
    /// such a range.</remarks>
    public static Element[] UseMemoCellsByIndex<T>(
        this RenderContext ctx,
        IReadOnlyList<T> items,
        IReadOnlyList<int> changedIndices,
        Func<T, int, Element> builder,
        params object[] dependencies)
        where T : notnull
    {
        if (ctx is null) throw new ArgumentNullException(nameof(ctx));
        if (items is null) throw new ArgumentNullException(nameof(items));
        if (changedIndices is null) throw new ArgumentNullException(nameof(changedIndices));
        if (builder is null) throw new ArgumentNullException(nameof(builder));
        if (dependencies is null) throw new ArgumentNullException(nameof(dependencies));

        var stateRef = ctx.UseRef<MemoCellsByIndexState?>(null);
        var prev = stateRef.Current;
        var depsChanged = prev is null || !RenderContext.DepsEqual(prev.Deps, dependencies);
        var count = items.Count;
        var children = new Element[count];

        if (depsChanged || prev!.Children.Length != count)
        {
            // First render or count changed: rebuild every cell.
            for (int i = 0; i < count; i++)
                children[i] = builder(items[i], i);
        }
        else
        {
            // Start with full reuse from prev, then rebuild only the named
            // indices. Validate bounds first so a bad caller can't half-update
            // the array before throwing.
            var prevChildren = prev!.Children;

            // Snapshot + dedupe the caller's changed indices up front. Duplicates
            // are a caller-contract violation; left in place they would (a) double
            // the incremental theme tally's subtract for a single cell — an
            // undercount can stay >= 0 and wrongly publish AnyThemeSensitive=false
            // while a themed cell remains — and (b) make the reconciler update the
            // same cell twice. Dedupe is order-irrelevant here: each cell is
            // rebuilt/updated independently of the others.
            int[] changed = SnapshotChangedIndices(changedIndices);
            for (int k = 0; k < changed.Length; k++)
            {
                int idx = changed[k];
                if ((uint)idx >= (uint)count)
                    throw new ArgumentOutOfRangeException(nameof(changedIndices),
                        $"Index {idx} is out of range for items list of length {count}.");
            }
            changed = Dedupe(changed);

            Array.Copy(prevChildren, children, count);

            // PR-C (Spec 034 §C): carry the theme-sensitive cell count forward so
            // the positional reconciler can safely structural-skip the untouched
            // (reference-equal) range. Start from the previous render's hint —
            // O(1); only on the first reuse after a full rebuild do we scan once.
            // "Theme-sensitive" = a ThemeRef-backed ResourceOverride ONLY (narrowed
            // per #758; see ChildDiffHints.IsThemeSensitive). ThemeBindings are NOT
            // counted: their live theme-resource bindings self-heal natively on a theme
            // change even when the container structural-skips them. The ResourceOverrides
            // arm is load-bearing here and consistent with Element.CanSkipUpdate (which
            // also declines the child-skip only for a ThemeRef override), so the count
            // gates exactly the cells whose concrete brush would otherwise go stale.
            int themeSensitiveCount = ChildDiffHints.TryGet(prevChildren, out var prevHint)
                ? prevHint.ThemeSensitiveCount
                : CountThemeSensitive(prevChildren);

            for (int k = 0; k < changed.Length; k++)
            {
                int idx = changed[k];
                if (ChildDiffHints.IsThemeSensitive(prevChildren[idx])) themeSensitiveCount--;
                var built = builder(items[idx], idx);
                children[idx] = built;
                if (ChildDiffHints.IsThemeSensitive(built)) themeSensitiveCount++;
            }

            // With deduped indices the incremental tally is exact; keep a defensive
            // floor as belt-and-suspenders against any unforeseen drift.
            if (themeSensitiveCount < 0)
                themeSensitiveCount = CountThemeSensitive(children);

            ChildDiffHints.Publish(children, new ChildDiffHint(
                changed, themeSensitiveCount, prevChildren));
        }

        // The caller supplies the change set. Unlike the value/key variants, we
        // never compare prior items, so don't read or retain a snapshot of them.
        stateRef.Current = new MemoCellsByIndexState(children, SnapshotDeps(dependencies));
        return children;
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    // <snippet:demo>
    // Memo snapshot: copy the caller's items into a private buffer so a
    // subsequent mutation by the caller can't corrupt the memo's view of
    // "what we showed last time".
    private static T[] SnapshotItems<T>(IReadOnlyList<T> items)
    {
        var snapshot = new T[items.Count];
        for (int i = 0; i < snapshot.Length; i++)
            snapshot[i] = items[i];
        return snapshot;
    }
    // </snippet:demo>

    private static object[] SnapshotDeps(object[] deps)
    {
        if (deps.Length == 0) return Array.Empty<object>();
        var copy = new object[deps.Length];
        Array.Copy(deps, copy, deps.Length);
        return copy;
    }

    // PR-C (Spec 034 §C) — snapshot the caller's changed-index list into a
    // private int[] so the published ChildDiffHint can't be corrupted by a
    // later caller mutation (the hint outlives the call via the weak-keyed CWT).
    private static int[] SnapshotChangedIndices(IReadOnlyList<int> changedIndices)
    {
        int n = changedIndices.Count;
        if (n == 0) return Array.Empty<int>();
        var arr = new int[n];
        for (int i = 0; i < n; i++)
            arr[i] = changedIndices[i];
        return arr;
    }

    // PR-C (Spec 034 §C) — remove duplicate indices from the (private, already
    // snapshotted) changed-index array. Duplicates are a caller-contract violation
    // that would corrupt the incremental theme tally and double the reconciler's
    // per-cell work. Sorting in place is acceptable: the array is private to this
    // call, callers get no ordering guarantee, and each cell reconciles
    // independently. Returns the same array when already duplicate-free (the
    // overwhelmingly common case), so steady-state reuse adds only an O(k log k)
    // sort over the typically-small changed set.
    private static int[] Dedupe(int[] indices)
    {
        if (indices.Length <= 1) return indices;
        Array.Sort(indices);
        int w = 1;
        for (int r = 1; r < indices.Length; r++)
        {
            if (indices[r] != indices[w - 1])
                indices[w++] = indices[r];
        }
        if (w == indices.Length) return indices;
        var trimmed = new int[w];
        Array.Copy(indices, trimmed, w);
        return trimmed;
    }

    // O(count) theme-sensitivity scan — used only on the first reuse render
    // after a full rebuild (no prior hint to carry forward) and as the
    // defensive recompute path; steady-state reuse stays O(changed).
    private static int CountThemeSensitive(Element[] cells)
    {
        int n = 0;
        for (int i = 0; i < cells.Length; i++)
            if (ChildDiffHints.IsThemeSensitive(cells[i])) n++;
        return n;
    }

    // Issue #659 (#47): positional value-equality scan for the full-cache-hit
    // fast path. Caller guarantees prev.Length == count. Uses the SAME
    // object.Equals semantics as the per-cell reuse loop above so the early-out
    // can never decide "all equal" where the normal path would have rebuilt a
    // cell (a divergence the earlier EqualityComparer<T>.Default version risked
    // for types whose IEquatable<T> differs from object.Equals).
    private static bool AllItemsEqual<T>(IReadOnlyList<T> items, T[] prevItems, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (!Equals(items[i], prevItems[i])) return false;
        }
        return true;
    }

    private sealed record MemoCellsState<T>(T[] Items, Element[] Children, object[] Deps)
    {
        public int Readers;

        // Issue #659 review (narrowed #758): true when any cell in Children carries a
        // ThemeRef-backed ResourceOverride (a concrete brush that does NOT self-heal).
        // Gates the base full-cache-hit early-out: a reference-equal Children array would
        // let the container ShallowEquals-skip the subtree and strand such a resolved
        // brush, so the early-out only fires when this is false. ThemeBindings are
        // excluded — their live theme-resource bindings self-heal natively across a skip.
        public bool AnyThemeSensitive { get; init; }
    }

    private sealed record MemoCellsByIndexState(Element[] Children, object[] Deps);

    private sealed record MemoCellsByKeyState<T, TKey>(T[] Items, Element[] Children, object[] Deps, Dictionary<TKey, int> KeyToIndex)
        where TKey : notnull;
}

/// <summary>
/// <see cref="Component"/>-class shims for <see cref="UseMemoCellsExtensions"/>
/// so subclasses can call <c>UseMemoCells</c> without going through
/// <c>this.Context</c>. Same semantics as the <see cref="RenderContext"/>
/// extension methods.
/// </summary>
/// <remarks>Spec 034 §C.</remarks>
public static class ComponentUseMemoCellsExtensions
{
    /// <summary>
    /// Component-extension shim for <see cref="UseMemoCellsExtensions.UseMemoCells{T}(RenderContext, IReadOnlyList{T}, Func{T, int, Element}, object[])"/>.
    /// Same semantics as the <see cref="RenderContext"/>-extension form;
    /// dispatches against <c>component.Context</c>.
    /// </summary>
    /// <typeparam name="T">Cell item type.</typeparam>
    /// <param name="component">The component whose render context owns the hook slot.</param>
    /// <param name="items">Source items.</param>
    /// <param name="builder">Per-cell builder.</param>
    /// <param name="dependencies">Additional hook dependencies.</param>
    public static Element[] UseMemoCells<T>(
        this Component component,
        IReadOnlyList<T> items,
        Func<T, int, Element> builder,
        params object[] dependencies)
        where T : notnull
    {
        if (component is null) throw new ArgumentNullException(nameof(component));
        return ComponentContext(component).UseMemoCells(items, builder, dependencies);
    }

    /// <summary>
    /// Component-extension shim for <see cref="UseMemoCellsExtensions.UseMemoCellsByKey{T, TKey}(RenderContext, IReadOnlyList{T}, Func{T, TKey}, Func{T, int, Element}, object[])"/>.
    /// Same semantics as the <see cref="RenderContext"/>-extension form;
    /// dispatches against <c>component.Context</c>.
    /// </summary>
    /// <typeparam name="T">Cell item type.</typeparam>
    /// <typeparam name="TKey">Stable cell key type.</typeparam>
    /// <param name="component">The component whose render context owns the hook slot.</param>
    /// <param name="items">Source items.</param>
    /// <param name="keySelector">Projection from item to stable key.</param>
    /// <param name="builder">Per-cell builder.</param>
    /// <param name="dependencies">Additional hook dependencies.</param>
    public static Element[] UseMemoCellsByKey<T, TKey>(
        this Component component,
        IReadOnlyList<T> items,
        Func<T, TKey> keySelector,
        Func<T, int, Element> builder,
        params object[] dependencies)
        where T : notnull
        where TKey : notnull
    {
        if (component is null) throw new ArgumentNullException(nameof(component));
        return ComponentContext(component).UseMemoCellsByKey(items, keySelector, builder, dependencies);
    }

    /// <summary>
    /// Component-extension shim for <see cref="UseMemoCellsExtensions.UseMemoCellsByIndex{T}(RenderContext, IReadOnlyList{T}, IReadOnlyList{int}, Func{T, int, Element}, object[])"/>.
    /// Same semantics as the <see cref="RenderContext"/>-extension form;
    /// dispatches against <c>component.Context</c>.
    /// </summary>
    /// <typeparam name="T">Cell item type.</typeparam>
    /// <param name="component">The component whose render context owns the hook slot.</param>
    /// <param name="items">Source items.</param>
    /// <param name="changedIndices">Indices whose builder output should re-run.</param>
    /// <param name="builder">Per-cell builder.</param>
    /// <param name="dependencies">Additional hook dependencies.</param>
    public static Element[] UseMemoCellsByIndex<T>(
        this Component component,
        IReadOnlyList<T> items,
        IReadOnlyList<int> changedIndices,
        Func<T, int, Element> builder,
        params object[] dependencies)
        where T : notnull
    {
        if (component is null) throw new ArgumentNullException(nameof(component));
        return ComponentContext(component).UseMemoCellsByIndex(items, changedIndices, builder, dependencies);
    }

    private static RenderContext ComponentContext(Component component)
    {
        // Component.Context is internal — but this assembly is the same as
        // Component, so the access is direct.
        return component.Context;
    }
}
