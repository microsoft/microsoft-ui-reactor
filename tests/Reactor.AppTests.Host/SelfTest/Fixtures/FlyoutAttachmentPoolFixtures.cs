using Microsoft.UI;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
using WinPrim = Microsoft.UI.Xaml.Controls.Primitives;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1753: <c>.WithFlyout(...)</c> on a non-Button target writes
/// <c>FlyoutBase.AttachedFlyout</c>. A pooled control used to keep the previous renter's
/// flyout, and dropping the modifier on an update left it attached. Each case also checks
/// that the flyout's content component was unmounted, not just detached.
/// </summary>
public static class FlyoutAttachmentPoolFixtures
{
    private static int s_cleanupCount;

    private sealed class CleanupChild : Component
    {
        public override Element Render()
        {
            UseEffect(() => () => global::System.Threading.Interlocked.Increment(ref s_cleanupCount));
            return TextBlock("flyout-content");
        }
    }

    // The carrier sits at the VStack tail, so it is the one control returned to the pool and
    // rented back. The instance check keeps the null checks non-vacuous: a fresh control has no
    // flyout either. The renter declares no flyout, so nothing but the pool return can clear it.
    internal class WithFlyoutPoolReturn(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            s_cleanupCount = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                return VStack(
                    Button("DropFlyoutCarrier", () => set(1)),
                    Button("RemountFlyoutCarrier", () => set(2)),
                    phase switch
                    {
                        0 => TextBlock("flyout-pool-carrier").WithFlyout(Component<CleanupChild>()),
                        1 => Empty(),
                        _ => TextBlock("flyout-pool-carrier-2"),
                    });
            });

            await Harness.Render();
            var first = H.FindText("flyout-pool-carrier");
            H.Check("WithFlyoutPool_Phase0_Attached",
                first is not null && WinPrim.FlyoutBase.GetAttachedFlyout(first) is WinUI.Flyout);
            H.Check("WithFlyoutPool_Phase0_NoCleanupYet", s_cleanupCount == 0);

            H.ClickButton("DropFlyoutCarrier");
            await Harness.Render();
            H.Check("WithFlyoutPool_Phase1_ContentUnmounted", s_cleanupCount == 1);

            H.ClickButton("RemountFlyoutCarrier");
            await Harness.Render();
            var second = H.FindText("flyout-pool-carrier-2");
            H.Check("WithFlyoutPool_Phase2_ReusedInstance", first is not null && ReferenceEquals(first, second));
            H.Check("WithFlyoutPool_Phase2_FlyoutCleared",
                second is not null && WinPrim.FlyoutBase.GetAttachedFlyout(second) is null);
        }
    }

    // An attached flyout Reactor did not install (here an .OnMount write) is not the
    // reconciler's to unmount, so only the pool's own reset can drop it.
    internal class ForeignAttachedFlyoutPoolReturn(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                return VStack(
                    Button("DropForeignFlyout", () => set(1)),
                    Button("RemountForeignFlyout", () => set(2)),
                    phase switch
                    {
                        0 => TextBlock("foreign-flyout-carrier").OnMount(fe =>
                            WinPrim.FlyoutBase.SetAttachedFlyout(fe, new WinUI.Flyout { Content = new WinUI.TextBlock() })),
                        1 => Empty(),
                        _ => TextBlock("foreign-flyout-carrier-2"),
                    });
            });

            await Harness.Render();
            var first = H.FindText("foreign-flyout-carrier");
            H.Check("ForeignFlyoutPool_Phase0_Attached",
                first is not null && WinPrim.FlyoutBase.GetAttachedFlyout(first) is not null);

            H.ClickButton("DropForeignFlyout");
            await Harness.Render();
            H.ClickButton("RemountForeignFlyout");
            await Harness.Render();
            var second = H.FindText("foreign-flyout-carrier-2");
            H.Check("ForeignFlyoutPool_Phase2_ReusedInstance", first is not null && ReferenceEquals(first, second));
            H.Check("ForeignFlyoutPool_Phase2_FlyoutCleared",
                second is not null && second.ReadLocalValue(WinPrim.FlyoutBase.AttachedFlyoutProperty) == DependencyProperty.UnsetValue);
        }
    }

    // Set → unset on a control that stays mounted, for both flyout slots (the attached slot on a
    // TextBlock, Button.Flyout on a Button) and for a MenuFlyout. The TextBlock's flyout content
    // carries its own .WithFlyout, which is released by the unmount walk over that content.
    internal class WithFlyoutDroppedOnUpdate(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            s_cleanupCount = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (dropped, set) = ctx.UseState(false);
                Element text = TextBlock("flyout-unset-text");
                Element button = Button("flyout-unset-button", () => { });
                Element menu = TextBlock("flyout-unset-menu");
                return VStack(
                    Button("DropFlyoutModifier", () => set(true)),
                    dropped ? text : text.WithFlyout(TextBlock("flyout-nested").WithFlyout(Component<CleanupChild>())),
                    dropped ? button : button.WithFlyout(Component<CleanupChild>()),
                    dropped ? menu : menu.WithFlyout(MenuItems(MenuItem("Copy"))));
            });

            await Harness.Render();
            var text = H.FindText("flyout-unset-text");
            var button = H.FindButton("flyout-unset-button");
            var menu = H.FindText("flyout-unset-menu");
            H.Check("WithFlyoutUnset_Phase0_Attached",
                text is not null && WinPrim.FlyoutBase.GetAttachedFlyout(text) is WinUI.Flyout
                && button?.Flyout is WinUI.Flyout
                && menu is not null && WinPrim.FlyoutBase.GetAttachedFlyout(menu) is WinUI.MenuFlyout);
            H.Check("WithFlyoutUnset_Phase0_NoCleanupYet", s_cleanupCount == 0);

            H.ClickButton("DropFlyoutModifier");
            await Harness.Render();
            H.Check("WithFlyoutUnset_Phase1_SameControls",
                ReferenceEquals(text, H.FindText("flyout-unset-text"))
                && button == H.FindButton("flyout-unset-button")
                && ReferenceEquals(menu, H.FindText("flyout-unset-menu")));
            H.Check("WithFlyoutUnset_Phase1_TextFlyoutCleared",
                text is not null && text.ReadLocalValue(WinPrim.FlyoutBase.AttachedFlyoutProperty) == DependencyProperty.UnsetValue);
            H.Check("WithFlyoutUnset_Phase1_ButtonFlyoutCleared",
                button is not null && button.ReadLocalValue(WinUI.Button.FlyoutProperty) == DependencyProperty.UnsetValue);
            H.Check("WithFlyoutUnset_Phase1_MenuFlyoutCleared",
                menu is not null && menu.ReadLocalValue(WinPrim.FlyoutBase.AttachedFlyoutProperty) == DependencyProperty.UnsetValue);
            // One from the Button's content, one from the nested flyout inside the TextBlock's.
            H.Check("WithFlyoutUnset_Phase1_ContentUnmounted", s_cleanupCount == 2);
        }
    }

    // A keyed Memo's modifiers land on its factory output's control, which carries the inner
    // element's tag, so the release can't rely on finding .WithFlyout in that tag.
    internal class KeyedMemoWithFlyoutUnmount(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            s_cleanupCount = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (shown, set) = ctx.UseState(true);
                return VStack(
                    Button("DropFlyoutMemo", () => set(false)),
                    shown
                        ? Memo("flyout-memo", static () => TextBlock("flyout-memo-carrier")).WithFlyout(Component<CleanupChild>())
                        : Empty());
            });

            await Harness.Render();
            var carrier = H.FindText("flyout-memo-carrier");
            H.Check("WithFlyoutMemo_Phase0_Attached",
                carrier is not null && WinPrim.FlyoutBase.GetAttachedFlyout(carrier) is WinUI.Flyout);

            H.ClickButton("DropFlyoutMemo");
            await Harness.Render();
            H.Check("WithFlyoutMemo_Phase1_Removed", H.FindText("flyout-memo-carrier") is null);
            H.Check("WithFlyoutMemo_Phase1_ContentUnmounted", s_cleanupCount == 1);
        }
    }

    // Dropping .WithFlyout in the same update that sets the button's own flyout: argument. The
    // descriptor writes the new flyout first, so the release must take only the flyout the
    // modifier installed and leave the new one in the slot.
    internal class WithFlyoutHandsOffToButtonFlyout(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            s_cleanupCount = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (swapped, set) = ctx.UseState(false);
                return VStack(
                    Button("SwapFlyoutSource", () => set(true)),
                    swapped
                        ? DropDownButton("flyout-handoff", TextBlock("flyout-handoff-own"))
                        : DropDownButton("flyout-handoff").WithFlyout(Component<CleanupChild>()));
            });

            await Harness.Render();
            var dropDown = H.FindButton("flyout-handoff");
            H.Check("WithFlyoutHandoff_Phase0_ModifierFlyout",
                dropDown?.Flyout is WinUI.Flyout);

            H.ClickButton("SwapFlyoutSource");
            await Harness.Render();
            H.Check("WithFlyoutHandoff_Phase1_SameControl", dropDown == H.FindButton("flyout-handoff"));
            H.Check("WithFlyoutHandoff_Phase1_OwnFlyoutKept",
                dropDown?.Flyout is WinUI.Flyout { Content: WinUI.TextBlock { Text: "flyout-handoff-own" } });
            H.Check("WithFlyoutHandoff_Phase1_ModifierContentUnmounted", s_cleanupCount == 1);
        }
    }

    // The button's own flyout: argument arrives while .WithFlyout stays declared, then the modifier
    // is dropped. The argument's flyout keeps its content throughout, and the modifier's content
    // is released only when the modifier goes.
    internal class WithFlyoutKeptBesideButtonFlyout(Harness h) : SelfTestFixtureBase(h)
    {
        private static Element ModifierContent(string text) =>
            TextBlock(text).OnUnmount(static _ => global::System.Threading.Interlocked.Increment(ref s_cleanupCount));

        public override async Task RunAsync()
        {
            s_cleanupCount = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                return VStack(
                    Button("AddOwnFlyout", () => set(1)),
                    Button("DropModifierFlyout", () => set(2)),
                    phase switch
                    {
                        // The modifier's content changes as the argument arrives, so patching the
                        // slot's flyout instead of the modifier's own would overwrite the argument's.
                        0 => DropDownButton("flyout-beside").WithFlyout(ModifierContent("flyout-beside-mod-0")),
                        1 => DropDownButton("flyout-beside", TextBlock("flyout-beside-own")).WithFlyout(ModifierContent("flyout-beside-mod-1")),
                        _ => DropDownButton("flyout-beside", TextBlock("flyout-beside-own")),
                    });
            });

            await Harness.Render();
            var dropDown = H.FindButton("flyout-beside");
            H.Check("WithFlyoutBeside_Phase0_ModifierFlyout", dropDown?.Flyout is WinUI.Flyout);

            H.ClickButton("AddOwnFlyout");
            await Harness.Render();
            H.Check("WithFlyoutBeside_Phase1_OwnFlyoutInstalled",
                dropDown?.Flyout is WinUI.Flyout { Content: WinUI.TextBlock { Text: "flyout-beside-own" } });
            H.Check("WithFlyoutBeside_Phase1_ModifierContentStillMounted", s_cleanupCount == 0);

            H.ClickButton("DropModifierFlyout");
            await Harness.Render();
            H.Check("WithFlyoutBeside_Phase2_SameControl", dropDown == H.FindButton("flyout-beside"));
            H.Check("WithFlyoutBeside_Phase2_OwnFlyoutKept",
                dropDown?.Flyout is WinUI.Flyout { Content: WinUI.TextBlock { Text: "flyout-beside-own" } });
            H.Check("WithFlyoutBeside_Phase2_ModifierContentUnmounted", s_cleanupCount == 1);
        }
    }

    // The modifier is dropped while the button's own flyout: argument stays the same instance, so
    // the descriptor doesn't write it again. The flyout the modifier displaced takes the slot back.
    internal class WithFlyoutDroppedBesideUnchangedButtonFlyout(Harness h) : SelfTestFixtureBase(h)
    {
        private static readonly Element s_own = TextBlock("flyout-unchanged-own");

        public override async Task RunAsync()
        {
            s_cleanupCount = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (dropped, set) = ctx.UseState(false);
                Element dropDown = DropDownButton("flyout-unchanged", s_own);
                return VStack(
                    Button("DropModifierBesideOwn", () => set(true)),
                    dropped ? dropDown : dropDown.WithFlyout(Component<CleanupChild>()));
            });

            await Harness.Render();
            var dropDown = H.FindButton("flyout-unchanged");
            // The modifier is applied after the descriptor's argument, so it holds the slot.
            H.Check("WithFlyoutUnchangedOwn_Phase0_ModifierFlyout",
                dropDown?.Flyout is WinUI.Flyout { Content: not WinUI.TextBlock { Text: "flyout-unchanged-own" } });

            H.ClickButton("DropModifierBesideOwn");
            await Harness.Render();
            H.Check("WithFlyoutUnchangedOwn_Phase1_SameControl", dropDown == H.FindButton("flyout-unchanged"));
            H.Check("WithFlyoutUnchangedOwn_Phase1_OwnFlyoutRestored",
                dropDown?.Flyout is WinUI.Flyout { Content: WinUI.TextBlock { Text: "flyout-unchanged-own" } });
            H.Check("WithFlyoutUnchangedOwn_Phase1_ModifierContentUnmounted", s_cleanupCount == 1);
        }
    }

    // A flyout a Style supplies is not a local value, so dropping .WithFlyout clears the slot and
    // the Style's flyout shows through again. Restoring it as a local value would pin it.
    internal class WithFlyoutDroppedOverStyledFlyout(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            s_cleanupCount = 0;
            var styledFlyout = new WinUI.Flyout { Content = new WinUI.TextBlock { Text = "flyout-styled" } };
            var style = new Style(typeof(WinUI.Button));
            style.Setters.Add(new Setter(WinUI.Button.FlyoutProperty, styledFlyout));
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (dropped, set) = ctx.UseState(false);
                Element button = Button("flyout-styled-button", () => { }).Set(b => b.Style = style);
                return VStack(
                    Button("DropModifierOverStyle", () => set(true)),
                    dropped ? button : button.WithFlyout(Component<CleanupChild>()));
            });

            await Harness.Render();
            var button = H.FindButton("flyout-styled-button");
            H.Check("WithFlyoutStyled_Phase0_ModifierFlyout",
                button is not null && button.Flyout is WinUI.Flyout && !ReferenceEquals(button.Flyout, styledFlyout));

            H.ClickButton("DropModifierOverStyle");
            await Harness.Render();
            H.Check("WithFlyoutStyled_Phase1_SameControl", button == H.FindButton("flyout-styled-button"));
            H.Check("WithFlyoutStyled_Phase1_NoLocalFlyout",
                button is not null && button.ReadLocalValue(WinUI.Button.FlyoutProperty) == DependencyProperty.UnsetValue);
            H.Check("WithFlyoutStyled_Phase1_StyledFlyoutShows",
                button is not null && ReferenceEquals(button.Flyout, styledFlyout));
            H.Check("WithFlyoutStyled_Phase1_ModifierContentUnmounted", s_cleanupCount == 1);
        }
    }

    // A keyed Memo's .WithFlyout over a body that declares its own: both land on one control. The
    // body's, installed first, keeps the slot. Dropping the wrapper's while the key holds (the body
    // isn't re-rendered) leaves the body's in place, and removing the Memo releases it.
    internal class NestedLayerWithFlyout(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var innerUnmounts = 0;
            var outerUnmounts = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                var memo = Memo("flyout-layers", () => TextBlock("flyout-layers-carrier")
                    .WithFlyout(TextBlock("flyout-layers-inner").OnUnmount(_ => innerUnmounts++)));
                return VStack(
                    Button("DropOuterFlyout", () => set(1)),
                    Button("RemoveLayeredMemo", () => set(2)),
                    phase switch
                    {
                        0 => memo.WithFlyout(TextBlock("flyout-layers-outer").OnUnmount(_ => outerUnmounts++)),
                        1 => memo,
                        _ => Empty(),
                    });
            });

            await Harness.Render();
            var carrier = H.FindText("flyout-layers-carrier");
            H.Check("NestedFlyout_Phase0_InnerHoldsSlot",
                carrier is not null && WinPrim.FlyoutBase.GetAttachedFlyout(carrier) is WinUI.Flyout { Content: WinUI.TextBlock { Text: "flyout-layers-inner" } });

            H.ClickButton("DropOuterFlyout");
            await Harness.Render();
            H.Check("NestedFlyout_Phase1_SameControl", ReferenceEquals(carrier, H.FindText("flyout-layers-carrier")));
            H.Check("NestedFlyout_Phase1_InnerKept",
                carrier is not null && WinPrim.FlyoutBase.GetAttachedFlyout(carrier) is WinUI.Flyout { Content: WinUI.TextBlock { Text: "flyout-layers-inner" } });
            H.Check("NestedFlyout_Phase1_InnerStillMounted", innerUnmounts == 0);

            H.ClickButton("RemoveLayeredMemo");
            await Harness.Render();
            H.Check("NestedFlyout_Phase2_InnerReleased", innerUnmounts == 1);
            H.Check("NestedFlyout_Phase2_OuterNeverMounted", outerUnmounts == 0);
        }
    }

    // Two nested keyed Memos with the same key, each declaring .WithFlyout. The inner one installs
    // the flyout. The outer one reuses one .WithFlyout element across renders, so its previous and
    // current declarations are the same instance: a re-render must not let it claim the inner
    // one's flyout, and dropping only its .WithFlyout (its key unchanged) must not release it. The
    // second pair has a Flyout decorator between the Memos, which hold the same control through it.
    internal class EqualKeyNestedMemoWithFlyout(Harness h) : SelfTestFixtureBase(h)
    {
        private static readonly Element s_outer = TextBlock("flyout-same-key-outer");

        public override async Task RunAsync()
        {
            var innerUnmounts = 0;
            var decoratedInnerUnmounts = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                var memo = Memo("flyout-same-key", () => Memo("flyout-same-key", static () => TextBlock("flyout-same-key-carrier"))
                    .WithFlyout(TextBlock("flyout-same-key-inner").OnUnmount(_ => innerUnmounts++)));
                var decorated = Memo("flyout-same-key-decorated", () => Flyout(
                    Memo("flyout-same-key-decorated", static () => TextBlock("flyout-same-key-decorated-carrier"))
                        .WithFlyout(TextBlock("flyout-same-key-decorated-inner").OnUnmount(_ => decoratedInnerUnmounts++)),
                    TextBlock("flyout-same-key-popup")));
                return VStack(
                    Button("RerenderSameKeyFlyout", () => set(1)),
                    Button("DropOuterSameKeyFlyout", () => set(2)),
                    TextBlock($"same-key-phase-{phase}"),
                    phase < 2 ? memo.WithFlyout(s_outer) : memo,
                    phase < 2 ? decorated.WithFlyout(s_outer) : decorated);
            });

            await Harness.Render();
            var carrier = H.FindText("flyout-same-key-carrier");
            bool InnerHoldsSlot() => carrier is not null
                && WinPrim.FlyoutBase.GetAttachedFlyout(carrier) is WinUI.Flyout { Content: WinUI.TextBlock { Text: "flyout-same-key-inner" } };
            H.Check("SameKeyFlyout_Phase0_InnerHoldsSlot", InnerHoldsSlot());

            H.ClickButton("RerenderSameKeyFlyout");
            await Harness.Render();
            H.Check("SameKeyFlyout_Phase1_Rerendered", H.FindText("same-key-phase-1") is not null);
            H.Check("SameKeyFlyout_Phase1_InnerKept", InnerHoldsSlot());

            H.ClickButton("DropOuterSameKeyFlyout");
            await Harness.Render();
            H.Check("SameKeyFlyout_Phase2_SameControl", ReferenceEquals(carrier, H.FindText("flyout-same-key-carrier")));
            H.Check("SameKeyFlyout_Phase2_InnerKept", InnerHoldsSlot());
            H.Check("SameKeyFlyout_Phase2_InnerStillMounted", innerUnmounts == 0);
            var decoratedCarrier = H.FindText("flyout-same-key-decorated-carrier");
            H.Check("SameKeyFlyout_Phase2_DecoratorFlyoutKept", decoratedCarrier is not null
                && WinPrim.FlyoutBase.GetAttachedFlyout(decoratedCarrier) is WinUI.Flyout { Content: WinUI.TextBlock { Text: "flyout-same-key-popup" } });
            H.Check("SameKeyFlyout_Phase2_DecoratedInnerStillMounted", decoratedInnerUnmounts == 0);
        }
    }
    // A resource refresh re-runs a keyed Memo's factory, so the .WithFlyout of every layer inside it
    // is rebuilt and its array-backed VStack content is unequal to the declaration recorded at
    // install. The layer that installed the flyout must still patch it, or the content's Theme.Ref
    // values stay stale. Three installers: a Memo body (the control's owner), an inner keyed Memo
    // inside an outer Memo's factory, one under an outer Memo with the same key, and a flyout decorator's own .WithFlyout. A Memo's .WithFlyout over an installing body keeps yielding.
    // The plain re-render is the negative control: only the refresh picks the resource edit up.
    internal class KeyedMemoWithFlyoutResourceRefresh(Harness h) : SelfTestFixtureBase(h)
    {
        private const string AppKey = "ReactorSelfTestFlyoutRefreshBrush";

        private static Element ProbeContent() =>
            VStack(TextBlock("flyout-refresh-probe").Foreground(Theme.Ref(AppKey)), TextBlock("flyout-refresh-tail"));

        public override async Task RunAsync()
        {
            var resources = new ResourceDictionary { [AppKey] = new SolidColorBrush(Colors.Red) };
            Application.Current.Resources.MergedDictionaries.Add(resources);
            ThemeRef.InvalidateResolutionCache();

            using var host = new ReactorHostControl();
            Action<int>? setTick = null;
            host.Mount(ctx =>
            {
                var (tick, set) = ctx.UseState(0);
                setTick = set;
                return VStack(
                    Memo("flyout-refresh", static () => TextBlock("flyout-refresh-owner").WithFlyout(ProbeContent()))
                        .WithFlyout(TextBlock($"flyout-refresh-outer-{tick}")),
                    Memo("flyout-refresh-wrap", static () => Memo("flyout-refresh-inner", static () => TextBlock("flyout-refresh-nested"))
                        .WithFlyout(ProbeContent())),
                    // Equal keys: the refresh re-walks the outer one too, which must keep yielding.
                    Memo("flyout-refresh-wrap-2", static () => Memo("flyout-refresh-same", static () =>
                            Memo("flyout-refresh-same", static () => TextBlock("flyout-refresh-same-key")).WithFlyout(ProbeContent()))
                        .WithFlyout(TextBlock("flyout-refresh-same-outer"))),
                    // A flyout decorator's own .WithFlyout, on the target control it shares.
                    Memo("flyout-refresh-decorated", static () => Flyout(TextBlock("flyout-refresh-decorated"), TextBlock("flyout-refresh-popup"))
                        .WithFlyout(ProbeContent())));
            });
            H.SetContent(new WinUI.Border { Child = host });
            using var isolation = ThemeResourceListeners.IsolateForTest(host);
            try
            {
                await host.WaitForIdleAsync();
                var carriers = new[] { "flyout-refresh-owner", "flyout-refresh-nested", "flyout-refresh-same-key", "flyout-refresh-decorated" }
                    .Select(text => FindText(host, text)).ToArray();
                var flyouts = carriers
                    .Select(carrier => carrier is null ? null : WinPrim.FlyoutBase.GetAttachedFlyout(carrier) as WinUI.Flyout).ToArray();
                string Describe() => string.Join(",", flyouts.Select(f => ProbeColor(f)?.ToString() ?? "none"));
                H.Check("WithFlyoutRefresh_InitialRed", flyouts.All(f => ProbeColor(f) == Colors.Red), Describe());

                resources[AppKey] = new SolidColorBrush(Colors.Blue);
                setTick!(1);
                await host.WaitForIdleAsync();
                H.Check("WithFlyoutRefresh_RerenderAloneIsStale", flyouts.All(f => ProbeColor(f) == Colors.Red), Describe());

                Theme.NotifyResourcesChanged();
                await host.WaitForIdleAsync();
                // The decorator writes its own flyout to the slot it shares with the modifier, so the
                // decorated carrier is checked through the modifier flyout it captured instead.
                H.Check("WithFlyoutRefresh_SameFlyouts", carriers.Zip(flyouts).Take(3).All(p =>
                    p.First is not null && ReferenceEquals(WinPrim.FlyoutBase.GetAttachedFlyout(p.First), p.Second)));
                H.Check("WithFlyoutRefresh_OwnerNotifiedIsBlue", ProbeColor(flyouts[0]) == Colors.Blue, Describe());
                H.Check("WithFlyoutRefresh_NestedMemoNotifiedIsBlue", ProbeColor(flyouts[1]) == Colors.Blue, Describe());
                H.Check("WithFlyoutRefresh_EqualKeyNotifiedIsBlue", ProbeColor(flyouts[2]) == Colors.Blue, Describe());
                H.Check("WithFlyoutRefresh_DecoratorLayerNotifiedIsBlue", ProbeColor(flyouts[3]) == Colors.Blue, Describe());
            }
            finally
            {
                Application.Current.Resources.MergedDictionaries.Remove(resources);
                ThemeRef.InvalidateResolutionCache();
                H.SetContent(null);
            }
        }

        // Walks the logical tree: the host's visual tree may not be realized yet when it isn't the
        // only content on screen.
        private static WinUI.TextBlock? FindText(object? node, string text) => node switch
        {
            WinUI.TextBlock { Text: var t } tb when t == text => tb,
            WinUI.ContentControl cc => FindText(cc.Content, text),
            WinUI.Border b => FindText(b.Child, text),
            WinUI.Panel p => p.Children.Select(child => FindText(child, text)).FirstOrDefault(found => found is not null),
            _ => null,
        };

        // Null when another layer's content took the flyout over, as well as when nothing is there.
        private static global::Windows.UI.Color? ProbeColor(WinUI.Flyout? flyout)
            => flyout?.Content is WinUI.Panel { Children.Count: > 0 } panel
               && panel.Children[0] is WinUI.TextBlock { Text: "flyout-refresh-probe", Foreground: SolidColorBrush brush }
                ? brush.Color
                : null;
    }}