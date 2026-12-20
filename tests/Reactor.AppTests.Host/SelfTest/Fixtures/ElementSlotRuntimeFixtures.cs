using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;
using Microsoft.UI.Xaml;
using WinUI = Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1801 — behavior of the shared <c>ElementSlot</c> runtime that generator tests can no
/// longer see, since generated code now only describes the slot.
/// </summary>
internal static class ElementSlotRuntimeFixtures
{
    private static readonly Action Noop = static () => { };

    private sealed record FactorySlotProbe(Element? Child) : Element;

    private static readonly ControlDescriptor<FactorySlotProbe, WinUI.Button> FactoryDescriptor =
        new ControlDescriptor<FactorySlotProbe, WinUI.Button>
        {
            Factory = static () => new WinUI.Button { Content = "factory" },
        }
        .ElementSlot(new()
        {
            GetChild = static e => e.Child,
            GetProperty = static () => WinUI.ContentControl.ContentProperty,
            Read = static c => c.Content,
            Write = static (c, v) => c.Content = v,
        });

    private sealed class FactorySlotHandler() : DescriptorHandler<FactorySlotProbe, WinUI.Button>(FactoryDescriptor);

    private sealed record IconSlotProbe(IconData? Icon) : Element;

    private static int s_iconBuilds;

    private static readonly ControlDescriptor<IconSlotProbe, WinUI.Button> IconDescriptor =
        new ControlDescriptor<IconSlotProbe, WinUI.Button>()
        .ElementSlot(new()
        {
            GetChild = static e =>
            {
                s_iconBuilds++;
                return e.Icon is { } icon ? Icon(icon) : null;
            },
            GetIcon = static e => e.Icon,
            GetProperty = static () => WinUI.ContentControl.ContentProperty,
            Read = static c => c.Content,
            Write = static (c, v) => c.Content = v,
        });

    private sealed class IconSlotHandler() : DescriptorHandler<IconSlotProbe, WinUI.Button>(IconDescriptor);

