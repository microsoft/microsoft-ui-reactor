using System.Collections.Specialized;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.Internal;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Internal;

/// <summary>
/// Exhaustive coverage of <see cref="KeyedListDiff.Apply"/> per spec 042
/// §4.3 — single insert/remove/move, prefix/suffix lockstep, reverse,
/// shuffle, duplicate-key bailout, null keys matched by position, churn-threshold bailout,
/// idempotency, and the survivor-identity invariant WinUI relies on.
/// </summary>
public class KeyedListDiffTests
{
    // ────────────────────────────────────────────────────────────────────
    //  Helpers — capture the OC's CollectionChanged stream and prepare
    //  state from a string array so test cases stay readable.
    // ────────────────────────────────────────────────────────────────────

    private sealed record Item(string Id);

    private static string Key(Item i, int _) => i.Id;

    private static ReactorListState Seed(params string[] keys)
    {
        var s = new ReactorListState();
        var seed = new (int Index, string Key)[keys.Length];
        for (int i = 0; i < keys.Length; i++) seed[i] = (i, keys[i]);
        s.Reset(seed);
        return s;
    }

    private static Item[] Items(params string[] keys)
    {
        var arr = new Item[keys.Length];
        for (int i = 0; i < keys.Length; i++) arr[i] = new Item(keys[i]);
        return arr;
    }

    private sealed class Recorder
    {
        public readonly List<NotifyCollectionChangedEventArgs> Events = new();
        public Recorder(ReactorListState state) =>
            state.Source.CollectionChanged += (_, e) => Events.Add(e);
        public int Count(NotifyCollectionChangedAction action) =>
            Events.Count(e => e.Action == action);
    }

