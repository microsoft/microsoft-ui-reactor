using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Reactor.Wrappers;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Windows.System;
using WinUI = Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

// Issue #1793: a full wrapper of a ButtonBase-derived control surfaces a Reactor Command.
[GenerateReactorWrapper(typeof(WinUI.HyperlinkButton), RegisterAssembly = false)]
[WrapCommand(Label = "Content")]
internal partial record CommandHyperlinkWrapperElement;

// No [WrapElementSlot]: Header/Description are inferred text-or-element slots and HeaderIcon an
// IconData slot (issue #1797), so the mapping lands on the inferred slots.
[GenerateReactorWrapper(typeof(SettingsCard))]
[WrapCommand(Label = "Header", Description = "Description", Icon = "HeaderIcon")]
internal partial record CommandSettingsCardElement;

// The command's icon in a declared text-or-element slot, which explicit text must outrank.
[GenerateReactorWrapper(typeof(SettingsCard))]
[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "Header")]
[WrapCommand(Icon = "Header")]
internal partial record CommandIconHeaderCardElement;

/// <summary>A ButtonBase with a plain CLR property (no dependency property) and its own
/// tooltip and access key, for the [WrapCommand] non-DP path and the commandless mount.</summary>
public sealed partial class CommandCaptionButton : WinUI.Primitives.ButtonBase
{
    public CommandCaptionButton()
    {
        WinUI.ToolTipService.SetToolTip(this, "own tip");
        AccessKey = "O";
    }

    public string? Caption { get; set; }
}

[GenerateReactorWrapper(typeof(CommandCaptionButton), RegisterAssembly = false)]
[WrapCommand(Label = "Caption")]
internal partial record CommandCaptionButtonElement;

// Button is a pooled type, so a commandless mount can rent a control a command-bound Button used.
[GenerateReactorWrapper(typeof(WinUI.Button), RegisterAssembly = false)]
internal partial record CommandButtonWrapperElement;

/// <summary>
/// Issue #1793. A generated wrapper of a ButtonBase-derived control binds a Reactor
/// <see cref="Command"/> the way <c>Button(Command)</c> does. The hyperlink half invokes the
/// native peer and compares the enabled state with a built-in <c>Button(Command)</c> rendered
/// beside it through the same states. The settings-card half checks the [WrapCommand] metadata
/// mapping on the Toolkit card, and the caption half the plain CLR property path.
/// </summary>
internal sealed class WrapperCommandFixture(Harness h) : SelfTestFixtureBase(h)
{
    private const string Name = "WrapperCommand";

    public override async Task RunAsync()
    {
        await HyperlinkDispatchAndEnabledState();
        await HyperlinkMountsDisabled();
        await SettingsCardMetadata();
        await CaptionClrProperty();
        await PooledButtonDropsCommandAccelerator();
    }

