using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Core;
using static Microsoft.UI.Reactor.Factories;
using Microsoft.UI.Xaml;

ReactorApp.Run<AnimationApp>("Animation");

// <snippet:opacity-transition>
class OpacityDemo : Component
{
    public override Element Render()
    {
        var (visible, setVisible) = UseState(true);

        return VStack(12,
            SubHeading("Opacity Transition"),
            Button(visible ? "Fade Out" : "Fade In",
                () => setVisible(!visible))
                .AutomationName(visible ? "Fade out text" : "Fade in text"),
            TextBlock("This text fades in and out")
                .FontSize(18).Bold()
                .Opacity(visible ? 1.0 : 0.0)
                .OpacityTransition(TimeSpan.FromMilliseconds(500))
        ).Padding(24);
    }
}
// </snippet:opacity-transition>

// <snippet:scale-transition>
class ScaleDemo : Component
{
    public override Element Render()
    {
        var (enlarged, setEnlarged) = UseState(false);

        return VStack(12,
            SubHeading("Scale Transition"),
            Button(enlarged ? "Shrink" : "Enlarge",
                () => setEnlarged(!enlarged))
                .AutomationName(enlarged ? "Shrink sample" : "Enlarge sample"),
            Border(
                TextBlock("Scales up and down").FontSize(18).Bold()
            ).Padding(12)
             .CornerRadius(8)
             .Background(Theme.CardBackground)
             .TransformOrigin(0.5f, 0.5f)
             .Scale(enlarged ? 1.5f : 1.0f)
             .ScaleTransition()
        ).Padding(24);
    }
}
// </snippet:scale-transition>

// <snippet:translation-transition>
class TranslationDemo : Component
{
    public override Element Render()
    {
        var (moved, setMoved) = UseState(false);

        return VStack(12,
            SubHeading("Translation Transition"),
            Button(moved ? "Slide Back" : "Slide Right",
                () => setMoved(!moved))
                .AutomationName(moved ? "Slide sample back" : "Slide sample right"),
            TextBlock("Slides horizontally")
                .FontSize(18).Bold()
                .Translation(moved ? 120f : 0f, 0f, 0f)
                .TranslationTransition()
        ).Padding(24);
    }
}
// </snippet:translation-transition>

// <snippet:background-transition>
class BackgroundDemo : Component
{
    public override Element Render()
    {
        var (warm, setWarm) = UseState(false);

        return VStack(12,
            SubHeading("Background Transition"),
            Button(warm ? "Cool Colors" : "Warm Colors",
                () => setWarm(!warm))
                .AutomationName(warm ? "Switch to cool colors" : "Switch to warm colors"),
            VStack(8,
                TextBlock("Background animates between colors")
                    .Foreground(Theme.AccentText).Bold()
            ).Padding(16)
             .CornerRadius(8)
             .Background(warm ? Theme.SystemCaution : Theme.Accent)
             .BackgroundTransition(TimeSpan.FromMilliseconds(600))
        ).Padding(24);
    }
}
// </snippet:background-transition>

// <snippet:combined-transitions>
class CombinedDemo : Component
{
    public override Element Render()
    {
        var (active, setActive) = UseState(false);

        return VStack(12,
            SubHeading("Combined Transitions"),
            Button(active ? "Reset" : "Animate",
                () => setActive(!active))
                .AutomationName(active ? "Reset combined transitions" : "Run combined transitions"),
            Border(
                TextBlock("All at once").FontSize(16).Bold()
                    .Foreground(Theme.AccentText)
            ).Padding(16)
             .CornerRadius(8)
             .Background(Theme.Accent)
             .Opacity(active ? 1.0 : 0.4)
             .Scale(active ? 1.2f : 1.0f)
             .Translation(active ? 40f : 0f, 0f, 0f)
             .OpacityTransition(TimeSpan.FromMilliseconds(400))
             .ScaleTransition()
             .TranslationTransition()
        ).Padding(24);
    }
}
// </snippet:combined-transitions>

