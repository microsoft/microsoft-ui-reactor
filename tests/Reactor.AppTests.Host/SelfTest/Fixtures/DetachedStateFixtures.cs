using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Reactor.Navigation;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1964: a component sets its own state while its control isn't under the root in the
/// visual tree (overlay content, a collapsed Expander, an unselected tab), and an element above it
/// is the same instance as in the previous render. The pass has to get through that element.
/// </summary>
internal static class DetachedStateFixtures
{
    private sealed class Probe
    {
        public int Renders;
        public Action<int>? Set;
        public WinUI.TextBlock? Text;
        public override string ToString() => $"shown={Text?.Text} renders={Renders}";
    }

    private sealed class Counter : Component<Probe>
    {
        public override Element Render()
        {
            var probe = Props;
            var (count, setCount) = UseState(0);
            probe.Set = setCount;
            probe.Renders++;
            return TextBlock($"count {count}").OnMount(fe => probe.Text = (WinUI.TextBlock)fe);
        }
    }

    private static Element Count(Probe probe) => Component<Counter, Probe>(probe);

    private static readonly (string Kind, Func<Element, Element> Host)[] s_overlays =
    [
        ("WithFlyout", static c => Border(TextBlock("anchor")).WithFlyout(c)),
        ("WithFlyoutOnButton", static c => Button("anchor").WithFlyout(ContentFlyout(c))),
        ("WithContextFlyout", static c => Border(TextBlock("anchor")).WithContextFlyout(c)),
        ("WithToolTip", static c => TextBlock("anchor").WithToolTip(c)),
        ("Flyout", static c => Flyout(Border(TextBlock("anchor")), c)),
        ("DropDownButton", static c => DropDownButton("anchor", c)),
        ("SplitButton", static c => SplitButton("anchor", flyout: c)),
        ("Popup", static c => Popup(c)),
        ("FlyoutInFlyout", static c => Border(TextBlock("anchor"))
            .WithFlyout(VStack(TextBlock("inner"), Border(TextBlock("inner anchor")).WithContextFlyout(c)))),
    ];

    // Sets the state and checks that the component shows it after `passes` passes. `untouched`
    // counts updates of a reused element that isn't on the way to the component.
    private static async Task Update(Harness h, ReactorHost host, string name, Probe probe, int value, int passes, Func<int>? untouched = null)
    {
        int ran = 0, misses = host.Reconciler.DebugScopedRenderMisses, renders = probe.Renders, before = untouched?.Invoke() ?? 0;
        host.OnRenderComplete = (_, _, _) => ran++;
        probe.Set!(value);
        await host.WaitForIdleAsync();
        host.OnRenderComplete = null;
        misses = host.Reconciler.DebugScopedRenderMisses - misses;
        int touched = (untouched?.Invoke() ?? 0) - before;
        h.Check(name, probe.Text?.Text == $"count {value}" && probe.Renders == renders + 1
            && ran == passes && misses == passes - 1 && touched == 0,
            $"{probe} (was {renders}) passes={ran} misses={misses} touched={touched}");
    }

    private static (WinUI.Flyout Flyout, FrameworkElement Anchor)? FindFlyout(Harness h)
    {
        foreach (var fe in h.FindAllControls<FrameworkElement>(static _ => true))
        {
            if ((Reconciler.GetFlyoutOnControl(fe) ?? fe.ContextFlyout) is WinUI.Flyout flyout) return (flyout, fe);
        }
        return null;
    }

    private static readonly (string Name, Func<RenderContext, Func<Element>, Element> Reuse)[] s_reuses =
    [
        ("Element", static (ctx, build) => ctx.UseMemo(build, Array.Empty<object>())),
        ("InComponent", static (_, build) => RenderEachTime(c => Border(c.UseMemo(build, Array.Empty<object>())))),
        ("KeyedMemo", static (_, build) => Memo("stable", build)),
    ];