    // A built-in Button(Command) adds a command accelerator; after the button returns to the pool,
    // a commandless wrapped Button that rents the same control must not keep it.
    private async Task PooledButtonDropsCommandAccelerator()
    {
        using var host = H.CreateHost();
        var command = new Command
        {
            Label = "Pooled",
            Accelerator = new KeyboardAcceleratorData(VirtualKey.P, VirtualKeyModifiers.Control),
            Execute = static () => { },
        };
        host.Mount(_ => VStack(TextBlock("pool-anchor"), Button(command)));
        await host.WaitForIdleAsync();
        await Harness.Render();
        var builtIn = H.FindControl<WinUI.Button>(b => b.Content as string == "Pooled");
        H.Check($"{Name}_Pooled_BuiltInHasAccelerator", builtIn?.KeyboardAccelerators.Count == 1,
            $"accelerators={builtIn?.KeyboardAccelerators.Count}");
        // The command has no description, so it hides the shortcut tooltip.
        H.Check($"{Name}_Pooled_BuiltInHidPlacement",
            builtIn?.KeyboardAcceleratorPlacementMode == Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden,
            $"placement={builtIn?.KeyboardAcceleratorPlacementMode}");

        // Removing the trailing child returns the Button to the pool (as in Issue950's pool fixture).
        host.Mount(_ => VStack(TextBlock("pool-anchor")));
        await host.WaitForIdleAsync();
        await Harness.Render();
        host.Mount(_ => VStack(TextBlock("pool-anchor"), CommandButtonWrapperElement.Button(onClick: static () => { })));
        await host.WaitForIdleAsync();
        await Harness.Render();
        var wrapped = H.FindControl<WinUI.Button>(_ => true);
        H.Check($"{Name}_Pooled_RentedSameControl", wrapped is not null && ReferenceEquals(wrapped, builtIn));
        H.Check($"{Name}_Pooled_CommandlessMountDropsCommandAccelerator", wrapped?.KeyboardAccelerators.Count == 0,
            $"accelerators={wrapped?.KeyboardAccelerators.Count}");
        // The hidden placement that accelerator set goes with it.
        H.Check($"{Name}_Pooled_CommandlessMountClearsPlacement",
            wrapped?.KeyboardAcceleratorPlacementMode == Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Auto,
            $"placement={wrapped?.KeyboardAcceleratorPlacementMode}");
    }

    private static Command HyperlinkCommand(bool canExecute, Action execute) => new()
    {
        Label = "Run",
        Description = "Runs it",
        AccessKey = "R",
        Accelerator = new KeyboardAcceleratorData(VirtualKey.R, VirtualKeyModifiers.Control),
        CanExecute = canExecute,
        Execute = execute,
    };

    private async Task<(WinUI.HyperlinkButton Wrapped, WinUI.Button BuiltIn)> ShowPair(
        ReactorHost host, Command? command, Action? onClick = null, bool? isEnabled = null)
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

    private void CheckEnabled(string phase, (WinUI.HyperlinkButton Wrapped, WinUI.Button BuiltIn) controls, bool expected) =>
        H.Check($"{Name}_{phase}_IsEnabledMatchesButton",
            controls.Wrapped.IsEnabled == expected && controls.BuiltIn.IsEnabled == expected,
            $"wrapped={controls.Wrapped.IsEnabled}, Button(Command)={controls.BuiltIn.IsEnabled}, expected={expected}");

    private async Task HyperlinkDispatchAndEnabledState()
    {
        int runs = 0, clicks = 0;
        Command Cmd(bool canExecute = true) => HyperlinkCommand(canExecute, () => runs++);
        using var host = H.CreateHost();
        Task<(WinUI.HyperlinkButton Wrapped, WinUI.Button BuiltIn)> Show(
            Command? command, Action? onClick = null, bool? isEnabled = null) => ShowPair(host, command, onClick, isEnabled);

        var controls = await Show(Cmd());
        var original = controls.Wrapped;
        H.Check($"{Name}_LabelShownAsContent", (original.Content as WinUI.TextBlock)?.Text == "Run",
            $"content={original.Content}");
        H.Check($"{Name}_DescriptionIsToolTip", WinUI.ToolTipService.GetToolTip(original) as string == "Runs it");
        H.Check($"{Name}_AccessKeyAndAcceleratorApplied",
            original.AccessKey == "R" && original.KeyboardAccelerators.Count == 1,
            $"accessKey={original.AccessKey}, accelerators={original.KeyboardAccelerators.Count}");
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
        // Removing the modifier resets IsEnabled to its default, again as on Button(Command). The
        // control is enabled, but a click doesn't run a command that can't execute.
        controls = await Show(Cmd(canExecute: false));
        CheckEnabled("ModifierRemovedWhileCannotExecute", controls, true);
        Invoke(controls.Wrapped);
        await Harness.Render();
        H.Check($"{Name}_EnabledByModifierDoesNotRunBlockedCommand", runs == 2, $"runs={runs}");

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
        H.Check($"{Name}_CommandRemovedClearsMetadata",
            WinUI.ToolTipService.GetToolTip(controls.Wrapped) is null && controls.Wrapped.AccessKey == ""
                && controls.Wrapped.KeyboardAccelerators.Count == 0,
            $"accessKey={controls.Wrapped.AccessKey}, accelerators={controls.Wrapped.KeyboardAccelerators.Count}");
        Invoke(controls.Wrapped);
        await Harness.Render();
        H.Check($"{Name}_CommandRemovedStopsDispatch", runs == 2 && clicks == 1, $"runs={runs}, clicks={clicks}");
    }