// <snippet:layout-animation>
class LayoutAnimationDemo : Component
{
    public override Element Render()
    {
        var (items, updateItems) = UseReducer(
            new List<string> { "Apple", "Banana", "Cherry" });
        var nextId = UseRef(3);

        return VStack(12,
            SubHeading("Layout Animation"),
            HStack(8,
                Button("Add Item", () =>
                {
                    nextId.Current++;
                    updateItems(l => [$"Item {nextId.Current}", .. l]);
                }).AutomationName("Add layout animation item"),
                Button("Remove First", () =>
                    updateItems(l => l.Count > 0 ? l[1..] : l))
                    .AutomationName("Remove first layout animation item")
            ),
            VStack(4, items.Select(item =>
                Border(
                    TextBlock(item)
                ).Padding(horizontal: 8, vertical: 12)
                    .Background(Theme.CardBackground)
                    .CornerRadius(4)
                    .LayoutAnimation()
                    .WithKey($"item-{item}")
            ).ToArray())
        ).Padding(24);
    }
}
// </snippet:layout-animation>

// <snippet:connected-animation>
class ConnectedAnimationDemo : Component
{
    public override Element Render()
    {
        var (selected, setSelected) = UseState<string?>(null);

        if (selected is not null)
            return VStack(12,
                Button("Back to list", () => setSelected(null))
                    .AutomationName("Return to animation list"),
                TextBlock(selected)
                    .FontSize(28).Bold()
                    .ConnectedAnimation($"title-{selected}")
            ).Padding(24);

        var items = new[] { "Photos", "Music", "Videos" };
        return VStack(12,
            SubHeading("Connected Animation"),
            VStack(4,
                items.Select(item =>
                    Button(item, () => setSelected(item))
                        .AutomationName($"Open {item}")
                        .ConnectedAnimation($"title-{item}")
                        .WithKey($"source-{item}")
                ).ToArray()
            )
        ).Padding(24);
    }
}
// </snippet:connected-animation>

// <snippet:with-animation>
class WithAnimationDemo : Component
{
    public override Element Render()
    {
        var (opacity, setOpacity) = UseState(1.0);

        return VStack(12,
            SubHeading("WithAnimation Scope"),
            Button(opacity > 0.5 ? "Fade Out" : "Fade In", () =>
            {
                Microsoft.UI.Reactor.Animation.AnimationScope.WithAnimation(
                    Microsoft.UI.Reactor.Animation.Curve.Ease(300, Microsoft.UI.Reactor.Animation.Easing.Decelerate), () =>
                    {
                        setOpacity(opacity > 0.5 ? 0.2 : 1.0);
                    });
            }).AutomationName(opacity > 0.5 ? "Fade out with animation" : "Fade in with animation"),
            TextBlock("Compositor-animated via WithAnimation scope")
                .FontSize(18).Bold()
                .Opacity(opacity)
        ).Padding(24);
    }
}
// </snippet:with-animation>

// <snippet:animate-modifier>
class AnimateDemo : Component
{
    public override Element Render()
    {
        var (active, setActive) = UseState(false);

        return VStack(12,
            SubHeading(".Animate() Modifier"),
            Button(active ? "Reset" : "Animate", () => setActive(!active))
                .AutomationName(active ? "Reset animate modifier" : "Run animate modifier"),
            Border(
                TextBlock("Spring-animated").FontSize(18).Bold()
            ).Padding(12).CornerRadius(8).Background(Theme.CardBackground)
             .Opacity(active ? 0.5 : 1.0)
             .Animate(Microsoft.UI.Reactor.Animation.Curve.Spring(0.65f))
        ).Padding(24);
    }
}
// </snippet:animate-modifier>

