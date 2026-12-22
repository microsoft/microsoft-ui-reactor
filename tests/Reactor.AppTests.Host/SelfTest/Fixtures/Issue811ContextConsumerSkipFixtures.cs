using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Reactor.Hooks;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #811 — a reference-stable child subtree that consumes context must still
/// re-render when the provided context value changes.
///
/// The reproducer is intentionally minimal: a parent owns internal interactive
/// state, provides it via <c>.Provide(...)</c>, and re-emits the SAME overlay
/// element instance on every render. The overlay consumes that context to derive
/// both visible text and a click action. If child-skip short-circuits before the
/// reconciler descends into the consumer, the label stays stale and the click path
/// keeps dispatching the old action shape.
/// </summary>
internal static class Issue811ContextConsumerSkipFixtures
{
    private static readonly Context<bool> InteractiveCtx = new(true);

    private sealed class Probe
    {
        public int RenderCount;
        public string? LastAction;
    }

    private sealed record OverlayProps(Probe Probe);

    private sealed class OverlayConsumer : Component<OverlayProps>
    {
        public override Element Render()
        {
            Props.Probe.RenderCount++;
            bool interactive = UseContext(InteractiveCtx);

            return VStack(
                TextBlock(interactive ? "Lock interactivity" : "Unlock interactivity"),
                Button("Invoke overlay action", () =>
                    Props.Probe.LastAction = interactive ? "lock" : "unlock"));
        }
    }