    // The mount arm, on fresh hosts: a command that can't run mounts disabled, and a
    // .IsEnabled(true) modifier on the first render wins, as on Button(Command).
    private async Task HyperlinkMountsDisabled()
    {
        using (var host = H.CreateHost())
            CheckEnabled("MountCannotExecute", await ShowPair(host, HyperlinkCommand(false, static () => { })), false);
        using (var host = H.CreateHost())
            CheckEnabled("MountModifierWins",
                await ShowPair(host, HyperlinkCommand(false, static () => { }), isEnabled: true), true);
    }

    private async Task SettingsCardMetadata()
    {
        Command Cmd(bool canExecute = true) => new()
        {
            Label = "Save",
            Description = "Saves the file",
            Icon = new SymbolIconData("Save"),
            AccessKey = "S",
            Accelerator = new KeyboardAcceleratorData(VirtualKey.S, VirtualKeyModifiers.Control),
            CanExecute = canExecute,
            Execute = static () => { },
        };

        using (var fresh = H.CreateHost())
        {
            var disabled = await ShowCard(fresh, CommandSettingsCardElement.SettingsCard(command: Cmd(canExecute: false), isClickEnabled: true));
            H.Check($"{Name}_Card_MountCannotExecute", !disabled.IsEnabled);
        }

        using var host = H.CreateHost();
        var card = await ShowCard(host, CommandSettingsCardElement.SettingsCard(command: Cmd()));
        H.Check($"{Name}_Card_CommandMakesCardClickable", card.IsClickEnabled);
        H.Check($"{Name}_Card_LabelIsHeader", card.Header as string == "Save", $"header={card.Header}");
        H.Check($"{Name}_Card_DescriptionMapped", card.Description as string == "Saves the file",
            $"description={card.Description}");
        H.Check($"{Name}_Card_IconMounted", card.HeaderIcon is WinUI.SymbolIcon { Symbol: WinUI.Symbol.Save },
            $"icon={card.HeaderIcon}");
        // The description is visible, so neither it nor the label becomes a tooltip, even with an accelerator.
        H.Check($"{Name}_Card_NoToolTip", WinUI.ToolTipService.GetToolTip(card) is null,
            $"tooltip={WinUI.ToolTipService.GetToolTip(card)}");
        H.Check($"{Name}_Card_AccessKeyAndAccelerator",
            card.AccessKey == "S" && card.KeyboardAccelerators.Count == 1,
            $"accessKey={card.AccessKey}, accelerators={card.KeyboardAccelerators.Count}");
        H.Check($"{Name}_Card_Enabled", card.IsEnabled);

        card = await ShowCard(host, CommandSettingsCardElement.SettingsCard(command: Cmd(canExecute: false), isClickEnabled: true));
        H.Check($"{Name}_Card_DisabledWhileCannotExecute", !card.IsEnabled);

        card = await ShowCard(host, CommandSettingsCardElement.SettingsCard(header: "Custom", command: Cmd(), isClickEnabled: true));
        H.Check($"{Name}_Card_ExplicitHeaderWins", card.Header as string == "Custom" && card.IsEnabled,
            $"header={card.Header}, enabled={card.IsEnabled}");

        // A command with only metadata doesn't make the card clickable; an explicit value still wins.
        card = await ShowCard(host, CommandSettingsCardElement.SettingsCard(command: new Command { Label = "Info" }));
        H.Check($"{Name}_Card_MetadataOnlyCommandNotClickable", !card.IsClickEnabled);
        card = await ShowCard(host, CommandSettingsCardElement.SettingsCard(command: Cmd(), isClickEnabled: false));
        H.Check($"{Name}_Card_ExplicitIsClickEnabledWins", !card.IsClickEnabled);

        card = await ShowCard(host, CommandSettingsCardElement.SettingsCard(isClickEnabled: true));
        H.Check($"{Name}_Card_CommandRemovedClearsMetadata",
            card.Header is null && card.Description is null && card.HeaderIcon is null && card.IsEnabled
                && card.KeyboardAccelerators.Count == 0,
            $"header={card.Header}, description={card.Description}, icon={card.HeaderIcon}, enabled={card.IsEnabled}");

        // The generated .Command(...) fluent modifier binds the same way as the factory parameter.
        card = await ShowCard(host, CommandSettingsCardElement.SettingsCard().Command(Cmd(canExecute: false)));
        H.Check($"{Name}_Card_FluentCommandModifier",
            card.Header as string == "Save" && card.IsClickEnabled && !card.IsEnabled,
            $"header={card.Header}, clickable={card.IsClickEnabled}, enabled={card.IsEnabled}");

        // An icon mapped onto a text-or-element slot fills it only when no text is given.
        using var iconHost = H.CreateHost();
        card = await ShowCard(iconHost, CommandIconHeaderCardElement.SettingsCard(header: "Custom", command: Cmd()));
        H.Check($"{Name}_Card_ExplicitTextOutranksCommandIcon", card.Header as string == "Custom", $"header={card.Header}");
        card = await ShowCard(iconHost, CommandIconHeaderCardElement.SettingsCard(command: Cmd()));
        H.Check($"{Name}_Card_CommandIconFillsEmptyTextSlot", card.Header is WinUI.SymbolIcon { Symbol: WinUI.Symbol.Save },
            $"header={card.Header}");
        card = await ShowCard(iconHost, CommandIconHeaderCardElement.SettingsCard(header: "Back", command: Cmd()));
        H.Check($"{Name}_Card_TextReplacesCommandIcon", card.Header as string == "Back", $"header={card.Header}");
    }

