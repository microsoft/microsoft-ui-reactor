// Issue #1801 — owned text-or-element slot benches. They cover the hot paths the shared
// ElementSlot runtime primitive replaces: button-family Content (text and element) and
// generated [WrapElementSlot] slots (element-only and text-or-element, over a dependency
// property whose constructor writes a local default).
//
// Mount/unmount benches go through a host VStack reconcile, so removal takes the real
// pooling path. Update benches reconcile a single mounted control between two records.
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Wrappers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PerfBench.ControlModel.Variants;
using WinUI = Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace PerfBench.ControlModel.Benches;

/// <summary>A control whose constructor writes a local value on a DP-backed object slot.</summary>
public sealed partial class SlotBenchControl : Control
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(object), typeof(SlotBenchControl), new PropertyMetadata(null));

    public SlotBenchControl() => Header = "ctor-default";

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }
}

[GenerateReactorWrapper(typeof(SlotBenchControl), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "HeaderText")]
public partial record SlotBenchElement;

/// <summary>Toggles a host VStack between empty and one child, so each iteration mounts and
/// unmounts (and pools) the child once.</summary>
public abstract class SlotMountUnmountBench : IBench
{
    public abstract string Id { get; }
    public abstract string Name { get; }

    protected abstract Element Child();
    protected abstract UIElement DirectChild();

    public void RunOne(BenchVariant variant, BenchContext ctx)
    {
        if (variant == BenchVariant.Direct)
        {
            var ui = DirectChild();
            ctx.Parent.Children.Add(ui);
            ctx.Parent.Children.Remove(ui);
            return;
        }

        if (ctx.Scratch is not Host host)
        {
            host = new Host(ctx);
            ctx.Scratch = host;
        }
        var full = VStack(Child());
        host.Control = ctx.Reconciler.Reconcile(host.Empty, full, host.Control, NoOp)!;
        host.Control = ctx.Reconciler.Reconcile(full, host.Empty, host.Control, NoOp)!;
    }

    private sealed class Host
    {
        public readonly Element Empty = VStack();
        public UIElement Control;

        public Host(BenchContext ctx)
        {
            Control = ctx.Reconciler.Mount(Empty, NoOp)!;
            ctx.Parent.Children.Add(Control);
        }
    }

    protected static readonly Action NoOp = static () => { };
}

/// <summary>Alternates one mounted control between two element records.</summary>
public abstract class SlotUpdateBench : IBench
{
    public abstract string Id { get; }
    public abstract string Name { get; }

    protected abstract Element Element(bool odd);
    protected abstract void DirectUpdate(UIElement control, bool odd);
    protected abstract UIElement DirectControl();

    public void RunOne(BenchVariant variant, BenchContext ctx)
    {
        if (ctx.Scratch is not State state)
        {
            state = new State();
            if (variant == BenchVariant.Direct)
                state.Control = DirectControl();
            else
            {
                state.Current = Element(false);
                state.Control = ctx.Reconciler.Mount(state.Current, NoOp)!;
            }
            ctx.Parent.Children.Add(state.Control);
            ctx.Scratch = state;
        }

        var odd = (ctx.Iteration & 1) == 1;
        if (variant == BenchVariant.Direct)
        {
            DirectUpdate(state.Control!, odd);
            return;
        }
        var next = Element(odd);
        state.Control = ctx.Reconciler.Reconcile(state.Current, next, state.Control, NoOp);
        state.Current = next;
    }

    private sealed class State
    {
        public Element? Current;
        public UIElement? Control;
    }

    protected static readonly Action NoOp = static () => { };
}

/// <summary>S1 — untagged text button: no callbacks, so teardown takes the generic walk.</summary>
public sealed class S01_ButtonTextMountUnmount : SlotMountUnmountBench
{
    public override string Id => "S1";
    public override string Name => "Slot_ButtonText_MountUnmount";
    protected override Element Child() => Button("Save");
    protected override UIElement DirectChild() => new WinUI.Button { Content = "Save" };
}

/// <summary>S2 — text button with a click callback, so the control carries a ReactorState.</summary>
public sealed class S02_ButtonTextCallbackMountUnmount : SlotMountUnmountBench
{
    public override string Id => "S2";
    public override string Name => "Slot_ButtonTextCallback_MountUnmount";
    protected override Element Child() => Button("Save", OnClick);
    protected override UIElement DirectChild() => new WinUI.Button { Content = "Save" };
    private static readonly Action OnClick = static () => { };
}

/// <summary>S3 — the label changes on every render.</summary>
public sealed class S03_ButtonTextChanged : SlotUpdateBench
{
    public override string Id => "S3";
    public override string Name => "Slot_ButtonText_UpdateChanged";
    protected override Element Element(bool odd) => Button(odd ? "Stop" : "Start", OnClick);
    protected override UIElement DirectControl() => new WinUI.Button { Content = "Start" };
    protected override void DirectUpdate(UIElement control, bool odd) => ((WinUI.Button)control).Content = odd ? "Stop" : "Start";
    private static readonly Action OnClick = static () => { };
}

