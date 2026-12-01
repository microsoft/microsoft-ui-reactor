using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Repro for the spec 067 §13 Q5 investigation: the brush apply arms skip a reference-equal brush, so an
/// author who passes the same brush instance every render hits the paths that rely on a fresh brush being
/// written. Each case runs with a shared instance (the suspected bug) and with fresh brushes (the control).
/// </summary>
internal static class LatentBrushReproFixture
{
    internal sealed class Execution(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            foreach (var shared in new[] { true, false })
            {
                string kind = shared ? "Shared" : "Fresh";
                CheckPanelStatesRemovedWhileHovered(kind, shared);
                CheckTextStatesRemovedWhileHovered(kind, shared);
                CheckBorderRecordAndModifier(kind, shared);
            }
            return Task.CompletedTask;
        }

        private static SolidColorBrush Solid(global::Windows.UI.Color color) => new(color);
        private static global::Windows.UI.Color ColorOf(Brush? brush) => brush is SolidColorBrush s ? s.Color : default;

        private void CheckPanelStatesRemovedWhileHovered(string kind, bool shared)
        {
            using var reconciler = new Reconciler();
            var blue = Solid(Microsoft.UI.Colors.Blue);
            Brush Normal() => shared ? blue : Solid(Microsoft.UI.Colors.Blue);
            var initial = VStack(TextBlock("child")).Background(Normal()).BorderBrush(Normal())
                .InteractionStates(s => s.PointerOver(background: Solid(Microsoft.UI.Colors.Red), borderBrush: Solid(Microsoft.UI.Colors.Red)));
            var panel = (WinUI.StackPanel)reconciler.Mount(initial, static () => { })!;
            try
            {
                InteractionStateApplier.SimulatePointerOverForTests(panel, true);
                H.Check($"LatentBrush_{kind}_PanelHoverEntered", ColorOf(panel.Background) == Microsoft.UI.Colors.Red);
                reconciler.Update(initial, VStack(TextBlock("child")).Background(Normal()).BorderBrush(Normal()), panel, static () => { });
                H.Check($"LatentBrush_{kind}_PanelStatesRemovedWhileHovered_BackgroundBack", ColorOf(panel.Background) == Microsoft.UI.Colors.Blue,
                    $"background={ColorOf(panel.Background)}");
                H.Check($"LatentBrush_{kind}_PanelStatesRemovedWhileHovered_BorderBrushBack", ColorOf(panel.BorderBrush) == Microsoft.UI.Colors.Blue,
                    $"border={ColorOf(panel.BorderBrush)}");
            }
            finally { reconciler.UnmountChild(panel); }
        }

        private void CheckTextStatesRemovedWhileHovered(string kind, bool shared)
        {
            using var reconciler = new Reconciler();
            var black = Solid(Microsoft.UI.Colors.Black);
            Brush Normal() => shared ? black : Solid(Microsoft.UI.Colors.Black);
            var initial = TextBlock("t").Foreground(Normal()).InteractionStates(s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green)));
            var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
            try
            {
                InteractionStateApplier.SimulatePointerOverForTests(text, true);
                H.Check($"LatentBrush_{kind}_TextHoverEntered", ColorOf(text.Foreground) == Microsoft.UI.Colors.Green);
                reconciler.Update(initial, TextBlock("t").Foreground(Normal()), text, static () => { });
                H.Check($"LatentBrush_{kind}_TextStatesRemovedWhileHovered_ForegroundBack", ColorOf(text.Foreground) == Microsoft.UI.Colors.Black,
                    $"foreground={ColorOf(text.Foreground)}");
            }
            finally { reconciler.UnmountChild(text); }
        }

        // The record brush is declared fresh each render (as `with { Background = new … }` or a
        // re-created theme brush would be); the modifier is shared or fresh.
        private void CheckBorderRecordAndModifier(string kind, bool shared)
        {
            using var reconciler = new Reconciler();
            var red = Solid(Microsoft.UI.Colors.Red);
            Element Render(string label) => Border(TextBlock(label)).Background(shared ? red : Solid(Microsoft.UI.Colors.Red))
                with { Background = Solid(Microsoft.UI.Colors.Blue) };
            var initial = Render("a");
            var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
            try
            {
                var mounted = ColorOf(border.Background);
                reconciler.Update(initial, Render("b"), border, static () => { });
                H.Check($"LatentBrush_{kind}_BorderRecordAndModifier_UnrelatedUpdateKeepsColor", ColorOf(border.Background) == mounted,
                    $"mounted={mounted} updated={ColorOf(border.Background)}");
            }
            finally { reconciler.UnmountChild(border); }
        }
    }
}
