using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Wrappers;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using WinUI = Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

// Issue #1793: a full wrapper of a ButtonBase-derived control surfaces a Reactor Command.
[GenerateReactorWrapper(typeof(WinUI.HyperlinkButton), RegisterAssembly = false)]
[WrapCommand(Label = "Content")]
internal partial record CommandHyperlinkWrapperElement;

[GenerateReactorWrapper(typeof(SettingsCard))]
[WrapElementSlot("HeaderIcon")]
[WrapCommand(Label = "Header", Description = "Description", Icon = "HeaderIcon")]
internal partial record CommandSettingsCardElement;

/// <summary>
/// Issue #1793. A generated wrapper of a ButtonBase-derived control binds a Reactor
/// <see cref="Command"/> the way <c>Button(Command)</c> does. The hyperlink half invokes the
/// native peer and compares the enabled state with a built-in <c>Button(Command)</c> rendered
/// beside it through the same states. The settings-card half checks the [WrapCommand] metadata
/// mapping on the Toolkit card.
/// </summary>
internal sealed class WrapperCommandFixture(Harness h) : SelfTestFixtureBase(h)
{
    private const string Name = "WrapperCommand";

    public override async Task RunAsync()
    {
        await HyperlinkDispatchAndEnabledState();
        await SettingsCardMetadata();
    }

    private async Task HyperlinkDispatchAndEnabledState()
    {
        int runs = 0, clicks = 0;
        Command Cmd(bool canExecute = true) => new()
        {
            Label = "Run",
            Description = "Runs it",
            CanExecute = canExecute,
            Execute = () => runs++,
        };
        using var host = H.CreateHost();

        async Task<(WinUI.HyperlinkButton Wrapped, WinUI.Button BuiltIn)> Show(
            Command? command, Action? onClick = null, bool? isEnabled = null)
        {
            Element wrapped = CommandHyperlinkWrapperElement.HyperlinkButton(command: command, onClick: onClick);
            Element builtIn = command is null ? Button("Run") : Button(command);
            if (isEnabled is { } enabled)
            {
                wrapped = wrapped.IsEnabled(enabled);
                builtIn = builtIn.IsEnabled(enabled);
            }
            host.Mount(_ => VStack(wrapped, builtIn));
            await host.WaitForIdleAsync();
            await Harness.Render();
            return (H.FindControl<WinUI.HyperlinkButton>(_ => true)
                    ?? throw new InvalidOperationException("Wrapped HyperlinkButton was not mounted."),
                H.FindControl<WinUI.Button>(b => b.Content as string == "Run")
                    ?? throw new InvalidOperationException("Built-in Button was not mounted."));
        }

        void CheckEnabled(string phase, (WinUI.HyperlinkButton Wrapped, WinUI.Button BuiltIn) controls, bool expected) =>
            H.Check($"{Name}_{phase}_IsEnabledMatchesButton",
                controls.Wrapped.IsEnabled == expected && controls.BuiltIn.IsEnabled == expected,
                $"wrapped={controls.Wrapped.IsEnabled}, Button(Command)={controls.BuiltIn.IsEnabled}, expected={expected}");

        var controls = await Show(Cmd());
        var original = controls.Wrapped;
        H.Check($"{Name}_LabelShownAsContent", (original.Content as WinUI.TextBlock)?.Text == "Run",
            $"content={original.Content}");
        H.Check($"{Name}_DescriptionIsToolTip", WinUI.ToolTipService.GetToolTip(original) as string == "Runs it");
        CheckEnabled("Mount", controls, true);

        Invoke(original);
        H.Check($"{Name}_InvokeRunsCommand", await Harness.WaitFor(() => runs == 1), $"runs={runs}");

        controls = await Show(Cmd(), onClick: () => clicks++);
        Invoke(controls.Wrapped);
        bool clicked = await Harness.WaitFor(() => clicks == 1);
        H.Check($"{Name}_OnClickTakesPrecedence", clicked && runs == 1, $"clicks={clicks}, runs={runs}");

        controls = await Show(Cmd(canExecute: false));
        H.Check($"{Name}_RetainedNativeControl", ReferenceEquals(original, controls.Wrapped));
        CheckEnabled("CannotExecute", controls, false);

        controls = await Show(Cmd());
        CheckEnabled("CanExecuteAgain", controls, true);
        Invoke(controls.Wrapped);
        H.Check($"{Name}_InvokeAfterReenable", await Harness.WaitFor(() => runs == 2), $"runs={runs}");

        // Like Button(Command), a later .IsEnabled(...) modifier is applied after the command
        // whenever the modifier is set or changes; an unchanged modifier leaves a command flip alone.
        CheckEnabled("ModifierAfterCommand", await Show(Cmd(canExecute: false), isEnabled: true), true);
        CheckEnabled("ModifierUnchangedCanExecute", await Show(Cmd(), isEnabled: true), true);
        CheckEnabled("ModifierUnchangedCannotExecute", await Show(Cmd(canExecute: false), isEnabled: true), false);
        // Removing the command hands IsEnabled back to the modifier...
        CheckEnabled("CommandRemovedRestoresModifier", await Show(null, isEnabled: true), true);
        CheckEnabled("ModifierDisables", await Show(Cmd(), isEnabled: false), false);
        CheckEnabled("ModifierCleared", await Show(Cmd()), true);
        CheckEnabled("CannotExecuteWithoutModifier", await Show(Cmd(canExecute: false)), false);
        // ...or, without one, to the default.
        controls = await Show(null);
        CheckEnabled("CommandRemoved", controls, true);
        H.Check($"{Name}_CommandRemovedClearsToolTip", WinUI.ToolTipService.GetToolTip(controls.Wrapped) is null);
        Invoke(controls.Wrapped);
        await Harness.Render();
        H.Check($"{Name}_CommandRemovedStopsDispatch", runs == 2 && clicks == 1, $"runs={runs}, clicks={clicks}");
    }

