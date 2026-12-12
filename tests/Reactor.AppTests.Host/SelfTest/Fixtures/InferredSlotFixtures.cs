using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Wrappers;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

// No [WrapElementSlot]: the generator infers every slot (issue #1797).
[GenerateReactorWrapper(typeof(SettingsCard), Exclude = new[] { "CommandParameter" })]
internal partial record InferredCardElement;

/// <summary>
/// An <see cref="Microsoft.UI.Xaml.Controls.IconElement"/>-typed dependency property whose metadata default is a glyph
/// string, as Toolkit 8.3.260402-preview2's <c>SettingsCard.ActionIcon</c> was. Once an icon slot
/// releases it, the effective value is that string and the typed getter throws on it.
/// </summary>
public sealed partial class StringDefaultIconControl : Microsoft.UI.Xaml.FrameworkElement
{
    public const string DefaultGlyph = "\uE974";

    public static readonly Microsoft.UI.Xaml.DependencyProperty GlyphIconProperty =
        Microsoft.UI.Xaml.DependencyProperty.Register(nameof(GlyphIcon), typeof(Microsoft.UI.Xaml.Controls.IconElement),
            typeof(StringDefaultIconControl), new Microsoft.UI.Xaml.PropertyMetadata(DefaultGlyph));

    public Microsoft.UI.Xaml.Controls.IconElement GlyphIcon
    {
        get => (Microsoft.UI.Xaml.Controls.IconElement)GetValue(GlyphIconProperty);
        set => SetValue(GlyphIconProperty, value);
    }
}

[GenerateReactorWrapper(typeof(StringDefaultIconControl), AutoDiscover = false, Include = new[] { "GlyphIcon" }, RegisterAssembly = false)]
internal partial record StringDefaultIconElement;

/// <summary>
/// A bare Toolkit <see cref="SettingsCard"/> wrapper gets text-or-element <c>Header</c> and
/// <c>Description</c> slots and <c>IconData</c> icon slots for <c>HeaderIcon</c> and <c>ActionIcon</c>
/// (it takes <c>FontIcon(...)</c> directly), and each one mounts, swaps between text and element,
/// and releases on the live control.
/// </summary>
internal static class InferredSlotFixtures
{
    internal class BareSettingsCard(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            // Code-only selftest Application: root the Toolkit metadata so the template loads.
            ReactorApp.RegisterControlAssembly(new global::CommunityToolkit.WinUI.Controls.SettingsControlsRns.
                CommunityToolkit_WinUI_Controls_SettingsControls_XamlTypeInfo.XamlMetaDataProvider());
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                var card = phase == 1
                    ? InferredCardElement.SettingsCard(
                        header: "plain header",
                        descriptionContent: TextBlock("rich description"),
                        headerIcon: FontIcon("\uE8A4"),
                        content: TextBlock("card content"))
                    : InferredCardElement.SettingsCard(
                        headerContent: TextBlock("rich header"),
                        description: "plain description",
                        headerIcon: FontIcon("\uE8A4"),
                        actionIcon: FontIcon(phase == 0 ? "\uE72A" : "\uE710"),
                        content: TextBlock("card content"));
                return VStack(Button("AdvanceInferred", () => set(phase + 1)), card);
            });

            await Harness.Render();

            var card = H.FindControl<SettingsCard>(_ => true);
            H.Check("InferredSlots_CardMounted", card is not null);
            if (card is null)
                return;

            H.Check("InferredSlots_HeaderElementMounted", card.Header is TextBlock { Text: "rich header" });
            H.Check("InferredSlots_DescriptionIsNativeString", card.Description as string == "plain description");
            H.Check("InferredSlots_HeaderIconMounted", card.HeaderIcon is FontIcon);
            var actionIcon = card.ActionIcon as FontIcon;
            H.Check("InferredSlots_ActionIconMounted", actionIcon is { Glyph: "\uE72A" });
            H.Check("InferredSlots_ContentStillTheContentSlot", card.Content is TextBlock { Text: "card content" });
            var headerIcon = card.HeaderIcon;

            // Swap Header to text and Description to an element, and drop ActionIcon.
            H.ClickButton("AdvanceInferred");
            await Harness.Render();
            H.Check("InferredSlots_HeaderSwappedToText", card.Header as string == "plain header");
            H.Check("InferredSlots_DescriptionSwappedToElement", card.Description is TextBlock { Text: "rich description" });
            H.Check("InferredSlots_HeaderIconReconciledInPlace", ReferenceEquals(card.HeaderIcon, headerIcon));
            // ActionIcon is a dependency property, so removing the slot puts back the local value the
            // control had before the slot wrote it: the Toolkit constructor's chevron FontIcon.
            // A release that only called ClearValue would leave ActionIcon null here.
            var restored = card.ReadLocalValue(SettingsCard.ActionIconProperty);
            H.Check("InferredSlots_ActionIconReleased", !ReferenceEquals(restored, actionIcon) &&
                ReferenceEquals(card.GetValue(SettingsCard.ActionIconProperty), restored));
            H.Check("InferredSlots_ActionIconCtorDefaultRestored",
                restored is FontIcon { Glyph: "\uE974", MirroredWhenRightToLeft: true });

            // Re-adding the icon writes over the restored constructor default.
            H.ClickButton("AdvanceInferred");
            await Harness.Render();
            H.Check("InferredSlots_ActionIconRemountedOverCtorDefault",
                card.ActionIcon is FontIcon { Glyph: "\uE710" });
            H.Check("InferredSlots_HeaderSwappedBackToElement", card.Header is TextBlock { Text: "rich header" });
        }
    }

    /// <summary>
    /// An inferred icon slot over a property whose default the typed getter cannot return
    /// releases to that default and mounts over it again, reading it only through GetValue.
    /// </summary>
    internal class StringDefaultIconSlot(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                var icon = phase == 1 ? null : FontIcon(phase == 0 ? "\uE72A" : "\uE710");
                return VStack(Button("AdvanceStringDefaultIcon", () => set(phase + 1)),
                    StringDefaultIconElement.StringDefaultIconControl(glyphIcon: icon));
            });

            await Harness.Render();

            var control = H.FindControl<StringDefaultIconControl>(_ => true);
            H.Check("StringDefaultIcon_Mounted", control?.GlyphIcon is FontIcon { Glyph: "\uE72A" });
            if (control is null)
                return;

            // With no local value to restore, the release clears the property, so the string
            // default is the effective value. The remount below only guards the typed getter
            // while this holds.
            H.ClickButton("AdvanceStringDefaultIcon");
            await Harness.Render();
            H.Check("StringDefaultIcon_ReleasedToStringDefault",
                control.GetValue(StringDefaultIconControl.GlyphIconProperty) as string == StringDefaultIconControl.DefaultGlyph &&
                control.ReadLocalValue(StringDefaultIconControl.GlyphIconProperty) == Microsoft.UI.Xaml.DependencyProperty.UnsetValue);

            H.ClickButton("AdvanceStringDefaultIcon");
            await Harness.Render();
            H.Check("StringDefaultIcon_RemountedOverStringDefault", control.GlyphIcon is FontIcon { Glyph: "\uE710" });
        }
    }
}
