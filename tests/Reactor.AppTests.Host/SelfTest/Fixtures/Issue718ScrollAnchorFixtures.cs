using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

// Issue #718: real layout tests for permanent shrink, mid-offset restore and nearest
// host selection. Deferred-work probes invoke the production algorithm with observed
// read/apply delegates so stale callbacks cannot hide behind an idempotent ChangeView.
internal static class Issue718ScrollAnchorFixtures
{
    private static Reconciler.RichTextScrollAnchorState State(FrameworkElement host)
        => Reconciler.GetAnchorState(host);
    private static void Evaluate(Reconciler.RichTextScrollAnchorState state, DispatcherQueue queue,
        Func<(double offset, double scrollableHeight)> read, Action<double> apply)
        => Reconciler.EvaluateRestore(state, read, queue, apply);

    private sealed class ScrollHost(FrameworkElement element)
    {
        public FrameworkElement Element { get; } = element;
        public double Offset => Element is ScrollViewer viewer ? viewer.VerticalOffset : ((ScrollView)Element).VerticalOffset;
        public double Maximum => Element is ScrollViewer viewer ? viewer.ScrollableHeight : ((ScrollView)Element).ScrollableHeight;
        public Reconciler.RichTextScrollAnchorState Anchor => State(Element);
        public void Arm(Reconciler reconciler)
        {
            if (Element is ScrollViewer viewer) reconciler.ArmScrollViewer(viewer);
            else reconciler.ArmScrollView((ScrollView)Element);
        }
        public void ScrollTo(double target)
        {
            if (Element is ScrollViewer viewer) viewer.ChangeView(null, target, null, disableAnimation: true);
            else ((ScrollView)Element).ScrollTo(0, target, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled));
        }

