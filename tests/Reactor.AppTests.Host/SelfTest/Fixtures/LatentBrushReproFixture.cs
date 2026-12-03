using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1780: the brush apply arms skip a brush that is the same instance as last render, so an
/// author who reuses one brush instance hits every path that relied on a fresh brush being written:
/// removing hovered states, a flyout target dropping its states under a wrapper's foreground, and a
/// Border's record Background against its modifier. Each case runs with a shared instance (the
/// regression) and with fresh brushes (the control, which passed before the fix too).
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
                CheckFlyoutTargetDropsStates(kind, shared);
                CheckLayeredFlyoutForegrounds(kind, shared);
                CheckRecordTakesHoverInstance(kind, shared);
                if (shared) CheckUndeclaredPanelBrushes();
                if (shared) CheckNormalAliasesHoverThenStatesDropped();
            }
            return Task.CompletedTask;
        }

        // One update declares the hover brush instance itself as the normal brush while the states
        // stay; a later update drops the states. That declaration is the normal brush to keep.
        private void CheckNormalAliasesHoverThenStatesDropped()
        {
            var red = Solid(Microsoft.UI.Colors.Red);
            var green = Solid(Microsoft.UI.Colors.Green);
            using (var reconciler = new Reconciler())
            {
                Element Panel(Brush normal, bool states) => states
                    ? VStack(TextBlock("child")).Background(normal).InteractionStates(s => s.PointerOver(background: red))
                    : VStack(TextBlock("child")).Background(normal);
                var initial = Panel(Solid(Microsoft.UI.Colors.Blue), states: true);
                var panel = (WinUI.StackPanel)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(panel, true);
                    var aliased = Panel(red, states: true);
                    reconciler.Update(initial, aliased, panel, static () => { });
                    reconciler.Update(aliased, Panel(red, states: false), panel, static () => { });
                    H.Check("LatentBrush_PanelNormalAliasesHover_StatesDropped_KeepsDeclared", ReferenceEquals(panel.Background, red),
                        $"background={ColorOf(panel.Background)}");
                }
                finally { reconciler.UnmountChild(panel); }
            }
            using (var reconciler = new Reconciler())
            {
                Element Box(Brush record, bool states) => states
                    ? (Border(TextBlock("child")) with { Background = record }).InteractionStates(s => s.PointerOver(background: red))
                    : Border(TextBlock("child")) with { Background = record };
                var initial = Box(Solid(Microsoft.UI.Colors.Blue), states: true);
                var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(border, true);
                    var aliased = Box(red, states: true);
                    reconciler.Update(initial, aliased, border, static () => { });
                    reconciler.Update(aliased, Box(red, states: false), border, static () => { });
                    H.Check("LatentBrush_BorderRecordAliasesHover_StatesDropped_KeepsDeclared", ReferenceEquals(border.Background, red),
                        $"background={ColorOf(border.Background)}");
                }
                finally { reconciler.UnmountChild(border); }
            }
            using (var reconciler = new Reconciler())
            {
                Element Target(Brush normal, bool states) => Flyout(states
                    ? TextBlock("target").Foreground(normal).InteractionStates(s => s.PointerOver(foreground: green))
                    : TextBlock("target").Foreground(normal), TextBlock("flyout"));
                var initial = Target(Solid(Microsoft.UI.Colors.Black), states: true);
                var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(text, true);
                    var aliased = Target(green, states: true);
                    reconciler.Update(initial, aliased, text, static () => { });
                    reconciler.Update(aliased, Target(green, states: false), text, static () => { });
                    H.Check("LatentBrush_FlyoutTargetAliasesHover_StatesDropped_KeepsDeclared", ReferenceEquals(text.Foreground, green),
                        $"foreground={ColorOf(text.Foreground)}");
                }
                finally { reconciler.UnmountChild(text); }
            }
            using (var reconciler = new Reconciler())
            {
                Element Rich(Brush typed, bool states) => Flyout(states
                    ? RichTextBlock("target").Foreground(typed).InteractionStates(s => s.PointerOver(foreground: green))
                    : RichTextBlock("target").Foreground(typed), TextBlock("flyout"));
                var initial = Rich(Solid(Microsoft.UI.Colors.Black), states: true);
                var rich = (WinUI.RichTextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(rich, true);
                    var aliased = Rich(green, states: true);
                    reconciler.Update(initial, aliased, rich, static () => { });
                    reconciler.Update(aliased, Rich(green, states: false), rich, static () => { });
                    H.Check("LatentBrush_FlyoutRichTextTypedAliasesHover_StatesDropped_KeepsDeclared", ReferenceEquals(rich.Foreground, green),
                        $"foreground={ColorOf(rich.Foreground)}");
                }
                finally { reconciler.UnmountChild(rich); }
            }
        }

        // The target and the wrapper both declare a foreground; the wrapper's wins at mount. When the
        // target drops its states, the wrapper's brush must come back, not the target's.
        private void CheckLayeredFlyoutForegrounds(string kind, bool shared)
        {
            using var reconciler = new Reconciler();
            var blue = Solid(Microsoft.UI.Colors.Blue);
            var black = Solid(Microsoft.UI.Colors.Black);
            Brush Inner() => shared ? blue : Solid(Microsoft.UI.Colors.Blue);
            Brush Outer() => shared ? black : Solid(Microsoft.UI.Colors.Black);
            var initial = Flyout(TextBlock("target").Foreground(Inner()).InteractionStates(s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green))),
                TextBlock("flyout")).Foreground(Outer());
            var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
            try
            {
                var mounted = ColorOf(text.Foreground);
                InteractionStateApplier.SimulatePointerOverForTests(text, true);
                reconciler.Update(initial, Flyout(TextBlock("target").Foreground(Inner()), TextBlock("flyout")).Foreground(Outer()), text, static () => { });
                H.Check($"LatentBrush_{kind}_LayeredFlyoutDropsStates_MountedForegroundBack",
                    mounted == Microsoft.UI.Colors.Black && ColorOf(text.Foreground) == mounted,
                    $"mounted={mounted} updated={ColorOf(text.Foreground)}");
            }
            finally { reconciler.UnmountChild(text); }
        }

        // The update that drops the states also declares the hover brush instance itself as the
        // record Background. That write is the new normal brush and must stand.
        private void CheckRecordTakesHoverInstance(string kind, bool shared)
        {
            using var reconciler = new Reconciler();
            var blue = Solid(Microsoft.UI.Colors.Blue);
            var red = Solid(Microsoft.UI.Colors.Red);
            var initial = (Border(TextBlock("child")) with { Background = shared ? blue : Solid(Microsoft.UI.Colors.Blue) })
                .InteractionStates(s => s.PointerOver(background: red));
            var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
            try
            {
                InteractionStateApplier.SimulatePointerOverForTests(border, true);
                reconciler.Update(initial, Border(TextBlock("child")) with { Background = red }, border, static () => { });
                H.Check($"LatentBrush_{kind}_RecordTakesHoverInstance_Stands", ReferenceEquals(border.Background, red),
                    $"background={ColorOf(border.Background)}");
            }
            finally { reconciler.UnmountChild(border); }
        }

        // Nothing declared a brush, so dropping the states while hovered must leave no local value.
        private void CheckUndeclaredPanelBrushes()
        {
            using var reconciler = new Reconciler();
            var initial = VStack(TextBlock("child"))
                .InteractionStates(s => s.PointerOver(background: Solid(Microsoft.UI.Colors.Red), borderBrush: Solid(Microsoft.UI.Colors.Red)));
            var panel = (WinUI.StackPanel)reconciler.Mount(initial, static () => { })!;
            try
            {
                InteractionStateApplier.SimulatePointerOverForTests(panel, true);
                reconciler.Update(initial, VStack(TextBlock("child")), panel, static () => { });
                H.Check("LatentBrush_UndeclaredPanelDropsStates_NoLocalBrush",
                    ReferenceEquals(panel.ReadLocalValue(WinUI.Panel.BackgroundProperty), Microsoft.UI.Xaml.DependencyProperty.UnsetValue)
                    && ReferenceEquals(panel.ReadLocalValue(WinUI.StackPanel.BorderBrushProperty), Microsoft.UI.Xaml.DependencyProperty.UnsetValue),
                    $"background={ColorOf(panel.Background)} border={ColorOf(panel.BorderBrush)}");
            }
            finally { reconciler.UnmountChild(panel); }
        }

        // Only the flyout's target owns the states and only the wrapper declares the foreground. The
        // target's update clears its tracker before the wrapper's modifiers run on the same control.
        private void CheckFlyoutTargetDropsStates(string kind, bool shared)
        {
            using var reconciler = new Reconciler();
            var black = Solid(Microsoft.UI.Colors.Black);
            Brush Normal() => shared ? black : Solid(Microsoft.UI.Colors.Black);
            var initial = Flyout(TextBlock("target").InteractionStates(s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green))),
                TextBlock("flyout")).Foreground(Normal());
            var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
            try
            {
                InteractionStateApplier.SimulatePointerOverForTests(text, true);
                H.Check($"LatentBrush_{kind}_FlyoutTargetHoverEntered", ColorOf(text.Foreground) == Microsoft.UI.Colors.Green,
                    $"foreground={ColorOf(text.Foreground)}");
                reconciler.Update(initial, Flyout(TextBlock("target"), TextBlock("flyout")).Foreground(Normal()), text, static () => { });
                H.Check($"LatentBrush_{kind}_FlyoutTargetDropsStates_ForegroundBack", ColorOf(text.Foreground) == Microsoft.UI.Colors.Black,
                    $"foreground={ColorOf(text.Foreground)}");
            }
            finally { reconciler.UnmountChild(text); }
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
