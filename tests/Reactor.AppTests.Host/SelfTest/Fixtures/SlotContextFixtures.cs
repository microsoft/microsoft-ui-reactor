using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;
using Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.Descriptors;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1965: a control's own child slots (a NavigationView header, a tab's content, a list's items)
/// hold context consumers too, and a provider change must reach them when everything above them skips.
/// </summary>
internal static partial class SlotContextFixtures
{
    private static readonly Context<int> Value = new(0);

    private sealed class Probe
    {
        public int Renders, Mounts, Cleanups, Value = -1;
        public override string ToString() => $"value={Value} renders={Renders} mounts={Mounts} cleanups={Cleanups}";
    }

    private sealed class Consumer : Component<Probe>
    {
        public override Element Render()
        {
            Props.Renders++;
            Props.Value = UseContext(Value);
            var probe = Props;
            UseEffect(() => { probe.Mounts++; return () => probe.Cleanups++; }, Array.Empty<object>());
            return TextBlock($"slot-ctx:{Props.Value}");
        }
    }

    private static Element Consume(Probe probe) => Component<Consumer, Probe>(probe);

    private static NavigationViewElement Nav(Element? content = null) =>
        NavigationView([NavItem("one", tag: "one")], content ?? TextBlock("content"));

    /// <summary>A control outside WinUI whose only child is an element slot, as a wrapper package declares one.</summary>
    internal sealed partial class SlotCard : WinUI.Control
    {
        public object? Side { get; set; }
    }

    private sealed record SlotCardElement(Element? Side) : Element;

    private static readonly ControlDescriptor<SlotCardElement, SlotCard> s_slotCard =
        new ControlDescriptor<SlotCardElement, SlotCard>().ElementSlot(new ElementSlotOptions<SlotCardElement, SlotCard>
        {
            GetChild = static e => e.Side,
            Read = static c => c.Side,
            Write = static (c, v) => c.Side = v,
        });

    /// <summary>A control whose children go in a panel only its template would show.</summary>
    internal sealed partial class InnerPanelCard : WinUI.Control
    {
        public WinUI.StackPanel Inner { get; } = new();
    }

    private sealed record InnerPanelCardElement(Element[] Items) : Element;

    private static readonly ControlDescriptor<InnerPanelCardElement, InnerPanelCard> s_innerPanelCard = new()
    {
        Children = new Panel<InnerPanelCardElement, InnerPanelCard>(static e => e.Items, static c => c.Inner.Children),
    };

    /// <summary>The same, in controls the engine's child walk does enter: it finds nothing in either.</summary>
    internal sealed partial class InnerPanelContentCard : WinUI.ContentControl
    {
        public WinUI.StackPanel Inner { get; } = new();
    }

    internal sealed partial class InnerPanelPanelCard : WinUI.StackPanel
    {
        public WinUI.StackPanel Inner { get; } = new();
    }

    /// <summary>And one where the walk does reach the inner panel, so nothing may be torn down twice.</summary>
    internal sealed partial class ShownInnerPanelCard : WinUI.ContentControl
    {
        public ShownInnerPanelCard() => Content = Inner;

        public WinUI.StackPanel Inner { get; } = new();
    }

    private sealed record InnerPanelContentCardElement(Element[] Items) : Element;
    private sealed record InnerPanelPanelCardElement(Element[] Items) : Element;
    private sealed record ShownInnerPanelCardElement(Element[] Items) : Element;

    /// <summary>A slot that can be read back next to one that can't, which only the engine's walk finds.</summary>
    internal sealed partial class MixedCard : WinUI.ContentControl
    {
        public UIElement? Side { get; set; }
    }

    private sealed record MixedCardElement(Element Side, Element Body) : Element;

    private static readonly ControlDescriptor<MixedCardElement, MixedCard> s_mixedCard = new()
    {
        Children = new NamedSlots<MixedCardElement, MixedCard>(
        [
            new("Side", static e => e.Side, static (c, ui) => c.Side = ui) { GetCurrentChild = static c => c.Side },
            new("Body", static e => e.Body, static (c, ui) => c.Content = ui),
        ]),
    };

