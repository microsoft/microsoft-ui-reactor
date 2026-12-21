using Microsoft.UI.Reactor.Analyzers;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using System.Threading.Tasks;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.AnalyzerTests;

/// <summary>
/// Tests for <see cref="RenderPurityAnalyzer"/> (<c>REACTOR_STATE_002</c>–<c>REACTOR_STATE_008</c>,
/// issue #1924). The stubs mirror the Reactor shapes the analyzer binds to: <c>Component</c>,
/// <c>Component&lt;TProps&gt;.Props</c>, the hooks, <c>Context&lt;T&gt;</c>, and factories that take
/// handler lambdas and render functions.
/// </summary>
public class RenderPurityAnalyzerTests
{
    private const string Stubs = @"
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.Core
{
    public abstract record Element;
    public sealed record TextElement(string Text) : Element;
    public sealed record ButtonElement(string Label, Action OnClick) : Element;
    public sealed record StackElement(Element[] Children) : Element;

    public sealed class RenderContext
    {
        public (T Value, Action<T> Set) UseState<T>(T initialValue) => (initialValue, _ => { });
    }

    public abstract class ContextBase { }
    public sealed class Context<T> : ContextBase { public Context(T defaultValue) { } }
    public sealed class Ref<T> { public T Current { get; set; } = default!; }

    public static class Animation
    {
        public static void Animate(int kind, Action action) => action();
    }

    public abstract class Component
    {
        public abstract Element Render();
        protected internal virtual bool ShouldUpdate() => false;
        protected (T Value, Action<T> Set) UseState<T>(T initialValue, bool threadSafe = false) => (initialValue, _ => { });
        protected (T Value, Action<Func<T, T>> Update) UseReducer<T>(T initialValue, bool threadSafe = false) => (initialValue, _ => { });
        protected (TState Value, Action<TAction> Dispatch) UseReducer<TState, TAction>(Func<TState, TAction, TState> reducer, TState initialValue) => (initialValue, _ => { });
        protected void UseEffect(Action effect, params object[] dependencies) { }
        protected void UseEffect(Func<Action> effectWithCleanup, params object[] dependencies) { }
        protected T UseMemo<T>(Func<T> factory, params object[] dependencies) => factory();
        protected Ref<T> UseRef<T>(T initialValue) => new Ref<T> { Current = initialValue };
        protected T UseContext<T>(Context<T> context) => default!;
        protected T UseObservable<T>(T source) where T : System.ComponentModel.INotifyPropertyChanged => source;
    }

    public abstract class Component<TProps> : Component
    {
        public TProps Props { get; internal set; } = default!;
        protected internal virtual bool ShouldUpdate(TProps? oldProps, TProps? newProps) => !Equals(oldProps, newProps);
    }
}

namespace Microsoft.UI.Reactor
{
    public static class Factories
    {
        public static Element TextBlock(string text) => new TextElement(text);
        public static Element Button(string label, Action onClick) => new ButtonElement(label, onClick);
        public static Element AsyncButton(string label, Func<System.Threading.Tasks.Task> onClick) => new TextElement(label);
        public static Element VStack(params Element[] children) => new StackElement(children);
        public static Element Memo(Func<RenderContext, Element> render, params object?[] dependencies) => render(new RenderContext());
        public static Element Memo<TKey>(TKey key, Func<Element> factory) => factory();
        public static Element RenderEachTime(Func<RenderContext, Element> render) => render(new RenderContext());
        public static Element ForEach<T>(IEnumerable<T> items, Func<T, Element> builder) => VStack(items.Select(builder).ToArray());
        public static Element Component<T, TProps>(TProps props) where T : Component<TProps>, new() => VStack();
    }

    public sealed class ResourceBuilder { public ResourceBuilder Set(string key, object value) => this; }

    public static class ElementExtensions
    {
        public static T Resources<T>(this T element, Action<ResourceBuilder> configure) where T : Element { configure(new ResourceBuilder()); return element; }
    }

    public static class AnimationScope
    {
        public static void WithAnimation(object? curve, Action action) => action();
    }
}

class Cart { public List<string> Items { get; } = new(); public string Owner { get; set; } = """"; }
class Source { public event EventHandler? Changed; }
class ObservableCart : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public string Owner { get; set; } = """";
}
";

    private static Task Verify(string source) =>
        new CSharpAnalyzerTest<RenderPurityAnalyzer, DefaultVerifier>
        {
            TestCode = Stubs + source,
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        }.RunAsync(TestContext.Current.CancellationToken);

    // ────────────────────────────────────────────────────────────
    // REACTOR_STATE_002 — mutating props
    // ────────────────────────────────────────────────────────────

