using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Spec 067 §6.6 / §13 Q5: on an update the shallow skip declines, the brush and font-family apply
/// arms compare by value, so a fresh but equal declaration does not write the control again. Each
/// update also changes <c>AutomationId</c>, which forces the update past the skip gate, and the
/// different-value step is the positive control for the property-change counter.
/// </summary>
internal static class EquivalentBrushWriteFixture
{
    internal sealed class Execution(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            CheckForeground();
            CheckPanelBrushes();
            CheckFontFamily();
            CheckHoveredStatesRemoved();
            CheckBorderRecordAndModifier();
            CheckRichTextTypedForeground();
            CheckRecordChangeUnderEqualModifier();
            return Task.CompletedTask;
        }

        // A record field that changes while an equal modifier on the same property stays declared: the
        // modifier must keep winning, as it does at mount (issue #1781).
        private void CheckRecordChangeUnderEqualModifier()
        {
            void Run<TControl>(string name, Func<int, Element> render, Func<TControl, string> read, string expected)
                where TControl : FrameworkElement
            {
                using var reconciler = new Reconciler();
                var initial = render(0);
                var control = (TControl)reconciler.Mount(initial, static () => { })!;
                try
                {
                    var mounted = read(control);
                    reconciler.Update(initial, render(1), control, static () => { });
                    H.Check($"EquivalentBrushWrite_RecordChange_{name}_ModifierWins", mounted == expected && read(control) == expected,
                        $"expected={expected} mounted={mounted} updated={read(control)}");
                }
                finally { reconciler.UnmountChild(control); }
            }

            string red = Microsoft.UI.Colors.Red.ToString();
            Brush Record(int i) => Solid(i == 0 ? Microsoft.UI.Colors.Blue : Microsoft.UI.Colors.Green);
            Run<WinUI.Border>("BorderBrush", i => Border(TextBlock("child")).BorderBrush(Solid(Microsoft.UI.Colors.Red)) with { BorderBrush = Record(i) },
                static b => ColorOf(b.BorderBrush).ToString(), red);
            Run<WinUI.Canvas>("CanvasBackground", i => Canvas().Background(Solid(Microsoft.UI.Colors.Red)) with { Background = Record(i) },
                static c => ColorOf(c.Background).ToString(), red);
            Run<WinUI.TextBlock>("TextBlockFontFamily",
                i => Modifier(TextBlock("t") with { FontFamily = new FontFamily(i == 0 ? "Arial" : "Segoe UI") }).FontFamily(new FontFamily("Consolas")),
                static t => t.FontFamily.Source, "Consolas");
        }

        private static global::Windows.UI.Color ColorOf(Brush? brush) => brush is SolidColorBrush solid ? solid.Color : default;

        // An update that drops the states while hovered must bring the equal normal brushes back (#1780).
        private void CheckHoveredStatesRemoved()
        {
            using var reconciler = new Reconciler();
            var initial = VStack(TextBlock("child")).Background("Blue").BorderBrush("Blue")
                .InteractionStates(s => s.PointerOver(background: Solid(Microsoft.UI.Colors.Red), borderBrush: Solid(Microsoft.UI.Colors.Red)));
            var panel = (WinUI.StackPanel)reconciler.Mount(initial, static () => { })!;
            try
            {
                InteractionStateApplier.SimulatePointerOverForTests(panel, true);
                H.Check("EquivalentBrushWrite_HoveredStates_Entered", ColorOf(panel.Background) == Microsoft.UI.Colors.Red);
                reconciler.Update(initial, VStack(TextBlock("child")).Background("Blue").BorderBrush("Blue"), panel, static () => { });
                H.Check("EquivalentBrushWrite_HoveredStatesRemoved_NormalBrushesBack",
                    ColorOf(panel.Background) == Microsoft.UI.Colors.Blue && ColorOf(panel.BorderBrush) == Microsoft.UI.Colors.Blue,
                    $"background={ColorOf(panel.Background)} border={ColorOf(panel.BorderBrush)}");
            }
            finally { reconciler.UnmountChild(panel); }
        }

        // The Border's fresh but equal modifier brush must keep winning over its record brush (#1780).
        private void CheckBorderRecordAndModifier()
        {
            using var reconciler = new Reconciler();
            var blue = Solid(Microsoft.UI.Colors.Blue);
            Element Render(string label) => Border(TextBlock(label)).Background("Red") with { Background = blue };
            var initial = Render("a");
            var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
            try
            {
                var mounted = ColorOf(border.Background);
                reconciler.Update(initial, Render("b"), border, static () => { });
                H.Check("EquivalentBrushWrite_BorderRecordAndModifier_Stable", mounted == Microsoft.UI.Colors.Red && ColorOf(border.Background) == mounted,
                    $"mounted={mounted} updated={ColorOf(border.Background)}");
            }
            finally { reconciler.UnmountChild(border); }
        }

