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
    private sealed record ProbeTextElement(int Version) : Element;
    private sealed record ForwardProbeElement(Element Inner) : Element;
    private sealed record ForwardDecorator(Element Target, Action? AfterUpdate = null) : Element;

    // A third-party forwarding decorator: it reconciles its target on the same control, then runs its own code.
    private sealed class ForwardDecoratorHandler : Microsoft.UI.Reactor.Core.V1Protocol.IDecoratorElementHandler<ForwardDecorator>
    {
        public UIElement Mount(Microsoft.UI.Reactor.Core.V1Protocol.MountContext ctx, ForwardDecorator element) => ctx.MountChild(element.Target)!;
        public UIElement Update(Microsoft.UI.Reactor.Core.V1Protocol.UpdateContext ctx, ForwardDecorator oldEl, ForwardDecorator newEl, UIElement control)
        {
            var next = ctx.ReconcileChild(oldEl.Target, newEl.Target, control)!;
            newEl.AfterUpdate?.Invoke();
            return next;
        }
        public Microsoft.UI.Reactor.Core.V1Protocol.V1UnmountDisposition Unmount(Microsoft.UI.Reactor.Core.V1Protocol.UnmountContext ctx,
            ForwardDecorator? element, UIElement control)
        {
            if (element is not null && control is FrameworkElement target)
                Reconciler.SetElementTag(target, element.Target);
            ctx.Reconciler.UnmountChild(control);
            return Microsoft.UI.Reactor.Core.V1Protocol.V1UnmountDisposition.SkipPool;
        }
        public Element? GetSourceTarget(ForwardDecorator element) => element.Target;
    }
    internal sealed class Execution(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            CheckForeground();
            CheckPanelBrushes();
            CheckFontFamily();
            CheckHoveredStatesRemoved();
            CheckBorderRecordAndModifier();
            CheckBorderBackgroundWrites();
            CheckRichTextTypedForeground();
            CheckRecordChangeUnderEqualModifier();
            // The target's own states hover the foreground, or only its opacity.
            CheckNestedStatesRemoved("TargetForeground", s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green)));
            CheckNestedStatesRemoved("TargetOpacity", s => s.PointerOver(opacity: 0.8f));
            return Task.CompletedTask;
        }

        // A hovered flyout and its target drop their states in the same update, and the flyout
        // re-declares an equal foreground. The target's update removes the tracker before the
        // flyout's modifiers run, and the flyout's normal brush must still come back.
        private void CheckNestedStatesRemoved(string name,
            Func<Microsoft.UI.Reactor.Animation.InteractionStatesBuilder, Microsoft.UI.Reactor.Animation.InteractionStatesBuilder> target)
        {
            using var reconciler = new Reconciler();
            var initial = Flyout(TextBlock("target").InteractionStates(target), TextBlock("flyout"))
                .Foreground(Solid(Microsoft.UI.Colors.Black))
                .InteractionStates(s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Orange)));
            var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
            try
            {
                InteractionStateApplier.SimulatePointerOverForTests(text, true);
                var hovered = ColorOf(text.Foreground);
                reconciler.Update(initial, Flyout(TextBlock("target"), TextBlock("flyout")).Foreground(Solid(Microsoft.UI.Colors.Black)), text, static () => { });
                H.Check($"EquivalentBrushWrite_NestedStatesRemoved_{name}_NormalForegroundBack",
                    hovered == Microsoft.UI.Colors.Orange && ColorOf(text.Foreground) == Microsoft.UI.Colors.Black,
                    $"hovered={hovered} updated={ColorOf(text.Foreground)}");
            }
            finally { reconciler.UnmountChild(text); }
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
            // TextBlock's shallow skip ignores FontFamily, so each render also changes the text to
            // force the update. A cached instance (the string overload's) must win too.
            Run<WinUI.TextBlock>("TextBlockFontFamily",
                i => Modifier(TextBlock("t" + i) with { FontFamily = new FontFamily(i == 0 ? "Arial" : "Segoe UI") }).FontFamily(new FontFamily("Consolas")),
                static t => t.FontFamily.Source, "Consolas");
            var consolas = new FontFamily("Consolas");
            Run<WinUI.TextBlock>("TextBlockFontFamilyReused",
                i => Modifier(TextBlock("t" + i) with { FontFamily = new FontFamily(i == 0 ? "Arial" : "Segoe UI") }).FontFamily(consolas),
                static t => t.FontFamily.Source, "Consolas");
            Run<WinUI.TextBlock>("TextBlockFontFamilyCleared",
                i => Modifier(TextBlock("t" + i) with { FontFamily = i == 0 ? new FontFamily("Arial") : null }).FontFamily(new FontFamily("Consolas")),
                static t => t.FontFamily.Source, "Consolas");

            // The same records under a flyout that declares the modifier on the shared target.
            Run<WinUI.Canvas>("FlyoutCanvasBackground",
                i => Flyout(Canvas() with { Background = Record(i) }, TextBlock("flyout")).Background(Solid(Microsoft.UI.Colors.Red)),
                static c => ColorOf(c.Background).ToString(), red);
            Run<WinUI.Border>("FlyoutBorderBrush",
                i => Flyout(Border(TextBlock("child")) with { BorderBrush = Record(i) }, TextBlock("flyout")).BorderBrush(Solid(Microsoft.UI.Colors.Red)),
                static b => ColorOf(b.BorderBrush).ToString(), red);
            Run<WinUI.Border>("FlyoutBorderBackground",
                i => Flyout(Border(TextBlock("child")) with { Background = Record(i) }, TextBlock("flyout")).Background(Solid(Microsoft.UI.Colors.Red)),
                static b => ColorOf(b.Background).ToString(), red);
            Run<WinUI.RichTextBlock>("FlyoutRichTextForeground",
                i => Flyout(RichTextBlock("rich" + i) with { Foreground = Record(i) }, TextBlock("flyout")).Foreground(Solid(Microsoft.UI.Colors.Red)),
                static r => ColorOf(r.Foreground).ToString(), red);
            Run<WinUI.TextBlock>("FlyoutTextBlockFontFamily",
                i => Flyout(TextBlock("t" + i) with { FontFamily = new FontFamily(i == 0 ? "Arial" : "Segoe UI") }, TextBlock("flyout"))
                    .FontFamily(new FontFamily("Consolas")),
                static t => t.FontFamily.Source, "Consolas");
            // The target's record cleared, and the target adding its own font over an unchanged record.
            Run<WinUI.Canvas>("FlyoutCanvasBackgroundCleared",
                i => Flyout(Canvas() with { Background = i == 0 ? Record(0) : null }, TextBlock("flyout")).Background(Solid(Microsoft.UI.Colors.Red)),
                static c => ColorOf(c.Background).ToString(), red);
            Run<WinUI.Border>("FlyoutBorderBrushCleared",
                i => Flyout(Border(TextBlock("child" + i)) with { BorderBrush = i == 0 ? Record(0) : null }, TextBlock("flyout"))
                    .BorderBrush(Solid(Microsoft.UI.Colors.Red)),
                static b => ColorOf(b.BorderBrush).ToString(), red);
            var arial = new FontFamily("Arial");
            Run<WinUI.TextBlock>("FlyoutTargetFontFamilyAdded",
                i => Flyout(i == 0 ? TextBlock("t" + i) with { FontFamily = arial }
                        : (TextBlock("t" + i) with { FontFamily = arial }).FontFamily(new FontFamily("Courier New")),
                    TextBlock("flyout")).FontFamily(new FontFamily("Consolas")),
                static t => t.FontFamily.Source, "Consolas");

            // A flyout and its Border both drop their Background modifiers: the record takes over even
            // when it equals the Border's departed modifier.
            var blue = Record(0);
            void BothDrop(string name, Func<Brush> borderModifier)
            {
                Element Render(int i) => i == 0
                    ? Flyout((Border(TextBlock("c")) with { Background = blue }).Background(borderModifier()), TextBlock("f")).Background(Solid(Microsoft.UI.Colors.Red))
                    : Flyout(Border(TextBlock("c")) with { Background = blue }, TextBlock("f"));
                using var reconciler = new Reconciler();
                var initial = Render(0);
                var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
                try
                {
                    var mounted = ColorOf(border.Background);
                    reconciler.Update(initial, Render(1), border, static () => { });
                    H.Check($"EquivalentBrushWrite_FlyoutAndBorderDropBackground_{name}_RecordBack",
                        mounted == Microsoft.UI.Colors.Red && ColorOf(border.Background) == Microsoft.UI.Colors.Blue,
                        $"mounted={mounted} updated={ColorOf(border.Background)}");
                }
                finally { reconciler.UnmountChild(border); }
            }
            BothDrop("EqualModifier", () => Solid(Microsoft.UI.Colors.Blue));
            BothDrop("RecordInstanceModifier", () => blue);

            // Only the flyout drops its modifier: the target's record, unchanged or an equal fresh
            // brush, shows again rather than being cleared.
            void FlyoutDrops<TControl>(string name, Func<int, Element> target, Func<Element, Element> declare, Func<TControl, string> read, string expected)
                where TControl : FrameworkElement
            {
                using var reconciler = new Reconciler();
                var initial = declare(Flyout(target(0), TextBlock("f")));
                var control = (TControl)reconciler.Mount(initial, static () => { })!;
                try
                {
                    var mounted = read(control);
                    reconciler.Update(initial, Flyout(target(1), TextBlock("f")), control, static () => { });
                    H.Check($"EquivalentBrushWrite_FlyoutDropsModifier_{name}_RecordBack", mounted != expected && read(control) == expected,
                        $"mounted={mounted} updated={read(control)}");
                }
                finally { reconciler.UnmountChild(control); }
            }
            string blueText = Microsoft.UI.Colors.Blue.ToString();
            Element RedBackground(Element e) => e.Background(Solid(Microsoft.UI.Colors.Red));
            FlyoutDrops<WinUI.Border>("BorderBackground", _ => Border(TextBlock("c")) with { Background = blue }, RedBackground,
                static b => ColorOf(b.Background).ToString(), blueText);
            FlyoutDrops<WinUI.Border>("BorderBackgroundEqualRecord", i => Border(TextBlock("c")) with { Background = i == 0 ? blue : Solid(Microsoft.UI.Colors.Blue) },
                RedBackground, static b => ColorOf(b.Background).ToString(), blueText);
            FlyoutDrops<WinUI.Border>("BorderBrush", _ => Border(TextBlock("c")) with { BorderBrush = blue },
                static e => e.BorderBrush(Solid(Microsoft.UI.Colors.Red)), static b => ColorOf(b.BorderBrush).ToString(), blueText);
            FlyoutDrops<WinUI.Canvas>("CanvasBackground", _ => Canvas() with { Background = blue }, RedBackground,
                static c => ColorOf(c.Background).ToString(), blueText);
            FlyoutDrops<WinUI.RichTextBlock>("RichTextForeground", _ => RichTextBlock("rich") with { Foreground = blue },
                static e => e.Foreground(Solid(Microsoft.UI.Colors.Red)), static r => ColorOf(r.Foreground).ToString(), blueText);
            FlyoutDrops<WinUI.TextBlock>("TextBlockFontFamily", _ => TextBlock("t") with { FontFamily = arial },
                static e => e.FontFamily(new FontFamily("Consolas")), static t => t.FontFamily.Source, "Arial");

            // The same drop while the flyout's hover state shows: the state's brush stays, and the record
            // is what the pointer leaving restores.
            void FlyoutDropsWhileHovered<TControl>(string name, Element target, Func<Element, Element> declare,
                Func<Microsoft.UI.Reactor.Animation.InteractionStatesBuilder, Microsoft.UI.Reactor.Animation.InteractionStatesBuilder> hover,
                Func<TControl, Brush?> read) where TControl : FrameworkElement
            {
                using var reconciler = new Reconciler();
                var initial = declare(Flyout(target, TextBlock("f"))).InteractionStates(hover);
                var control = (TControl)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(control, true);
                    var hovered = ColorOf(read(control));
                    reconciler.Update(initial, Flyout(target, TextBlock("f")).InteractionStates(hover), control, static () => { });
                    var during = ColorOf(read(control));
                    InteractionStateApplier.SimulatePointerOverForTests(control, false);
                    H.Check($"EquivalentBrushWrite_FlyoutDropsModifierWhileHovered_{name}",
                        hovered == Microsoft.UI.Colors.Green && during == Microsoft.UI.Colors.Green && ColorOf(read(control)) == Microsoft.UI.Colors.Blue,
                        $"hovered={hovered} during={during} exit={ColorOf(read(control))}");
                }
                finally { reconciler.UnmountChild(control); }
            }
            FlyoutDropsWhileHovered<WinUI.RichTextBlock>("RichTextForeground", RichTextBlock("rich") with { Foreground = blue },
                static e => e.Foreground(Solid(Microsoft.UI.Colors.Red)), static s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green)),
                static r => r.Foreground);
            FlyoutDropsWhileHovered<WinUI.Border>("BorderBackground", Border(TextBlock("c")) with { Background = blue },
                static e => e.Background(Solid(Microsoft.UI.Colors.Red)), static s => s.PointerOver(background: Solid(Microsoft.UI.Colors.Green)),
                static b => b.Background);

            // The hovered flyout drops its modifier and its states together: the record shows at once.
            void FlyoutDropsAllWhileHovered<TControl>(string name, Element target, Func<Element, Element> declare,
                Func<Microsoft.UI.Reactor.Animation.InteractionStatesBuilder, Microsoft.UI.Reactor.Animation.InteractionStatesBuilder> hover,
                Func<TControl, Brush?> read) where TControl : FrameworkElement
            {
                using var reconciler = new Reconciler();
                var initial = declare(Flyout(target, TextBlock("f"))).InteractionStates(hover);
                var control = (TControl)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(control, true);
                    var hovered = ColorOf(read(control));
                    reconciler.Update(initial, Flyout(target, TextBlock("f")), control, static () => { });
                    H.Check($"EquivalentBrushWrite_FlyoutDropsModifierAndStatesWhileHovered_{name}",
                        hovered == Microsoft.UI.Colors.Green && ColorOf(read(control)) == Microsoft.UI.Colors.Blue,
                        $"hovered={hovered} updated={ColorOf(read(control))}");
                }
                finally { reconciler.UnmountChild(control); }
            }
            FlyoutDropsAllWhileHovered<WinUI.RichTextBlock>("RichTextForeground", RichTextBlock("rich") with { Foreground = blue },
                static e => e.Foreground(Solid(Microsoft.UI.Colors.Red)), static s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green)),
                static r => r.Foreground);
            FlyoutDropsAllWhileHovered<WinUI.Border>("BorderBackground", Border(TextBlock("c")) with { Background = blue },
                static e => e.Background(Solid(Microsoft.UI.Colors.Red)), static s => s.PointerOver(background: Solid(Microsoft.UI.Colors.Green)),
                static b => b.Background);

            // The Border's record changes under a hovered flyout that declares the same colour again as a new
            // brush: that isn't a change, so the hover brush stays, as it does without a layer below.
            using (var reconciler = new Reconciler())
            {
                Element Render(int i) => Flyout(Border(TextBlock("c")) with { Background = i == 0 ? blue : Solid(Microsoft.UI.Colors.Yellow) },
                        TextBlock("f")).Background(Solid(Microsoft.UI.Colors.Red))
                    .InteractionStates(s => s.PointerOver(background: Solid(Microsoft.UI.Colors.Orange)));
                var initial = Render(0);
                var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(border, true);
                    var hovered = ColorOf(border.Background);
                    reconciler.Update(initial, Render(1), border, static () => { });
                    var during = ColorOf(border.Background);
                    InteractionStateApplier.SimulatePointerOverForTests(border, false);
                    H.Check("EquivalentBrushWrite_FlyoutEqualBackgroundOverRecordChangeWhileHovered_Border",
                        hovered == Microsoft.UI.Colors.Orange && during == Microsoft.UI.Colors.Orange && ColorOf(border.Background) == Microsoft.UI.Colors.Red,
                        $"hovered={hovered} during={during} exit={ColorOf(border.Background)}");
                }
                finally { reconciler.UnmountChild(border); }
            }

            // The hovered flyout drops its foreground modifier and keeps a state that no longer declares a
            // foreground: the record shows, and nothing is left behind after the pointer leaves.
            using (var reconciler = new Reconciler())
            {
                var initial = Flyout(RichTextBlock("rich") with { Foreground = blue }, TextBlock("f")).Foreground(Solid(Microsoft.UI.Colors.Red))
                    .InteractionStates(s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green)));
                var rich = (WinUI.RichTextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(rich, true);
                    var hovered = ColorOf(rich.Foreground);
                    reconciler.Update(initial, Flyout(RichTextBlock("rich") with { Foreground = blue }, TextBlock("f"))
                        .InteractionStates(s => s.PointerOver(opacity: 0.9f)), rich, static () => { });
                    var during = ColorOf(rich.Foreground);
                    InteractionStateApplier.SimulatePointerOverForTests(rich, false);
                    H.Check("EquivalentBrushWrite_FlyoutDropsModifierAndStateForegroundWhileHovered_RichText",
                        hovered == Microsoft.UI.Colors.Green && during == Microsoft.UI.Colors.Blue && ColorOf(rich.Foreground) == Microsoft.UI.Colors.Blue,
                        $"hovered={hovered} during={during} exit={ColorOf(rich.Foreground)}");
                }
                finally { reconciler.UnmountChild(rich); }
            }

            // The same drop through a same-key Memo, which has no deferred release of its own.
            using (var reconciler = new Reconciler())
            {
                var initial = Memo("k", () => RichTextBlock("rich") with { Foreground = blue }).Foreground(Solid(Microsoft.UI.Colors.Red))
                    .InteractionStates(s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green)));
                var rich = (WinUI.RichTextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(rich, true);
                    var hovered = ColorOf(rich.Foreground);
                    reconciler.Update(initial, Memo("k", () => RichTextBlock("rich") with { Foreground = blue }), rich, static () => { });
                    var during = ColorOf(rich.Foreground);
                    InteractionStateApplier.SimulatePointerOverForTests(rich, false);
                    H.Check("EquivalentBrushWrite_MemoDropsModifierAndStatesWhileHovered_RichText",
                        hovered == Microsoft.UI.Colors.Green && during == Microsoft.UI.Colors.Blue && ColorOf(rich.Foreground) == Microsoft.UI.Colors.Blue,
                        $"hovered={hovered} during={during} exit={ColorOf(rich.Foreground)}");
                }
                finally { reconciler.UnmountChild(rich); }
            }

            // The same-key Memo keeps its states, but the showing one no longer declares a foreground (issue
            // #1821): the record shows at once, and stays after the pointer leaves. When the state still
            // declares a foreground, its brush stays until the pointer leaves.
            void DropsForegroundWhileHovered(string name, Func<Element, Element> wrap,
                Func<Microsoft.UI.Reactor.Animation.InteractionStatesBuilder, Microsoft.UI.Reactor.Animation.InteractionStatesBuilder> next,
                global::Windows.UI.Color expectedDuring)
            {
                using var reconciler = new Reconciler();
                var initial = wrap(RichTextBlock("rich") with { Foreground = blue }).Foreground(Solid(Microsoft.UI.Colors.Red))
                    .InteractionStates(s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green)));
                var rich = (WinUI.RichTextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(rich, true);
                    var hovered = ColorOf(rich.Foreground);
                    reconciler.Update(initial, wrap(RichTextBlock("rich") with { Foreground = blue }).InteractionStates(next), rich, static () => { });
                    var during = ColorOf(rich.Foreground);
                    InteractionStateApplier.SimulatePointerOverForTests(rich, false);
                    H.Check($"EquivalentBrushWrite_{name}",
                        hovered == Microsoft.UI.Colors.Green && during == expectedDuring && ColorOf(rich.Foreground) == Microsoft.UI.Colors.Blue,
                        $"hovered={hovered} during={during} exit={ColorOf(rich.Foreground)}");
                }
                finally { reconciler.UnmountChild(rich); }
            }
            Element SameKeyMemo(Element target) => Memo("k", () => target);
            DropsForegroundWhileHovered("MemoDropsModifierAndStateForegroundWhileHovered_RichText", SameKeyMemo,
                static s => s.PointerOver(opacity: 0.9f), Microsoft.UI.Colors.Blue);
            DropsForegroundWhileHovered("MemoDropsModifierWhileHovered_RichText", SameKeyMemo,
                static s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green)), Microsoft.UI.Colors.Green);
            // The RichTextBlock's own modifier, with no layer above.
            DropsForegroundWhileHovered("DropsModifierAndStateForegroundWhileHovered_RichText", static e => e,
                static s => s.PointerOver(opacity: 0.9f), Microsoft.UI.Colors.Blue);
            // A state foreground changed to another brush still shows the old one until the next transition.
            DropsForegroundWhileHovered("DropsModifierAndChangesStateForegroundWhileHovered_RichText", static e => e,
                static s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Yellow)), Microsoft.UI.Colors.Green);
            // A TextBlock keeps the same foreground modifier instance, so no normal write happens: the
            // withdrawn state brush still goes away at once.
            using (var reconciler = new Reconciler())
            {
                var redBrush = Solid(Microsoft.UI.Colors.Red);
                var initial = TextBlock("t").Foreground(redBrush).InteractionStates(s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green)));
                var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(text, true);
                    var hovered = ColorOf(text.Foreground);
                    reconciler.Update(initial, TextBlock("t").Foreground(redBrush).InteractionStates(s => s.PointerOver(opacity: 0.9f)), text, static () => { });
                    var during = ColorOf(text.Foreground);
                    InteractionStateApplier.SimulatePointerOverForTests(text, false);
                    H.Check("EquivalentBrushWrite_StateForegroundWithdrawnWhileHovered_TextBlock",
                        hovered == Microsoft.UI.Colors.Green && during == Microsoft.UI.Colors.Red && ColorOf(text.Foreground) == Microsoft.UI.Colors.Red,
                        $"hovered={hovered} during={during} exit={ColorOf(text.Foreground)}");
                }
                finally { reconciler.UnmountChild(text); }
            }
            // A setter in that update sees the normal brush and keeps what it writes, even the state's own
            // brush instance: on the control's own handler, on a per-host registered type, and from a flyout
            // that takes the states over from its unchanged target.
            var hoverBrush = Solid(Microsoft.UI.Colors.Green);
            foreach (var (name, setterBrush) in new[] { ("HoverInstance", hoverBrush), ("Other", Solid(Microsoft.UI.Colors.Purple)) })
            {
                void CheckSetterWins(string path, Func<Brush, Element> render, Func<Brush, Action, Element> next,
                    Action<Reconciler, Action>? register = null)
                {
                    using var reconciler = new Reconciler();
                    var redBrush = Solid(Microsoft.UI.Colors.Red);
                    Brush? beforeSetter = null;
                    WinUI.TextBlock text = null!;
                    void Setter()
                    {
                        beforeSetter = text.Foreground;
                        text.Foreground = setterBrush;
                    }
                    register?.Invoke(reconciler, Setter);
                    var initial = render(redBrush);
                    text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
                    try
                    {
                        InteractionStateApplier.SimulatePointerOverForTests(text, true);
                        var hovered = ColorOf(text.Foreground);
                        reconciler.Update(initial, next(redBrush, Setter), text, static () => { });
                        bool during = ReferenceEquals(text.Foreground, setterBrush);
                        InteractionStateApplier.SimulatePointerOverForTests(text, false);
                        H.Check($"EquivalentBrushWrite_StateForegroundWithdrawnWhileHovered_SetterWins_{path}{name}",
                            hovered == Microsoft.UI.Colors.Green && ReferenceEquals(beforeSetter, redBrush) && during
                                && ReferenceEquals(text.Foreground, setterBrush),
                            $"hovered={hovered} beforeSetter={ColorOf(beforeSetter)} during={during} exit={ColorOf(text.Foreground)}");
                    }
                    finally { reconciler.UnmountChild(text); }
                }
                CheckSetterWins("",
                    red => TextBlock("t").Foreground(red).InteractionStates(s => s.PointerOver(foreground: hoverBrush)),
                    (red, setter) => TextBlock("t").Foreground(red).Set(_ => setter()).InteractionStates(s => s.PointerOver(opacity: 0.9f)));
                CheckSetterWins("RegisteredType_",
                    red => new ProbeTextElement(0).Foreground(red).InteractionStates(s => s.PointerOver(foreground: hoverBrush)),
                    (red, _) => new ProbeTextElement(1).Foreground(red).InteractionStates(s => s.PointerOver(opacity: 0.9f)),
                    static (reconciler, setter) => reconciler.RegisterType<ProbeTextElement, WinUI.TextBlock>(
                        mount: static (_, _, _) => new WinUI.TextBlock { Text = "probe" },
                        update: (_, _, _, _, _) =>
                        {
                            setter();
                            return null;
                        }));
                CheckSetterWins("FlyoutTakesOverStates_",
                    red => Flyout(TextBlock("t").Foreground(red).InteractionStates(s => s.PointerOver(foreground: hoverBrush)), TextBlock("f")),
                    (red, setter) => Flyout(TextBlock("t").Foreground(red).InteractionStates(s => s.PointerOver(foreground: hoverBrush)), TextBlock("f"))
                        .InteractionStates(s => s.PointerOver(opacity: 0.9f)).Set(_ => setter()));
                CheckSetterWins("ForwardingDecorator_",
                    red => new ForwardDecorator(TextBlock("t").Foreground(red)).InteractionStates(s => s.PointerOver(foreground: hoverBrush)),
                    (red, setter) => new ForwardDecorator(TextBlock("t").Foreground(red), setter).InteractionStates(s => s.PointerOver(opacity: 0.9f)),
                    static (reconciler, _) => reconciler.RegisterDecoratorHandler(new ForwardDecoratorHandler()));
            }
            // A forwarding registered type writes an equal but new foreground and withdraws the state's, while the
            // element it forwards to drops its own states and so removes the tracker first: the normal brush
            // still goes back on.
            using (var reconciler = new Reconciler())
            {
                reconciler.RegisterType<ForwardProbeElement, UIElement>(
                    mount: static (r, el, rerender) => r.Mount(el.Inner, rerender)!,
                    update: static (r, oldEl, newEl, control, rerender) => r.UpdateChild(oldEl.Inner, newEl.Inner, control, rerender));
                var initial = new ForwardProbeElement(TextBlock("t").InteractionStates(s => s.PointerOver(opacity: 0.8f)))
                    .Foreground(Solid(Microsoft.UI.Colors.Red)).InteractionStates(s => s.PointerOver(foreground: hoverBrush));
                var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(text, true);
                    var hovered = ColorOf(text.Foreground);
                    reconciler.Update(initial, new ForwardProbeElement(TextBlock("t")).Foreground(Solid(Microsoft.UI.Colors.Red))
                        .InteractionStates(s => s.PointerOver(opacity: 0.9f)), text, static () => { });
                    var during = ColorOf(text.Foreground);
                    InteractionStateApplier.SimulatePointerOverForTests(text, false);
                    H.Check("EquivalentBrushWrite_StateForegroundWithdrawnWhileHovered_ForwardedStatesRemoved",
                        hovered == Microsoft.UI.Colors.Green && during == Microsoft.UI.Colors.Red && ColorOf(text.Foreground) == Microsoft.UI.Colors.Red,
                        $"hovered={hovered} during={during} exit={ColorOf(text.Foreground)}");
                }
                finally { reconciler.UnmountChild(text); }
            }
            // A Markdown selection marker is its own control around its child, so the child never takes the
            // release: the marker's update callback still sees the normal brush and keeps the hover instance it writes.
            using (var reconciler = new Reconciler())
            {
                var redBrush = Solid(Microsoft.UI.Colors.Red);
                var initial = Microsoft.UI.Reactor.Markdown.MarkdownTextSelection.Surface("m", TextBlock("m")).Foreground(redBrush)
                    .InteractionStates(s => s.PointerOver(foreground: hoverBrush));
                var marker = (WinUI.Control)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(marker, true);
                    var hovered = ColorOf(marker.Foreground);
                    Brush? beforeCallback = null;
                    reconciler.Update(initial, Microsoft.UI.Reactor.Markdown.MarkdownTextSelection.Surface("m", TextBlock("m")).Foreground(redBrush)
                        .InteractionStates(s => s.PointerOver(opacity: 0.9f)).OnUpdateAdd(fe =>
                        {
                            beforeCallback = ((WinUI.Control)fe).Foreground;
                            ((WinUI.Control)fe).Foreground = hoverBrush;
                        }), marker, static () => { });
                    bool during = ReferenceEquals(marker.Foreground, hoverBrush);
                    InteractionStateApplier.SimulatePointerOverForTests(marker, false);
                    H.Check("EquivalentBrushWrite_StateForegroundWithdrawnWhileHovered_MarkdownMarkerCallbackWins",
                        hovered == Microsoft.UI.Colors.Green && ReferenceEquals(beforeCallback, redBrush) && during
                            && ReferenceEquals(marker.Foreground, hoverBrush),
                        $"hovered={hovered} beforeCallback={ColorOf(beforeCallback)} during={during} exit={ColorOf(marker.Foreground)}");
                }
                finally { reconciler.UnmountChild(marker); }
            }
            // With no foreground declared, the style's shows again: the state's local value goes away.
            using (var reconciler = new Reconciler())
            {
                var initial = TextBlock("t").InteractionStates(s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green)));
                var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(text, true);
                    var hovered = ColorOf(text.Foreground);
                    reconciler.Update(initial, TextBlock("t").InteractionStates(s => s.PointerOver(opacity: 0.9f)), text, static () => { });
                    H.Check("EquivalentBrushWrite_StateForegroundWithdrawnWhileHovered_StyleForeground",
                        hovered == Microsoft.UI.Colors.Green
                            && ReferenceEquals(text.ReadLocalValue(WinUI.TextBlock.ForegroundProperty), DependencyProperty.UnsetValue),
                        $"hovered={hovered} updated={ColorOf(text.Foreground)}");
                }
                finally { reconciler.UnmountChild(text); }
            }
            // A same-key Memo that only changes its states leaves its target alone, so no handler runs: the
            // record still comes back at once.
            using (var reconciler = new Reconciler())
            {
                Element Target() => RichTextBlock("rich") with { Foreground = blue };
                var initial = Memo("k", Target).InteractionStates(s => s.PointerOver(foreground: Solid(Microsoft.UI.Colors.Green)));
                var rich = (WinUI.RichTextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(rich, true);
                    var hovered = ColorOf(rich.Foreground);
                    reconciler.Update(initial, Memo("k", Target).InteractionStates(s => s.PointerOver(opacity: 0.9f)), rich, static () => { });
                    var during = ColorOf(rich.Foreground);
                    InteractionStateApplier.SimulatePointerOverForTests(rich, false);
                    H.Check("EquivalentBrushWrite_MemoStateForegroundWithdrawnWhileHovered_RichText",
                        hovered == Microsoft.UI.Colors.Green && during == Microsoft.UI.Colors.Blue && ColorOf(rich.Foreground) == Microsoft.UI.Colors.Blue,
                        $"hovered={hovered} during={during} exit={ColorOf(rich.Foreground)}");
                }
                finally { reconciler.UnmountChild(rich); }
            }
            // The same skipped Memo's update callback sees the record and keeps the hover instance it writes.
            using (var reconciler = new Reconciler())
            {
                Element Target() => RichTextBlock("rich") with { Foreground = blue };
                var initial = Memo("k", Target).InteractionStates(s => s.PointerOver(foreground: hoverBrush)).OnUpdateAdd(static _ => { });
                var rich = (WinUI.RichTextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(rich, true);
                    var hovered = ColorOf(rich.Foreground);
                    Brush? beforeCallback = null;
                    reconciler.Update(initial, Memo("k", Target).InteractionStates(s => s.PointerOver(opacity: 0.9f)).OnUpdateAdd(fe =>
                    {
                        beforeCallback = ((WinUI.RichTextBlock)fe).Foreground;
                        ((WinUI.RichTextBlock)fe).Foreground = hoverBrush;
                    }), rich, static () => { });
                    bool during = ReferenceEquals(rich.Foreground, hoverBrush);
                    InteractionStateApplier.SimulatePointerOverForTests(rich, false);
                    H.Check("EquivalentBrushWrite_MemoStateForegroundWithdrawnWhileHovered_CallbackWins",
                        hovered == Microsoft.UI.Colors.Green && ReferenceEquals(beforeCallback, blue) && during
                            && ReferenceEquals(rich.Foreground, hoverBrush),
                        $"hovered={hovered} beforeCallback={ColorOf(beforeCallback)} during={during} exit={ColorOf(rich.Foreground)}");
                }
                finally { reconciler.UnmountChild(rich); }
            }

            // A TextBlock's own FontFamily modifier goes away while its record stays: the record takes over.
            using (var reconciler = new Reconciler())
            {
                var initial = Modifier(TextBlock("a") with { FontFamily = arial }).FontFamily(new FontFamily("Consolas"));
                var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    var mounted = text.FontFamily.Source;
                    reconciler.Update(initial, TextBlock("b") with { FontFamily = arial }, text, static () => { });
                    H.Check("EquivalentBrushWrite_TextBlockFontFamilyModifierRemoved_RecordBack",
                        mounted == "Consolas" && text.FontFamily.Source == "Arial", $"mounted={mounted} updated={text.FontFamily.Source}");
                }
                finally { reconciler.UnmountChild(text); }
            }
            // A setter's FontFamily still wins over the record that takes over, as at mount.
            using (var reconciler = new Reconciler())
            {
                var courier = new FontFamily("Courier New");
                var initial = Modifier((TextBlock("a") with { FontFamily = arial }).Set(t => t.FontFamily = courier)).FontFamily(new FontFamily("Consolas"));
                var text = (WinUI.TextBlock)reconciler.Mount(initial, static () => { })!;
                try
                {
                    reconciler.Update(initial, (TextBlock("b") with { FontFamily = arial }).Set(t => t.FontFamily = courier), text, static () => { });
                    H.Check("EquivalentBrushWrite_TextBlockFontFamilyModifierRemoved_SetterWins", text.FontFamily.Source == "Courier New",
                        $"updated={text.FontFamily.Source}");
                }
                finally { reconciler.UnmountChild(text); }
            }

            // Hovered, an update that declares equal brushes under different owners, then exit: the brush the
            // owner that shows declares comes back. A layer above that declares the brush owns what shows.
            void HoverAcrossEqualUpdate<TControl>(string name, Func<int, Element> render, Func<TControl, Brush?> read, global::Windows.UI.Color expected)
                where TControl : FrameworkElement
            {
                using var reconciler = new Reconciler();
                var initial = render(0);
                var control = (TControl)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(control, true);
                    var hovered = ColorOf(read(control));
                    reconciler.Update(initial, render(1), control, static () => { });
                    var during = ColorOf(read(control));
                    InteractionStateApplier.SimulatePointerOverForTests(control, false);
                    H.Check($"EquivalentBrushWrite_HoverAcrossEqualUpdate_{name}", ColorOf(read(control)) == expected,
                        $"hovered={hovered} during={during} exit={ColorOf(read(control))}");
                }
                finally { reconciler.UnmountChild(control); }
            }
            Func<Microsoft.UI.Reactor.Animation.InteractionStatesBuilder, Microsoft.UI.Reactor.Animation.InteractionStatesBuilder> GreenHover
                = s => s.PointerOver(background: Solid(Microsoft.UI.Colors.Green));
            HoverAcrossEqualUpdate<WinUI.StackPanel>("PanelEqualNormal", i => VStack(TextBlock("c" + i)).Background(Solid(Microsoft.UI.Colors.Blue)).InteractionStates(GreenHover),
                static p => p.Background, Microsoft.UI.Colors.Blue);
            HoverAcrossEqualUpdate<WinUI.Border>("BorderEqualModifier", i => Border(TextBlock("c" + i)).Background(Solid(Microsoft.UI.Colors.Blue)).InteractionStates(GreenHover),
                static b => b.Background, Microsoft.UI.Colors.Blue);
            HoverAcrossEqualUpdate<WinUI.Border>("BorderModifierToEqualRecord", i => (i == 0
                    ? Border(TextBlock("c")).Background(Solid(Microsoft.UI.Colors.Blue))
                    : Border(TextBlock("c")) with { Background = Solid(Microsoft.UI.Colors.Blue) }).InteractionStates(GreenHover),
                static b => b.Background, Microsoft.UI.Colors.Blue);
            HoverAcrossEqualUpdate<WinUI.Border>("BorderRecordToEqualModifier", i => (i == 0
                    ? Border(TextBlock("c")) with { Background = Solid(Microsoft.UI.Colors.Blue) }
                    : Border(TextBlock("c")).Background(Solid(Microsoft.UI.Colors.Blue))).InteractionStates(GreenHover),
                static b => b.Background, Microsoft.UI.Colors.Blue);
            HoverAcrossEqualUpdate<WinUI.Border>("FlyoutKeepsOverEqualRecord", i => Flyout(Border(TextBlock("c")) with { Background = Solid(Microsoft.UI.Colors.Blue) }, TextBlock("f"))
                    .Background(Solid(Microsoft.UI.Colors.Red)).InteractionStates(GreenHover),
                static b => b.Background, Microsoft.UI.Colors.Red);
            HoverAcrossEqualUpdate<WinUI.Canvas>("FlyoutKeepsOverEqualCanvasRecord", i => Flyout(Canvas() with { Background = Solid(Microsoft.UI.Colors.Blue) }, TextBlock("f"))
                    .Background(Solid(Microsoft.UI.Colors.Red)).InteractionStates(GreenHover),
                static c => c.Background, Microsoft.UI.Colors.Red);
            HoverAcrossEqualUpdate<WinUI.Border>("FlyoutDropsOverEqualRecord", i => i == 0
                    ? Flyout(Border(TextBlock("c")) with { Background = Solid(Microsoft.UI.Colors.Blue) }, TextBlock("f")).Background(Solid(Microsoft.UI.Colors.Red)).InteractionStates(GreenHover)
                    : Flyout(Border(TextBlock("c")) with { Background = Solid(Microsoft.UI.Colors.Blue) }, TextBlock("f")).InteractionStates(GreenHover),
                static b => b.Background, Microsoft.UI.Colors.Blue);
            HoverAcrossEqualUpdate<WinUI.Border>("FlyoutAndTargetEqual", i => Flyout(Border(TextBlock("c" + i)).Background(Solid(Microsoft.UI.Colors.Blue)), TextBlock("f"))
                    .Background(Solid(Microsoft.UI.Colors.Blue)).InteractionStates(GreenHover),
                static b => b.Background, Microsoft.UI.Colors.Blue);
            HoverAcrossEqualUpdate<WinUI.Border>("FlyoutDropsTargetEqualKeeps", i => i == 0
                    ? Flyout(Border(TextBlock("c")).Background(Solid(Microsoft.UI.Colors.Blue)), TextBlock("f")).Background(Solid(Microsoft.UI.Colors.Red)).InteractionStates(GreenHover)
                    : Flyout(Border(TextBlock("c")).Background(Solid(Microsoft.UI.Colors.Blue)), TextBlock("f")).InteractionStates(GreenHover),
                static b => b.Background, Microsoft.UI.Colors.Blue);
            HoverAcrossEqualUpdate<WinUI.StackPanel>("FlyoutDropsPanelEqualKeeps", i => i == 0
                    ? Flyout(VStack(TextBlock("c")).Background(Solid(Microsoft.UI.Colors.Blue)), TextBlock("f")).Background(Solid(Microsoft.UI.Colors.Red)).InteractionStates(GreenHover)
                    : Flyout(VStack(TextBlock("c")).Background(Solid(Microsoft.UI.Colors.Blue)), TextBlock("f")).InteractionStates(GreenHover),
                static p => p.Background, Microsoft.UI.Colors.Blue);
            HoverAcrossEqualUpdate<WinUI.StackPanel>("TargetStatesFlyoutEqual", i => Flyout(VStack(TextBlock("c" + i)).Background(Solid(Microsoft.UI.Colors.Blue)).InteractionStates(GreenHover), TextBlock("f"))
                    .Background(Solid(Microsoft.UI.Colors.Blue)),
                static p => p.Background, Microsoft.UI.Colors.Blue);

            // A hovered state's Background or BorderBrush withdrawn (or changed) by an update shows the
            // normal (or the new) brush now, even though the equal normal brush isn't written again.
            static Brush? BackgroundOf(FrameworkElement fe) => fe switch { WinUI.Border b => b.Background, WinUI.Panel p => p.Background, _ => null };
            static Brush? BorderBrushOf(FrameworkElement fe) => fe switch { WinUI.Border b => b.BorderBrush, WinUI.StackPanel p => p.BorderBrush, _ => null };
            void StateChanged(string name, Func<bool, Element> render, Func<FrameworkElement, Brush?> read, global::Windows.UI.Color expected)
            {
                using var reconciler = new Reconciler();
                var initial = render(true);
                var fe = (FrameworkElement)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(fe, true);
                    var hovered = ColorOf(read(fe));
                    reconciler.Update(initial, render(false), fe, static () => { });
                    H.Check($"EquivalentBrushWrite_HoveredStateChanged_{name}", hovered == Microsoft.UI.Colors.Red && ColorOf(read(fe)) == expected,
                        $"hovered={hovered} updated={ColorOf(read(fe))}");
                }
                finally { reconciler.UnmountChild(fe); }
            }
            Func<Microsoft.UI.Reactor.Animation.InteractionStatesBuilder, Microsoft.UI.Reactor.Animation.InteractionStatesBuilder> Hover(bool first)
                => first ? s => s.PointerOver(background: Solid(Microsoft.UI.Colors.Red)) : s => s.PointerOver(opacity: 0.9f);
            var blueColor = Microsoft.UI.Colors.Blue;
            StateChanged("BorderWithdrawn", first => Border(TextBlock("c")).Background(Solid(blueColor)).InteractionStates(Hover(first)), BackgroundOf, blueColor);
            StateChanged("PanelWithdrawn", first => VStack(TextBlock("c")).Background(Solid(blueColor)).InteractionStates(Hover(first)), BackgroundOf, blueColor);
            StateChanged("FlyoutBorderWithdrawn", first => Flyout(Border(TextBlock("c")).Background(Solid(blueColor)), TextBlock("f")).InteractionStates(Hover(first)),
                BackgroundOf, blueColor);
            StateChanged("FlyoutPanelWithdrawn", first => Flyout(VStack(TextBlock("c")).Background(Solid(blueColor)), TextBlock("f")).InteractionStates(Hover(first)),
                BackgroundOf, blueColor);
            StateChanged("FlyoutOverBorderWithdrawn", first => Flyout(Border(TextBlock("c")), TextBlock("f")).Background(Solid(blueColor)).InteractionStates(Hover(first)),
                BackgroundOf, blueColor);
            StateChanged("PanelChanged", first => VStack(TextBlock("c")).Background(Solid(blueColor))
                .InteractionStates(s => s.PointerOver(background: Solid(first ? Microsoft.UI.Colors.Red : Microsoft.UI.Colors.Green))),
                BackgroundOf, Microsoft.UI.Colors.Green);
            StateChanged("PanelBorderBrushWithdrawn", first => VStack(TextBlock("c")).BorderBrush(Solid(blueColor))
                .InteractionStates(s => first ? s.PointerOver(borderBrush: Solid(Microsoft.UI.Colors.Red)) : s.PointerOver(opacity: 0.9f)),
                BorderBrushOf, blueColor);
            // Only the state's BorderBrush changes, while the update writes a new normal Background: the
            // refresh leaves that Background alone.
            StateChanged("PanelBorderBrushOnly", first => VStack(TextBlock("c")).Background(Solid(first ? blueColor : Microsoft.UI.Colors.Green))
                .InteractionStates(s => s.PointerOver(background: Solid(Microsoft.UI.Colors.Red),
                    borderBrush: Solid(first ? Microsoft.UI.Colors.Red : Microsoft.UI.Colors.Orange))),
                BackgroundOf, Microsoft.UI.Colors.Green);
            // A setter writes a new normal BorderBrush in the update that withdraws the state's: it stands.
            StateChanged("PanelBorderBrushWithdrawnUnderSetter", first => VStack(TextBlock("c"))
                .Set(p => p.BorderBrush = Solid(first ? blueColor : Microsoft.UI.Colors.Green))
                .InteractionStates(s => first ? s.PointerOver(borderBrush: Solid(Microsoft.UI.Colors.Red)) : s.PointerOver(opacity: 0.9f)),
                BorderBrushOf, Microsoft.UI.Colors.Green);
            // A setter writes a new normal BorderBrush in the update that changes the state's: the state's new
            // brush shows, and the setter's is what stays once the states and the setter go away.
            using (var reconciler = new Reconciler())
            {
                var initial = VStack(TextBlock("c")).Set(p => p.BorderBrush = Solid(blueColor))
                    .InteractionStates(s => s.PointerOver(borderBrush: Solid(Microsoft.UI.Colors.Red)));
                var panel = (WinUI.StackPanel)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(panel, true);
                    var hovered = ColorOf(panel.BorderBrush);
                    var changed = VStack(TextBlock("c")).Set(p => p.BorderBrush = Solid(Microsoft.UI.Colors.Green))
                        .InteractionStates(s => s.PointerOver(borderBrush: Solid(Microsoft.UI.Colors.Orange)));
                    reconciler.Update(initial, changed, panel, static () => { });
                    var during = ColorOf(panel.BorderBrush);
                    reconciler.Update(changed, VStack(TextBlock("c")), panel, static () => { });
                    H.Check("EquivalentBrushWrite_HoveredStateChangedUnderSetter_SetterBrushStays",
                        hovered == Microsoft.UI.Colors.Red && during == Microsoft.UI.Colors.Orange && ColorOf(panel.BorderBrush) == Microsoft.UI.Colors.Green,
                        $"hovered={hovered} during={during} dropped={ColorOf(panel.BorderBrush)}");
                }
                finally { reconciler.UnmountChild(panel); }
            }
            // The same, with the normal BorderBrush modifier changing too: the modifier applies after the setter,
            // so its brush is what pointer exit restores.
            using (var reconciler = new Reconciler())
            {
                var initial = VStack(TextBlock("c")).Set(p => p.BorderBrush = Solid(blueColor)).BorderBrush(Solid(blueColor))
                    .InteractionStates(s => s.PointerOver(borderBrush: Solid(Microsoft.UI.Colors.Red)));
                var panel = (WinUI.StackPanel)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(panel, true);
                    var hovered = ColorOf(panel.BorderBrush);
                    reconciler.Update(initial, VStack(TextBlock("c")).Set(p => p.BorderBrush = Solid(Microsoft.UI.Colors.Green))
                        .BorderBrush(Solid(Microsoft.UI.Colors.White))
                        .InteractionStates(s => s.PointerOver(borderBrush: Solid(Microsoft.UI.Colors.Orange))), panel, static () => { });
                    var during = ColorOf(panel.BorderBrush);
                    InteractionStateApplier.SimulatePointerOverForTests(panel, false);
                    H.Check("EquivalentBrushWrite_HoveredStateChangedUnderSetterAndModifier_ModifierRestored",
                        hovered == Microsoft.UI.Colors.Red && during == Microsoft.UI.Colors.Orange && ColorOf(panel.BorderBrush) == Microsoft.UI.Colors.White,
                        $"hovered={hovered} during={during} exit={ColorOf(panel.BorderBrush)}");
                }
                finally { reconciler.UnmountChild(panel); }
            }

            // A flyout and its panel both declare states on the shared control. Only the final config
            // counts: dropping the flyout's states leaves no state brush stuck after the pointer
            // leaves, and an unrelated update writes no brush.
            Element Layered(int i, bool outerStates)
            {
                var panel = VStack(TextBlock("c")).Background(Solid(blueColor)).AutomationId(i.ToString())
                    .InteractionStates(s => s.PointerOver(background: Solid(Microsoft.UI.Colors.Green)));
                var flyout = Flyout(panel, TextBlock("f"));
                return outerStates ? flyout.InteractionStates(s => s.PointerOver(background: Solid(Microsoft.UI.Colors.Orange))) : flyout;
            }
            using (var reconciler = new Reconciler())
            {
                var initial = Layered(0, outerStates: true);
                var panel = (WinUI.StackPanel)reconciler.Mount(initial, static () => { })!;
                try
                {
                    InteractionStateApplier.SimulatePointerOverForTests(panel, true);
                    var hovered = ColorOf(panel.Background);
                    int writes = 0;
                    long token = panel.RegisterPropertyChangedCallback(WinUI.Panel.BackgroundProperty, (_, _) => writes++);
                    var unrelated = Layered(1, outerStates: true);
                    reconciler.Update(initial, unrelated, panel, static () => { });
                    panel.UnregisterPropertyChangedCallback(WinUI.Panel.BackgroundProperty, token);
                    H.Check("EquivalentBrushWrite_LayeredStates_UnrelatedUpdateNotWritten",
                        hovered == Microsoft.UI.Colors.Orange && writes == 0 && ColorOf(panel.Background) == Microsoft.UI.Colors.Orange,
                        $"hovered={hovered} writes={writes} updated={ColorOf(panel.Background)}");

                    reconciler.Update(unrelated, Layered(2, outerStates: false), panel, static () => { });
                    InteractionStateApplier.SimulatePointerOverForTests(panel, false);
                    H.Check("EquivalentBrushWrite_LayeredStates_WrapperDropped_NormalAfterExit", ColorOf(panel.Background) == blueColor,
                        $"background={ColorOf(panel.Background)}");
                }
                finally { reconciler.UnmountChild(panel); }
            }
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

        // Border's descriptor writes its Background (record or modifier) itself, so it compares by value too.
        private void CheckBorderBackgroundWrites()
        {
            using var reconciler = new Reconciler();
            var red = Solid(Microsoft.UI.Colors.Red);
            var initial = Border(TextBlock("a")).Background(red);
            var border = (WinUI.Border)reconciler.Mount(initial, static () => { })!;
            int writes = 0;
            long token = border.RegisterPropertyChangedCallback(WinUI.Border.BackgroundProperty, (_, _) => writes++);
            try
            {
                var equal = Border(TextBlock("b")).Background(Solid(Microsoft.UI.Colors.Red));
                reconciler.Update(initial, equal, border, static () => { });
                H.Check("EquivalentBrushWrite_BorderBackground_EqualNotWritten", writes == 0 && ReferenceEquals(border.Background, red),
                    $"writes={writes}");

                var changed = Border(TextBlock("c")).Background(Solid(Microsoft.UI.Colors.Blue));
                reconciler.Update(equal, changed, border, static () => { });
                H.Check("EquivalentBrushWrite_BorderBackground_ChangeWritten", writes == 1 && ColorOf(border.Background) == Microsoft.UI.Colors.Blue,
                    $"writes={writes}");
            }
            finally
            {
                border.UnregisterPropertyChangedCallback(WinUI.Border.BackgroundProperty, token);
                reconciler.UnmountChild(border);
            }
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
