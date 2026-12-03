using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1784, spec 067 §6.3: on a shared target (a flyout decorator or keyed Memo over the control
/// of the element it wraps), the wrapper's modifier wins over the target's at mount, because the
/// wrapper applies last. An update must keep that precedence: a change to the target's value alone
/// must not show through while the wrapper still declares the field, and removing the wrapper's
/// value must bring the target's value back. One modifier per apply shape; each value is a cached
/// instance, so reference-compared fields see "unchanged" exactly as value-compared ones do. The
/// expected value is read from a single-layer mount of the declaration that should win.
/// </summary>
internal static class LayeredModifierPrecedenceFixture
{
    internal sealed class Execution(Harness h) : SelfTestFixtureBase(h)
    {
        // A modifier on the shared target: the target element, how to declare value i, and how to read it back.
        private sealed record Shape(string Name, Func<Element, int, Element> Declare, Func<FrameworkElement, string> Read,
            Func<Element>? MakeTarget = null)
        {
            public Element Target(int? value)
            {
                var target = MakeTarget?.Invoke() ?? Button("target", static () => { });
                return value is { } v ? Declare(target, v) : target;
            }
        }

        private enum Layering { Flyout, NestedFlyout, Memo, FlyoutOverMemo }

        private static readonly SolidColorBrush[] Brushes =
        [
            new(Microsoft.UI.Colors.Red), new(Microsoft.UI.Colors.Green), new(Microsoft.UI.Colors.Blue),
        ];

        private static string ColorOf(Brush? brush) => brush is SolidColorBrush s ? s.Color.ToString() : "none";

        // Center, Right, Left: the removal case expects Center, which is neither the default (Stretch) nor the Button style's Left.
        private static HorizontalAlignment Alignment(int i) => (HorizontalAlignment)((i + 1) % 3);

        private static readonly Shape[] Shapes =
        [
            new("Width", static (e, i) => e.Width(100 + 50.0 * i), static c => c.Width.ToString()),
            new("Margin", static (e, i) => e.Margin(1 + i), static c => c.Margin.ToString()),
            new("MarginInlineStart", static (e, i) => e.MarginInlineStart(1 + i), static c => c.Margin.ToString()),
            new("HAlign", static (e, i) => e.HAlign(Alignment(i)), static c => c.HorizontalAlignment.ToString()),
            new("Opacity", static (e, i) => e.Opacity(0.3 + 0.3 * i), static c => c.Opacity.ToString("F1")),
            new("CornerRadius", static (e, i) => e.CornerRadius(2 + 2.0 * i), static c => ((WinUI.Control)c).CornerRadius.TopLeft.ToString()),
            new("FontSize", static (e, i) => e.FontSize(10 + 4.0 * i), static c => ((WinUI.Control)c).FontSize.ToString()),
            new("TabIndex", static (e, i) => e.TabIndex(1 + i), static c => ((WinUI.Control)c).TabIndex.ToString()),
            new("AutomationName", static (e, i) => e.AutomationName("name" + i), static c => AutomationProperties.GetName(c)),
            new("HelpText", static (e, i) => e.HelpText("help" + i), static c => AutomationProperties.GetHelpText(c)),
            new("Background", static (e, i) => e.Background(Brushes[i]), static c => ColorOf(((WinUI.Control)c).Background)),
            new("Foreground", static (e, i) => e.Foreground(Brushes[i]), static c => ColorOf(((WinUI.Control)c).Foreground)),
            // Border's descriptor writes its modifier Background itself, before ApplyModifiers.
            new("BorderBackground", static (e, i) => e.Background(Brushes[i]), static c => ColorOf(((WinUI.Border)c).Background),
                static () => Border(TextBlock("child"))),
            // Since #1790 the Border and Canvas descriptors also write the modifier BorderBrush and Background themselves.
            new("BorderBorderBrush", static (e, i) => e.BorderBrush(Brushes[i]), static c => ColorOf(((WinUI.Border)c).BorderBrush),
                static () => Border(TextBlock("child"))),
            new("CanvasBackground", static (e, i) => e.Background(Brushes[i]), static c => ColorOf(((WinUI.Canvas)c).Background),
                static () => Canvas(TextBlock("child"))),
        ];

        private static Element Layered(Shape shape, Layering layering, int? inner, int? outer)
        {
            var target = shape.Target(inner);
            Element wrapper = layering switch
            {
                Layering.Flyout => Flyout(target, TextBlock("flyout")),
                // The middle layer declares nothing, so the outer layer's declarations reach the target through it.
                Layering.NestedFlyout => Flyout(Flyout(target, TextBlock("inner flyout")), TextBlock("outer flyout")),
                // The flyout's drop has to reach the button through a same-key Memo that declares nothing.
                Layering.FlyoutOverMemo => Flyout(Memo("stable", () => target), TextBlock("flyout")),
                _ => Memo("stable", () => target),
            };
            return outer is { } v ? shape.Declare(wrapper, v) : wrapper;
        }

        public override Task RunAsync()
        {
            foreach (var shape in Shapes)
            {
                CheckInnerChangeKeepsWrapper(shape, Layering.Flyout);
                CheckInnerChangeKeepsWrapper(shape, Layering.NestedFlyout);
                CheckInnerRemovalKeepsWrapper(shape, Layering.Flyout);
                CheckInnerRemovalKeepsWrapper(shape, Layering.NestedFlyout);
                CheckWrapperRemovalRestoresInner(shape, Layering.Flyout);
                CheckWrapperRemovalRestoresInner(shape, Layering.NestedFlyout);
                // A same-key Memo never re-runs its factory for an inner change, so only removal applies.
                CheckWrapperRemovalRestoresInner(shape, Layering.Memo);
                CheckWrapperRemovalRestoresInner(shape, Layering.FlyoutOverMemo);
                CheckSteadyTargetChangeKeepsWrapper(shape);
            }
            CheckHoveredWrapperDropsStatesWhileTargetChanges();
            CheckMixedMarginFamily();
            CheckFamilyTransitionsMatchFreshMount();
            CheckHoveredWrapperBackgroundSurvivesTargetChange();
            CheckWrapperBackgroundOverBorderRecordChange();
            CheckNaNSizeUnderWrapper();
            CheckHoverExitRestoresWrapperBrush();
            CheckLegacyWrappedBorderUnderWrapper();
            CheckRecordBaseUnderInlineEdges();
            return Task.CompletedTask;
        }

        // A Border's record thickness is the base both layers' inline edges overlay, as at mount.
        private void CheckRecordBaseUnderInlineEdges()
        {
            static Element Render(int i) => Flyout(
                (Border(TextBlock("child")) with { BorderThickness = 20 + i }).BorderInlineStart(new Thickness(3)),
                TextBlock("flyout")).BorderInlineStart(new Thickness(4));
            using var reconciler = new Reconciler();
            var initial = Render(0);
            var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
            try
            {
                var mounted = border.BorderThickness;
                reconciler.Update(initial, Render(1), border, static () => { });
                H.Check("LayeredPrecedence_RecordBaseUnderInlineEdges",
                    mounted == new Thickness(4, 20, 20, 20) && border.BorderThickness == new Thickness(4, 21, 21, 21),
                    $"mounted={mounted} updated={border.BorderThickness}");
            }
            finally { reconciler.UnmountChild(border); }
        }

        // An unchanged NaN size on the target compares unequal to itself, so its arm writes it every update; the
        // wrapper's size must still win when only the target's text changes.
        private void CheckNaNSizeUnderWrapper()
        {
            void Run(string name, Func<Element, double, Element> declare, Func<FrameworkElement, double> read)
            {
                Element Render(int i) => declare(Flyout(declare(TextBlock("t" + i), double.NaN), TextBlock("flyout")), 50);
                using var reconciler = new Reconciler();
                var initial = Render(0);
                var control = (FrameworkElement)reconciler.Mount(initial, static () => { })!;
                try
                {
                    reconciler.Update(initial, Render(1), control, static () => { });
                    H.Check($"LayeredPrecedence_NaNTargetUnderWrapper_{name}", read(control) == 50, $"value={read(control)}");
                }
                finally { reconciler.UnmountChild(control); }
            }
            Run("Width", static (e, v) => e.Width(v), static c => c.Width);
            Run("Height", static (e, v) => e.Height(v), static c => c.Height);
        }

        // While the wrapper's hover state shows, a change to the target's own (masked) brush must not become the brush
        // leaving the state restores: the wrapper still owns the property.
        private void CheckHoverExitRestoresWrapperBrush()
        {
            var orange = new SolidColorBrush(Microsoft.UI.Colors.Orange);
            void Run(string name, Func<int, Element> render, Func<FrameworkElement, Brush?> read)
            {
                using var reconciler = new Reconciler();
                var initial = render(0);
                var control = (FrameworkElement)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(control, true);
                    var entered = ColorOf(read(control));
                    reconciler.Update(initial, render(1), control, static () => { });
                    var during = ColorOf(read(control));
                    InteractionStateApplier.SimulatePointerOverForTests(control, false);
                    H.Check($"LayeredPrecedence_HoverExitRestoresWrapperBrush_{name}",
                        entered == orange.Color.ToString() && ReferenceEquals(read(control), Brushes[2]),
                        $"entered={entered} during={during} after={ColorOf(read(control))}");
                }
                finally { reconciler.UnmountChild(control); }
            }
            Run("CanvasBackground", i => Flyout(Canvas(TextBlock("child")).Background(Brushes[i]), TextBlock("flyout"))
                .Background(Brushes[2]).InteractionStates(s => s.PointerOver(background: orange)),
                static c => ((WinUI.Canvas)c).Background);
            Run("BorderBorderBrush", i => Flyout(Border(TextBlock("child")).BorderBrush(Brushes[i]), TextBlock("flyout"))
                .BorderBrush(Brushes[2]).InteractionStates(s => s.PointerOver(borderBrush: orange)),
                static c => ((WinUI.Border)c).BorderBrush);
        }

        // A legacy ModifiedElement around a Border hands its merged background to the Border's descriptor, which writes
        // it; the flyout wrapper's unchanged background is written again over it.
        private void CheckLegacyWrappedBorderUnderWrapper()
        {
            Element Render(int i) => Flyout(new ModifiedElement(Border(TextBlock("child")), new ElementModifiers { Background = Brushes[i] }),
                TextBlock("flyout")).Background(Brushes[2]);
            using var reconciler = new Reconciler();
            var initial = Render(0);
            var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
            try
            {
                var mounted = ColorOf(border.Background);
                reconciler.Update(initial, Render(1), border, static () => { });
                H.Check("LayeredPrecedence_LegacyWrappedBorderUnderWrapper",
                    mounted == Brushes[2].Color.ToString() && ReferenceEquals(border.Background, Brushes[2]),
                    $"mounted={mounted} updated={ColorOf(border.Background)}");
            }
            finally { reconciler.UnmountChild(border); }
        }

        // Only the target's own content changes and both layers keep their declarations: the wrapper still wins.
        private void CheckSteadyTargetChangeKeepsWrapper(Shape shape)
        {
            var wrapper = Expected(shape, 2);
            Element Render(int i)
            {
                var target = shape.MakeTarget?.Invoke() ?? Button("target" + i, static () => { });
                return shape.Declare(Flyout(shape.Declare(target, 0), TextBlock("flyout")), 2);
            }
            using var reconciler = new Reconciler();
            var initial = Render(0);
            var control = (FrameworkElement)reconciler.Mount(initial, static () => { })!;
            try
            {
                reconciler.Update(initial, Render(1), control, static () => { });
                var updated = shape.Read(control);
                H.Check($"LayeredPrecedence_Flyout_{shape.Name}_SteadyTargetChangeKeepsWrapper", updated == wrapper,
                    $"wrapper={wrapper} updated={updated}");
            }
            finally { reconciler.UnmountChild(control); }
        }

        private void CheckInnerRemovalKeepsWrapper(Shape shape, Layering layering)
        {
            var wrapper = Expected(shape, 2);
            using var reconciler = new Reconciler();
            var initial = Layered(shape, layering, inner: 0, outer: 2);
            var control = (FrameworkElement)reconciler.Mount(initial, static () => { })!;
            try
            {
                reconciler.Update(initial, Layered(shape, layering, inner: null, outer: 2), control, static () => { });
                var updated = shape.Read(control);
                H.Check($"LayeredPrecedence_{layering}_{shape.Name}_InnerRemovalKeepsWrapper", updated == wrapper,
                    $"wrapper={wrapper} updated={updated}");
            }
            finally { reconciler.UnmountChild(control); }
        }

        // Within a composite family, mount lets the wrapper's physical Margin replace the target's
        // inline edge, but lays the wrapper's inline edge over the target's physical Margin (issue
        // #965). Updates must do the same in both directions.
        private void CheckMixedMarginFamily()
        {
            static Element Target(Func<Element, Element> declare) => declare(Button("target", static () => { }));
            void Run(string name, Func<int, Element> render, Element? removed, Thickness expectedUpdated, Thickness? expectedRemoved)
            {
                using var reconciler = new Reconciler();
                var initial = render(0);
                var control = (FrameworkElement)reconciler.Mount(initial, static () => { })!;
                try
                {
                    var next = render(1);
                    reconciler.Update(initial, next, control, static () => { });
                    H.Check($"LayeredPrecedence_MixedMargin_{name}_InnerChange", control.Margin == expectedUpdated, $"margin={control.Margin}");
                    if (removed is null || expectedRemoved is not { } restored) return;
                    reconciler.Update(next, removed, control, static () => { });
                    H.Check($"LayeredPrecedence_MixedMargin_{name}_WrapperRemoval", control.Margin == restored, $"margin={control.Margin}");
                }
                finally { reconciler.UnmountChild(control); }
            }

            Run("PhysicalWrapperOverEdge",
                i => Flyout(Target(e => e.MarginInlineStart(1 + i)), TextBlock("flyout")).Margin(5),
                Flyout(Target(e => e.MarginInlineStart(2)), TextBlock("flyout")),
                new Thickness(5), new Thickness(2, 0, 0, 0));
            Run("EdgeWrapperOverPhysical",
                i => Flyout(Target(e => e.Margin(1 + i)), TextBlock("flyout")).MarginInlineStart(8),
                Flyout(Target(e => e.Margin(2)), TextBlock("flyout")),
                new Thickness(8, 2, 2, 2), new Thickness(2));
        }

        // An update across a composite family's physical/inline split leaves what a fresh mount of the new render shows.
        private void CheckFamilyTransitionsMatchFreshMount()
        {
            static Element Target(Func<Element, Element> declare) => declare(Button("target", static () => { }));
            static Element Wrap(Element target, Func<Element, Element> declare) => declare(Flyout(target, TextBlock("flyout")));
            void Run(string name, Element from, Element to, Func<FrameworkElement, Thickness> read)
            {
                Thickness fresh;
                using (var mountOnly = new Reconciler())
                {
                    var control = (FrameworkElement)mountOnly.Mount(to, static () => { })!;
                    try { fresh = read(control); }
                    finally { mountOnly.UnmountChild(control); }
                }
                using var reconciler = new Reconciler();
                var updated = (FrameworkElement)reconciler.Mount(from, static () => { })!;
                try
                {
                    reconciler.Update(from, to, updated, static () => { });
                    H.Check($"LayeredPrecedence_FamilyTransition_{name}", read(updated) == fresh, $"fresh={fresh} updated={read(updated)}");
                }
                finally { reconciler.UnmountChild(updated); }
            }
            static Thickness Margin(FrameworkElement c) => c.Margin;
            static Thickness Padding(FrameworkElement c) => ((WinUI.Control)c).Padding;

            // The wrapper's physical value gives way to its inline edge over the target's only inline edge.
            Run("WrapperPhysicalToEdge_Margin",
                Wrap(Target(e => e.MarginInlineStart(3)), w => w.Margin(5)),
                Wrap(Target(e => e.MarginInlineStart(3)), w => w.MarginInlineStart(8)), Margin);
            Run("WrapperPhysicalToEdge_Padding",
                Wrap(Target(e => e.PaddingInlineStart(3)), w => w.Padding(5)),
                Wrap(Target(e => e.PaddingInlineStart(3)), w => w.PaddingInlineStart(8)), Padding);
            // The target drops its last inline edge while the wrapper switches edges.
            Run("TargetDropsEdgeWrapperSwitches_Margin",
                Wrap(Target(e => e.MarginInlineStart(2)), w => w.MarginInlineStart(5)),
                Wrap(Target(e => e), w => w.MarginInlineEnd(3)), Margin);
            Run("TargetDropsEdgeWrapperSwitches_Padding",
                Wrap(Target(e => e.PaddingInlineStart(2)), w => w.PaddingInlineStart(5)),
                Wrap(Target(e => e), w => w.PaddingInlineEnd(3)), Padding);
            // Three layers: the outermost drops its edge while the target, which skips, keeps its Margin.
            Run("ThreeLayersOuterEdgeDropped_Margin",
                Wrap(Wrap(Target(e => e.Margin(2)), w => w.MarginInlineStart(3)), w => w.MarginInlineStart(8)),
                Wrap(Wrap(Target(e => e.Margin(2)), w => w.MarginInlineStart(3)), w => w), Margin);
            // The same through a skipped MenuFlyout (one instance in both renders, so it takes the shallow
            // skip), whose target the registered resolver names.
            var menu = MenuFlyout(Target(e => e.Margin(2)), MenuItem("item"));
            Run("ThreeLayersOverMenuFlyoutOuterEdgeDropped_Margin",
                Wrap(Wrap(menu, w => w.MarginInlineStart(3)), w => w.MarginInlineStart(8)),
                Wrap(Wrap(menu, w => w.MarginInlineStart(3)), w => w), Margin);
        }

        // The wrapper's active hover background survives an update that changes only the target.
        private void CheckHoveredWrapperBackgroundSurvivesTargetChange()
        {
            var orange = new SolidColorBrush(Microsoft.UI.Colors.Orange);
            // Width-only, a masked change of the target's own background, and a fresh target brush every render
            // while the wrapper drops an unrelated Width.
            Run("WidthOnly", i => Flyout(Button("target", static () => { }).Background(Brushes[0]).Width(100 + 20.0 * i),
                TextBlock("flyout")).Background(Brushes[2]));
            Run("MaskedTargetBackground", i => Flyout(Button("target", static () => { }).Background(Brushes[i]),
                TextBlock("flyout")).Background(Brushes[2]));
            Run("FreshTargetBrushWrapperDropsWidth", i =>
            {
                Element wrapper = Flyout(Button("target", static () => { }).Background("Red"), TextBlock("flyout")).Background(Brushes[2]);
                return i == 0 ? wrapper.Width(120) : wrapper;
            });

            // Dropping the wrapper's states while hovered, as the target's own (masked) background changes, shows the
            // wrapper's normal brush, not a stuck hover one (the dropped state's brush is released, #1780).
            using (var dropReconciler = new Reconciler())
            {
                Element Render(int i)
                {
                    Element wrapper = Flyout(Button("target", static () => { }).Background(Brushes[i]), TextBlock("flyout")).Background(Brushes[2]);
                    return i == 0 ? wrapper.InteractionStates(s => s.PointerOver(background: orange)) : wrapper;
                }
                var dropInitial = Render(0);
                var dropButton = (WinUI.Button)dropReconciler.Mount(dropInitial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(dropButton, true);
                    var entered = ColorOf(dropButton.Background);
                    dropReconciler.Update(dropInitial, Render(1), dropButton, static () => { });
                    H.Check("LayeredPrecedence_HoveredWrapperBackground_StatesDroppedTargetChanges",
                        entered == orange.Color.ToString() && ColorOf(dropButton.Background) == Brushes[2].Color.ToString(),
                        $"entered={entered} updated={ColorOf(dropButton.Background)}");
                }
                finally { dropReconciler.UnmountChild(dropButton); }
            }

            void Run(string name, Func<int, Element> render)
            {
                Element Hovered(int i) => render(i).InteractionStates(s => s.PointerOver(background: orange));
                using var reconciler = new Reconciler();
                var initial = Hovered(0);
                var button = (WinUI.Button)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(button, true);
                    var entered = ColorOf(button.Background);
                    reconciler.Update(initial, Hovered(1), button, static () => { });
                    H.Check($"LayeredPrecedence_HoveredWrapperBackground_{name}",
                        entered == orange.Color.ToString() && ColorOf(button.Background) == orange.Color.ToString(),
                        $"entered={entered} updated={ColorOf(button.Background)}");
                }
                finally { reconciler.UnmountChild(button); }
            }
        }

        // A Border's descriptor writes its record Background itself, so the wrapper's background is written again over it.
        private void CheckWrapperBackgroundOverBorderRecordChange()
        {
            void Run(string name, Func<Element, Element> inner)
            {
                Element Render(int i) => Flyout(inner(i == 0 ? Border(TextBlock("child")) : Border(TextBlock("child")) with { Background = Brushes[1] }),
                    TextBlock("flyout")).Background(Brushes[2]);
                using var reconciler = new Reconciler();
                var initial = Render(0);
                var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
                try
                {
                    var mounted = ColorOf(border.Background);
                    reconciler.Update(initial, Render(1), border, static () => { });
                    H.Check($"LayeredPrecedence_WrapperBackgroundOverBorderRecord_{name}",
                        mounted == Brushes[2].Color.ToString() && ColorOf(border.Background) == Brushes[2].Color.ToString(),
                        $"mounted={mounted} updated={ColorOf(border.Background)}");
                }
                finally { reconciler.UnmountChild(border); }
            }
            Run("NoTargetModifier", static b => b);
            Run("TargetModifier", static b => b.Background(Brushes[0]));

            // The wrapper drops its Background while the Border's record brush stays: the Border's own fallback shows
            // again (its modifier, else its record), as a fresh mount does.
            void Dropped(string name, Func<Element, Element> inner, SolidColorBrush expected)
            {
                Element Render(int i)
                {
                    Element wrapper = Flyout(inner(Border(TextBlock("child")) with { Background = Brushes[1] }), TextBlock("flyout"));
                    return i == 0 ? wrapper.Background(Brushes[2]) : wrapper;
                }
                using var reconciler = new Reconciler();
                var initial = Render(0);
                var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
                try
                {
                    var mounted = ColorOf(border.Background);
                    reconciler.Update(initial, Render(1), border, static () => { });
                    H.Check($"LayeredPrecedence_WrapperDropsBackgroundOverBorderRecord_{name}",
                        mounted == Brushes[2].Color.ToString() && ColorOf(border.Background) == expected.Color.ToString(),
                        $"mounted={mounted} updated={ColorOf(border.Background)}");
                }
                finally { reconciler.UnmountChild(border); }
            }
            Dropped("NoTargetModifier", static b => b, Brushes[1]);
            Dropped("TargetModifier", static b => b.Background(Brushes[0]), Brushes[0]);

            // The same while the wrapper's hover state shows, with the Border's record brush the hover brush itself:
            // the hover stays, and leaving it shows the record brush, not the dropped wrapper brush.
            {
                var hover = new SolidColorBrush(Microsoft.UI.Colors.Orange);
                Element Render(int i)
                {
                    Element wrapper = Flyout(Border(TextBlock("child")) with { Background = hover }, TextBlock("flyout"));
                    return (i == 0 ? wrapper.Background(Brushes[2]) : wrapper).InteractionStates(s => s.PointerOver(background: hover));
                }
                using var reconciler = new Reconciler();
                var initial = Render(0);
                var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(border, true);
                    reconciler.Update(initial, Render(1), border, static () => { });
                    var during = ColorOf(border.Background);
                    InteractionStateApplier.SimulatePointerOverForTests(border, false);
                    H.Check("LayeredPrecedence_WrapperDropsBackgroundOverBorderRecord_HoverSharesRecordBrush",
                        during == hover.Color.ToString() && ReferenceEquals(border.Background, hover),
                        $"during={during} after={ColorOf(border.Background)}");
                }
                finally { reconciler.UnmountChild(border); }
            }

            // Two updates while hovered: the wrapper's Background changes (displacing the hover brush), then drops. The
            // Border's record brush goes on, and leaving the state keeps it.
            {
                var hover = new SolidColorBrush(Microsoft.UI.Colors.Orange);
                Element Render(int i)
                {
                    Element wrapper = Flyout(Border(TextBlock("child")) with { Background = Brushes[0] }, TextBlock("flyout"));
                    if (i < 2) wrapper = wrapper.Background(Brushes[i == 0 ? 2 : 1]);
                    return wrapper.InteractionStates(s => s.PointerOver(background: hover));
                }
                using var reconciler = new Reconciler();
                var first = Render(0);
                var border = (WinUI.Border)reconciler.Mount(first, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(border, true);
                    var second = Render(1);
                    reconciler.Update(first, second, border, static () => { });
                    reconciler.Update(second, Render(2), border, static () => { });
                    var during = ColorOf(border.Background);
                    InteractionStateApplier.SimulatePointerOverForTests(border, false);
                    H.Check("LayeredPrecedence_WrapperDropsBackgroundOverBorderRecord_AfterDisplacedHover",
                        ReferenceEquals(border.Background, Brushes[0]), $"during={during} after={ColorOf(border.Background)}");
                }
                finally { reconciler.UnmountChild(border); }
            }

            // The same displaced hover with the wrapper kept: after its Background changed over the hover brush, a change
            // to only the Border's record brush rewrites the wrapper's brush and must not put the stale hover brush back.
            {
                var hover = new SolidColorBrush(Microsoft.UI.Colors.Orange);
                Element Render(int i) => Flyout(i < 2 ? Border(TextBlock("child")) : Border(TextBlock("child")) with { Background = Brushes[0] },
                        TextBlock("flyout"))
                    .Background(Brushes[i == 0 ? 2 : 1]).InteractionStates(s => s.PointerOver(background: hover));
                using var reconciler = new Reconciler();
                var first = Render(0);
                var border = (WinUI.Border)reconciler.Mount(first, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(border, true);
                    var second = Render(1);
                    reconciler.Update(first, second, border, static () => { });
                    reconciler.Update(second, Render(2), border, static () => { });
                    var during = ColorOf(border.Background);
                    H.Check("LayeredPrecedence_WrapperKeptOverBorderRecord_AfterDisplacedHover",
                        ReferenceEquals(border.Background, Brushes[1]), $"during={during}");
                }
                finally { reconciler.UnmountChild(border); }
            }

            // While the wrapper's hover background shows, it stays, and leaving the state shows the wrapper's brush.
            var orange = new SolidColorBrush(Microsoft.UI.Colors.Orange);
            static Element Target(int i) => i == 0 ? Border(TextBlock("child")) : Border(TextBlock("child")) with { Background = Brushes[1] };
            Hovered("Hovered", i => Flyout(Target(i), TextBlock("flyout")).Background(Brushes[2]).InteractionStates(s => s.PointerOver(background: orange)),
                orange.Color.ToString(), Brushes[2].Color.ToString());
            // Dropping the states in the same update leaves the wrapper's normal brush, not the hover one.
            Hovered("HoveredStatesDropped", i =>
            {
                Element wrapper = Flyout(Target(i), TextBlock("flyout")).Background(Brushes[2]);
                return i == 0 ? wrapper.InteractionStates(s => s.PointerOver(background: orange)) : wrapper;
            }, Brushes[2].Color.ToString(), Brushes[2].Color.ToString());
            // Dropping the wrapper's Background in the same update hands it to the Border's record brush.
            Hovered("HoveredWrapperDropsBackground", i =>
            {
                Element wrapper = Flyout(Target(i), TextBlock("flyout"));
                return (i == 0 ? wrapper.Background(Brushes[2]) : wrapper).InteractionStates(s => s.PointerOver(background: orange));
            }, null, Brushes[1].Color.ToString());

            void Hovered(string name, Func<int, Element> render, string? expectedDuring, string expectedAfter)
            {
                using var hoverReconciler = new Reconciler();
                var hoverInitial = render(0);
                var hovered = (WinUI.Border)hoverReconciler.Mount(hoverInitial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(hovered, true);
                    hoverReconciler.Update(hoverInitial, render(1), hovered, static () => { });
                    var during = ColorOf(hovered.Background);
                    InteractionStateApplier.SimulatePointerOverForTests(hovered, false);
                    H.Check($"LayeredPrecedence_WrapperBackgroundOverBorderRecord_{name}",
                        (expectedDuring is null || during == expectedDuring) && ColorOf(hovered.Background) == expectedAfter,
                        $"during={during} after={ColorOf(hovered.Background)}");
                }
                finally { hoverReconciler.UnmountChild(hovered); }
            }
        }

        private string Expected(Shape shape, int value)
        {
            using var reconciler = new Reconciler();
            var control = (FrameworkElement)reconciler.Mount(shape.Target(value), static () => { })!;
            try { return shape.Read(control); }
            finally { reconciler.UnmountChild(control); }
        }

        private void CheckInnerChangeKeepsWrapper(Shape shape, Layering layering)
        {
            var wrapper = Expected(shape, 2);
            using var reconciler = new Reconciler();
            var initial = Layered(shape, layering, inner: 0, outer: 2);
            var control = (FrameworkElement)reconciler.Mount(initial, static () => { })!;
            try
            {
                var mounted = shape.Read(control);
                reconciler.Update(initial, Layered(shape, layering, inner: 1, outer: 2), control, static () => { });
                var updated = shape.Read(control);
                H.Check($"LayeredPrecedence_{layering}_{shape.Name}_InnerChangeKeepsWrapper", mounted == wrapper && updated == wrapper,
                    $"wrapper={wrapper} mounted={mounted} updated={updated}");
            }
            finally { reconciler.UnmountChild(control); }
        }

        private void CheckWrapperRemovalRestoresInner(Shape shape, Layering layering)
        {
            var inner = Expected(shape, 0);
            using var reconciler = new Reconciler();
            var initial = Layered(shape, layering, inner: 0, outer: 2);
            var control = (FrameworkElement)reconciler.Mount(initial, static () => { })!;
            try
            {
                reconciler.Update(initial, Layered(shape, layering, inner: 0, outer: null), control, static () => { });
                var updated = shape.Read(control);
                H.Check($"LayeredPrecedence_{layering}_{shape.Name}_WrapperRemovalRestoresInner", updated == inner,
                    $"inner={inner} updated={updated}");
            }
            finally { reconciler.UnmountChild(control); }
        }

        // The wrapper keeps its foreground and drops its hover state while the pointer is over the
        // target and the target's own foreground changes. The target's change is not written (the
        // wrapper owns the field), so releasing the hover must not count on that write.
        private void CheckHoveredWrapperDropsStatesWhileTargetChanges()
        {
            using var reconciler = new Reconciler();
            var outer = Brushes[2];
            string? seenBySetter = null;
            Element Render(int inner, bool states)
            {
                var wrapper = Flyout(TextBlock("target").Foreground(Brushes[inner]).Set(tb => seenBySetter = ColorOf(tb.Foreground)),
                    TextBlock("flyout")).Foreground(outer);
                return states ? wrapper.InteractionStates(s => s.PointerOver(foreground: new SolidColorBrush(Microsoft.UI.Colors.Orange))) : wrapper;
            }
            var initial = Render(0, states: true);
            var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
            try
            {
                InteractionStateApplier.SimulatePointerOverForTests(text, true);
                H.Check("LayeredPrecedence_HoveredWrapperDropsStates_Entered", ColorOf(text.Foreground) == Microsoft.UI.Colors.Orange.ToString());
                reconciler.Update(initial, Render(1, states: false), text, static () => { });
                // The target writes no foreground (the wrapper owns it), so the hover is released before its setters run.
                H.Check("LayeredPrecedence_HoveredWrapperDropsStates_SetterSeesRelease", seenBySetter == outer.Color.ToString(),
                    $"seen={seenBySetter}");
                H.Check("LayeredPrecedence_HoveredWrapperDropsStates_WrapperForeground", ReferenceEquals(text.Foreground, outer),
                    $"foreground={ColorOf(text.Foreground)}");
            }
            finally { reconciler.UnmountChild(text); }
        }
    }
}
