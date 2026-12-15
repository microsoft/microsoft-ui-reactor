using Microsoft.UI.Reactor.Localization;
using Windows.System;

namespace Microsoft.UI.Reactor.Core;

/// <summary>
/// Factory methods for the 16 standard application commands with pre-filled metadata
/// (label, icon, keyboard accelerator). Each command has sync and async overloads:
///   var cut = StandardCommand.Cut(() => CutSelection());
///   var save = StandardCommand.Save(async () => await SaveAsync());
/// Labels default to English and resolve through <see cref="ReactorStrings"/> when the command is
/// created, so a <c>StandardCommand.*</c> key in <c>Strings/&lt;locale&gt;/Reactor.resw</c> translates
/// them. A single command can still be relabeled with <c>with</c>:
///   var cut = StandardCommand.Cut(action) with { Label = intl.Message(keys.Cut) };
/// </summary>
public static class StandardCommand
{
    // ── Clipboard ───────────────────────────────────────────────────

    public static Command Cut(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandCut), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Cut"), Accelerator = new(VirtualKey.X, VirtualKeyModifiers.Control) };

    public static Command Cut(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandCut), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Cut"), Accelerator = new(VirtualKey.X, VirtualKeyModifiers.Control) };

    public static Command Copy(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandCopy), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Copy"), Accelerator = new(VirtualKey.C, VirtualKeyModifiers.Control) };

    public static Command Copy(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandCopy), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Copy"), Accelerator = new(VirtualKey.C, VirtualKeyModifiers.Control) };

    public static Command Paste(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandPaste), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Paste"), Accelerator = new(VirtualKey.V, VirtualKeyModifiers.Control) };

    public static Command Paste(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandPaste), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Paste"), Accelerator = new(VirtualKey.V, VirtualKeyModifiers.Control) };

    // ── Undo / Redo ─────────────────────────────────────────────────

    public static Command Undo(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandUndo), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Undo"), Accelerator = new(VirtualKey.Z, VirtualKeyModifiers.Control) };

    public static Command Undo(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandUndo), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Undo"), Accelerator = new(VirtualKey.Z, VirtualKeyModifiers.Control) };

    public static Command Redo(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandRedo), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Redo"), Accelerator = new(VirtualKey.Y, VirtualKeyModifiers.Control) };

    public static Command Redo(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandRedo), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Redo"), Accelerator = new(VirtualKey.Y, VirtualKeyModifiers.Control) };

    // ── Edit ────────────────────────────────────────────────────────

    public static Command Delete(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandDelete), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Delete"), Accelerator = new(VirtualKey.Delete) };

    public static Command Delete(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandDelete), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Delete"), Accelerator = new(VirtualKey.Delete) };

    public static Command SelectAll(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandSelectAll), Execute = execute, CanExecute = canExecute, Accelerator = new(VirtualKey.A, VirtualKeyModifiers.Control) };

    public static Command SelectAll(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandSelectAll), ExecuteAsync = executeAsync, CanExecute = canExecute, Accelerator = new(VirtualKey.A, VirtualKeyModifiers.Control) };

    // ── File ────────────────────────────────────────────────────────

    public static Command Save(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandSave), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Save"), Accelerator = new(VirtualKey.S, VirtualKeyModifiers.Control) };

    public static Command Save(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandSave), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Save"), Accelerator = new(VirtualKey.S, VirtualKeyModifiers.Control) };

    public static Command Open(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandOpen), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("OpenFile"), Accelerator = new(VirtualKey.O, VirtualKeyModifiers.Control) };

    public static Command Open(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandOpen), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("OpenFile"), Accelerator = new(VirtualKey.O, VirtualKeyModifiers.Control) };

    public static Command Close(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandClose), Execute = execute, CanExecute = canExecute, Accelerator = new(VirtualKey.W, VirtualKeyModifiers.Control) };

    public static Command Close(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandClose), ExecuteAsync = executeAsync, CanExecute = canExecute, Accelerator = new(VirtualKey.W, VirtualKeyModifiers.Control) };

    // ── Sharing ─────────────────────────────────────────────────────

    public static Command Share(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandShare), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Share") };

    public static Command Share(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandShare), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Share") };

    // ── Media ───────────────────────────────────────────────────────

    public static Command Play(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandPlay), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Play") };

    public static Command Play(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandPlay), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Play") };

    public static Command Pause(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandPause), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Pause") };

    public static Command Pause(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandPause), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Pause") };

    public static Command Stop(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandStop), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Stop") };

    public static Command Stop(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandStop), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Stop") };

    public static Command Forward(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandForward), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Forward") };

    public static Command Forward(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandForward), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Forward") };

    public static Command Backward(Action execute, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandBackward), Execute = execute, CanExecute = canExecute, Icon = new SymbolIconData("Back") };

    public static Command Backward(Func<Task> executeAsync, bool canExecute = true) =>
        new() { Label = ReactorStrings.Get(ReactorStringKeys.CommandBackward), ExecuteAsync = executeAsync, CanExecute = canExecute, Icon = new SymbolIconData("Back") };
}
