using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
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
                CheckRecordModifierPairs(kind, shared);
                CheckFlyoutTargetDropsStates(kind, shared);
                CheckLayeredFlyoutForegrounds(kind, shared);
                CheckRecordTakesHoverInstance(kind, shared);
                CheckWrapperModifierOverTargetHover(kind, shared);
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

        // Issue #1814: a flyout declares the brush over its target, and the hover states belong to the target (or,
        // "Retained", to the flyout). While hovered, the target's record brush is cleared or changed. The flyout's
        // brush is what shows, and it didn't change, so the hover brush stays until the pointer leaves, and then the
        // flyout's brush shows. A flyout brush that changes replaces the hover brush right away, and states dropped
        // in the same update put the flyout's brush back right away.
        private void CheckWrapperModifierOverTargetHover(string kind, bool shared)
        {
            var red = Solid(Microsoft.UI.Colors.Red);
            var green = Microsoft.UI.Colors.Green;
            var purple = Microsoft.UI.Colors.Purple;
            Brush? Record(int i, bool cleared) => i == 0 ? Solid(Microsoft.UI.Colors.Blue) : cleared ? null : Solid(Microsoft.UI.Colors.Yellow);

            // How the update changes things besides the record, and what shows during the update and after exit.
            var variants = new (string Name, bool WrapperChanges, bool TargetStatesAfter, bool Retained, bool RetainedAfter,
                global::Windows.UI.Color During, global::Windows.UI.Color Exit)[]
            {
                ("Kept", false, true, false, false, green, Microsoft.UI.Colors.Red),
                ("WrapperChanged", true, true, false, false, purple, purple),
                ("TargetStatesDropped", false, false, false, false, Microsoft.UI.Colors.Red, Microsoft.UI.Colors.Red),
                ("RetainedKept", false, false, true, true, green, Microsoft.UI.Colors.Red),
                ("RetainedStatesDropped", false, false, true, false, Microsoft.UI.Colors.Red, Microsoft.UI.Colors.Red),
            };

            foreach (var variant in variants)
            foreach (var pair in new[] { "CanvasBackground", "BorderBrush", "BorderBackground" })
            {
                var property = pair switch
                {
                    "CanvasBackground" => WinUI.Panel.BackgroundProperty,
                    "BorderBackground" => WinUI.Border.BackgroundProperty,
                    _ => WinUI.Border.BorderBrushProperty,
                };
                Microsoft.UI.Reactor.Animation.InteractionStatesBuilder Hover(Microsoft.UI.Reactor.Animation.InteractionStatesBuilder s)
                    => pair == "BorderBrush" ? s.PointerOver(borderBrush: Solid(green)) : s.PointerOver(background: Solid(green));
                Element Make(int i, bool cleared)
                {
                    bool targetStates = !variant.Retained && (i == 0 || variant.TargetStatesAfter);
                    bool flyoutStates = variant.Retained && (i == 0 || variant.RetainedAfter);
                    Brush wrapper = i == 1 && variant.WrapperChanges ? Solid(purple) : shared ? red : Solid(Microsoft.UI.Colors.Red);
                    Element target = pair switch
                    {
                        "CanvasBackground" => Canvas() with { Background = Record(i, cleared) },
                        "BorderBackground" => Border(TextBlock("c")) with { Background = Record(i, cleared) },
                        _ => Border(TextBlock("c")) with { BorderBrush = Record(i, cleared) },
                    };
                    if (targetStates) target = target.InteractionStates(Hover);
                    var flyout = Flyout(target, TextBlock("f"));
                    if (flyoutStates) flyout = flyout.InteractionStates(Hover);
                    return pair == "BorderBrush" ? flyout.BorderBrush(wrapper) : flyout.Background(wrapper);
                }
                foreach (var cleared in new[] { true, false })
                {
                    using var reconciler = new Reconciler();
                    var initial = Make(0, cleared);
                    var control = (FrameworkElement)reconciler.Mount(initial, static () => { })!;
                    global::Windows.UI.Color Read() => ColorOf(control.GetValue(property) as Brush);
                    try
                    {
                        var mounted = Read();
                        InteractionStateApplier.SimulatePointerOverForTests(control, true);
                        var hovered = Read();
                        reconciler.Update(initial, Make(1, cleared), control, static () => { });
                        var during = Read();
                        InteractionStateApplier.SimulatePointerOverForTests(control, false);
                        H.Check($"LatentBrush_{kind}_WrapperOverHover_{variant.Name}_{pair}_Record{(cleared ? "Cleared" : "Changed")}",
                            mounted == Microsoft.UI.Colors.Red && hovered == green && during == variant.During && Read() == variant.Exit,
                            $"mounted={mounted} hovered={hovered} during={during} exit={Read()}");
                    }
                    finally { reconciler.UnmountChild(control); }
                }
            }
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

        // Issue #1781: Border BorderBrush and Canvas Background pair the record with a concrete
        // modifier the same way, and the modifier wins. Record 0 and 1 are fresh brushes, 2 is one
        // instance reused across renders, -1 is no record.
        private void CheckRecordModifierPairs(string kind, bool shared)
        {
            var red = Solid(Microsoft.UI.Colors.Red);
            var stableBlue = Solid(Microsoft.UI.Colors.Blue);
            Brush Modifier() => shared ? red : Solid(Microsoft.UI.Colors.Red);
            Brush Record(int i) => i == 2 ? stableBlue : Solid(i == 0 ? Microsoft.UI.Colors.Blue : Microsoft.UI.Colors.Green);
            var redColor = Microsoft.UI.Colors.Red;
            var orange = Microsoft.UI.Colors.Orange;

            // How each pair declares itself: the record, a concrete modifier, a theme brush, the element's own
            // hover states, or hover states on a flyout wrapping it (retained on the shared control).
            Element Make(string pair, int record, bool modifier, bool theme = false, bool states = false, bool retained = false)
            {
                Element target;
                if (pair == "BorderBrush")
                {
                    var b = Border(TextBlock("child"));
                    if (theme) b = b.BorderBrush(Theme.Ref("CardStrokeColorDefaultBrush"));
                    if (modifier) b = b.BorderBrush(Modifier());
                    if (states) b = b.InteractionStates(s => s.PointerOver(borderBrush: Solid(orange)));
                    target = record < 0 ? b : b with { BorderBrush = Record(record) };
                }
                else
                {
                    var c = Canvas(TextBlock("child"));
                    if (theme) c = c.Background(Theme.Ref("CardBackgroundFillColorDefaultBrush"));
                    if (modifier) c = c.Background(Modifier());
                    if (states) c = c.InteractionStates(s => s.PointerOver(background: Solid(orange)));
                    target = record < 0 ? c : c with { Background = Record(record) };
                }
                return !retained ? target
                    : pair == "BorderBrush"
                        ? Flyout(target, TextBlock("flyout")).InteractionStates(s => s.PointerOver(borderBrush: Solid(orange)))
                        : Flyout(target, TextBlock("flyout")).InteractionStates(s => s.PointerOver(background: Solid(orange)));
            }

            static DependencyProperty PropertyOf(string pair) => pair switch
            {
                "BorderBrush" => WinUI.Border.BorderBrushProperty,
                "BorderBackground" => WinUI.Border.BackgroundProperty,
                _ => WinUI.Panel.BackgroundProperty,
            };

            // `expected` null means the property must hold no local value (the theme or style shows through).
            // With `themeKey`, a ThemeRef shows through instead: it is a live SetThemeResourceBinding, which is a
            // local value, so the property must show what WinUI resolves for that key.
            void Run(string pair, string name, Element initial, Element next, global::Windows.UI.Color? mountedExpected,
                global::Windows.UI.Color? expected, bool hover = false, bool holdsHover = false, string? themeKey = null)
            {
                using var reconciler = new Reconciler();
                var control = (Microsoft.UI.Xaml.FrameworkElement)reconciler.Mount(initial, static () => { })!;
                var property = PropertyOf(pair);
                global::Windows.UI.Color Read() => ColorOf(control.GetValue(property) as Brush);
                try
                {
                    var mounted = Read();
                    bool ok = mountedExpected is not { } m || mounted == m;
                    string midHover = "-";
                    if (hover)
                    {
                        InteractionStateApplier.SimulatePointerOverForTests(control, true);
                        ok &= Read() == orange;
                    }
                    reconciler.Update(initial, next, control, static () => { });
                    if (hover)
                    {
                        // When this change takes over a removed modifier, a state's brush stays on screen until the
                        // pointer leaves. (A fresh modifier brush the arm writes is outside this change.)
                        midHover = Read().ToString();
                        if (holdsHover) ok &= Read() == orange;
                        InteractionStateApplier.SimulatePointerOverForTests(control, false);
                    }
                    var local = control.ReadLocalValue(property);
                    ok &= expected is { } color ? Read() == color
                        : themeKey is not null
                            ? Read() == ColorOf(ThemeRef.Resolve(themeKey, control.ActualTheme == ElementTheme.Dark))
                            : ReferenceEquals(local, DependencyProperty.UnsetValue);
                    H.Check($"LatentBrush_{kind}_{pair}_{name}", ok,
                        $"mounted={mounted} midHover={midHover} updated={Read()} local={(ReferenceEquals(local, DependencyProperty.UnsetValue) ? "unset" : "set")}");
                }
                finally { reconciler.UnmountChild(control); }
            }

            var blue = Microsoft.UI.Colors.Blue;
            var green = Microsoft.UI.Colors.Green;
            foreach (var pair in new[] { "BorderBrush", "CanvasBackground" })
            {
                // A changed modifier first writes over the state's brush; removing it later must still hand the
                // property to the record, and the exit must not bring the removed modifier back.
                {
                    using var reconciler = new Reconciler();
                    Element Displaced(int step)
                    {
                        var purple = Solid(Microsoft.UI.Colors.Purple);
                        if (pair == "BorderBrush")
                        {
                            var b = Border(TextBlock("child")).InteractionStates(s => s.PointerOver(borderBrush: Solid(orange)));
                            if (step == 0) b = b.BorderBrush(Modifier()); else if (step == 1) b = b.BorderBrush(purple);
                            return b with { BorderBrush = stableBlue };
                        }
                        var c = Canvas(TextBlock("child")).InteractionStates(s => s.PointerOver(background: Solid(orange)));
                        if (step == 0) c = c.Background(Modifier()); else if (step == 1) c = c.Background(purple);
                        return c with { Background = stableBlue };
                    }
                    var property = PropertyOf(pair);
                    var e0 = Displaced(0);
                    var control = (Microsoft.UI.Xaml.FrameworkElement)reconciler.Mount(e0, static () => { })!;
                    try
                    {
                        InteractionStateApplier.SimulatePointerOverForTests(control, true);
                        var e1 = Displaced(1);
                        reconciler.Update(e0, e1, control, static () => { });
                        var displaced = ColorOf(control.GetValue(property) as Brush);
                        reconciler.Update(e1, Displaced(2), control, static () => { });
                        var handedOver = ColorOf(control.GetValue(property) as Brush);
                        InteractionStateApplier.SimulatePointerOverForTests(control, false);
                        var exited = ColorOf(control.GetValue(property) as Brush);
                        // The BorderBrush arm keeps a state's brush through a modifier change; the Background arm writes over it.
                        bool held = displaced == orange;
                        H.Check($"LatentBrush_{kind}_{pair}_DisplacedHoverThenModifierRemovalShowsRecord",
                            (held ? handedOver == orange : displaced == Microsoft.UI.Colors.Purple && handedOver == blue) && exited == blue,
                            $"displaced={displaced} handedOver={handedOver} exited={exited}");
                    }
                    finally { reconciler.UnmountChild(control); }
                }
                Run(pair, "UnrelatedUpdateKeepsModifier", Make(pair, 0, true), Make(pair, 0, true), redColor, redColor);
                Run(pair, "RecordChangeKeepsModifier", Make(pair, 0, true), Make(pair, 1, true), redColor, redColor);
                Run(pair, "ModifierRemovalShowsRecord", Make(pair, 0, true), Make(pair, 0, false), redColor, blue);
                Run(pair, "ModifierRemovalNoRecordReleases", Make(pair, -1, true), Make(pair, -1, false), redColor, null);
                Run(pair, "RecordRemovalKeepsModifier", Make(pair, 0, true), Make(pair, -1, true), redColor, redColor);
                Run(pair, "RecordRemovalReleasesToTheme", Make(pair, 0, false, theme: true), Make(pair, -1, false, theme: true), blue, null,
                    themeKey: pair == "BorderBrush" ? "CardStrokeColorDefaultBrush" : "CardBackgroundFillColorDefaultBrush");
                Run(pair, "ModifierAddedOverRecordWins", Make(pair, 0, false), Make(pair, 0, true), blue, redColor);
                foreach (var retained in new[] { false, true })
                {
                    string where = retained ? "Retained" : "Own";
                    Run(pair, $"{where}HoverRecordChangeExitShowsModifier", Make(pair, 0, true, states: !retained, retained: retained),
                        Make(pair, 1, true, states: !retained, retained: retained), redColor, redColor, hover: true);
                    Run(pair, $"{where}HoverModifierRemovalExitShowsRecord", Make(pair, 0, true, states: !retained, retained: retained),
                        Make(pair, 1, false, states: !retained, retained: retained), redColor, green, hover: true, holdsHover: true);
                    Run(pair, $"{where}HoverModifierRemovalStableRecordExitShowsRecord", Make(pair, 2, true, states: !retained, retained: retained),
                        Make(pair, 2, false, states: !retained, retained: retained), redColor, blue, hover: true, holdsHover: true);
                }
            }
        }
    }
}