    private static void AssertKeysMatch(ReactorListState s, params string[] expected)
    {
        Assert.Equal(expected.Length, s.Source.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], s.Source[i].Key);
            Assert.Equal(i, s.Source[i].Index);
        }
        Assert.Equal(expected, s.LastKeys);
        // ByKey count never exceeds Source count (duplicates would have
        // bailed out before this method is called).
        Assert.Equal(expected.Length, s.ByKey.Count);
    }

    // ────────────────────────────────────────────────────────────────────
    //  Empty / no-op shapes
    // ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Apply_Empty_To_Empty_NoOp()
    {
        var s = Seed();
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items(), Key);

        Assert.False(stats.AnyOps);
        Assert.False(stats.Bailout);
        Assert.Empty(rec.Events);
    }

    [Fact]
    public void Apply_Identical_NoOp_No_CollectionChanged_Events()
    {
        var s = Seed("a", "b", "c");
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items("a", "b", "c"), Key);

        Assert.False(stats.AnyOps);
        Assert.Empty(rec.Events);
        AssertKeysMatch(s, "a", "b", "c");
    }

    [Fact]
    public void Apply_Idempotency_Second_Apply_Is_NoOp()
    {
        var s = Seed("a", "b");
        KeyedListDiff.Apply(s, Items("x", "a", "b", "y"), Key); // arbitrary diff

        var rec = new Recorder(s);
        var stats = KeyedListDiff.Apply(s, Items("x", "a", "b", "y"), Key);

        Assert.False(stats.AnyOps);
        Assert.Empty(rec.Events);
    }

    // ────────────────────────────────────────────────────────────────────
    //  Empty ↔ non-empty
    // ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Apply_Empty_To_NonEmpty_Emits_Inserts()
    {
        var s = Seed();
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items("a", "b", "c"), Key);

        Assert.Equal(3, stats.Inserts);
        Assert.Equal(0, stats.Removes);
        Assert.Equal(0, stats.Moves);
        Assert.Equal(3, rec.Count(NotifyCollectionChangedAction.Add));
        AssertKeysMatch(s, "a", "b", "c");
    }

    [Fact]
    public void Apply_NonEmpty_To_Empty_Emits_Removes()
    {
        var s = Seed("a", "b", "c");
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items(), Key);

        Assert.Equal(0, stats.Inserts);
        Assert.Equal(3, stats.Removes);
        Assert.Equal(3, rec.Count(NotifyCollectionChangedAction.Remove));
        Assert.Empty(s.Source);
        Assert.Empty(s.ByKey);
        Assert.Empty(s.LastKeys);
    }

    // ────────────────────────────────────────────────────────────────────
    //  Single-op fast paths
    // ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Apply_Single_Append_Emits_One_Add()
    {
        var s = Seed("a", "b", "c");
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items("a", "b", "c", "d"), Key);

        Assert.Equal(1, stats.Inserts);
        Assert.Equal(0, stats.Removes);
        Assert.Equal(0, stats.Moves);
        Assert.Equal(1, rec.Count(NotifyCollectionChangedAction.Add));
        AssertKeysMatch(s, "a", "b", "c", "d");
    }

    [Fact]
    public void Apply_Single_Prepend_Emits_One_Add()
    {
        var s = Seed("a", "b", "c");
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items("z", "a", "b", "c"), Key);

        Assert.Equal(1, stats.Inserts);
        Assert.Equal(0, stats.Removes);
        Assert.Equal(0, stats.Moves);
        Assert.Equal(1, rec.Count(NotifyCollectionChangedAction.Add));
        AssertKeysMatch(s, "z", "a", "b", "c");
    }

    [Fact]
    public void Apply_Insert_In_Middle()
    {
        var s = Seed("a", "b", "d", "e");
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items("a", "b", "c", "d", "e"), Key);

        Assert.Equal(1, stats.Inserts);
        Assert.Equal(0, stats.Removes);
        Assert.Equal(0, stats.Moves);
        Assert.Equal(1, rec.Count(NotifyCollectionChangedAction.Add));
        AssertKeysMatch(s, "a", "b", "c", "d", "e");
    }

    [Fact]
    public void Apply_Remove_From_Start()
    {
        var s = Seed("a", "b", "c");
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items("b", "c"), Key);

        Assert.Equal(0, stats.Inserts);
        Assert.Equal(1, stats.Removes);
        Assert.Equal(0, stats.Moves);
        Assert.Equal(1, rec.Count(NotifyCollectionChangedAction.Remove));
        AssertKeysMatch(s, "b", "c");
    }

    [Fact]
    public void Apply_Remove_From_Middle()
    {
        var s = Seed("a", "b", "c", "d");
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items("a", "b", "d"), Key);

        Assert.Equal(0, stats.Inserts);
        Assert.Equal(1, stats.Removes);
        Assert.Equal(0, stats.Moves);
        Assert.Equal(1, rec.Count(NotifyCollectionChangedAction.Remove));
        AssertKeysMatch(s, "a", "b", "d");
    }

    [Fact]
    public void Apply_Remove_From_End()
    {
        var s = Seed("a", "b", "c");
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items("a", "b"), Key);

        Assert.Equal(0, stats.Inserts);
        Assert.Equal(1, stats.Removes);
        Assert.Equal(0, stats.Moves);
        Assert.Equal(1, rec.Count(NotifyCollectionChangedAction.Remove));
        AssertKeysMatch(s, "a", "b");
    }

    // ────────────────────────────────────────────────────────────────────
    //  Moves
    // ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Apply_Single_Move_Up_By_One()
    {
        // [a,b,c,d] → [a,c,b,d] — move c from index 2 to index 1
        var s = Seed("a", "b", "c", "d");
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items("a", "c", "b", "d"), Key);

        Assert.Equal(0, stats.Inserts);
        Assert.Equal(0, stats.Removes);
        Assert.Equal(1, stats.Moves);
        Assert.Equal(1, rec.Count(NotifyCollectionChangedAction.Move));
        AssertKeysMatch(s, "a", "c", "b", "d");
    }

    [Fact]
    public void Apply_Move_Long_Distance()
    {
        // [a,b,c,d,e] → [e,a,b,c,d] — move e from index 4 to index 0
        var s = Seed("a", "b", "c", "d", "e");
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items("e", "a", "b", "c", "d"), Key);

        // a..d keep their relative order, so only e moves (issue #1949).
        Assert.Equal(0, stats.Inserts);
        Assert.Equal(0, stats.Removes);
        Assert.Equal(1, stats.Moves);
        Assert.Equal(1, rec.Count(NotifyCollectionChangedAction.Move));
        AssertKeysMatch(s, "e", "a", "b", "c", "d");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Apply_Moving_One_Row_Across_The_List_Is_One_Move(bool repeater)
    {
        // Issue #1949: the forward walk moved every row the first row passed (99 Moves here).
        var keys = Keys(100);
        var s = Seed(keys);
        s.ReorderWithReset = repeater;
        var rec = new Recorder(s);
        var next = keys.Skip(1).Append(keys[0]).ToArray();

        var stats = KeyedListDiff.Apply(s, Items(next), Key);

        Assert.Equal(1, stats.Moves);
        Assert.Single(rec.Events);
        Assert.Equal(1, rec.Count(NotifyCollectionChangedAction.Move));
        AssertKeysMatch(s, next);
    }

    [Fact]
    public void Apply_Appended_Batch_Is_Inserted_In_Ascending_Order()
    {
        // Each new row goes straight to its index. Inserting each before the row inserted after
        // it (a backward walk) would shift and reindex the whole batch on every insert.
        var keys = Keys(100);
        var s = Seed(keys);
        var rec = new Recorder(s);
        var next = keys.Concat(Keys(5, "n")).ToArray();

        var stats = KeyedListDiff.Apply(s, Items(next), Key);

        Assert.Equal(5, stats.Inserts);
        Assert.Equal(new[] { 100, 101, 102, 103, 104 }, rec.Events.Select(e => e.NewStartingIndex));
        AssertKeysMatch(s, next);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Apply_Moves_Every_Survivor_Outside_The_Longest_Kept_Run_And_No_Other(int seed)
    {
        // Oracle: an O(n²) longest increasing subsequence of the survivors' old positions in new
        // order. Every survivor outside it must move once, and none inside it.
        var random = new global::System.Random(seed);
        for (int round = 0; round < 300; round++)
        {
            int oldCount = random.Next(0, 40);
            var oldKeys = Keys(oldCount);
            var next = oldKeys.Where(_ => random.Next(8) != 0).ToList();
            switch (random.Next(3))
            {
                case 0: next = next.OrderBy(_ => random.Next()).ToList(); break;
                case 1:
                    for (int m = random.Next(1, 4); m > 0 && next.Count > 1; m--)
                    {
                        int from = random.Next(next.Count);
                        var moved = next[from];
                        next.RemoveAt(from);
                        next.Insert(random.Next(next.Count + 1), moved);
                    }
                    break;
                default:
                    int start = random.Next(next.Count + 1), end = random.Next(start, next.Count + 1);
                    next.Reverse(start, end - start);
                    break;
            }
            int added = random.Next(0, 3);
            for (int i = 0; i < added; i++)
                next.Insert(random.Next(next.Count + 1), $"n{round}_{i}");
            var newKeys = next.ToArray();

            var s = Seed(oldKeys);
            var rows = s.ByKey.ToDictionary(p => p.Key, p => p.Value);
            var rec = new Recorder(s);
            bool animate = round % 2 == 1;
            var stats = KeyedListDiff.Apply(s, Items(newKeys), Key,
                ambient: animate ? new AmbientAnimation(AnimationKind.Spring) : null);
            if (stats.Bailout) continue;

            // Under an animation, MovedRows is the survivors whose rank among the survivors
            // changed, in new order.
            var survivorsNew = newKeys.Where(rows.ContainsKey).ToList();
            var survivorsOld = oldKeys.Where(survivorsNew.Contains).ToList();
            var displaced = survivorsNew.Where((k, i) => survivorsOld[i] != k).ToList();
            if (animate && displaced.Count > 0)
                Assert.Equal(displaced, stats.MovedRows!.Select(r => r.Key));
            else
                Assert.Null(stats.MovedRows);

            var oldPos = newKeys.Where(rows.ContainsKey).Select(k => global::System.Array.IndexOf(oldKeys, k)).ToArray();
            var best = new int[oldPos.Length];
            for (int i = 0; i < oldPos.Length; i++)
            {
                best[i] = 1;
                for (int j = 0; j < i; j++)
                    if (oldPos[j] < oldPos[i]) best[i] = global::System.Math.Max(best[i], best[j] + 1);
            }
            int kept = best.Length == 0 ? 0 : best.Max();

            Assert.Equal(oldPos.Length - kept, stats.Moves);
            Assert.Equal(stats.Moves, rec.Count(NotifyCollectionChangedAction.Move));
            AssertKeysMatch(s, newKeys);
            foreach (var key in newKeys)
                if (rows.TryGetValue(key, out var row))
                    Assert.Same(row, s.ByKey[key]);
        }
    }

    [Fact]
    public void Apply_Reverse_Five_Items_Yields_Multiple_Moves_Not_Removes()
    {
        // [a,b,c,d,e] → [e,d,c,b,a]
        var s = Seed("a", "b", "c", "d", "e");
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items("e", "d", "c", "b", "a"), Key);

        // Reverse fails the >25% bulk-replace check (churn is 0 since all
        // keys are retained — they just changed order), so the general
        // algorithm runs and emits Moves, not Inserts/Removes.
        Assert.Equal(0, stats.Inserts);
        Assert.Equal(0, stats.Removes);
        Assert.True(stats.Moves >= 1);
        Assert.Equal(0, rec.Count(NotifyCollectionChangedAction.Add));
        Assert.Equal(0, rec.Count(NotifyCollectionChangedAction.Remove));
        AssertKeysMatch(s, "e", "d", "c", "b", "a");
    }

    [Fact]
    public void Apply_Shuffle_Preserves_All_Survivors_And_Order_Is_Correct()
    {
        var s = Seed("a", "b", "c", "d", "e", "f", "g", "h");
        var stats = KeyedListDiff.Apply(s, Items("c", "f", "a", "h", "b", "g", "d", "e"), Key);

        Assert.Equal(0, stats.Inserts);
        Assert.Equal(0, stats.Removes);
        Assert.Equal(8, stats.Survivors);
        AssertKeysMatch(s, "c", "f", "a", "h", "b", "g", "d", "e");
    }

    // ────────────────────────────────────────────────────────────────────
    //  Survivor identity — WinUI relies on object-identity stability
    // ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Survivor_ReactorRow_Identity_Is_Preserved_Across_Diffs()
    {
        var s = Seed("a", "b", "c");
        var rowA = s.ByKey["a"];
        var rowB = s.ByKey["b"];
        var rowC = s.ByKey["c"];

        KeyedListDiff.Apply(s, Items("z", "b", "a", "c"), Key);

        // a, b, c all survived — their ReactorRow refs must be the same
        // instances. This is the contract WinUI uses to recognize "this
        // item moved" from the CollectionChanged stream.
        Assert.Same(rowB, s.Source[1]);
        Assert.Same(rowA, s.Source[2]);
        Assert.Same(rowC, s.Source[3]);
    }

    [Fact]
    public void Survivor_ReactorRow_Identity_Survives_Insert_Plus_Remove()
    {
        var s = Seed("a", "b", "c", "d");
        var rowB = s.ByKey["b"];
        var rowC = s.ByKey["c"];

        KeyedListDiff.Apply(s, Items("a", "b", "c", "e"), Key); // remove d, add e

        Assert.Same(rowB, s.ByKey["b"]);
        Assert.Same(rowC, s.ByKey["c"]);
        Assert.True(s.ByKey.ContainsKey("e"));
        Assert.False(s.ByKey.ContainsKey("d"));
    }

    // ────────────────────────────────────────────────────────────────────
    //  Bailout — duplicate keys, null keys, >25% churn
    // ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Apply_Duplicate_Keys_Triggers_Bailout()
    {
        var s = Seed("a", "b", "c");
        var logger = new TestLogger();

        var stats = KeyedListDiff.Apply(
            s,
            Items("a", "b", "c", "a"), // "a" duplicated
            Key,
            logger,
            "TestList");

        Assert.True(stats.Bailout);
        Assert.Contains("duplicate", string.Join('\n', logger.Messages));
        // Reset still produced a coherent Source — Source.Count matches
        // the user input (4 rows, even with the duplicate).
        Assert.Equal(4, s.Source.Count);
    }

    [Fact]
    public void Apply_Unchanged_Duplicate_List_Re_Bails_Instead_Of_NoOp_FastPath()
    {
        // Regression for the #657 review (#1/#4): the no-op fast path runs ABOVE
        // the duplicate scan, so it is gated on `ByKey.Count == oldCount`. A list
        // that is UNCHANGED yet already holds duplicate keys — the state a prior
        // duplicate bailout leaves behind, since ReactorListState.Reset preserves
        // the dups in Source/LastKeys but ByKey collapses to first occurrences —
        // must NOT short-circuit to Empty. It has to re-take the duplicate
        // bailout so the keyed diff never runs in an invalid duplicate state.
        var s = Seed("a", "b", "c");

        // 1) First diff with a duplicate → bailout. State now carries the dup:
        //    LastKeys = [a,b,c,a] (count 4), ByKey = {a,b,c} (count 3).
        var first = KeyedListDiff.Apply(s, Items("a", "b", "c", "a"), Key);
        Assert.True(first.Bailout);
        Assert.Equal(4, s.LastKeys.Count);
        Assert.Equal(3, s.ByKey.Count); // duplicate collapsed in ByKey

        // 2) Re-apply the IDENTICAL duplicate list. oldCount(4) == newCount(4)
        //    and LastKeys matches, so WITHOUT the ByKey.Count guard this would
        //    hit the no-op fast path and return Empty (Bailout == false), leaving
        //    the duplicate state unhandled. The guard forces the bailout again.
        var second = KeyedListDiff.Apply(s, Items("a", "b", "c", "a"), Key);
        Assert.True(second.Bailout,
            "an unchanged duplicate list must re-take the duplicate bailout, not " +
            "the no-op fast path (the ByKey.Count == oldCount guard enforces this)");
        Assert.Equal(4, s.Source.Count);
    }

    [Fact]
    public void Apply_Null_Key_IsReported_AndMatchedByPosition()
    {
        var s = Seed("a", "b");
        var logger = new TestLogger();

        var stats = KeyedListDiff.Apply(
            s,
            Items("a", "b"),
            (item, _) => item.Id == "b" ? null! : item.Id, // forced null
            logger,
            "TestList");

        // No reset: the null-keyed item takes its positional placeholder and the diff stays
        // incremental (here: "b" is removed, the placeholder row is inserted at index 1).
        Assert.False(stats.Bailout);
        Assert.Equal(new[] { "a", KeyedListDiff.NullKeySentinel(1) }, s.LastKeys);
        Assert.Contains("null key", string.Join('\n', logger.Messages));
    }

    [Fact]
    public void Apply_Churn_Over_25_Percent_Triggers_Bailout_When_Above_Floor()
    {
        // 20 items, replace 6 → churn = 6 inserts + 6 removes = 12.
        // oldCount = 20, 12 * 4 = 48 > 20. 12 ≥ floor (8). Bailout.
        var oldKeys = new string[20];
        var newKeys = new string[20];
        for (int i = 0; i < 20; i++)
        {
            oldKeys[i] = $"k{i}";
            newKeys[i] = i < 6 ? $"new{i}" : $"k{i}";
        }
        var s = Seed(oldKeys);
        var logger = new TestLogger();

        var stats = KeyedListDiff.Apply(s, Items(newKeys), Key, logger, "TestList");

        Assert.True(stats.Bailout);
    }

    [Fact]
    public void Apply_Small_List_With_Heavy_Churn_Does_Not_Bail()
    {
        // 4-item list, 3 of 4 replaced. Percentage-wise that's 75% churn,
        // but the absolute number of churned ops (6) is below the 8-op
        // floor — for a list this small, running the general diff is just
        // as cheap as a Reset and preserves animation on the one survivor.
        var s = Seed("a", "b", "c", "d");
        var stats = KeyedListDiff.Apply(s, Items("a", "x", "y", "z"), Key);

        Assert.False(stats.Bailout);
        AssertKeysMatch(s, "a", "x", "y", "z");
    }

    [Fact]
    public void Apply_Bulk_Replace_Over_Floor_Triggers_Bailout()
    {
        // 100 items, replace 30 → churn = 60. 60 ≥ 8 floor and 60*4 > 100.
        var oldKeys = new string[100];
        var newKeys = new string[100];
        for (int i = 0; i < 100; i++)
        {
            oldKeys[i] = $"k{i}";
            newKeys[i] = i < 30 ? $"new{i}" : $"k{i}";
        }
        var s = Seed(oldKeys);
        var stats = KeyedListDiff.Apply(s, Items(newKeys), Key);

        Assert.True(stats.Bailout);
    }

    [Fact]
    public void Apply_Twenty_Percent_Change_Does_Not_Bail()
    {
        // 100 items, change 10 → 10% churn (10 inserts, 10 removes = 20 total).
        // additions=10, removals=10, churn=20, 20*4 = 80 ≤ 100. No bail.
        var oldKeys = new string[100];
        var newKeys = new string[100];
        for (int i = 0; i < 100; i++)
        {
            oldKeys[i] = $"k{i}";
            newKeys[i] = i < 10 ? $"new{i}" : $"k{i}";
        }
        var s = Seed(oldKeys);
        var stats = KeyedListDiff.Apply(s, Items(newKeys), Key);

        Assert.False(stats.Bailout);
    }

    // ────────────────────────────────────────────────────────────────────
    //  Reorder as one Reset (issue #1919) — ItemsRepeater hosts opt in
    // ────────────────────────────────────────────────────────────────────

    private static ReactorListState SeedRepeater(params string[] keys)
    {
        var s = Seed(keys);
        s.ReorderWithReset = true;
        return s;
    }

    private static string[] Keys(int count, string prefix = "k")
    {
        var keys = new string[count];
        for (int i = 0; i < count; i++) keys[i] = prefix + i;
        return keys;
    }

    [Fact]
    public void ReorderWithReset_Reverse_Raises_One_Reset_And_Keeps_Every_Row()
    {
        var keys = Keys(100);
        var s = SeedRepeater(keys);
        var before = s.Source.ToArray();
        var rec = new Recorder(s);

        var reversed = keys.Reverse().ToArray();
        var stats = KeyedListDiff.Apply(s, Items(reversed), Key);

        var only = Assert.Single(rec.Events);
        Assert.Equal(NotifyCollectionChangedAction.Reset, only.Action);
        Assert.False(stats.Bailout);
        for (int i = 0; i < before.Length; i++)
            Assert.Same(before[i], s.Source[before.Length - 1 - i]);
        AssertKeysMatch(s, reversed);
    }

    [Fact]
    public void ReorderWithReset_Off_Reverse_Keeps_Per_Row_Moves()
    {
        // ListView / GridView / ItemsView leave the flag off: a Reset would drop their selection.
        var keys = Keys(100);
        var s = Seed(keys);
        var rec = new Recorder(s);

        KeyedListDiff.Apply(s, Items(keys.Reverse().ToArray()), Key);

        Assert.Equal(0, rec.Count(NotifyCollectionChangedAction.Reset));
        Assert.True(rec.Count(NotifyCollectionChangedAction.Move) >= 8);
    }

    [Fact]
    public void ReorderWithReset_Small_Reorder_Keeps_Moves()
    {
        // Swapping two neighbours takes one Move, below the floor.
        var keys = Keys(100);
        var s = SeedRepeater(keys);
        var rec = new Recorder(s);
        var next = (string[])keys.Clone();
        (next[10], next[11]) = (next[11], next[10]);

        KeyedListDiff.Apply(s, Items(next), Key);

        Assert.Equal(0, rec.Count(NotifyCollectionChangedAction.Reset));
        Assert.Equal(1, rec.Count(NotifyCollectionChangedAction.Move));
        AssertKeysMatch(s, next);
    }

    [Fact]
    public void ReorderWithReset_Under_Ambient_Animation_Keeps_Moves_For_The_Move_Animations()
    {
        var keys = Keys(100);
        var s = SeedRepeater(keys);
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(
            s, Items(keys.Reverse().ToArray()), Key, ambient: new AmbientAnimation(AnimationKind.Spring));

        Assert.Equal(0, rec.Count(NotifyCollectionChangedAction.Reset));
        Assert.Equal(stats.Moves, rec.Count(NotifyCollectionChangedAction.Move));
        // Every row changes rank in an even-length reverse, so every row gets the move animation.
        Assert.Equal(keys.Length, stats.MovedRows?.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void ReorderWithReset_Matches_The_Per_Move_Path(int seed)
    {
        // Differential: the same diff with and without the flag must end in the same keys, the
        // same surviving row instances at the same places, and the same stats, including the
        // Moves the Reset path predicts without emitting them.
        var random = new global::System.Random(seed);
        for (int round = 0; round < 200; round++)
        {
            int oldCount = random.Next(0, 60);
            var oldKeys = Keys(oldCount);
            var next = oldKeys.Where(_ => random.Next(10) != 0).ToList();
            int added = random.Next(0, 4);
            for (int i = 0; i < added; i++)
                next.Insert(random.Next(next.Count + 1), $"n{round}_{i}");
            switch (random.Next(4))
            {
                case 0: next.Reverse(); break;
                case 1: next = next.OrderBy(_ => random.Next()).ToList(); break;
                case 2 when next.Count > 1:
                    var moved = next[0]; next.RemoveAt(0); next.Add(moved); break;
                default:
                    int from = random.Next(next.Count + 1), to = random.Next(from, next.Count + 1);
                    next.Reverse(from, to - from); break;
            }
            var newKeys = next.ToArray();

            var perMove = Seed(oldKeys);
            var withReset = SeedRepeater(oldKeys);
            var seeded = withReset.ByKey.ToDictionary(p => p.Key, p => p.Value);
            var expected = KeyedListDiff.Apply(perMove, Items(newKeys), Key);
            var actual = KeyedListDiff.Apply(withReset, Items(newKeys), Key);

            Assert.Equal(expected.Bailout, actual.Bailout);
            if (expected.Bailout) continue;
            Assert.Equal(expected.Inserts, actual.Inserts);
            Assert.Equal(expected.Removes, actual.Removes);
            Assert.Equal(expected.Moves, actual.Moves);
            Assert.Equal(expected.Survivors, actual.Survivors);
            AssertKeysMatch(withReset, newKeys);
            for (int i = 0; i < newKeys.Length; i++)
            {
                Assert.Same(withReset.ByKey[newKeys[i]], withReset.Source[i]);
                if (seeded.TryGetValue(newKeys[i], out var row))
                    Assert.Same(row, withReset.Source[i]);
            }
        }
    }

    [Theory]
    [InlineData(20, 7, false)]  // below the 8-move floor
    [InlineData(20, 8, true)]   // at the floor, 8 * 4 > 20
    [InlineData(100, 25, false)] // a quarter of the list exactly
    [InlineData(100, 26, true)]  // over a quarter
    public void ReorderWithReset_Takes_The_Reset_At_The_Floor_And_Ratio(int count, int moves, bool reset)
    {
        // Rotating the first `moves` rows to the end keeps the longer run in place and moves
        // each rotated row once: exactly `moves` Moves.
        var keys = Keys(count);
        var next = keys.Skip(moves).Concat(keys.Take(moves)).ToArray();
        var s = SeedRepeater(keys);
        var rec = new Recorder(s);

        var stats = KeyedListDiff.Apply(s, Items(next), Key);

        Assert.Equal(moves, stats.Moves);
        Assert.Equal(reset ? 1 : 0, rec.Count(NotifyCollectionChangedAction.Reset));
        Assert.Equal(reset ? 0 : moves, rec.Count(NotifyCollectionChangedAction.Move));
        AssertKeysMatch(s, next);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Diff_From_A_Duplicate_Key_State_Rebuilds(bool repeater)
    {
        // A duplicate bailout leaves Source with two rows for "d" and ByKey with the first. The
        // survivor walk's map would keep the last, so the first was never removed: a phantom row.
        var keys = Keys(20).Prepend("d").ToArray();
        keys[10] = "d";
        var s = Seed(keys);
        s.ReorderWithReset = repeater;
        var next = keys.Distinct().Reverse().ToArray();

        var stats = KeyedListDiff.Apply(s, Items(next), Key);

        Assert.True(stats.Bailout);
        AssertKeysMatch(s, next);
    }

    [Fact]
    public void ReorderWithReset_Keeps_Surviving_Row_Instances_Across_Insert_And_Remove()
    {
        var keys = Keys(40);
        var s = SeedRepeater(keys);
        var survivors = keys.Skip(1).ToDictionary(k => k, k => s.ByKey[k]);
        var rec = new Recorder(s);

        // Reverse, drop k0, add one new row: still mostly moves, so it takes the Reset.
        var next = keys.Skip(1).Reverse().Prepend("fresh").ToArray();
        var stats = KeyedListDiff.Apply(s, Items(next), Key);

        Assert.Equal(NotifyCollectionChangedAction.Reset, Assert.Single(rec.Events).Action);
        Assert.Equal(1, stats.Inserts);
        Assert.Equal(1, stats.Removes);
        Assert.False(s.ByKey.ContainsKey("k0"));
        foreach (var (key, row) in survivors)
            Assert.Same(row, s.ByKey[key]);
        AssertKeysMatch(s, next);
    }

    // ────────────────────────────────────────────────────────────────────
    //  LastKeys / ByKey invariants stay in sync after every shape
    // ────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(new[] { "a", "b", "c" }, new[] { "c", "b", "a" })]
    [InlineData(new[] { "x" }, new[] { "x", "y", "z" })]
    [InlineData(new[] { "a", "b", "c", "d", "e" }, new[] { "a", "c", "e" })]
    [InlineData(new string[] { }, new[] { "a", "b" })]
    [InlineData(new[] { "a", "b" }, new string[] { })]
    public void Apply_Maintains_LastKeys_Equals_Source_Equals_ByKey(string[] oldKeys, string[] newKeys)
    {
        var s = Seed(oldKeys);
        KeyedListDiff.Apply(s, Items(newKeys), Key);

        // LastKeys exactly mirrors Source in visible order.
        Assert.Equal(s.Source.Count, s.LastKeys.Count);
        for (int i = 0; i < s.Source.Count; i++)
            Assert.Equal(s.Source[i].Key, s.LastKeys[i]);

        // ByKey count never exceeds Source count.
        Assert.Equal(s.Source.Count, s.ByKey.Count);

        // ReactorRow.Index agrees with position.
        for (int i = 0; i < s.Source.Count; i++)
            Assert.Equal(i, s.Source[i].Index);
    }

    // ────────────────────────────────────────────────────────────────────
    //  Test logger for diagnostic surfacing
    // ────────────────────────────────────────────────────────────────────

    private sealed class TestLogger : ILogger
    {
        public List<string> Messages { get; } = new();
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => new NullScope();
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, global::System.Exception? exception, Func<TState, global::System.Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
        private sealed class NullScope : IDisposable { public void Dispose() { } }
    }
}