    [Fact]
    public Task Props_Collection_Mutation_In_A_Handler_Flags() => Verify(@"
record CartProps(List<string> Items);

class AddButton : Component<CartProps>
{
    public override Element Render()
    {
        var (clicks, setClicks) = UseState(0);
        return Button($""Add ({clicks})"", () =>
        {
            {|REACTOR_STATE_002:Props.Items.Add(""apple"")|};
            setClicks(clicks + 1);
        });
    }
}");

    [Fact]
    public Task Props_Mutation_Through_Assignment_Indexer_Alias_Foreach_And_Conditional_Access_Flags() => Verify(@"
record Todo { public bool Done { get; set; } }
record TodoProps(List<Todo> Todos, List<string> Tags, Cart Cart);

class TodoList : Component<TodoProps>
{
    public override Element Render()
    {
        return Button(""Go"", () =>
        {
            {|REACTOR_STATE_002:Props.Cart.Owner = ""me""|};
            {|REACTOR_STATE_002:Props.Tags[0] = ""x""|};
            var tags = Props.Tags;
            {|REACTOR_STATE_002:tags.Clear()|};
            foreach (var todo in Props.Todos)
                {|REACTOR_STATE_002:todo.Done = true|};
            Props.Cart.Items?{|REACTOR_STATE_002:.Add(""x"")|};
        });
    }
}");

    [Fact]
    public Task Props_Mutation_During_Render_Flags() => Verify(@"
record ItemsProps(List<string> Items);

class MutatingPropsDont : Component<ItemsProps>
{
    public override Element Render()
    {
        {|REACTOR_STATE_002:Props.Items.Add(""new item"")|};
        return ForEach(Props.Items, item => TextBlock(item));
    }
}");

    [Fact]
    public Task Props_Reads_Copies_Observables_And_Refs_Do_Not_Flag() => Verify(@"
record Props(List<string> Items, ObservableCollection<string> Live, ObservableCart Model, Ref<string> Target, (int X, int Y) Point, Basket Basket);

class Basket
{
    readonly List<string> _items = new();
    // A hand-written getter hands back a copy, so changing it can't reach the parent.
    public List<string> Items => new(_items);
}

class Reader : Component<Props>
{
    public override Element Render()
    {
        var (items, setItems) = UseState(new List<string>());
        return Button(Props.Items.Count.ToString(), () =>
        {
            var copy = Props.Items.ToList();
            copy.Add(""x"");
            var mine = new List<string>(Props.Items);
            mine.Add(""y"");
            Props.Live.Add(""z"");
            Props.Model.Owner = ""me"";
            Props.Target.Current = ""t"";
            var point = Props.Point;
            point.X = 3;
            Props.Basket.Items.Add(""w"");
            setItems(copy);
        });
    }
}");

    [Fact]
    public Task Props_Mutation_Of_A_Struct_Array_Element_And_An_Auto_Property_Flags() => Verify(@"
struct Point { public int X; }
class Box { public List<string> Raw { get; } = new(); }
record Props(Point[] Points, Box Box);

class Editor : Component<Props>
{
    public override Element Render() => Button(""go"", () =>
    {
        {|REACTOR_STATE_002:Props.Points[0].X = 3|};
        {|REACTOR_STATE_002:Props.Box.Raw.Add(""x"")|};
    });
}");

    [Fact]
    public Task Props_Advice_Depends_On_Whether_The_Mutation_Runs_During_Render() => new CSharpAnalyzerTest<RenderPurityAnalyzer, DefaultVerifier>
    {
        TestCode = Stubs + @"
record ItemsProps(List<string> Items);

class Sorter : Component<ItemsProps>
{
    public override Element Render()
    {
        {|#0:Props.Items.Sort()|};
        return Button(""add"", () => {|#1:Props.Items.Add(""x"")|});
    }
}",
        ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        ExpectedDiagnostics =
        {
            new DiagnosticResult(RenderPurityAnalyzer.PropsMutationId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .WithLocation(0).WithArguments("Props.Items", "Render shouldn't change it, so work on a copy of 'Props.Items' instead"),
            new DiagnosticResult(RenderPurityAnalyzer.PropsMutationId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .WithLocation(1).WithArguments("Props.Items", "Ask the parent to make the change through a callback in the props, or copy the value into state"),
        },
    }.RunAsync(TestContext.Current.CancellationToken);

    [Fact]
    public Task Component_Nested_In_Another_Type_Reports_Each_Diagnostic_Once() => Verify(@"
record ItemsProps(List<string> Items);

static class Screens
{
    public class Child : Component<ItemsProps>
    {
        public override Element Render()
        {
            int count = 0;
            return Button($""{count}"", () =>
            {
                {|REACTOR_STATE_002:Props.Items.Add(""x"")|};
                {|REACTOR_STATE_007:count|}++;
            });
        }
    }
}");

    [Fact]
    public Task Props_Alias_Captured_By_A_Handler_Reports_The_Props_Mutation_Not_The_Local() => Verify(@"
record ItemsProps(List<string> Items);

class List : Component<ItemsProps>
{
    public override Element Render()
    {
        var items = Props.Items;
        return VStack(
            TextBlock(items.Count.ToString()),
            Button(""add"", () => {|REACTOR_STATE_002:items.Add(""x"")|}));
    }
}");

    // ────────────────────────────────────────────────────────────
    // REACTOR_STATE_003 — shared object mutated, then an unrelated setter
    // ────────────────────────────────────────────────────────────

    [Fact]
    public Task Static_Read_By_Another_Component_Mutated_Before_A_Setter_Flags() => Verify(@"
static class Store { public static readonly Cart Cart = new(); }

class Shop : Component
{
    public override Element Render() => TextBlock($""Cart: {{|REACTOR_STATE_004:Store.Cart|}.Items.Count} items"");
}

class AddButton : Component
{
    public override Element Render()
    {
        var (clicks, setClicks) = UseState(0);
        return Button($""Add ({clicks})"", () =>
        {
            {|REACTOR_STATE_003:Store.Cart.Items.Add(""apple"")|};
            setClicks(clicks + 1);
        });
    }
}");

    [Fact]
    public Task Context_Value_Mutated_Before_A_Setter_Flags() => Verify(@"
static class Contexts { public static readonly Context<Cart> Cart = new(new Cart()); }

class AddButton : Component
{
    public override Element Render()
    {
        var cart = UseContext(Contexts.Cart);
        var (tick, updateTick) = UseReducer(0);
        return Button(""Add"", () =>
        {
            {|REACTOR_STATE_003:cart.Owner = ""me""|};
            updateTick(t => t + 1);
        });
    }
}");

    [Fact]
    public Task Shared_Mutation_Without_Another_Reader_Or_Setter_Does_Not_Flag() => Verify(@"
static class Store
{
    public static readonly Cart Cart = new();
    public static readonly List<string> Log = new();
}

class Shop : Component
{
    // Reads the cart only in a handler, which runs after any render.
    public override Element Render() => Button(""Show"", () => System.Console.WriteLine(Store.Cart.Items.Count));
}

class AddButton : Component
{
    public override Element Render()
    {
        var (clicks, setClicks) = UseState(0);
        return VStack(
            // Only this component reads the log, and its own setter re-renders it. REACTOR_STATE_004
            // still notes the read, since nothing but that setter refreshes it.
            TextBlock({|REACTOR_STATE_004:Store.Log|}.Count.ToString()),
            Button(""Log"", () => { Store.Log.Add(""clicked""); setClicks(clicks + 1); }),
            // No setter: nothing here relies on a re-render.
            Button(""Add"", () => Store.Cart.Items.Add(""apple"")));
    }
}");

    [Fact]
    public Task Shared_Mutation_Needs_A_Reader_Of_The_Changed_Part_And_A_Setter_On_The_Same_Path() => Verify(@"
static class Store { public static readonly Cart Cart = new(); }

class Header : Component
{
    // Reads Owner, which nothing here changes in place, so Items.Add can't make it stale.
    public override Element Render() => TextBlock({|REACTOR_STATE_004:Store.Cart|}.Owner);
}

class AddButton : Component
{
    public override Element Render()
    {
        var (clicks, setClicks) = UseState(0);
        bool flag = clicks > 1;
        return VStack(
            Button(""a"", () => { Store.Cart.Items.Add(""a""); setClicks(clicks + 1); }),
            // The setter runs on the other branch, never after the write.
            Button(""b"", () => { if (flag) Store.Cart.Owner = ""b""; else setClicks(0); }),
            Button(""c"", () =>
            {
                if (flag)
                {
                    {|REACTOR_STATE_003:Store.Cart.Owner = ""c""|};
                }
                setClicks(clicks + 1);
            }));
    }
}");

    // ────────────────────────────────────────────────────────────
    // REACTOR_STATE_004 — render reads a static that changes
    // ────────────────────────────────────────────────────────────

    [Fact]
    public Task Render_Reading_A_Static_That_Is_Assigned_Or_Mutated_Elsewhere_Flags() => Verify(@"
static class Settings
{
    public static string Title { get; set; } = ""App"";
    public static readonly List<string> Recent = new();
    public static void Load() { Title = ""Loaded""; Recent.Add(""file""); }
}

class Header : Component
{
    public override Element Render() => VStack(
        TextBlock({|REACTOR_STATE_004:Settings.Title|}),
        TextBlock(Settings.Title + ""!""),
        TextBlock({|REACTOR_STATE_004:Settings.Recent|}.Count.ToString()),
        Memo(ctx => TextBlock({|REACTOR_STATE_004:Settings.Title|})));
}");

    [Fact]
    public Task Render_Reading_Statics_Nothing_Changes_Does_Not_Flag() => Verify(@"
static class Settings
{
    public static string Unchanged = ""App"";
    public static string SetInStaticCtor;
    public static readonly List<string> SeededInStaticCtor = new();
    public static int RenderCount;
    public static ObservableCart Model { get; set; } = new();
    public static Context<string> Theme = new(""light"");
    static Settings() { SetInStaticCtor = ""x""; SeededInStaticCtor.Add(""y""); }
    public static void Load() { Model = new ObservableCart(); Theme = new(""dark""); }
}

class Header : Component
{
    public override Element Render()
    {
        // Changed only during render: a render counter, not shared state.
        Settings.RenderCount++;
        var model = UseObservable(Settings.Model);
        var theme = UseContext(Settings.Theme);
        return VStack(
            TextBlock(Settings.Unchanged),
            TextBlock(Settings.SetInStaticCtor + Settings.SeededInStaticCtor.Count),
            TextBlock(Settings.RenderCount.ToString()),
            TextBlock(Settings.Theme.ToString()),
            TextBlock(model.Owner + theme),
            Button(""Reload"", () => Settings.Load()));
    }
}");

    // ────────────────────────────────────────────────────────────
    // REACTOR_STATE_005 — component field used as state
    // ────────────────────────────────────────────────────────────

    [Fact]
    public Task Field_Read_In_Render_And_Written_In_A_Handler_Effect_Or_Handler_Method_Flags() => Verify(@"
class Counter : Component
{
    int {|REACTOR_STATE_005:_count|};
    string {|REACTOR_STATE_005:_status|} = """";
    readonly List<string> {|REACTOR_STATE_005:_log|} = new();
    int {|REACTOR_STATE_005:_clicks|};

    public override Element Render()
    {
        UseEffect(() => _status = ""mounted"");
        return VStack(
            TextBlock($""{_count} {_status} {_log.Count} {_clicks}""),
            Button(""+"", () => _count++),
            Button(""log"", () => _log.Add(""x"")),
            Button(""click"", OnClick));
    }

    void OnClick() => _clicks++;
}");

    [Fact]
    public Task Field_Message_Names_Where_It_Is_Written() => new CSharpAnalyzerTest<RenderPurityAnalyzer, DefaultVerifier>
    {
        TestCode = Stubs + @"
class Counter : Component
{
    int {|#0:_count|};
    int {|#1:_other|};
    public override Element Render()
    {
        UseEffect(() => {|#2:_count = 1|});
        return Button(_count.ToString() + _other, () => {|#3:_other++|});
    }
}",
        ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        ExpectedDiagnostics =
        {
            // The second location is the write, so the IDE can jump to it from the field.
            new DiagnosticResult(RenderPurityAnalyzer.FieldAsStateId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .WithLocation(0).WithLocation(2).WithArguments("_count", "an effect"),
            new DiagnosticResult(RenderPurityAnalyzer.FieldAsStateId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .WithLocation(1).WithLocation(3).WithArguments("_other", "a handler"),
        },
    }.RunAsync(TestContext.Current.CancellationToken);

    [Fact]
    public Task Field_Written_By_An_Event_Subscription_Async_Handler_Or_Cleanup_Effect_Flags() => Verify(@"
class Meter : Component
{
    int {|REACTOR_STATE_005:_width|};
    int _height;
    bool {|REACTOR_STATE_005:_busy|};
    string {|REACTOR_STATE_005:_status|} = """";
    Action? _callback;

    public Meter(Source source)
    {
        source.Changed += (s, e) => _width++;
        // A delegate field, not an event: nothing says when this runs.
        _callback += () => _height++;
    }

    public override Element Render()
    {
        UseEffect(() => { _status = ""mounted""; return () => { }; });
        return VStack(
            TextBlock($""{_width} {_height} {_busy} {_status}""),
            AsyncButton(""go"", async () => { await System.Threading.Tasks.Task.Yield(); _busy = true; }));
    }
}");

    [Fact]
    public Task Fields_Refreshed_By_A_Setter_Built_By_A_Sync_Callback_Or_Handed_To_A_Hook_Do_Not_Flag() => Verify(@"
class Panel : Component
{
    int _selected;
    string _label = """";
    string _logText = """";
    int _sum;

    string BuildLabel() { _label = ""built""; return _label; }

    public override Element Render()
    {
        var (tick, setTick) = UseState(0);
        var label = UseMemo(BuildLabel);
        var (log, setLog) = UseState(_logText);
        new List<int> { 1, 2 }.ForEach(i => _sum += i);
        return VStack(
            TextBlock($""{_selected} {_label} {label} {log} {_sum} {tick}""),
            // The handler calls this component's own setter afterwards, so the new value shows.
            Button(""select"", () => { _selected = 2; setTick(tick + 1); }),
            Button(""log"", () => _logText = ""more""));
    }
}");

    [Fact]
    public Task Fields_Written_During_Render_In_Constructors_Or_Plain_Methods_Do_Not_Flag() => Verify(@"
class Cache : Component
{
    Element? _cached;
    int _fromCtor;
    int _fromHelper;
    int _neverRendered;

    public Cache() { _fromCtor = 1; }

    public override Element Render()
    {
        _cached ??= TextBlock(""built once"");
        return VStack(
            _cached,
            TextBlock($""{_fromCtor} {_fromHelper}""),
            Button(""x"", () => { _neverRendered++; System.Console.WriteLine(_neverRendered); }));
    }

    public void Reset() => _fromHelper = 0;
}

class NotAComponent
{
    int _count;
    public Element Render() => Button(_count.ToString(), () => _count++);
}");

    // ────────────────────────────────────────────────────────────
    // REACTOR_STATE_006 / _008 — ShouldUpdate() overrides
    // ────────────────────────────────────────────────────────────

    [Fact]
    public Task ShouldUpdate_Always_True_On_A_Propless_Component_Flags() => Verify(@"
class A : Component
{
    protected internal override bool {|REACTOR_STATE_006:ShouldUpdate|}() => true;
    public override Element Render() => TextBlock(""a"");
}

class B : Component
{
    protected internal override bool {|REACTOR_STATE_006:ShouldUpdate|}() { return (true); }
    public override Element Render() => TextBlock(""b"");
}

class C : Component
{
    bool _dirty;
    protected internal override bool ShouldUpdate() => _dirty;
    public override Element Render() => TextBlock(""c"");
}");

    [Fact]
    public Task Parameterless_ShouldUpdate_On_A_Component_With_Props_Flags() => new CSharpAnalyzerTest<RenderPurityAnalyzer, DefaultVerifier>
    {
        TestCode = Stubs + @"
record P(string Name);

class WithProps : Component<P>
{
    protected internal override bool {|#0:ShouldUpdate|}() => true;
    public override Element Render() => TextBlock(Props.Name);
}

class WithValueProps : Component<int>
{
    protected internal override bool {|#1:ShouldUpdate|}() => false;
    public override Element Render() => TextBlock(Props.ToString());
}

class Fine : Component<P>
{
    protected internal override bool ShouldUpdate(P? oldProps, P? newProps) => true;
    public override Element Render() => TextBlock(Props.Name);
}",
        ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        ExpectedDiagnostics =
        {
            // A value type takes no '?': ShouldUpdate(TProps?, TProps?) on an unconstrained TProps is (int, int).
            new DiagnosticResult(RenderPurityAnalyzer.DeadShouldUpdateId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .WithLocation(0).WithArguments("WithProps", "P", "P?", "Override"),
            new DiagnosticResult(RenderPurityAnalyzer.DeadShouldUpdateId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .WithLocation(1).WithArguments("WithValueProps", "int", "int", "Override"),
        },
    }.RunAsync(TestContext.Current.CancellationToken);

    // ────────────────────────────────────────────────────────────
    // REACTOR_STATE_007 — local written by a handler, read during render
    // ────────────────────────────────────────────────────────────

    [Fact]
    public Task Local_Written_By_A_Handler_And_Read_During_Render_Flags() => Verify(@"
class Counter : Component
{
    public override Element Render()
    {
        int count = 0;
        var (value, setValue) = UseState(0);
        var items = new List<string>();
        return VStack(
            Button($""{count} {value} {items.Count}"", () => {|REACTOR_STATE_007:count|}++),
            Button(""value"", () => {|REACTOR_STATE_007:value|} = 5),
            Button(""add"", () => {|REACTOR_STATE_007:items|}.Add(""x"")),
            Memo(ctx =>
            {
                var text = """";
                return VStack(TextBlock(text), Button(""y"", () => {|REACTOR_STATE_007:text|} = ""y""));
            }));
    }
}

static class Helpers
{
    public static Element Toggle()
    {
        bool on = false;
        return RenderEachTime(ctx => Button(on ? ""on"" : ""off"", () => {|REACTOR_STATE_007:on|} = !on));
    }
}");

    [Fact]
    public Task Assigning_A_Hook_Value_Local_Points_To_Its_Setter() => new CSharpAnalyzerTest<RenderPurityAnalyzer, DefaultVerifier>
    {
        TestCode = Stubs + @"
class Counter : Component
{
    public override Element Render()
    {
        int count = 0;
        var (value, setValue) = UseState(0);
        return Button($""{count} {value}"", () => { {|#0:count|}++; {|#1:value|} = 5; });
    }
}

static class Helpers
{
    public static Element Toggle()
    {
        bool on = false;
        return RenderEachTime(ctx => Button(on ? ""on"" : ""off"", () => {|#2:on|} = !on));
    }
}",
        ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        ExpectedDiagnostics =
        {
            new DiagnosticResult(RenderPurityAnalyzer.CapturedLocalWriteId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .WithLocation(0).WithArguments("count", "Changing it doesn't re-render, and the next render starts again from its initial value.", "Keep it in UseState, or in UseRef if it shouldn't affect the output"),
            new DiagnosticResult(RenderPurityAnalyzer.CapturedLocalWriteId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .WithLocation(1).WithArguments("value", "Changing it doesn't re-render, and the next render starts again from its initial value.", "It holds a hook's current value, so call 'setValue' instead"),
            // Captured from outside the render function: it keeps its value, but nothing re-renders.
            new DiagnosticResult(RenderPurityAnalyzer.CapturedLocalWriteId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .WithLocation(2).WithArguments("on", "Changing it doesn't schedule a render, so the output only catches up when something else re-renders it.", "Keep it in UseState, or in UseRef if it shouldn't affect the output"),
        },
    }.RunAsync(TestContext.Current.CancellationToken);

    [Fact]
    public Task Locals_Read_Only_In_Handlers_Or_Written_Synchronously_Do_Not_Flag() => Verify(@"
record P(List<string> Items);

class Form : Component<P>
{
    public override Element Render()
    {
        string draft = """";
        int total = 0;
        var doubled = new[] { 1, 2 }.Select(x => { total += x; return x * 2; }).ToList();
        int sum = 0;
        doubled.ForEach(x => sum += x);
        var opacity = 1.0;
        AnimationScope.WithAnimation(null, () => opacity = 0.5);
        var scale = 1.0;
        Animation.Animate(0, () => scale = 2.0);
        var items = Props.Items;
        return VStack(
            TextBlock($""{total} {sum} {opacity} {scale} {doubled.Count}""),
            Button(""edit"", () => draft = ""typed""),
            Button(""save"", () => System.Console.WriteLine(draft)),
            Button(""local"", () => { var mine = 0; mine++; System.Console.WriteLine(mine); }),
            ForEach(items, item => TextBlock(item)));
    }
}");

    // ────────────────────────────────────────────────────────────
    // Timing and ownership edge cases (review round 1)
    // ────────────────────────────────────────────────────────────

    [Fact]
    public Task Setter_Only_Covers_A_Write_It_Always_Follows_From_The_Same_Owner() => Verify(@"
class Panel : Component
{
    int {|REACTOR_STATE_005:_branch|};
    int {|REACTOR_STATE_005:_inline|};
    int _animated;
    int _discarded;
    int _deferred;
    int {|REACTOR_STATE_005:_cleanup|};
    int {|REACTOR_STATE_005:_noop|};
    int {|REACTOR_STATE_005:_constant|};
    int _dispatched;

    public override Element Render()
    {
        var (tick, setTick) = UseState(0);
        var (_, refresh) = UseReducer(0);
        var (_, dispatch) = UseReducer<int, int>((n, delta) => n + delta, 0);
        bool flag = tick > 0;
        UseEffect(() => () => _cleanup = 0);
        return VStack(
            TextBlock($""{_branch} {_inline} {_animated} {_discarded} {_deferred} {_cleanup} {_noop} {_constant} {_dispatched}""),
            // Setting the current value, or a constant after the first click, schedules nothing.
            Button(""noop"", () => { _noop++; setTick(tick); }),
            Button(""constant"", () => { _constant++; setTick(5); }),
            // A reducer action, not the next state: it changes the state every time.
            Button(""dispatch"", () => { _dispatched++; dispatch(1); }),
            // The setter runs on only one branch after the write.
            Button(""branch"", () => { _branch++; if (flag) setTick(1); }),
            // A callback that runs on the spot, then the component's setter.
            Button(""animated"", () => { AnimationScope.WithAnimation(null, () => _animated++); setTick(tick + 2); }),
            // The value half is discarded, but the setter still re-renders this component.
            Button(""discarded"", () => { _discarded++; refresh(n => n + 1); }),
            // Declared but never invoked here: nothing says when it runs.
            Button(""deferred"", () => { Action later = () => _deferred++; }),
            // An inline render function's own setter re-renders only that function.
            Memo(ctx =>
            {
                var (inner, setInner) = ctx.UseState(0);
                return Button($""{inner}"", () => { _inline++; setInner(inner + 1); });
            }));
    }
}");

    [Fact]
    public Task UseMemo_Factories_Run_During_Render() => Verify(@"
static class Settings
{
    public static string Title = ""App"";
    public static void Load() => Title = ""Loaded"";
}

class Header : Component
{
    Action? _onSave;

    public override Element Render()
    {
        var save = UseMemo(() => { _onSave = () => { }; return _onSave; });
        var title = UseMemo(() => {|REACTOR_STATE_004:Settings.Title|});
        return Button(title + (_onSave is null), save);
    }
}");

    [Fact]
    public Task Shared_Mutation_Respects_Exits_Generic_Statics_Getters_And_Inline_Owners() => Verify(@"
static class Store
{
    public static readonly Cart[] Carts = { new Cart() };
    public static List<string> Fresh => new();
    public static readonly List<string> Log = new();
}

static class Store<T> { public static readonly List<string> Items = new(); }

class Header : Component
{
    public override Element Render() => VStack(
        TextBlock({|REACTOR_STATE_004:Store.Carts|}[0]?.Owner ?? """"),
        TextBlock(Store.Fresh.Count.ToString()),
        TextBlock(Store<int>.Items.Count.ToString()));
}

class Editor : Component
{
    public override Element Render()
    {
        var (tick, setTick) = UseState(0);
        bool flag = tick > 0;
        return VStack(
            // Header reads Owner, not Items.
            Button(""items"", () => { Store.Carts[0].Items.Add(""x""); setTick(1); }),
            // A fresh list per call: nothing shared changes.
            Button(""fresh"", () => { Store.Fresh.Add(""x""); setTick(2); }),
            // Store<string> is not the Store<int> Header reads.
            Button(""generic"", () => { Store<string>.Items.Add(""x""); setTick(3); }),
            // The setter can't run after this write.
            Button(""exit"", () => { if (flag) { Store.Carts[0].Owner = ""a""; return; } setTick(4); }),
            Button(""owner"", () => { {|REACTOR_STATE_003:Store.Carts[0].Owner = ""b""|}; setTick(5); }),
            // The parent's Render reads the log; this inline function's setter doesn't re-render it.
            Memo(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                return Button(""log"", () => { {|REACTOR_STATE_003:Store.Log.Add(""x"")|}; setN(n + 1); });
            }),
            TextBlock({|REACTOR_STATE_004:Store.Log|}.Count.ToString()));
    }
}");

    [Fact]
    public Task ShouldUpdate_Forwarding_And_Existing_Props_Overrides() => new CSharpAnalyzerTest<RenderPurityAnalyzer, DefaultVerifier>
    {
        TestCode = Stubs + @"
record P(string Name);

class Forwards : Component<P>
{
    protected internal override bool ShouldUpdate() => true;
    protected internal override bool ShouldUpdate(P? oldProps, P? newProps) => ShouldUpdate() || !Equals(oldProps, newProps);
    public override Element Render() => TextBlock(Props.Name);
}

class Both : Component<P>
{
    protected internal override bool {|#0:ShouldUpdate|}() => true;
    protected internal override bool ShouldUpdate(P? oldProps, P? newProps) => !Equals(oldProps, newProps);
    public override Element Render() => TextBlock(Props.Name);
}",
        ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        ExpectedDiagnostics =
        {
            new DiagnosticResult(RenderPurityAnalyzer.DeadShouldUpdateId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .WithLocation(0).WithArguments("Both", "P", "P?", "Move this logic into"),
        },
    }.RunAsync(TestContext.Current.CancellationToken);

    [Fact]
    public Task Round_Two_Timing_And_Setter_Cases() => Verify(@"
static class Settings
{
    public static string Title = ""App"";
    public static string Color = ""Red"";
    public static readonly List<string> Cart = new();
    public static void Load() { Title = ""Loaded""; Color = ""Blue""; }
}

static class Contexts { public static readonly Context<Cart> Cart = new(new Cart()); }

class Shop : Component
{
    public override Element Render() => TextBlock({|REACTOR_STATE_004:Settings.Cart|}.Count.ToString());
}

class Panel : Component
{
    int _count;
    int _stored;

    void Increment() => _stored++;

    public override Element Render()
    {
        // The setter's slot holds the mutated list itself: HOOKS_010's problem, not an unrelated setter.
        var (_, setCart) = UseState(Settings.Cart);
        var (total, setTotal) = UseState(0);
        var shared = UseContext(Contexts.Cart);
        var (_, setShared) = UseState(shared);
        // Stored, not called back.
        var later = UseRef<Action>(() => _stored++);
        var alsoLater = UseRef<Action>(Increment);
        // Stored render functions nothing renders here.
        Func<RenderContext, Element> render = ctx => TextBlock(Settings.Title);
        Func<Element> build = () => TextBlock(Settings.Title);
        return VStack(
            // nameof never reads the field.
            Button(nameof(_count) + _stored, () => _count++),
            Button(""cart"", () => { Settings.Cart.Add(""x""); setCart(Settings.Cart); }),
            // A count read off the list is its own slot, so this setter is unrelated.
            Button(""total"", () => { {|REACTOR_STATE_003:Settings.Cart.Add(""y"")|}; setTotal(Settings.Cart.Count); }),
            // The slot holds the context object itself.
            Button(""ctx"", () => { shared.Owner = ""z""; setShared(shared); }),
            // Resources runs its callback on the spot, during render.
            TextBlock(""x"").Resources(r => r.Set(""Bg"", {|REACTOR_STATE_004:Settings.Color|})));
    }
}");

    [Fact]
    public Task Base_ShouldUpdate_Call_Does_Not_Count_As_Forwarding() => Verify(@"
record P(string Name);

class BaseCall : Component<P>
{
    protected internal override bool {|REACTOR_STATE_008:ShouldUpdate|}() => true;
    protected internal override bool ShouldUpdate(P? oldProps, P? newProps) => base.ShouldUpdate() || !Equals(oldProps, newProps);
    public override Element Render() => TextBlock(Props.Name);
}");

    [Fact]
    public Task Round_Five_Edge_Cases() => Verify(@"
struct Point { public int X; }
class PanelProps { public Point Position; }
class Basket
{
    readonly List<string> _items = new();
    List<string> Snapshot => new(_items);
    public List<string> Items => Snapshot;
}
record Props(PanelProps Panel, Basket Basket);

static class Store { public static readonly List<string> Cart = new(); }

class Shop : Component
{
    public override Element Render() => TextBlock({|REACTOR_STATE_004:Store.Cart|}.Count.ToString());
}

class Editor : Component<Props>
{
    Cart {|REACTOR_STATE_005:_cart|} = new();
    Point {|REACTOR_STATE_005:_point|};
    int {|REACTOR_STATE_005:_conditional|};
    int _memoOnly;
    int {|REACTOR_STATE_005:_shared|};

    public override Element Render()
    {
        var (_, setCart) = UseState(Store.Cart);
        var (clicks, setClicks) = UseState(0);
        bool flag = clicks > 0;
        var labels = new[] { ""A"" };
        return VStack(
            TextBlock($""{_cart.Items.Count} {_point.X} {_conditional} {_shared} {labels[0]}""),
            // A struct in a field on the props object is the parent's storage.
            Button(""pos"", () => {|REACTOR_STATE_002:Props.Panel.Position.X = 3|}),
            // A getter that forwards to a copying property hands back a fresh list.
            Button(""basket"", () => Props.Basket.Items.Add(""x"")),
            // The first setter passes the cart back; the second one is unrelated.
            Button(""cart"", () => { {|REACTOR_STATE_003:Store.Cart.Add(""x"")|}; setCart(Store.Cart); setClicks(clicks + 1); }),
            // A nested collection on a field, and a struct field's member, with no setter.
            Button(""nested"", () => _cart.Items.Add(""x"")),
            Button(""point"", () => _point.X++),
            // The setter inside the synchronous callback is conditional.
            Button(""cond"", () => { _conditional++; AnimationScope.WithAnimation(null, () => { if (flag) setClicks(clicks + 1); }); }),
            // An indexed write to a fresh local.
            Button(""label"", () => {|REACTOR_STATE_007:labels|}[0] = ""B""),
            Memo(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                return VStack(
                    // Read only here, and this function's own setter follows the write.
                    TextBlock($""{_memoOnly} {_shared} {n}""),
                    Button(""m"", () => { _memoOnly++; setN(n + 1); }),
                    // Also read by the class's Render, which setN doesn't re-render.
                    Button(""s"", () => { _shared++; setN(n + 1); }));
            }));
    }
}");

    [Fact]
    public Task ShouldUpdate_Forwarding_Is_Checked_On_The_Override_That_Runs() => Verify(@"
record P(string Name);

class Base : Component<P>
{
    protected internal override bool ShouldUpdate(P? oldProps, P? newProps) => ShouldUpdate() || !Equals(oldProps, newProps);
    public override Element Render() => TextBlock(Props.Name);
}

// The props-aware override here doesn't reach Base's, so this parameterless one never runs.
class Hides : Base
{
    protected internal override bool {|REACTOR_STATE_008:ShouldUpdate|}() => true;
    protected internal override bool ShouldUpdate(P? oldProps, P? newProps) => !Equals(oldProps, newProps);
}

// This one calls base, which calls ShouldUpdate().
class Chains : Base
{
    protected internal override bool ShouldUpdate() => true;
    protected internal override bool ShouldUpdate(P? oldProps, P? newProps) => base.ShouldUpdate(oldProps, newProps);
}");

    [Fact]
    public Task Round_Six_Field_And_Local_Cases() => Verify(@"
class Panel : Component
{
    Cart _cart = new();
    int {|REACTOR_STATE_005:_memoCount|};
    int _eachCount;
    int {|REACTOR_STATE_005:_fromEvent|};
    int {|REACTOR_STATE_005:_later|};
    int _counter;

    public Panel(Source source) { source.Changed += OnChanged; }
    void OnChanged(object? sender, EventArgs e) => _fromEvent++;

    public override Element Render()
    {
        var (tick, setTick) = UseState(0);
        var log = new List<string>();
        log.Add(""initial"");
        return VStack(
            // Only Owner is shown, and the handler only touches Items.
            TextBlock(_cart.Owner + _fromEvent + _later),
            Button(""items"", () => _cart.Items.Add(""x"")),
            // A Memo with unchanged deps skips the render the class setter triggers.
            Memo(ctx => TextBlock(_memoCount.ToString())),
            Button(""memo"", () => { _memoCount++; setTick(tick + 1); }),
            // RenderEachTime re-runs with the class, so the class setter covers it.
            RenderEachTime(ctx => TextBlock(_eachCount.ToString())),
            Button(""each"", () => { _eachCount++; setTick(tick + 1); }),
            // The async callback's write lands after the setter has run.
            Button(""async"", () => { AnimationScope.WithAnimation(null, async () => { await System.Threading.Tasks.Task.Yield(); _later++; }); setTick(tick + 1); }),
            // Writes the new object's field, not this one's.
            Button(""other"", () => { var other = new Panel(new Source()) { _counter = 1 }; }),
            TextBlock(_counter.ToString()),
            // Seeded during render, written by a handler, but render never shows it.
            Button(""record"", () => log.Add(""click"")));
    }
}");

    [Fact]
    public Task Round_Six_Shared_And_Props_Cases() => Verify(@"
static class Store
{
    public static readonly List<string> Cart = new();
    public static int nextId;
    public static readonly int FirstId = ++nextId;
}
record Props(List<string> Items);

class Shop : Component
{
    public override Element Render() => VStack(
        TextBlock({|REACTOR_STATE_004:Store.Cart|}.Count.ToString()),
        // nextId only changes in a static initializer.
        TextBlock(Store.nextId.ToString()));
}

class Editor : Component<Props>
{
    public override Element Render()
    {
        var (count, dispatch) = UseReducer<int, List<string>>((n, _) => n + 1, 0);
        var (tick, setTick) = UseState(0);
        return VStack(
            // A reducer action, not the next state: dispatch updates the int slot, so this is unrelated.
            Button(""dispatch"", () => { {|REACTOR_STATE_003:Store.Cart.Add(""x"")|}; dispatch(Store.Cart); }),
            // A reference cast is still the parent's list.
            Button(""cast"", () => {|REACTOR_STATE_002:((IList<string>)Props.Items).Add(""x"")|}),
            Button(""own"", () => { {|REACTOR_STATE_003:Store.Cart.Add(""y"")|}; setTick(tick + 1); }));
    }
}

class Mine : Component
{
    static readonly List<string> Items = new();

    // The only reader is a RenderEachTime the class setter rebuilds, so no other component is stale.
    public override Element Render()
    {
        var (tick, setTick) = UseState(0);
        return VStack(
            RenderEachTime(ctx => TextBlock({|REACTOR_STATE_004:Items|}.Count.ToString())),
            Button(""add"", () => { Items.Add(""z""); setTick(tick + 1); }));
    }
}");

    [Fact]
    public Task ShouldUpdate_Forwarding_Matches_The_Props_Overload_Only() => Verify(@"
class IntBase : Component<string>
{
    protected internal virtual bool ShouldUpdate(int a, int b) => false;
    public override Element Render() => TextBlock(Props);
}

class Derived : IntBase
{
    // Forwards from the (int, int) overload, which the reconciler never calls.
    protected internal override bool {|REACTOR_STATE_008:ShouldUpdate|}() => true;
    protected internal override bool ShouldUpdate(int a, int b) => ShouldUpdate();
}");

    [Fact]
    public Task Round_Seven_Cases() => Verify(@"
struct Point { public int X; }
class Shelf { public Point Position; public List<string> Items { get; } = new(); }
class Wrapper
{
    public List<string> Items = new();
    public static implicit operator List<string>(Wrapper w) => new(w.Items);
}
record Props(Wrapper Wrapped);

class Panel : Component<Props>
{
    int _two;
    int {|REACTOR_STATE_005:_keyed|};
    int {|REACTOR_STATE_005:_switched|};
    int _broken;
    Shelf {|REACTOR_STATE_005:_shelf|} = new();
    Cart _cart = new();
    int _count;
    Panel? _other;

    void Increment() => _count++;
    void OnAdd() => _cart.Items.Add(""x"");

    public override Element Render()
    {
        var (tick, setTick) = UseState(0);
        // An implicit user-defined conversion builds a new list.
        List<string> copy = Props.Wrapped;
        return VStack(
            TextBlock($""{_two} {_switched} {_broken} {_shelf.Position.X} {_cart.Owner} {_count}""),
            Memo(""fixed"", () => TextBlock(_keyed.ToString())),
            Memo(ctx =>
            {
                var (inner, setInner) = ctx.UseState(0);
                // The second setter refreshes the class's Render.
                return Button(""two"", () => { _two++; setInner(inner + 1); setTick(tick + 1); });
            }),
            // The keyed Memo skips its factory while the key is unchanged.
            Button(""keyed"", () => { _keyed++; setTick(tick + 1); }),
            // A return in this case skips the setter after the switch.
            Button(""switch"", () => { switch (tick) { case 0: _switched++; return; } setTick(tick + 1); }),
            // A break leaves the loop, and the setter after it still runs.
            Button(""break"", () => { for (var i = 0; i < 3; i++) { _broken++; break; } setTick(tick + 1); }),
            // The struct field keeps its name in the path, so this matches Position.X.
            Button(""shelf"", () => _shelf.Position.X++),
            // Only Items changes; render shows Owner.
            Button(""add"", OnAdd),
            // Another instance's method.
            Button(""other"", _other!.Increment),
            Button(""copy"", () => copy.Add(""x"")));
    }
}");

    [Fact]
    public Task Round_Eight_Cases() => Verify(@"
class Panel : Component
{
    int _both;
    int _switched;
    int {|REACTOR_STATE_005:_oneArm|};
    int {|REACTOR_STATE_005:_continued|};
    int {|REACTOR_STATE_005:_lastIteration|};
    int _loopNoReturn;

    public override Element Render()
    {
        var (tick, setTick) = UseState(0);
        return VStack(
            TextBlock($""{_both} {_switched} {_oneArm} {_continued} {_lastIteration} {_loopNoReturn}""),
            // Every arm calls the setter.
            Button(""both"", () => { _both++; if (tick > 0) setTick(tick + 1); else setTick(tick + 2); }),
            Button(""switch"", () => { _switched++; switch (tick) { case 0: setTick(tick + 2); break; default: setTick(tick + 1); break; } }),
            // Only one arm does.
            Button(""one"", () => { _oneArm++; if (tick > 0) setTick(tick + 1); else { } }),
            // The next iteration can return before the setter after the loop.
            Button(""continue"", () => { for (var i = 0; i < 3; i++) { if (i == 2) return; _continued++; continue; } setTick(tick + 1); }),
            Button(""last"", () => { foreach (var i in new[] { 1, 2 }) { if (i == 2) return; _lastIteration++; } setTick(tick + 1); }),
            // No iteration leaves the handler, so the setter after the loop always runs.
            Button(""loop"", () => { for (var i = 0; i < 3; i++) { _loopNoReturn++; continue; } setTick(tick + 1); }));
    }
}");
}