// <snippet:interaction-states>
class InteractionStatesDemo : Component
{
    public override Element Render()
    {
        return VStack(12,
            SubHeading("InteractionStates"),
            TextBlock("Hover and press — zero reconcile, compositor-driven."),
            HStack(12,
                Border(
                    TextBlock("Hover me").FontSize(16).Bold()
                        .HAlign(HorizontalAlignment.Center).VAlign(VerticalAlignment.Center)
                ).Padding(16).CornerRadius(8).Size(150, 60).Background(Theme.SystemSuccess)
                 .TransformOrigin(0.5f, 0.5f)
                 .InteractionStates(s => s
                    .PointerOver(opacity: 0.85f, scale: 1.05f)
                    .Pressed(scale: 0.95f, opacity: 0.7f)),
                Border(
                    TextBlock("Press me").FontSize(16).Bold()
                        .HAlign(HorizontalAlignment.Center).VAlign(VerticalAlignment.Center)
                ).Padding(16).CornerRadius(8).Size(150, 60).Background(Theme.AccentSecondary)
                 .TransformOrigin(0.5f, 0.5f)
                 .InteractionStates(s => s
                    .PointerOver(scale: 1.03f)
                    .Pressed(scale: 0.97f, opacity: 0.8f),
                    curve: Microsoft.UI.Reactor.Animation.Curve.Spring(0.5f))
            )
        ).Padding(24);
    }
}
// </snippet:interaction-states>

// <snippet:enter-exit-transition>
class TransitionDemo : Component
{
    public override Element Render()
    {
        var (visible, setVisible) = UseState(true);

        return VStack(12,
            SubHeading("Enter/Exit Transition"),
            Button(visible ? "Hide" : "Show", () => setVisible(!visible))
                .AutomationName(visible ? "Hide transition sample" : "Show transition sample"),
            visible
                ? Border(
                    TextBlock("Fade + Slide").FontSize(16).Bold()
                        .HAlign(HorizontalAlignment.Center).VAlign(VerticalAlignment.Center)
                ).Padding(12).CornerRadius(8).Size(200, 60).Background(Theme.SystemCritical)
                 .Transition(Microsoft.UI.Reactor.Animation.Transition.Fade + Microsoft.UI.Reactor.Animation.Transition.Slide(Microsoft.UI.Reactor.Animation.Edge.Bottom))
                : (Element)TextBlock("(removed from tree)")
        ).Padding(24);
    }
}
// </snippet:enter-exit-transition>

// <snippet:stagger>
class StaggerDemo : Component
{
    public override Element Render()
    {
        var initialItems = UseMemo(() => new[] { "One", "Two", "Three", "Four", "Five" });
        var (items, setItems) = UseState(initialItems);

        return VStack(12,
            SubHeading("Staggered Animation"),
            Button("Shuffle", () => setItems(items.OrderBy(_ => Random.Shared.Next()).ToArray()))
                .AutomationName("Shuffle staggered items"),
            VStack(4, items.Select(item =>
                Border(TextBlock(item)).Padding(horizontal: 8, vertical: 12).Background(Theme.CardBackground)
                    .CornerRadius(4).LayoutAnimation()
                    .WithKey(item)
            ).ToArray()).Stagger(TimeSpan.FromMilliseconds(40))
        ).Padding(24);
    }
}
// </snippet:stagger>