    private async Task<SettingsCard> ShowCard(ReactorHost host, Element tree)
    {
        host.Mount(_ => tree);
        await host.WaitForIdleAsync();
        await Harness.Render();
        return H.FindControl<SettingsCard>(_ => true)
            ?? throw new InvalidOperationException("Generated SettingsCard was not mounted.");
    }

    private async Task CaptionClrProperty()
    {
        using var host = H.CreateHost();
        async Task<CommandCaptionButton> Show(Command? command)
        {
            host.Mount(_ => CommandCaptionButtonElement.CommandCaptionButton(command: command));
            await host.WaitForIdleAsync();
            await Harness.Render();
            return H.FindControl<CommandCaptionButton>(_ => true)
                ?? throw new InvalidOperationException("CommandCaptionButton was not mounted.");
        }

        // A commandless mount leaves the control's own tooltip and access key alone.
        var button = await Show(null);
        H.Check($"{Name}_Caption_CommandlessMountKeepsOwnMetadata",
            WinUI.ToolTipService.GetToolTip(button) as string == "own tip" && button.AccessKey == "O",
            $"tooltip={WinUI.ToolTipService.GetToolTip(button)}, accessKey={button.AccessKey}");

        button = await Show(new Command { Label = "Run" });
        H.Check($"{Name}_Caption_LabelWritten", button.Caption == "Run", $"caption={button.Caption}");

        button = await Show(null);
        H.Check($"{Name}_Caption_CommandRemovedClearsLabel", button.Caption is null, $"caption={button.Caption}");
    }

    private static void Invoke(WinUI.HyperlinkButton button) =>
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
}