    /// <summary>A strategy for one slot, and an imperative child in the <c>Content</c> the engine's child walk visits.</summary>
    internal sealed partial class BridgedCard : WinUI.ContentControl
    {
        public UIElement? Side { get; set; }
    }

    private sealed record BridgedCardElement(Element Side, Element Body) : Element;

    private static readonly ControlDescriptor<BridgedCardElement, BridgedCard> s_bridgedCard = new ControlDescriptor<BridgedCardElement, BridgedCard>
    {
        Children = new SingleContent<BridgedCardElement, BridgedCard>(static e => e.Side, static (c, ui) => c.Side = ui)
        {
            GetCurrentChild = static c => c.Side,
        },
    }.ImperativeBridged(
        static (ctx, c, e) => c.Content = ctx.MountChild(e.Body),
        static (ctx, c, o, n) =>
        {
            var next = ctx.ReconcileChild(o.Body, n.Body, c.Content as UIElement);
            if (!ReferenceEquals(c.Content, next)) c.Content = next;
        },
        static (ctx, c) =>
        {
            if (c.Content is UIElement body) ctx.Reconciler.UnmountChild(body);
            c.Content = null;
        });

    /// <summary>A strategy that can't read its child back, which <c>GetCurrentChild</c> being optional allows.</summary>
    internal sealed partial class WriteOnlyCard : WinUI.ContentControl;

    private sealed record WriteOnlyCardElement(Element Body) : Element;

    /// <summary>A third-party SplitView: the child walk enters it, but only WinUI's own type is known to be covered.</summary>
    internal sealed partial class SplitCard : WinUI.SplitView;

    private sealed record SplitCardElement(Element Body) : Element;

    private static readonly ControlDescriptor<WriteOnlyCardElement, WriteOnlyCard> s_writeOnlyCard = new()
    {
        Children = new SingleContent<WriteOnlyCardElement, WriteOnlyCard>(static e => e.Body, static (c, ui) => c.Content = ui),
    };

    private const string PreMounted = "FlipView_PreMounted";