    /// <summary>
    /// A WinUI control from a descriptor's own <c>Factory</c> may start with a local value. The
    /// slot remembers it, and gives it back when it lets go, even though the control is built-in.
    /// </summary>
    internal sealed class FactoryValueRestored(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            ControlRegistry.Register<FactorySlotProbe, WinUI.Button>(static () => new FactorySlotHandler());
            var reconciler = new Reconciler();
            var current = new FactorySlotProbe(TextBlock("owned"));
            if (reconciler.Mount(current, Noop) is not WinUI.Button control)
            {
                H.Check("ElementSlotFactory_Mounted", false);
                return;
            }
            H.SetContent(control);
            try
            {
                await Harness.Render();
                H.Check("ElementSlotFactory_SlotWins", control.Content is WinUI.TextBlock { Text: "owned" });

                var next = new FactorySlotProbe(null);
                reconciler.Reconcile(current, next, control, Noop);
                current = next;
                await Harness.Render();
                H.Check("ElementSlotFactory_FactoryValueRestored", control.Content as string == "factory",
                    $"content={control.Content ?? "<null>"}");
            }
            finally
            {
                reconciler.UnmountChild(control);
                H.SetContent(null);
            }
        }
    }

    /// <summary>
    /// Equal icon data keeps the mounted icon without building an element. If another writer
    /// replaced it, it is put back, and the replaced value comes back when the slot lets go.
    /// </summary>
    internal sealed class EqualIconSkipsAndRestoresForeign(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            ControlRegistry.Register<IconSlotProbe, WinUI.Button>(static () => new IconSlotHandler());
            s_iconBuilds = 0;
            var reconciler = new Reconciler();
            var current = new IconSlotProbe(new SymbolIconData("Save"));
            if (reconciler.Mount(current, Noop) is not WinUI.Button control)
            {
                H.Check("ElementSlotIcon_Mounted", false);
                return;
            }
            H.SetContent(control);
            try
            {
                await Harness.Render();
                var owned = control.Content as UIElement;
                H.Check("ElementSlotIcon_MountedOnce", owned is not null && s_iconBuilds == 1, $"builds={s_iconBuilds}");

                void Update(IconSlotProbe next)
                {
                    reconciler.Reconcile(current, next, control, Noop);
                    current = next;
                }

                Update(new IconSlotProbe(new SymbolIconData("Save")));
                H.Check("ElementSlotIcon_EqualDataBuildsNothing", s_iconBuilds == 1 && ReferenceEquals(control.Content, owned),
                    $"builds={s_iconBuilds}");

                var foreign = new WinUI.TextBlock { Text = "foreign" };
                control.Content = foreign;
                Update(new IconSlotProbe(new SymbolIconData("Save")));
                H.Check("ElementSlotIcon_EqualDataPutsIconBack", s_iconBuilds == 1 && ReferenceEquals(control.Content, owned),
                    $"builds={s_iconBuilds}");

                Update(new IconSlotProbe(null));
                await Harness.Render();
                H.Check("ElementSlotIcon_ReleaseRestoresReplacedValue", ReferenceEquals(control.Content, foreign));

                var before = s_iconBuilds;
                Update(new IconSlotProbe(new SymbolIconData("Help")));
                H.Check("ElementSlotIcon_NewDataBuilds", s_iconBuilds > before && control.Content is UIElement icon
                    && !ReferenceEquals(icon, owned) && !ReferenceEquals(icon, foreign), $"builds={s_iconBuilds}");
            }
            finally
            {
                reconciler.UnmountChild(control);
                H.SetContent(null);
            }
        }
    }

    /// <summary>
    /// A binding that replaced the slot's text while showing that same text is someone else's
    /// value: the next text remembers it, and releasing the text puts the binding back.
    /// </summary>
    internal sealed class SameTextBindingIsRemembered(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var source = new WinUI.Border { Tag = "a" };
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                var badge = phase switch
                {
                    0 => CtorDefaultTextBadgeElement.CtorDefaultBadgeControl(badgeText: "a"),
                    1 => CtorDefaultTextBadgeElement.CtorDefaultBadgeControl(badgeText: "b"),
                    _ => CtorDefaultTextBadgeElement.CtorDefaultBadgeControl(),
                };
                return VStack(Button("AdvanceSameTextBinding", () => set(phase + 1)), badge);
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("ElementSlotSameText_Mounted", control is not null);
            if (control is null)
                return;

            control.SetBinding(CtorDefaultBadgeControl.BadgeProperty,
                new Microsoft.UI.Xaml.Data.Binding { Source = source, Path = new PropertyPath("Tag") });
            H.Check("ElementSlotSameText_BindingShowsSameText", control.Badge as string == "a"
                && control.GetBindingExpression(CtorDefaultBadgeControl.BadgeProperty) is not null);

            H.ClickButton("AdvanceSameTextBinding");
            await Harness.Render();
            H.Check("ElementSlotSameText_NewTextWritten", control.Badge as string == "b");

            H.ClickButton("AdvanceSameTextBinding");
            await Harness.Render();
            H.Check("ElementSlotSameText_BindingRestored",
                control.GetBindingExpression(CtorDefaultBadgeControl.BadgeProperty) is not null && control.Badge as string == "a",
                $"badge={control.Badge}");

            source.Tag = "c";
            H.Check("ElementSlotSameText_BindingFollowsSource",
                await Harness.WaitFor(() => control.Badge as string == "c"), $"badge={control.Badge}");
        }
    }

    internal sealed record TabEffectProps(Action OnMount, Action OnCleanup);

    internal sealed class TabEffectProbe : Component<TabEffectProps>
    {
        public override Element Render()
        {
            UseEffect(() =>
            {
                Props.OnMount();
                return Props.OnCleanup;
            }, Array.Empty<object>());
            return TextBlock("tab-effect-body");
        }
    }

    /// <summary>
    /// A child whose cleanup unmounts its own button again must not be torn down twice, whether the
    /// button unmounts or the child is removed or replaced by another type: the slot forgets the
    /// child before tearing it down.
    /// </summary>
    internal sealed class CleanupThatUnmountsHostRunsOnce(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            await Run("Unmount", static (reconciler, button, _) => reconciler.UnmountChild(button));
            await Run("RemovedForText", static (reconciler, button, old) =>
                reconciler.Reconcile(old, Button("reentrant-host", Noop), button, Noop));
            await Run("ReplacedByOtherType", static (reconciler, button, old) =>
                reconciler.Reconcile(old, Button("reentrant-host", Noop) with { ContentElement = TextBlock("other") }, button, Noop));
        }

        private async Task Run(string name, Action<Reconciler, WinUI.Button, Element> leave)
        {
            var reconciler = new Reconciler();
            WinUI.Button? button = null;
            int mounts = 0, cleanups = 0;
            var props = new TabEffectProps(() => mounts++, () =>
            {
                // Bounded, so a regression fails the check instead of overflowing the stack.
                if (++cleanups < 4 && button is not null) reconciler.UnmountChild(button);
            });
            var element = Button("reentrant-host", Noop) with { ContentElement = Component<TabEffectProbe, TabEffectProps>(props) };
            button = reconciler.Mount(element, Noop) as WinUI.Button;
            if (button is null)
            {
                H.Check($"ElementSlotReentrant_{name}_Mounted", false);
                return;
            }
            H.SetContent(button);
            try
            {
                await Harness.Render();
                H.Check($"ElementSlotReentrant_{name}_ChildMounted",
                    await Harness.WaitFor(() => mounts == 1) && button.Content is UIElement, $"mounts={mounts}");
                leave(reconciler, button, element);
                H.Check($"ElementSlotReentrant_{name}_CleanupRanOnce", cleanups == 1, $"cleanups={cleanups}");
            }
            finally
            {
                H.SetContent(null);
            }
        }
    }

    /// <summary>
    /// TabView's slots don't tag it at mount, but its tab items are torn down through the tag.
    /// A callback-free, unkeyed TabView without a call-site stamp must still run the effect
    /// cleanups of components inside its tabs when it leaves the tree.
    /// </summary>
    internal sealed class UnstampedTabViewTearsDownTabs(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var mapped = Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.Enabled;
            Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.Enabled = false;
            try
            {
                int mounts = 0, cleanups = 0;
                var props = new TabEffectProps(() => mounts++, () => cleanups++);
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (shown, set) = ctx.UseState(true);
                    return VStack(
                        Button("HideUnstampedTabView", () => set(false)),
                        shown
                            ? TabView(new TabViewItemData("Tab1", Component<TabEffectProbe, TabEffectProps>(props)))
                            : TextBlock("tabview-hidden"));
                });
                await Harness.Render();
                H.Check("UnstampedTabView_TabEffectMounted",
                    await Harness.WaitFor(() => mounts == 1) && H.FindControl<WinUI.TabView>(_ => true) is not null,
                    $"mounts={mounts}");

                H.ClickButton("HideUnstampedTabView");
                await Harness.Render();
                H.Check("UnstampedTabView_TabEffectCleanedUp",
                    await Harness.WaitFor(() => cleanups == 1) && H.FindControl<WinUI.TabView>(_ => true) is null,
                    $"cleanups={cleanups}");
            }
            finally
            {
                Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.Enabled = mapped;
            }
        }
    }
}