/// <summary>S4 — a fresh record with the same label (the steady-state re-render).</summary>
public sealed class S04_ButtonTextSame : SlotUpdateBench
{
    public override string Id => "S4";
    public override string Name => "Slot_ButtonText_UpdateSame";
    protected override Element Element(bool odd) => Button("Save", OnClick).Margin(odd ? 1 : 2);
    protected override UIElement DirectControl() => new WinUI.Button { Content = "Save" };
    protected override void DirectUpdate(UIElement control, bool odd) => ((WinUI.Button)control).Margin = new Thickness(odd ? 1 : 2);
    private static readonly Action OnClick = static () => { };
}

/// <summary>S5 — untagged button whose content is an element.</summary>
public sealed class S05_ButtonElementMountUnmount : SlotMountUnmountBench
{
    public override string Id => "S5";
    public override string Name => "Slot_ButtonElement_MountUnmount";
    protected override Element Child() => Button(TextBlock("Save"));
    protected override UIElement DirectChild() => new WinUI.Button { Content = new TextBlock { Text = "Save" } };
}

/// <summary>S6 — the element content changes on every render (reconciled in place).</summary>
public sealed class S06_ButtonElementChanged : SlotUpdateBench
{
    public override string Id => "S6";
    public override string Name => "Slot_ButtonElement_UpdateChanged";
    protected override Element Element(bool odd) => Button(TextBlock(odd ? "Stop" : "Start"));
    protected override UIElement DirectControl() => new WinUI.Button { Content = new TextBlock { Text = "Start" } };
    protected override void DirectUpdate(UIElement control, bool odd) =>
        ((TextBlock)((WinUI.Button)control).Content).Text = odd ? "Stop" : "Start";
}

/// <summary>S7 — the content alternates between text and an element.</summary>
public sealed class S07_ButtonTextElementSwap : SlotUpdateBench
{
    public override string Id => "S7";
    public override string Name => "Slot_ButtonTextElement_Swap";
    protected override Element Element(bool odd) => odd ? Button(TextBlock("Save")) : Button("Save");
    protected override UIElement DirectControl() => new WinUI.Button { Content = "Save" };
    protected override void DirectUpdate(UIElement control, bool odd) =>
        ((WinUI.Button)control).Content = odd ? new TextBlock { Text = "Save" } : "Save";
}

/// <summary>S8 — a generated [WrapElementSlot] element changing in place. (TabView's slots run
/// the same generated code but need XamlControlsResources, which this host doesn't load.)</summary>
public sealed class S08_GeneratedSlotChanged : SlotUpdateBench
{
    public override string Id => "S8";
    public override string Name => "Slot_GeneratedElement_UpdateChanged";
    protected override Element Element(bool odd) => new SlotBenchElement { HeaderContent = TextBlock(odd ? "b" : "a") };
    protected override UIElement DirectControl() => new SlotBenchControl { Header = new TextBlock { Text = "a" } };
    protected override void DirectUpdate(UIElement control, bool odd) =>
        ((TextBlock)((SlotBenchControl)control).Header!).Text = odd ? "b" : "a";
}

/// <summary>S9 — the generated element slot is added and removed on a mounted control.</summary>
public sealed class S09_GeneratedSlotToggle : SlotUpdateBench
{
    public override string Id => "S9";
    public override string Name => "Slot_GeneratedElement_Toggle";
    protected override Element Element(bool odd) => new SlotBenchElement { HeaderContent = odd ? TextBlock("h") : null };
    protected override UIElement DirectControl() => new SlotBenchControl();
    protected override void DirectUpdate(UIElement control, bool odd) =>
        ((SlotBenchControl)control).Header = odd ? new TextBlock { Text = "h" } : "ctor-default";
}

/// <summary>S10 — a generated text-or-element slot over a constructor default, alternating
/// text, element, and nothing (every transition, including the snapshot restore).</summary>
public sealed class S10_GeneratedTextOrElementSlot : IBench
{
    public string Id => "S10";
    public string Name => "Slot_GeneratedTextOrElement_Cycle";

    private static readonly SlotBenchElement[] Cycle =
    [
        new SlotBenchElement { HeaderText = "a" },
        new SlotBenchElement { HeaderText = "b" },
        new SlotBenchElement { HeaderContent = TextBlock("c") },
        new SlotBenchElement { HeaderContent = TextBlock("d") },
        new SlotBenchElement(),
    ];

    public void RunOne(BenchVariant variant, BenchContext ctx)
    {
        if (ctx.Scratch is not State state)
        {
            state = new State();
            if (variant == BenchVariant.Direct)
                state.Control = new SlotBenchControl();
            else
                state.Control = ctx.Reconciler.Mount(Cycle[0], NoOp)!;
            ctx.Parent.Children.Add(state.Control);
            ctx.Scratch = state;
        }

        var index = ctx.Iteration % Cycle.Length;
        if (variant == BenchVariant.Direct)
        {
            var c = (SlotBenchControl)state.Control!;
            switch (index)
            {
                case 0: c.Header = "a"; break;
                case 1: c.Header = "b"; break;
                case 2: c.Header = new TextBlock { Text = "c" }; break;
                case 3: ((TextBlock)c.Header!).Text = "d"; break;
                default: c.Header = "ctor-default"; break;
            }
            return;
        }
        state.Control = ctx.Reconciler.Reconcile(state.Current, Cycle[index], state.Control, NoOp);
        state.Current = Cycle[index];
    }

    private sealed class State
    {
        public Element Current = Cycle[0];
        public UIElement? Control;
    }

    private static readonly Action NoOp = static () => { };
}
