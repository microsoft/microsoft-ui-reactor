using System;
using System.Collections.Generic;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Elements;
using Microsoft.UI.Reactor.Hooks;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Behavior tests for the <see cref="UseMemoCellsExtensions"/> hook trio
/// (spec 034 §C). Operates on <see cref="RenderContext"/> directly — no
/// reconciler, no WinUI controls. Element constructors that require a
/// XAML application context are avoided; cells are stand-in
/// <see cref="DivElement"/> instances.
/// </summary>
public class UseMemoCellsTests
{
    private static RenderContext NewCtx()
    {
        var ctx = new RenderContext();
        ctx.BeginRender(() => { });
        return ctx;
    }

    private static Element MakeCell(int v)
        => new DivElement(Children: Array.Empty<Element>(), Content: $"v={v}");

    private record DivElement(Element[] Children, string Content) : Element;

    // ════════════════════════════════════════════════════════════════
    //  UseMemoCells (base)
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void First_Render_Builds_All_Cells()
    {
        var ctx = NewCtx();
        int builds = 0;
        var children = ctx.UseMemoCells<int>(
            new[] { 1, 2, 3 },
            (item, i) => { builds++; return MakeCell(item); });

        Assert.Equal(3, children.Length);
        Assert.Equal(3, builds);
    }

    [Fact]
    public void Same_Items_Same_Deps_Reuses_All_Cells()
    {
        var ctx = NewCtx();
        var items = new[] { 1, 2, 3 };
        int builds = 0;
        var first = ctx.UseMemoCells<int>(items, (item, i) => { builds++; return MakeCell(item); }, "deps");
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCells<int>(items, (item, i) => { builds++; return MakeCell(item); }, "deps");

        Assert.Equal(3, builds); // only first render built
        for (int i = 0; i < 3; i++)
            Assert.Same(first[i], second[i]);
    }

    [Fact]
    public void Partial_Item_Change_Rebuilds_Only_Changed_Indices()
    {
        var ctx = NewCtx();
        int builds = 0;
        var first = ctx.UseMemoCells<int>(new[] { 1, 2, 3 }, (item, i) => { builds++; return MakeCell(item); }, "deps");
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCells<int>(new[] { 1, 99, 3 }, (item, i) => { builds++; return MakeCell(item); }, "deps");

        Assert.Equal(3 + 1, builds);          // 3 first render + 1 second
        Assert.Same(first[0], second[0]);
        Assert.NotSame(first[1], second[1]);
        Assert.Same(first[2], second[2]);
    }

    [Fact]
    public void Same_Length_Updates_Keep_Snapshots_Independent_Of_Caller_And_Published_Children()
    {
        var ctx = NewCtx();
        int[] items = [1, 2];
        object[] deps = ["light"];
        var first = ctx.UseMemoCells(items, static (item, _) => MakeCell(item), deps);

        items[0] = 3;
        ctx.BeginRender(static () => { });
        var second = ctx.UseMemoCells(items, static (item, _) => MakeCell(item), deps);
        Assert.Equal("v=1", Assert.IsType<DivElement>(first[0]).Content);
        Assert.Equal("v=3", Assert.IsType<DivElement>(second[0]).Content);
        Assert.Same(first[1], second[1]);

        items[0] = 1;
        ctx.BeginRender(static () => { });
        var third = ctx.UseMemoCells(items, static (item, _) => MakeCell(item), deps);
        Assert.Equal("v=1", Assert.IsType<DivElement>(third[0]).Content);
        Assert.Same(second[1], third[1]);

        deps[0] = "dark";
        ctx.BeginRender(static () => { });
        var fourth = ctx.UseMemoCells(items, static (item, _) => MakeCell(item), deps);
        Assert.NotSame(third[1], fourth[1]);
    }

    [Fact]
    public void Failed_Build_Does_Not_Advance_The_Previous_Snapshot()
    {
        var ctx = NewCtx();
        int[] items = [1, 2];
        var before = ctx.UseMemoCells(items, static (item, _) => MakeCell(item));
        items[0] = 3;
        items[1] = 4;
        ctx.BeginRender(static () => { });
        Assert.Throws<InvalidOperationException>(() => ctx.UseMemoCells(items,
            static (item, i) => i == 1 ? throw new InvalidOperationException() : MakeCell(item)));

        ctx.BeginRender(static () => { });
        var after = ctx.UseMemoCells(items, static (item, _) => MakeCell(item));
        Assert.Equal("v=3", Assert.IsType<DivElement>(after[0]).Content);
        Assert.Equal("v=4", Assert.IsType<DivElement>(after[1]).Content);
        Assert.Equal("v=1", Assert.IsType<DivElement>(before[0]).Content);
    }

