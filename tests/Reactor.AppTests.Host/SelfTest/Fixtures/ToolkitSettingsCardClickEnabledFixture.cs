// The sample also declares WctControls.SettingsCard (the Invoke-capable card); this fixture reads the Toolkit type.
using SettingsCard = CommunityToolkit.WinUI.Controls.SettingsCard;
using Microsoft.UI.Xaml;
using WctControls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

// Issue #1794: the generated SettingsCard wrapper pairs ButtonBase.Click with
// IsClickEnabled, so onClick alone makes the card clickable and an explicit
// isClickEnabled still wins.
internal sealed class ToolkitSettingsCardClickEnabledFixture(Harness h) : SelfTestFixtureBase(h)
{
    private const string Name = "Toolkit_SettingsCard_ClickEnablesCard";

    public override async Task RunAsync()
    {
        using var host = H.CreateHost();
        Action onClick = static () => { };
        SettingsCard? original = null;

        async Task Show(string phase, Optional<bool> isClickEnabled, Action? click, bool expected, bool expectLocal)
        {
            host.Mount(_ => SettingsCardElement.SettingsCard(header: "Card", isClickEnabled: isClickEnabled, onClick: click));
            await host.WaitForIdleAsync();
            await Harness.Render();
            var card = H.FindControl<SettingsCard>(_ => true)
                ?? throw new InvalidOperationException("Generated SettingsCard was not mounted.");
            original ??= card;
            var local = card.ReadLocalValue(SettingsCard.IsClickEnabledProperty);
            bool hasLocal = !ReferenceEquals(local, DependencyProperty.UnsetValue);
            string detail = $"IsClickEnabled={card.IsClickEnabled}, local={(hasLocal ? local : "unset")}, " +
                $"retained={ReferenceEquals(original, card)}";
            Console.WriteLine($"# {Name} {phase}: {detail}");
            H.Check($"{Name}_{phase}",
                ReferenceEquals(original, card) && card.IsClickEnabled == expected && hasLocal == expectLocal, detail);
        }

        await Show("NoCallbackLeavesDefault", default, null, expected: false, expectLocal: false);
        await Show("CallbackEnables", default, onClick, expected: true, expectLocal: true);
        await Show("RemovedCallbackClears", default, null, expected: false, expectLocal: false);
        await Show("ExplicitFalseWins", false, onClick, expected: false, expectLocal: true);
        await Show("ExplicitTrueWithoutCallback", true, null, expected: true, expectLocal: true);
    }
}
