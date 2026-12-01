using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1784: on a shared target (a flyout decorator over the control it wraps), the wrapper's
/// modifier wins over the target's at mount, because the wrapper applies last. An update must keep
/// that precedence: a change to the target's value alone must not show through while the wrapper
/// still declares the field, and removing the wrapper's value must bring the target's value back.
/// One modifier per apply shape; each value is a cached instance, so reference-compared fields
/// see "unchanged" exactly as value-compared ones do.
/// </summary>
internal static class LayeredModifierPrecedenceFixture
{
    internal sealed class Execution(Harness h) : SelfTestFixtureBase(h)
    {
        // A modifier on the shared target: how to declare value i on an element, and how to read it back.
        private sealed record Shape(string Name, Func<Element, int, Element> Declare, Func<WinUI.Button, string> Read);

        private static readonly SolidColorBrush[] Brushes =
        [
            new(Microsoft.UI.Colors.Red), new(Microsoft.UI.Colors.Green), new(Microsoft.UI.Colors.Blue),
        ];

        private static string ColorOf(Brush? brush) => brush is SolidColorBrush s ? s.Color.ToString() : "none";

        private static readonly Shape[] Shapes =
        [
            new("Width", static (e, i) => e.Width(100 + 50 * i), static b => b.Width.ToString()),
            new("Margin", static (e, i) => e.Margin(1 + i), static b => b.Margin.Left.ToString()),
            new("HAlign", static (e, i) => e.HAlign((HorizontalAlignment)i), static b => b.HorizontalAlignment.ToString()),
            new("Opacity", static (e, i) => e.Opacity(0.3 + 0.3 * i), static b => b.Opacity.ToString("F1")),
            new("CornerRadius", static (e, i) => e.CornerRadius(2 + 2 * i), static b => b.CornerRadius.TopLeft.ToString()),
            new("FontSize", static (e, i) => e.FontSize(10 + 4 * i), static b => b.FontSize.ToString()),
            new("TabIndex", static (e, i) => e.TabIndex(1 + i), static b => b.TabIndex.ToString()),
            new("AutomationName", static (e, i) => e.AutomationName("name" + i), static b => AutomationProperties.GetName(b)),
            new("HelpText", static (e, i) => e.HelpText("help" + i), static b => AutomationProperties.GetHelpText(b)),
            new("Background", static (e, i) => e.Background(Brushes[i]), static b => ColorOf(b.Background)),
            new("Foreground", static (e, i) => e.Foreground(Brushes[i]), static b => ColorOf(b.Foreground)),
        ];

        private static Element Target(Shape shape, int? value)
        {
            Element button = Button("target", static () => { });
            return value is { } v ? shape.Declare(button, v) : button;
        }

        private static Element Layered(Shape shape, int? inner, int? outer)
        {
            Element flyout = Flyout(Target(shape, inner), TextBlock("flyout"));
            return outer is { } v ? shape.Declare(flyout, v) : flyout;
        }

        public override Task RunAsync()
        {
            foreach (var shape in Shapes)
            {
                CheckInnerChangeKeepsWrapper(shape);
                CheckWrapperRemovalRestoresInner(shape);
            }
            return Task.CompletedTask;
        }

        private string Expected(Shape shape, int value)
        {
            using var reconciler = new Reconciler();
            var button = (WinUI.Button)reconciler.Mount(Target(shape, value), static () => { })!;
            try { return shape.Read(button); }
            finally { reconciler.UnmountChild(button); }
        }

        private void CheckInnerChangeKeepsWrapper(Shape shape)
        {
            var wrapper = Expected(shape, 2);
            using var reconciler = new Reconciler();
            var initial = Layered(shape, inner: 0, outer: 2);
            var button = (WinUI.Button)reconciler.Mount(initial, static () => { })!;
            try
            {
                var mounted = shape.Read(button);
                reconciler.Update(initial, Layered(shape, inner: 1, outer: 2), button, static () => { });
                var updated = shape.Read(button);
                H.Check($"LayeredPrecedence_{shape.Name}_InnerChangeKeepsWrapper", mounted == wrapper && updated == wrapper,
                    $"wrapper={wrapper} mounted={mounted} updated={updated}");
            }
            finally { reconciler.UnmountChild(button); }
        }

        private void CheckWrapperRemovalRestoresInner(Shape shape)
        {
            var inner = Expected(shape, 0);
            using var reconciler = new Reconciler();
            var initial = Layered(shape, inner: 0, outer: 2);
            var button = (WinUI.Button)reconciler.Mount(initial, static () => { })!;
            try
            {
                reconciler.Update(initial, Layered(shape, inner: 0, outer: null), button, static () => { });
                var updated = shape.Read(button);
                H.Check($"LayeredPrecedence_{shape.Name}_WrapperRemovalRestoresInner", updated == inner,
                    $"inner={inner} updated={updated}");
            }
            finally { reconciler.UnmountChild(button); }
        }
    }
}