    [Fact]
    public void Failed_List_Snapshot_Does_Not_Overwrite_Part_Of_The_Previous_Snapshot()
    {
        var ctx = NewCtx();
        ctx.UseMemoCells(new[] { 1, 2 }, static (item, _) => MakeCell(item));
        var items = new TrackedItems(3, 4);

        ctx.BeginRender(static () => { });
        Assert.Throws<InvalidOperationException>(() => ctx.UseMemoCells(items, (item, index) =>
        {
            // Fail on the second snapshot read, after both cells have been built.
            if (index == 1)
            {
                items.Reads.Clear();
                items.ThrowOnIndex = 1;
            }
            return MakeCell(item);
        }));
        Assert.Equal([0, 1], items.Reads);

        ctx.BeginRender(static () => { });
        var retry = ctx.UseMemoCells(new[] { 3, 4 }, static (item, _) => MakeCell(item));
        Assert.Equal("v=3", Assert.IsType<DivElement>(retry[0]).Content);
        Assert.Equal("v=4", Assert.IsType<DivElement>(retry[1]).Content);
    }

    [Fact]
    public void Nested_Render_Cannot_Overwrite_Items_Still_Being_Compared()
    {
        var ctx = NewCtx();
        ctx.UseMemoCells(new[] { 1, 2 }, static (item, _) => MakeCell(item));
        ctx.BeginRender(static () => { });
        var outer = ctx.UseMemoCells(new[] { 3, 4 }, (item, index) =>
        {
            if (index == 0)
            {
                ctx.BeginRender(static () => { });
                ctx.UseMemoCells(new[] { 5, 4 }, static (inner, _) => MakeCell(inner));
            }
            return MakeCell(item);
        });
        Assert.Equal("v=4", Assert.IsType<DivElement>(outer[1]).Content);
    }