// <snippet:keyframes>
class KeyframeDemo : Component
{
    public override Element Render()
    {
        var (count, setCount) = UseState(0);

        return VStack(12,
            SubHeading("Keyframe Animation"),
            Button("Pulse!", () => setCount(count + 1))
                .AutomationName("Run pulse keyframe animation"),
            Border(
                TextBlock("Pulse target").FontSize(16).Bold()
                    .HAlign(HorizontalAlignment.Center).VAlign(VerticalAlignment.Center)
            ).Padding(12).CornerRadius(8).Size(200, 60).Background(Theme.AccentSecondary)
             .TransformOrigin(0.5f, 0.5f)
             .Keyframes("pulse", count, kf => kf
                .Duration(600)
                .At(0.0f, scale: global::System.Numerics.Vector3.One)
                .At(0.4f, scale: new global::System.Numerics.Vector3(1.3f, 1.3f, 1f), easing: Microsoft.UI.Reactor.Animation.Easing.Decelerate)
                .At(0.7f, scale: new global::System.Numerics.Vector3(0.95f, 0.95f, 1f))
                .At(1.0f, scale: global::System.Numerics.Vector3.One, easing: Microsoft.UI.Reactor.Animation.Easing.Accelerate))
        ).Padding(24);
    }
}
// </snippet:keyframes>

// <snippet:choreography>
class ChoreographyDemo : Component
{
    public override Element Render()
    {
        var (phase, setPhase) = UseState(0);

        return VStack(12,
            SubHeading("Choreography (WithAnimationAsync)"),
            Button("Run Sequence", async () =>
            {
                await Microsoft.UI.Reactor.Animation.AnimationScope.WithAnimationAsync(
                    Microsoft.UI.Reactor.Animation.Curve.Ease(200), () => setPhase(1));
                await Microsoft.UI.Reactor.Animation.AnimationScope.WithAnimationAsync(
                    Microsoft.UI.Reactor.Animation.Curve.Spring(0.7f), () => setPhase(2));
            }).AutomationName("Run choreography sequence"),
            TextBlock($"Phase: {phase}").FontSize(18).Bold()
                .Opacity(phase == 0 ? 1.0 : phase == 1 ? 0.3 : 1.0)
        ).Padding(24);
    }
}
// </snippet:choreography>

// <snippet:transactional-animate>
// ListView<T> keys rows by T.Key, so the model implements IReactorKeyed.
// That is what lets the reconciler tell an insert from a replace — and
// therefore what makes the transactional animation meaningful.
record Todo(string Id, string Title) : IReactorKeyed
{
    public string Key => Id;
}

class TransactionalAnimateDemo : Component
{
    public override Element Render()
    {
        var initialItems = UseMemo<IReadOnlyList<Todo>>(() =>
            [new Todo("seed-1", "First"), new Todo("seed-2", "Second")]);
        var (items, setItems) = UseState(initialItems);

        return VStack(12,
            SubHeading("Animations.Animate — structural changes"),

            // Wrapping the setter makes the resulting list insert animate
            // with a spring. No per-element modifier needed.
            Button("Add", () =>
                Animations.Animate(AnimationKind.Spring, () =>
                    setItems([.. items, new Todo(Guid.NewGuid().ToString(), "New")])))
                .AutomationName("Add animated todo"),

            ListView<Todo>(items, (t, _) => TextBlock(t.Title).Padding(8))
                .Height(200)
        ).Padding(24);
    }
}
// </snippet:transactional-animate>

class AnimateNestingDemo : Component
{
    public override Element Render()
    {
        var initialItems = UseMemo<IReadOnlyList<Todo>>(() =>
            [new Todo("nest-1", "Outer item")]);
        var initialOtherItems = UseMemo<IReadOnlyList<Todo>>(() =>
            [new Todo("nest-other-1", "Suppressed item")]);
        var (items, setItems) = UseState(initialItems);
        var (others, setOtherItems) = UseState(initialOtherItems);

        return VStack(12,
            SubHeading("Nested Animate scopes"),
            Button("Add scoped rows", () =>
            {
                var x = new Todo(Guid.NewGuid().ToString(), "Spring insert");
                var y = new Todo(Guid.NewGuid().ToString(), "Instant insert");

                // <snippet:animate-nesting>
                Animations.Animate(AnimationKind.Spring, () =>
                {
                    // Insert: animates with Spring.
                    setItems([.. items, x]);

                    Animations.Animate(AnimationKind.None, () =>
                    {
                        // Insert inside None: no animation, even though we're still inside
                        // an outer Spring transaction. Useful when a child component needs
                        // to opt out of the caller's implicit animation intent.
                        setOtherItems([.. others, y]);
                    });
                });
                // </snippet:animate-nesting>
            }).AutomationName("Add nested animation rows"),
            HStack(12,
                ListView<Todo>(items, (t, _) => TextBlock(t.Title).Padding(8)).Height(120),
                ListView<Todo>(others, (t, _) => TextBlock(t.Title).Padding(8)).Height(120)
            )
        ).Padding(24);
    }
}