    private static readonly (string Kind, Func<Element, Element> Host)[] s_slots =
    [
        ("NavigationView_Content", static c => Nav(c)),
        ("NavigationView_Header", static c => Nav() with { Header = c }),
        ("NavigationView_PaneHeader", static c => Nav().PaneHeader(c)),
        ("NavigationView_PaneFooter", static c => Nav().PaneFooter(c)),
        ("NavigationView_PaneCustomContent", static c => Nav().PaneCustomContent(c)),
        ("NavigationView_ContentOverlay", static c => Nav().ContentOverlay(c)),
        // The slot takes an AutoSuggestBox only, but what is attached to that box can read a context.
        ("NavigationView_AutoSuggestBox", static c => Nav() with { AutoSuggestBox = AutoSuggestBox("").WithToolTip(c) }),
        ("TitleBar_LeftHeader", static c => TitleBar("title").LeftHeader(c)),
        ("TitleBar_Content", static c => TitleBar("title") with { Content = c }),
        ("TitleBar_RightHeader", static c => TitleBar("title").RightHeader(c)),
        ("SemanticZoom_In", static c => SemanticZoom(TypedList(c), ListView(TextBlock("out")))),
        ("SemanticZoom_Out", static c => SemanticZoom(ListView(TextBlock("in")), TypedList(c))
            .Set(static z => z.IsZoomedInViewActive = false)),
        ("RichTextBlock_InlineUI", static c => RichTextBlock([Paragraph(Run("text"), InlineUI(c))])),
        ("RichTextBlock_KeyedInlineUI", static c => RichTextBlock([Paragraph(Run("text"), InlineUI(c))]) with { Key = "block" }),
        ("ScrollView", static c => ScrollView(c)),
        ("Expander_Header", static c => Expander("header", TextBlock("body")) with { HeaderContent = c }),
        ("Expander_CollapsedContent", static c => Expander("header", c)),
        ("TeachingTip_Content", static c => TeachingTip("tip") with { Content = c }),
        ("TeachingTip_HeroContent", static c => TeachingTip("tip") with { HeroContent = c }),
        ("InfoBar_Content", static c => InfoBar("title", "message") with { Content = c }),
        ("TabView_Tab", static c => TabView(Tab("tab", c))),
        ("TabView_UnselectedTab", static c => TabView(Tab("one", TextBlock("one")), Tab("two", c))),
        ("TabView_StripHeader", static c => TabView(Tab("tab", TextBlock("body"))) with { TabStripHeader = c }),
        ("TabView_StripFooter", static c => TabView(Tab("tab", TextBlock("body"))) with { TabStripFooter = c }),
        ("Pivot_Item", static c => Pivot(PivotItem("pivot", c))),
        ("FlipView_Item", static c => FlipView(c)),
        ("FlipView_UnselectedItem", static c => FlipView(TextBlock("one"), TextBlock("two"), c)),
        ("FlipView_Typed", static c => FlipView(new[] { "a" }, static s => s, (_, _) => c)),
        (PreMounted, static c => FlipView(new[] { "a" }, static s => s, (_, _) => c)),
        ("ListView_Item", static c => ListView(TextBlock("first"), c)),
        ("GridView_Item", static c => GridView(TextBlock("first"), c)),
        ("ComboBox_Item", static c => ComboBox([], 0) with { ItemElements = [c] }),
        ("ParallaxView", static c => ParallaxView(c)),
        ("ItemContainer", static c => ItemContainer(c)),
        ("Semantics", static c => c.Semantics(role: "slider")),
        ("RefreshContainer", static c => RefreshContainer(c)),
        ("SwipeControl", static c => SwipeControl(c)),
        ("ThirdPartyElementSlot", static c => new SlotCardElement(c)),
        ("ThirdPartyInnerPanel", static c => new InnerPanelCardElement([TextBlock("first"), c])),
        ("ThirdPartyInnerPanelInContentControl", static c => new InnerPanelContentCardElement([TextBlock("first"), c])),
        ("ThirdPartyInnerPanelInPanel", static c => new InnerPanelPanelCardElement([TextBlock("first"), c])),
        ("ThirdPartyInnerPanelShown", static c => new ShownInnerPanelCardElement([TextBlock("first"), c])),
        ("ThirdPartySlotBesideWriteOnly", static c => new MixedCardElement(c, TextBlock("body"))),
        // The setter wins the property, but the slot keeps its child mounted and updated.
        ("Button_ContentBehindSetter", static c => Button(c).Set(static b => b.Content = "override")),
        ("Button_ContentBehindOnMount", static c => Button(c).OnMount(static b => ((WinUI.Button)b).Content = "override")),
        ("ThirdPartySlot", static c => new BridgedCardElement(c, TextBlock("body"))),
        ("ThirdPartyImperativeContent", static c => new BridgedCardElement(TextBlock("side"), c)),
        ("SlotInSlot", static c => Nav() with { Header = InfoBar("title", "message") with { Content = ScrollView(c) } }),
    ];

    // A ListView or GridView tears a row down when its container is recycled, not with the list.
    private static bool HoldsListRow(string kind) => kind is "ListView_Item" or "GridView_Item" or "SemanticZoom_In" or "SemanticZoom_Out";

    private static Element TypedList(Element row) => ListView(new[] { "row" }, static s => s, (_, _) => row);