        // The compositor can clamp a ScrollView.ScrollTo against bounds that still
        // reflect an earlier extent (issue #1935), e.g. right after mount. That attempt
        // completes at the stale maximum, so retry once it has completed.
        public async Task<bool> ScrollToAndSettle(double target)
        {
            if (Element is ScrollViewer viewer)
            {
                viewer.ChangeView(null, target, null, disableAnimation: true);
                return await Harness.WaitFor(() => Math.Abs(Offset - target) <= 2, maxPasses: 50);
            }
            var view = (ScrollView)Element;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                int id = -1;
                bool completed = false;
                void OnCompleted(ScrollView _, ScrollingScrollCompletedEventArgs e) => completed |= e.CorrelationId == id;
                view.ScrollCompleted += OnCompleted;
                try
                {
                    id = view.ScrollTo(0, target, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled));
                    await Harness.WaitFor(() => completed, maxPasses: 50);
                }
                finally { view.ScrollCompleted -= OnCompleted; }
                if (Math.Abs(Offset - target) <= 2) return true;
            }
            return false;
        }
    }

    private static Element Wrap(Element content, bool modern, double height, Action<ScrollHost> capture)
        => modern
            ? ScrollView(content).Height(height).Set(view => capture(new ScrollHost(view)))
            : ScrollViewer(content).Height(height).Set(view =>
            {
                view.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                capture(new ScrollHost(view));
            });

    private static Element Content(int revision, bool modern, Action<ScrollHost> capture)
    {
        double height = revision < 0 ? 8 : revision >= 2 ? 240 : 180;
        var paragraphs = Enumerable.Range(0, 8).Select(i => Paragraph(
            Run($"row {i} revision {revision} "),
            InlineUI(Border(TextBlock("inline")).Width(260).Height(height)),
            Run(" trailing text."))).ToArray();
        return Wrap(RichTextBlock(paragraphs), modern, 240, capture);
    }

    private static List<FrameworkElement> Children(RichTextBlock block) => block.Blocks
        .OfType<Microsoft.UI.Xaml.Documents.Paragraph>()
        .SelectMany(p => p.Inlines.OfType<Microsoft.UI.Xaml.Documents.InlineUIContainer>())
        .Select(c => c.Child).OfType<FrameworkElement>().ToList();

    private static async Task Park(ScrollHost scroll)
    {
        if (!await Harness.WaitFor(() => scroll.Maximum > 200, maxPasses: 40))
            throw new InvalidOperationException("Could not establish a scrollable extent");
        double target = scroll.Maximum * 0.55;
        if (!await scroll.ScrollToAndSettle(target))
            throw new InvalidOperationException($"Could not establish a mid offset: {scroll.Offset}/{scroll.Maximum}, target={target}");
    }

    private sealed class Scene : IDisposable
    {
        public ReactorHost Host { get; }
        public ScrollHost Scroll { get; private set; } = null!;
        public RichTextBlock Block { get; private set; } = null!;
        public Action Mutate { get; private set; } = null!;
        public Action Shrink { get; private set; } = null!;
        public Action EditShrunk { get; private set; } = null!;
        private Scene(Harness harness, bool modern)
        {
            Host = harness.CreateHost();
            Host.Mount(ctx =>
            {
                var (revision, setRevision) = ctx.UseState(0);
                Mutate = () => setRevision(revision + 1);
                Shrink = () => setRevision(-1);
                EditShrunk = () => setRevision(revision < 0 ? revision - 1 : -1);
                return Content(revision, modern, scroll => Scroll = scroll);
            });
        }
        public static async Task<Scene> Create(Harness harness, bool modern)
        {
            var scene = new Scene(harness, modern);
            await Harness.Render();
            scene.Block = harness.FindControl<RichTextBlock>(_ => true)
                ?? throw new InvalidOperationException("RichTextBlock was not mounted");
            await Park(scene.Scroll);
            return scene;
        }
        public void Dispose()
        {
            Reconciler.CancelInlineUiExtentPin(Block);
            Reconciler.ClearRichTextScrollAnchor(Scroll.Element);
            Host.Dispose();
        }
    }

    internal sealed class PermanentShrink(Harness h, bool modern, bool quiet) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var scene = await Scene.Create(H, modern);
            double intended = scene.Scroll.Offset;
            scene.Shrink();
            await scene.Host.WaitForIdleAsync();
            bool clamped = await Harness.WaitFor(() =>
                !Reconciler.IsInlineUiExtentPinPending(scene.Block)
                && scene.Scroll.Maximum < intended - 10 && scene.Scroll.Offset < intended - 10, maxPasses: 40);
            H.Check("Issue718_PermanentShrink_ActualClamp", clamped && intended > 100);
            if (!clamped) return;
            var state = scene.Scroll.Anchor;
            H.Check("Issue718_PermanentShrink_InitiallyArmed", state.Armed);
            double clampedOffset = scene.Scroll.Offset;
            if (quiet)
            {
                // No Render/InvalidateMeasure: the next evaluation must expire lazily.
                var timeout = Reconciler.ScrollAnchorTimeout;
                await Task.Delay(timeout + TimeSpan.FromMilliseconds(250));
                Evaluate(state, scene.Scroll.Element.DispatcherQueue,
                    () => (scene.Scroll.Offset, scene.Scroll.Maximum),
                    _ => throw new InvalidOperationException("Expired intent must not write"));
            }
            else
            {
                // Exercise the unrecovered branch synchronously, before its
                // deadline can mask a missing layout-pass budget.
                int budget = Reconciler.MaxRecoveryWaits;
                int writes = 0;
                Func<(double offset, double scrollableHeight)> read = () => (scene.Scroll.Offset, scene.Scroll.Maximum);
                Evaluate(state, scene.Scroll.Element.DispatcherQueue, read, _ => writes++);
                H.Check("Issue718_PermanentShrink_ConsumesRecoveryBudget", state.RecoveryWaits > 0);
                for (int i = 1; i < budget; i++)
                    Evaluate(state, scene.Scroll.Element.DispatcherQueue, read, _ => writes++);
                H.Check("Issue718_PermanentShrink_NoUnreachableWrite", writes == 0);
            }
            H.Check("Issue718_PermanentShrink_Disarmed", !state.Armed);
            H.Check("Issue718_PermanentShrink_ExpiredIntentForgotten", double.IsNaN(state.Intended));
            foreach (var child in Children(scene.Block)) child.Height = 180;
            scene.Block.InvalidateMeasure();
            bool grew = await Harness.WaitFor(() => scene.Scroll.Maximum > intended + 100, maxPasses: 40);
            H.Check("Issue718_PermanentShrink_ActualGrowth", grew);
            if (!grew) return;
            for (int i = 0; i < 4; i++) await Harness.Render();
            H.Check("Issue718_PermanentShrink_NoReplayOnLaterGrowth", Math.Abs(scene.Scroll.Offset - clampedOffset) <= 2);
            Console.WriteLine($"# Issue718 shrink modern={modern} quiet={quiet}: intended={intended:F2}, clamped={clampedOffset:F2}, grown={scene.Scroll.Offset:F2}");
        }
    }

    internal sealed class ContinuousShrink(Harness h, bool modern) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var scene = await Scene.Create(H, modern);
            double intended = scene.Scroll.Offset;
            scene.Shrink();
            await scene.Host.WaitForIdleAsync();
            bool clamped = await Harness.WaitFor(() => !Reconciler.IsInlineUiExtentPinPending(scene.Block)
                && scene.Scroll.Maximum < intended - 10 && scene.Scroll.Offset < intended - 10, maxPasses: 40);
            H.Check("Issue718_ContinuousShrink_ActualClamp", clamped);
            if (!clamped) return;
            double clampedOffset = scene.Scroll.Offset;
            var state = scene.Scroll.Anchor;
            var timeout = Reconciler.ScrollAnchorTimeout;
            long started = Stopwatch.GetTimestamp();
            int edits = 0;
            while (Stopwatch.GetElapsedTime(started) < timeout + TimeSpan.FromMilliseconds(750))
            {
                await Task.Delay(500);
                scene.EditShrunk();
                await scene.Host.WaitForIdleAsync();
                edits++;
                H.Check("Issue718_ContinuousShrink_StillUnreachable", scene.Scroll.Maximum < intended - 10);
            }
            H.Check("Issue718_ContinuousShrink_EditedBeyondDeadline", edits >= 5
                && Stopwatch.GetElapsedTime(started) > timeout);
            double currentIntent = state.Intended;
            H.Check("Issue718_ContinuousShrink_OldIntentExpired", double.IsNaN(currentIntent)
                || Math.Abs(currentIntent - clampedOffset) <= 2);
            foreach (var child in Children(scene.Block)) child.Height = 180;
            scene.Block.InvalidateMeasure();
            bool grew = await Harness.WaitFor(() => scene.Scroll.Maximum > intended + 100, maxPasses: 40);
            H.Check("Issue718_ContinuousShrink_ActualGrowth", grew);
            if (!grew) return;
            for (int i = 0; i < 4; i++) await Harness.Render();
            H.Check("Issue718_ContinuousShrink_NoOldOffsetReplay", Math.Abs(scene.Scroll.Offset - clampedOffset) <= 2);
            Console.WriteLine($"# Issue718 continuous modern={modern}: edits={edits}, elapsed={Stopwatch.GetElapsedTime(started).TotalSeconds:F2}s, old={intended:F2}, current={scene.Scroll.Offset:F2}, maximum={scene.Scroll.Maximum:F2}");
        }
    }
    internal sealed class MiddleTwoMutations(Harness h, bool modern) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var scene = await Scene.Create(H, modern);
            double target = scene.Scroll.Offset;
            for (int cycle = 1; cycle <= 2; cycle++)
            {
                scene.Mutate(); await scene.Host.WaitForIdleAsync();
                Reconciler.CancelInlineUiExtentPin(scene.Block);
                var children = Children(scene.Block);
                var heights = children.Select(child => child.Height).ToArray();
                foreach (var child in children) child.Height = 0;
                scene.Block.InvalidateMeasure();
                bool clamped = await Harness.WaitFor(() => scene.Scroll.Maximum < target - 10
                    && scene.Scroll.Offset < target - 10, maxPasses: 40);
                H.Check($"Issue718_Cycle{cycle}_ActualClamp", clamped);
                H.Check($"Issue718_Cycle{cycle}_ClampIntentPreserved", Math.Abs(scene.Scroll.Anchor.Intended - target) <= 2);
                for (int i = 0; i < children.Count; i++) children[i].Height = heights[i];
                scene.Block.InvalidateMeasure();
                await Harness.WaitFor(() => Math.Abs(scene.Scroll.Offset - target) <= 2, maxPasses: 50);
                H.Check($"Issue718_Cycle{cycle}_RestoredToMiddle", Math.Abs(scene.Scroll.Offset - target) <= 2
                    && scene.Scroll.Offset < scene.Scroll.Maximum - 100);
                Console.WriteLine($"# Issue718 middle modern={modern} cycle={cycle}: target={target:F2}, actual={scene.Scroll.Offset:F2}, max={scene.Scroll.Maximum:F2}");
            }
        }
    }

    internal sealed class RearmExtentBaseline(Harness h, bool modern) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (bool overlapping in new[] { false, true })
            {
                using var scene = await Scene.Create(H, modern);
                scene.Mutate();
                await scene.Host.WaitForIdleAsync();
                Reconciler.CancelInlineUiExtentPin(scene.Block);
                var state = scene.Scroll.Anchor;
                if (!overlapping)
                {
                    int budget = Reconciler.MaxPreClampWaits;
                    for (int i = 0; i < budget; i++)
                        Evaluate(state, scene.Scroll.Element.DispatcherQueue,
                            () => (scene.Scroll.Offset, scene.Scroll.Maximum), _ => throw new InvalidOperationException("Unexpected drift before extent growth"));
                }
                H.Check("Issue718_Extent_PreviousArmState", state.Armed == overlapping);
                double target = scene.Scroll.Offset;
                double previousExtent = scene.Scroll.Maximum;
                int committedBefore = state.CommittedOffsetEvents;
                var children = Children(scene.Block);
                // Grow the real extent synchronously, then rearm before yielding to
                // any committed ViewChanged. Otherwise that event could refresh the
                // baseline itself and conceal a missing refresh in ArmScrollAnchor.
                foreach (var child in children) child.Height = 240;
                scene.Block.InvalidateMeasure();
                scene.Scroll.Element.UpdateLayout();
                double grownExtent = scene.Scroll.Maximum;
                H.Check("Issue718_Extent_GrewAtSameMidOffset", grownExtent > previousExtent + 100
                    && target > 100 && Math.Abs(scene.Scroll.Offset - target) <= 2);
                H.Check("Issue718_Extent_NoCommittedEventBeforeRearm",
                    state.CommittedOffsetEvents == committedBefore);
                H.Check("Issue718_Extent_OldBaselineBeforeRearm",
                    Math.Abs(state.LastScrollableHeight - previousExtent) <= 2);
                scene.Scroll.Arm(scene.Host.Reconciler);
                H.Check("Issue718_Extent_RearmRefreshesBaseline",
                    Math.Abs(state.LastScrollableHeight - grownExtent) <= 2);
                H.Check("Issue718_Extent_RearmKeepsMidIntent",
                    Math.Abs(state.Intended - target) <= 2);
                Console.WriteLine($"# Issue718 extent modern={modern} overlapping={overlapping}: previous={previousExtent:F2}, grown={grownExtent:F2}, baseline={state.LastScrollableHeight:F2}, target={target:F2}");
                foreach (var child in children) child.Height = 0;
                scene.Block.InvalidateMeasure();
                bool clamped = await Harness.WaitFor(() => scene.Scroll.Maximum < target - 10
                    && scene.Scroll.Offset < target - 10, maxPasses: 40);
                H.Check("Issue718_Extent_RealClampObserved", clamped);
                H.Check("Issue718_Extent_ClampNotRecordedAsIntent",
                    Math.Abs(state.Intended - target) <= 2);
                foreach (var child in children) child.Height = 240;
                scene.Block.InvalidateMeasure();
                await Harness.WaitFor(() => Math.Abs(scene.Scroll.Offset - target) <= 2, maxPasses: 50);
                H.Check("Issue718_Extent_RestoredToMidOffset", Math.Abs(scene.Scroll.Offset - target) <= 2
                    && scene.Scroll.Offset < scene.Scroll.Maximum - 100);
                Console.WriteLine($"# Issue718 extent restored: expected={target:F2}, actual={scene.Scroll.Offset:F2}, maximum={scene.Scroll.Maximum:F2}");
            }
        }
    }
    internal sealed class RearmIntent(Harness h, bool modern, bool overlapping, bool recovered = false) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var scene = await Scene.Create(H, modern);
            double previous = scene.Scroll.Offset;
            scene.Mutate();
            await scene.Host.WaitForIdleAsync();
            Reconciler.CancelInlineUiExtentPin(scene.Block);
            var state = scene.Scroll.Anchor;
            if (overlapping)
            {
                // The next mutation must not adopt this in-flight inline-UI clamp.
                foreach (var child in Children(scene.Block)) child.Height = 0;
                scene.Block.InvalidateMeasure();
            }
            else
            {
                // Finish the previous arm normally, then make a legitimate viewport
                // change outside its protection window. Its clamped position is current.
                int budget = Reconciler.MaxPreClampWaits;
                for (int i = 0; i < budget; i++)
                    Evaluate(state, scene.Scroll.Element.DispatcherQueue,
                        () => (scene.Scroll.Offset, scene.Scroll.Maximum), _ => throw new InvalidOperationException("Unexpected drift before resize"));
                H.Check("Issue718_Rearm_PreviousArmFinished", !state.Armed);
                scene.Scroll.Element.Height = 2200;
            }
            bool clamped = await Harness.WaitFor(() => scene.Scroll.Maximum < previous - 10
                && scene.Scroll.Offset < previous - 10, maxPasses: 40);
            H.Check("Issue718_Rearm_RealClampObserved", clamped);
            if (!clamped) return;
            if (recovered)
            {
                foreach (var child in Children(scene.Block)) child.Height = 180;
                scene.Block.InvalidateMeasure();
                scene.Scroll.Element.UpdateLayout();
                H.Check("Issue718_Rearm_ExtentRecoveredBeforeArm", scene.Scroll.Maximum >= previous);
                H.Check("Issue718_Rearm_OffsetStillClampedBeforeArm", scene.Scroll.Offset < previous - 10);
                if (scene.Scroll.Maximum < previous || scene.Scroll.Offset >= previous - 10) return;
                Evaluate(state, scene.Scroll.Element.DispatcherQueue,
                    () => (scene.Scroll.Offset, scene.Scroll.Maximum), scene.Scroll.ScrollTo);
                H.Check("Issue718_Rearm_OldRestorePending", state.RestorePending);
                // Rearm synchronously, before the queued write can land.
                scene.Scroll.Arm(scene.Host.Reconciler);
            }
            double expected = overlapping ? previous : scene.Scroll.Offset;
            Console.WriteLine($"# Issue718 rearm modern={modern} overlapping={overlapping}: previous={previous:F2}, current={scene.Scroll.Offset:F2}, intended={state.Intended:F2}, last={state.LastScrollableHeight:F2}");
            scene.Scroll.Element.Height = 240;
            scene.Mutate();
            await scene.Host.WaitForIdleAsync();
            H.Check("Issue718_Rearm_CorrectIntent", Math.Abs(state.Intended - expected) <= 2);
            bool grew = await Harness.WaitFor(() => scene.Scroll.Maximum > previous + 100, maxPasses: 40);
            H.Check("Issue718_Rearm_ActualGrowth", grew);
            if (!grew) return;
            // A ScrollView restore lands only after a compositor round trip, so wait
            // for it, then check that nothing moves the offset afterwards.
            await Harness.WaitFor(() => Math.Abs(scene.Scroll.Offset - expected) <= 2, maxPasses: 40);
            for (int i = 0; i < 5; i++) await Harness.Render();
            H.Check("Issue718_Rearm_CorrectPosition", Math.Abs(scene.Scroll.Offset - expected) <= 2);
            if (overlapping)
            {
                // The anchor releases once a completed restore shows no drift. Expiry
                // would also disarm, but forgets the intent.
                bool settled = await Harness.WaitFor(() => !state.Armed, maxPasses: 40);
                H.Check("Issue718_Rearm_RestoreSettled", settled && !double.IsNaN(state.Intended));
            }
            Console.WriteLine($"# Issue718 rearm result: expected={expected:F2}, actual={scene.Scroll.Offset:F2}");
        }
    }
    internal sealed class NestedHost(Harness h, bool innerModern, bool outerModern) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var host = H.CreateHost();
            ScrollHost inner = null!, outer = null!;
            Action mutate = null!;
            host.Mount(ctx =>
            {
                var (revision, setRevision) = ctx.UseState(0);
                mutate = () => setRevision(revision + 1);
                return Wrap(VStack(TextBlock("head").Height(350),
                    Content(revision, innerModern, scroll => inner = scroll), TextBlock("tail").Height(350)),
                    outerModern, 400, scroll => outer = scroll);
            });
            await Harness.Render();
            await Park(inner);
            double outerOffset = outer.Offset;
            mutate(); await host.WaitForIdleAsync();
            var block = H.FindControl<RichTextBlock>(_ => true)!;
            var selected = Reconciler.FindAncestorScrollHost(block);
            H.Check("Issue718_Nested_NearestHostSelected", ReferenceEquals(selected, inner.Element));
            H.Check("Issue718_Nested_InnerArmed", inner.Anchor.Armed);
            H.Check("Issue718_Nested_OuterUnarmed", !outer.Anchor.Armed);
            H.Check("Issue718_Nested_OuterOffsetUnchanged", Math.Abs(outer.Offset - outerOffset) <= 2);
            Reconciler.ClearRichTextScrollAnchor(inner.Element);
        }
    }

    internal sealed class PoolReuse(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var scene = await Scene.Create(H, modern: false);
            var scroll = scene.Scroll;
            scroll.Arm(scene.Host.Reconciler);
            var state = scroll.Anchor;
            state.Intended = 300;
            int oldWrites = 0, newWrites = 0;
            Evaluate(state, scroll.Element.DispatcherQueue, () => (0, 1000), _ => oldWrites++);
            H.Check("Issue718_Pool_OldRestorePending", state.RestorePending);
            var pool = new ElementPool();
            pool.Return(scroll.Element);
            var rented = pool.TryRent(typeof(ScrollViewer));
            H.Check("Issue718_Pool_SameNativeHost", ReferenceEquals(rented, scroll.Element));
            H.Check("Issue718_Pool_StateAndWiringKept", ReferenceEquals(state, scroll.Anchor) && state.Wired);
            H.Check("Issue718_Pool_ReturnDisarms", !state.Armed && !state.RestorePending);
            H.Check("Issue718_Pool_ReturnForgetsIntent", double.IsNaN(state.Intended));
            scroll.Arm(scene.Host.Reconciler);
            state.Intended = 250;
            bool pendingAtProbe = false;
            scroll.Element.DispatcherQueue.TryEnqueue(() => pendingAtProbe = state.RestorePending);
            double currentOffset = 0;
            Evaluate(state, scroll.Element.DispatcherQueue, () => (currentOffset, 1000), target => { currentOffset = target; newWrites++; });
            await Harness.Render();
            H.Check("Issue718_Pool_OldCallbackNeverWritesToNewArm", oldWrites == 0);
            H.Check("Issue718_Pool_OldCallbackDoesNotClearNewPending", pendingAtProbe);
            H.Check("Issue718_Pool_NewRestoreStillRuns", newWrites == 1 && currentOffset == 250);
            for (int i = 0; i < 3; i++)
            {
                scroll.Arm(scene.Host.Reconciler);
                pool.Return(scroll.Element);
                pool.TryRent(typeof(ScrollViewer));
            }
            H.Check("Issue718_Pool_StateReused", ReferenceEquals(state, scroll.Anchor) && !state.Armed);
            H.Check("Issue718_Pool_RecoveryReset", state.RecoveryWaits == 0 && state.UnreachableSince == 0);

            // An independent native event counter catches repeated LayoutUpdated wiring.
            var viewer = (ScrollViewer)scroll.Element;
            var saved = H.Window.Content;
            viewer.Content = new Microsoft.UI.Xaml.Controls.Border { Height = 1000, Width = 300 };
            viewer.Height = 240;
            H.Window.Content = viewer;
            try
            {
                await Harness.Render();
                scroll.Arm(scene.Host.Reconciler);
                int events = 0;
                void Count(object? sender, object args) => events++;
                viewer.LayoutUpdated += Count;
                viewer.InvalidateMeasure();
                await Harness.Render();
                viewer.LayoutUpdated -= Count;
                H.Check("Issue718_Pool_OneHandlerPerLayoutEvent", events > 0 && state.PreClampWaits == events);
                int nativeViews = 0;
                void CountView(object? sender, ScrollViewerViewChangedEventArgs args)
                {
                    if (!args.IsIntermediate) nativeViews++;
                }
                int beforeViews = state.CommittedOffsetEvents;
                viewer.ViewChanged += CountView;
                try
                {
                    viewer.ChangeView(null, 120, null, disableAnimation: true);
                    await Harness.WaitFor(() => Math.Abs(viewer.VerticalOffset - 120) <= 2, maxPasses: 30);
                    H.Check("Issue718_Pool_OneHandlerPerCommittedViewEvent", nativeViews > 0
                        && state.CommittedOffsetEvents - beforeViews == nativeViews);
                }
                finally { viewer.ViewChanged -= CountView; }
            }
            finally { H.Window.Content = saved; Reconciler.ClearRichTextScrollAnchor(viewer); }
        }
    }

    internal sealed class PoolRealTenant(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            var saved = H.Window.Content;
            ScrollHost scroll = null!;
            Element element = Content(0, modern: false, s => scroll = s);
            UIElement? root = reconciler.Mount(element, () => { });
            H.Window.Content = root;
            try
            {
                await Harness.Render();
                await Park(scroll);
                var viewerA = (ScrollViewer)scroll.Element;
                double targetA = scroll.Offset;
                Element changed = Content(1, modern: false, s => scroll = s);
                root = reconciler.Reconcile(element, changed, root, () => { });
                var block = (RichTextBlock)viewerA.Content;
                Reconciler.CancelInlineUiExtentPin(block);
                var children = Children(block);
                foreach (var child in children) child.Height = 0;
                block.InvalidateMeasure();
                bool clamped = await Harness.WaitFor(() => viewerA.VerticalOffset < targetA - 10
                    && viewerA.ScrollableHeight < targetA - 10, maxPasses: 30);
                H.Check("Issue718_TenantA_RealClamp", clamped);
                if (!clamped) return;
                foreach (var child in children) child.Height = 180;
                block.InvalidateMeasure();
                viewerA.UpdateLayout();
                // Queue an actual ChangeView through the production algorithm, then
                // unmount/rent/rearm synchronously before yielding to the dispatcher.
                var stateA = State(viewerA);
                Evaluate(stateA, viewerA.DispatcherQueue, () => (viewerA.VerticalOffset, viewerA.ScrollableHeight),
                    target => viewerA.ChangeView(null, target, null, disableAnimation: true));
                H.Check("Issue718_TenantA_RestorePendingBeforeReturn", stateA.RestorePending);
                if (!stateA.RestorePending) return;
                H.Window.Content = null;
                reconciler.UnmountAndPool(root!);
                root = null;
                element = Content(0, modern: false, s => scroll = s);
                root = reconciler.Mount(element, () => { });
                H.Window.Content = root;
                var viewerB = (ScrollViewer)scroll.Element;
                H.Check("Issue718_TenantB_UsesSameNativeViewer", ReferenceEquals(viewerA, viewerB));
                viewerB.UpdateLayout();
                changed = Content(1, modern: false, s => scroll = s);
                root = reconciler.Reconcile(element, changed, root, () => { });
                const double targetB = 200;
                viewerB.ChangeView(null, targetB, null, disableAnimation: true);
                await Harness.WaitFor(() => Math.Abs(viewerB.VerticalOffset - targetB) <= 2, maxPasses: 40);
                for (int i = 0; i < 4; i++) await Harness.Render();
                H.Check("Issue718_TenantB_NoOldOffsetReplay", Math.Abs(viewerB.VerticalOffset - targetB) <= 2
                    && Math.Abs(viewerB.VerticalOffset - targetA) > 100);
                Console.WriteLine($"# Issue718 real renters: A={targetA:F2}, B={targetB:F2}, actual={viewerB.VerticalOffset:F2}");
            }
            finally
            {
                H.Window.Content = null;
                if (root is not null) reconciler.UnmountAndPool(root);
                H.Window.Content = saved;
            }
        }
    }
    internal sealed class RearmDeadline(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var scene = await Scene.Create(H, modern: false);
            scene.Scroll.Arm(scene.Host.Reconciler);
            var state = scene.Scroll.Anchor;
            var timeout = Reconciler.ScrollAnchorTimeout;
            await Task.Delay(timeout * 0.75);
            scene.Mutate();
            await scene.Host.WaitForIdleAsync();
            long generation = state.Generation;
            await Task.Delay(timeout * 0.5);
            H.Check("Issue718_Deadline_RearmOutlivesOldDeadline", state.Armed
                && state.Generation == generation);
            await Task.Delay(timeout * 0.65);
            bool current = Reconciler.IsCurrentScrollAnchorArm(state, generation);
            H.Check("Issue718_Deadline_LatestArmAlsoExpires", !current && !state.Armed);
            // Pre-clamp budget exhaustion leaves intent intact. NaN proves expiry.
            H.Check("Issue718_Deadline_ExpiredIntentForgotten", double.IsNaN(state.Intended));
            state.Intended = 0;
            state.Armed = true;
            state.ArmedAt = 0;
            scene.Scroll.Arm(scene.Host.Reconciler);
            H.Check("Issue718_Deadline_ExpiredArmUsesCurrentPosition", Math.Abs(state.Intended - scene.Scroll.Offset) <= 2);
        }
    }

    internal sealed class CommittedScrollWins(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var scene = await Scene.Create(H, modern: false);
            scene.Scroll.Arm(scene.Host.Reconciler);
            var state = scene.Scroll.Anchor;
            state.Intended = 300;
            double offset = 0, applied = double.NaN;
            Evaluate(state, scene.Scroll.Element.DispatcherQueue, () => (offset, 1000), target => { offset = target; applied = target; });
            // A committed user event arrives after enqueue and before apply.
            Reconciler.RecordCommittedOffset(state, 150, 1000);
            await Task.Delay(50);
            H.Check("Issue718_DeferredRestore_HonorsLatestCommittedScroll", applied == 150);
        }
    }
    // Issue #1935: a ScrollView offset moves only when the compositor reports back,
    // and the compositor may clamp a ScrollTo against stale bounds. The restore must
    // wait for each ScrollTo to complete instead of re-reading the old offset and
    // spending its attempt budget before anything has been processed.
    internal sealed class ScrollViewRetryOnCompletion(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            var state = new Reconciler.RichTextScrollAnchorState
            {
                Armed = true,
                ArmedAt = Stopwatch.GetTimestamp(),
                Intended = 300,
                LastScrollableHeight = 1000,
            };
            double offset = 0;
            var issued = new List<double>();
            int lastId = 40;
            Func<(double offset, double scrollableHeight)> read = () => (offset, 1000);
            Func<double, int> scrollTo = target => { issued.Add(target); return ++lastId; };
            Reconciler.EvaluateScrollViewRestore(state, read, queue, scrollTo);
            for (int i = 0; i < 3; i++) await Harness.Render();
            H.Check("Issue718_ScrollViewRetry_OneScrollToUntilCompleted", issued.Count == 1
                && state.RestorePending && state.Armed);
            // Layout passes while that ScrollTo is in flight must not issue another.
            Reconciler.EvaluateScrollViewRestore(state, read, queue, scrollTo);
            await Harness.Render();
            H.Check("Issue718_ScrollViewRetry_LayoutWaitsForCompletion", issued.Count == 1);
            Reconciler.OnScrollViewRestoreCompleted(state, lastId - 1, read, queue, scrollTo);
            await Harness.Render();
            H.Check("Issue718_ScrollViewRetry_IgnoresOtherCompletion", issued.Count == 1 && state.RestorePending);
            // Stale bounds stopped the attempt partway: it completed short of the intent.
            offset = 180;
            Reconciler.OnScrollViewRestoreCompleted(state, lastId, read, queue, scrollTo);
            await Harness.Render();
            H.Check("Issue718_ScrollViewRetry_RetriesClampedAttempt", issued.Count == 2
                && Math.Abs(issued[1] - 300) < 0.001 && state.RestorePending);
            // A rearm supersedes the pending attempt. Its late completion must not
            // release the new arm's queued restore and issue a second ScrollTo.
            int staleId = lastId;
            Reconciler.ArmScrollAnchor(state, offset, 1000);
            Reconciler.EvaluateScrollViewRestore(state, read, queue, scrollTo);
            Reconciler.OnScrollViewRestoreCompleted(state, staleId, read, queue, scrollTo);
            for (int i = 0; i < 3; i++) await Harness.Render();
            H.Check("Issue718_ScrollViewRetry_StaleCompletionAfterRearmIgnored", issued.Count == 3
                && state.RestorePending && Math.Abs(state.Intended - 300) < 0.001);
            offset = 300;
            Reconciler.OnScrollViewRestoreCompleted(state, lastId, read, queue, scrollTo);
            await Harness.Render();
            H.Check("Issue718_ScrollViewRetry_ReleasesOnceLanded", issued.Count == 3
                && !state.Armed && !state.RestorePending && Math.Abs(state.Intended - 300) < 0.001);
            // A gesture interrupts a pending attempt, and its completion can queue
            // another before the gesture's first offset arrives. Interaction must
            // drop that queued attempt rather than scroll against the user.
            Reconciler.ArmScrollAnchor(state, 300, 1000);
            offset = 0;
            Reconciler.EvaluateScrollViewRestore(state, read, queue, scrollTo);
            H.Check("Issue718_ScrollViewRetry_AttemptQueuedBeforeInteraction", state.RestorePending);
            Reconciler.OnScrollViewInteractionStarted(state);
            for (int i = 0; i < 3; i++) await Harness.Render();
            H.Check("Issue718_ScrollViewRetry_InteractionDropsQueuedAttempt", issued.Count == 3
                && !state.Armed && !state.RestorePending);
        }
    }

    internal sealed class SupersededRetry(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var scene = await Scene.Create(H, modern: false);
            scene.Scroll.Arm(scene.Host.Reconciler);
            var state = scene.Scroll.Anchor;
            state.Intended = 300;
            int oldReads = 0, oldWrites = 0;
            double offset = 0;
            var queue = scene.Scroll.Element.DispatcherQueue;
            Evaluate(state, queue, () => { oldReads++; return (offset, 1000); }, target => { oldWrites++; offset = target; });
            // The first write is valid. This Normal callback rearms before its Low
            // self-retry, which must not inspect or mutate the new round of state.
            queue.TryEnqueue(() => scene.Scroll.Arm(scene.Host.Reconciler));
            await Task.Delay(50);
            H.Check("Issue718_Retry_OriginalWriteRan", oldWrites == 1);
            H.Check("Issue718_Retry_OldReadNotReplayedAfterRearm", oldReads == 1);
        }
    }
}