    internal sealed class ReferenceStableChildSkip_ContextConsumerRerenders(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var stableOverlay = Component<OverlayConsumer, OverlayProps>(new OverlayProps(probe));

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (interactive, setInteractive) = ctx.UseState(true);

                return VStack(
                        TextBlock(interactive ? "surface:on" : "surface:off"),
                        Button("Toggle interactive", () => setInteractive(!interactive)),
                        stableOverlay)
                    .Provide(InteractiveCtx, interactive);
            });

            await Harness.Render();

            H.Check("Issue811_Mount_SurfaceOn", H.FindText("surface:on") is not null);
            H.Check("Issue811_Mount_LabelLock", H.FindText("Lock interactivity") is not null);
            H.Check("Issue811_Mount_OverlayRenderedOnce", probe.RenderCount == 1);

            H.ClickButton("Toggle interactive");
            await Harness.Render();

            H.Check("Issue811_Toggle_SurfaceOff", H.FindText("surface:off") is not null);
            H.Check("Issue811_Toggle_LabelUpdated", H.FindText("Unlock interactivity") is not null);
            H.Check("Issue811_Toggle_OverlayRerendered", probe.RenderCount >= 2);

            H.ClickButton("Invoke overlay action");
            await Harness.Render();

            H.Check("Issue811_ActionUsesCurrentContext", probe.LastAction == "unlock");
            H.Check("Issue811_ActionDidNotUseStaleContext", probe.LastAction != "lock");
        }
    }

    internal sealed class KeyedReferenceStableChildSkip_ContextConsumerRerenders(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var stableOverlay = Component<OverlayConsumer, OverlayProps>(new OverlayProps(probe))
                .WithKey("overlay");

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (interactive, setInteractive) = ctx.UseState(true);

                return VStack(
                        stableOverlay,
                        TextBlock(interactive ? "keyed-surface:on" : "keyed-surface:off")
                            .WithKey("surface"),
                        Button("Toggle keyed interactive", () => setInteractive(!interactive))
                            .WithKey("toggle"))
                    .Provide(InteractiveCtx, interactive);
            });

            await Harness.Render();

            H.Check("Issue811_Keyed_Mount_LabelLock", H.FindText("Lock interactivity") is not null);
            H.Check("Issue811_Keyed_Mount_OverlayRenderedOnce", probe.RenderCount == 1);

            H.ClickButton("Toggle keyed interactive");
            await Harness.Render();

            H.Check("Issue811_Keyed_Toggle_SurfaceOff", H.FindText("keyed-surface:off") is not null);
            H.Check("Issue811_Keyed_Toggle_LabelUpdated", H.FindText("Unlock interactivity") is not null);
            H.Check("Issue811_Keyed_Toggle_OverlayRerendered", probe.RenderCount >= 2);

            H.ClickButton("Invoke overlay action");
            await Harness.Render();

            H.Check("Issue811_Keyed_ActionUsesCurrentContext", probe.LastAction == "unlock");
        }
    }

    internal sealed class HintedRange_ContextConsumerRerenders(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (interactive, setInteractive) = ctx.UseState(true);
                var (values, setValues) = ctx.UseState(new[] { 0, 0 });
                var (changed, setChanged) = ctx.UseState(Array.Empty<int>());
                var cells = ctx.UseMemoCellsByIndex(
                    values,
                    changed,
                    (item, index) => index == 0
                        ? Component<OverlayConsumer, OverlayProps>(new OverlayProps(probe))
                        : TextBlock($"hint-cell:{item}"));

                return VStack(
                        Button("Toggle hinted interactive", () =>
                        {
                            setInteractive(!interactive);
                            setChanged(new[] { 1 });
                            setValues(new[] { values[0], values[1] + 1 });
                        }),
                        VStack(cells))
                    .Provide(InteractiveCtx, interactive);
            });

            await Harness.Render();

            H.Check("Issue811_Hint_Mount_LabelLock", H.FindText("Lock interactivity") is not null);
            H.Check("Issue811_Hint_Mount_OverlayRenderedOnce", probe.RenderCount == 1);

            H.ClickButton("Toggle hinted interactive");
            await Harness.Render();

            H.Check("Issue811_Hint_ChangedCellUpdated", H.FindText("hint-cell:1") is not null);
            H.Check("Issue811_Hint_LabelUpdated", H.FindText("Unlock interactivity") is not null);
            H.Check("Issue811_Hint_OverlayRerendered", probe.RenderCount >= 2);
        }
    }

    internal sealed class SplitViewPane_ContextConsumerRerenders(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            // Reference-stable SplitView instance re-emitted every render, with the
            // consumer hosted in its Pane slot — a named-slot host the subtree walk
            // must descend into (issue #811 follow-up: SplitView traversal coverage).
            var stableSplit = SplitView(
                pane: Component<OverlayConsumer, OverlayProps>(new OverlayProps(probe)),
                content: TextBlock("split-content"));

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (interactive, setInteractive) = ctx.UseState(true);

                return VStack(
                        Button("Toggle split interactive", () => setInteractive(!interactive)),
                        stableSplit)
                    .Provide(InteractiveCtx, interactive);
            });

            await Harness.Render();

            H.Check("Issue811_Split_Mount_OverlayRenderedOnce", probe.RenderCount == 1);

            H.ClickButton("Toggle split interactive");
            await Harness.Render();

            // Before the traversal fix the Pane consumer stayed at RenderCount 1
            // because the walk never reached SplitView.Pane behind the stable skip.
            H.Check("Issue811_Split_Toggle_PaneConsumerRerendered", probe.RenderCount >= 2);
        }
    }

    internal sealed class SplitViewContent_ContextConsumerRerenders(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            // Consumer in the Content slot (the other SplitView named slot) with a
            // simple pane — guards the Content visit in the traversal arm, which the
            // Pane fixture alone would not catch if the Content leg regressed.
            var stableSplit = SplitView(
                pane: TextBlock("split-pane"),
                content: Component<OverlayConsumer, OverlayProps>(new OverlayProps(probe)));

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (interactive, setInteractive) = ctx.UseState(true);

                return VStack(
                        Button("Toggle split-content interactive", () => setInteractive(!interactive)),
                        stableSplit)
                    .Provide(InteractiveCtx, interactive);
            });

            await Harness.Render();

            H.Check("Issue811_SplitContent_Mount_LabelLock", H.FindText("Lock interactivity") is not null);
            H.Check("Issue811_SplitContent_Mount_OverlayRenderedOnce", probe.RenderCount == 1);

            H.ClickButton("Toggle split-content interactive");
            await Harness.Render();

            H.Check("Issue811_SplitContent_Toggle_LabelUpdated", H.FindText("Unlock interactivity") is not null);
            H.Check("Issue811_SplitContent_Toggle_ContentConsumerRerendered", probe.RenderCount >= 2);
        }
    }

    internal sealed class ViewboxNested_ContextConsumerRerenders(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            // Consumer nested inside a reference-stable Viewbox (a single-content host
            // that is a FrameworkElement, not a ContentControl) — exercises both the
            // Viewbox traversal arm and the recursive descent.
            var stableViewbox = Viewbox(Component<OverlayConsumer, OverlayProps>(new OverlayProps(probe)));

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (interactive, setInteractive) = ctx.UseState(true);

                return VStack(
                        Button("Toggle viewbox interactive", () => setInteractive(!interactive)),
                        stableViewbox)
                    .Provide(InteractiveCtx, interactive);
            });

            await Harness.Render();

            H.Check("Issue811_Viewbox_Mount_LabelLock", H.FindText("Lock interactivity") is not null);
            H.Check("Issue811_Viewbox_Mount_OverlayRenderedOnce", probe.RenderCount == 1);

            H.ClickButton("Toggle viewbox interactive");
            await Harness.Render();

            H.Check("Issue811_Viewbox_Toggle_LabelUpdated", H.FindText("Unlock interactivity") is not null);
            H.Check("Issue811_Viewbox_Toggle_NestedConsumerRerendered", probe.RenderCount >= 2);
        }
    }

    internal sealed class ActiveButUnchangedContext_StillSkips(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var stableOverlay = Component<OverlayConsumer, OverlayProps>(new OverlayProps(probe));

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                // A provider is active every render, but its value never changes.
                var (tick, setTick) = ctx.UseState(0);

                return VStack(
                        TextBlock($"tick:{tick}"),
                        Button("Bump tick", () => setTick(tick + 1)),
                        stableOverlay)
                    .Provide(InteractiveCtx, true);
            });

            await Harness.Render();

            H.Check("Issue811_Negative_Mount_OverlayRenderedOnce", probe.RenderCount == 1);

            // Re-render from unrelated state. A provider is on the stack, but no
            // provided value changed, so the reference-stable consumer must still
            // be skipped — the gate must not regress into over-rendering.
            H.ClickButton("Bump tick");
            await Harness.Render();

            H.Check("Issue811_Negative_TickUpdated", H.FindText("tick:1") is not null);
            H.Check("Issue811_Negative_OverlayNotRerendered", probe.RenderCount == 1);
        }
    }

    // ── Issue #1920: skip checks run only when a provider on the path changed ──

    private static readonly Context<int> CountCtx = new(0);

    private sealed record CountProps(Probe Probe, string Label);

    private sealed class CountConsumer : Component<CountProps>
    {
        public override Element Render()
        {
            Props.Probe.RenderCount++;
            return TextBlock($"{Props.Label}:{UseContext(CountCtx)}");
        }
    }

    /// <summary>
    /// Mounts <c>VStack(TextBlock(n), stable).Provide(CountCtx, provided(n))</c>, bumps
    /// <c>n</c> once and returns how many elements took the full Update path in that pass.
    /// </summary>
    private static async Task<int> ModifiedOnBump(Harness h, Element stable, Func<int, int> provided, Element? sibling = null)
    {
        var host = h.CreateHost();
        Action? bump = null;
        host.Mount(ctx =>
        {
            var (n, setN) = ctx.UseState(0);
            bump = () => setN(n + 1);
            return VStack(TextBlock($"n:{n}"), sibling ?? Empty(), stable).Provide(CountCtx, provided(n));
        });
        await Harness.Render();
        int before = host.Reconciler.DebugUIElementsModified;
        bump!();
        await Harness.Render();
        return host.Reconciler.DebugUIElementsModified - before;
    }

    /// <summary>
    /// A provider is active but unchanged, and a reference-stable child holds a descendant that
    /// overrides the context for a consumer below it. The walk below a skipped child doesn't
    /// push the providers it passes, so it used to compare that consumer against the outer
    /// value and send the child through the full Update path every pass. With no provider
    /// change on the path the walk doesn't run at all, and the child skips like one with no
    /// override.
    /// </summary>
    internal sealed class Issue1920_UnchangedProvider_OverridingChildSkips(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var plainProbe = new Probe();
            int plain = await ModifiedOnBump(H,
                Border(Border(Component<CountConsumer, CountProps>(new CountProps(plainProbe, "plain")))),
                _ => 7);

            var overrideProbe = new Probe();
            int overriding = await ModifiedOnBump(H,
                Border(Border(Component<CountConsumer, CountProps>(new CountProps(overrideProbe, "own"))).Provide(CountCtx, -1)),
                _ => 7);

            H.Check("Issue1920_Unchanged_ConsumersNotRerendered",
                plainProbe.RenderCount == 1 && overrideProbe.RenderCount == 1,
                $"plain={plainProbe.RenderCount} own={overrideProbe.RenderCount}");
            H.Check("Issue1920_Unchanged_OverridingChildSkipped", plain > 0 && overriding == plain,
                $"modified: plain={plain} overriding={overriding}");
            H.Check("Issue1920_Unchanged_OverrideStillApplied", H.FindText("own:-1") is not null);
        }
    }

    /// <summary>
    /// The provided value changes, but a reference-stable child overrides it for its own
    /// consumer. The skip check pushes the child's own values before looking below it, so the
    /// child is skipped (its consumer reads the override, which did not change) while a
    /// consumer outside the override re-renders.
    /// </summary>
    internal sealed class Issue1920_ChangedProvider_OverridingChildSkips(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var noConsumer = await ModifiedOnBump(H,
                Border(TextBlock("no consumer")).Provide(CountCtx, -1),
                n => n,
                Component<CountConsumer, CountProps>(new CountProps(new Probe(), "outerA")));

            var outerProbe = new Probe();
            var innerProbe = new Probe();
            var withConsumer = await ModifiedOnBump(H,
                Border(Component<CountConsumer, CountProps>(new CountProps(innerProbe, "inner"))).Provide(CountCtx, -1),
                n => n,
                Component<CountConsumer, CountProps>(new CountProps(outerProbe, "outerB")));

            H.Check("Issue1920_Changed_OuterConsumerRerendered",
                outerProbe.RenderCount == 2 && H.FindText("outerB:1") is not null,
                $"renders={outerProbe.RenderCount}");
            H.Check("Issue1920_Changed_OverriddenConsumerNotRerendered",
                innerProbe.RenderCount == 1 && H.FindText("inner:-1") is not null,
                $"renders={innerProbe.RenderCount}");
            H.Check("Issue1920_Changed_OverridingChildSkipped", withConsumer == noConsumer,
                $"modified: noConsumer={noConsumer} withConsumer={withConsumer}");
        }
    }

    private sealed record HandlerProvidedElement(int Value, Element Child) : Element;

    /// <summary>
    /// Provides <see cref="CountCtx"/> through <c>MountContext.PushContext</c> /
    /// <c>UpdateContext.PushContext</c> instead of <c>.Provide</c>.
    /// </summary>
    private sealed class HandlerProvidedHandler
        : Microsoft.UI.Reactor.Core.V1Protocol.IElementHandler<HandlerProvidedElement, Microsoft.UI.Xaml.Controls.Border>
    {
        public Microsoft.UI.Xaml.Controls.Border Mount(Microsoft.UI.Reactor.Core.V1Protocol.MountContext ctx, HandlerProvidedElement element)
        {
            using (ctx.PushContext(CountCtx, element.Value))
                return new Microsoft.UI.Xaml.Controls.Border { Child = ctx.MountChild(element.Child) };
        }

        public void Update(Microsoft.UI.Reactor.Core.V1Protocol.UpdateContext ctx, HandlerProvidedElement oldEl,
            HandlerProvidedElement newEl, Microsoft.UI.Xaml.Controls.Border control)
        {
            using (ctx.PushContext(CountCtx, newEl.Value))
            {
                var next = ctx.ReconcileChild(oldEl.Child, newEl.Child, control.Child);
                if (!ReferenceEquals(next, control.Child)) control.Child = next;
            }
        }
    }

    /// <summary>
    /// A handler-pushed value has no previous value to compare against, so it never enters a
    /// provider change. A reference-stable consumer below it must still see a new value.
    /// </summary>
    internal sealed class Issue1920_HandlerPushedContext_ConsumerRerenders(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var stableConsumer = Border(Component<CountConsumer, CountProps>(new CountProps(probe, "pushed")));
            var host = H.CreateHost();
            host.Reconciler.RegisterHandler<HandlerProvidedElement, Microsoft.UI.Xaml.Controls.Border>(new HandlerProvidedHandler());
            Action? bump = null;
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(1);
                bump = () => setN(n + 1);
                return VStack(TextBlock($"pushed-n:{n}"), new HandlerProvidedElement(n, stableConsumer));
            });
            await Harness.Render();

            H.Check("Issue1920_Pushed_Mount", H.FindText("pushed:1") is not null && probe.RenderCount == 1);

            bump!();
            await Harness.Render();

            H.Check("Issue1920_Pushed_PassRan", H.FindText("pushed-n:2") is not null);
            H.Check("Issue1920_Pushed_ConsumerSeesNewValue", H.FindText("pushed:2") is not null && probe.RenderCount == 2,
                $"renders={probe.RenderCount}");
        }
    }

    /// <summary>
    /// A provider above a caching NavigationHost changes while a page sits in the cache. The
    /// restored page missed that pass, so it must be rechecked when it comes back rather than
    /// keep the old value until the provider changes again.
    /// </summary>
    internal sealed class Issue1920_CachedNavigationPage_SeesProviderChangedWhileCached(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var stablePage = Border(Component<CountConsumer, CountProps>(new CountProps(probe, "navpage")));
            var nav = new Microsoft.UI.Reactor.Navigation.NavigationHandle<string>(
                new Microsoft.UI.Reactor.Navigation.NavigationStack<string>("a"));
            var host = H.CreateHost();
            Action? bump = null, tick = null;
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(1);
                var (t, setT) = ctx.UseState(0);
                bump = () => setN(n + 1);
                tick = () => setT(t + 1);
                return VStack(
                        TextBlock($"nav-tick:{t}"),
                        NavigationHost(nav, route => route == "a" ? stablePage : TextBlock("page-b")) with
                        {
                            Transition = Microsoft.UI.Reactor.Navigation.NavigationTransition.None,
                            CacheMode = Microsoft.UI.Reactor.Navigation.NavigationCacheMode.Enabled,
                        })
                    .Provide(CountCtx, n);
            });
            await Harness.Render();
            H.Check("Issue1920_NavCache_Mount", H.FindText("navpage:1") is not null);

            nav.Navigate("b");
            H.Check("Issue1920_NavCache_Navigated", await Harness.WaitFor(() =>
                H.FindText("page-b") is not null && H.FindText("navpage:1") is null));

            bump!();
            await Harness.Render();

            nav.GoBack();
            H.Check("Issue1920_NavCache_RestoredPageSeesNewValue",
                await Harness.WaitFor(() => H.FindText("navpage:2") is not null),
                $"renders={probe.RenderCount}");

            tick!();
            await Harness.Render();
            H.Check("Issue1920_NavCache_StaysCurrent",
                H.FindText("nav-tick:1") is not null && H.FindText("navpage:2") is not null);
        }
    }

    /// <summary>
    /// A provider changes while a lazy list defers refreshing its realized rows (as the data
    /// grid does mid-scroll). The list element is reference-stable, so later passes would skip
    /// it outright; the next pass, in which no provider changed, must still reach the rows that
    /// missed the change.
    /// </summary>
    internal sealed class Issue1920_DeferredRowRefresh_SeesProviderChange(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var stableRow = Border(Component<CountConsumer, CountProps>(new CountProps(probe, "lazyrow"))).WithKey("r");
            var items = new[] { "r" };
            var stableList = LazyVStack(items, static s => s, (_, _) => stableRow).Height(200);
            var host = H.CreateHost();
            Action? bump = null, tick = null;
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(1);
                var (t, setT) = ctx.UseState(0);
                bump = () => setN(n + 1);
                tick = () => setT(t + 1);
                return VStack(TextBlock($"lazy-tick:{t}"), stableList).Provide(CountCtx, n);
            });
            await Harness.Render();
            H.Check("Issue1920_Deferred_Mount", await Harness.WaitFor(() => H.FindText("lazyrow:1") is not null));

            var factory = H.FindControl<Microsoft.UI.Xaml.Controls.ItemsRepeater>(_ => true)?.ItemTemplate
                as Microsoft.UI.Reactor.Core.ElementFactory<string>;
            H.Check("Issue1920_Deferred_FactoryFound", factory is not null);
            if (factory is null) return;

            bool deferring = true;
            factory.ShouldSkipRefresh = () => deferring;
            bump!();
            await Harness.Render();
            H.Check("Issue1920_Deferred_RefreshWasSkipped", H.FindText("lazyrow:1") is not null,
                "the provider-change pass reached the row anyway, so this fixture no longer tests a deferred refresh");

            deferring = false;
            tick!();
            await Harness.Render();
            H.Check("Issue1920_Deferred_RetryPassRan", H.FindText("lazy-tick:1") is not null);
            H.Check("Issue1920_Deferred_RowSeesNewValue", H.FindText("lazyrow:2") is not null,
                $"renders={probe.RenderCount}");
        }
    }

    /// <summary>
    /// A deferred row refresh after a provider change whose rows consume nothing. No walk finds
    /// a stale consumer, so the host itself must decline its skip while pending, or the
    /// pending state (and with it every skip check in the app) would never clear. Disposing
    /// the host's reconciler also releases it.
    /// </summary>
    internal sealed class Issue1920_DeferredRowRefresh_ContextFreeRowsClearPending(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var items = new[] { "r" };
            var stableList = LazyVStack(items, static s => s, static (_, _) => TextBlock("plainrow")).Height(200);
            var host = H.CreateHost();
            Action? bump = null, tick = null;
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(1);
                var (t, setT) = ctx.UseState(0);
                bump = () => setN(n + 1);
                tick = () => setT(t + 1);
                return VStack(TextBlock($"plain-tick:{t}"), stableList).Provide(CountCtx, n);
            });
            await Harness.Render();
            H.Check("Issue1920_ContextFree_Mount", await Harness.WaitFor(() => H.FindText("plainrow") is not null));

            var factory = H.FindControl<Microsoft.UI.Xaml.Controls.ItemsRepeater>(_ => true)?.ItemTemplate
                as Microsoft.UI.Reactor.Core.ElementFactory<string>;
            var capture = (factory as Microsoft.UI.Reactor.Core.IContextCapturingFactory)?.ContextCapture;
            H.Check("Issue1920_ContextFree_HostCaptureFound", factory is not null && capture is not null);
            if (factory is null || capture is null) return;
            var reconciler = host.Reconciler;
            H.Check("Issue1920_ContextFree_ChecksOffAtRest", !reconciler.MayHaveChangedContext);

            bool deferring = true;
            factory.ShouldSkipRefresh = () => deferring;
            bump!();
            await Harness.Render();
            H.Check("Issue1920_ContextFree_PendingWhileDeferred", reconciler.MayHaveChangedContext
                && capture.PendingRowRefreshOwner is not null);

            deferring = false;
            tick!();
            await Harness.Render();
            H.Check("Issue1920_ContextFree_RetryPassRan", H.FindText("plain-tick:1") is not null);
            H.Check("Issue1920_ContextFree_PendingClearedAfterRefresh", !reconciler.MayHaveChangedContext
                && capture.PendingRowRefreshOwner is null);

            deferring = true;
            bump!();
            await Harness.Render();
            H.Check("Issue1920_ContextFree_PendingAgain", capture.PendingRowRefreshOwner is not null);
            host.Dispose();
            H.Check("Issue1920_ContextFree_DisposeReleasesPending", capture.PendingRowRefreshOwner is null
                && !reconciler.MayHaveChangedContext);
        }
    }

    private sealed record OptionalPushElement(int? Value, Element Child) : Element;

    /// <summary>Pushes <see cref="CountCtx"/> through the handler API only when a value is set.</summary>
    private sealed class OptionalPushHandler
        : Microsoft.UI.Reactor.Core.V1Protocol.IElementHandler<OptionalPushElement, Microsoft.UI.Xaml.Controls.Border>
    {
        public Microsoft.UI.Xaml.Controls.Border Mount(Microsoft.UI.Reactor.Core.V1Protocol.MountContext ctx, OptionalPushElement element)
        {
            using (element.Value is { } v ? ctx.PushContext(CountCtx, v) : null)
                return new Microsoft.UI.Xaml.Controls.Border { Child = ctx.MountChild(element.Child) };
        }

        public void Update(Microsoft.UI.Reactor.Core.V1Protocol.UpdateContext ctx, OptionalPushElement oldEl,
            OptionalPushElement newEl, Microsoft.UI.Xaml.Controls.Border control)
        {
            using (newEl.Value is { } v ? ctx.PushContext(CountCtx, v) : null)
            {
                var next = ctx.ReconcileChild(oldEl.Child, newEl.Child, control.Child);
                if (!ReferenceEquals(next, control.Child)) control.Child = next;
            }
        }
    }

    /// <summary>
    /// A handler stops pushing its override under an unchanged outer <c>.Provide</c>. Nothing on
    /// the path changed through <c>.Provide</c>, but the reference-stable consumer below must fall
    /// back to the outer value. With <paramref name="inFlyout"/> the handler is the target of a
    /// <c>Flyout</c> decorator that shares its control and pushes nothing itself.
    /// </summary>
    internal sealed class Issue1920_HandlerStopsPushing_ConsumerSeesOuterValue(Harness h, bool inFlyout = false)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            string name = inFlyout ? "Issue1920_DroppedInFlyout" : "Issue1920_Dropped";
            string label = inFlyout ? "flyoutdropped" : "dropped";
            var probe = new Probe();
            var stableConsumer = Border(Component<CountConsumer, CountProps>(new CountProps(probe, label)));
            var host = H.CreateHost();
            host.Reconciler.RegisterHandler<OptionalPushElement, Microsoft.UI.Xaml.Controls.Border>(new OptionalPushHandler());
            Action? drop = null;
            host.Mount(ctx =>
            {
                var (pushing, setPushing) = ctx.UseState(true);
                drop = () => setPushing(false);
                Element target = new OptionalPushElement(pushing ? 5 : null, stableConsumer);
                if (inFlyout) target = Flyout(target, TextBlock("flyout-content"));
                return VStack(TextBlock($"{label}-pushing:{pushing}"), target).Provide(CountCtx, 1);
            });
            await Harness.Render();
            H.Check(name + "_Mount", H.FindText($"{label}:5") is not null);

            drop!();
            await Harness.Render();
            H.Check(name + "_PassRan", H.FindText($"{label}-pushing:False") is not null);
            H.Check(name + "_ConsumerSeesOuterValue", H.FindText($"{label}:1") is not null,
                $"renders={probe.RenderCount}");
        }
    }

    /// <summary>
    /// A handler-pushed value changes while a lazy list below it defers its row refresh. The
    /// handler element is reused on the next pass (custom elements only skip when
    /// reference-equal), so only the pending row refresh can bring that pass back down to the
    /// rows.
    /// </summary>
    internal sealed class Issue1920_HandlerPushedChange_DeferredRowsCatchUp(Harness h)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var stableRow = Border(Component<CountConsumer, CountProps>(new CountProps(probe, "pushrow"))).WithKey("r");
            var stableList = LazyVStack(new[] { "r" }, static s => s, (_, _) => stableRow).Height(200);
            var host = H.CreateHost();
            host.Reconciler.RegisterHandler<HandlerProvidedElement, Microsoft.UI.Xaml.Controls.Border>(new HandlerProvidedHandler());
            Action? bump = null, tick = null;
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(1);
                var (t, setT) = ctx.UseState(0);
                bump = () => setN(n + 1);
                tick = () => setT(t + 1);
                var provided = ctx.UseMemo(() => new HandlerProvidedElement(n, stableList), n);
                return VStack(TextBlock($"push-tick:{t}"), provided);
            });
            await Harness.Render();
            H.Check("Issue1920_PushDeferred_Mount", await Harness.WaitFor(() => H.FindText("pushrow:1") is not null));

            var factory = H.FindControl<Microsoft.UI.Xaml.Controls.ItemsRepeater>(_ => true)?.ItemTemplate
                as Microsoft.UI.Reactor.Core.ElementFactory<string>;
            H.Check("Issue1920_PushDeferred_FactoryFound", factory is not null);
            if (factory is null) return;

            bool deferring = true;
            factory.ShouldSkipRefresh = () => deferring;
            bump!();
            await Harness.Render();
            H.Check("Issue1920_PushDeferred_RefreshWasSkipped", H.FindText("pushrow:1") is not null);

            deferring = false;
            tick!();
            await Harness.Render();
            H.Check("Issue1920_PushDeferred_RetryPassRan", H.FindText("push-tick:1") is not null);
            H.Check("Issue1920_PushDeferred_RowSeesNewValue", H.FindText("pushrow:2") is not null,
                $"renders={probe.RenderCount}");
        }
    }

    /// <summary>Holds the guard flag for <see cref="GuardedPage"/>.</summary>
    private sealed class NavGuard { public bool Cancel; }

    private sealed record GuardedPageProps(Element Content, NavGuard Guard);

    /// <summary>A navigation page whose <c>onNavigatingTo</c> guard cancels while <see cref="NavGuard.Cancel"/> is set.</summary>
    private sealed class GuardedPage : Component<GuardedPageProps>
    {
        public override Element Render()
        {
            UseNavigationLifecycle(onNavigatingTo: ctx => { if (Props.Guard.Cancel) ctx.Cancel(); });
            return Props.Content;
        }
    }

    /// <summary>
    /// A page holding a list whose row refresh is pending goes into the navigation cache. While
    /// it is cached it doesn't keep skip checks on for the rest of the app. When it comes back
    /// the restore itself reaches its rows, with no further pass needed. With
    /// <paramref name="cancelRestore"/>, the page's <c>onNavigatingTo</c> rejects the restore,
    /// so the page goes back into the cache and its pending rows are set aside again.
    /// </summary>
    internal sealed class Issue1920_CachedPagePendingRows_SuspendedAndResumed(Harness h, bool cancelRestore = false)
        : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            string name = cancelRestore ? "Issue1920_CachedPendingCancelled" : "Issue1920_CachedPending";
            string label = cancelRestore ? "cancelrow" : "cachedrow";
            var probe = new Probe();
            var guard = new NavGuard();
            var stableRow = Border(Component<CountConsumer, CountProps>(new CountProps(probe, label))).WithKey("r");
            var stableList = LazyVStack(new[] { "r" }, static s => s, (_, _) => stableRow).Height(200);
            var stablePage = Component<GuardedPage, GuardedPageProps>(new GuardedPageProps(stableList, guard));
            var nav = new Microsoft.UI.Reactor.Navigation.NavigationHandle<string>(
                new Microsoft.UI.Reactor.Navigation.NavigationStack<string>("a"));
            var host = H.CreateHost();
            Action? bump = null;
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(1);
                bump = () => setN(n + 1);
                return VStack(
                        NavigationHost(nav, route => route == "a" ? stablePage : TextBlock(label + "-page-b")) with
                        {
                            Transition = Microsoft.UI.Reactor.Navigation.NavigationTransition.None,
                            CacheMode = Microsoft.UI.Reactor.Navigation.NavigationCacheMode.Enabled,
                        })
                    .Provide(CountCtx, n);
            });
            await Harness.Render();
            H.Check(name + "_Mount", await Harness.WaitFor(() => H.FindText(label + ":1") is not null));

            var factory = H.FindControl<Microsoft.UI.Xaml.Controls.ItemsRepeater>(_ => true)?.ItemTemplate
                as Microsoft.UI.Reactor.Core.ElementFactory<string>;
            H.Check(name + "_FactoryFound", factory is not null);
            if (factory is null) return;
            var reconciler = host.Reconciler;

            bool deferring = true;
            factory.ShouldSkipRefresh = () => deferring;
            bump!();
            await Harness.Render();
            H.Check(name + "_PendingBeforeNavigating", reconciler.MayHaveChangedContext);

            nav.Navigate("b");
            H.Check(name + "_Navigated", await Harness.WaitFor(() => H.FindText(label + "-page-b") is not null));
            H.Check(name + "_SuspendedWhileCached", await Harness.WaitFor(() => !reconciler.MayHaveChangedContext));

            // A cancelled restore keeps deferring, so its rows are still pending when the guard rejects it.
            deferring = cancelRestore;
            guard.Cancel = cancelRestore;
            nav.GoBack();
            await Harness.Render();
            if (cancelRestore)
            {
                H.Check(name + "_RestoreRejected", H.FindText(label + "-page-b") is not null);
                H.Check(name + "_PendingSetAsideAgain", !reconciler.MayHaveChangedContext);
                return;
            }
            H.Check(name + "_Restored", await Harness.WaitFor(() => H.FindText(label + "-page-b") is null));
            H.Check(name + "_RowSeesNewValue", H.FindText(label + ":2") is not null,
                $"renders={probe.RenderCount}");
            H.Check(name + "_ClearedAfterRefresh", !reconciler.MayHaveChangedContext);
        }
    }
}