    private static ReactorHost CreateHost(Harness h, string kind)
    {
        var host = h.CreateHost();
        var reconciler = host.Reconciler;
        reconciler.RegisterHandler(new DescriptorHandler<SlotCardElement, SlotCard>(s_slotCard));
        reconciler.RegisterHandler(new DescriptorHandler<InnerPanelCardElement, InnerPanelCard>(s_innerPanelCard));
        reconciler.RegisterHandler(new DescriptorHandler<InnerPanelContentCardElement, InnerPanelContentCard>(new()
        {
            Children = new Panel<InnerPanelContentCardElement, InnerPanelContentCard>(static e => e.Items, static c => c.Inner.Children),
        }));
        reconciler.RegisterHandler(new DescriptorHandler<InnerPanelPanelCardElement, InnerPanelPanelCard>(new()
        {
            Children = new Panel<InnerPanelPanelCardElement, InnerPanelPanelCard>(static e => e.Items, static c => c.Inner.Children),
        }));
        reconciler.RegisterHandler(new DescriptorHandler<ShownInnerPanelCardElement, ShownInnerPanelCard>(new()
        {
            Children = new Panel<ShownInnerPanelCardElement, ShownInnerPanelCard>(static e => e.Items, static c => c.Inner.Children),
        }));
        reconciler.RegisterHandler(new DescriptorHandler<MixedCardElement, MixedCard>(s_mixedCard));
        reconciler.RegisterHandler(new DescriptorHandler<BridgedCardElement, BridgedCard>(s_bridgedCard));
        reconciler.RegisterHandler(new DescriptorHandler<WriteOnlyCardElement, WriteOnlyCard>(s_writeOnlyCard));
        // The typed FlipView's descriptor, which the built-in registration doesn't use.
        if (kind == PreMounted)
            reconciler.RegisterHandlerForDerivedTypes<TemplatedFlipViewElementBase, WinUI.FlipView>(
                new DescriptorHandler<TemplatedFlipViewElementBase, WinUI.FlipView>(TemplatedFlipViewDescriptor.Descriptor));
        return host;
    }

    private static async Task CheckEverySlot(Harness h, string prefix, Func<RenderContext, Func<Element>, Element> skip)
    {
        foreach (var (kind, slot) in s_slots)
        {
            string name = $"SlotCtx_{prefix}_{kind}";
            var probe = new Probe();
            Action<int>? setValue = null;
            var host = CreateHost(h, kind);
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                setValue = setN;
                return Border(skip(ctx, () => VStack(slot(Consume(probe)).Height(200)))).Provide(Value, n);
            });
            await Harness.Render();
            h.Check($"{name}_Mount", probe is { Value: 0, Renders: 1, Mounts: 1 }, probe.ToString());

            for (int n = 1; n <= 2; n++)
            {
                setValue!(n);
                await host.WaitForIdleAsync();
                h.Check($"{name}_Bump{n}", probe.Value == n && probe.Renders == n + 1, probe.ToString());
            }
            h.Check($"{name}_UpdatedInPlace", probe is { Mounts: 1, Cleanups: 0 }, probe.ToString());

