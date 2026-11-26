using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.Core;

internal static class ForegroundModifier
{
    internal enum UpdateAction { None, Reapply, RemovalHandled, RemovalRestorePrepared, NewTarget }

    // A skipped render can declare a new equivalent brush. Remember the instance the common
    // modifier applied (or stored for interaction-state restoration), even if WinRT projects a new wrapper.
    private static DependencyProperty? s_appliedForegroundProperty;

    // Built-in DPs are process-wide singletons (agile, like the attached DPs Reactor registers and
    // shares across UI threads), but each projected static getter is a WinRT call plus an RCW
    // lookup. This runs for every foreground update, so read each one once.
    private static DependencyProperty? s_controlForeground, s_textBlockForeground, s_richTextBlockForeground, s_iconForeground;

    internal static DependencyProperty? GetProperty(FrameworkElement fe) => fe switch
    {
        WinUI.Control _ => s_controlForeground ??= WinUI.Control.ForegroundProperty,
        WinUI.TextBlock _ => s_textBlockForeground ??= WinUI.TextBlock.ForegroundProperty,
        WinUI.RichTextBlock _ => s_richTextBlockForeground ??= WinUI.RichTextBlock.ForegroundProperty,
        WinUI.IconElement _ => s_iconForeground ??= WinUI.IconElement.ForegroundProperty,
        _ => null,
    };

    /// <summary>
    /// Whether a declared foreground is unchanged, so the apply arm skips its write (spec 067 §6.6).
    /// Compares by colour and opacity like the shallow-skip gate, except on a control with an
    /// interaction tracker: its override and restore bookkeeping keys on the declared instance.
    /// </summary>
    internal static bool Unchanged(UIElement control, Brush? previous, Brush? current)
        => ReferenceEquals(previous, current)
            || (BrushHelper.BrushesEqual(previous, current) && !InteractionStateApplier.HasInteractionTracker(control));

    internal static UpdateAction PrepareUpdate(IV1HandlerEntry entry, UIElement control, Element previous, Element current,
        Brush? oldModifier, Brush? modifier, bool preserveInteractionForeground)
    {
        // The built-in descriptor writes the element's explicit Foreground. A custom handler
        // for the same element and control types can decide to leave that declaration unapplied.
        if (control is not WinUI.RichTextBlock richText || previous is not RichTextBlockElement oldRichText
            || current is not RichTextBlockElement newRichText
            || entry is not V1HandlerAdapter<RichTextBlockElement, WinUI.RichTextBlock> adapter
            || !adapter.IsBackedByDescriptor(RichTextBlockElement.Descriptor))
            return UpdateAction.None;

        if (modifier is not null)
        {
            // The generated property entry can overwrite an otherwise unchanged modifier.
            return Unchanged(richText, oldModifier, modifier) && !Equals(oldRichText.Foreground, newRichText.Foreground)
                ? UpdateAction.Reapply
                : UpdateAction.None;
        }

        if (oldModifier is null)
        {
            // The descriptor is about to write this typed value before setters. Refresh the
            // retained normal value even if that write reuses the active hover brush.
            if (preserveInteractionForeground && !Equals(oldRichText.Foreground, newRichText.Foreground))
                InteractionStateApplier.UpdateInteractionForegroundRestoreValue(richText,
                    (object?)newRichText.Foreground ?? DependencyProperty.UnsetValue);
            return UpdateAction.None;
        }

        // Without an explicit brush, common modifier removal clears the value after setters (#950).
        if (newRichText.Foreground is not { } explicitForeground)
            return UpdateAction.None;

        // Restore before native setters so they can take precedence. If an interaction state
        // is covering the applied brush, update what it will restore when it ends.
        if (s_appliedForegroundProperty is { } property)
        {
            var applied = richText.GetValue(property) as Brush;
            richText.ClearValue(property);
            if (applied is not null)
            {
                if (InteractionStateApplier.TryReplaceInteractionForegroundRestoreValue(richText, applied, explicitForeground))
                    return UpdateAction.RemovalRestorePrepared;
                if (ReferenceEquals(richText.ReadLocalValue(WinUI.RichTextBlock.ForegroundProperty), applied))
                    richText.Foreground = explicitForeground;
            }
        }
        return UpdateAction.RemovalHandled;
    }

    internal static void Apply(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m, UpdateAction update,
        Reconciler reconciler, bool updateInteractionRestoreValue = false)
    {
        var oldForeground = update == UpdateAction.NewTarget ? null : oldM?.Foreground;
        var foreground = m.Foreground;
        if (update is UpdateAction.RemovalHandled or UpdateAction.RemovalRestorePrepared
            || (oldForeground is null && foreground is null)
            || GetProperty(fe) is not { } property)
            return;

        if (foreground is not null)
        {
            if (Unchanged(fe, oldForeground, foreground) && update != UpdateAction.Reapply) return;
            if (!InteractionStateApplier.TryReplaceInteractionForegroundRestoreValue(fe, foreground, reconciler))
            {
                // This normal write also replaces a retained tracker's old restore value,
                // including when a setter displaced hover or the normal aliases its brush.
                if (updateInteractionRestoreValue || InteractionStateApplier.AnyTrackers)
                    InteractionStateApplier.UpdateInteractionForegroundRestoreValue(fe, foreground);
                fe.SetValue(property, foreground);
            }
            if (fe is WinUI.RichTextBlock)
            {
                var appliedProperty = s_appliedForegroundProperty ??= DependencyProperty.RegisterAttached(
                    "ReactorAppliedRichTextForeground", typeof(Brush), typeof(ForegroundModifier), new PropertyMetadata(null));
                fe.SetValue(appliedProperty, foreground);
            }
        }
        else
        {
            if (updateInteractionRestoreValue || InteractionStateApplier.AnyTrackers)
                InteractionStateApplier.UpdateInteractionForegroundRestoreValue(fe, DependencyProperty.UnsetValue);
            fe.ClearValue(property);
            ClearApplied(fe);
            ThemeBindingApplier.RestoreSuppressedThemeBinding(fe, "Foreground");
        }
    }

    internal static void ClearApplied(FrameworkElement control)
    {
        if (control is WinUI.RichTextBlock && s_appliedForegroundProperty is { } property)
            control.ClearValue(property);
    }
}
