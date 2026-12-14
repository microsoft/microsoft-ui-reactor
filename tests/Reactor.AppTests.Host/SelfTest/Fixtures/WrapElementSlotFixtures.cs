using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Reactor.Wrappers;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

// A DP-backed object property with a non-null default, so ClearValue and a null write differ.
public sealed partial class TextSlotControl : Control
{
    public const string DefaultHeader = "default-header";

    public static Microsoft.UI.Xaml.DependencyProperty HeaderProperty { get; } =
        Microsoft.UI.Xaml.DependencyProperty.Register(nameof(Header), typeof(object), typeof(TextSlotControl),
            new Microsoft.UI.Xaml.PropertyMetadata(DefaultHeader));

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }
}

[GenerateReactorWrapper(typeof(TextSlotControl), RegisterAssembly = false)]
[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "Header")]
internal partial record TextSlotElement;

/// <summary>
/// Exercises the generated <c>[WrapElementSlot]</c> bridge end-to-end against a live
/// WinUI <see cref="TabView"/> — the framework control whose <c>TabStripHeader</c> slot
/// is declared with the attribute. Covers the three transitions the generated
/// <c>ImperativeBridged</c> entry must handle:
/// <list type="number">
///   <item>mount — the slot element materializes onto the control property,</item>
///   <item>update — a content change reconciles in place (same control reused),</item>
///   <item>removal — setting the slot to <c>null</c> clears the control property.</item>
/// </list>
/// </summary>
internal static class WrapElementSlotFixtures
{
    // Counts its own unmounts, so a test can see the slot tore down the child it mounted.
    private sealed class OwnedProbe : Component
    {
        public static int Unmounts;

        public override Element Render()
        {
            UseEffect(() => () => { Unmounts++; }, 0);
            return TextBlock("owned");
        }
    }

