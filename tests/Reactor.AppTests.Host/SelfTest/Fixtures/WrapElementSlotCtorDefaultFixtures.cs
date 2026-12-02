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

/// <summary>
/// A dependency-property-backed <c>[WrapElementSlot]</c> gives back the local value the
/// property held before the slot first wrote it (issue #1796).
/// </summary>
internal static class WrapElementSlotCtorDefaultFixtures
{
    private static CtorDefaultBadgeElement Badge(Element? content) =>
        CtorDefaultBadgeElement.CtorDefaultBadgeControl(badgeContent: content);

    /// <summary>Removing the slot element and unmounting both restore the constructor default.</summary>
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
                    2 => TextBlock("owned-2"),
                    _ => null,
                };
                Element body = phase < 3 ? Badge(content) : TextBlock("gone");
                return VStack(Button("AdvanceCtorDefault", () => set(phase + 1)), body);
            });

            await Harness.Render();

            var control = H.FindControl<CtorDefaultBadgeControl>(_ => true);
            H.Check("SlotCtorDefault_Mounted", control is not null);
            if (control is null)
                return;
            var ctorDefault = control.DefaultBadge;
            H.Check("SlotCtorDefault_SlotWins", control.Badge is TextBlock { Text: "owned-1" });

            // Phase 1: slot element removed, so the constructor's local value comes back.
            H.ClickButton("AdvanceCtorDefault");
            await Harness.Render();
            H.Check("SlotCtorDefault_RestoredAfterRemoval", ReferenceEquals(control.Badge, ctorDefault));

            // Phase 2: a new slot element mounts over it again.
            H.ClickButton("AdvanceCtorDefault");
            await Harness.Render();
            H.Check("SlotCtorDefault_Remounted", control.Badge is TextBlock { Text: "owned-2" });

            // Phase 3: the control unmounts while the slot still holds the property.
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
}