            host.Mount(static _ => TextBlock("gone"));
            await host.WaitForIdleAsync();
            h.Check($"{name}_Released", (HoldsListRow(kind) || probe.Cleanups == 1) && host.Reconciler.OverlayAnchorCount == 0,
                $"anchors={host.Reconciler.OverlayAnchorCount} {probe}");
        }
    }

    /// <summary>A component between the provider and the control skips its render.</summary>
    internal sealed class BelowSkippedComponent(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => CheckEverySlot(H, "Component", static (_, tree) => Memo(_ => tree()));
    }

    /// <summary>The control's element is the same instance every render.</summary>
    internal sealed class BelowReusedElement(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => CheckEverySlot(H, "Element", static (ctx, tree) => ctx.UseMemo(tree, Array.Empty<object>()));
    }

    /// <summary>A <c>Memo(key, …)</c> with an unchanged key sits above the control.</summary>
    internal sealed class BelowKeyedMemo(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => CheckEverySlot(H, "KeyedMemo", static (_, tree) => Memo("stable", tree));
    }

    /// <summary>
    /// A ListView or GridView of elements keeps its realized containers and its selection when a context
    /// change reaches its items, and an item that reads no changed context isn't rendered again.
    /// </summary>
    internal sealed class ListItemsUpdateInPlace(Harness h) : SelfTestFixtureBase(h)
    {
        private static readonly Context<int> Other = new(0);

        private sealed class OtherConsumer : Component<Probe>
        {
            public override Element Render()
            {
                Props.Renders++;
                Props.Value = UseContext(Other);
                return TextBlock("other");
            }
        }

        public override async Task RunAsync()
        {
            foreach (bool grid in new[] { false, true })
            {
                string name = grid ? "SlotCtx_GridItems" : "SlotCtx_ListItems";
                Probe consumer = new(), other = new();
                Action<int>? setValue = null;
                int selectionChanges = 0;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (n, setN) = ctx.UseState(0);
                    setValue = setN;
                    var list = ctx.UseMemo(() =>
                    {
                        Element[] items = [Consume(consumer), Component<OtherConsumer, Probe>(other)];
                        return grid
                            ? (Element)(GridView(items) with { OnSelectedIndexChanged = _ => selectionChanges++ })
                            : ListView(items) with { OnSelectedIndexChanged = _ => selectionChanges++ };
                    }, Array.Empty<object>());
                    return Border(list).Provide(Value, n);
                });
                await Harness.Render();
                var control = H.FindControl<WinUI.ListViewBase>(static _ => true)!;
                control.SelectedIndex = 1;
                await Harness.Render();
                var containers = Enumerable.Range(0, 2).Select(control.ContainerFromIndex).ToArray();
                H.Check($"{name}_Mount", consumer is { Value: 0, Mounts: 1 } && other.Renders == 1 && selectionChanges == 1
                    && containers.All(static c => c is not null), $"consumer: {consumer}; other: {other}; selections={selectionChanges}");

                setValue!(1);
                await host.WaitForIdleAsync();
                await Harness.Render();
                H.Check($"{name}_ConsumerUpdated", consumer is { Value: 1, Renders: 2, Mounts: 1, Cleanups: 0 }
                    && H.FindText("slot-ctx:1") is not null, consumer.ToString());
                H.Check($"{name}_OtherItemSkipped", other.Renders == 1, other.ToString());
                H.Check($"{name}_KeepsContainersAndSelection", control.SelectedIndex == 1 && selectionChanges == 1
                    && ReferenceEquals(control.ContainerFromIndex(0), containers[0])
                    && ReferenceEquals(control.ContainerFromIndex(1), containers[1]),
                    $"selected={control.SelectedIndex} selections={selectionChanges}");
            }
        }
    }

    /// <summary>
    /// Removing the control from a panel that stays unmounts the slot's component once, and the
    /// reconciler forgets the control and any slot control nested in it.
    /// </summary>
    internal sealed class RemovedFromPanel(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, slot) in s_slots.Where(static s => !HoldsListRow(s.Kind))
                .Append(("ThirdPartyWriteOnlySlot", static c => new WriteOnlyCardElement(c)))
                .Append(("ThirdPartyWriteOnlySlotKeyed", static c => new WriteOnlyCardElement(c) { Key = "card" }))
                .Append(("ThirdPartyWriteOnlyBesideSlot", static c => new MixedCardElement(TextBlock("side"), c))))
            {
                var probe = new Probe();
                Action<bool>? setShown = null;
                var host = CreateHost(H, kind);
                host.Mount(ctx =>
                {
                    var (shown, setS) = ctx.UseState(true);
                    setShown = setS;
                    return VStack(TextBlock("stays"), shown ? slot(Consume(probe)).Height(200) : null);
                });
                await Harness.Render();
                setShown!(false);
                await host.WaitForIdleAsync();
                H.Check($"SlotCtx_Removed_{kind}", probe is { Mounts: 1, Cleanups: 1 } && host.Reconciler.OverlayAnchorCount == 0,
                    $"{probe} anchors={host.Reconciler.OverlayAnchorCount}");
            }
        }
    }

    /// <summary>A slot that is empty at mount and filled by a later update is found from then on.</summary>
    internal sealed class SlotFilledLater(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            (string Kind, Func<Element?, Element> Host)[] slots =
            [
                ("InfoBar", static c => InfoBar("title", "message") with { Content = c }),
                ("TitleBar", static c => TitleBar("title") with { Content = c }),
                ("ExpanderHeader", static c => Expander("header", TextBlock("body")) with { HeaderContent = c }),
                ("TabStripHeader", static c => TabView(Tab("tab", TextBlock("body"))) with { TabStripHeader = c }),
                ("RichTextBlock", static c => c is null ? RichTextBlock([Paragraph(Run("text"))]) : RichTextBlock([Paragraph(InlineUI(c))])),
                ("ThirdPartyElementSlot", static c => new SlotCardElement(c)),
            ];
            foreach (var (kind, slot) in slots)
            {
                var probe = new Probe();
                Action<int>? setValue = null;
                Action<bool>? setFilled = null;
                var host = CreateHost(H, kind);
                host.Mount(ctx =>
                {
                    var (n, setN) = ctx.UseState(0);
                    var (filled, setF) = ctx.UseState(false);
                    setValue = setN;
                    setFilled = setF;
                    return Border(ctx.UseMemo(() => slot(filled ? Consume(probe) : null), filled)).Provide(Value, n);
                });
                await Harness.Render();
                setFilled!(true);
                await host.WaitForIdleAsync();
                setValue!(1);
                await host.WaitForIdleAsync();
                H.Check($"SlotCtx_FilledLater_{kind}", probe is { Value: 1, Renders: 2, Mounts: 1, Cleanups: 0 }, probe.ToString());
                host.Mount(static _ => TextBlock("gone"));
                await host.WaitForIdleAsync();
                H.Check($"SlotCtx_FilledLater_{kind}_Released", probe.Cleanups == 1, probe.ToString());
            }
        }
    }

    /// <summary>A provider none of the slot content reads leaves the controls above it alone.</summary>
    internal sealed class UnrelatedProviderKeepsSkip(Harness h) : SelfTestFixtureBase(h)
    {
        private static readonly Context<int> Unrelated = new(0);

        public override async Task RunAsync()
        {
            Probe probe = new();
            int updates = 0;
            Action<int>? setValue = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                setValue = setN;
                var tree = ctx.UseMemo(() => VStack(
                    (Nav() with { Header = Consume(probe) }).Set(_ => updates++),
                    (TabView(Tab("tab", Consume(probe))) with { TabStripHeader = TextBlock("strip") }).Set(_ => updates++),
                    RichTextBlock([Paragraph(InlineUI(Consume(probe)))]).Set(_ => updates++)), Array.Empty<object>());
                return Border(tree).Provide(Unrelated, n);
            });
            await Harness.Render();
            int atMount = updates;
            setValue!(1);
            await host.WaitForIdleAsync();
            H.Check("SlotCtx_UnrelatedProviderSkips", atMount == 3 && updates == atMount && probe.Renders == 3,
                $"updates={updates - atMount} {probe}");
        }
    }

    /// <summary>Nested controls whose slot the child walk also reaches are each visited once, not twice per level.</summary>
    internal sealed class NestedOverlapVisitedOnce(Harness h) : SelfTestFixtureBase(h)
    {
        private const int Depth = 10;
        private static readonly Context<int> Unrelated = new(0);

        private sealed record UserControlCardElement(Element Body) : Element;

        public override async Task RunAsync()
        {
            await Check("InnerPanel", static inner => new ShownInnerPanelCardElement([inner]));
            await Check("UserControl", static inner => new UserControlCardElement(inner));
            await Check("SplitView", static inner => new SplitCardElement(inner));
        }

        private async Task Check(string kind, Func<Element, Element> card)
        {
            int reads = 0;
            Probe probe = new();
            Action<int>? setUnrelated = null, setValue = null;
            var host = H.CreateHost();
            host.Reconciler.RegisterHandler(new DescriptorHandler<ShownInnerPanelCardElement, ShownInnerPanelCard>(new()
            {
                Children = new Panel<ShownInnerPanelCardElement, ShownInnerPanelCard>(static e => e.Items, c =>
                {
                    reads++;
                    return c.Inner.Children;
                }),
            }));
            // A control type that is WinUI's own, with a slot that is its content.
            host.Reconciler.RegisterHandler(new DescriptorHandler<UserControlCardElement, WinUI.UserControl>(new()
            {
                Children = new SingleContent<UserControlCardElement, WinUI.UserControl>(static e => e.Body, static (c, ui) => c.Content = ui)
                {
                    GetCurrentChild = c =>
                    {
                        reads++;
                        return c.Content;
                    },
                },
            }));
            host.Reconciler.RegisterHandler(new DescriptorHandler<SplitCardElement, SplitCard>(new()
            {
                Children = new SingleContent<SplitCardElement, SplitCard>(static e => e.Body, static (c, ui) => c.Content = ui)
                {
                    GetCurrentChild = c =>
                    {
                        reads++;
                        return c.Content;
                    },
                },
            }));
            host.Mount(ctx =>
            {
                var (unrelated, setU) = ctx.UseState(0);
                var (value, setV) = ctx.UseState(0);
                setUnrelated = setU;
                setValue = setV;
                var tree = ctx.UseMemo(() => Enumerable.Range(0, Depth).Aggregate(Consume(probe),
                    (inner, _) => card(inner)), Array.Empty<object>());
                return Border(tree).Provide(Unrelated, unrelated).Provide(Value, value);
            });
            await Harness.Render();
            reads = 0;
            setUnrelated!(1);
            await host.WaitForIdleAsync();
            H.Check($"SlotCtx_NestedOverlap_{kind}_VisitedOnce", reads is >= Depth and <= 4 * Depth && probe.Renders == 1, $"reads={reads} {probe}");
            setValue!(1);
            await host.WaitForIdleAsync();
            H.Check($"SlotCtx_NestedOverlap_{kind}_StillFound", probe is { Value: 1, Renders: 2 }, probe.ToString());
        }
    }

    /// <summary>A cleanup that unmounts the control its component is in runs once, and the rest of the control still goes.</summary>
    internal sealed partial class CleanupUnmountsItsHost(Harness h) : SelfTestFixtureBase(h)
    {
        private sealed class HostUnmounter
        {
            public int Cleanups;
            public Action? UnmountHost;
        }

        private sealed record HookedCardElement(Element Body, bool Readable) : Element;

        internal sealed partial class HookedCard : WinUI.ContentControl
        {
            public int Hooks;
        }

        private static readonly ControlDescriptor<HookedCardElement, HookedCard> s_hookedCard = new()
        {
            OnUnmount = static (in _, c) => c.Hooks++,
            Children = new SingleContent<HookedCardElement, HookedCard>(static e => e.Body, static (c, ui) => c.Content = ui)
            {
                GetCurrentChild = static c => c.Content as UIElement,
            },
        };

        private static readonly ControlDescriptor<HookedCardElement, HookedCard> s_hookedWriteOnlyCard = new()
        {
            OnUnmount = static (in _, c) => c.Hooks++,
            Children = new SingleContent<HookedCardElement, HookedCard>(static e => e.Body, static (c, ui) => c.Content = ui),
        };

        private sealed class UnmountingChild : Component<HostUnmounter>
        {
            public override Element Render()
            {
                var props = Props;
                UseEffect(() => () =>
                {
                    // Bounded, so a missing guard fails the check instead of overflowing the stack.
                    if (++props.Cleanups < 5) props.UnmountHost?.Invoke();
                }, Array.Empty<object>());
                return TextBlock("unmounts its host");
            }
        }

        public override async Task RunAsync()
        {
            foreach (var (kind, slot) in s_slots.Where(static s => !HoldsListRow(s.Kind))
                .Append(("ThirdPartyWriteOnlySlot", static c => new WriteOnlyCardElement(c)))
                .Append(("ThirdPartyWriteOnlySlotKeyed", static c => new WriteOnlyCardElement(c) { Key = "card" }))
                .Append(("Border", static c => Border(c)))
                .Append(("Hooked", static c => new HookedCardElement(c, true)))
                .Append(("HookedWriteOnly", static c => new HookedCardElement(c, false))))
            {
                Probe sibling = new();
                HostUnmounter unmounter = new();
                Action<bool>? setShown = null;
                UIElement? control = null;
                var host = CreateHost(H, kind);
                host.Reconciler.RegisterHandler(new DescriptorHandler<HookedCardElement, HookedCard>(
                    kind == "Hooked" ? s_hookedCard : s_hookedWriteOnlyCard));
                unmounter.UnmountHost = () => host.Reconciler.UnmountChild(control!);
                host.Mount(ctx =>
                {
                    var (shown, setS) = ctx.UseState(true);
                    setShown = setS;
                    var content = VStack(Component<UnmountingChild, HostUnmounter>(unmounter), Consume(sibling));
                    return VStack(TextBlock("stays"), shown ? Border(slot(content)).OnMount(b => control = ((WinUI.Border)b).Child) : null);
                });
                await Harness.Render();
                setShown!(false);
                await host.WaitForIdleAsync();
                int hooks = control is HookedCard card ? card.Hooks : 1;
                H.Check($"SlotCtx_CleanupUnmountsHost_{kind}", control is not null && unmounter.Cleanups == 1 && sibling.Cleanups == 1 && hooks == 1,
                    $"cleanups={unmounter.Cleanups} hooks={hooks} sibling: {sibling}");
            }
        }
    }

    /// <summary>A RichTextBlock the app owns keeps its inline UI when the host that shows it goes away.</summary>
    internal sealed class AppOwnedRichTextKeepsInlineUI(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var inline = new Microsoft.UI.Xaml.Documents.InlineUIContainer { Child = new WinUI.TextBlock { Text = "owned" } };
            var paragraph = new Microsoft.UI.Xaml.Documents.Paragraph();
            paragraph.Inlines.Add(inline);
            var block = new WinUI.RichTextBlock();
            block.Blocks.Add(paragraph);
            Action<bool>? setShown = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (shown, setS) = ctx.UseState(true);
                setShown = setS;
                return VStack(TextBlock("stays"), shown ? XamlHost(() => block) : null);
            });
            await Harness.Render();
            setShown!(false);
            await host.WaitForIdleAsync();
            H.Check("SlotCtx_AppOwnedRichTextKeepsInlineUI", inline.Child is not null);
        }
    }

    /// <summary>A RequestedTheme change above a skipped ListView re-resolves theme values its kept items declare.</summary>
    internal sealed class ListItemsFollowTheme(Harness h) : SelfTestFixtureBase(h)
    {
        private const string Key = "SlotCtxBrush";

        private global::Windows.UI.Color? RowColor() =>
            H.FindControl<WinUI.TextBlock>(static t => t.Text == "themed-row") is { } row
                && row.Resources.TryGetValue(Key, out var value) && value is Microsoft.UI.Xaml.Media.SolidColorBrush brush ? brush.Color : null;

        public override async Task RunAsync()
        {
            Action<ElementTheme>? setTheme = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (theme, setT) = ctx.UseState(ElementTheme.Light);
                setTheme = setT;
                var list = ctx.UseMemo(() => ListView(TextBlock("themed-row")
                    .Resources(static r => r.Set(Key, Theme.Ref("TextFillColorPrimaryBrush")))), Array.Empty<object>());
                return Border(list).RequestedTheme(theme);
            });
            await Harness.Render();
            var light = RowColor();
            setTheme!(ElementTheme.Dark);
            await host.WaitForIdleAsync();
            H.Check("SlotCtx_ListItemsFollowTheme", light is not null && RowColor() is { } dark && dark != light, $"{light} -> {RowColor()}");
        }
    }
}