class ReducedMotionAnimateDemo : Component
{
    public override Element Render()
    {
        var initialItems = UseMemo<IReadOnlyList<Todo>>(() =>
            [new Todo("reduced-1", "First")]);
        var (items, setItems) = UseState(initialItems);

        // <snippet:animate-reduced-motion>
        var reduceMotion = UseReducedMotion();
        Action<Todo> addItem = x =>
        {
            Action commit = () => setItems([.. items, x]);
            if (reduceMotion) commit();
            else Animations.Animate(AnimationKind.Spring, commit);
        };
        // </snippet:animate-reduced-motion>

        return VStack(12,
            SubHeading("Reduced motion"),
            Button("Add respecting reduced motion",
                () => addItem(new Todo(Guid.NewGuid().ToString(), "New")))
                .AutomationName("Add reduced motion aware row"),
            ListView<Todo>(items, (t, _) => TextBlock(t.Title).Padding(8)).Height(160)
        ).Padding(24);
    }
}

// <snippet:animated-value>
class AnimatedValueDemo : Component
{
    public override Element Render()
    {
        var (width, setWidth) = UseState(200.0);

        // Width is a layout property, so the compositor cannot animate it.
        // UseAnimatedValue eases the real value once per frame instead.
        var shownWidth = UseAnimatedValue(width);

        return VStack(12,
            SubHeading("Animated value"),
            Slider(width, 100, 500, setWidth)
                .Width(300)
                .AutomationName("Target width"),
            Border(TextBlock($"{shownWidth:F0} px"))
                .Width(shownWidth)
                .Padding(8)
                .Background(Theme.CardBackground)
                .CornerRadius(4),
            TextBlock("Content below the card follows it every frame.")
        ).Padding(24);
    }
}
// </snippet:animated-value>

class ConditionalSubtreeTransitionDemo : Component
{
    // <snippet:conditional-subtree-transition>
    public override Element Render()
    {
        var (show, setShow) = UseState(false);
        return VStack(
            Button(show ? "Hide" : "Show", () => setShow(!show))
                .AutomationName(show ? "Hide conditional transition" : "Show conditional transition"),
            show
                ? Card(TextBlock("Hello")).Transition(Transition.Fade + Transition.Slide(Edge.Top))
                : null
        );
    }
    // </snippet:conditional-subtree-transition>
}

// Main app
class AnimationApp : Component
{
    public override Element Render()
    {
        return ScrollView(
            VStack(24,
                Heading("Animation"),
                Component<OpacityDemo>(),
                Component<ScaleDemo>(),
                Component<TranslationDemo>(),
                Component<BackgroundDemo>(),
                Component<CombinedDemo>(),
                Component<LayoutAnimationDemo>(),
                Component<ConnectedAnimationDemo>(),
                Component<WithAnimationDemo>(),
                Component<AnimateDemo>(),
                Component<InteractionStatesDemo>(),
                Component<TransitionDemo>(),
                Component<StaggerDemo>(),
                Component<KeyframeDemo>(),
                Component<ChoreographyDemo>(),
                Component<TransactionalAnimateDemo>(),
                Component<AnimateNestingDemo>(),
                Component<ReducedMotionAnimateDemo>(),
                Component<AnimatedValueDemo>(),
                Component<ConditionalSubtreeTransitionDemo>()
            ).Padding(24)
        );
    }
}
