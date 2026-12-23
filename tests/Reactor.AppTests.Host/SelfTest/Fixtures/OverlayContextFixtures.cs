using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;
using WinPrim = Microsoft.UI.Xaml.Controls.Primitives;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1927: content a control hosts outside its visual children (attached and context flyouts,
/// element tooltips, a button's own flyout, popups, dialogs) holds context consumers too, and a
/// provider change must reach them when everything above them skips.
/// </summary>
internal static class OverlayContextFixtures
{
    private static readonly Context<int> Value = new(0);
    private static readonly Context<int> Unrelated = new(0);

    private sealed class Probe
    {
        public int Renders, Mounts, Cleanups, Value = -1, MiddleRenders;
        public override string ToString() => $"value={Value} renders={Renders} mounts={Mounts} cleanups={Cleanups} middle={MiddleRenders}";
    }

    private sealed class Consumer : Component<Probe>
    {
        public override Element Render()
        {
            Props.Renders++;
            Props.Value = UseContext(Value);
            var probe = Props;
            // Not UseEffect: content a pass discards before its commit never runs those (issue #1918).
            Context.UseRenderEffect(() => { probe.Mounts++; return () => probe.Cleanups++; }, Array.Empty<object>());
            return TextBlock($"overlay-ctx:{Props.Value}");
        }
    }

    private sealed class UnrelatedConsumer : Component<Probe>
    {
        public override Element Render()
        {
            Props.Renders++;
            Props.Value = UseContext(Unrelated);
            return TextBlock("overlay-unrelated");
        }
    }

    private static Element Consume(Probe probe) => Component<Consumer, Probe>(probe);

    private static readonly (string Kind, Func<Element, Element> Host)[] s_kinds =
    [
        ("WithFlyout", static content => Border(TextBlock("anchor")).WithFlyout(content)),
        ("WithFlyoutOnButton", static content => Button("anchor").WithFlyout(ContentFlyout(content))),
        ("WithFlyoutOnComponent", static content => Memo(static _ => TextBlock("anchor")).WithFlyout(content)),
        ("WithContextFlyout", static content => Border(TextBlock("anchor")).WithContextFlyout(content)),
        ("WithContextFlyoutConfigured", static content => TextBlock("anchor").WithContextFlyout(ContentFlyout(content))),
        ("WithToolTip", static content => TextBlock("anchor").WithToolTip(content)),
        ("Flyout", static content => Flyout(Border(TextBlock("anchor")), content)),
        ("FlyoutOnButton", static content => Flyout(Button("anchor"), content)),
        ("DropDownButton", static content => DropDownButton("anchor", content)),
        ("DropDownButtonConfigured", static content => DropDownButton("anchor", ContentFlyout(content))),
        ("SplitButton", static content => SplitButton("anchor", flyout: content)),
        ("ToggleSplitButton", static content => ToggleSplitButton("anchor", flyout: content)),
        ("Popup", static content => Popup(content)),
        ("FlyoutInFlyout", static content => Border(TextBlock("anchor"))
            .WithFlyout(Border(TextBlock("inner anchor")).WithContextFlyout(content))),
    ];

    private static WinUI.DropDownButton? FindDropDown(Harness h) => h.FindControl<WinUI.DropDownButton>(static _ => true);

    private static async Task CheckReachesConsumer(Harness h, string prefix, Func<RenderContext, int, Probe, Element> render)
    {
        var probe = new Probe();
        Action<int>? setValue = null;
        var host = h.CreateHost();
        host.Mount(ctx =>
        {
            var (n, setN) = ctx.UseState(0);
            setValue = setN;
            return render(ctx, n, probe);
        });
        await Harness.Render();
        h.Check($"{prefix}_Mount", probe is { Value: 0, Renders: 1, Mounts: 1, MiddleRenders: 1 }, probe.ToString());

        for (int n = 1; n <= 2; n++)
        {
            setValue!(n);
            await host.WaitForIdleAsync();
            h.Check($"{prefix}_Bump{n}", probe.Value == n && probe.Renders == n + 1, probe.ToString());
        }
        h.Check($"{prefix}_UpdatedInPlace", probe is { Mounts: 1, Cleanups: 0, MiddleRenders: 1 }, probe.ToString());

        host.Mount(static _ => TextBlock("gone"));
        await host.WaitForIdleAsync();
        h.Check($"{prefix}_ReleasedWithHost", probe.Cleanups == 1 && host.Reconciler.OverlayAnchorCount == 0,
            $"{probe} anchors={host.Reconciler.OverlayAnchorCount}");
    }

    /// <summary>The issue's repro for each overlay kind: a component between the provider and the anchor skips its render.</summary>
    internal sealed class BelowSkippedComponent(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, anchor) in s_kinds)
                await CheckReachesConsumer(H, $"OverlayCtx_Component_{kind}", (_, n, probe) =>
                    Memo(_ => { probe.MiddleRenders++; return VStack(anchor(Consume(probe))); }).Provide(Value, n));
        }
    }

    /// <summary>The element-level skips (#811): the anchor's element is the same instance every render.</summary>
    internal sealed class BelowReusedElement(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, anchor) in s_kinds)
                await CheckReachesConsumer(H, $"OverlayCtx_Element_{kind}", (ctx, n, probe) =>
                    VStack(
                        TextBlock($"tick {n}"),
                        ctx.UseMemo(() => { probe.MiddleRenders++; return Border(anchor(Consume(probe))); }, Array.Empty<object>()))
                    .Provide(Value, n));
        }
    }

    /// <summary>
    /// A same-key <c>Memo(key, …)</c> leaves its output alone, so it has to walk to a consumer
    /// below it, in overlay content or among its visual children.
    /// </summary>
    internal sealed class BelowKeyedMemo(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, anchor) in s_kinds.Append(("Visual", static content => Border(content))))
                await CheckReachesConsumer(H, $"OverlayCtx_KeyedMemo_{kind}", (_, n, probe) =>
                {
                    probe.MiddleRenders = 1;
                    return Border(Memo("stable", () => VStack(anchor(Consume(probe))))).Provide(Value, n);
                });

            int factoryRuns = 0;
            var unrelated = new Probe();
            Action<int>? setValue = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                setValue = setN;
                return Border(Memo("stable", () =>
                {
                    factoryRuns++;
                    return TextBlock("anchor").WithToolTip(Component<UnrelatedConsumer, Probe>(unrelated));
                })).Provide(Value, n);
            });
            await Harness.Render();
            int before = factoryRuns;
            setValue!(1);
            await host.WaitForIdleAsync();
            H.Check("OverlayCtx_KeyedMemo_UnrelatedProviderSkips", factoryRuns == before && unrelated.Renders == 1,
                $"factory={factoryRuns - before} {unrelated}");
        }
    }

    /// <summary>Removing one child of a panel that stays goes through the pooling unmount.</summary>
    internal sealed class RemovedFromPanel(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, anchor) in s_kinds)
            {
                var probe = new Probe();
                Action<bool>? setShown = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (shown, setS) = ctx.UseState(true);
                    setShown = setS;
                    return VStack(TextBlock("keep"), shown ? anchor(Consume(probe)) : null);
                });
                await Harness.Render();
                setShown!(false);
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_Removed_{kind}", probe is { Mounts: 1, Cleanups: 1 } && host.Reconciler.OverlayAnchorCount == 0,
                    $"{probe} anchors={host.Reconciler.OverlayAnchorCount}");
            }
        }
    }

    /// <summary>
    /// A button's <c>flyout:</c> written inline is a new element every render. Re-rendering while it
    /// is open keeps it open with the same live content; dropping the argument closes and removes it.
    /// </summary>
    internal sealed class OpenButtonFlyoutSurvivesRerender(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, button) in new (string, Func<Element?, Element>)[]
            {
                ("DropDownButton", static flyout => DropDownButton("anchor", flyout)),
                ("SplitButton", static flyout => SplitButton("anchor", flyout: flyout)),
                ("ToggleSplitButton", static flyout => ToggleSplitButton("anchor", flyout: flyout)),
            })
            {
                var probe = new Probe();
                Action<int>? setPhase = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (phase, setP) = ctx.UseState(0);
                    setPhase = setP;
                    return VStack(button(phase < 2 ? ContentFlyout(VStack(TextBlock($"phase {phase}"), Consume(probe))) : null));
                });
                await Harness.Render();
                var control = H.FindControl<WinUI.ContentControl>(static c => c is WinUI.DropDownButton or WinUI.SplitButton)!;
                var flyout = (WinUI.Flyout)Reconciler.GetFlyoutOnControl(control)!;
                flyout.ShowAt(control);
                H.Check($"OverlayCtx_OpenFlyout_{kind}_Opened", await Harness.WaitFor(() => flyout.IsOpen));

                setPhase!(1);
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_OpenFlyout_{kind}_KeptOpen", flyout.IsOpen
                    && ReferenceEquals(Reconciler.GetFlyoutOnControl(control), flyout)
                    && flyout.Content is WinUI.StackPanel { Children: [WinUI.TextBlock { Text: "phase 1" }, ..] }
                    && probe is { Mounts: 1, Cleanups: 0 }, probe.ToString());

                setPhase!(2);
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_OpenFlyout_{kind}_Dropped", probe.Cleanups == 1
                    && await Harness.WaitFor(() => !flyout.IsOpen && Reconciler.GetFlyoutOnControl(control) is null), probe.ToString());
                H.Check($"OverlayCtx_OpenFlyout_{kind}_NotStuckOpen", CommonState(control) != "FlyoutOpen", $"state={CommonState(control)}");
            }

            // A menu written inline is a new element every render too.
            foreach (var (kind, button) in new (string, Func<Element, Element>)[]
            {
                ("DropDownButton", static menu => DropDownButton("anchor", menu)),
                ("SplitButton", static menu => SplitButton("anchor", flyout: menu)),
            })
            {
                Action<int>? setTick = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (tick, setT) = ctx.UseState(0);
                    setTick = setT;
                    return VStack(button(MenuItems(MenuItem($"item {tick}"))));
                });
                await Harness.Render();
                var control = H.FindControl<WinUI.ContentControl>(static c => c is WinUI.DropDownButton or WinUI.SplitButton)!;
                var menu = (WinUI.MenuFlyout)Reconciler.GetFlyoutOnControl(control)!;
                menu.ShowAt(control);
                bool opened = await Harness.WaitFor(() => menu.IsOpen);
                setTick!(1);
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_OpenMenu_{kind}_KeptOpen", opened && menu.IsOpen
                    && ReferenceEquals(Reconciler.GetFlyoutOnControl(control), menu)
                    && menu.Items is [WinUI.MenuFlyoutItem { Text: "item 1" }], $"opened={opened} open={menu.IsOpen}");
                menu.Hide();
                await Harness.WaitFor(() => !menu.IsOpen);
            }

            // The same for an open menu, and for one flyout kind making room for the other.
            foreach (var (kind, first, second) in new (string, Element, Element?)[]
            {
                ("MenuDropped", MenuItems(MenuItem("Copy")), null),
                ("MenuToContent", MenuItems(MenuItem("Copy")), TextBlock("content")),
                ("ContentToMenu", TextBlock("content"), MenuItems(MenuItem("Copy"))),
            })
            foreach (var (api, button) in new (string, Func<Element?, Element>)[]
            {
                ("Own", static flyout => SplitButton("anchor", flyout: flyout)),
                ("Modifier", static flyout => flyout is null ? SplitButton("anchor") : SplitButton("anchor").WithFlyout(flyout)),
            })
            {
                Action<int>? setPhase = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (phase, setP) = ctx.UseState(0);
                    setPhase = setP;
                    return VStack(button(phase == 0 ? first : second));
                });
                await Harness.Render();
                var control = H.FindControl<WinUI.SplitButton>(static _ => true)!;
                var open = control.Flyout;
                open.ShowAt(control);
                bool opened = await Harness.WaitFor(() => open.IsOpen && CommonState(control) == "FlyoutOpen");
                setPhase!(1);
                await host.WaitForIdleAsync();
                bool settled = await Harness.WaitFor(() => !open.IsOpen && !ReferenceEquals(control.Flyout, open));
                H.Check($"OverlayCtx_SplitButton_{api}_{kind}", opened && settled && CommonState(control) != "FlyoutOpen"
                    && (second is null ? control.Flyout is null : control.Flyout is WinUI.MenuFlyout == second is MenuFlyoutContentElement),
                    $"opened={opened} settled={settled} state={CommonState(control)} flyout={control.Flyout?.GetType().Name}");
            }

            await CheckModifierDroppedWhileClosing();
            await CheckDecoratorWaitsForSlot(unmountWhileClosing: false);
            await CheckDecoratorWaitsForSlot(unmountWhileClosing: true);
        }

        // .WithFlyout added and dropped again before the flyout it displaced has finished closing.
        private async Task CheckModifierDroppedWhileClosing()
        {
            Probe own = new(), modifier = new();
            Element Build(bool withModifier)
            {
                var button = SplitButton("anchor", flyout: Consume(own));
                return withModifier ? button.WithFlyout(Consume(modifier)) : button;
            }

            // Both updates run in one dispatcher turn, so Closed can't come between them.
            using var reconciler = new Reconciler();
            var plain = Build(false);
            var control = (WinUI.SplitButton)reconciler.Mount(plain, static () => { })!;
            H.SetContent(control);
            try
            {
                await Harness.Render();
                var flyout = control.Flyout;
                bool closed = false;
                flyout.Closed += (_, _) => closed = true;
                flyout.ShowAt(control);
                bool opened = await Harness.WaitFor(() => flyout.IsOpen);

                var layered = Build(true);
                reconciler.Update(plain, layered, control, static () => { });
                reconciler.Update(layered, Build(false), control, static () => { });
                bool stillClosing = !closed;
                await Harness.WaitFor(() => closed);
                await Harness.Render();
                H.Check("OverlayCtx_SplitButton_ModifierDroppedWhileClosing", opened && stillClosing
                    && ReferenceEquals(control.Flyout, flyout) && flyout is WinUI.Flyout { Content: not null }
                    && own is { Mounts: 1, Cleanups: 0 } && modifier is { Mounts: 1, Cleanups: 1 } && CommonState(control) != "FlyoutOpen",
                    $"opened={opened} stillClosing={stillClosing} own: {own}; modifier: {modifier}; state={CommonState(control)}");
            }
            finally
            {
                H.SetContent(null);
                reconciler.UnmountChild(control);
            }
        }

        // .WithFlyout dropped from a decorator while its own flyout is open: the decorator's flyout
        // waits for the slot, and an update or an unmount in between must still find it.
        private async Task CheckDecoratorWaitsForSlot(bool unmountWhileClosing)
        {
            Probe decorator = new(), modifier = new();
            Element Build(string label, bool withModifier)
            {
                var flyout = Flyout(SplitButton(label), Consume(decorator));
                return withModifier ? flyout.WithFlyout(Consume(modifier)) : flyout;
            }

            using var reconciler = new Reconciler();
            var layered = Build("one", true);
            var control = (WinUI.SplitButton)reconciler.Mount(layered, static () => { })!;
            H.SetContent(control);
            bool mounted = true;
            try
            {
                await Harness.Render();
                var open = control.Flyout;
                bool closed = false;
                open.Closed += (_, _) => closed = true;
                open.ShowAt(control);
                bool opened = await Harness.WaitFor(() => open.IsOpen);

                var plain = Build("one", false);
                reconciler.Update(layered, plain, control, static () => { });
                if (unmountWhileClosing)
                {
                    bool closing = !closed;
                    H.SetContent(null);
                    reconciler.UnmountChild(control);
                    mounted = false;
                    H.Check("OverlayCtx_SplitButton_UnmountedWhileClosing", opened && closing
                        && decorator is { Mounts: 1, Cleanups: 1 } && modifier is { Mounts: 1, Cleanups: 1 } && reconciler.OverlayAnchorCount == 0,
                        $"opened={opened} closing={closing} decorator: {decorator}; modifier: {modifier} anchors={reconciler.OverlayAnchorCount}");
                    return;
                }
                reconciler.Update(plain, Build("two", false), control, static () => { });
                bool stillClosing = !closed;
                await Harness.WaitFor(() => closed);
                await Harness.Render();
                H.Check("OverlayCtx_SplitButton_DecoratorUpdatedWhileClosing", opened && stillClosing
                    && !ReferenceEquals(control.Flyout, open) && control.Flyout is WinUI.Flyout { Content: not null }
                    && decorator is { Mounts: 1, Cleanups: 0 } && modifier is { Mounts: 1, Cleanups: 1 } && CommonState(control) != "FlyoutOpen",
                    $"opened={opened} stillClosing={stillClosing} decorator: {decorator}; modifier: {modifier}; state={CommonState(control)}");
            }
            finally
            {
                if (mounted)
                {
                    H.SetContent(null);
                    reconciler.UnmountChild(control);
                }
            }
        }

        private static string? CommonState(Microsoft.UI.Xaml.Controls.Control control) =>
            Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(control) == 0 ? null
                : Microsoft.UI.Xaml.VisualStateManager.GetVisualStateGroups(
                    (Microsoft.UI.Xaml.FrameworkElement)Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(control, 0))
                    .FirstOrDefault(static g => g.Name == "CommonStates")?.CurrentState?.Name;
    }

    /// <summary>
    /// A flyout whose content becomes <c>Empty()</c> takes content again later, and a button's own
    /// flyout that took the slot from <c>.WithFlyout</c> gives it back when it is dropped.
    /// </summary>
    internal sealed class FlyoutComesBack(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, anchor) in new (string, Func<Element, Element>)[]
            {
                ("ButtonFlyout", static f => DropDownButton("anchor", f)),
                ("WithFlyout", static f => DropDownButton("anchor").WithFlyout(f)),
                ("Configured", static f => DropDownButton("anchor", ContentFlyout(f))),
            })
            {
                var probe = new Probe();
                Action<int>? setPhase = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (phase, setP) = ctx.UseState(0);
                    setPhase = setP;
                    return VStack(anchor(phase == 1 ? Empty() : Consume(probe)));
                });
                await Harness.Render();
                setPhase!(1);
                await host.WaitForIdleAsync();
                setPhase!(2);
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_EmptyAndBack_{kind}", FindDropDown(H)!.Flyout is WinUI.Flyout { Content: not null }
                    && probe is { Mounts: 2, Cleanups: 1 }, probe.ToString());
            }

            Probe modifier = new(), own = new();
            Action<int>? setOwn = null;
            var both = H.CreateHost();
            both.Mount(ctx =>
            {
                var (phase, setP) = ctx.UseState(0);
                setOwn = setP;
                return VStack(DropDownButton("anchor", phase == 1 ? Consume(own) : null).WithFlyout(Consume(modifier)));
            });
            await Harness.Render();
            var button = FindDropDown(H)!;
            var modifierFlyout = button.Flyout;
            setOwn!(1);
            await both.WaitForIdleAsync();
            bool ownTookSlot = !ReferenceEquals(button.Flyout, modifierFlyout);
            setOwn!(2);
            await both.WaitForIdleAsync();
            H.Check("OverlayCtx_ModifierGetsSlotBack", ownTookSlot && modifierFlyout is not null && ReferenceEquals(button.Flyout, modifierFlyout)
                && own is { Mounts: 1, Cleanups: 1 } && modifier is { Mounts: 1, Cleanups: 0 }, $"own: {own}; modifier: {modifier}");
        }
    }

    /// <summary>Content and menu items need different native flyouts, so a change between them replaces it.</summary>
    internal sealed class FlyoutKindChange(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, anchor, read) in new (string, Func<Element, Element>, Func<Microsoft.UI.Xaml.FrameworkElement, WinPrim.FlyoutBase?>)[]
            {
                ("WithFlyout", static f => DropDownButton("anchor").WithFlyout(f), Reconciler.GetFlyoutOnControl),
                ("WithContextFlyout", static f => DropDownButton("anchor").WithContextFlyout(f), static c => c.ContextFlyout),
                ("ButtonFlyout", static f => DropDownButton("anchor", f), Reconciler.GetFlyoutOnControl),
            })
            {
                var probe = new Probe();
                Action<int>? setPhase = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (phase, setP) = ctx.UseState(0);
                    setPhase = setP;
                    return VStack(anchor(phase == 1 ? MenuItems(MenuItem("Copy")) : Consume(probe)));
                });
                await Harness.Render();
                var control = FindDropDown(H)!;
                setPhase!(1);
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_KindChange_{kind}_ToMenu", ReferenceEquals(control, FindDropDown(H))
                    && read(control) is WinUI.MenuFlyout { Items.Count: 1 } && probe is { Mounts: 1, Cleanups: 1 }, probe.ToString());
                setPhase!(2);
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_KindChange_{kind}_ToContent", read(control) is WinUI.Flyout { Content: not null }
                    && probe is { Mounts: 2, Cleanups: 1 }, probe.ToString());
            }

            // An open context menu goes away with its modifier, its kind or its control.
            foreach (var (kind, next) in new (string, Func<Element?>)[]
            {
                ("ToContent", static () => DropDownButton("anchor").WithContextFlyout(TextBlock("content"))),
                ("Dropped", static () => DropDownButton("anchor")),
                ("ControlRemoved", static () => null),
            })
            {
                Action<int>? setNext = null;
                var menuHost = H.CreateHost();
                menuHost.Mount(ctx =>
                {
                    var (phase, setP) = ctx.UseState(0);
                    setNext = setP;
                    return VStack(TextBlock("keep"),
                        phase == 0 ? DropDownButton("anchor").WithContextFlyout(MenuItems(MenuItem("Copy"))) : next());
                });
                await Harness.Render();
                var owner = FindDropDown(H)!;
                var menu = owner.ContextFlyout;
                menu.ShowAt(owner);
                bool menuOpened = await Harness.WaitFor(() => menu.IsOpen);
                setNext!(1);
                await menuHost.WaitForIdleAsync();
                H.Check($"OverlayCtx_OpenContextMenu_{kind}", menuOpened && await Harness.WaitFor(() => !menu.IsOpen),
                    $"opened={menuOpened} open={menu.IsOpen}");
            }

            // So does any other open flyout of a control that goes away.
            foreach (var (kind, anchor) in new (string, Func<Element>)[]
            {
                ("Decorator", static () => Flyout(DropDownButton("anchor"), TextBlock("content"))),
                ("MenuDecorator", static () => MenuFlyout(DropDownButton("anchor"), MenuItem("Copy"))),
                ("Modifier", static () => DropDownButton("anchor").WithFlyout(TextBlock("content"))),
                ("ButtonMenu", static () => DropDownButton("anchor", MenuItems(MenuItem("Copy")))),
            })
            {
                Action<bool>? setShown = null;
                var removing = H.CreateHost();
                removing.Mount(ctx =>
                {
                    var (shown, setS) = ctx.UseState(true);
                    setShown = setS;
                    return VStack(TextBlock("keep"), shown ? anchor() : null);
                });
                await Harness.Render();
                var owner = FindDropDown(H)!;
                var flyout = owner.Flyout;
                flyout.ShowAt(owner);
                bool flyoutOpened = await Harness.WaitFor(() => flyout.IsOpen);
                setShown!(false);
                await removing.WaitForIdleAsync();
                H.Check($"OverlayCtx_ClosedWithControl_{kind}", flyoutOpened && await Harness.WaitFor(() => !flyout.IsOpen),
                    $"opened={flyoutOpened} open={flyout.IsOpen}");
            }

            // Behind a decorator that took the slot, only the modifier's own flyout is replaced.
            Probe modifier = new(), decorator = new();
            Action<int>? setKind = null;
            var decorated = H.CreateHost();
            decorated.Mount(ctx =>
            {
                var (phase, setP) = ctx.UseState(0);
                setKind = setP;
                return VStack(Flyout(
                    DropDownButton("anchor").WithFlyout(phase == 1 ? MenuItems(MenuItem("Copy")) : Consume(modifier)),
                    Consume(decorator)));
            });
            await Harness.Render();
            var slot = FindDropDown(H)!.Flyout;
            for (int phase = 1; phase <= 2; phase++)
            {
                setKind!(phase);
                await decorated.WaitForIdleAsync();
                H.Check($"OverlayCtx_KindChange_UnderDecorator{phase}", ReferenceEquals(slot, FindDropDown(H)!.Flyout)
                    && decorator is { Mounts: 1, Cleanups: 0 } && modifier.Mounts == phase && modifier.Cleanups == 1,
                    $"decorator: {decorator}; modifier: {modifier}");
            }
        }
    }

    /// <summary>
    /// Text also writes the tooltip slot: a command's description, and <c>.ToolTip("text")</c>
    /// under an element tooltip.
    /// </summary>
    internal sealed class ToolTipSharesSlotWithText(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            Probe command = new(), overText = new();
            Action<int>? setPhase = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setP) = ctx.UseState(0);
                setPhase = setP;
                var text = TextBlock("text anchor").ToolTip("text");
                return VStack(
                    Button(new Microsoft.UI.Reactor.Core.Command { Label = "command anchor", Execute = static () => { }, Description = $"description {phase}" })
                        .WithToolTip(Consume(command)),
                    phase < 2 ? text.WithToolTip(Consume(overText)) : text).Provide(Value, phase);
            });
            await Harness.Render();
            for (int phase = 1; phase <= 2; phase++)
            {
                setPhase!(phase);
                await host.WaitForIdleAsync();
                var button = H.FindControl<WinUI.Button>(static b => b is not WinUI.DropDownButton);
                H.Check($"OverlayCtx_ToolTip_CommandUpdate{phase}", command is { Mounts: 1, Cleanups: 0 } && command.Value == phase
                    && button is not null && WinUI.ToolTipService.GetToolTip(button) is Microsoft.UI.Xaml.UIElement, command.ToString());
            }
            H.Check("OverlayCtx_ToolTip_TextComesBack", overText.Cleanups == 1
                && WinUI.ToolTipService.GetToolTip(H.FindText("text anchor")!) is "text", overText.ToString());
        }
    }

    /// <summary>An open dialog's content hangs off a collapsed placeholder.</summary>
    internal sealed class OpenDialog(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            Action<int>? setValue = null;
            Action<bool>? setOpen = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                setValue = setN;
                return Memo(inner =>
                {
                    probe.MiddleRenders++;
                    var (open, setO) = inner.UseState(false);
                    setOpen = setO;
                    return ContentDialog("overlay-ctx", Consume(probe), "OK") with { IsOpen = open };
                }).Provide(Value, n);
            });
            await Harness.Render();
            setOpen!(true);
            await host.WaitForIdleAsync();
            await Harness.Render();
            H.Check("OverlayCtx_Dialog_Shown", probe is { Value: 0, Mounts: 1 }, probe.ToString());

            int middle = probe.MiddleRenders;
            setValue!(1);
            await host.WaitForIdleAsync();
            H.Check("OverlayCtx_Dialog_Bump", probe is { Value: 1, Mounts: 1 } && probe.MiddleRenders == middle, probe.ToString());

            setOpen!(false);
            await host.WaitForIdleAsync();
            await Harness.Render(300);
            host.Mount(static _ => TextBlock("gone"));
            await host.WaitForIdleAsync();
            H.Check("OverlayCtx_Dialog_ReleasedWithHost", probe.Cleanups == 1 && host.Reconciler.OverlayAnchorCount == 0,
                $"{probe} anchors={host.Reconciler.OverlayAnchorCount}");
        }
    }

    /// <summary>
    /// Two writers for one control's flyout slot. The one that lost the slot keeps its content
    /// mounted, and gets the slot back when the other goes away, so its consumers stay current too.
    /// </summary>
    internal sealed class TwoFlyoutsOnOneControl(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, anchor) in new (string, Func<Element, Element, Element>)[]
            {
                ("ModifierUnderDecorator", static (a, b) => Flyout(Border(TextBlock("anchor")).WithFlyout(a), b)),
                ("ModifierOverButtonFlyout", static (a, b) => DropDownButton("anchor", a).WithFlyout(b)),
                ("FlyoutAndContextFlyout", static (a, b) => Border(TextBlock("anchor")).WithFlyout(a).WithContextFlyout(b)),
            })
            {
                Probe first = new(), second = new();
                Action<int>? setValue = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (n, setN) = ctx.UseState(0);
                    setValue = setN;
                    return Memo(_ => anchor(Consume(first), Consume(second))).Provide(Value, n);
                });
                await Harness.Render();
                setValue!(1);
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_Two_{kind}",
                    first is { Value: 1, Mounts: 1 } && second is { Value: 1, Mounts: 1 }, $"first: {first}; second: {second}");
            }

            // Only the flyout that lost the slot holds a consumer, so nothing else declines the skip.
            foreach (var (kind, anchor) in new (string, Func<Element, Element>)[]
            {
                ("ModifierUnderDecorator", static a => Flyout(Border(TextBlock("anchor")).WithFlyout(a), TextBlock("plain"))),
                ("ModifierOverButtonFlyout", static a => DropDownButton("anchor", a).WithFlyout(TextBlock("plain"))),
                ("ModifierOverDecorator", static a => Flyout(Border(TextBlock("anchor")), a).WithFlyout(TextBlock("plain"))),
            })
                await CheckReachesConsumer(H, $"OverlayCtx_Displaced_{kind}", (_, n, probe) =>
                    Memo(_ => { probe.MiddleRenders++; return anchor(Consume(probe)); }).Provide(Value, n));
        }
    }

    /// <summary>
    /// A flyout decorator takes a button's slot for good, so the button's own flyout is unmounted
    /// then and never built again, also when a modifier sits between the two.
    /// </summary>
    internal sealed class DecoratorDropsButtonFlyout(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (bool modifier in new[] { false, true })
            {
                Probe own = new(), decorator = new();
                Action<int>? setValue = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (n, setN) = ctx.UseState(0);
                    setValue = setN;
                    var button = DropDownButton("anchor", ContentFlyout(Consume(own)));
                    return Border(Flyout(modifier ? button.WithFlyout(TextBlock("modifier")) : button, Consume(decorator))).Provide(Value, n);
                });
                await Harness.Render();
                var installed = FindDropDown(H)?.Flyout;
                setValue!(1);
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_DecoratorOverButton_{(modifier ? "WithModifier" : "Plain")}",
                    own is { Mounts: 1, Cleanups: 1 } && decorator is { Value: 1, Mounts: 1, Cleanups: 0 }
                    && installed is not null && ReferenceEquals(installed, FindDropDown(H)?.Flyout),
                    $"own: {own}; decorator: {decorator}");
                host.Mount(static _ => TextBlock("gone"));
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_DecoratorOverButton_{(modifier ? "WithModifier" : "Plain")}_Released",
                    own.Cleanups == 1 && decorator.Cleanups == 1 && host.Reconciler.OverlayAnchorCount == 0,
                    $"own: {own}; decorator: {decorator} anchors={host.Reconciler.OverlayAnchorCount}");
            }
        }
    }

    /// <summary>
    /// Overlay content that is replaced or dropped while its host stays is unmounted, and the
    /// element that takes its place is the one the next provider change reaches.
    /// </summary>
    internal sealed class ReplacedContentIsUnmounted(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, anchor) in new (string, Func<Element?, Element>)[]
            {
                ("WithFlyout", static content => WithOptional(Border(TextBlock("anchor")), content, static (e, c) => e.WithFlyout(c))),
                ("WithContextFlyout", static content => WithOptional(Border(TextBlock("anchor")), content, static (e, c) => e.WithContextFlyout(c))),
                ("WithContextFlyoutConfigured", static content => WithOptional(Border(TextBlock("anchor")), content, static (e, c) => e.WithContextFlyout(ContentFlyout(c)))),
                ("WithToolTip", static content => WithOptional(Border(TextBlock("anchor")), content, static (e, c) => e.WithToolTip(c))),
                ("DropDownButton", static content => DropDownButton("anchor", content)),
            })
            {
                Probe first = new(), second = new();
                Action<int>? setPhase = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (phase, setP) = ctx.UseState(0);
                    setPhase = setP;
                    return Border(anchor(phase switch
                    {
                        0 => Consume(first),
                        1 => TextBlock("other content"),
                        2 => Consume(second),
                        _ => null,
                    })).Provide(Value, phase);
                });
                await Harness.Render();
                setPhase!(1);
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_Replaced_{kind}_Swapped", first is { Mounts: 1, Cleanups: 1 }, first.ToString());
                setPhase!(2);
                await host.WaitForIdleAsync();
                setPhase!(3);
                await host.WaitForIdleAsync();
                H.Check($"OverlayCtx_Replaced_{kind}_Dropped", second is { Value: 2, Mounts: 1, Cleanups: 1 }, second.ToString());
            }

            static Element WithOptional(BorderElement anchor, Element? content, Func<BorderElement, Element, Element> with) =>
                content is null ? anchor : with(anchor, content);
        }
    }

    /// <summary>A failed ErrorBoundary child takes its half-built anchors with it.</summary>
    internal sealed class FailedBoundaryChildIsForgotten(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var host = H.CreateHost();
            host.Mount(_ => ErrorBoundary(
                VStack(
                    TextBlock("anchor").WithToolTip(Consume(probe)),
                    Memo(static _ => throw new InvalidOperationException("overlay-ctx boundary"))),
                static _ => TextBlock("overlay-fallback")));
            await Harness.Render();
            H.Check("OverlayCtx_Boundary_Forgotten", H.FindText("overlay-fallback") is not null
                && probe is { Mounts: 1, Cleanups: 1 } && host.Reconciler.OverlayAnchorCount == 0,
                $"{probe} anchors={host.Reconciler.OverlayAnchorCount}");

            // The anchor's own mount fails, after its tooltip was mounted. A new host, so the anchor is
            // mounted rather than patched over the previous fallback.
            probe = new Probe();
            host = H.CreateHost();
            host.Mount(_ => ErrorBoundary(
                TextBlock("anchor").WithToolTip(Consume(probe))
                    .WithContextFlyout(Memo(static _ => throw new InvalidOperationException("overlay-ctx anchor"))),
                static _ => TextBlock("overlay-anchor-fallback")));
            await Harness.Render();
            H.Check("OverlayCtx_Boundary_HalfBuiltAnchorForgotten", H.FindText("overlay-anchor-fallback") is not null
                && probe is { Mounts: 1, Cleanups: 1 } && host.Reconciler.OverlayAnchorCount == 0,
                $"{probe} anchors={host.Reconciler.OverlayAnchorCount}");
        }
    }

    /// <summary>A provider none of the overlay's consumers read leaves the skipped subtree alone.</summary>
    internal sealed class UnrelatedProviderKeepsSkip(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            int updates = 0;
            Action<int>? setValue = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                setValue = setN;
                return Memo(_ => VStack(
                    TextBlock("sibling").Set(_ => updates++),
                    Border(TextBlock("anchor")).Set(_ => updates++)
                        .WithFlyout(Component<UnrelatedConsumer, Probe>(probe)))).Provide(Value, n);
            });
            await Harness.Render();
            int before = updates;
            setValue!(1);
            await host.WaitForIdleAsync();
            H.Check("OverlayCtx_Unrelated_Skipped", probe.Renders == 1 && updates == before,
                $"{probe} updates={updates - before}");
        }
    }
}
