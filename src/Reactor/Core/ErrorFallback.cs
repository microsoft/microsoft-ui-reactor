using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUI = Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Reactor.Localization;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.Core;

/// <summary>
/// Shared error-fallback rendering used by host shells (full-app render failure)
/// and by the reconciler's in-tree placeholder for component <c>Render()</c> throws.
/// Both surfaces include the full <see cref="Exception.ToString"/> output (type +
/// message + stack + inner exception chain) so users can copy a usable repro
/// without rerunning under a debugger.
/// </summary>
/// <remarks>
/// This is the built-in default. Apps replace it through <see cref="RenderErrorHandler"/>
/// (<see cref="ReactorApp.DefaultRenderErrorHandler"/>, <c>WindowSpec.RenderErrorHandler</c>,
/// or a host's <c>RenderErrorHandler</c>); every call site goes through
/// <see cref="RenderErrorDispatch"/>. (issue #1291)
/// </remarks>
internal static class ErrorFallback
{
    private const string MonoFontStack = "Consolas, Cascadia Mono, Courier New";
    private static readonly global::Windows.UI.Color HeaderRed = global::Windows.UI.Color.FromArgb(255, 196, 43, 28);
    private static readonly global::Windows.UI.Color BorderRed = global::Windows.UI.Color.FromArgb(255, 255, 0, 0);

    /// <summary>
    /// Builds the host-level fallback shown when a top-level render throws.
    /// Returns a scrollable panel: header (type + message, red, bold) above the
    /// full <c>ex.ToString()</c> in a monospace, selectable, wrapping TextBlock.
    /// </summary>
    public static UIElement BuildPanel(Exception ex)
    {
        var header = new TextBlock
        {
            Text = DetailHeader(ex),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 14,
            Foreground = new SolidColorBrush(HeaderRed),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Margin = new Thickness(0, 0, 0, 8),
        };
        var details = new TextBlock
        {
            Text = ex.ToString(),
            FontFamily = WinRTCache.GetFontFamily(MonoFontStack),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        };
        var stack = new StackPanel { Orientation = Orientation.Vertical };
        stack.Children.Add(header);
        stack.Children.Add(details);

        var scroller = new ScrollViewer
        {
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = stack,
        };

        return new WinUI.Border
        {
            BorderBrush = new SolidColorBrush(BorderRed),
            BorderThickness = new Thickness(2),
            Padding = new Thickness(16),
            Child = scroller,
        };
    }

    /// <summary>
    /// Builds the in-tree placeholder used when a component <c>Render()</c> throws.
    /// Returns a Reactor element tree (ScrollView + monospace, selectable TextBlock)
    /// so the placeholder fits the slot the failed component would have filled and
    /// the stack trace remains visible/copyable.
    /// </summary>
    public static Element BuildElement(Exception ex) =>
        ScrollViewer(
            TextBlock($"⚠ {DetailHeader(ex)}\n\n{ex}") with
            {
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                FontFamily = WinRTCache.GetFontFamily(MonoFontStack),
            });

    /// <summary>
    /// Neutral text used when an app-configured <see cref="RenderErrorHandler"/> itself
    /// fails. An app that configured a handler asked for the exception text to stay off
    /// screen, so its failure must not fall back to the detailed fallback (issue #1291).
    /// </summary>
    internal const string SafeMessage = "Something went wrong.";

    /// <summary><see cref="SafeMessage"/>, or the app's translation of it (<see cref="ReactorStringKeys.ErrorFallbackSafeMessage"/>).</summary>
    internal static string LocalizedSafeMessage => ReactorStrings.Get(ReactorStringKeys.ErrorFallbackSafeMessage);

    /// <summary>"Render error: {type}: {message}", or the app's translation (<see cref="ReactorStringKeys.ErrorFallbackDetailHeader"/>).</summary>
    private static string DetailHeader(Exception ex) => ReactorStrings.Format(
        ReactorStringKeys.ErrorFallbackDetailHeader,
        ("type", ex.GetType().Name),
        ("message", ex.Message));

    /// <summary>In-tree placeholder with no exception detail. See <see cref="SafeMessage"/>.</summary>
    public static Element BuildSafeElement(Exception _) =>
        TextBlock(LocalizedSafeMessage) with { TextWrapping = TextWrapping.Wrap };

    /// <summary>Host-level panel with no exception detail. See <see cref="SafeMessage"/>.</summary>
    public static UIElement BuildSafePanel() =>
        new WinUI.Border
        {
            Padding = new Thickness(16),
            Child = new TextBlock { Text = LocalizedSafeMessage, TextWrapping = TextWrapping.Wrap },
        };
}
