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
            // ActionIcon is a dependency property, so removing the slot clears the local value
            // and the Toolkit style's default comes back. That default is a glyph string, which
            // the typed ActionIcon getter cannot return, so read it through GetValue.
            var styled = card.GetValue(SettingsCard.ActionIconProperty);
            H.Check("InferredSlots_ActionIconReleased", !ReferenceEquals(styled, actionIcon) &&
                card.ReadLocalValue(SettingsCard.ActionIconProperty) == Microsoft.UI.Xaml.DependencyProperty.UnsetValue);
            // The remount check below only guards the GetValue read while this holds.
            H.Check("InferredSlots_StyleActionIconIsNotIconElement", styled is not null and not Microsoft.UI.Xaml.Controls.IconElement);

            // Re-adding the icon over that style value must not read it through the typed getter.
            H.ClickButton("AdvanceInferred");
            await Harness.Render();
            H.Check("InferredSlots_ActionIconRemountedOverStyleValue",
                card.GetValue(SettingsCard.ActionIconProperty) is FontIcon { Glyph: "\uE710" });
            H.Check("InferredSlots_HeaderSwappedBackToElement", card.Header is TextBlock { Text: "rich header" });
        }
    }
}