    private async Task SettingsCardMetadata()
    {
        Command Cmd(bool canExecute = true) => new()
        {
            Label = "Save",
            Description = "Saves the file",
            Icon = new SymbolIconData("Save"),
            CanExecute = canExecute,
            Execute = static () => { },
        };
        using var host = H.CreateHost();

        async Task<SettingsCard> Show(Element tree)
        {
            host.Mount(_ => tree);
            await host.WaitForIdleAsync();
            await Harness.Render();
            return H.FindControl<SettingsCard>(_ => true)
                ?? throw new InvalidOperationException("Generated SettingsCard was not mounted.");
        }

        var card = await Show(CommandSettingsCardElement.SettingsCard(command: Cmd(), isClickEnabled: true));
        H.Check($"{Name}_Card_LabelIsHeader", card.Header as string == "Save", $"header={card.Header}");
        H.Check($"{Name}_Card_DescriptionMapped", card.Description as string == "Saves the file",
            $"description={card.Description}");
        H.Check($"{Name}_Card_IconMounted", card.HeaderIcon is WinUI.SymbolIcon { Symbol: WinUI.Symbol.Save },
            $"icon={card.HeaderIcon}");
        H.Check($"{Name}_Card_DescriptionNotToolTip", WinUI.ToolTipService.GetToolTip(card) is null);
        H.Check($"{Name}_Card_Enabled", card.IsEnabled);

        card = await Show(CommandSettingsCardElement.SettingsCard(command: Cmd(canExecute: false), isClickEnabled: true));
        H.Check($"{Name}_Card_DisabledWhileCannotExecute", !card.IsEnabled);

        card = await Show(CommandSettingsCardElement.SettingsCard(header: "Custom", command: Cmd(), isClickEnabled: true));
        H.Check($"{Name}_Card_ExplicitHeaderWins", card.Header as string == "Custom" && card.IsEnabled,
            $"header={card.Header}, enabled={card.IsEnabled}");

        card = await Show(CommandSettingsCardElement.SettingsCard(isClickEnabled: true));
        H.Check($"{Name}_Card_CommandRemovedClearsMetadata",
            card.Header is null && card.Description is null && card.HeaderIcon is null && card.IsEnabled,
            $"header={card.Header}, description={card.Description}, icon={card.HeaderIcon}, enabled={card.IsEnabled}");
    }

    private static void Invoke(WinUI.HyperlinkButton button) =>
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
}
