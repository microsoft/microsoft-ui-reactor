using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Wrappers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// A control whose constructor sets a local default on a dependency property, as some
/// Toolkit versions do for <c>SettingsCard.ActionIcon</c>.
/// </summary>
public sealed partial class CtorDefaultBadgeControl : FrameworkElement
{
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.Register(
        nameof(Badge), typeof(object), typeof(CtorDefaultBadgeControl), new PropertyMetadata(null));

    public CtorDefaultBadgeControl()
    {
        DefaultBadge = new TextBlock { Text = "ctor-default" };
        Badge = DefaultBadge;
    }

    public object? Badge
    {
        get => GetValue(BadgeProperty);
        set => SetValue(BadgeProperty, value);
    }

    /// <summary>The local value the constructor wrote.</summary>
    public TextBlock DefaultBadge { get; }
}

[GenerateReactorWrapper(typeof(CtorDefaultBadgeControl), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("BadgeContent", ControlProperty = "Badge")]
public partial record CtorDefaultBadgeElement;

/// <summary>A text-or-element slot over the same dependency property.</summary>
[GenerateReactorWrapper(typeof(CtorDefaultBadgeControl), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("BadgeContent", ControlProperty = "Badge", TextProperty = "BadgeText")]
public partial record CtorDefaultTextBadgeElement;

/// <summary>
/// A control whose constructor writes a local null over a non-null metadata default, so
/// clearing the property is observable.
/// </summary>
public sealed partial class CtorNullBadgeControl : FrameworkElement
{
    public const string MetadataDefault = "metadata-default";

    public static readonly DependencyProperty BadgeProperty = DependencyProperty.Register(
        nameof(Badge), typeof(object), typeof(CtorNullBadgeControl), new PropertyMetadata(MetadataDefault));

    public CtorNullBadgeControl() => Badge = null;

    public object? Badge
    {
        get => GetValue(BadgeProperty);
        set => SetValue(BadgeProperty, value);
    }
}

[GenerateReactorWrapper(typeof(CtorNullBadgeControl), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("BadgeContent", ControlProperty = "Badge")]
public partial record CtorNullBadgeElement;
/// <summary>
/// A templated control that presents its constructor default through a
/// <see cref="ContentPresenter"/>, as Toolkit <c>SettingsCard</c> presents <c>ActionIcon</c>.
/// </summary>
public sealed partial class CtorDefaultPresentedControl : Control
{
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.Register(
        nameof(Badge), typeof(object), typeof(CtorDefaultPresentedControl), new PropertyMetadata(null, OnBadgeChanged));

    private const string TemplateXaml =
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' "
        + "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Control'>"
        + "<ContentPresenter x:Name='BadgePresenter'/></ControlTemplate>";

    private ContentPresenter? _presenter;

    public CtorDefaultPresentedControl()
    {
        Template = (ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(TemplateXaml);
        DefaultBadge = new TextBlock { Text = "presented-default" };
        Badge = DefaultBadge;
    }

    public object? Badge
    {
        get => GetValue(BadgeProperty);
        set => SetValue(BadgeProperty, value);
    }

    /// <summary>The local value the constructor wrote.</summary>
    public TextBlock DefaultBadge { get; }

    /// <summary>The template's presenter, once the template is applied.</summary>
    public ContentPresenter? Presenter => _presenter;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _presenter = GetTemplateChild("BadgePresenter") as ContentPresenter;
        if (_presenter is not null)
            _presenter.Content = Badge;
    }

    private static void OnBadgeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (((CtorDefaultPresentedControl)d)._presenter is { } presenter)
            presenter.Content = e.NewValue;
    }
}

[GenerateReactorWrapper(typeof(CtorDefaultPresentedControl), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("BadgeContent", ControlProperty = "Badge")]
public partial record CtorDefaultPresentedElement;

/// <summary>
/// A dependency-property-backed <c>[WrapElementSlot]</c> gives back the local value the
/// property held before the slot first wrote it (issue #1796).
/// </summary>
internal static class WrapElementSlotCtorDefaultFixtures
{
    private static CtorDefaultBadgeElement Badge(Element? content) =>
        CtorDefaultBadgeElement.CtorDefaultBadgeControl(badgeContent: content);

    /// <summary>
    /// Removing the slot element and unmounting both restore the constructor default. A child
    /// the slot replaces while it holds the property is not snapshotted.
    /// </summary>
    internal class RestoresConstructorDefault(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                Element? content = phase switch
                {
                    0 => TextBlock("owned-1"),
                    1 => Button("owned-b", () => { }),
                    3 => TextBlock("owned-2"),
                    _ => null,
                };
                Element body = phase < 4 ? Badge(content) : TextBlock("gone");
                return VStack(Button("AdvanceCtorDefault", () => set(phase + 1)), body);
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorDefault_Mounted", control is not null);
            if (control is null)
                return;
            var ctorDefault = control.DefaultBadge;
            H.Check("SlotCtorDefault_SlotWins", control.Badge is TextBlock { Text: "owned-1" });

            // Phase 1: the slot's child is replaced by one of another type while it holds the
            // property; that second write must not snapshot the slot's own first child.
            H.ClickButton("AdvanceCtorDefault");
            await Harness.Render();
            H.Check("SlotCtorDefault_ChildReplaced", control.Badge is Microsoft.UI.Xaml.Controls.Button);

            // Phase 2: slot element removed, so the constructor's local value comes back.
            H.ClickButton("AdvanceCtorDefault");
            await Harness.Render();
            H.Check("SlotCtorDefault_RestoredAfterRemoval", ReferenceEquals(control.Badge, ctorDefault));

            // Phase 3: a new slot element mounts over it again.
            H.ClickButton("AdvanceCtorDefault");
            await Harness.Render();
            H.Check("SlotCtorDefault_Remounted", control.Badge is TextBlock { Text: "owned-2" });

            // Phase 4: the control unmounts while the slot still holds the property.
            H.ClickButton("AdvanceCtorDefault");
            await Harness.Render();
            H.Check("SlotCtorDefault_RestoredAfterUnmount", ReferenceEquals(control.Badge, ctorDefault));
        }
    }

    /// <summary>
    /// A value written by someone else while the slot holds the property is left alone, and
    /// the next time the slot takes the property it remembers that value instead.
    /// </summary>
    internal class LeavesForeignValue(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                Element? content = phase is 0 or 2 ? TextBlock("owned") : null;
                return VStack(Button("AdvanceCtorForeign", () => set(phase + 1)), Badge(content));
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorForeign_Mounted", control is not null);
            if (control is null)
                return;

            var foreign = new TextBlock { Text = "foreign" };
            control.Badge = foreign;

            // Phase 1: the slot's value is gone, so its release leaves the foreign value.
            H.ClickButton("AdvanceCtorForeign");
            await Harness.Render();
            H.Check("SlotCtorForeign_ValueKept", ReferenceEquals(control.Badge, foreign));

            // Phase 2: the slot takes the property again, over the foreign value.
            H.ClickButton("AdvanceCtorForeign");
            await Harness.Render();
            H.Check("SlotCtorForeign_Retaken", control.Badge is TextBlock { Text: "owned" });

            // Phase 3: released again, it gives back the foreign value it found, not the
            // constructor default from its first take.
            H.ClickButton("AdvanceCtorForeign");
            await Harness.Render();
            H.Check("SlotCtorForeign_RestoresFoundValue", ReferenceEquals(control.Badge, foreign));
        }
    }

    /// <summary>A local value written by <c>.Set(...)</c> before the slot's first write comes back on release.</summary>
    internal class RestoresSetterValue(Harness h) : SelfTestFixtureBase(h)
    {
        private static readonly TextBlock s_setBadge = new() { Text = "set" };

        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                var badge = phase switch
                {
                    0 => Badge(null).Set(static c => c.Badge = s_setBadge),
                    1 => Badge(TextBlock("owned")),
                    _ => Badge(null),
                };
                return VStack(Button("AdvanceCtorSetter", () => set(phase + 1)), badge);
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorSetter_Mounted", control is not null);
            if (control is null)
                return;
            H.Check("SlotCtorSetter_SetterWrote", ReferenceEquals(control.Badge, s_setBadge));

            H.ClickButton("AdvanceCtorSetter");
            await Harness.Render();
            H.Check("SlotCtorSetter_SlotWins", control.Badge is TextBlock { Text: "owned" });

            H.ClickButton("AdvanceCtorSetter");
            await Harness.Render();
            H.Check("SlotCtorSetter_Restored", ReferenceEquals(control.Badge, s_setBadge));
        }
    }

    /// <summary>
    /// A remembered UIElement that has been given another parent meanwhile is not written
    /// back (it would have two parents); the property is cleared instead.
    /// </summary>
    internal class ClearsWhenDefaultReparented(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                return VStack(
                    Button("AdvanceCtorReparent", () => set(phase + 1)),
                    Badge(phase == 0 ? TextBlock("owned") : null));
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorReparent_Mounted", control is not null);
            if (control is null)
                return;

            var ctorDefault = control.DefaultBadge;
            // Give it a live parent outside the Reactor host, so the visual parent is real.
            var root = H.Window.Content as Panel;
            H.Check("SlotCtorReparent_RootIsPanel", root is not null);
            if (root is null)
                return;
            var elsewhere = new Border { Child = ctorDefault };
            root.Children.Add(elsewhere);
            try
            {
                await Harness.Render();
                H.Check("SlotCtorReparent_Precondition", ReferenceEquals(VisualTreeHelper.GetParent(ctorDefault), elsewhere));

                H.ClickButton("AdvanceCtorReparent");
                await Harness.Render();
                H.Check("SlotCtorReparent_Cleared", control.Badge is null
                    && control.ReadLocalValue(CtorDefaultBadgeControl.BadgeProperty) == DependencyProperty.UnsetValue);
                H.Check("SlotCtorReparent_ParentKept", ReferenceEquals(elsewhere.Child, ctorDefault));
            }
            finally
            {
                root.Children.Remove(elsewhere);
            }
        }
    }

    /// <summary>
    /// When the slot writes its child back over another writer's value (a re-render while it
    /// holds the property), it remembers that value and gives it back on release.
    /// </summary>
    internal class RetakesOverForeignValue(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                return VStack(
                    Button("AdvanceCtorRetake", () => set(phase + 1)),
                    TextBlock($"phase {phase}"),
                    Badge(phase < 2 ? TextBlock("owned") : null));
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorRetake_Mounted", control is not null);
            if (control is null)
                return;

            var foreign = new TextBlock { Text = "foreign" };
            control.Badge = foreign;

            // Phase 1: a re-render; the slot writes its child back over the foreign value.
            H.ClickButton("AdvanceCtorRetake");
            await Harness.Render();
            H.Check("SlotCtorRetake_SlotRewrote", control.Badge is TextBlock { Text: "owned" });

            // Phase 2: released, it gives back the value it wrote over, not the constructor default.
            H.ClickButton("AdvanceCtorRetake");
            await Harness.Render();
            H.Check("SlotCtorRetake_RestoresOverwrittenValue", ReferenceEquals(control.Badge, foreign));
        }
    }

    /// <summary>
    /// <c>Empty()</c> suppresses the default while it is set; removing it, or unmounting, puts
    /// the default back.
    /// </summary>
    internal class EmptySuppressesDefault(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                Element body = phase < 3 ? Badge(phase == 1 ? null : Empty()) : TextBlock("gone");
                return VStack(Button("AdvanceCtorEmpty", () => set(phase + 1)), body);
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorEmpty_Mounted", control is not null);
            if (control is null)
                return;
            var ctorDefault = control.DefaultBadge;
            H.Check("SlotCtorEmpty_Suppressed", control.Badge is null);

            H.ClickButton("AdvanceCtorEmpty");
            await Harness.Render();
            H.Check("SlotCtorEmpty_RestoredAfterRemoval", ReferenceEquals(control.Badge, ctorDefault));

            H.ClickButton("AdvanceCtorEmpty");
            await Harness.Render();
            H.Check("SlotCtorEmpty_SuppressedAgain", control.Badge is null);

            H.ClickButton("AdvanceCtorEmpty");
            await Harness.Render();
            H.Check("SlotCtorEmpty_RestoredAfterUnmount", ReferenceEquals(control.Badge, ctorDefault));
        }
    }

    /// <summary>
    /// After another writer clears the local null an <c>Empty()</c> element wrote, removing the
    /// element leaves the property cleared instead of bringing the default back.
    /// </summary>
    internal class EmptyLeavesExternalClear(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                return VStack(
                    Button("AdvanceCtorEmptyClear", () => set(phase + 1)),
                    Badge(phase == 0 ? Empty() : null));
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorEmptyClear_Mounted", control is not null);
            if (control is null)
                return;

            control.ClearValue(CtorDefaultBadgeControl.BadgeProperty);
            H.Check("SlotCtorEmptyClear_Precondition", control.Badge is null
                && control.ReadLocalValue(CtorDefaultBadgeControl.BadgeProperty) == DependencyProperty.UnsetValue);

            H.ClickButton("AdvanceCtorEmptyClear");
            await Harness.Render();
            H.Check("SlotCtorEmptyClear_NotResurrected",
                control.ReadLocalValue(CtorDefaultBadgeControl.BadgeProperty) == DependencyProperty.UnsetValue);
        }
    }

    /// <summary>A text-or-element slot restores the default after both its text and its element.</summary>
    internal class TextSlotRestoresDefault(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                var badge = phase switch
                {
                    0 => CtorDefaultTextBadgeElement.CtorDefaultBadgeControl(badgeText: "t1"),
                    1 => CtorDefaultTextBadgeElement.CtorDefaultBadgeControl(badgeContent: TextBlock("owned")),
                    2 => CtorDefaultTextBadgeElement.CtorDefaultBadgeControl(badgeText: "t2"),
                    3 => CtorDefaultTextBadgeElement.CtorDefaultBadgeControl(),
                    _ => CtorDefaultTextBadgeElement.CtorDefaultBadgeControl(badgeText: "t3"),
                };
                Element body = phase < 5 ? badge : TextBlock("gone");
                return VStack(Button("AdvanceCtorText", () => set(phase + 1)), body);
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorText_Mounted", control is not null);
            if (control is null)
                return;
            var ctorDefault = control.DefaultBadge;
            H.Check("SlotCtorText_TextWritten", control.Badge as string == "t1");

            H.ClickButton("AdvanceCtorText");
            await Harness.Render();
            H.Check("SlotCtorText_ElementWins", control.Badge is TextBlock { Text: "owned" });

            H.ClickButton("AdvanceCtorText");
            await Harness.Render();
            H.Check("SlotCtorText_TextAgain", control.Badge as string == "t2");

            H.ClickButton("AdvanceCtorText");
            await Harness.Render();
            H.Check("SlotCtorText_RestoredAfterTextRemoved", ReferenceEquals(control.Badge, ctorDefault));

            H.ClickButton("AdvanceCtorText");
            await Harness.Render();
            H.Check("SlotCtorText_TextRetaken", control.Badge as string == "t3");

            H.ClickButton("AdvanceCtorText");
            await Harness.Render();
            H.Check("SlotCtorText_RestoredAfterUnmount", ReferenceEquals(control.Badge, ctorDefault));
        }
    }

    /// <summary>
    /// A default the control's template presented is released by the presenter when the slot
    /// replaces it, so removing the slot element presents the default again.
    /// </summary>
    internal class TemplatedControlRestoresPresentedDefault(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                return VStack(
                    Button("AdvanceCtorPresented", () => set(phase + 1)),
                    CtorDefaultPresentedElement.CtorDefaultPresentedControl(
                        badgeContent: phase == 1 ? TextBlock("owned") : null));
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultPresentedControl>(_ => true);
            H.Check("SlotCtorPresented_Mounted", control is not null);
            if (control is null)
                return;
            var ctorDefault = control.DefaultBadge;
            H.Check("SlotCtorPresented_Precondition", control.Presenter is { } p0
                && ReferenceEquals(VisualTreeHelper.GetParent(ctorDefault), p0));

            H.ClickButton("AdvanceCtorPresented");
            await Harness.Render();
            H.Check("SlotCtorPresented_SlotPresented", control.Badge is TextBlock { Text: "owned" }
                && VisualTreeHelper.GetParent(ctorDefault) is null);

            H.ClickButton("AdvanceCtorPresented");
            await Harness.Render();
            H.Check("SlotCtorPresented_Restored", ReferenceEquals(control.Badge, ctorDefault));
            H.Check("SlotCtorPresented_PresentedAgain", control.Presenter is { } p2
                && ReferenceEquals(VisualTreeHelper.GetParent(ctorDefault), p2));
        }
    }

    /// <summary>
    /// <c>Empty()</c> added over a constructor's local null writes nothing, so the slot never
    /// takes the property; removing it leaves that local null instead of clearing it.
    /// </summary>
    internal class EmptyOverConstructorNullLeavesIt(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                return VStack(
                    Button("AdvanceCtorNull", () => set(phase + 1)),
                    CtorNullBadgeElement.CtorNullBadgeControl(badgeContent: phase == 1 ? Empty() : null));
            });

            await Harness.Render();

            var control = H.FindControl<CtorNullBadgeControl>(_ => true);
            H.Check("SlotCtorNull_Mounted", control is not null);
            if (control is null)
                return;
            H.Check("SlotCtorNull_Precondition", control.Badge is null
                && control.ReadLocalValue(CtorNullBadgeControl.BadgeProperty) is null);

            H.ClickButton("AdvanceCtorNull");
            await Harness.Render();
            H.Check("SlotCtorNull_EmptyShowsNull", control.Badge is null);

            H.ClickButton("AdvanceCtorNull");
            await Harness.Render();
            H.Check("SlotCtorNull_LocalNullKept", control.Badge is null
                && control.ReadLocalValue(CtorNullBadgeControl.BadgeProperty) is null);
        }
    }

    /// <summary>
    /// A text update written over another writer's value remembers that value, so releasing
    /// the text gives it back rather than the constructor default.
    /// </summary>
    internal class TextRetakesOverForeignValue(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                var badge = phase switch
                {
                    0 => CtorDefaultTextBadgeElement.CtorDefaultBadgeControl(badgeText: "a"),
                    1 => CtorDefaultTextBadgeElement.CtorDefaultBadgeControl(badgeText: "b"),
                    _ => CtorDefaultTextBadgeElement.CtorDefaultBadgeControl(),
                };
                return VStack(Button("AdvanceCtorTextRetake", () => set(phase + 1)), badge);
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorTextRetake_Mounted", control is not null);
            if (control is null)
                return;
            H.Check("SlotCtorTextRetake_TextWritten", control.Badge as string == "a");

            var foreign = new TextBlock { Text = "foreign" };
            control.Badge = foreign;

            H.ClickButton("AdvanceCtorTextRetake");
            await Harness.Render();
            H.Check("SlotCtorTextRetake_TextRewritten", control.Badge as string == "b");

            H.ClickButton("AdvanceCtorTextRetake");
            await Harness.Render();
            H.Check("SlotCtorTextRetake_RestoresOverwrittenValue", ReferenceEquals(control.Badge, foreign));
        }
    }

    /// <summary>
    /// A binding the slot wrote over is set again on release, so the property follows its
    /// source afterwards (the snapshot is read through GetBindingExpression, which NativeAOT
    /// projects reliably).
    /// </summary>
    internal class RestoresBinding(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var source = new Border { Tag = "bound-1" };
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                return VStack(
                    Button("AdvanceCtorBinding", () => set(phase + 1)),
                    Badge(phase == 1 ? TextBlock("owned") : null));
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorBinding_Mounted", control is not null);
            if (control is null)
                return;
            control.SetBinding(CtorDefaultBadgeControl.BadgeProperty,
                new Microsoft.UI.Xaml.Data.Binding { Source = source, Path = new PropertyPath("Tag") });
            H.Check("SlotCtorBinding_Bound", control.Badge as string == "bound-1");

            H.ClickButton("AdvanceCtorBinding");
            await Harness.Render();
            H.Check("SlotCtorBinding_SlotWins", control.Badge is TextBlock { Text: "owned" });

            H.ClickButton("AdvanceCtorBinding");
            await Harness.Render();
            H.Check("SlotCtorBinding_Restored", control.Badge as string == "bound-1"
                && control.GetBindingExpression(CtorDefaultBadgeControl.BadgeProperty) is not null);

            source.Tag = "bound-2";
            H.Check("SlotCtorBinding_FollowsSource",
                await Harness.WaitFor(() => control.Badge as string == "bound-2"),
                $"badge={control.Badge}");
        }
    }

    /// <summary>
    /// After another writer replaces the slot's child with a local null, switching the slot to
    /// <c>Empty()</c> writes nothing but forgets the old snapshot, so removing it keeps that null.
    /// </summary>
    internal class EmptyOverForeignNullKeepsIt(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                Element? content = phase switch
                {
                    0 => TextBlock("owned"),
                    1 => Empty(),
                    _ => null,
                };
                return VStack(Button("AdvanceCtorForeignNull", () => set(phase + 1)), Badge(content));
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorForeignNull_Mounted", control is not null);
            if (control is null)
                return;

            control.Badge = null;

            H.ClickButton("AdvanceCtorForeignNull");
            await Harness.Render();
            H.Check("SlotCtorForeignNull_EmptyShowsNull", control.Badge is null);

            H.ClickButton("AdvanceCtorForeignNull");
            await Harness.Render();
            H.Check("SlotCtorForeignNull_Kept", control.Badge is null
                && control.ReadLocalValue(CtorDefaultBadgeControl.BadgeProperty) is null);
        }
    }
}