    internal class TabStripHeaderMountUpdateRemove(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                Element? header = phase switch
                {
                    0 => TextBlock("slot-v1"),
                    1 => TextBlock("slot-v2"),
                    _ => null,
                };
                var tab = TabView(new TabViewItemData("Tab1", TextBlock("body")))
                    with { TabStripHeader = header };
                return VStack(Button("AdvanceSlot", () => set(phase + 1)), tab);
            });

            await Harness.Render();

            var tabView = H.FindControl<TabView>(_ => true);
            H.Check("WrapElementSlot_TabViewMounted", tabView is not null);
            // The check above already reports the miss; throwing would truncate the TAP
            // stream and hide every later check (issue #998).
            if (tabView is null)
                return;

            // Phase 0 — mount: the slot element is on the control property.
            var header0 = tabView.TabStripHeader as TextBlock;
            H.Check("WrapElementSlot_HeaderMounted", header0 is not null && header0.Text == "slot-v1");

            // Phase 1 — update: content changes; the SAME TextBlock is reused (state-preserving
            // reconcile, not remount).
            H.ClickButton("AdvanceSlot");
            await Harness.Render();
            var header1 = tabView.TabStripHeader as TextBlock;
            H.Check("WrapElementSlot_HeaderUpdatedInPlace",
                header1 is not null && header1.Text == "slot-v2" && ReferenceEquals(header0, header1));

            // Phase 2 — removal: the slot goes null; the control property is cleared.
            H.ClickButton("AdvanceSlot");
            await Harness.Render();
            H.Check("WrapElementSlot_HeaderRemoved", tabView.TabStripHeader is null);
        }
    }

    /// <summary>
    /// A slot owns only the child it mounted. A value written to the control property by
    /// someone else stays when the slot element is removed or the control unmounts, and the
    /// slot's own child is still torn down.
    /// </summary>
    internal class TabStripHeaderLeavesForeignValue(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            OwnedProbe.Unmounts = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                Element body = phase < 3
                    ? TabView(new TabViewItemData("Tab1", TextBlock("body")))
                        with { TabStripHeader = phase is 0 or 2 ? Component<OwnedProbe>() : null }
                    : TextBlock("gone");
                return VStack(Button("AdvanceForeign", () => set(phase + 1)), body);
            });

            await Harness.Render();

            var tabView = H.FindControl<TabView>(_ => true);
            H.Check("WrapElementSlot_Foreign_TabViewMounted", tabView is not null);
            if (tabView is null)
                return;

            var foreign = new TextBlock { Text = "foreign" };
            tabView.TabStripHeader = foreign;

            // Phase 1: the slot element is removed.
            H.ClickButton("AdvanceForeign");
            await Harness.Render();
            H.Check("WrapElementSlot_Foreign_ValueKept", ReferenceEquals(tabView.TabStripHeader, foreign));
            H.Check("WrapElementSlot_Foreign_OwnedChildUnmounted", OwnedProbe.Unmounts == 1);

            // Phase 2: a new slot element takes the property back.
            H.ClickButton("AdvanceForeign");
            await Harness.Render();
            H.Check("WrapElementSlot_Foreign_SlotRemounted", !ReferenceEquals(tabView.TabStripHeader, foreign)
                && tabView.TabStripHeader is not null);

            // Phase 3: the TabView unmounts while a foreign value sits in the property.
            var foreignAtUnmount = new TextBlock { Text = "foreign-at-unmount" };
            tabView.TabStripHeader = foreignAtUnmount;
            H.ClickButton("AdvanceForeign");
            await Harness.Render();
            H.Check("WrapElementSlot_Foreign_KeptAtUnmount", ReferenceEquals(tabView.TabStripHeader, foreignAtUnmount));
            H.Check("WrapElementSlot_Foreign_OwnedChildUnmountedWithControl", OwnedProbe.Unmounts == 2);
        }
    }

    /// <summary>
    /// A text-or-element slot on a DP-backed <c>object</c> property: the element wins, otherwise
    /// the string is written natively, and only the slot's own values are ever released.
    /// </summary>
    internal class TextOrElementSlot(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            OwnedProbe.Unmounts = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                var element = phase switch
                {
                    0 => new TextSlotElement { Header = "t1" },
                    1 => new TextSlotElement { Header = "t1", HeaderContent = Component<OwnedProbe>() },
                    2 => new TextSlotElement { Header = "t2" },
                    3 => new TextSlotElement(),
                    4 => new TextSlotElement { Header = "t4" },
                    5 => new TextSlotElement(),
                    6 => new TextSlotElement { Header = "t6", HeaderContent = Empty() },
                    7 => new TextSlotElement(),
                    _ => new TextSlotElement { Header = "t8" },
                };
                Element body = phase < 9 ? element : TextBlock("gone");
                return VStack(Button("AdvanceText", () => set(phase + 1)), body);
            });

            await Harness.Render();

            var control = H.FindControl<TextSlotControl>(_ => true);
            H.Check("WrapElementSlot_Text_ControlMounted", control is not null);
            if (control is null)
                return;

            async Task Advance()
            {
                H.ClickButton("AdvanceText");
                await Harness.Render();
            }

            H.Check("WrapElementSlot_Text_StringWritten", control.Header as string == "t1");

            await Advance(); // 1: element added
            H.Check("WrapElementSlot_Text_ElementWins", control.Header is Microsoft.UI.Xaml.UIElement);

            await Advance(); // 2: element removed, new text
            H.Check("WrapElementSlot_Text_TextAfterElement", control.Header as string == "t2");
            H.Check("WrapElementSlot_Text_ElementUnmounted", OwnedProbe.Unmounts == 1);

            await Advance(); // 3: text unset
            H.Check("WrapElementSlot_Text_UnsetRestoresDefault", control.Header as string == TextSlotControl.DefaultHeader);

            await Advance(); // 4: text again, then someone else writes a string
            control.Header = "foreign";
            await Advance(); // 5: text unset
            H.Check("WrapElementSlot_Text_ForeignStringKept", control.Header as string == "foreign");

            await Advance(); // 6: Empty() wins over the text and writes null
            H.Check("WrapElementSlot_Text_EmptyWritesNull", control.Header is null);
            // A foreign string equal to the suppressed text is still not the slot's.
            control.Header = "t6";
            await Advance(); // 7: both unset
            H.Check("WrapElementSlot_Text_SuppressedTextNotReleased", control.Header as string == "t6");

            await Advance(); // 8: text, written over the foreign "t6"
            await Advance(); // 9: unmount while showing the slot's own text
            // The slot gives back the local value it found when it wrote its text (issue #1796).
            H.Check("WrapElementSlot_Text_UnmountRestoresFoundValue", control.Header as string == "t6");
        }
    }

    /// <summary>
    /// TabStripHeader is a dependency property, so removing the slot element and unmounting
    /// the control both release it with ClearValue and a style value shows again.
    /// </summary>
    internal class TabStripHeaderRestoresStyleValue(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                Element? header = phase switch
                {
                    0 => TextBlock("owned-1"),
                    2 => TextBlock("owned-2"),
                    _ => null,
                };
                Element body = phase < 3
                    ? TabView(new TabViewItemData("Tab1", TextBlock("body"))) with { TabStripHeader = header }
                    : TextBlock("gone");
                return VStack(Button("AdvanceStyled", () => set(phase + 1)), body);
            });

            await Harness.Render();

            var tabView = H.FindControl<TabView>(_ => true);
            H.Check("WrapElementSlot_Style_TabViewMounted", tabView is not null);
            if (tabView is null)
                return;

            const string styled = "styled-header";
            tabView.Style = new Microsoft.UI.Xaml.Style(typeof(Microsoft.UI.Xaml.Controls.TabView))
            {
                Setters = { new Microsoft.UI.Xaml.Setter(Microsoft.UI.Xaml.Controls.TabView.TabStripHeaderProperty, styled) },
            };
            H.Check("WrapElementSlot_Style_LocalWins", tabView.TabStripHeader is TextBlock { Text: "owned-1" });

            // Phase 1: slot removed, so the style value comes back.
            H.ClickButton("AdvanceStyled");
            await Harness.Render();
            H.Check("WrapElementSlot_Style_RestoredAfterRemoval", tabView.TabStripHeader as string == styled);

            // Phase 2: a new slot element mounts over the style value.
            H.ClickButton("AdvanceStyled");
            await Harness.Render();
            H.Check("WrapElementSlot_Style_Remounted", tabView.TabStripHeader is TextBlock { Text: "owned-2" });

            // Phase 3: the TabView unmounts, releasing its owned child and the local value.
            H.ClickButton("AdvanceStyled");
            await Harness.Render();
            H.Check("WrapElementSlot_Style_RestoredAfterUnmount", tabView.TabStripHeader as string == styled);
        }
    }

    /// <summary>
    /// An icon slot (an <c>IconElement</c> control property surfaced as <c>IconData?</c>) against
    /// the live Toolkit <see cref="CommunityToolkit.WinUI.Controls.SettingsCard"/>: the icon mounts,
    /// a glyph change patches the same icon, equal data keeps it, a different icon kind swaps it,
    /// and removal and unmount release <c>HeaderIcon</c>.
    /// </summary>
    internal class HeaderIconData(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            // The code-only selftest Application does not load the Toolkit's XAML metadata itself.
            ReactorApp.RegisterControlAssembly(new global::CommunityToolkit.WinUI.Controls.SettingsControlsRns.
                CommunityToolkit_WinUI_Controls_SettingsControls_XamlTypeInfo.XamlMetaDataProvider());
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                IconData? icon = phase switch
                {
                    0 => FontIcon("\uE701"),
                    1 or 2 => FontIcon("\uE702"),
                    3 => SymbolIcon("Home"),
                    5 => SymbolIcon("Add"),
                    _ => null,
                };
                Element card = phase < 6
                    ? IconSlotCardElement.SettingsCard(header: $"card-{phase}", headerIcon: icon)
                    : TextBlock("gone");
                return VStack(Button("AdvanceIcon", () => set(phase + 1)), card);
            });

            await Harness.Render();

            var card = H.FindControl<CommunityToolkit.WinUI.Controls.SettingsCard>(_ => true);
            H.Check("WrapElementSlot_Icon_CardMounted", card is not null);
            if (card is null)
                return;

            var font0 = card.HeaderIcon as FontIcon;
            H.Check("WrapElementSlot_Icon_Mounted", font0 is { Glyph: "\uE701" });

            async Task Advance()
            {
                H.ClickButton("AdvanceIcon");
                await Harness.Render();
            }

            await Advance();
            H.Check("WrapElementSlot_Icon_PatchedInPlace",
                card.HeaderIcon is FontIcon { Glyph: "\uE702" } font1 && ReferenceEquals(font0, font1));

            // Equal data on a re-render (the header still changes) keeps the mounted icon. The
            // generator's equal-data skip and PatchIcon both keep it, so the skip itself is
            // pinned by the generator unit tests, not here.
            await Advance();
            H.Check("WrapElementSlot_Icon_IdentityKeptOnRerender",
                ReferenceEquals(card.HeaderIcon, font0) && card.Header as string == "card-2");

            await Advance();
            H.Check("WrapElementSlot_Icon_KindSwapped",
                card.HeaderIcon is SymbolIcon { Symbol: Symbol.Home });

            await Advance();
            H.Check("WrapElementSlot_Icon_Removed",
                card.HeaderIcon is null && card.ReadLocalValue(CommunityToolkit.WinUI.Controls.SettingsCard.HeaderIconProperty)
                    == Microsoft.UI.Xaml.DependencyProperty.UnsetValue);

            // An icon comes back, then the card unmounts: the icon property is released.
            await Advance();
            H.Check("WrapElementSlot_Icon_Remounted", card.HeaderIcon is SymbolIcon { Symbol: Symbol.Add });

            await Advance();
            H.Check("WrapElementSlot_Icon_ReleasedOnUnmount",
                card.ReadLocalValue(CommunityToolkit.WinUI.Controls.SettingsCard.HeaderIconProperty)
                    == Microsoft.UI.Xaml.DependencyProperty.UnsetValue);
        }
    }
}

/// <summary>The Toolkit SettingsCard with its <c>IconElement</c> HeaderIcon as an icon slot.</summary>
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.SettingsCard))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot("HeaderIcon")]
internal partial record IconSlotCardElement;