    [Fact]
    public void Changing_Array_Items_Allocates_One_Child_Array_Not_Two_Arrays()
    {
        var ctx = NewCtx();
        var a = MakeCell(1);
        var b = MakeCell(2);
        var items = new Element[256];
        Array.Fill(items, a);
        Element[] Render(Element first)
        {
            items[0] = first;
            ctx.BeginRender(static () => { });
            return ctx.UseMemoCells(items, static (item, _) => item);
        }

        var original = Render(a);
        Render(b);
        Render(b);
        const int passes = 32;
        long before = GC.GetAllocatedBytesForCurrentThread();
        Element[] current = original;
        for (int i = 0; i < passes; i++)
        {
            var item = i % 2 == 0 ? a : b;
            Render(item);
            current = Render(item); // A cache hit must release its reader before the next change.
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Same(a, original[0]);
        Assert.Same(b, current[0]);
        // Allow fixed overhead, but not a second full array of references.
        long payload = (long)passes * items.Length * IntPtr.Size;
        Assert.InRange(bytes, payload, payload + payload / 2);
    }

    [Fact]
    public void Deps_Change_Invalidates_Entire_Memo()
    {
        var ctx = NewCtx();
        int builds = 0;
        var first = ctx.UseMemoCells<int>(new[] { 1, 2, 3 }, (item, i) => { builds++; return MakeCell(item); }, "themeA");
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCells<int>(new[] { 1, 2, 3 }, (item, i) => { builds++; return MakeCell(item); }, "themeB");

        Assert.Equal(6, builds);
        for (int i = 0; i < 3; i++)
            Assert.NotSame(first[i], second[i]);
    }

    [Fact]
    public void Zero_Deps_Allowed_At_Runtime()
    {
        var ctx = NewCtx();
        var children = ctx.UseMemoCells<int>(new[] { 1 }, (item, i) => MakeCell(item));
        Assert.Single(children);
    }

    [Fact]
    public void Null_Items_Throws_ArgumentNullException()
    {
        var ctx = NewCtx();
        Assert.Throws<ArgumentNullException>(() =>
            ctx.UseMemoCells<int>(null!, (item, i) => MakeCell(item)));
    }

    [Fact]
    public void Null_Builder_Throws_ArgumentNullException()
    {
        var ctx = NewCtx();
        Assert.Throws<ArgumentNullException>(() =>
            ctx.UseMemoCells<int>(new[] { 1 }, null!));
    }

    [Fact]
    public void Explicit_Null_Deps_Array_Throws()
    {
        var ctx = NewCtx();
        Assert.Throws<ArgumentNullException>(() =>
            ctx.UseMemoCells<int>(new[] { 1 }, (item, i) => MakeCell(item), (object[])null!));
    }

    [Fact]
    public void Item_Count_Grows_New_Tail_Builds()
    {
        var ctx = NewCtx();
        int builds = 0;
        var first = ctx.UseMemoCells<int>(new[] { 1, 2 }, (item, i) => { builds++; return MakeCell(item); });
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCells<int>(new[] { 1, 2, 3 }, (item, i) => { builds++; return MakeCell(item); });

        Assert.Equal(2 + 1, builds);
        Assert.Same(first[0], second[0]);
        Assert.Same(first[1], second[1]);
        Assert.Equal(3, second.Length);
    }

    [Fact]
    public void Item_Count_Shrinks_Trailing_Children_Released()
    {
        var ctx = NewCtx();
        var first = ctx.UseMemoCells<int>(new[] { 1, 2, 3 }, (item, i) => MakeCell(item));
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCells<int>(new[] { 1, 2 }, (item, i) => MakeCell(item));

        Assert.Equal(2, second.Length);
        Assert.Same(first[0], second[0]);
        Assert.Same(first[1], second[1]);
    }

    [Fact]
    public void Hook_Order_Stable_Between_UseState_Calls()
    {
        var ctx = NewCtx();
        var (a, _) = ctx.UseState(0);
        var first = ctx.UseMemoCells<int>(new[] { 1 }, (item, i) => MakeCell(item));
        var (b, _) = ctx.UseState(0);

        ctx.BeginRender(() => { });
        var (a2, _) = ctx.UseState(0);
        var second = ctx.UseMemoCells<int>(new[] { 1 }, (item, i) => MakeCell(item));
        var (b2, _) = ctx.UseState(0);

        Assert.Same(first[0], second[0]);
        Assert.Equal(0, a2);
        Assert.Equal(0, b2);
    }

    // ════════════════════════════════════════════════════════════════
    //  UseMemoCellsByKey
    // ════════════════════════════════════════════════════════════════

    private record KeyedItem(int Id, string Body);

    [Fact]
    public void ByKey_Same_Key_And_Value_Reuses_Cell()
    {
        var ctx = NewCtx();
        var first = ctx.UseMemoCellsByKey<KeyedItem, int>(
            new[] { new KeyedItem(1, "a"), new KeyedItem(2, "b") },
            x => x.Id,
            (item, i) => MakeCell(item.Id));
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCellsByKey<KeyedItem, int>(
            new[] { new KeyedItem(1, "a"), new KeyedItem(2, "b") },
            x => x.Id,
            (item, i) => MakeCell(item.Id));

        Assert.Same(first[0], second[0]);
        Assert.Same(first[1], second[1]);
    }

    [Fact]
    public void ByKey_Same_Key_Different_Value_Rebuilds()
    {
        var ctx = NewCtx();
        var first = ctx.UseMemoCellsByKey<KeyedItem, int>(
            new[] { new KeyedItem(1, "a") },
            x => x.Id,
            (item, i) => MakeCell(item.Id));
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCellsByKey<KeyedItem, int>(
            new[] { new KeyedItem(1, "DIFFERENT") },
            x => x.Id,
            (item, i) => MakeCell(item.Id));

        Assert.NotSame(first[0], second[0]);
    }

    [Fact]
    public void ByKey_Reorder_Reuses_Cells_In_New_Positions()
    {
        var ctx = NewCtx();
        var a = new KeyedItem(1, "a");
        var b = new KeyedItem(2, "b");
        var first = ctx.UseMemoCellsByKey<KeyedItem, int>(
            new[] { a, b },
            x => x.Id,
            (item, i) => MakeCell(item.Id));
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCellsByKey<KeyedItem, int>(
            new[] { b, a },
            x => x.Id,
            (item, i) => MakeCell(item.Id));

        Assert.Same(first[1], second[0]);   // b moved from idx 1 → 0
        Assert.Same(first[0], second[1]);   // a moved from idx 0 → 1
    }

    [Fact]
    public void ByKey_Null_KeySelector_Throws()
    {
        var ctx = NewCtx();
        Assert.Throws<ArgumentNullException>(() =>
            ctx.UseMemoCellsByKey<KeyedItem, int>(
                new[] { new KeyedItem(1, "a") },
                null!,
                (item, i) => MakeCell(item.Id)));
    }

    [Fact]
    public void ByKey_Duplicate_Keys_Last_Write_Wins()
    {
        var ctx = NewCtx();
        // Two items with the same key (Id=1). Lookup table should map
        // Id=1 → index 1 (last write).
        var first = ctx.UseMemoCellsByKey<KeyedItem, int>(
            new[] { new KeyedItem(1, "a"), new KeyedItem(1, "b") },
            x => x.Id,
            (item, i) => MakeCell(item.Id));

        ctx.BeginRender(() => { });
        // Re-render with a single item matching the second one's value:
        // it should reuse the cell at index 1 (last-write-wins).
        int builds = 0;
        var second = ctx.UseMemoCellsByKey<KeyedItem, int>(
            new[] { new KeyedItem(1, "b") },
            x => x.Id,
            (item, i) => { builds++; return MakeCell(item.Id); });

        Assert.Same(first[1], second[0]);
        Assert.Equal(0, builds); // reused
    }

    // ════════════════════════════════════════════════════════════════
    //  UseMemoCellsByIndex
    // ════════════════════════════════════════════════════════════════

    private sealed class TrackedItems(params int[] items) : IReadOnlyList<int>
    {
        public List<int> Reads { get; } = [];
        public int? ThrowOnIndex { get; set; }
        public int Count => items.Length;
        public int this[int index]
        {
            get
            {
                Reads.Add(index);
                if (index == ThrowOnIndex) throw new InvalidOperationException();
                return items[index];
            }
        }

        public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)items).GetEnumerator();
        global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void ByIndex_Reads_Only_The_Items_It_Builds()
    {
        var ctx = NewCtx();
        var items = new TrackedItems(10, 20, 30);
        ctx.UseMemoCellsByIndex(items, [], (item, i) => MakeCell(item));
        Assert.Equal([0, 1, 2], items.Reads);

        ctx.BeginRender(() => { });
        items.Reads.Clear();
        ctx.UseMemoCellsByIndex(items, [1, 1], (item, i) => MakeCell(item));
        Assert.Equal([1], items.Reads);
    }