        // The RichTextBlock descriptor writes its typed Foreground before the modifier arm runs.
        private void CheckRichTextTypedForeground()
        {
            using var reconciler = new Reconciler();
            var initial = RichTextBlock("rich") with { Foreground = Solid(Microsoft.UI.Colors.Blue) };
            initial = initial.Foreground<RichTextBlockElement>(Solid(Microsoft.UI.Colors.Red));
            var rich = (WinUI.RichTextBlock)reconciler.Mount(initial, static () => { })!;
            try
            {
                var next = (RichTextBlock("rich") with { Foreground = Solid(Microsoft.UI.Colors.Green) })
                    .Foreground<RichTextBlockElement>(Solid(Microsoft.UI.Colors.Red));
                reconciler.Update(initial, next, rich, static () => { });
                H.Check("EquivalentBrushWrite_RichTextTypedForeground_ModifierWins", ColorOf(rich.Foreground) == Microsoft.UI.Colors.Red,
                    $"foreground={ColorOf(rich.Foreground)}");
            }
            finally { reconciler.UnmountChild(rich); }
        }

        // TextBlockElement has its own FontFamily prop with a more specific overload; widen to reach the modifier.
        private static Element Modifier(Element element) => element;

        private static SolidColorBrush Solid(global::Windows.UI.Color color, double opacity = 1) => new(color) { Opacity = opacity };

        private void CheckForeground()
        {
            using var reconciler = new Reconciler();
            var red = Solid(Microsoft.UI.Colors.Red);
            var initial = TextBlock("t").Foreground(red).AutomationId("0");
            var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
            int writes = 0;
            long token = text.RegisterPropertyChangedCallback(WinUI.TextBlock.ForegroundProperty, (_, _) => writes++);
            try
            {
                var equal = TextBlock("t").Foreground(Solid(Microsoft.UI.Colors.Red)).AutomationId("1");
                reconciler.Update(initial, equal, text, static () => { });
                H.Check("EquivalentBrushWrite_Foreground_EqualNotWritten",
                    writes == 0 && ReferenceEquals(text.Foreground, red) && Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(text) == "1", $"writes={writes}");

                var translucent = TextBlock("t").Foreground(Solid(Microsoft.UI.Colors.Red, 0.5)).AutomationId("2");
                reconciler.Update(equal, translucent, text, static () => { });
                H.Check("EquivalentBrushWrite_Foreground_OpacityChangeWritten",
                    writes == 1 && text.Foreground.Opacity == 0.5, $"writes={writes}");
            }
            finally
            {
                text.UnregisterPropertyChangedCallback(WinUI.TextBlock.ForegroundProperty, token);
                reconciler.UnmountChild(text);
            }
        }

        private void CheckPanelBrushes()
        {
            using var reconciler = new Reconciler();
            var initial = VStack(TextBlock("child")).Background("Green").BorderBrush("Blue").AutomationId("0");
            var panel = (WinUI.StackPanel)reconciler.Mount(initial, static () => { })!;
            int background = 0, border = 0;
            long backgroundToken = panel.RegisterPropertyChangedCallback(WinUI.Panel.BackgroundProperty, (_, _) => background++);
            long borderToken = panel.RegisterPropertyChangedCallback(WinUI.StackPanel.BorderBrushProperty, (_, _) => border++);
            try
            {
                var equal = VStack(TextBlock("child")).Background("Green").BorderBrush("Blue").AutomationId("1");
                reconciler.Update(initial, equal, panel, static () => { });
                H.Check("EquivalentBrushWrite_Panel_EqualNotWritten", background == 0 && border == 0
                    && Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(panel) == "1",
                    $"background={background} border={border}");

                var changed = VStack(TextBlock("child")).Background("Red").BorderBrush("White").AutomationId("2");
                reconciler.Update(equal, changed, panel, static () => { });
                H.Check("EquivalentBrushWrite_Panel_ChangeWritten", background == 1 && border == 1
                    && ((SolidColorBrush)panel.Background).Color == Microsoft.UI.Colors.Red,
                    $"background={background} border={border}");
            }
            finally
            {
                panel.UnregisterPropertyChangedCallback(WinUI.Panel.BackgroundProperty, backgroundToken);
                panel.UnregisterPropertyChangedCallback(WinUI.StackPanel.BorderBrushProperty, borderToken);
                reconciler.UnmountChild(panel);
            }
        }

        private void CheckFontFamily()
        {
            using var reconciler = new Reconciler();
            var consolas = new FontFamily("Consolas");
            var initial = Modifier(TextBlock("t")).FontFamily(consolas).AutomationId("0");
            var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
            int writes = 0;
            long token = text.RegisterPropertyChangedCallback(WinUI.TextBlock.FontFamilyProperty, (_, _) => writes++);
            try
            {
                var equal = Modifier(TextBlock("t")).FontFamily(new FontFamily("Consolas")).AutomationId("1");
                reconciler.Update(initial, equal, text, static () => { });
                H.Check("EquivalentBrushWrite_FontFamily_EqualNotWritten", writes == 0 && ReferenceEquals(text.FontFamily, consolas)
                    && Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(text) == "1", $"writes={writes}");

                var changed = Modifier(TextBlock("t")).FontFamily(new FontFamily("Segoe UI")).AutomationId("2");
                reconciler.Update(equal, changed, text, static () => { });
                H.Check("EquivalentBrushWrite_FontFamily_ChangeWritten", writes == 1 && text.FontFamily.Source == "Segoe UI",
                    $"writes={writes}");
            }
            finally
            {
                text.UnregisterPropertyChangedCallback(WinUI.TextBlock.FontFamilyProperty, token);
                reconciler.UnmountChild(text);
            }
        }
    }
}
