using System.Collections.Specialized;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.Internal;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;
using WinXC = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Spec 042 Phase 1 — end-to-end verification that the
/// <see cref="KeyedListDiff"/> pipeline produces the expected
/// <c>INotifyCollectionChanged</c> stream when a Reactor component re-renders
/// with a new immutable items list. Each fixture pins one shape (insert,
/// remove, move, bulk-replace bailout, ItemsRepeater parity, hand-built
/// <c>FlexColumn</c> regression) so a future refactor can't silently break
/// container-level animation.
///
/// These fixtures sit between the unit-tested algorithm
/// (<c>tests/Reactor.Tests/Internal/KeyedListDiffTests.cs</c>) and the
/// gallery-visible animation (Phase 4 samples) — they exercise the real
/// reconciler, mount real WinUI ListView/GridView/ItemsRepeater controls,
/// and read their attached <see cref="ReactorListState"/> + the resulting
/// CollectionChanged events.
/// </summary>
internal static class KeyedListReconciliationFixtures
{
    private record Item(string Id, string Label);

    // ────────────────────────────────────────────────────────────────────
    //  Helpers
    // ────────────────────────────────────────────────────────────────────

    private sealed class CollectionChangedRecorder
    {
        public List<NotifyCollectionChangedEventArgs> Events { get; } = new();
        public void Subscribe(WinXC.ListViewBase lvb)
        {
            if (lvb.ItemsSource is INotifyCollectionChanged ncc)
                ncc.CollectionChanged += (_, e) => Events.Add(e);
        }
        public void Subscribe(WinXC.ItemsRepeater repeater)
        {
            if (repeater.ItemsSource is INotifyCollectionChanged ncc)
                ncc.CollectionChanged += (_, e) => Events.Add(e);
        }
        public int Count(NotifyCollectionChangedAction action) =>
            Events.Count(e => e.Action == action);
        public int Total => Events.Count;
    }

    // ────────────────────────────────────────────────────────────────────
    //  Mount path — ListView gets an OC<ReactorRow>, not int range
    // ────────────────────────────────────────────────────────────────────

    internal class ListView_MountsOcSource(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var items = new[]
            {
                new Item("a", "Alpha"),
                new Item("b", "Beta"),
                new Item("c", "Gamma"),
            };

            var host = H.CreateHost();
            host.Mount(_ =>
                ListView<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(200));

            await Harness.Render();

            var lv = H.FindControl<WinXC.ListView>(_ => true);
            H.Check("KLR_ListView_Mounted", lv is not null);

            // ItemsSource is the internally-owned OC<ReactorRow>.
            H.Check("KLR_ListView_BoundToReactorRowOc",
                lv?.ItemsSource is global::System.Collections.ObjectModel.ObservableCollection<ReactorRow>);

            // Attached ReactorListState round-trip.
            var state = lv is not null ? Reconciler.GetListState(lv) : null;
            H.Check("KLR_ListView_StateAttached", state is not null);
            H.Check("KLR_ListView_StateKeysMatchInput",
                state is not null
                && state.LastKeys.Count == 3
                && state.LastKeys[0] == "a"
                && state.LastKeys[1] == "b"
                && state.LastKeys[2] == "c");

            // Item rendering: the labels should appear in the visual tree.
            H.Check("KLR_ListView_LabelsRendered",
                H.FindTextContaining("Alpha") is not null
                && H.FindTextContaining("Beta") is not null
                && H.FindTextContaining("Gamma") is not null);
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  Update path — single insert at 0 produces a single Add event
    // ────────────────────────────────────────────────────────────────────

    internal class ListView_InsertAtZero_EmitsSingleAdd(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { new Item("a", "Alpha"), new Item("b", "Beta"), new Item("c", "Gamma") }
                    : new[] { new Item("z", "Zero"), new Item("a", "Alpha"), new Item("b", "Beta"), new Item("c", "Gamma") };

                return VStack(
                    Button("Trigger", () => setPhase(1)),
                    ListView<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(200)
                );
            });

            await Harness.Render();

            var lv = H.FindControl<WinXC.ListView>(_ => true);
            H.Check("KLR_InsertAt0_ListViewExists", lv is not null);
            var rec = new CollectionChangedRecorder();
            if (lv is not null) rec.Subscribe(lv);

            H.ClickButton("Trigger");
            await Harness.Render();

            // Single Add event, no Reset, no Remove.
            H.Check("KLR_InsertAt0_OneAdd", rec.Count(NotifyCollectionChangedAction.Add) == 1);
            H.Check("KLR_InsertAt0_NoReset", rec.Count(NotifyCollectionChangedAction.Reset) == 0);
            H.Check("KLR_InsertAt0_NoRemove", rec.Count(NotifyCollectionChangedAction.Remove) == 0);

            // Final state matches expected.
            var state = lv is not null ? Reconciler.GetListState(lv) : null;
            H.Check("KLR_InsertAt0_FinalKeys",
                state is not null
                && state.LastKeys.Count == 4
                && state.LastKeys[0] == "z"
                && state.LastKeys[3] == "c");

            H.Check("KLR_InsertAt0_NewLabelRendered",
                H.FindTextContaining("Zero") is not null);
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  Update path — single remove from end produces a single Remove event
    // ────────────────────────────────────────────────────────────────────