    [Fact]
    public void ByIndex_Empty_ChangedIndices_Same_Items_Full_Reuse()
    {
        var ctx = NewCtx();
        var items = new[] { 10, 20, 30 };
        var first = ctx.UseMemoCellsByIndex<int>(items, Array.Empty<int>(), (item, i) => MakeCell(item));
        ctx.BeginRender(() => { });
        int builds = 0;
        var second = ctx.UseMemoCellsByIndex<int>(items, Array.Empty<int>(), (item, i) => { builds++; return MakeCell(item); });

        Assert.Equal(0, builds);
        for (int i = 0; i < 3; i++) Assert.Same(first[i], second[i]);
    }

    [Fact]
    public void ByIndex_Single_Index_Change_Only_That_Cell_Rebuilds()
    {
        var ctx = NewCtx();
        var first = ctx.UseMemoCellsByIndex<int>(new[] { 10, 20, 30 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        ctx.BeginRender(() => { });
        int builds = 0;
        var second = ctx.UseMemoCellsByIndex<int>(new[] { 10, 99, 30 }, new[] { 1 }, (item, i) => { builds++; return MakeCell(item); });

        Assert.Equal(1, builds);
        Assert.Same(first[0], second[0]);
        Assert.NotSame(first[1], second[1]);
        Assert.Same(first[2], second[2]);
    }

    [Fact]
    public void ByIndex_Out_Of_Range_Throws()
    {
        var ctx = NewCtx();
        ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        ctx.BeginRender(() => { });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, new[] { 5 }, (item, i) => MakeCell(item)));
    }