    /// <summary>
    /// The control that holds the overlay is reused, with its overlay closed and then open. One pass
    /// delivers the update and goes only through the controls that lead to it.
    /// </summary>
    internal sealed class ReusedAnchor(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (reuseName, reuse) in s_reuses)
            foreach (var (kind, overlay) in s_overlays)
            {
                string name = $"DetachedState_{reuseName}_{kind}";
                var probe = new Probe();
                int siblingUpdates = 0;
                var host = H.CreateHost();
                host.Mount(ctx => VStack(reuse(ctx, () => VStack(
                    TextBlock("sibling").OnUpdateAdd(_ => siblingUpdates++),
                    Border(overlay(Count(probe)))))));
                await Harness.Render();
                await Update(H, host, $"{name}_Closed", probe, 1, passes: 1, () => siblingUpdates);
                await Update(H, host, $"{name}_ClosedAgain", probe, 2, passes: 1, () => siblingUpdates);
                if (reuseName != "Element" || kind is "WithToolTip" or "Popup" or "FlyoutInFlyout") continue;
                var found = FindFlyout(H);
                H.Check($"{name}_HasFlyout", found is not null);
                if (found is not var (flyout, anchor)) continue;

                // It closes again when another window takes the focus.
                bool opened = false;
                for (int attempt = 0; attempt < 3 && !opened; attempt++)
                {
                    flyout.ShowAt(anchor);
                    opened = await Harness.WaitFor(() => flyout.IsOpen && probe.Text is { IsLoaded: true });
                }
                H.Check($"{name}_Opened", opened && probe.Text!.Text == "count 2", $"opened={opened} {probe}");
                await Update(H, host, $"{name}_Open", probe, 3, passes: 1, () => siblingUpdates);
                flyout.Hide();
                await Harness.WaitFor(() => !flyout.IsOpen);
            }
        }
    }

    /// <summary>The holder of the overlay is rebuilt, and a component inside a closed flyout reuses what is between it and an inner one.</summary>
    internal sealed class ReusedBetweenComponents(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, between) in new (string, Func<Element, Element>)[]
            {
                ("Border", static c => Border(c)),
                ("PanelChild", static c => VStack(TextBlock("sibling"), Border(c))),
                ("ButtonContent", static c => Button(c)),
                ("InlineUI", static c => RichTextBlock([Paragraph(Run("text"), InlineUI(c))])),
            })
            {
                var probe = new Probe();
                var host = H.CreateHost();
                host.Mount(_ => Border(TextBlock("anchor")).WithFlyout(
                    RenderEachTime(outer => outer.UseMemo(() => between(Count(probe)), Array.Empty<object>()))));
                await Harness.Render();
                await Update(H, host, $"DetachedState_Between_{kind}", probe, 1, passes: 1);
            }
        }
    }

    /// <summary>A reused popup and dialog that are open while the state changes.</summary>
    internal sealed class OpenPopupAndDialog(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, build) in new (string, Func<Element, bool, Element>)[]
            {
                ("Popup", static (c, open) => Popup(c, isOpen: open)),
                ("Dialog", static (c, open) => ContentDialog("dialog", c, "OK") with { IsOpen = open }),
            })
            {
                var probe = new Probe();
                Action<bool>? setOpen = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (open, set) = ctx.UseState(false);
                    setOpen = set;
                    return VStack(ctx.UseMemo(() => Border(build(Count(probe), open)), open));
                });
                await Harness.Render();
                setOpen!(true);
                await host.WaitForIdleAsync();
                H.Check($"DetachedState_{kind}_Opened", await Harness.WaitFor(() => probe.Text is { IsLoaded: true }));
                await Update(H, host, $"DetachedState_{kind}_Open", probe, 1, passes: 1);
                setOpen!(false);
                await host.WaitForIdleAsync();
                await Harness.Render(300);
            }
        }
    }

    /// <summary>
    /// Reused content that its control hasn't put in the visual tree, with no overlay. The first pass
    /// misses it and the recovery finds it; later passes look there first. Then what it shows once
    /// visible. Reused elements beside it are left alone.
    /// </summary>
    internal sealed class ContentNotInVisualTree(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, build, reveal) in new (string, Func<Element, Element>, Action<Harness>?)[]
            {
                ("CollapsedExpander", static c => Expander("header", Border(c), isExpanded: false),
                    static h => h.FindControl<WinUI.Expander>(static _ => true)!.IsExpanded = true),
                ("UnselectedTab", static c => TabView(Tab("one", TextBlock("one")), Tab("two", Border(c))),
                    static h => h.FindControl<WinUI.TabView>(static _ => true)!.SelectedIndex = 1),
                ("UnselectedPivotItem", static c => Pivot(PivotItem("one", TextBlock("one")), PivotItem("two", Border(c))),
                    static h => h.FindControl<WinUI.Pivot>(static _ => true)!.SelectedIndex = 1),
                ("CollapsedScrollViewer", static c => Border(ScrollViewer(c)).Set(static b => b.Visibility = Visibility.Collapsed),
                    static h => h.FindControl<WinUI.Border>(static b => b.Visibility == Visibility.Collapsed)!.Visibility = Visibility.Visible),
                // The control with the flyout isn't in the visual tree either.
                ("FlyoutInCollapsedExpander", static c => Expander("header", Border(TextBlock("anchor")).WithFlyout(c), isExpanded: false), null),
            })
            {
                string name = $"DetachedState_{kind}";
                var probe = new Probe();
                var host = H.CreateHost();
                int siblingUpdates = 0;
                host.Mount(ctx => VStack(ctx.UseMemo(() => VStack(
                    TextBlock("sibling").OnUpdateAdd(_ => siblingUpdates++), build(Count(probe))), Array.Empty<object>())));
                await Harness.Render();
                H.Check($"{name}_StartsDetached", probe.Text is { IsLoaded: false });
                await Update(H, host, $"{name}_First", probe, 1, passes: 2, () => siblingUpdates);
                await Update(H, host, $"{name}_Second", probe, 2, passes: 1, () => siblingUpdates);

                if (reveal is null) continue;
                reveal(H);
                bool shown = await Harness.WaitFor(() => probe.Text is { IsLoaded: true });
                H.Check($"{name}_Revealed", shown && probe.Text!.Text == "count 2", $"shown={shown} {probe}");
                await Update(H, host, $"{name}_Visible", probe, 3, passes: 1);
            }
        }
    }

    /// <summary>One batch with components in two flyouts of the same reused panel, one in a component of its own, and one in the visual tree.</summary>
    internal sealed class SeveralInOnePass(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            Probe[] probes = [new(), new(), new(), new()];
            var host = H.CreateHost();
            host.Mount(ctx => VStack(ctx.UseMemo(() => VStack(
                Border(TextBlock("one")).WithFlyout(Count(probes[0])),
                Button("two").WithFlyout(VStack(Count(probes[1]), Memo(_ => Border(Count(probes[2]))))),
                Border(Count(probes[3]))), Array.Empty<object>())));
            await Harness.Render();
            int passes = 0;
            host.OnRenderComplete = (_, _, _) => passes++;
            foreach (var probe in probes) probe.Set!(1);
            await host.WaitForIdleAsync();
            H.Check("DetachedState_SeveralInOnePass", passes == 1 && host.Reconciler.DebugScopedRenderMisses == 0
                && probes.All(static p => p is { Text.Text: "count 1", Renders: 2 }),
                $"passes={passes} misses={host.Reconciler.DebugScopedRenderMisses} {string.Join(" | ", probes.AsEnumerable())}");
        }
    }

    private sealed record OpaqueHostElement(Element Child, bool Reconciles = true, WinUI.Panel? Elsewhere = null) : Element;

    // Declares no children strategy, so nothing but its own update knows it has a child. Puts it in
    // another panel when given one.
    private sealed class OpaqueHostHandler : IElementHandler<OpaqueHostElement, WinUI.InfoBar>
    {
        public WinUI.InfoBar Mount(MountContext ctx, OpaqueHostElement element)
        {
            var child = ctx.MountChild(element.Child)!;
            element.Elsewhere?.Children.Add(child);
            return new() { Content = element.Elsewhere is null ? child : null, Tag = child };
        }

        public void Update(UpdateContext ctx, OpaqueHostElement oldEl, OpaqueHostElement newEl, WinUI.InfoBar control)
        {
            if (newEl.Reconciles) ctx.ReconcileChild(oldEl.Child, newEl.Child, (UIElement)control.Tag);
        }
    }

    private static ReactorHost CreateOpaqueHost(Harness h)
    {
        var host = h.CreateHost();
        host.Reconciler.RegisterHandler<OpaqueHostElement, WinUI.InfoBar>(new OpaqueHostHandler());
        return host;
    }

    /// <summary>
    /// A custom control whose child only its own update knows about. The search can't find the
    /// component, so the pass visits everything in the outputs above it, but not in other
    /// components. When that doesn't reach it either, later passes leave those outputs alone.
    /// </summary>
    internal sealed class ChildOnlyItsHandlerKnows(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (bool reconciles in new[] { true, false })
            {
                var probe = new Probe();
                int siblingUpdates = 0, otherUpdates = 0;
                var host = CreateOpaqueHost(H);
                host.Mount(ctx => VStack(ctx.UseMemo(() => VStack(
                    TextBlock("sibling").OnUpdateAdd(_ => siblingUpdates++),
                    Memo(_ => VStack(TextBlock("other").OnUpdateAdd(_ => otherUpdates++))),
                    Border(TextBlock("anchor")).WithFlyout(new OpaqueHostElement(Border(Count(probe)), reconciles))),
                    Array.Empty<object>())));
                await Harness.Render();
                if (reconciles)
                {
                    await Update(H, host, "DetachedState_Opaque_Recovered", probe, 1, passes: 2, () => otherUpdates);
                    await Update(H, host, "DetachedState_Opaque_Again", probe, 2, passes: 1, () => otherUpdates);
                    H.Check("DetachedState_Opaque_OutputVisited", siblingUpdates == 2, $"sibling={siblingUpdates}");
                    continue;
                }
                for (int value = 1; value <= 3; value++)
                {
                    probe.Set!(value);
                    await host.WaitForIdleAsync();
                }
                H.Check("DetachedState_Opaque_UnreachableVisitedOnce",
                    probe.Renders == 1 && siblingUpdates == 1 && otherUpdates == 0 && host.Reconciler.DebugScopedRenderMisses == 3,
                    $"{probe} sibling={siblingUpdates} other={otherUpdates} misses={host.Reconciler.DebugScopedRenderMisses}");
            }
        }
    }

    /// <summary>
    /// A component the search gave up on is looked for again once an output above it changed: here
    /// the custom control starts to update its child, whose own element stays the same.
    /// </summary>
    internal sealed class FoundAgainAfterGivingUp(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (bool inRoot in new[] { false, true })
            {
                string name = $"DetachedState_FoundAgain_{(inRoot ? "Root" : "Component")}";
                var probe = new Probe();
                Action<bool>? setReconciles = null;
                var host = CreateOpaqueHost(H);
                Element Page(RenderContext ctx)
                {
                    var (reconciles, set) = ctx.UseState(false);
                    setReconciles = set;
                    var child = ctx.UseMemo(() => Border(Count(probe)), Array.Empty<object>());
                    return Border(TextBlock("anchor")).WithFlyout(ctx.UseMemo(() => new OpaqueHostElement(child, reconciles), reconciles));
                }
                host.Mount(ctx => inRoot ? VStack(Page(ctx)) : VStack(Memo(Page)));
                await Harness.Render();
                for (int value = 1; value <= 2; value++)
                {
                    probe.Set!(value);
                    await host.WaitForIdleAsync();
                }
                H.Check($"{name}_Unreachable", probe.Renders == 1, probe.ToString());

                setReconciles!(true);
                await host.WaitForIdleAsync();
                H.Check($"{name}_PendingDelivered", probe is { Text.Text: "count 2", Renders: 2 }, probe.ToString());
                await Update(H, host, $"{name}_Next", probe, 3, passes: 1);
            }
        }
    }

    /// <summary>
    /// A component that is in the visual tree, but not below the control that owns it, so the walk up
    /// from it marks the wrong controls. Also when it sets state again before the recovery pass.
    /// </summary>
    internal sealed class InTreeUnderAnotherControl(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (bool again in new[] { false, true })
            {
                var probe = new Probe();
                var elsewhere = new WinUI.StackPanel();
                var host = CreateOpaqueHost(H);
                host.Mount(ctx => VStack(
                    Border(null).Set(b => b.Child = elsewhere),
                    ctx.UseMemo(() => Border(new OpaqueHostElement(Count(probe), Elsewhere: elsewhere)), Array.Empty<object>())));
                await Harness.Render();
                H.Check($"DetachedState_Elsewhere_{(again ? "Again" : "Once")}_Loaded", probe.Text is { IsLoaded: true });
                if (!again)
                {
                    await Update(H, host, "DetachedState_Elsewhere_Once", probe, 1, passes: 2);
                    continue;
                }
                bool first = true;
                host.OnRenderComplete = (_, _, _) =>
                {
                    if (!first) return;
                    first = false;
                    probe.Set!(2);
                };
                probe.Set!(1);
                await host.WaitForIdleAsync();
                H.Check("DetachedState_Elsewhere_Again", !first && probe is { Text.Text: "count 2", Renders: 2 },
                    $"{probe} misses={host.Reconciler.DebugScopedRenderMisses}");
            }
        }
    }

    private sealed record ThrowingHostElement(Element Child, Func<bool> Throws) : Element;

    private sealed class ThrowingHostHandler : IElementHandler<ThrowingHostElement, WinUI.InfoBar>
    {
        private Func<bool>? _throws;

        public ChildrenStrategy<ThrowingHostElement, WinUI.InfoBar>? Children => new SingleContent<ThrowingHostElement, WinUI.InfoBar>(
            static e => e.Child,
            static (c, child) => c.Content = child)
        {
            GetCurrentChild = c => _throws!() ? throw new InvalidOperationException("detached boom") : c.Content as UIElement,
        };

        public WinUI.InfoBar Mount(MountContext ctx, ThrowingHostElement element)
        {
            _throws = element.Throws;
            return new();
        }

        public void Update(UpdateContext ctx, ThrowingHostElement oldEl, ThrowingHostElement newEl, WinUI.InfoBar control) { }
    }

    /// <summary>
    /// The search runs a custom handler's child accessor. One failure there is only a component not
    /// found. One that still fails when the control is updated shows the fallback of the ErrorBoundary
    /// around it. Either way the host's next tree updates as usual.
    /// </summary>
    internal sealed class SearchThatThrows(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            // Three failures: the look at the overlays, the search of the outputs, and the update.
            foreach (int failures in new[] { 1, 3 })
            {
                string name = $"DetachedState_SearchThrows_{failures}";
                int left = 0, fallbacks = 0;
                Probe before = new(), after = new();
                var host = H.CreateHost();
                host.Reconciler.RegisterHandler<ThrowingHostElement, WinUI.InfoBar>(new ThrowingHostHandler());
                host.Mount(ctx => VStack(ctx.UseMemo(() => Border(TextBlock("anchor")).WithFlyout(ErrorBoundary(
                    new ThrowingHostElement(Count(before), () =>
                    {
                        if (left == 0) return false;
                        left--;
                        return true;
                    }).WithKey("tagged"),
                    _ => { fallbacks++; return TextBlock("fallback"); })), Array.Empty<object>())));
                await Harness.Render();
                left = failures;
                before.Set!(1);
                await host.WaitForIdleAsync();
                H.Check(name, left == 0 && H.FindText("anchor") is not null
                    && (failures == 1 ? fallbacks == 0 && before.Text?.Text == "count 1" : fallbacks == 1),
                    $"left={left} fallbacks={fallbacks} {before}");

                host.Mount(ctx => VStack(ctx.UseMemo(() => Border(Count(after)), Array.Empty<object>())));
                await host.WaitForIdleAsync();
                after.Set!(1);
                await host.WaitForIdleAsync();
                H.Check($"{name}_NextTree", after is { Text.Text: "count 1", Renders: 2 }, after.ToString());
            }
        }
    }

    /// <summary>
    /// A pass that updates everything in an output leaves a reused text TreeView's nodes, with what
    /// the user expanded, alone.
    /// </summary>
    internal sealed class VisitKeepsTreeViewNodes(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var host = CreateOpaqueHost(H);
            host.Mount(ctx => VStack(ctx.UseMemo(() => VStack(
                TreeView(TreeNode("parent", TreeNode("child"))),
                Border(TextBlock("anchor")).WithFlyout(new OpaqueHostElement(Count(probe)))), Array.Empty<object>())));
            await Harness.Render();
            var node = H.FindControl<WinUI.TreeView>(static _ => true)!.RootNodes[0];
            node.IsExpanded = true;
            await Update(H, host, "DetachedState_TreeView_Visited", probe, 1, passes: 2);
            var kept = H.FindControl<WinUI.TreeView>(static _ => true)!.RootNodes[0];
            H.Check("DetachedState_TreeView_NodesKept", kept.IsExpanded, $"expanded={kept.IsExpanded}");
        }
    }

    /// <summary>
    /// A component on a page a NavigationHost keeps cached sets state while its page is hidden. It
    /// shows the new state once the page is back, in the visual tree or in content that isn't.
    /// </summary>
    internal sealed class CachedPage(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, wrap) in new (string, Func<Element, Element>)[]
            {
                ("Visible", static c => Border(c)),
                ("CollapsedExpander", static c => Expander("header", Border(c), isExpanded: false)),
            })
            foreach (bool inRoot in new[] { false, true })
            {
                string name = $"DetachedState_CachedPage_{kind}_{(inRoot ? "Root" : "Component")}";
                var probe = new Probe();
                NavigationHandle<string>? nav = null;
                var host = H.CreateHost();
                Element Pages(RenderContext ctx)
                {
                    nav = ctx.UseNavigation("a");
                    var page = ctx.UseMemo(() => wrap(Count(probe)), Array.Empty<object>());
                    return NavigationHost(nav, route => route == "a" ? page : TextBlock("other")) with
                    {
                        CacheMode = NavigationCacheMode.Enabled,
                        Transition = NavigationTransition.None,
                    };
                }
                host.Mount(ctx => inRoot ? VStack(Pages(ctx)) : VStack(Memo(Pages)));
                await Harness.Render();
                nav!.Navigate("b");
                await host.WaitForIdleAsync();
                await Harness.Render(400);
                probe.Set!(1);
                await host.WaitForIdleAsync();
                H.Check($"{name}_NotReachedWhileCached", probe.Renders == 1, probe.ToString());
                nav.GoBack();
                await host.WaitForIdleAsync();
                await Harness.Render(400);
                H.Check($"{name}_ShownWhenBack", probe is { Text.Text: "count 1", Renders: 2 }, $"{probe} loaded={probe.Text?.IsLoaded}");
                probe.Set!(2);
                await host.WaitForIdleAsync();
                H.Check($"{name}_Next", probe.Text?.Text == "count 2", probe.ToString());
            }
        }
    }

    /// <summary>
    /// The cached page's own guard refuses to come back while a component on it has new state. The
    /// host tries again on every pass, so the pending component must not ask for another one.
    /// </summary>
    internal sealed class CachedPageThatStaysAway(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            bool refuse = false;
            NavigationHandle<string>? nav = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                nav = ctx.UseNavigation("a");
                return NavigationHost(nav, route => route != "a" ? TextBlock("other") : Memo(page =>
                {
                    page.UseNavigationLifecycle(onNavigatingTo: to => { if (refuse) to.Cancel(); });
                    return Border(Count(probe));
                })) with
                {
                    CacheMode = NavigationCacheMode.Enabled,
                    Transition = NavigationTransition.None,
                };
            });
            await Harness.Render();
            nav!.Navigate("b");
            await host.WaitForIdleAsync();
            await Harness.Render();
            probe.Set!(1);
            await host.WaitForIdleAsync();

            refuse = true;
            int passes = 0;
            host.OnRenderComplete = (_, _, _) => passes++;
            nav.GoBack();
            await Harness.Render(300);
            H.Check("DetachedState_CachedPageRefused_NoLoop", passes is > 0 and <= 3 && probe.Renders == 1, $"passes={passes} {probe}");
            host.OnRenderComplete = null;
        }
    }

    /// <summary>
    /// Looking at every overlay costs as much as the page has of them, so only a component's first
    /// update does it: a later one goes to the overlay that held it, or skips it when none did.
    /// </summary>
    internal sealed class OverlaysScannedOnce(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, build) in new (string, Func<Element, Element>)[]
            {
                ("InFlyout", static c => Border(TextBlock("anchor")).WithFlyout(Border(c))),
                ("InNestedFlyout", static c => Border(TextBlock("anchor"))
                    .WithFlyout(VStack(TextBlock("inner"), Border(TextBlock("inner anchor")).WithContextFlyout(Border(c))))),
                ("InCollapsedExpander", static c => Expander("header", Border(c), isExpanded: false)),
                ("InFlyoutInCollapsedExpander", static c => Expander("header", Border(TextBlock("anchor")).WithFlyout(c), isExpanded: false)),
            })
            {
                var probe = new Probe();
                var host = H.CreateHost();
                // Rebuilt every render, so the pass reaches it with or without a path.
                host.Mount(_ => VStack(TextBlock("row").WithToolTip(TextBlock("tip")), build(Count(probe))));
                await Harness.Render();
                for (int value = 1; value <= 3; value++)
                    await Update(H, host, $"DetachedState_ScannedOnce_{kind}_{value}", probe, value, passes: 1);
                H.Check($"DetachedState_ScannedOnce_{kind}", host.Reconciler.DebugOverlayScans == 1, $"scans={host.Reconciler.DebugOverlayScans}");
            }
        }
    }
}