    internal class ListView_RemoveFromEnd_EmitsSingleRemove(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { new Item("a", "Alpha"), new Item("b", "Beta"), new Item("c", "Gamma") }
                    : new[] { new Item("a", "Alpha"), new Item("b", "Beta") };

                return VStack(
                    Button("Trigger", () => setPhase(1)),
                    ListView<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(200)
                );
            });

            await Harness.Render();

            var lv = H.FindControl<WinXC.ListView>(_ => true);
            var rec = new CollectionChangedRecorder();
            if (lv is not null) rec.Subscribe(lv);

            H.ClickButton("Trigger");
            await Harness.Render();

            H.Check("KLR_RemoveFromEnd_OneRemove", rec.Count(NotifyCollectionChangedAction.Remove) == 1);
            H.Check("KLR_RemoveFromEnd_NoAdd", rec.Count(NotifyCollectionChangedAction.Add) == 0);
            H.Check("KLR_RemoveFromEnd_NoReset", rec.Count(NotifyCollectionChangedAction.Reset) == 0);

            var state = lv is not null ? Reconciler.GetListState(lv) : null;
            H.Check("KLR_RemoveFromEnd_FinalCount",
                state is not null && state.LastKeys.Count == 2);
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  Update path — single move emits one Move event (not insert+remove)
    // ────────────────────────────────────────────────────────────────────

    internal class ListView_MoveOne_EmitsSingleMove(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { new Item("a", "A"), new Item("b", "B"), new Item("c", "C"), new Item("d", "D") }
                    : new[] { new Item("a", "A"), new Item("c", "C"), new Item("b", "B"), new Item("d", "D") };

                return VStack(
                    Button("Trigger", () => setPhase(1)),
                    ListView<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(200)
                );
            });

            await Harness.Render();

            var lv = H.FindControl<WinXC.ListView>(_ => true);
            var rec = new CollectionChangedRecorder();
            if (lv is not null) rec.Subscribe(lv);

            H.ClickButton("Trigger");
            await Harness.Render();

            H.Check("KLR_Move_EmitsAtLeastOneMove",
                rec.Count(NotifyCollectionChangedAction.Move) >= 1);
            H.Check("KLR_Move_NoAddRemove",
                rec.Count(NotifyCollectionChangedAction.Add) == 0
                && rec.Count(NotifyCollectionChangedAction.Remove) == 0);

            var state = lv is not null ? Reconciler.GetListState(lv) : null;
            H.Check("KLR_Move_FinalOrder",
                state is not null
                && state.LastKeys.Count == 4
                && state.LastKeys[0] == "a"
                && state.LastKeys[1] == "c"
                && state.LastKeys[2] == "b"
                && state.LastKeys[3] == "d");
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  Update path — bulk replace bailout. >25% churn over the floor.
    // ────────────────────────────────────────────────────────────────────

    internal class ListView_BulkReplace_TriggersBailout(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            // Build two 20-item lists with 100% churn — completely fresh keys.
            var initial = new Item[20];
            var replaced = new Item[20];
            for (int i = 0; i < 20; i++)
            {
                initial[i] = new Item($"old{i}", $"L{i}");
                replaced[i] = new Item($"new{i}", $"R{i}");
            }

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0 ? initial : replaced;
                return VStack(
                    Button("Replace", () => setPhase(1)),
                    ListView<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(300)
                );
            });

            await Harness.Render();
            var lv = H.FindControl<WinXC.ListView>(_ => true);
            var initialState = lv is not null ? Reconciler.GetListState(lv) : null;
            H.Check("KLR_BulkReplace_InitialState", initialState is not null && initialState.LastKeys.Count == 20);

            H.ClickButton("Replace");
            await Harness.Render();

            // After bailout, Reset replaces Source contents — the state
            // object is reused, but its LastKeys reflect the new items.
            var afterState = lv is not null ? Reconciler.GetListState(lv) : null;
            H.Check("KLR_BulkReplace_AfterStateExists", afterState is not null);
            H.Check("KLR_BulkReplace_AfterCountMatches",
                afterState is not null && afterState.LastKeys.Count == 20);
            H.Check("KLR_BulkReplace_AfterKeysSwapped",
                afterState is not null
                && afterState.LastKeys[0] == "new0"
                && afterState.LastKeys[19] == "new19");
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  No-op render — identical items list does NOT emit any
    //  CollectionChanged events. This is the steady-state cost path.
    // ────────────────────────────────────────────────────────────────────

    internal class ListView_IdenticalRender_NoCollectionChange(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var items = new[]
            {
                new Item("a", "A"),
                new Item("b", "B"),
                new Item("c", "C"),
            };

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (count, setCount) = ctx.UseState(0);
                return VStack(
                    TextBlock($"Count:{count}"),
                    Button("Inc", () => setCount(count + 1)),
                    ListView<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(200)
                );
            });

            await Harness.Render();

            var lv = H.FindControl<WinXC.ListView>(_ => true);
            var rec = new CollectionChangedRecorder();
            if (lv is not null) rec.Subscribe(lv);

            H.ClickButton("Inc");
            await Harness.Render();
            H.ClickButton("Inc");
            await Harness.Render();

            H.Check("KLR_Identical_NoCollectionChange", rec.Total == 0);
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  GridView parity — same diff shape on insert.
    // ────────────────────────────────────────────────────────────────────

    internal class GridView_InsertAtEnd_EmitsSingleAdd(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { new Item("a", "A"), new Item("b", "B") }
                    : new[] { new Item("a", "A"), new Item("b", "B"), new Item("c", "C") };
                return VStack(
                    Button("Add", () => setPhase(1)),
                    GridView<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(200)
                );
            });

            await Harness.Render();

            var gv = H.FindControl<WinXC.GridView>(_ => true);
            H.Check("KLR_GridView_Mounted", gv is not null);
            H.Check("KLR_GridView_BoundToReactorRowOc",
                gv?.ItemsSource is global::System.Collections.ObjectModel.ObservableCollection<ReactorRow>);

            var rec = new CollectionChangedRecorder();
            if (gv is not null) rec.Subscribe(gv);

            H.ClickButton("Add");
            await Harness.Render();

            H.Check("KLR_GridView_OneAdd", rec.Count(NotifyCollectionChangedAction.Add) == 1);
            H.Check("KLR_GridView_NoOtherOps",
                rec.Count(NotifyCollectionChangedAction.Remove) == 0
                && rec.Count(NotifyCollectionChangedAction.Reset) == 0);
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  LazyVStack — same diff shape on insert at 0, plus the
    //  ElementFactory._mountedElements stays reorder-stable. The previous
    //  int-keyed dictionary lost every realized item's tracking entry
    //  when the index shifted by one.
    // ────────────────────────────────────────────────────────────────────

    internal class LazyVStack_InsertAtZero_EmitsSingleAdd(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { new Item("a", "A"), new Item("b", "B"), new Item("c", "C") }
                    : new[] { new Item("z", "Z"), new Item("a", "A"), new Item("b", "B"), new Item("c", "C") };
                return VStack(
                    Button("Prepend", () => setPhase(1)),
                    LazyVStack<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(300)
                );
            });

            await Harness.Render();

            var rep = H.FindControl<WinXC.ItemsRepeater>(_ => true);
            H.Check("KLR_LazyVStack_RepeaterMounted", rep is not null);
            H.Check("KLR_LazyVStack_BoundToReactorRowOc",
                rep?.ItemsSource is global::System.Collections.ObjectModel.ObservableCollection<ReactorRow>);

            var rec = new CollectionChangedRecorder();
            if (rep is not null) rec.Subscribe(rep);

            H.ClickButton("Prepend");
            await Harness.Render();

            H.Check("KLR_LazyVStack_OneAdd", rec.Count(NotifyCollectionChangedAction.Add) == 1);
            H.Check("KLR_LazyVStack_NoOtherOps",
                rec.Count(NotifyCollectionChangedAction.Remove) == 0
                && rec.Count(NotifyCollectionChangedAction.Reset) == 0);

            // Final state is reorder-stable: key "z" → index 0, "c" → 3.
            var state = rep is not null ? Reconciler.GetListState(rep) : null;
            H.Check("KLR_LazyVStack_FinalOrder",
                state is not null
                && state.LastKeys.Count == 4
                && state.LastKeys[0] == "z"
                && state.LastKeys[1] == "a"
                && state.LastKeys[2] == "b"
                && state.LastKeys[3] == "c");

            // The new "Z" label should be in the visual tree.
            H.Check("KLR_LazyVStack_NewLabelRendered",
                H.FindTextContaining("Z") is not null);
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  Hand-built FlexColumn(items.Select(... .WithKey(item.Id))) — the
    //  spec criterion #3 regression gate. Phase 1 must not touch this path.
    // ────────────────────────────────────────────────────────────────────

    internal class FlexColumn_KeyedChildren_SurvivorIdentityPreserved(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            // Track WinUI Border instances by their RuntimeHelpers hash code
            // before/after re-render. Survivors must keep the same hash.
            var beforeHashes = new Dictionary<string, int>();
            var afterHashes = new Dictionary<string, int>();

            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { "a", "b", "c" }
                    : new[] { "z", "a", "b", "c" }; // prepend "z"
                return VStack(
                    Button("Prepend", () => setPhase(1)),
                    FlexColumn(items.Select(item =>
                        Border(TextBlock(item).AutomationId($"row_{item}"))
                            .WithKey(item)).Cast<Element>().ToArray())
                );
            });

            await Harness.Render();
            // Capture each border by its child TextBlock's automation id.
            foreach (var key in new[] { "a", "b", "c" })
            {
                var tb = H.FindControl<TextBlock>(t =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t) == $"row_{key}");
                if (tb?.Parent is Border b)
                    beforeHashes[key] = global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(b);
            }
            H.Check("KLR_FlexColumn_InitialCaptures3", beforeHashes.Count == 3);

            H.ClickButton("Prepend");
            await Harness.Render();

            foreach (var key in new[] { "a", "b", "c" })
            {
                var tb = H.FindControl<TextBlock>(t =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t) == $"row_{key}");
                if (tb?.Parent is Border b)
                    afterHashes[key] = global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(b);
            }

            H.Check("KLR_FlexColumn_SurvivorsKeepIdentity_a",
                beforeHashes.TryGetValue("a", out var a1) && afterHashes.TryGetValue("a", out var a2) && a1 == a2);
            H.Check("KLR_FlexColumn_SurvivorsKeepIdentity_b",
                beforeHashes.TryGetValue("b", out var b1) && afterHashes.TryGetValue("b", out var b2) && b1 == b2);
            H.Check("KLR_FlexColumn_SurvivorsKeepIdentity_c",
                beforeHashes.TryGetValue("c", out var c1) && afterHashes.TryGetValue("c", out var c2) && c1 == c2);

            // The new "z" row exists.
            H.Check("KLR_FlexColumn_NewKeyMounted",
                H.FindControl<TextBlock>(t =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t) == "row_z") is not null);
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  Empty → non-empty and non-empty → empty
    // ────────────────────────────────────────────────────────────────────

    internal class ListView_EmptyToNonEmpty_OnlyAdds(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? global::System.Array.Empty<Item>()
                    : new[] { new Item("a", "A"), new Item("b", "B") };
                return VStack(
                    Button("Fill", () => setPhase(1)),
                    ListView<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(200)
                );
            });

            await Harness.Render();
            var lv = H.FindControl<WinXC.ListView>(_ => true);
            var rec = new CollectionChangedRecorder();
            if (lv is not null) rec.Subscribe(lv);

            H.ClickButton("Fill");
            await Harness.Render();

            H.Check("KLR_EmptyToNonEmpty_TwoAdds", rec.Count(NotifyCollectionChangedAction.Add) == 2);
            H.Check("KLR_EmptyToNonEmpty_NoReset", rec.Count(NotifyCollectionChangedAction.Reset) == 0);
        }
    }

    internal class ListView_NonEmptyToEmpty_OnlyRemoves(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { new Item("a", "A"), new Item("b", "B"), new Item("c", "C") }
                    : global::System.Array.Empty<Item>();
                return VStack(
                    Button("Clear", () => setPhase(1)),
                    ListView<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(200)
                );
            });

            await Harness.Render();
            var lv = H.FindControl<WinXC.ListView>(_ => true);
            var rec = new CollectionChangedRecorder();
            if (lv is not null) rec.Subscribe(lv);

            H.ClickButton("Clear");
            await Harness.Render();

            H.Check("KLR_NonEmptyToEmpty_ThreeRemoves", rec.Count(NotifyCollectionChangedAction.Remove) == 3);
            H.Check("KLR_NonEmptyToEmpty_NoReset", rec.Count(NotifyCollectionChangedAction.Reset) == 0);

            var state = lv is not null ? Reconciler.GetListState(lv) : null;
            H.Check("KLR_NonEmptyToEmpty_StateCleared",
                state is not null && state.LastKeys.Count == 0);
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  LazyVStack (ItemsRepeater) — full op-shape coverage. The Phase 1
    //  `ElementFactory<T>._mountedElements` rekey only paid for itself
    //  if remove / move / reverse also stayed incremental. Pin all three.
    // ────────────────────────────────────────────────────────────────────

    internal class LazyVStack_RemoveFromMiddle_EmitsSingleRemove(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { new Item("a", "A"), new Item("b", "B"), new Item("c", "C"), new Item("d", "D") }
                    : new[] { new Item("a", "A"), new Item("c", "C"), new Item("d", "D") };
                return VStack(
                    Button("RemoveB", () => setPhase(1)),
                    LazyVStack<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(300)
                );
            });

            await Harness.Render();

            var rep = H.FindControl<WinXC.ItemsRepeater>(_ => true);
            var rec = new CollectionChangedRecorder();
            if (rep is not null) rec.Subscribe(rep);

            H.ClickButton("RemoveB");
            await Harness.Render();

            H.Check("KLR_LazyVStack_RemoveMiddle_OneRemove",
                rec.Count(NotifyCollectionChangedAction.Remove) == 1);
            H.Check("KLR_LazyVStack_RemoveMiddle_NoOtherOps",
                rec.Count(NotifyCollectionChangedAction.Add) == 0
                && rec.Count(NotifyCollectionChangedAction.Reset) == 0);

            var state = rep is not null ? Reconciler.GetListState(rep) : null;
            H.Check("KLR_LazyVStack_RemoveMiddle_FinalOrder",
                state is not null
                && state.LastKeys.Count == 3
                && state.LastKeys[0] == "a"
                && state.LastKeys[1] == "c"
                && state.LastKeys[2] == "d");
        }
    }

    internal class LazyVStack_MoveOne_EmitsSingleMove(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { new Item("a", "A"), new Item("b", "B"), new Item("c", "C"), new Item("d", "D") }
                    : new[] { new Item("a", "A"), new Item("c", "C"), new Item("b", "B"), new Item("d", "D") };
                return VStack(
                    Button("Swap", () => setPhase(1)),
                    LazyVStack<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(300)
                );
            });

            await Harness.Render();

            var rep = H.FindControl<WinXC.ItemsRepeater>(_ => true);
            var rec = new CollectionChangedRecorder();
            if (rep is not null) rec.Subscribe(rep);

            H.ClickButton("Swap");
            await Harness.Render();

            H.Check("KLR_LazyVStack_Move_EmitsAtLeastOneMove",
                rec.Count(NotifyCollectionChangedAction.Move) >= 1);
            H.Check("KLR_LazyVStack_Move_NoAddRemove",
                rec.Count(NotifyCollectionChangedAction.Add) == 0
                && rec.Count(NotifyCollectionChangedAction.Remove) == 0);

            var state = rep is not null ? Reconciler.GetListState(rep) : null;
            H.Check("KLR_LazyVStack_Move_FinalOrder",
                state is not null
                && state.LastKeys.Count == 4
                && state.LastKeys[0] == "a"
                && state.LastKeys[1] == "c"
                && state.LastKeys[2] == "b"
                && state.LastKeys[3] == "d");
        }
    }

    // Survivors keep their realized element across an insert. The
    // ElementFactory<T>._mountedElements dictionary is keyed by
    // ReactorRow.Key after Phase 1, so a prepend at index 0 must NOT
    // invalidate the entry for "a"/"b"/"c". A reorder-stable factory
    // is the whole point of the rekey — pin it.
    internal class LazyVStack_InsertAtZero_RealizedElementsKeepIdentity(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { new Item("a", "A"), new Item("b", "B"), new Item("c", "C") }
                    : new[] { new Item("z", "Z"), new Item("a", "A"), new Item("b", "B"), new Item("c", "C") };
                return VStack(
                    Button("Prepend", () => setPhase(1)),
                    LazyVStack<Item>(items, i => i.Id, (i, _) =>
                        TextBlock(i.Label).AutomationId($"lv_{i.Id}")).Height(300)
                );
            });

            await Harness.Render();

            // Capture each TextBlock's hash before the prepend. After the
            // prepend, the survivors should still hand back the exact
            // same TextBlock instances.
            int? Hash(string key) =>
                H.FindControl<TextBlock>(t =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t) == $"lv_{key}") is { } tb
                    ? global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(tb)
                    : null;

            var beforeA = Hash("a");
            var beforeB = Hash("b");
            var beforeC = Hash("c");
            H.Check("KLR_LazyVStack_BeforePrepend_AllRealized",
                beforeA is not null && beforeB is not null && beforeC is not null);

            H.ClickButton("Prepend");
            await Harness.Render();

            var afterA = Hash("a");
            var afterB = Hash("b");
            var afterC = Hash("c");

            H.Check("KLR_LazyVStack_SurvivorIdentity_a", beforeA == afterA);
            H.Check("KLR_LazyVStack_SurvivorIdentity_b", beforeB == afterB);
            H.Check("KLR_LazyVStack_SurvivorIdentity_c", beforeC == afterC);
        }
    }

    // Issue #1919 — reversing a keyed ItemsRepeater list applies as one Reset that keeps the rows,
    // instead of one Move per row.
    internal class LazyVStack_Reverse_OneResetKeepsRows(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var forward = Enumerable.Range(0, 20).Select(i => new Item($"r{i}", $"Row {i}")).ToArray();
            var reversed = forward.Reverse().ToArray();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (flipped, setFlipped) = ctx.UseState(false);
                return VStack(
                    Button("Reverse", () => setFlipped(true)),
                    LazyVStack<Item>(flipped ? reversed : forward, i => i.Id, (i, _) =>
                        TextBlock(i.Label).Height(20)).Height(600));
            });
            await Harness.Render();

            var rep = H.FindControl<WinXC.ItemsRepeater>(_ => true);
            H.Check("KLR_LazyVStack_Reverse_AllRealized",
                rep is not null && Enumerable.Range(0, 20).All(i => rep.TryGetElement(i) is TextBlock));
            if (rep is null) return;
            var state = Reconciler.GetListState(rep);
            var rowsBefore = state?.Source.ToArray();
            var rec = new CollectionChangedRecorder();
            rec.Subscribe(rep);

            H.ClickButton("Reverse");
            await Harness.Render();

            H.Check("KLR_LazyVStack_Reverse_OneReset",
                rec.Count(NotifyCollectionChangedAction.Reset) == 1 && rec.Total == 1);
            H.Check("KLR_LazyVStack_Reverse_RowsKept",
                state is not null && rowsBefore is not null
                && Enumerable.Range(0, 20).All(i => ReferenceEquals(state.Source[i], rowsBefore[19 - i])));
            H.Check("KLR_LazyVStack_Reverse_RowsInNewOrder",
                Enumerable.Range(0, 20).All(i => rep.TryGetElement(i) is TextBlock { Text: var text } && text == reversed[i].Label));
            double Top(int i) => rep.TryGetElement(i)!.TransformToVisual(rep).TransformPoint(default).Y;
            H.Check("KLR_LazyVStack_Reverse_LaidOutInOrder",
                Enumerable.Range(1, 19).All(i => Top(i) > Top(i - 1)));
        }
    }

    // The ListView keeps one Move per row: a Reset would drop its selection and scroll anchoring.
    internal class ListView_Reverse_KeepsMoves(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var forward = Enumerable.Range(0, 20).Select(i => new Item($"r{i}", $"Row {i}")).ToArray();
            var reversed = forward.Reverse().ToArray();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (flipped, setFlipped) = ctx.UseState(false);
                return VStack(
                    Button("Reverse", () => setFlipped(true)),
                    ListView<Item>(flipped ? reversed : forward, i => i.Id, (i, _) => TextBlock(i.Label)).Height(300));
            });
            await Harness.Render();

            var lv = H.FindControl<WinXC.ListView>(_ => true);
            var rec = new CollectionChangedRecorder();
            if (lv is not null) rec.Subscribe(lv);

            H.ClickButton("Reverse");
            await Harness.Render();

            H.Check("KLR_ListView_Reverse_NoReset",
                rec.Count(NotifyCollectionChangedAction.Reset) == 0 && rec.Count(NotifyCollectionChangedAction.Move) >= 8);
            var state = lv is not null ? Reconciler.GetListState(lv) : null;
            H.Check("KLR_ListView_Reverse_FinalOrder",
                state is not null && state.LastKeys.SequenceEqual(reversed.Select(i => i.Id)));
        }
    }

    // ItemsRepeater<T> binds through the erased keyed binder, which opts a bare ItemsRepeater in.
    internal class ItemsRepeaterT_Reverse_OneReset(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var forward = Enumerable.Range(0, 20).Select(i => new Item($"r{i}", $"Row {i}")).ToArray();
            var reversed = forward.Reverse().ToArray();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (flipped, setFlipped) = ctx.UseState(false);
                return VStack(
                    Button("Reverse", () => setFlipped(true)),
                    ItemsRepeater<Item>(flipped ? reversed : forward, i => i.Id, (i, _) =>
                        TextBlock(i.Label).Height(20)).Height(600));
            });
            await Harness.Render();

            var rep = H.FindControl<WinXC.ItemsRepeater>(_ => true);
            H.Check("KLR_ItemsRepeaterT_Reverse_AllRealized",
                rep is not null && Enumerable.Range(0, 20).All(i => rep.TryGetElement(i) is TextBlock));
            if (rep is null) return;
            var rec = new CollectionChangedRecorder();
            rec.Subscribe(rep);

            H.ClickButton("Reverse");
            await Harness.Render();

            H.Check("KLR_ItemsRepeaterT_Reverse_OneReset",
                rec.Count(NotifyCollectionChangedAction.Reset) == 1 && rec.Total == 1);
            H.Check("KLR_ItemsRepeaterT_Reverse_RowsInNewOrder",
                Enumerable.Range(0, 20).All(i => rep.TryGetElement(i) is TextBlock { Text: var text } && text == reversed[i].Label));
        }
    }

    // ItemsView keeps one Move per row: a Reset would clear its selection model.
    internal class ItemsView_Reverse_KeepsMoves(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var forward = Enumerable.Range(0, 20).Select(i => new Item($"r{i}", $"Row {i}")).ToArray();
            var reversed = forward.Reverse().ToArray();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (flipped, setFlipped) = ctx.UseState(false);
                return VStack(
                    Button("Reverse", () => setFlipped(true)),
                    ItemsView(flipped ? reversed : forward, i => i.Id, (i, _) => ItemContainer(TextBlock(i.Label))).Height(300));
            });
            await Harness.Render();

            var iv = H.FindControl<WinXC.ItemsView>(_ => true);
            var rec = new CollectionChangedRecorder();
            if (iv?.ItemsSource is INotifyCollectionChanged ncc)
                ncc.CollectionChanged += (_, e) => rec.Events.Add(e);

            H.ClickButton("Reverse");
            await Harness.Render();

            H.Check("KLR_ItemsView_Reverse_NoReset",
                rec.Count(NotifyCollectionChangedAction.Reset) == 0 && rec.Count(NotifyCollectionChangedAction.Move) >= 8,
                $"resets {rec.Count(NotifyCollectionChangedAction.Reset)}, moves {rec.Count(NotifyCollectionChangedAction.Move)}");
            var state = iv is not null ? Reconciler.GetListState(iv) : null;
            H.Check("KLR_ItemsView_Reverse_FinalOrder",
                state is not null && state.LastKeys.SequenceEqual(reversed.Select(i => i.Id)));
        }
    }

    // Issue #1949 — moving one row across a keyed list is one Move, not one per row it passes.
    // On the repeater the old walk's 11 Moves crossed the Reset threshold; one Move stays a Move.
    internal abstract class MoveFirstRowToEndFixture(Harness h) : SelfTestFixtureBase(h)
    {
        protected abstract string Name { get; }
        protected abstract Element List(string[] rows);
        protected abstract Microsoft.UI.Xaml.FrameworkElement? FindHost();

        public override async Task RunAsync()
        {
            var forward = Enumerable.Range(0, 12).Select(i => $"Row {i}").ToArray();
            var moved = forward.Skip(1).Append(forward[0]).ToArray();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (done, setDone) = ctx.UseState(false);
                return VStack(Button("MoveFirst", () => setDone(true)), List(done ? moved : forward));
            });
            await Harness.Render();

            var list = FindHost();
            var rec = new CollectionChangedRecorder();
            if (list is WinXC.ListViewBase lvb) rec.Subscribe(lvb);
            else if (list is WinXC.ItemsRepeater rep) rec.Subscribe(rep);

            H.ClickButton("MoveFirst");
            await Harness.Render();

            H.Check($"KLR_{Name}_MoveFirstToEnd_OneMove",
                rec.Total == 1 && rec.Count(NotifyCollectionChangedAction.Move) == 1,
                $"events {rec.Total}, moves {rec.Count(NotifyCollectionChangedAction.Move)}, resets {rec.Count(NotifyCollectionChangedAction.Reset)}");
            var state = list is not null ? Reconciler.GetListState(list) : null;
            H.Check($"KLR_{Name}_MoveFirstToEnd_FinalOrder",
                state is not null && state.LastKeys.SequenceEqual(moved));

            // The realized rows are laid out in the new order, read from the TextBlocks themselves
            // rather than by repeater index (microsoft/microsoft-ui-xaml#12659).
            var tops = moved
                .Select(row => H.FindControl<TextBlock>(t => t.Text == row))
                .Select(t => t is null || list is null ? double.NaN : t.TransformToVisual(list).TransformPoint(default).Y)
                .ToArray();
            H.Check($"KLR_{Name}_MoveFirstToEnd_LaidOutInOrder",
                tops.All(double.IsFinite) && Enumerable.Range(1, tops.Length - 1).All(i => tops[i] > tops[i - 1]),
                string.Join(", ", tops));
        }
    }

    internal sealed class ListView_MoveFirstToEnd_OneMove(Harness h) : MoveFirstRowToEndFixture(h)
    {
        protected override string Name => "ListView";
        protected override Element List(string[] rows) =>
            ListView<string>(rows, r => r, (r, _) => TextBlock(r).Height(20)).Height(700);
        protected override Microsoft.UI.Xaml.FrameworkElement? FindHost() => H.FindControl<WinXC.ListView>(_ => true);
    }

    internal sealed class LazyVStack_MoveFirstToEnd_OneMove(Harness h) : MoveFirstRowToEndFixture(h)
    {
        protected override string Name => "LazyVStack";
        protected override Element List(string[] rows) =>
            LazyVStack<string>(rows, r => r, (r, _) => TextBlock(r).Height(20)).Height(400);
        protected override Microsoft.UI.Xaml.FrameworkElement? FindHost() => H.FindControl<WinXC.ItemsRepeater>(_ => true);
    }

    // Issue #1955 — a ListView / GridView clears its whole selection on any CollectionChanged
    // Move, so the keyed path puts the selection back on its rows, and reports the selected row's
    // new index through SelectedIndexChanged.
    internal abstract class ReorderKeepsSelectionFixture(Harness h) : SelfTestFixtureBase(h)
    {
        protected abstract string Name { get; }
        protected abstract Element List(string[] rows, Action<int> onSelectionChanged);
        protected abstract Microsoft.UI.Xaml.FrameworkElement? FindHost();
        protected abstract void Select(Microsoft.UI.Xaml.FrameworkElement host, int index);
        protected abstract object? SelectedItem(Microsoft.UI.Xaml.FrameworkElement host);
        protected abstract object? ItemsSource(Microsoft.UI.Xaml.FrameworkElement host);
        /// <summary>The callbacks the phases after the first selection raise, in order.</summary>
        protected abstract string ExpectedCallbacks { get; }

        public override async Task RunAsync()
        {
            var forward = Enumerable.Range(0, 12).Select(i => $"Row {i}").ToArray();
            // Each phase leaves "Row 3" selected at a new index: another row moves past it, a row
            // above it is removed (no move), it moves itself, and a filter rebuilds the list
            // (the churn bailout's Reset).
            var firstToEnd = forward.Skip(1).Append(forward[0]).ToArray();
            var removeAbove = firstToEnd.Where(r => r != "Row 1").ToArray();
            var selectedToFront = removeAbove.Where(r => r == "Row 3").Concat(removeAbove.Where(r => r != "Row 3")).ToArray();
            var filtered = new[] { "Row 2", "Row 3", "Row 5" };
            var phases = new[]
            {
                (Rows: forward, Name: "Mounted", Index: 3),
                (Rows: firstToEnd, Name: "OtherRowMoved", Index: 2),
                (Rows: removeAbove, Name: "RowAboveRemoved", Index: 1),
                (Rows: selectedToFront, Name: "SelectedRowMoved", Index: 0),
                (Rows: filtered, Name: "Filtered", Index: 1),
            };
            var callbacks = new List<int>();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                return VStack(Button("Next", () => setPhase(phase + 1)), List(phases[phase].Rows, callbacks.Add));
            });
            await Harness.Render();

            var list = FindHost();
            if (list is null) { H.Check($"KLR_{Name}_KeepsSelection_Mounted", false); return; }
            Select(list, 3);
            await Harness.Render();
            H.Check($"KLR_{Name}_KeepsSelection_SelectedBefore", Key(list) == "Row 3", Key(list) ?? "null");
            var highlightedBefore = string.Join(", ", Highlighted(list));
            H.Check($"KLR_{Name}_KeepsSelection_HighlightedBefore", highlightedBefore == "Row 3", highlightedBefore);
            callbacks.Clear();
            var rec = new CollectionChangedRecorder();
            if (ItemsSource(list) is INotifyCollectionChanged ncc)
                ncc.CollectionChanged += (_, e) => rec.Events.Add(e);

            for (int p = 1; p < phases.Length; p++)
            {
                rec.Events.Clear();
                H.ClickButton("Next");
                await Harness.Render();
                H.Check($"KLR_{Name}_KeepsSelection_{phases[p].Name}",
                    Key(list) == "Row 3" && Index(list) == phases[p].Index,
                    $"{Key(list) ?? "null"} at {Index(list)}, events {string.Join(" ", rec.Events.Select(e => e.Action))}");
                // Every phase: the last one's Reset rebuilds the containers and would repair a
                // highlight the moves left on the wrong row.
                var highlighted = string.Join(", ", Highlighted(list));
                H.Check($"KLR_{Name}_KeepsSelection_{phases[p].Name}_Highlighted", highlighted == "Row 3", highlighted);
            }
            H.Check($"KLR_{Name}_KeepsSelection_FilterWasReset", rec.Count(NotifyCollectionChangedAction.Reset) == 1);
            H.Check($"KLR_{Name}_KeepsSelection_Callbacks",
                string.Join(", ", callbacks) == ExpectedCallbacks, string.Join(", ", callbacks));
        }

        // The rows whose realized container shows as selected, read from the containers' own text.
        internal static IEnumerable<string> Highlighted(Microsoft.UI.Xaml.DependencyObject root)
        {
            int n = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
                bool selected = child switch
                {
                    Microsoft.UI.Xaml.Controls.Primitives.SelectorItem item => item.IsSelected,
                    _ => false,
                };
                if (selected)
                {
                    if (FirstText(child) is { } text) yield return text;
                    continue;
                }
                foreach (var text in Highlighted(child)) yield return text;
            }
        }

        private static string? FirstText(Microsoft.UI.Xaml.DependencyObject root)
        {
            if (root is TextBlock { Text: var text }) return text;
            int n = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
                if (FirstText(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i)) is { } found) return found;
            return null;
        }

        private string? Key(Microsoft.UI.Xaml.FrameworkElement list) => (SelectedItem(list) as ReactorRow)?.Key;

        private static int Index(Microsoft.UI.Xaml.FrameworkElement list) => list switch
        {
            WinXC.ListViewBase lvb => lvb.SelectedIndex,
            _ => -2,
        };
    }

    internal sealed class ListView_Reorder_KeepsSelection(Harness h) : ReorderKeepsSelectionFixture(h)
    {
        protected override string Name => "ListView";
        protected override Element List(string[] rows, Action<int> onSelectionChanged) =>
            ListView<string>(rows, r => r, (r, _) => TextBlock(r).Height(20)).SelectedIndexChanged(onSelectionChanged).Height(700);
        protected override Microsoft.UI.Xaml.FrameworkElement? FindHost() => H.FindControl<WinXC.ListView>(_ => true);
        protected override void Select(Microsoft.UI.Xaml.FrameworkElement host, int index) => ((WinXC.ListView)host).SelectedIndex = index;
        protected override object? SelectedItem(Microsoft.UI.Xaml.FrameworkElement host) => ((WinXC.ListView)host).SelectedItem;
        protected override object? ItemsSource(Microsoft.UI.Xaml.FrameworkElement host) => ((WinXC.ListView)host).ItemsSource;
        protected override string ExpectedCallbacks => "2, 1, 0, 1";
    }

    internal sealed class GridView_Reorder_KeepsSelection(Harness h) : ReorderKeepsSelectionFixture(h)
    {
        protected override string Name => "GridView";
        protected override Element List(string[] rows, Action<int> onSelectionChanged) =>
            GridView<string>(rows, r => r, (r, _) => TextBlock(r).Width(80).Height(20)).SelectedIndexChanged(onSelectionChanged).Height(700);
        protected override Microsoft.UI.Xaml.FrameworkElement? FindHost() => H.FindControl<WinXC.GridView>(_ => true);
        protected override void Select(Microsoft.UI.Xaml.FrameworkElement host, int index) => ((WinXC.GridView)host).SelectedIndex = index;
        protected override object? SelectedItem(Microsoft.UI.Xaml.FrameworkElement host) => ((WinXC.GridView)host).SelectedItem;
        protected override object? ItemsSource(Microsoft.UI.Xaml.FrameworkElement host) => ((WinXC.GridView)host).ItemsSource;
        protected override string ExpectedCallbacks => "2, 1, 0, 1";
    }

    // Issue #1955 — a controlled SelectedIndex is an index and still wins. An app that follows
    // SelectedIndexChanged gets its row back at the new index; one that keeps its index gets the
    // row now at that index.
    internal abstract class ControlledReorderFixture(Harness h) : SelfTestFixtureBase(h)
    {
        protected abstract string Name { get; }
        protected abstract bool Follow { get; }
        protected abstract string ExpectedRow { get; }

        public override async Task RunAsync()
        {
            var forward = Enumerable.Range(0, 12).Select(i => $"Row {i}").ToArray();
            var moved = forward.Skip(1).Append(forward[0]).ToArray();
            int appIndex = -1;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (done, setDone) = ctx.UseState(false);
                var (selected, setSelected) = ctx.UseState(3);
                appIndex = selected;
                var list = ListView<string>(done ? moved : forward, r => r, (r, _) => TextBlock(r).Height(20))
                    with { SelectedIndex = selected };
                return VStack(
                    Button("MoveFirst", () => setDone(true)),
                    (Follow ? list.SelectedIndexChanged(setSelected) : list).Height(700));
            });
            await Harness.Render();

            var lv = H.FindControl<WinXC.ListView>(_ => true);
            if (lv is null) { H.Check($"KLR_{Name}_Mounted", false); return; }
            H.Check($"KLR_{Name}_SelectedBefore", (lv.SelectedItem as ReactorRow)?.Key == "Row 3");

            H.ClickButton("MoveFirst");
            await Harness.Render();
            await Harness.Render();

            var key = (lv.SelectedItem as ReactorRow)?.Key;
            H.Check($"KLR_{Name}_Selected", key == ExpectedRow, $"{key ?? "null"} at {lv.SelectedIndex}, app index {appIndex}");
            H.Check($"KLR_{Name}_AppAgrees", appIndex == lv.SelectedIndex, $"app {appIndex}, control {lv.SelectedIndex}");
            var highlighted = string.Join(", ", ReorderKeepsSelectionFixture.Highlighted(lv));
            H.Check($"KLR_{Name}_Highlighted", highlighted == ExpectedRow, highlighted);
        }
    }

    internal sealed class ListView_ControlledReorder_FollowsRow(Harness h) : ControlledReorderFixture(h)
    {
        protected override string Name => "ListView_ControlledFollow";
        protected override bool Follow => true;
        protected override string ExpectedRow => "Row 3";
    }

    internal sealed class ListView_ControlledReorder_KeepsIndex(Harness h) : ControlledReorderFixture(h)
    {
        protected override string Name => "ListView_ControlledFixed";
        protected override bool Follow => false;
        protected override string ExpectedRow => "Row 4";
    }

    // Issue #1955 — the selected row's new index is not reported over a row the app picks in the
    // same update, but it is when the app's index only caught up with the user's selection (a click
    // handler that stores the index and moves the row).
    internal abstract class ControlledSelectAndReorderFixture(Harness h) : SelfTestFixtureBase(h)
    {
        protected abstract string Name { get; }
        protected abstract Element List(string[] rows, int selected, Action<int> onSelectedIndex);
        protected abstract WinXC.ListViewBase? FindHost();

        public override async Task RunAsync()
        {
            var forward = Enumerable.Range(0, 12).Select(i => $"Row {i}").ToArray();
            int appIndex = -1;
            bool bumpOnSelect = false;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (rows, setRows) = ctx.UseState(forward);
                var (selected, setSelected) = ctx.UseState(3);
                appIndex = selected;
                return VStack(
                    Button("MoveAndPickFirst", () =>
                    {
                        setRows(rows.Skip(1).Append(rows[0]).ToArray());
                        setSelected(0);
                    }),
                    List(rows, selected, i =>
                    {
                        setSelected(i);
                        if (!bumpOnSelect) return;
                        bumpOnSelect = false;
                        setRows(rows.Where((_, at) => at == i).Concat(rows.Where((_, at) => at != i)).ToArray());
                    }));
            });
            await Harness.Render();

            var list = FindHost();
            if (list is null) { H.Check($"KLR_{Name}_SelectAndReorder_Mounted", false); return; }
            string State() => $"{(list.SelectedItem as ReactorRow)?.Key ?? "null"} at {list.SelectedIndex}, app {appIndex}";
            H.Check($"KLR_{Name}_SelectAndReorder_SelectedBefore", State() == "Row 3 at 3, app 3", State());

            // Row 0 moves to the end while the app picks index 0, now Row 1.
            H.ClickButton("MoveAndPickFirst");
            await Harness.Render();
            await Harness.Render();
            H.Check($"KLR_{Name}_SelectAndReorder_AppChoiceWins", State() == "Row 1 at 0, app 0", State());

            // The user selects Row 6 (index 5) and the handler moves it to the front.
            bumpOnSelect = true;
            list.SelectedIndex = 5;
            await Harness.Render();
            await Harness.Render();
            H.Check($"KLR_{Name}_SelectAndReorder_BumpedRowStaysSelected", State() == "Row 6 at 0, app 0", State());
        }
    }

    internal sealed class ListView_ControlledSelectAndReorder(Harness h) : ControlledSelectAndReorderFixture(h)
    {
        protected override string Name => "ListView";
        protected override Element List(string[] rows, int selected, Action<int> onSelectedIndex) =>
            (ListView<string>(rows, r => r, (r, _) => TextBlock(r).Height(20)) with { SelectedIndex = selected })
                .SelectedIndexChanged(onSelectedIndex).Height(700);
        protected override WinXC.ListViewBase? FindHost() => H.FindControl<WinXC.ListView>(_ => true);
    }

    internal sealed class GridView_ControlledSelectAndReorder(Harness h) : ControlledSelectAndReorderFixture(h)
    {
        protected override string Name => "GridView";
        protected override Element List(string[] rows, int selected, Action<int> onSelectedIndex) =>
            (GridView<string>(rows, r => r, (r, _) => TextBlock(r).Width(80).Height(20)) with { SelectedIndex = selected })
                .SelectedIndexChanged(onSelectedIndex).Height(700);
        protected override WinXC.ListViewBase? FindHost() => H.FindControl<WinXC.GridView>(_ => true);
    }

    // Issue #1955 — every selected row of a multi-select ListView stays selected across a
    // reorder, the moved one included, and the snapshot callback isn't raised. A selected row
    // that then leaves the list is reported once.
    internal class ListView_MultipleReorder_KeepsSelection(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var forward = Enumerable.Range(0, 12).Select(i => $"Row {i}").ToArray();
            var moved = forward.Skip(1).Append(forward[0]).ToArray();
            var withoutRow3 = moved.Where(r => r != "Row 3").ToArray();
            var snapshots = new List<string>();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var rows = phase switch { 0 => forward, 1 => moved, _ => withoutRow3 };
                return VStack(
                    Button("Next", () => setPhase(phase + 1)),
                    (ListView<string>(rows, r => r, (r, _) => TextBlock(r).Height(20))
                        with { SelectionMode = ListViewSelectionMode.Multiple })
                        .SelectionChanged(items => snapshots.Add(string.Join("|", items)))
                        .Height(700));
            });
            await Harness.Render();

            var lv = H.FindControl<WinXC.ListView>(_ => true);
            if (lv is null) { H.Check("KLR_ListView_MultipleReorder_Mounted", false); return; }
            lv.SelectRange(new Microsoft.UI.Xaml.Data.ItemIndexRange(0, 1));
            lv.SelectRange(new Microsoft.UI.Xaml.Data.ItemIndexRange(3, 1));
            await Harness.Render();
            string Selected() => string.Join("|", lv.SelectedItems.OfType<ReactorRow>().Select(r => r.Key).Order());
            H.Check("KLR_ListView_MultipleReorder_SelectedBefore", Selected() == "Row 0|Row 3", Selected());
            snapshots.Clear();

            H.ClickButton("Next");
            await Harness.Render();

            H.Check("KLR_ListView_MultipleReorder_KeepsBoth", Selected() == "Row 0|Row 3", Selected());
            H.Check("KLR_ListView_MultipleReorder_NoCallback", snapshots.Count == 0, string.Join(", ", snapshots));

            H.ClickButton("Next");
            await Harness.Render();

            H.Check("KLR_ListView_MultipleReorder_RemovedLeaves", Selected() == "Row 0", Selected());
            H.Check("KLR_ListView_MultipleReorder_RemovedReportedOnce",
                string.Join(", ", snapshots) == "Row 0", string.Join(", ", snapshots));
        }
    }

    // Issue #1955 — the selection callbacks stay quiet while the keyed diff runs, so a selected row
    // that leaves the list must still be reported, once, after the diff.
    internal abstract class RemoveSelectedFixture(Harness h) : SelfTestFixtureBase(h)
    {
        protected abstract string Name { get; }
        protected abstract Element List(string[] rows, Action<string> onSelectionChanged);
        protected abstract Microsoft.UI.Xaml.FrameworkElement? FindHost();
        protected abstract void Select(Microsoft.UI.Xaml.FrameworkElement host, int index);
        protected abstract int SelectedCount(Microsoft.UI.Xaml.FrameworkElement host);
        protected abstract string ExpectedReport { get; }

        public override async Task RunAsync()
        {
            var forward = Enumerable.Range(0, 12).Select(i => $"Row {i}").ToArray();
            // Row 3 leaves and Row 0 moves to the end, so the diff both removes and moves.
            var next = forward.Skip(1).Where(r => r != "Row 3").Append(forward[0]).ToArray();
            var callbacks = new List<string>();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (done, setDone) = ctx.UseState(false);
                return VStack(Button("RemoveSelected", () => setDone(true)), List(done ? next : forward, callbacks.Add));
            });
            await Harness.Render();

            var list = FindHost();
            if (list is null) { H.Check($"KLR_{Name}_RemoveSelected_Mounted", false); return; }
            Select(list, 3);
            await Harness.Render();
            H.Check($"KLR_{Name}_RemoveSelected_SelectedBefore", SelectedCount(list) == 1);
            callbacks.Clear();

            H.ClickButton("RemoveSelected");
            await Harness.Render();

            H.Check($"KLR_{Name}_RemoveSelected_Cleared", SelectedCount(list) == 0);
            H.Check($"KLR_{Name}_RemoveSelected_ReportsOnce",
                callbacks.Count == 1 && callbacks[0] == ExpectedReport, string.Join(", ", callbacks));
        }
    }

    internal sealed class ListView_RemoveSelected_ReportsOnce(Harness h) : RemoveSelectedFixture(h)
    {
        protected override string Name => "ListView";
        protected override Element List(string[] rows, Action<string> onSelectionChanged) =>
            ListView<string>(rows, r => r, (r, _) => TextBlock(r).Height(20))
                .SelectedIndexChanged(i => onSelectionChanged(i.ToString())).Height(700);
        protected override Microsoft.UI.Xaml.FrameworkElement? FindHost() => H.FindControl<WinXC.ListView>(_ => true);
        protected override void Select(Microsoft.UI.Xaml.FrameworkElement host, int index) => ((WinXC.ListView)host).SelectedIndex = index;
        protected override int SelectedCount(Microsoft.UI.Xaml.FrameworkElement host) => ((WinXC.ListView)host).SelectedItems.Count;
        protected override string ExpectedReport => "-1";
    }

    // The churn bailout rebuilds the rows through ReactorListState.Reset, which now raises one
    // Reset instead of a Clear plus one Add per row.
    internal class LazyVStack_ChurnBailout_OneReset(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var all = Enumerable.Range(0, 40).Select(i => new Item($"r{i}", $"Row {i}")).ToArray();
            var few = all.Take(25).Where((_, i) => i % 5 == 0).ToArray();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (filtered, setFiltered) = ctx.UseState(false);
                return VStack(
                    Button("Filter", () => setFiltered(true)),
                    LazyVStack<Item>(filtered ? few : all, i => i.Id, (i, _) =>
                        TextBlock(i.Label).Height(20)).Height(600));
            });
            await Harness.Render();

            var rep = H.FindControl<WinXC.ItemsRepeater>(_ => true);
            if (rep is null) { H.Check("KLR_ChurnBailout_Mounted", false); return; }
            var rec = new CollectionChangedRecorder();
            rec.Subscribe(rep);

            H.ClickButton("Filter");
            await Harness.Render();

            H.Check("KLR_ChurnBailout_OneReset",
                rec.Count(NotifyCollectionChangedAction.Reset) == 1 && rec.Total == 1,
                $"resets {rec.Count(NotifyCollectionChangedAction.Reset)}, events {rec.Total}");
            H.Check("KLR_ChurnBailout_RowsInPlace",
                Enumerable.Range(0, few.Length).All(i => rep.TryGetElement(i) is TextBlock { Text: var text } && text == few[i].Label));
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  GridView — match LazyVStack/ListView coverage on move + remove.
    // ────────────────────────────────────────────────────────────────────

    internal class GridView_MoveOne_EmitsSingleMove(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { new Item("a", "A"), new Item("b", "B"), new Item("c", "C"), new Item("d", "D") }
                    : new[] { new Item("a", "A"), new Item("c", "C"), new Item("b", "B"), new Item("d", "D") };
                return VStack(
                    Button("Swap", () => setPhase(1)),
                    GridView<Item>(items, i => i.Id, (i, _) => TextBlock(i.Label)).Height(300)
                );
            });

            await Harness.Render();

            var gv = H.FindControl<WinXC.GridView>(_ => true);
            var rec = new CollectionChangedRecorder();
            if (gv is not null) rec.Subscribe(gv);

            H.ClickButton("Swap");
            await Harness.Render();

            H.Check("KLR_GridView_Move_AtLeastOne",
                rec.Count(NotifyCollectionChangedAction.Move) >= 1);
            H.Check("KLR_GridView_Move_NoAddRemove",
                rec.Count(NotifyCollectionChangedAction.Add) == 0
                && rec.Count(NotifyCollectionChangedAction.Remove) == 0);

            var state = gv is not null ? Reconciler.GetListState(gv) : null;
            H.Check("KLR_GridView_Move_FinalOrder",
                state is not null
                && state.LastKeys.Count == 4
                && state.LastKeys[1] == "c"
                && state.LastKeys[2] == "b");
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  Hand-built FlexColumn(.WithKey(...)) — extend the existing
    //  prepend-survivor pin to cover every op shape (remove / move /
    //  reverse). This is the ChildReconciler keyed-LIS regression gate
    //  that spec 042 success criterion #3 calls out.
    // ────────────────────────────────────────────────────────────────────

    internal class FlexColumn_KeyedChildren_RemoveMiddle_SurvivorsKeepIdentity(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { "a", "b", "c", "d" }
                    : new[] { "a", "c", "d" }; // drop "b"
                return VStack(
                    Button("Remove", () => setPhase(1)),
                    FlexColumn(items.Select(item =>
                        Border(TextBlock(item).AutomationId($"fc_{item}"))
                            .WithKey(item)).Cast<Element>().ToArray())
                );
            });

            await Harness.Render();

            int? Hash(string key) =>
                H.FindControl<TextBlock>(t =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t) == $"fc_{key}") is { Parent: Border br }
                    ? global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(br)
                    : null;

            var beforeA = Hash("a");
            var beforeC = Hash("c");
            var beforeD = Hash("d");
            H.Check("KLR_FlexColumn_RemoveMiddle_Captured", beforeA is not null && beforeC is not null && beforeD is not null);

            H.ClickButton("Remove");
            await Harness.Render();

            H.Check("KLR_FlexColumn_RemoveMiddle_SurvivorA", beforeA == Hash("a"));
            H.Check("KLR_FlexColumn_RemoveMiddle_SurvivorC", beforeC == Hash("c"));
            H.Check("KLR_FlexColumn_RemoveMiddle_SurvivorD", beforeD == Hash("d"));
            H.Check("KLR_FlexColumn_RemoveMiddle_BGone",
                H.FindControl<TextBlock>(t =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t) == "fc_b") is null);
        }
    }

    internal class FlexColumn_KeyedChildren_Swap_SurvivorsKeepIdentity(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { "a", "b", "c", "d" }
                    : new[] { "a", "c", "b", "d" }; // swap b and c
                return VStack(
                    Button("Swap", () => setPhase(1)),
                    FlexColumn(items.Select(item =>
                        Border(TextBlock(item).AutomationId($"fcs_{item}"))
                            .WithKey(item)).Cast<Element>().ToArray())
                );
            });

            await Harness.Render();

            int? Hash(string key) =>
                H.FindControl<TextBlock>(t =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t) == $"fcs_{key}") is { Parent: Border br }
                    ? global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(br)
                    : null;

            var before = new Dictionary<string, int?>
            {
                ["a"] = Hash("a"),
                ["b"] = Hash("b"),
                ["c"] = Hash("c"),
                ["d"] = Hash("d"),
            };
            H.Check("KLR_FlexColumn_Swap_AllInitial", before.Values.All(v => v is not null));

            H.ClickButton("Swap");
            await Harness.Render();

            // After swap, every key still resolves to its original Border.
            H.Check("KLR_FlexColumn_Swap_SurvivorA", before["a"] == Hash("a"));
            H.Check("KLR_FlexColumn_Swap_SurvivorB", before["b"] == Hash("b"));
            H.Check("KLR_FlexColumn_Swap_SurvivorC", before["c"] == Hash("c"));
            H.Check("KLR_FlexColumn_Swap_SurvivorD", before["d"] == Hash("d"));
        }
    }

    internal class FlexColumn_KeyedChildren_Reverse_SurvivorsKeepIdentity(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            // Reverse-N is the worst case for any LIS-based reconciler
            // because the longest increasing subsequence collapses to a
            // single survivor pin and every other child becomes a move.
            // Identity must still be preserved across the lot — no remount.
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { "a", "b", "c", "d", "e" }
                    : new[] { "e", "d", "c", "b", "a" };
                return VStack(
                    Button("Reverse", () => setPhase(1)),
                    FlexColumn(items.Select(item =>
                        Border(TextBlock(item).AutomationId($"fcr_{item}"))
                            .WithKey(item)).Cast<Element>().ToArray())
                );
            });

            await Harness.Render();

            int? Hash(string key) =>
                H.FindControl<TextBlock>(t =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t) == $"fcr_{key}") is { Parent: Border br }
                    ? global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(br)
                    : null;

            var keys = new[] { "a", "b", "c", "d", "e" };
            var before = keys.ToDictionary(k => k, Hash);
            H.Check("KLR_FlexColumn_Reverse_AllInitial", before.Values.All(v => v is not null));

            H.ClickButton("Reverse");
            await Harness.Render();

            int preserved = keys.Count(k => before[k] == Hash(k));
            H.Check("KLR_FlexColumn_Reverse_AllSurvivorsKeepIdentity", preserved == keys.Length);
        }
    }

    // ────────────────────────────────────────────────────────────────────
    //  IReactorKeyed identity-on-data convention via WithKey<T>(item) —
    //  proves the new Phase 2 overload threads identity into the same
    //  ChildReconciler keyed path as the explicit string form.
    // ────────────────────────────────────────────────────────────────────

    private sealed record KeyedItem(string Id, string Label) : IReactorKeyed
    {
        string IReactorKeyed.Key => Id;
    }

    internal class FlexColumn_WithKeyItem_PreservesIdentityAcrossInsert(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var items = phase == 0
                    ? new[] { new KeyedItem("a", "A"), new KeyedItem("b", "B"), new KeyedItem("c", "C") }
                    : new[] { new KeyedItem("z", "Z"), new KeyedItem("a", "A"), new KeyedItem("b", "B"), new KeyedItem("c", "C") };
                return VStack(
                    Button("Prepend", () => setPhase(1)),
                    // .WithKey(item) — the Phase 2 IReactorKeyed overload.
                    // No explicit string key passed; identity comes from
                    // KeyedItem.IReactorKeyed.Key.
                    FlexColumn(items.Select(item =>
                        Border(TextBlock(item.Label).AutomationId($"kw_{item.Id}"))
                            .WithKey(item)).Cast<Element>().ToArray())
                );
            });

            await Harness.Render();

            int? Hash(string key) =>
                H.FindControl<TextBlock>(t =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t) == $"kw_{key}") is { Parent: Border br }
                    ? global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(br)
                    : null;

            var beforeA = Hash("a");
            var beforeB = Hash("b");
            var beforeC = Hash("c");
            H.Check("KLR_FlexColumn_WithKeyItem_Captured",
                beforeA is not null && beforeB is not null && beforeC is not null);

            H.ClickButton("Prepend");
            await Harness.Render();

            H.Check("KLR_FlexColumn_WithKeyItem_SurvivorA", beforeA == Hash("a"));
            H.Check("KLR_FlexColumn_WithKeyItem_SurvivorB", beforeB == Hash("b"));
            H.Check("KLR_FlexColumn_WithKeyItem_SurvivorC", beforeC == Hash("c"));
            H.Check("KLR_FlexColumn_WithKeyItem_NewMounted",
                H.FindControl<TextBlock>(t =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t) == "kw_z") is not null);
        }
    }
}