    [Fact]
    public void ByIndex_Negative_Index_Throws()
    {
        var ctx = NewCtx();
        ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        ctx.BeginRender(() => { });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, new[] { -1 }, (item, i) => MakeCell(item)));
    }

    [Fact]
    public void ByIndex_Item_Count_Change_Falls_Back_To_Full_Rebuild()
    {
        var ctx = NewCtx();
        var first = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        ctx.BeginRender(() => { });
        int builds = 0;
        var second = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), (item, i) => { builds++; return MakeCell(item); });

        Assert.Equal(3, builds);
        Assert.Equal(3, second.Length);
    }

    [Fact]
    public void ByIndex_Null_ChangedIndices_Throws()
    {
        var ctx = NewCtx();
        Assert.Throws<ArgumentNullException>(() =>
            ctx.UseMemoCellsByIndex<int>(new[] { 1 }, null!, (item, i) => MakeCell(item)));
    }

    // ════════════════════════════════════════════════════════════════
    //  UseMemoCellsByIndex — PR-C ChildDiffHint publication (spec 034 §C)
    // ════════════════════════════════════════════════════════════════

    // Theme-sensitive cell for the ChildDiffHint counting-machinery tests below.
    // Uses a ResourceOverrides.ThemeRef (a CONCRETE brush resolved at reconcile) — the
    // arm RETAINED by #758 — NOT a ThemeBindings {ThemeResource} (which self-heals and is
    // no longer counted). The tally/publication logic under test is identical either way;
    // this keeps it exercised against the arm that still gates the skip.
    private static Element MakeThemedCell(int v)
        => new DivElement(Array.Empty<Element>(), $"v={v}")
        {
            ResourceOverrides = new ResourceOverrides(
                Literals: new Dictionary<string, object>(),
                ThemeRefs: new Dictionary<string, ThemeRef> { ["Foreground"] = new ThemeRef("SystemAccentColor") }),
        };

    // A ThemeBindings-only cell is NOT theme-sensitive after #758 (it self-heals) — used
    // to prove the producer no longer counts / gates on it.
    private static Element MakeThemeBindingCell(int v)
        => new DivElement(Array.Empty<Element>(), $"v={v}")
        {
            ThemeBindings = new Dictionary<string, ThemeRef> { ["Foreground"] = new ThemeRef("SystemAccentColor") },
        };

    [Fact]
    public void ByIndex_First_Render_Publishes_No_Hint()
    {
        // The rebuild-all branch does NOT publish: the fresh array is unrelated by
        // reference to any prior render, so a structural-skip hint would be unsound.
        var ctx = NewCtx();
        var first = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        Assert.False(ChildDiffHints.TryGet(first, out _));
    }

    [Fact]
    public void ByIndex_Count_Change_Publishes_No_Hint()
    {
        var ctx = NewCtx();
        ctx.UseMemoCellsByIndex<int>(new[] { 1, 2 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        ctx.BeginRender(() => { });
        var grown = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        Assert.False(ChildDiffHints.TryGet(grown, out _));
    }

    [Fact]
    public void ByIndex_Reuse_Publishes_Hint_With_ChangedIndices()
    {
        var ctx = NewCtx();
        ctx.UseMemoCellsByIndex<int>(new[] { 10, 20, 30 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCellsByIndex<int>(new[] { 10, 99, 30 }, new[] { 1 }, (item, i) => MakeCell(item));

        Assert.True(ChildDiffHints.TryGet(second, out var hint));
        Assert.Equal(new[] { 1 }, hint!.ChangedIndices);
        Assert.False(hint.AnyThemeSensitive);
    }

    [Fact]
    public void ByIndex_Reuse_Empty_Changes_Publishes_Empty_Hint()
    {
        var ctx = NewCtx();
        var items = new[] { 10, 20, 30 };
        ctx.UseMemoCellsByIndex<int>(items, Array.Empty<int>(), (item, i) => MakeCell(item));
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCellsByIndex<int>(items, Array.Empty<int>(), (item, i) => MakeCell(item));

        Assert.True(ChildDiffHints.TryGet(second, out var hint));
        Assert.Empty(hint!.ChangedIndices);
    }

    [Fact]
    public void ByIndex_ChangedIndices_Are_Snapshotted_Against_Caller_Mutation()
    {
        var ctx = NewCtx();
        ctx.UseMemoCellsByIndex<int>(new[] { 10, 20, 30 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        ctx.BeginRender(() => { });
        var changed = new[] { 1 };
        var second = ctx.UseMemoCellsByIndex<int>(new[] { 10, 99, 30 }, changed, (item, i) => MakeCell(item));

        changed[0] = 2; // caller mutates after the call — hint must be unaffected

        Assert.True(ChildDiffHints.TryGet(second, out var hint));
        Assert.Equal(new[] { 1 }, hint!.ChangedIndices);
    }

    [Fact]
    public void ByIndex_Reuse_Hint_Counts_ThemeSensitive_Cells()
    {
        var ctx = NewCtx();
        // Cells 0 and 2 themed, cell 1 plain.
        Func<int, int, Element> build = (item, i) => i == 1 ? MakeCell(item) : MakeThemedCell(item);
        var items = new[] { 10, 20, 30 };
        ctx.UseMemoCellsByIndex<int>(items, Array.Empty<int>(), build);
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCellsByIndex<int>(items, Array.Empty<int>(), build);

        Assert.True(ChildDiffHints.TryGet(second, out var hint));
        Assert.True(hint!.AnyThemeSensitive);
        Assert.Equal(2, hint.ThemeSensitiveCount);
    }

    [Fact]
    public void ByIndex_Reuse_ThemeBindings_Cells_Are_Not_ThemeSensitive()
    {
        // #758 gate-teeth: a range of ThemeBindings-only cells must publish
        // AnyThemeSensitive=false (was true) so the #750 container fast-path engages and
        // structurally skips them — their live theme-resource bindings self-heal natively.
        // Reverting the ChildDiffHints.IsThemeSensitive arm makes this go red.
        var ctx = NewCtx();
        Func<int, int, Element> themed = (item, i) => MakeThemeBindingCell(item);
        var items = new[] { 10, 20, 30 };
        ctx.UseMemoCellsByIndex<int>(items, Array.Empty<int>(), themed);
        ctx.BeginRender(() => { });
        var second = ctx.UseMemoCellsByIndex<int>(items, Array.Empty<int>(), themed);

        Assert.True(ChildDiffHints.TryGet(second, out var hint));
        Assert.False(hint!.AnyThemeSensitive);
        Assert.Equal(0, hint.ThemeSensitiveCount);
    }

    [Fact]
    public void ByIndex_Incremental_ThemeCount_Decrements_When_Cell_Becomes_Plain()
    {
        var ctx = NewCtx();
        // R1 (rebuild-all): [themed, themed, plain] — no hint yet.
        Func<int, int, Element> r1 = (item, i) => i == 2 ? MakeCell(item) : MakeThemedCell(item);
        ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), r1);
        // R2 (reuse, no change): counts prev = 2, publishes hint count 2.
        ctx.BeginRender(() => { });
        var r2 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), r1);
        Assert.True(ChildDiffHints.TryGet(r2, out var h2));
        Assert.Equal(2, h2!.ThemeSensitiveCount);
        // R3 (reuse, change idx 0 -> plain): incremental from prior hint, 2 -> 1.
        ctx.BeginRender(() => { });
        var r3 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, new[] { 0 }, (item, i) => MakeCell(item));
        Assert.True(ChildDiffHints.TryGet(r3, out var h3));
        Assert.Equal(1, h3!.ThemeSensitiveCount);
    }

    [Fact]
    public void ByIndex_Incremental_ThemeCount_Increments_When_Cell_Becomes_Themed()
    {
        var ctx = NewCtx();
        // R1: all plain.
        ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        // R2 (reuse, no change): count 0.
        ctx.BeginRender(() => { });
        var r2 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        Assert.True(ChildDiffHints.TryGet(r2, out var h2));
        Assert.Equal(0, h2!.ThemeSensitiveCount);
        // R3 (reuse, change idx 1 -> themed): 0 -> 1.
        ctx.BeginRender(() => { });
        var r3 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, new[] { 1 }, (item, i) => MakeThemedCell(item));
        Assert.True(ChildDiffHints.TryGet(r3, out var h3));
        Assert.Equal(1, h3!.ThemeSensitiveCount);
        Assert.True(h3.AnyThemeSensitive);
    }

    [Fact]
    public void ByIndex_Incremental_ThemeCount_Carries_Across_Chained_Reuse()
    {
        var ctx = NewCtx();
        Func<int, int, Element> themed = (item, i) => MakeThemedCell(item);
        // R1/R2: [themed, themed, themed] -> count 3.
        ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), themed);
        ctx.BeginRender(() => { });
        var r2 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), themed);
        Assert.True(ChildDiffHints.TryGet(r2, out var h2));
        Assert.Equal(3, h2!.ThemeSensitiveCount);
        // R3 consumes h2: idx 0 themed -> plain. 3 -> 2.
        ctx.BeginRender(() => { });
        var r3 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, new[] { 0 }, (item, i) => MakeCell(item));
        Assert.True(ChildDiffHints.TryGet(r3, out var h3));
        Assert.Equal(2, h3!.ThemeSensitiveCount);
        // R4 consumes h3: idx 1 themed -> plain. 2 -> 1.
        ctx.BeginRender(() => { });
        var r4 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, new[] { 1 }, (item, i) => MakeCell(item));
        Assert.True(ChildDiffHints.TryGet(r4, out var h4));
        Assert.Equal(1, h4!.ThemeSensitiveCount);
        // R5 consumes h4: idx 1 plain -> themed again. 1 -> 2.
        ctx.BeginRender(() => { });
        var r5 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, new[] { 1 },
            (item, i) => i == 1 ? MakeThemedCell(item) : MakeCell(item));
        Assert.True(ChildDiffHints.TryGet(r5, out var h5));
        Assert.Equal(2, h5!.ThemeSensitiveCount);
    }

    [Fact]
    public void ByIndex_Duplicate_Changed_Index_Does_Not_Falsely_Clear_ThemeSensitive()
    {
        var ctx = NewCtx();
        // R1/R2: [themed, themed] -> reused count 2.
        Func<int, int, Element> themed = (item, i) => MakeThemedCell(item);
        ctx.UseMemoCellsByIndex<int>(new[] { 1, 2 }, Array.Empty<int>(), themed);
        ctx.BeginRender(() => { });
        var r2 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2 }, Array.Empty<int>(), themed);
        Assert.True(ChildDiffHints.TryGet(r2, out var h2));
        Assert.Equal(2, h2!.ThemeSensitiveCount);

        // R3: change index 0 themed -> plain, listed TWICE (caller-contract
        // violation). Without dedup the incremental tally goes 2 -> 1 -> 0 and
        // publishes AnyThemeSensitive=false while cell 1 is still themed — the
        // reconciler would then unsafely structural-skip a theme-sensitive cell on
        // a theme flip. Dedup keeps the count exact and the safety flag honest.
        ctx.BeginRender(() => { });
        var r3 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2 }, new[] { 0, 0 }, (item, i) => MakeCell(item));
        Assert.True(ChildDiffHints.TryGet(r3, out var h3));
        Assert.Equal(1, h3!.ThemeSensitiveCount);   // cell 1 still themed
        Assert.True(h3.AnyThemeSensitive);          // MUST stay true — the safety bit
        Assert.Equal(new[] { 0 }, h3.ChangedIndices); // published indices are deduped
    }

    [Fact]
    public void ByIndex_Duplicate_Changed_Index_Builds_Cell_Once()
    {
        var ctx = NewCtx();
        ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), (item, i) => MakeCell(item));
        ctx.BeginRender(() => { });
        int builds = 0;
        ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, new[] { 1, 1, 1 },
            (item, i) => { builds++; return MakeCell(item); });
        Assert.Equal(1, builds); // deduped: index 1 rebuilt once, not three times
    }

    [Fact]
    public void ByIndex_Null_Cell_Does_Not_Throw_Theme_Scan()
    {
        var ctx = NewCtx();
        // A builder may legitimately return null (ChildReconciler.Filter drops nulls
        // downstream). PR-C's theme tally inspects prev/built cells, so it MUST treat
        // a null as non-theme-sensitive rather than NRE on element.ThemeBindings.
        Func<int, int, Element> withNull = (item, i) => i == 1 ? null! : MakeCell(item);
        ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), withNull);

        // First reuse: TryGet(prev) misses (first render publishes no hint), so the
        // O(count) CountThemeSensitive scans the prior array — which holds a null.
        ctx.BeginRender(() => { });
        var r2 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, Array.Empty<int>(), withNull);
        Assert.True(ChildDiffHints.TryGet(r2, out var h2));
        Assert.Equal(0, h2!.ThemeSensitiveCount);
        Assert.Null(r2[1]); // null cell preserved through reuse

        // Change the null cell -> themed: the incremental tally reads prev[1] (null,
        // not sensitive -> no decrement) and built (themed -> increment).
        ctx.BeginRender(() => { });
        var r3 = ctx.UseMemoCellsByIndex<int>(new[] { 1, 2, 3 }, new[] { 1 }, (item, i) => MakeThemedCell(item));
        Assert.True(ChildDiffHints.TryGet(r3, out var h3));
        Assert.Equal(1, h3!.ThemeSensitiveCount);
    }
}

