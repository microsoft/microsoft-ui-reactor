using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Exercises the generated <c>[WrapElementSlot]</c> bridge end-to-end against a live
/// WinUI <see cref="TabView"/> — the framework control whose <c>TabStripHeader</c> slot
/// is declared with the attribute. Covers the three transitions the generated
/// <c>ImperativeBridged</c> entry must handle:
/// <list type="number">
///   <item>mount — the slot element materializes onto the control property,</item>
///   <item>update — a content change reconciles in place (same control reused),</item>
///   <item>removal — setting the slot to <c>null</c> clears the control property.</item>
/// </list>
/// </summary>
internal static class WrapElementSlotFixtures
{
    internal class TabStripHeaderMountUpdateRemove(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                Element? header = phase switch
                {
                    0 => TextBlock("slot-v1"),
                    1 => TextBlock("slot-v2"),
                    _ => null,
                };
                var tab = TabView(new TabViewItemData("Tab1", TextBlock("body")))
                    with { TabStripHeader = header };
                return VStack(Button("AdvanceSlot", () => set(phase + 1)), tab);
            });

            await Harness.Render();

            var tabView = H.FindControl<TabView>(_ => true);
            H.Check("WrapElementSlot_TabViewMounted", tabView is not null);
            // The check above already reports the miss; throwing would truncate the TAP
            // stream and hide every later check (issue #998).
            if (tabView is null)
                return;

            // Phase 0 — mount: the slot element is on the control property.
            var header0 = tabView.TabStripHeader as TextBlock;
            H.Check("WrapElementSlot_HeaderMounted", header0 is not null && header0.Text == "slot-v1");

            // Phase 1 — update: content changes; the SAME TextBlock is reused (state-preserving
            // reconcile, not remount).
            H.ClickButton("AdvanceSlot");
            await Harness.Render();
            var header1 = tabView.TabStripHeader as TextBlock;
            H.Check("WrapElementSlot_HeaderUpdatedInPlace",
                header1 is not null && header1.Text == "slot-v2" && ReferenceEquals(header0, header1));

            // Phase 2 — removal: the slot goes null; the control property is cleared.
            H.ClickButton("AdvanceSlot");
            await Harness.Render();
            H.Check("WrapElementSlot_HeaderRemoved", tabView.TabStripHeader is null);
        }
    }

    /// <summary>
    /// A slot owns only the child it mounted. A value written to the control property by
    /// someone else stays when the slot element is removed.
    /// </summary>
    internal class TabStripHeaderLeavesForeignValue(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                var tab = TabView(new TabViewItemData("Tab1", TextBlock("body")))
                    with { TabStripHeader = phase == 0 ? TextBlock("owned") : null };
                return VStack(Button("AdvanceForeign", () => set(phase + 1)), tab);
            });

            await Harness.Render();

            var tabView = H.FindControl<TabView>(_ => true);
            H.Check("WrapElementSlot_Foreign_TabViewMounted", tabView is not null);
            if (tabView is null)
                return;

            var foreign = new TextBlock { Text = "foreign" };
            tabView.TabStripHeader = foreign;

            H.ClickButton("AdvanceForeign");
            await Harness.Render();
            H.Check("WrapElementSlot_Foreign_ValueKept", ReferenceEquals(tabView.TabStripHeader, foreign));
        }
    }

    /// <summary>
    /// TabStripHeader is a dependency property, so removing the slot element and unmounting
    /// the control both release it with ClearValue and a style value shows again.
    /// </summary>
    internal class TabStripHeaderRestoresStyleValue(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, set) = ctx.UseState(0);
                Element? header = phase switch
                {
                    0 => TextBlock("owned-1"),
                    2 => TextBlock("owned-2"),
                    _ => null,
                };
                Element body = phase < 3
                    ? TabView(new TabViewItemData("Tab1", TextBlock("body"))) with { TabStripHeader = header }
                    : TextBlock("gone");
                return VStack(Button("AdvanceStyled", () => set(phase + 1)), body);
            });

            await Harness.Render();

            var tabView = H.FindControl<TabView>(_ => true);
            H.Check("WrapElementSlot_Style_TabViewMounted", tabView is not null);
            if (tabView is null)
                return;

            const string styled = "styled-header";
            tabView.Style = new Microsoft.UI.Xaml.Style(typeof(Microsoft.UI.Xaml.Controls.TabView))
            {
                Setters = { new Microsoft.UI.Xaml.Setter(Microsoft.UI.Xaml.Controls.TabView.TabStripHeaderProperty, styled) },
            };
            H.Check("WrapElementSlot_Style_LocalWins", tabView.TabStripHeader is TextBlock { Text: "owned-1" });

            // Phase 1: slot removed, so the style value comes back.
            H.ClickButton("AdvanceStyled");
            await Harness.Render();
            H.Check("WrapElementSlot_Style_RestoredAfterRemoval", tabView.TabStripHeader as string == styled);

            // Phase 2: a new slot element mounts over the style value.
            H.ClickButton("AdvanceStyled");
            await Harness.Render();
            H.Check("WrapElementSlot_Style_Remounted", tabView.TabStripHeader is TextBlock { Text: "owned-2" });

            // Phase 3: the TabView unmounts, releasing its owned child and the local value.
            H.ClickButton("AdvanceStyled");
            await Harness.Render();
            H.Check("WrapElementSlot_Style_RestoredAfterUnmount", tabView.TabStripHeader as string == styled);
        }
    }
}
