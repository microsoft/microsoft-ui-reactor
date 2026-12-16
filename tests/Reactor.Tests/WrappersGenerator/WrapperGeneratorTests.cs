using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.UI.Reactor.Wrappers.Generator;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.WrappersGenerator;

/// <summary>
/// Unit tests for <see cref="WrapperGenerator"/>. Drives the generator over an
/// in-memory compilation with stubbed WinUI types and asserts the emitted
/// wrapper source (the generated code is not compiled here — these tests pin
/// the shape of what the generator writes). The marker attribute is fully
/// qualified at each use site so it sits after the stub namespaces without a
/// misplaced <c>using</c>.
/// </summary>
public class WrapperGeneratorTests
{
    // Minimal WinUI shape: FrameworkElement / Control (the cutoff) / a control
    // with one property of each supported kind, a Content slot, a read-only
    // property (must be skipped), and a RoutedEventHandler event.
    private const string Stubs = @"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
    public delegate void RoutedEventHandler(object sender, object e);
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    public enum FakeMode { A, B }
    public class FakeControl : Microsoft.UI.Xaml.Controls.Control
    {
        public string Header { get; set; }
        public bool IsActive { get; set; }
        public int Count { get; set; }
        public double Ratio { get; set; }
        public FakeMode Mode { get; set; }
        public object Content { get; set; }
        public object CommandParameter { get; set; }
        public bool IsPressed { get; }   // read-only -> skipped
#pragma warning disable CS0067
        public event Microsoft.UI.Xaml.RoutedEventHandler Clicked;
#pragma warning restore CS0067
    }
}
";

    private static GeneratorDriverRunResult Run(string userSource)
    {
        var tpa = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
        var refs = tpa.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();

        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = CSharpCompilation.Create(
            "WrapperTests",
            new[] { CSharpSyntaxTree.ParseText(userSource, parse) },
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: new[] { new WrapperGenerator().AsSourceGenerator() },
            parseOptions: parse);

        return driver.RunGenerators(compilation).GetRunResult();
    }

    private static string WrapperFor(GeneratorDriverRunResult result, string elementName) =>
        result.GeneratedTrees
            .Single(t => t.FilePath.EndsWith($"{elementName}.Wrapper.g.cs", StringComparison.Ordinal))
            .GetText().ToString();

    private static string DescriptorFor(GeneratorDriverRunResult result, string elementName) =>
        result.GeneratedTrees
            .Single(t => t.FilePath.EndsWith($"{elementName}.Descriptor.g.cs", StringComparison.Ordinal))
            .GetText().ToString();

    [Fact]
    public void DescriptorOnly_Mode_Emits_Descriptor_And_Registration_Without_Props_Or_Factory()
    {
        // Spec 058 §15 (P5) — the descriptor-only ("attach") mode generates ONLY
        // the ControlDescriptor + Pattern-A registration against an existing,
        // author-written record (which keeps its own props + factory). It is
        // RECORD-DRIVEN: only control members the record actually declares are
        // mapped. It must NOT emit init-properties, a Setters property, or a
        // factory method.
        var result = Run(Stubs + @"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(App.FakeControl))]
public partial record FakeControlElement : Microsoft.UI.Reactor.Core.Element
{
    public string? Header { get; init; }
    public Microsoft.UI.Reactor.Core.Element? Content { get; init; }
    public System.Action? OnClicked { get; init; }
    public System.Action<App.FakeControl>[] Setters { get; init; } = System.Array.Empty<System.Action<App.FakeControl>>();
}
");
        var src = DescriptorFor(result, "FakeControlElement");

        // Opens the partial WITHOUT redeclaring the base (the existing record owns it).
        Assert.DoesNotContain("partial record FakeControlElement : global::Microsoft.UI.Reactor.Core.Element", src);

        // The descriptor + self-registration ARE emitted, referencing existing members.
        Assert.Contains("public static readonly global::Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<FakeControlElement, global::App.FakeControl> Descriptor", src);
        Assert.Contains("GetSetters = static e => e.Setters,", src);
        Assert.Contains("static e => e.Header", src);
        Assert.Contains("c.Header = v", src);
        // RegisterControlAssembly is NOT emitted in descriptor-only mode (built-in
        // targets already have XAML metadata; the call is unsafe headless).
        Assert.DoesNotContain("RegisterControlAssembly", src);
        Assert.Contains("ControlRegistry.Register<FakeControlElement, global::App.FakeControl>", src);
        Assert.Contains("new global::Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.DescriptorHandler<FakeControlElement, global::App.FakeControl>(Descriptor)", src);

        // Content slot references the control's content property name on BOTH sides
        // (the record declares `Content`, which matches FakeControl.Content).
        Assert.Contains("GetChild: static e => e.Content,", src);

        // Record-driven: a control member the record did NOT declare (IsActive,
        // Count, Ratio, Mode) is NOT mapped.
        Assert.DoesNotContain("e.IsActive", src);
        Assert.DoesNotContain("e.Count", src);
        Assert.DoesNotContain("e.Ratio", src);

        // The declared event IS wired (record declares OnClicked).
        Assert.Contains("HandCodedEvent<__EventPayload", src);
        Assert.Contains("live.OnClicked?.Invoke();", src);

        // NO init-property declarations, NO Setters declaration, NO factory.
        Assert.DoesNotContain("{ get; init; }", src);
        Assert.DoesNotContain("public static FakeControlElement FakeControl(", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Interface_Typed_Reference_Prop_Is_Surfaced_But_Collection_Interface_Is_Excluded()
    {
        // Spec 058 §15 (P5.14 follow-up) — a plain data interface (INumberFormatter2,
        // ICommand, …) is a valid raw nullable one-way value and IS surfaced. Only
        // delegates/arrays/templates/UIElement-content and *collection* interfaces
        // (anything implementing IEnumerable) stay excluded.
        var result = Run(@"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
    public interface IFormatter {}
    public class Fmt : Control
    {
        public IFormatter Formatter { get; set; }
        public System.Collections.IEnumerable Bag { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Microsoft.UI.Xaml.Controls.Fmt))]
public partial record FmtElement : Microsoft.UI.Reactor.Core.Element
{
    public Microsoft.UI.Xaml.Controls.IFormatter? Formatter { get; init; }
    public System.Collections.IEnumerable? Bag { get; init; }
    public System.Action<Microsoft.UI.Xaml.Controls.Fmt>[] Setters { get; init; } = System.Array.Empty<System.Action<Microsoft.UI.Xaml.Controls.Fmt>>();
}
");
        var src = DescriptorFor(result, "FmtElement");

        // The interface-typed value prop is surfaced (NOT silently dropped),
        // mapped as a nullable one-way value written when non-null.
        Assert.Contains("c.Formatter = v", src);
        Assert.Contains("static e => e.Formatter is not null", src);

        // The collection interface (IEnumerable) is still excluded — a raw
        // collection write is not a declarative value prop.
        Assert.DoesNotContain("c.Bag", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapConvert_Surfaces_Struct_Through_Scalar_Via_Single_Arg_Ctor()
    {
        // Spec 058 §15 (P5.2) — [WrapConvert] surfaces a struct-typed control
        // property (here a CornerRadius-like struct with a single double ctor)
        // through an ergonomic `double?` element prop, written via the struct's
        // single-argument constructor. The element value type is inferred from
        // the ctor parameter. General (works in normal generation mode too).
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
    public struct FakeCorner { public FakeCorner(double uniform) {} public FakeCorner(double a, double b, double c, double d) {} }
    public class CornerCtl : Control
    {
        public FakeCorner Corner { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Microsoft.UI.Xaml.Controls.CornerCtl))]
[Microsoft.UI.Reactor.Wrappers.WrapConvert(""Corner"")]
public partial record CornerElement;
");
        var src = WrapperFor(result, "CornerElement");

        // Element prop is the ctor parameter type (double?), NOT FakeCorner?.
        Assert.Contains("public double? Corner { get; init; }", src);
        Assert.DoesNotContain("FakeCorner? Corner", src);

        // The descriptor writes via the struct's single-arg ctor, as a skip-write
        // OneWayConditional over the scalar.
        Assert.Contains(".OneWayConditional<double>(static e => e.Corner!.Value, static (c, v) => c.Corner = new global::Microsoft.UI.Xaml.Controls.FakeCorner(v), static e => e.Corner.HasValue)", src);

        // Factory parameter is the ergonomic scalar.
        Assert.Contains("double? corner = default", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapManual_Emits_Customize_Hook_And_Excludes_Manual_Prop()
    {
        // Spec 058 §15 — [WrapManual] excludes a bespoke prop from auto-discovery
        // and routes the generated descriptor through an author-implemented
        // partial Customize hook (for composite/derived/method-based props the
        // generator can't infer).
        var result = Run(@"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
    public class Gizmo : Control
    {
        public string Label { get; set; }
        public string Mode { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Microsoft.UI.Xaml.Controls.Gizmo))]
[Microsoft.UI.Reactor.Wrappers.WrapManual(""Mode"")]
public partial record GizmoElement : Microsoft.UI.Reactor.Core.Element
{
    public string? Label { get; init; }
    public string? Mode { get; init; }
    public System.Action<Microsoft.UI.Xaml.Controls.Gizmo>[] Setters { get; init; } = System.Array.Empty<System.Action<Microsoft.UI.Xaml.Controls.Gizmo>>();
}
");
        var src = DescriptorFor(result, "GizmoElement");

        // The auto-mappable prop is still mapped...
        Assert.Contains("c.Label = v", src);
        // ...but the manual prop is NOT auto-mapped (no `c.Mode = v`).
        Assert.DoesNotContain("c.Mode", src);

        // The descriptor is routed through the Customize hook, and the partial
        // hook declaration is emitted for the author to implement.
        Assert.Contains("Customize(", src);
        Assert.Contains("new global::Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<GizmoElement", src);
        Assert.Contains("private static partial global::Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<GizmoElement, global::Microsoft.UI.Xaml.Controls.Gizmo> Customize(", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void DescriptorOnly_OneWay_Prop_With_Control_ChangedEvent_But_No_Callback_Is_Demoted_Not_Dropped()
    {
        // Spec 058 §15 (P5.4) — a prop the control auto-pairs to controlled (it has
        // a {Prop}Changed event, e.g. ProgressBar.Value via RangeBase.ValueChanged)
        // but whose record declares NO On{Prop}Changed callback must be emitted as
        // ONE-WAY, not dropped. Dropping would silently stop writing the prop.
        var result = Run(@"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
    public delegate void RangeChanged(object sender, object e);
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
    public class Bar : Control
    {
        public double Value { get; set; }
#pragma warning disable CS0067
        public event Microsoft.UI.Xaml.RangeChanged ValueChanged;
#pragma warning restore CS0067
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Microsoft.UI.Xaml.Controls.Bar))]
public partial record BarElement : Microsoft.UI.Reactor.Core.Element
{
    public double? Value { get; init; }
    public System.Action<Microsoft.UI.Xaml.Controls.Bar>[] Setters { get; init; } = System.Array.Empty<System.Action<Microsoft.UI.Xaml.Controls.Bar>>();
}
");
        var src = DescriptorFor(result, "BarElement");

        // Value is emitted ONE-WAY (conditional), NOT dropped, NOT controlled.
        Assert.Contains("c.Value = v", src);
        Assert.Contains(".OneWayConditional<double>(static e => e.Value!.Value", src);
        Assert.DoesNotContain(".Controlled<", src);
        Assert.DoesNotContain("ValueChanged +=", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Emits_Props_Content_Event_Factory_And_Registration()
    {
        var result = Run(Stubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.FakeControl), Exclude = new[] { ""CommandParameter"" })]
public partial record FakeControlElement;
");
        var src = WrapperFor(result, "FakeControlElement");

        // Element record + supported property kinds (nullable-backed).
        Assert.Contains("partial record FakeControlElement", src);
        Assert.Contains("public string? Header { get; init; }", src);
        Assert.Contains("public bool? IsActive { get; init; }", src);
        Assert.Contains("public int? Count { get; init; }", src);
        Assert.Contains("public double? Ratio { get; init; }", src);
        Assert.Contains("public global::App.FakeMode? Mode { get; init; }", src);

        // Content child slot + event callback.
        Assert.Contains("public global::Microsoft.UI.Reactor.Core.Element? Content", src);
        Assert.Contains("public global::System.Action? OnClicked", src);
        Assert.Contains("HandCodedEvent<__EventPayload", src);

        // Parameterized factory named after the control + self-registration.
        Assert.Contains("public static FakeControlElement FakeControl(", src);
        Assert.Contains("RegisterControlAssembly(typeof(global::App.FakeControl).Assembly)", src);
        Assert.Contains("ControlRegistry.Register<FakeControlElement, global::App.FakeControl>", src);

        // Excluded + read-only members are dropped.
        Assert.DoesNotContain("CommandParameter", src);
        Assert.DoesNotContain("IsPressed", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void AutoDiscover_False_Surfaces_Only_Included_Props()
    {
        var result = Run(Stubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.FakeControl), AutoDiscover = false, Include = new[] { ""Header"" })]
public partial record FakeControlElement;
");
        var src = WrapperFor(result, "FakeControlElement");

        Assert.Contains("public string? Header { get; init; }", src);
        Assert.DoesNotContain("IsActive", src);
        Assert.DoesNotContain("public int? Count", src);
        Assert.DoesNotContain("public double? Ratio", src);
    }

    [Fact]
    public void AuthorDeclared_Member_Is_Not_Regenerated()
    {
        var result = Run(Stubs + @"
#nullable enable
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.FakeControl), AutoDiscover = false, Include = new[] { ""Header"" })]
public partial record FakeControlElement
{
    public string? Header { get; init; }   // author override
}
");
        var src = WrapperFor(result, "FakeControlElement");

        // The generator must not emit a second Header property or its descriptor entry.
        Assert.DoesNotContain("Maps <c>FakeControl.Header</c>", src);
        Assert.DoesNotContain("c.Header = v", src);
    }

    [Fact]
    public void Invalid_Target_Reports_REACTORGEN001()
    {
        var result = Run(@"
public class NotAControl {}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(NotAControl))]
public partial record NotAControlElement;
");
        Assert.Contains(result.Diagnostics, d => d.Id == "REACTORGEN001");
    }

    [Fact]
    public void Paired_Value_And_ValueChanged_Emit_Controlled_Optional_Prop()
    {
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace Windows.Foundation
{
    public delegate void TypedEventHandler<TSender, TResult>(TSender sender, TResult args);
}
namespace App
{
    public class Rating : Microsoft.UI.Xaml.Controls.Control
    {
        public double Value { get; set; }
#pragma warning disable CS0067
        public event Windows.Foundation.TypedEventHandler<Rating, object> ValueChanged;
#pragma warning restore CS0067
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Rating))]
public partial record RatingElement;
");
        var src = WrapperFor(result, "RatingElement");

        // Controlled value ⇒ Optional<T> field + On{Prop}Changed callback.
        Assert.Contains("public global::Microsoft.UI.Reactor.Optional<double> Value { get; init; }", src);
        Assert.Contains("public global::System.Action<double>? OnValueChanged { get; init; }", src);

        // Wired via the public .Controlled entry (echo encapsulated), not OneWay.
        Assert.Contains(".Controlled<double,", src);
        Assert.Contains(".ValueChanged += (_, args) =>", src);
        Assert.Contains("if (owner.Active && owner.Reference.TryGetTarget(out var live)) h(live, args);", src);
        Assert.Contains("callback:    static e => e.OnValueChanged", src);
        Assert.Contains("readBack:    static c => c.Value", src);
        Assert.DoesNotContain("OneWayConditional<double>", src);

        // Factory exposes both the Optional value and the change callback.
        Assert.Contains("global::System.Action<double>? onValueChanged = null", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapControlled_Override_Binds_NonConventional_Change_Event()
    {
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
    public class RoutedEventArgs {}
    public delegate void RoutedEventHandler(object sender, RoutedEventArgs e);
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    public class Toggle : Microsoft.UI.Xaml.Controls.Control
    {
        public bool IsOn { get; set; }
#pragma warning disable CS0067
        public event Microsoft.UI.Xaml.RoutedEventHandler Toggled;
#pragma warning restore CS0067
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Toggle))]
[Microsoft.UI.Reactor.Wrappers.WrapControlled(""IsOn"", ChangedEvent = ""Toggled"")]
public partial record ToggleElement;
");
        var src = WrapperFor(result, "ToggleElement");

        // IsOn becomes controlled (Optional<bool> + callback), bound to Toggled.
        Assert.Contains("public global::Microsoft.UI.Reactor.Optional<bool> IsOn { get; init; }", src);
        Assert.Contains("public global::System.Action<bool>? OnIsOnChanged { get; init; }", src);
        Assert.Contains(".Controlled<bool,", src);
        Assert.Contains(".Toggled += (_, args) =>", src);
        Assert.Contains("if (owner.Active && owner.Reference.TryGetTarget(out var live)) h(live, args);", src);
        Assert.Contains("callback:    static e => e.OnIsOnChanged", src);
        Assert.Contains("readBack:    static c => c.IsOn", src);

        // The Toggled event is consumed by IsOn — NOT also emitted as a
        // fire-and-forget OnToggled callback, and IsOn is not one-way.
        Assert.DoesNotContain("OnToggled", src);
        Assert.DoesNotContain("OneWayConditional<bool>", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapControlled_Events_Binds_Multiple_Change_Events()
    {
        // Multi-event two-way (CheckBox/RadioButton-style): IsChecked is driven
        // by Checked + Unchecked, the value read back from the control property.
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
    public class RoutedEventArgs {}
    public delegate void RoutedEventHandler(object sender, RoutedEventArgs e);
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    public class Toggle : Microsoft.UI.Xaml.Controls.Control
    {
        public bool? IsChecked { get; set; }
#pragma warning disable CS0067
        public event Microsoft.UI.Xaml.RoutedEventHandler Checked;
        public event Microsoft.UI.Xaml.RoutedEventHandler Unchecked;
#pragma warning restore CS0067
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Toggle))]
[Microsoft.UI.Reactor.Wrappers.WrapControlled(""IsChecked"", Events = new[] { ""Checked"", ""Unchecked"" })]
public partial record ToggleElement;
");
        var src = WrapperFor(result, "ToggleElement");

        // bool? control prop is surfaced faithfully as Optional<bool?> tri-state.
        Assert.Contains("public global::Microsoft.UI.Reactor.Optional<bool?> IsChecked { get; init; }", src);
        Assert.Contains("public global::System.Action<bool?>? OnIsCheckedChanged { get; init; }", src);
        Assert.Contains(".Controlled<bool?,", src);

        // Both events wired to the shared handler in a multi-line subscribe block.
        Assert.Contains("subscribe:   static (c, h) =>", src);
        Assert.Contains(".Checked += (_, args) =>", src);
        Assert.Contains(".Unchecked += (_, args) =>", src);
        Assert.Equal(2, src.Split("if (owner.Active && owner.Reference.TryGetTarget(out var live)) h(live, args);").Length - 1);
        Assert.Contains("readBack:    static c => c.IsChecked", src);

        // Both events are consumed (no fire-and-forget OnChecked/OnUnchecked).
        Assert.DoesNotContain("OnChecked", src);
        Assert.DoesNotContain("OnUnchecked", src);
        Assert.DoesNotContain("OneWayConditional<bool?>", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Writable_Interface_Items_Emit_Observable_Collection_Setter()
    {
        var result = Run(Stubs + @"
namespace App
{
    public class DynamicItems : Microsoft.UI.Xaml.Controls.Control
    {
        public global::System.Collections.Generic.IList<object> Items { get; set; }
            = new global::System.Collections.Generic.List<object>();
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.DynamicItems))]
public partial record DynamicItemsElement;
");
        var src = WrapperFor(result, "DynamicItemsElement");
        Assert.Contains("SetCollection = static (c, items) => c.Items = items,", src);
        Assert.DoesNotContain("c.Items = v", src);
        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData("public Microsoft.UI.Xaml.Controls.ItemCollection Items { get; set; }")]
    [InlineData("public global::System.Collections.Generic.IList<string> Items { get; set; }")]
    [InlineData("public global::System.Collections.Generic.IList<object> Items { get; init; }")]
    [InlineData("public global::System.Collections.Generic.IList<object> Items { get; private set; }")]
    public void Incompatible_Items_Properties_Do_Not_Emit_Collection_Setter(string property)
    {
        var result = Run(Stubs + @"
namespace Microsoft.UI.Xaml.Controls
{
    public class ItemCollection : global::System.Collections.Generic.List<object> {}
}
namespace App
{
    public class RestrictedItems : Microsoft.UI.Xaml.Controls.Control
    {
        " + property + @"
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.RestrictedItems))]
public partial record RestrictedItemsElement;
");
        Assert.DoesNotContain("SetCollection =", WrapperFor(result, "RestrictedItemsElement"));
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Items_Control_Emit_ItemsHost_Strategy_And_Items_Slot()
    {
        // A control with a public `Items` of type ItemCollection
        // (ItemsControl-derived: ListBox/ComboBox/ListView/GridView) gets an
        // ItemsHost children strategy + an Items element slot, NOT a single-
        // content slot. Items is read-only on the control, so it must NOT be
        // mistaken for a settable value prop.
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
    public class ItemCollection : global::System.Collections.Generic.List<object> {}
    public class ItemsControl : Control
    {
        public ItemCollection Items { get; } = new ItemCollection();
    }
    public class MyList : ItemsControl
    {
        public int MaxRows { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Microsoft.UI.Xaml.Controls.MyList))]
public partial record MyListElement;
");
        var src = WrapperFor(result, "MyListElement");

        // Items element slot is an IReadOnlyList<object>, default empty.
        Assert.Contains("public global::System.Collections.Generic.IReadOnlyList<object> Items { get; init; }", src);

        // Descriptor uses the ItemsHost strategy, not SingleContent or Panel.
        Assert.Contains("Children = new global::Microsoft.UI.Reactor.Core.V1Protocol.ItemsHost<MyListElement,", src);
        Assert.Contains("GetItems:      static e => e.Items,", src);
        Assert.Contains("GetCollection: static c => c.Items),", src);
        Assert.DoesNotContain("SetCollection =", src);
        Assert.DoesNotContain("SingleContent", src);
        Assert.DoesNotContain("Panel<MyListElement", src);

        // The plain value prop (MaxRows) is still surfaced; Items is NOT a value prop.
        Assert.Contains("public int? MaxRows { get; init; }", src);

        // Factory takes params object[] items.
        Assert.Contains("params object[] items", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Exclude_Items_Suppresses_ItemsHost_Strategy()
    {
        // Spec 058 §15 — `Exclude = ["Items"]` opts a control out of the auto
        // ItemsHost (e.g. TokenizingTextBox manages its Items internally and throws
        // on direct Items.Clear()/Add()). No items slot, no ItemsHost, no params.
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
    public class ItemCollection : global::System.Collections.Generic.List<object> {}
    public class ItemsControl : Control { public ItemCollection Items { get; } = new ItemCollection(); }
    public class Tokenizer : ItemsControl { public string Text { get; set; } }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Microsoft.UI.Xaml.Controls.Tokenizer), Exclude = new[] { ""Items"" })]
public partial record TokenizerElement;
");
        var src = WrapperFor(result, "TokenizerElement");

        // No ItemsHost strategy, no Items slot, no params object[] items.
        Assert.DoesNotContain("ItemsHost", src);
        Assert.DoesNotContain("params object[] items", src);
        Assert.DoesNotContain("public global::System.Collections.Generic.IReadOnlyList<object> Items", src);
        // The plain value prop is still surfaced.
        Assert.Contains("public string? Text { get; init; }", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Panel_Children_Emit_Panel_Strategy_And_Children_Slot()
    {
        // A control with a public `Children` of type UIElementCollection
        // (StackPanel/Canvas/Grid-style) gets a Panel children strategy + a
        // Children element slot, NOT a single-content slot.
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class UIElementCollection {}
    public class Panel : Microsoft.UI.Xaml.FrameworkElement
    {
        public UIElementCollection Children { get; } = new UIElementCollection();
    }
    public class MyStack : Panel
    {
        public double Spacing { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Microsoft.UI.Xaml.Controls.MyStack))]
public partial record MyStackElement;
");
        var src = WrapperFor(result, "MyStackElement");

        // Children element slot is an IReadOnlyList<Element>, default empty.
        Assert.Contains("public global::System.Collections.Generic.IReadOnlyList<global::Microsoft.UI.Reactor.Core.Element> Children { get; init; }", src);

        // Descriptor uses the Panel children strategy, not SingleContent.
        Assert.Contains("Children = new global::Microsoft.UI.Reactor.Core.V1Protocol.Panel<MyStackElement,", src);
        Assert.Contains("GetChildren: static e => e.Children,", src);
        Assert.Contains("GetCollection: static c => c.Children),", src);
        Assert.DoesNotContain("SingleContent", src);

        // The plain value prop (Spacing) is still surfaced; Children is NOT a value prop.
        Assert.Contains("public double? Spacing { get; init; }", src);

        // Factory takes params children.
        Assert.Contains("params global::Microsoft.UI.Reactor.Core.Element[] children", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapPanelChildren_Wires_PerChild_And_AfterAll_Attached_Hooks()
    {
        // Spec 058 §15 (P5.19) — [WrapPanelChildren] wires the generated Panel
        // children strategy's per-child / two-pass attached-prop hook to a named
        // static method on the record, so attached-property panels (Grid, WrapGrid,
        // RelativePanel) need no hand-written strategy holder + Customize boilerplate.
        var result = Run(@"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class UIElementCollection {}
    public class Panel : Microsoft.UI.Xaml.FrameworkElement
    {
        public UIElementCollection Children { get; } = new UIElementCollection();
    }
    public class MyGrid : Panel {}
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Microsoft.UI.Xaml.Controls.MyGrid))]
[Microsoft.UI.Reactor.Wrappers.WrapPanelChildren(PerChild = ""ApplyAttached"")]
public partial record MyGridElement : Microsoft.UI.Reactor.Core.Element
{
    public System.Collections.Generic.IReadOnlyList<Microsoft.UI.Reactor.Core.Element> Children { get; init; }
    public System.Action<Microsoft.UI.Xaml.Controls.MyGrid>[] Setters { get; init; } = System.Array.Empty<System.Action<Microsoft.UI.Xaml.Controls.MyGrid>>();
    private static void ApplyAttached(Microsoft.UI.Xaml.Controls.MyGrid p, Microsoft.UI.Xaml.UIElement ui, Microsoft.UI.Reactor.Core.Element el) {}
}
");
        var src = DescriptorFor(result, "MyGridElement");

        // The Panel strategy is emitted with the per-child attached hook wired.
        Assert.Contains("Children = new global::Microsoft.UI.Reactor.Core.V1Protocol.Panel<MyGridElement,", src);
        Assert.Contains("PerChildAttached = ApplyAttached,", src);
        Assert.DoesNotContain("PerChildAttachedAfterAll", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapPanelChildren_AfterAll_Wires_TwoPass_Hook()
    {
        // The two-pass after-all hook (RelativePanel sibling-name resolution).
        var result = Run(@"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class UIElementCollection {}
    public class Panel : Microsoft.UI.Xaml.FrameworkElement
    {
        public UIElementCollection Children { get; } = new UIElementCollection();
    }
    public class MyRel : Panel {}
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Microsoft.UI.Xaml.Controls.MyRel))]
[Microsoft.UI.Reactor.Wrappers.WrapPanelChildren(AfterAll = ""ApplyAfterAll"")]
public partial record MyRelElement : Microsoft.UI.Reactor.Core.Element
{
    public System.Collections.Generic.IReadOnlyList<Microsoft.UI.Reactor.Core.Element> Children { get; init; }
    public System.Action<Microsoft.UI.Xaml.Controls.MyRel>[] Setters { get; init; } = System.Array.Empty<System.Action<Microsoft.UI.Xaml.Controls.MyRel>>();
    private static void ApplyAfterAll(Microsoft.UI.Xaml.Controls.MyRel p, System.Collections.Generic.IReadOnlyList<(Microsoft.UI.Xaml.UIElement, Microsoft.UI.Reactor.Core.Element)> pairs) {}
}
");
        var src = DescriptorFor(result, "MyRelElement");

        Assert.Contains("PerChildAttachedAfterAll = ApplyAfterAll,", src);
        Assert.DoesNotContain("PerChildAttached =", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void NonScalar_Struct_And_Reference_Props_Are_Nullable_OneWay()
    {
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public struct Thickness { }
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Media { public class Brush { } }
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    public class Fancy : Microsoft.UI.Xaml.Controls.Control
    {
        public Microsoft.UI.Xaml.Thickness Pad { get; set; }      // struct -> nullable one-way
        public Microsoft.UI.Xaml.Media.Brush Fill { get; set; }   // reference -> nullable one-way
        public Microsoft.UI.Xaml.UIElement Child { get; set; }    // UIElement -> element slot, never a value prop
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Fancy))]
public partial record FancyElement;
");
        var src = WrapperFor(result, "FancyElement");

        // Value-type struct → nullable one-way, written via .Value.
        Assert.Contains("public global::Microsoft.UI.Xaml.Thickness? Pad { get; init; }", src);
        Assert.Contains(".OneWayConditional<global::Microsoft.UI.Xaml.Thickness>(static e => e.Pad!.Value, static (c, v) => c.Pad = v, static e => e.Pad.HasValue)", src);

        // Reference type → nullable one-way, written when non-null.
        Assert.Contains("public global::Microsoft.UI.Xaml.Media.Brush? Fill { get; init; }", src);
        Assert.Contains(".OneWayConditional<global::Microsoft.UI.Xaml.Media.Brush>(static e => e.Fill!, static (c, v) => c.Fill = v, static e => e.Fill is not null)", src);

        // UIElement-derived props are NOT surfaced as raw value props; they become element slots (#1797).
        Assert.DoesNotContain("c.Child = v", src);
        Assert.DoesNotContain("UIElement? Child", src);
        Assert.Contains("public global::Microsoft.UI.Reactor.Core.Element? Child { get; init; }", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapAlias_Surfaces_Control_Prop_Under_Friendly_Name()
    {
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    public class Range : Microsoft.UI.Xaml.Controls.Control
    {
        public double Minimum { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Range))]
[Microsoft.UI.Reactor.Wrappers.WrapAlias(""Min"", ""Minimum"")]
public partial record RangeElement;
");
        var src = WrapperFor(result, "RangeElement");

        // Element field + factory use the friendly name…
        Assert.Contains("public double? Min { get; init; }", src);
        Assert.Contains("double? min = default", src);
        // …while the descriptor reads/writes the real control property.
        Assert.Contains("static e => e.Min!.Value, static (c, v) => c.Minimum = v, static e => e.Min.HasValue", src);
        // The control property name is NOT surfaced verbatim.
        Assert.DoesNotContain("public double? Minimum", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void TypedEventHandler_FireAndForget_Event_Auto_Surfaces_Whole_Args()
    {
        // A typed event (TypedEventHandler<S,A>) now AUTO-surfaces its whole args as
        // Action<A> with no [WrapEvent] needed — A is meaningful (not object).
        var result = Run(@"
namespace Windows.Foundation { public delegate void TypedEventHandler<TSender, TResult>(TSender sender, TResult args); }
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    public sealed class TabsArgs { }
    public class Tabs : Microsoft.UI.Xaml.Controls.Control
    {
#pragma warning disable CS0067
        public event Windows.Foundation.TypedEventHandler<Tabs, App.TabsArgs> TabClosed;
#pragma warning restore CS0067
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Tabs))]
public partial record TabsElement;
");
        var src = WrapperFor(result, "TabsElement");

        // Auto whole-args: Action<TabsArgs>, trampoline invokes with the args object.
        Assert.Contains("public global::System.Action<global::App.TabsArgs>? OnTabClosed { get; init; }", src);
        Assert.Contains("HandCodedEvent<__EventPayload, global::System.Action<global::App.Tabs, global::App.TabsArgs>>", src);
        Assert.Contains("live.OnTabClosed?.Invoke(args)", src);
        Assert.Contains(".TabClosed += (_, args) =>", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void EventHandlerOfT_Auto_Surfaces_Whole_Args_And_Object_Is_Skipped()
    {
        // System.EventHandler<A> with meaningful A auto-surfaces as Action<A> (no
        // [WrapEvent]); EventHandler<object> has uninteresting args and is skipped.
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    public sealed class OpenedArgs { }
    public class Combo : Microsoft.UI.Xaml.Controls.Control
    {
#pragma warning disable CS0067
        public event System.EventHandler<App.OpenedArgs> Opened;
        public event System.EventHandler<object> Pinged;
#pragma warning restore CS0067
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Combo))]
public partial record ComboElement;
");
        var src = WrapperFor(result, "ComboElement");

        // Meaningful args → auto Action<OpenedArgs>, trampoline passes the args.
        Assert.Contains("public global::System.Action<global::App.OpenedArgs>? OnOpened { get; init; }", src);
        Assert.Contains("live.OnOpened?.Invoke(args)", src);
        // object args → not surfaced at all.
        Assert.DoesNotContain("OnPinged", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapOneWay_Forces_OneWay_Despite_Changed_Event()
    {
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
    public delegate void RoutedEventHandler(object sender, object e);
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    public class Gauge : Microsoft.UI.Xaml.Controls.Control
    {
        public double Value { get; set; }
#pragma warning disable CS0067
        public event Microsoft.UI.Xaml.RoutedEventHandler ValueChanged;
#pragma warning restore CS0067
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Gauge), Exclude = new[] { ""ValueChanged"" })]
[Microsoft.UI.Reactor.Wrappers.WrapOneWay(""Value"")]
public partial record GaugeElement;
");
        var src = WrapperFor(result, "GaugeElement");

        // Value stays one-way (nullable), NOT controlled, despite ValueChanged.
        Assert.Contains("public double? Value { get; init; }", src);
        Assert.Contains(".OneWayConditional<double>(static e => e.Value!.Value", src);
        Assert.DoesNotContain(".Controlled<double,", src);
        Assert.DoesNotContain("OnValueChanged", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Nullable_TriState_Prop_Is_Optional_Backed()
    {
        // A bool? control prop is tri-state (true/false/null) — the spec-050
        // Optional<U?> primitive distinguishes "unset" from "set to null".
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Windows.Foundation { public delegate void TypedEventHandler<TSender, TResult>(TSender sender, TResult args); }
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    public sealed class PickedArgs { }
    public class TriPicker : Microsoft.UI.Xaml.Controls.Control
    {
        public bool? State { get; set; }                          // one-way nullable
        public int? Choice { get; set; }                          // controlled nullable (Choice + ChoiceChanged)
#pragma warning disable CS0067
        public event Windows.Foundation.TypedEventHandler<TriPicker, App.PickedArgs> ChoiceChanged;
#pragma warning restore CS0067
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.TriPicker))]
public partial record TriPickerElement;
");
        var src = WrapperFor(result, "TriPickerElement");

        // One-way nullable → Optional<bool?> element prop, Optional-gated write.
        Assert.Contains("public global::Microsoft.UI.Reactor.Optional<bool?> State { get; init; }", src);
        Assert.Contains(".OneWayConditional<bool?>(static e => e.State!.Value, static (c, v) => c.State = v, static e => e.State.HasValue)", src);

        // Controlled nullable → Optional<int?> + .Controlled<int?, …>.
        Assert.Contains("public global::Microsoft.UI.Reactor.Optional<int?> Choice { get; init; }", src);
        Assert.Contains(".Controlled<int?,", src);
        Assert.Contains("public global::System.Action<int?>? OnChoiceChanged { get; init; }", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void DpBacked_OneWay_Prop_Uses_Optional_With_ClearValue()
    {
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyProperty { }
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    public class Styled : Microsoft.UI.Xaml.Controls.Control
    {
        public static readonly Microsoft.UI.Xaml.DependencyProperty CaptionProperty = null!;
        public string Caption { get; set; }   // DP-backed → Optional + ClearValue
        public string Note { get; set; }       // no DP → nullable skip-write
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Styled))]
public partial record StyledElement;
");
        var src = WrapperFor(result, "StyledElement");

        // DP-backed → spec-050 Optional<T> + dp (Unset ⇒ ClearValue).
        Assert.Contains("public global::Microsoft.UI.Reactor.Optional<string> Caption { get; init; }", src);
        Assert.Contains(".OneWay<string>(static e => e.Caption, static (c, v) => c.Caption = v, global::App.Styled.CaptionProperty)", src);

        // No DP → unchanged nullable skip-write fallback.
        Assert.Contains("public string? Note { get; init; }", src);
        Assert.Contains(".OneWayConditional<string>(static e => e.Note!", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void ContentProperty_Attribute_Drives_Content_Slot()
    {
        // A [ContentProperty(Name="Child")] control (like Border) gets a single
        // content slot mapped to Child — not a hardcoded "Content".
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Markup
{
    [global::System.AttributeUsage(global::System.AttributeTargets.Class)]
    public sealed class ContentPropertyAttribute : global::System.Attribute { public string Name { get; set; } = """"; }
}
namespace App
{
    [global::Microsoft.UI.Xaml.Markup.ContentProperty(Name = ""Child"")]
    public class Frame : Microsoft.UI.Xaml.FrameworkElement
    {
        public Microsoft.UI.Xaml.UIElement Child { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Frame))]
public partial record FrameElement;
");
        var src = WrapperFor(result, "FrameElement");

        Assert.Contains("public global::Microsoft.UI.Reactor.Core.Element? Content { get; init; }", src);
        Assert.Contains("SetChild: static (c, ui) => c.Child = ui", src);
        Assert.Contains("GetCurrentChild = static c => c.Child as global::Microsoft.UI.Xaml.UIElement", src);
        Assert.Contains("global::Microsoft.UI.Reactor.Core.Element? content = null", src);
        // The UIElement content property is the content slot, never also an inferred slot.
        Assert.DoesNotContain("Element? Child", src);
        Assert.DoesNotContain("c.Child = __child", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapContent_Override_Picks_The_Content_Slot()
    {
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace App
{
    public class Holder : Microsoft.UI.Xaml.FrameworkElement
    {
        public Microsoft.UI.Xaml.UIElement Body { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Holder))]
[Microsoft.UI.Reactor.Wrappers.WrapContent(""Body"")]
public partial record HolderElement;
");
        var src = WrapperFor(result, "HolderElement");

        Assert.Contains("SetChild: static (c, ui) => c.Body = ui", src);
        Assert.Contains("GetCurrentChild = static c => c.Body as global::Microsoft.UI.Xaml.UIElement", src);
        Assert.DoesNotContain("Element? Body", src);
        Assert.DoesNotContain("c.Body = __child", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Aliasing_The_Content_Prop_Surfaces_It_As_A_Value()
    {
        // [WrapAlias("Label","Content")] means "treat Content as a Label value, not a
        // child slot". Content is `object`, so it surfaces as `object?` (full-wrapper
        // maps object → object?, accepting a string or any value) — not a child slot.
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Markup
{
    [global::System.AttributeUsage(global::System.AttributeTargets.Class)]
    public sealed class ContentPropertyAttribute : global::System.Attribute { public string Name { get; set; } = """"; }
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    [global::Microsoft.UI.Xaml.Markup.ContentProperty(Name = ""Content"")]
    public class Chk : Microsoft.UI.Xaml.Controls.Control
    {
        public object Content { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Chk))]
[Microsoft.UI.Reactor.Wrappers.WrapAlias(""Label"", ""Content"")]
public partial record ChkElement;
");
        var src = WrapperFor(result, "ChkElement");

        // Content (object) is surfaced as an `object?` Label value prop, not a child slot.
        Assert.Contains("public object? Label { get; init; }", src);
        Assert.Contains(".OneWayConditional<object>(static e => e.Label!, static (c, v) => c.Content = v, static e => e.Label is not null)", src);
        Assert.DoesNotContain("SingleContent", src);
        Assert.DoesNotContain("public global::Microsoft.UI.Reactor.Core.Element? Content", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Object_Value_Prop_Surfaces_As_Object_In_Full_Wrapper()
    {
        // A raw `object` value prop (ItemsSource/SuggestedItemsSource/CommandParameter/…)
        // surfaces as object? in full-wrapper mode, so a list or any value flows
        // declaratively — no imperative .OnMount escape hatch needed.
        var result = Run(@"
namespace Microsoft.UI.Xaml { public class DependencyObject {} public class UIElement : DependencyObject {} public class FrameworkElement : UIElement {} }
namespace Microsoft.UI.Xaml.Controls { public class Control : Microsoft.UI.Xaml.FrameworkElement {} }
namespace App { public class Picker : Microsoft.UI.Xaml.Controls.Control { public object Suggestions { get; set; } } }
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Picker))]
public partial record PickerElement;
");
        var src = WrapperFor(result, "PickerElement");

        Assert.Contains("public object? Suggestions { get; init; }", src);
        Assert.Contains(".OneWayConditional<object>(static e => e.Suggestions!, static (c, v) => c.Suggestions = v, static e => e.Suggestions is not null)", src);
        Assert.DoesNotContain("string? Suggestions", src);

        Assert.Empty(result.Diagnostics);
    }

    private static string PolymorphicFor(GeneratorDriverRunResult result, string elementName) =>
        result.GeneratedTrees
            .Single(t => t.FilePath.EndsWith($"{elementName}.Polymorphic.g.cs", StringComparison.Ordinal))
            .GetText().ToString();

    [Fact]
    public void WrapPolymorphic_Emits_Decorator_Handler_With_Resolver_Reconcile_And_Registration()
    {
        // Spec 058 §15 (P5.27) — [WrapPolymorphic] emits an IDecoratorElementHandler
        // (NOT a ControlDescriptor): Mount calls the Resolve method instead of
        // `new TControl()`; Update re-resolves and either patches in place via the
        // Reconcile method (when the runtime control type is unchanged) or rebuilds;
        // a Setters member is applied after Mount/Update; registration is a Pattern-A
        // cctor calling ControlRegistry.RegisterDecorator<TElement>.
        var result = Run(@"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    // Abstract base — not instantiable, so the descriptor path's `new TControl()`
    // could never work; the polymorphic path resolves a concrete subtype instead.
    public abstract class IconBase : Microsoft.UI.Xaml.FrameworkElement {}
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Microsoft.UI.Xaml.Controls.IconBase))]
[Microsoft.UI.Reactor.Wrappers.WrapPolymorphic(""Resolve"", Reconcile = ""Patch"")]
public partial record GlyphElement : Microsoft.UI.Reactor.Core.Element
{
    public System.Action<Microsoft.UI.Xaml.Controls.IconBase>[] Setters { get; init; } = System.Array.Empty<System.Action<Microsoft.UI.Xaml.Controls.IconBase>>();
    private static Microsoft.UI.Xaml.Controls.IconBase? Resolve(GlyphElement e) => null;
    private static bool Patch(GlyphElement o, GlyphElement n, Microsoft.UI.Xaml.Controls.IconBase c) => true;
}
");
        var src = PolymorphicFor(result, "GlyphElement");

        // A decorator handler is emitted — NOT a ControlDescriptor.
        Assert.Contains("private sealed class __PolymorphicHandler : global::Microsoft.UI.Reactor.Core.V1Protocol.IDecoratorElementHandler<GlyphElement>", src);
        Assert.DoesNotContain("ControlDescriptor<GlyphElement", src);

        // Mount resolves via the author's Resolve method (not `new TControl()`),
        // falls back to an empty TextBlock on null, tags + applies setters.
        Assert.Contains("var __c = GlyphElement.Resolve(element);", src);
        Assert.Contains("if (__c is null) return new global::Microsoft.UI.Xaml.Controls.TextBlock { Text = string.Empty };", src);
        Assert.DoesNotContain("new global::Microsoft.UI.Xaml.Controls.IconBase()", src);
        Assert.Contains("global::Microsoft.UI.Reactor.Core.Reconciler.ApplySetters(element.Setters, __c);", src);

        // Update re-resolves, rebuilds on type change OR when Reconcile returns false.
        Assert.Contains("var __fresh = GlyphElement.Resolve(newEl);", src);
        Assert.Contains("if (control is not global::Microsoft.UI.Xaml.Controls.IconBase __typed", src);
        Assert.Contains("|| __fresh.GetType() != __typed.GetType()", src);
        Assert.Contains("|| !GlyphElement.Patch(oldEl, newEl, __typed))", src);

        // Pattern-A registration via RegisterDecorator (decorator, not Register<E,C>).
        Assert.Contains("static GlyphElement()", src);
        Assert.Contains("global::Microsoft.UI.Reactor.Core.V1Protocol.ControlRegistry.RegisterDecorator<GlyphElement>(static () => new __PolymorphicHandler());", src);
        Assert.Contains("=> global::Microsoft.UI.Reactor.Core.V1Protocol.V1UnmountDisposition.CollectSelf;", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapPolymorphic_Without_Reconcile_Or_Setters_Omits_Patch_And_ApplySetters()
    {
        // Reconcile and Setters are both optional: with no Reconcile the same-type
        // arm never short-circuits to a rebuild (patch-less in-place reuse); with no
        // Setters member ApplySetters is not emitted. An explicit EmptySentinel
        // overrides the default empty-TextBlock placeholder.
        var result = Run(@"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public abstract class HostBase : Microsoft.UI.Xaml.FrameworkElement {}
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Microsoft.UI.Xaml.Controls.HostBase))]
[Microsoft.UI.Reactor.Wrappers.WrapPolymorphic(""Make"", EmptySentinel = ""Empty"")]
public partial record HostElement : Microsoft.UI.Reactor.Core.Element
{
    private static Microsoft.UI.Xaml.Controls.HostBase? Make(HostElement e) => null;
    private static Microsoft.UI.Xaml.UIElement Empty() => null!;
}
");
        var src = PolymorphicFor(result, "HostElement");

        // No Reconcile → the rebuild condition has no `|| !Patch(...)` clause.
        Assert.DoesNotContain("Patch", src);
        Assert.DoesNotContain("|| !HostElement.", src);
        // No Setters member → ApplySetters is not emitted.
        Assert.DoesNotContain("ApplySetters", src);
        // EmptySentinel override replaces the default empty TextBlock.
        Assert.Contains("if (__c is null) return HostElement.Empty();", src);
        Assert.DoesNotContain("new global::Microsoft.UI.Xaml.Controls.TextBlock", src);

        Assert.Empty(result.Diagnostics);
    }

    private static string DecoratorFor(GeneratorDriverRunResult result, string elementName) =>
        result.GeneratedTrees
            .Single(t => t.FilePath.EndsWith($"{elementName}.Decorator.g.cs", StringComparison.Ordinal))
            .GetText().ToString();

    [Fact]
    public void WrapDecorator_Emits_Monomorphic_Lifecycle_Handler_With_Create_Update_Unmount_And_Registration()
    {
        // Spec 058 §15 (P5.28) — [WrapDecorator] emits an IDecoratorElementHandler
        // (NOT a ControlDescriptor) for a monomorphic create-once / mutate-in-place
        // control: Mount calls Create + tags; Update casts the EXISTING control, runs
        // OnUpdate, re-tags, and returns the same instance (never re-creates); Unmount
        // runs OnUnmount then DetachReactorState + returns SkipPool; Pattern-A cctor
        // registers via RegisterDecorator.
        var result = Run(@"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Frame : Microsoft.UI.Xaml.FrameworkElement {}
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Microsoft.UI.Xaml.Controls.Frame))]
[Microsoft.UI.Reactor.Wrappers.WrapDecorator(""Make"", OnUpdate = ""Patch"", OnUnmount = ""Teardown"")]
public partial record PageElement : Microsoft.UI.Reactor.Core.Element
{
    private static Microsoft.UI.Xaml.Controls.Frame Make(PageElement e) => new Microsoft.UI.Xaml.Controls.Frame();
    private static void Patch(PageElement o, PageElement n, Microsoft.UI.Xaml.Controls.Frame c) {}
    private static void Teardown(Microsoft.UI.Xaml.Controls.Frame c) {}
}
");
        var src = DecoratorFor(result, "PageElement");

        // A decorator handler — NOT a ControlDescriptor.
        Assert.Contains("private sealed class __DecoratorHandler : global::Microsoft.UI.Reactor.Core.V1Protocol.IDecoratorElementHandler<PageElement>", src);
        Assert.DoesNotContain("ControlDescriptor<PageElement", src);

        // Mount creates via Create, tags, returns.
        Assert.Contains("var __c = PageElement.Make(element);", src);
        Assert.Contains("global::Microsoft.UI.Reactor.Core.Reconciler.SetElementTag(__c, element);", src);

        // Update casts the EXISTING control, runs OnUpdate in place, returns same control.
        Assert.Contains("var __c = (global::Microsoft.UI.Xaml.Controls.Frame)control;", src);
        Assert.Contains("PageElement.Patch(oldEl, newEl, __c);", src);
        Assert.DoesNotContain("PageElement.Make(newEl)", src); // never re-creates on update

        // Unmount runs OnUnmount, detaches, SkipPool (author-owned interop control).
        Assert.Contains("PageElement.Teardown(__c);", src);
        Assert.Contains("global::Microsoft.UI.Reactor.Core.Reconciler.DetachReactorState(__c);", src);
        Assert.Contains("return global::Microsoft.UI.Reactor.Core.V1Protocol.V1UnmountDisposition.SkipPool;", src);

        // Pattern-A registration via RegisterDecorator.
        Assert.Contains("static PageElement()", src);
        Assert.Contains("global::Microsoft.UI.Reactor.Core.V1Protocol.ControlRegistry.RegisterDecorator<PageElement>(static () => new __DecoratorHandler());", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapDecorator_Without_OnUpdate_Or_OnUnmount_Omits_Those_Calls()
    {
        // OnUpdate / OnUnmount are optional: Update just re-tags the existing control;
        // Unmount only DetachReactorState + SkipPool.
        var result = Run(@"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Microsoft.UI.Xaml.FrameworkElement))]
[Microsoft.UI.Reactor.Wrappers.WrapDecorator(""Make"")]
public partial record HostElement : Microsoft.UI.Reactor.Core.Element
{
    private static Microsoft.UI.Xaml.FrameworkElement Make(HostElement e) => null!;
}
");
        var src = DecoratorFor(result, "HostElement");

        // Mount creates via Make; Update casts + re-tags + returns the same control.
        Assert.Contains("var __c = HostElement.Make(element);", src);
        Assert.Contains("var __c = (global::Microsoft.UI.Xaml.FrameworkElement)control;", src);
        // No OnUpdate → no `(oldEl, newEl, __c)` in-place mutation call is emitted.
        Assert.DoesNotContain("(oldEl, newEl, __c)", src);
        // Unmount has only DetachReactorState + SkipPool (no OnUnmount teardown call).
        Assert.Contains("global::Microsoft.UI.Reactor.Core.Reconciler.DetachReactorState(__c);", src);
        Assert.Contains("return global::Microsoft.UI.Reactor.Core.V1Protocol.V1UnmountDisposition.SkipPool;", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapLifecycle_Factory_Wires_OnMount_And_OnUnmount()
    {
        // Spec 058 §15 (P5.30) — [WrapLifecycle] wires the named static methods
        // through the element's .OnMount/.OnUnmount modifiers in the generated
        // factory, so an imperative control auto-starts on mount / stops on unmount
        // with no call-site boilerplate.
        var result = Run(Stubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.FakeControl))]
[Microsoft.UI.Reactor.Wrappers.WrapLifecycle(""Start"", OnUnmounted = ""Stop"")]
public partial record FakeControlElement
{
    private static void Start(App.FakeControl c) { }
    private static void Stop(App.FakeControl c) { }
}
");
        var src = WrapperFor(result, "FakeControlElement");

        // Factory wraps `new() { ... }` with OnMountAdd + OnUnmountAdd static calls,
        // casting the FrameworkElement to the control type.
        Assert.Contains("global::Microsoft.UI.Reactor.ElementExtensions.OnMountAdd(", src);
        Assert.Contains("static __fe => Start((global::App.FakeControl)__fe)", src);
        Assert.Contains("global::Microsoft.UI.Reactor.ElementExtensions.OnUnmountAdd(", src);
        Assert.Contains("static __fe => Stop((global::App.FakeControl)__fe)", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapLifecycle_Without_OnUnmounted_Wires_Only_OnMount()
    {
        var result = Run(Stubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.FakeControl))]
[Microsoft.UI.Reactor.Wrappers.WrapLifecycle(""Start"")]
public partial record FakeControlElement
{
    private static void Start(App.FakeControl c) { }
}
");
        var src = WrapperFor(result, "FakeControlElement");

        Assert.Contains("global::Microsoft.UI.Reactor.ElementExtensions.OnMountAdd(", src);
        Assert.DoesNotContain("OnUnmountAdd", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Content_Slot_Narrower_Than_UIElement_Is_DownCast()
    {
        // The SingleContent strategy hands SetChild a UIElement?, but a content
        // property narrower than UIElement (e.g. LayoutTransformControl.Child :
        // FrameworkElement) needs a down-cast — otherwise CS0266. object/UIElement
        // content assign directly (see ContentProperty_Attribute_Drives_Content_Slot).
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Markup
{
    [global::System.AttributeUsage(global::System.AttributeTargets.Class)]
    public sealed class ContentPropertyAttribute : global::System.Attribute { public string Name { get; set; } = """"; }
}
namespace App
{
    [global::Microsoft.UI.Xaml.Markup.ContentProperty(Name = ""Child"")]
    public class Transformer : Microsoft.UI.Xaml.FrameworkElement
    {
        public Microsoft.UI.Xaml.FrameworkElement Child { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Transformer))]
public partial record TransformerElement;
");
        var src = WrapperFor(result, "TransformerElement");

        Assert.Contains("SetChild: static (c, ui) => c.Child = ui as global::Microsoft.UI.Xaml.FrameworkElement)", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void FullWrapper_ContentPresenter_Derived_Trims_FrameworkElement_Plumbing()
    {
        // A ContentPresenter/Panel-derived full wrapper surfaces only its OWN
        // members — the UIElement/FrameworkElement/ContentPresenter layout & input
        // plumbing (Width, AllowDrop, Background, …) is modeled by Reactor's generic
        // element modifiers, the same boundary Control-derived controls get via the
        // Control cutoff. The content slot is still discovered.
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement
    {
        public double Width { get; set; }
        public bool AllowDrop { get; set; }
    }
}
namespace Microsoft.UI.Xaml.Controls
{
    public class ContentPresenter : Microsoft.UI.Xaml.FrameworkElement
    {
        public object Content { get; set; }
        public object Background { get; set; }
    }
}
namespace App
{
    public class Constrained : Microsoft.UI.Xaml.Controls.ContentPresenter
    {
        public double ConstraintFactor { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Constrained))]
public partial record ConstrainedElement;
");
        var src = WrapperFor(result, "ConstrainedElement");

        // The control's own prop is surfaced; the content slot is discovered.
        Assert.Contains("ConstraintFactor", src);
        Assert.Contains("global::Microsoft.UI.Reactor.Core.Element? content = null", src);
        // FrameworkElement / ContentPresenter plumbing is NOT surfaced.
        Assert.DoesNotContain("Width", src);
        Assert.DoesNotContain("AllowDrop", src);
        Assert.DoesNotContain("Background", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void FullWrapper_Skips_Element_Base_Modifier_Props()
    {
        // A control that redeclares a prop whose name is already a generic element
        // modifier on the Reactor `Element` base (Padding, …) — some WCT panels/Grid
        // do — must NOT surface it: that would shadow the fluent modifier (CS0108)
        // and give two ways to set the same thing. Authors use the modifier instead.
        // (Relies on the real Reactor.Core.Element from the referenced assembly,
        // which exposes Padding/Width/Height/Margin/… as modifiers.)
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace App
{
    public class Gadget : Microsoft.UI.Xaml.Controls.Control
    {
        public double Padding { get; set; }   // collides with Element.Padding modifier
        public string Label { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Gadget))]
public partial record GadgetElement;
");
        var src = WrapperFor(result, "GadgetElement");

        Assert.Contains("Label", src);
        Assert.DoesNotContain("Padding", src);

        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData("Clicked")]
    [InlineData("State")]
    public void Two_Controlled_Props_Share_One_Dispatch_With_Independent_Observations(string changedEvent)
    {
        var result = Run(Stubs.Replace("Clicked", changedEvent) + $@"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.FakeControl))]
[Microsoft.UI.Reactor.Wrappers.WrapControlled(""Count"", ChangedEvent = ""{changedEvent}"")]
[Microsoft.UI.Reactor.Wrappers.WrapControlled(""Ratio"", ChangedEvent = ""{changedEvent}"")]
public partial record FakeControlElement;
");
        Assert.Empty(result.Diagnostics);
        var src = WrapperFor(result, "FakeControlElement");
        Assert.DoesNotContain(".Controlled<", src);
        Assert.Equal(1, src.Split($"c.{changedEvent} += state.{changedEvent}Handler;").Length - 1);
        Assert.Contains($"if (owner.TryGetTarget(out var live)) __Controlled{changedEvent}Handler(live);", src);
        Assert.Equal(1, src.Split("ReactorBinding.ShouldSuppressEcho(c)").Length - 1);
        Assert.Contains("OnCountChanged?.Invoke(__valueCount);", src);
        Assert.Contains("OnRatioChanged?.Invoke(__valueRatio);", src);
        Assert.Contains("state.VersionCount == __versionCount", src);
        Assert.Contains("state.VersionRatio == __versionRatio", src);
        Assert.Contains("EqualityComparer<int>.Default.Equals(state.LastCount, __valueCount)", src);
        Assert.Contains("EqualityComparer<double>.Default.Equals(state.LastRatio, __valueRatio)", src);
        Assert.Contains($"c.{changedEvent} -= state.{changedEvent}Handler;", src);
    }

    [Fact]
    public void Ordinary_Event_Alongside_Controlled_Value_Does_Not_Use_Competing_Payloads()
    {
        var result = Run(Stubs + @"
namespace App
{
    public class ObservedControl : FakeControl
    {
        public event System.EventHandler<System.EventArgs> CountChanged;
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.ObservedControl))]
public partial record ObservedElement;
");
        var src = WrapperFor(result, "ObservedElement");
        Assert.Empty(result.Diagnostics);
        Assert.Contains("c.CountChanged += state.CountChangedHandler;", src);
        Assert.Contains(".HandCodedEvent<__EventPayload,", src);
        Assert.Contains("live.OnClicked?.Invoke();", src);
        Assert.DoesNotContain(".Controlled<", src);
    }

    [Fact]
    public void Multiple_Deferred_Props_Wire_Each_Distinct_Event_Exactly_Once()
    {
        var result = Run(Stubs + @"
namespace App
{
    public class MultiEventControl : FakeControl
    {
        public event System.EventHandler<System.EventArgs> Released;
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.MultiEventControl))]
[Microsoft.UI.Reactor.Wrappers.WrapControlled(""Count"", Events = new[] { ""Clicked"", ""Released"" }, Deferred = true)]
[Microsoft.UI.Reactor.Wrappers.WrapControlled(""Ratio"", ChangedEvent = ""Clicked"", Deferred = true)]
public partial record MultiEventElement;
");
        var src = WrapperFor(result, "MultiEventElement");
        Assert.Empty(result.Diagnostics);
        Assert.Equal(1, src.Split("c.Clicked += state.ClickedHandler;").Length - 1);
        Assert.Equal(1, src.Split("c.Released += state.ReleasedHandler;").Length - 1);
        Assert.Contains("global::System.EventHandler<global::System.EventArgs>? ReleasedHandler", src);
        Assert.DoesNotContain(".HandCodedControlled<", src);
        Assert.Contains("state.WriteDepth++;", src);
        Assert.Contains("__CaptureControlled(c, state);", src);
    }

    [Theory]
    [InlineData("Single")]
    [InlineData("Deferred")]
    [InlineData("Ordinary")]
    [InlineData("Combined")]
    public void Forwarded_Typed_Sender_Is_Not_Used_As_The_Subscribed_Owner(string path)
    {
        var attributes = path switch
        {
            "Single" => "[Microsoft.UI.Reactor.Wrappers.WrapControlled(\"Count\", ChangedEvent = \"Changed\")]",
            "Deferred" => "[Microsoft.UI.Reactor.Wrappers.WrapControlled(\"Count\", ChangedEvent = \"Changed\", Deferred = true)]",
            "Combined" => """
                [Microsoft.UI.Reactor.Wrappers.WrapControlled("Count", ChangedEvent = "Changed")]
                [Microsoft.UI.Reactor.Wrappers.WrapControlled("Ratio", ChangedEvent = "Changed")]
                """,
            _ => "",
        };
        var result = Run("""
            namespace Microsoft.UI.Xaml
            {
                public class DependencyObject {}
                public class UIElement : DependencyObject {}
                public class FrameworkElement : UIElement {}
            }
            namespace Microsoft.UI.Xaml.Controls { public class Control : Microsoft.UI.Xaml.FrameworkElement {} }
            namespace Windows.Foundation { public delegate void TypedEventHandler<S, A>(S sender, A args); }
            namespace App
            {
                public sealed class Inner : Microsoft.UI.Xaml.Controls.Control {}
                public sealed class Outer : Microsoft.UI.Xaml.Controls.Control
                {
                    public int Count { get; set; }
                    public double Ratio { get; set; }
                    public event Windows.Foundation.TypedEventHandler<Inner, System.EventArgs> Changed;
                }
            }
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Outer))]
            """ + attributes + "\npublic partial record OuterElement;");
        Assert.Empty(result.Diagnostics);
        var src = WrapperFor(result, "OuterElement");
        Assert.Contains("new global::System.WeakReference<global::App.Outer>", src);
        Assert.DoesNotContain("sender is not", src);
        Assert.DoesNotContain("GetElementTag((global::Microsoft.UI.Xaml.FrameworkElement)(object)s!)", src);
        Assert.DoesNotContain("s as global::App.Outer", src);
        Assert.DoesNotContain("h(s, e)", src);
        if (path == "Combined")
        {
            Assert.Contains("if (owner.TryGetTarget(out var live)) __ControlledChangedHandler(live);", src);
            Assert.Contains("c.Changed -= state.ChangedHandler;", src);
        }
        else
            Assert.Contains(path == "Deferred"
                ? "if (owner.Active && owner.Reference.TryGetTarget(out var live)) h(live);"
                : "if (owner.Active && owner.Reference.TryGetTarget(out var live)) h(live, args);", src);
    }

    [Fact]
    public void FullWrapper_Settable_Typed_Collection_Surfaces_As_OneWay_Prop()
    {
        // A SETTABLE typed collection prop (e.g. MetadataControl.Items :
        // IEnumerable<MetadataItem>) is a legitimate declarative value — surfaced
        // as a one-way prop assigned wholesale, not forced through the Setters
        // escape hatch. (Descriptor-only mode still excludes collections — see
        // Interface_Typed_Reference_Prop_Is_Surfaced_But_Collection_Interface_Is_Excluded.)
        var result = Run(@"
namespace Microsoft.UI.Xaml { public class DependencyObject {} public class UIElement : DependencyObject {} public class FrameworkElement : UIElement {} }
namespace Microsoft.UI.Xaml.Controls { public class Control : Microsoft.UI.Xaml.FrameworkElement {} }
namespace App
{
    public class Tag {}
    public class Tagged : Microsoft.UI.Xaml.Controls.Control
    {
        public System.Collections.Generic.IEnumerable<Tag> Tags { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Tagged))]
public partial record TaggedElement;
");
        var src = WrapperFor(result, "TaggedElement");

        // Surfaced as a declarative one-way collection prop assigned wholesale.
        Assert.Contains("Tags", src);
        Assert.Contains("c.Tags = v", src);
        Assert.Contains("global::System.Collections.Generic.IEnumerable<global::App.Tag>", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void FullWrapper_Emits_Strongly_Typed_Set_Escape_Hatch()
    {
        // Full wrappers get a strongly-typed `.Set(Action<TControl>)` chainable
        // method (appends to Setters) so imperative escape-hatch usage reads
        // `.Set(c => …)` instead of `with { Setters = new Action<TControl>[] { … } }`.
        var result = Run(Stubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.FakeControl))]
public partial record FakeControlElement;
");
        var src = WrapperFor(result, "FakeControlElement");

        Assert.Contains("public FakeControlElement Set(global::System.Action<global::App.FakeControl> configure)", src);
        Assert.Contains("Setters = [.. Setters, configure]", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Generator_DoesNotEmit_TheAuthoringAttribute()
    {
        // Regression guard (CS0436): the wrapper-authoring attributes are hosted in
        // Reactor.Wrappers.Abstractions, so the generator must NOT also emit its own
        // copy via RegisterPostInitializationOutput. When it did, the internal copy
        // leaked from Microsoft.UI.Reactor.dll through InternalsVisibleTo into friend assemblies
        // that ALSO run the generator (e.g. Reactor.AppTests.Host), where the locally
        // generated copy collided with the imported one — failing Release builds under
        // TreatWarningsAsErrors. (The attribute resolves here from the referenced
        // abstractions assembly, which is on the in-memory compilation's TPA refs.)
        var result = Run(Stubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.FakeControl))]
public partial record FakeControlElement;
");

        Assert.DoesNotContain(
            result.GeneratedTrees,
            t => Path.GetFileName(t.FilePath)
                .Contains("GenerateReactorWrapperAttribute", StringComparison.Ordinal));

        // …and the generator still ran: the attribute bound from the referenced
        // abstractions assembly, so the wrapper was produced.
        Assert.Contains(
            result.GeneratedTrees,
            t => t.FilePath.EndsWith("FakeControlElement.Wrapper.g.cs", StringComparison.Ordinal));
    }

    // A control with secondary element slots (IconElement HeaderIcon, FrameworkElement Badge,
    // object-typed Banner), used by the [WrapElementSlot] tests below.
    private const string SlotStubs = @"
namespace Microsoft.UI.Xaml.Controls
{
    public class IconElement : Microsoft.UI.Xaml.FrameworkElement {}
    public class FontIcon : IconElement {}
}
namespace App
{
    public class SlotControl : Microsoft.UI.Xaml.Controls.Control
    {
        public object Content { get; set; }
        public Microsoft.UI.Xaml.Controls.IconElement HeaderIcon { get; set; }
        public Microsoft.UI.Xaml.Controls.FontIcon GlyphIcon { get; set; }
        public Microsoft.UI.Xaml.FrameworkElement Badge { get; set; }
        public object Banner { get; set; }
        public string HeaderText { get; set; }
    }
}
";

    [Fact]
    public void WrapElementSlot_FullWrapper_Emits_InitProp_Factory_And_CastBridge()
    {
        // [WrapElementSlot("Badge")] on a full wrapper surfaces an Element?
        // init prop + factory param, and emits a state-preserving ImperativeBridged
        // entry (mount via ctx.MountChild, update via ctx.ReconcileChild). Because
        // Badge's control type is narrower than UIElement, the mounted child is
        // down-cast to that type.
        var result = Run(Stubs + SlotStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""Badge"")]
public partial record SlotControlElement;
");
        var src = WrapperFor(result, "SlotControlElement");

        // Element-facing init prop + factory param.
        Assert.Contains("public global::Microsoft.UI.Reactor.Core.Element? Badge { get; init; }", src);
        Assert.Contains("global::Microsoft.UI.Reactor.Core.Element? badge = null", src);
        Assert.Contains("Badge = badge", src);

        // ImperativeBridged mount/reconcile with a hard cast to the narrow control type.
        Assert.Contains(".ImperativeBridged(", src);
        Assert.Contains("unmount: static (ctx, c) =>", src);
        // The slot tracks the child it mounted, so a value written by someone else is never
        // reconciled, unmounted or cleared.
        Assert.Contains("private sealed class __BadgeSlot", src);
        Assert.Contains("if (c.GetValue(__BadgeSlot.Owned) is global::Microsoft.UI.Xaml.UIElement __owned)", src);
        // With no mounted child, unmount releases only a local null an empty element wrote.
        Assert.Contains("if (global::Microsoft.UI.Reactor.Core.Reconciler.GetElementTag(c) is not SlotControlElement __e) return;", src);
        Assert.Contains("if (__e.Badge is not null && c.Badge is null) c.Badge = null!;", src);
        Assert.Contains("ctx.Reconciler.UnmountChild(__owned);", src);
        Assert.Contains("c.SetValue(__BadgeSlot.Owned, __child);", src);
        Assert.Contains("c.Badge = (global::Microsoft.UI.Xaml.FrameworkElement)__child!;", src);
        Assert.Contains("var __next = ctx.ReconcileChild(__owned is null ? null : __o.Badge, __n.Badge, __owned);", src);
        Assert.Contains("if (!ReferenceEquals(c.Badge, __next)) c.Badge = (global::Microsoft.UI.Xaml.FrameworkElement)__next!;", src);

        // Explicit removal: when the new slot is null but the old was not, the child is
        // unmounted and the control property is cleared.
        Assert.Contains("ctx.ReconcileChild(__o.Badge, null, __owned);", src);
        Assert.Contains("if (ReferenceEquals(c.Badge, __owned)) c.Badge = null!;", src);
        // Both-null returns before reading the native owned-child slot.
        Assert.Contains("if (__o.Badge is null && __n.Badge is null) return;", src);
        Assert.True(src.IndexOf("if (__o.Badge is null && __n.Badge is null) return;", StringComparison.Ordinal)
            < src.IndexOf("var __owned = c.GetValue(__BadgeSlot.Owned)", StringComparison.Ordinal));
        Assert.Contains("if (__owned is not null)", src);
        // A slot without a DependencyProperty has no snapshot to take or restore.
        Assert.DoesNotContain("__BadgeSlot.Take(", src);
        Assert.DoesNotContain("ReactorDefaultBadge", src);
        // Only icon slots build an Icon element (HeaderIcon is one, inferred; Badge is not).
        Assert.DoesNotContain("Factories.Icon(e.Badge", src);
        Assert.DoesNotContain("Factories.Icon(__n.Badge", src);

        // The slot's control property is NOT also surfaced as a value prop.
        Assert.DoesNotContain("c.Badge = v", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_IconElementProperty_Surfaces_IconData_And_Mounts_Icon()
    {
        // An IconElement-typed control property is an icon slot: IconData? on the record and
        // the factory, mounted and reconciled as Factories.Icon(data) through the same bridge.
        var result = Run(Stubs + SlotStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""HeaderIcon"")]
public partial record SlotControlElement;
");
        var src = WrapperFor(result, "SlotControlElement");

        const string icon = "global::Microsoft.UI.Reactor.Factories.Icon";
        Assert.Contains("public global::Microsoft.UI.Reactor.Core.IconData? HeaderIcon { get; init; }", src);
        Assert.Contains("global::Microsoft.UI.Reactor.Core.IconData? headerIcon = null", src);
        Assert.Contains("HeaderIcon = headerIcon", src);
        Assert.DoesNotContain("Element? HeaderIcon", src);
        Assert.DoesNotContain("Element? headerIcon", src);

        Assert.Contains($"var __child = ctx.MountChild({icon}(e.HeaderIcon));", src);
        Assert.Contains("c.HeaderIcon = (global::Microsoft.UI.Xaml.Controls.IconElement)__child!;", src);
        Assert.Contains($"var __next = ctx.ReconcileChild(__owned is null || __o.HeaderIcon is null ? null : {icon}(__o.HeaderIcon), {icon}(__n.HeaderIcon), __owned);", src);
        Assert.Contains($"ctx.ReconcileChild(__o.HeaderIcon is null ? null : {icon}(__o.HeaderIcon), null, __owned);", src);
        // Equal data keeps the mounted icon (putting it back if replaced) and skips the reconcile.
        Assert.Contains("if (__owned is not null && global::System.Object.Equals(__o.HeaderIcon, __n.HeaderIcon))", src);
        Assert.Contains("if (!ReferenceEquals(c.HeaderIcon, __owned)) c.HeaderIcon = (global::Microsoft.UI.Xaml.Controls.IconElement)__owned!;", src);
        Assert.True(src.IndexOf("global::System.Object.Equals(__o.HeaderIcon", StringComparison.Ordinal)
            < src.IndexOf("var __next = ctx.ReconcileChild(", StringComparison.Ordinal));
        // Ownership and release rules are the element slot's.
        Assert.Contains("ctx.Reconciler.UnmountChild(__owned);", src);
        Assert.Contains("if (ReferenceEquals(c.HeaderIcon, __owned)) c.HeaderIcon = null!;", src);
        Assert.DoesNotContain("c.HeaderIcon = v", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_ConcreteIconProperty_Stays_An_Element_Slot()
    {
        // A FontIcon-typed property cannot hold every IconData kind (a SymbolIcon would fail the
        // cast), so only an exactly IconElement-typed property becomes an icon slot.
        var result = Run(Stubs + SlotStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""GlyphIcon"")]
public partial record SlotControlElement;
");
        var src = WrapperFor(result, "SlotControlElement");

        Assert.Contains("public global::Microsoft.UI.Reactor.Core.Element? GlyphIcon { get; init; }", src);
        Assert.Contains("var __child = ctx.MountChild(e.GlyphIcon);", src);
        Assert.Contains("c.GlyphIcon = (global::Microsoft.UI.Xaml.Controls.FontIcon)__child!;", src);
        Assert.DoesNotContain("Factories.Icon(e.GlyphIcon", src);
        Assert.DoesNotContain("Factories.Icon(__n.GlyphIcon", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_Declared_Narrower_Slot_Type_Is_The_Factory_Parameter_Type()
    {
        // The factory parameter is the declared member's type, so a narrower declaration (one
        // IconData kind here) still assigns in the generated object initializer.
        var result = Run(Stubs + SlotStubs + @"
namespace Microsoft.UI.Reactor.Core { public abstract record IconData; public record FontIconData(string Glyph) : IconData; }
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""HeaderIcon"")]
public partial record SlotControlElement
{
    public Microsoft.UI.Reactor.Core.FontIconData? HeaderIcon { get; init; }
}
");
        var src = WrapperFor(result, "SlotControlElement");

        Assert.Contains("global::Microsoft.UI.Reactor.Core.FontIconData? headerIcon = null", src);
        Assert.Contains("HeaderIcon = headerIcon", src);
        Assert.Contains("var __child = ctx.MountChild(global::Microsoft.UI.Reactor.Factories.Icon(e.HeaderIcon));", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_IconProperty_Declared_As_Element_Keeps_An_Element_Slot()
    {
        // The escape hatch: a record that declares the slot as Element? mounts a custom icon
        // element. The generator neither redeclares it nor builds an Icon, and the factory
        // takes the declared type.
        var result = Run(Stubs + SlotStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""HeaderIcon"")]
public partial record SlotControlElement
{
    public Microsoft.UI.Reactor.Core.Element? HeaderIcon { get; init; }
}
");
        var src = WrapperFor(result, "SlotControlElement");

        Assert.DoesNotContain("HeaderIcon { get; init; }", src);
        Assert.Contains("global::Microsoft.UI.Reactor.Core.Element? headerIcon = null", src);
        Assert.Contains("HeaderIcon = headerIcon", src);
        Assert.Contains("var __child = ctx.MountChild(e.HeaderIcon);", src);
        Assert.Contains("var __next = ctx.ReconcileChild(__owned is null ? null : __o.HeaderIcon, __n.HeaderIcon, __owned);", src);
        Assert.DoesNotContain("Factories.Icon", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_Declared_Computed_Slot_Gets_No_Factory_Parameter()
    {
        // A get-only member the record computes (e.g. from another property) is still the slot,
        // but a factory cannot assign it.
        var result = Run(Stubs + SlotStubs + @"
namespace Microsoft.UI.Reactor.Core { public abstract record IconData; }
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""HeaderIcon"")]
public partial record SlotControlElement
{
    public Microsoft.UI.Reactor.Core.IconData? HeaderIcon => null;
}
");
        var src = WrapperFor(result, "SlotControlElement");

        Assert.DoesNotContain("headerIcon", src);
        Assert.Contains("var __child = ctx.MountChild(global::Microsoft.UI.Reactor.Factories.Icon(e.HeaderIcon));", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_DescriptorOnly_IconData_Member_Is_An_Icon_Slot()
    {
        // A descriptor-only record opts in by declaring the slot as IconData?. Badge is not an
        // IconElement, so only the declared type can make this an icon slot.
        var result = Run(Stubs + SlotStubs + @"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; public abstract record IconData; }
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""Icon"", ControlProperty = ""Badge"")]
public partial record SlotControlElement(Microsoft.UI.Reactor.Core.IconData? Icon) : Microsoft.UI.Reactor.Core.Element
{
    public Microsoft.UI.Reactor.Core.Element? Content { get; init; }
}
");
        var src = DescriptorFor(result, "SlotControlElement");

        Assert.Contains("var __child = ctx.MountChild(global::Microsoft.UI.Reactor.Factories.Icon(e.Icon));", src);
        Assert.Contains("c.Badge = (global::Microsoft.UI.Xaml.FrameworkElement)__child!;", src);
        Assert.Contains("global::System.Object.Equals(__o.Icon, __n.Icon)", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_ObjectTypedSlot_Emits_NoCast()
    {
        // An object-typed control property (Banner) takes the mounted UIElement
        // directly — no down-cast.
        var result = Run(Stubs + SlotStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""Banner"")]
public partial record SlotControlElement;
");
        var src = WrapperFor(result, "SlotControlElement");

        Assert.Contains("c.Banner = __child!;", src);
        Assert.Contains("if (!ReferenceEquals(c.Banner, __next)) c.Banner = __next!;", src);
        // No value-prop write and no object? value prop leaked for the slot.
        Assert.DoesNotContain("c.Banner = v", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_DpBackedSlot_Releases_Through_The_Snapshot_On_Every_Branch()
    {
        // A slot whose control property has a DependencyProperty snapshots the control's local
        // value before its first write and releases through that snapshot, never a null write:
        // when the element goes away, when an empty element is unset, when the text is unset,
        // and on unmount. Release restores the snapshot, or clears the property when there was
        // none, so a constructor default and a style value both come back.
        var result = Run(Stubs + SlotStubs + @"
namespace Microsoft.UI.Xaml { public class DependencyProperty { } }
namespace App
{
    public class DpSlotControl : Microsoft.UI.Xaml.Controls.Control
    {
        public static readonly Microsoft.UI.Xaml.DependencyProperty BannerProperty = null!;
        public object Banner { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.DpSlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""BannerContent"", ControlProperty = ""Banner"", TextProperty = ""BannerText"")]
public partial record DpSlotControlElement;
");
        var src = WrapperFor(result, "DpSlotControlElement");

        const string read = "c.GetValue(global::App.DpSlotControl.BannerProperty)";
        const string dp = "global::App.DpSlotControl.BannerProperty";
        const string unset = "global::Microsoft.UI.Xaml.DependencyProperty.UnsetValue";

        // The snapshot and the holding flag live in the slot's own attached properties.
        Assert.Contains("\"ReactorDefaultBannerContent\", typeof(object), typeof(__BannerContentSlot)", src);
        Assert.Contains("\"ReactorHoldsBannerContent\", typeof(bool), typeof(__BannerContentSlot)", src);

        // Take: the first write snapshots the local value, a binding as its Binding (read through
        // GetBindingExpression, which NativeAOT projects reliably).
        Assert.Contains("internal static void Take(global::App.DpSlotControl c)", src);
        Assert.Contains("if ((bool)c.GetValue(Holds)) return;", src);
        Assert.Contains($"var __local = c.ReadLocalValue({dp});", src);
        Assert.Contains($"if (__local != {unset}) c.SetValue(Default, __local is null ? null : (object?)c.GetBindingExpression({dp})?.ParentBinding ?? __local);", src);

        // Release: drops the snapshot, and only while the value is the slot's own writes it back,
        // or clears the property when there was none or the remembered element is parented elsewhere.
        Assert.Contains("internal static void Release(global::App.DpSlotControl c, bool mine)", src);
        // A slot that never wrote the property leaves it alone.
        Assert.Contains("if (!(bool)c.GetValue(Holds)) return;", src);
        Assert.True(src.IndexOf("if (!(bool)c.GetValue(Holds)) return;", StringComparison.Ordinal)
            < src.IndexOf("var __default = c.ReadLocalValue(Default);", StringComparison.Ordinal));
        Assert.Contains("c.ClearValue(Holds);", src);
        Assert.Contains("if (!mine) return;", src);
        Assert.Contains($"if (__default == {unset}", src);
        Assert.Contains("|| __default is global::Microsoft.UI.Xaml.UIElement __u && global::Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(__u) is not null)", src);
        Assert.Contains($"else if (__default is global::Microsoft.UI.Xaml.Data.BindingBase __binding) c.SetBinding({dp}, __binding);", src);
        Assert.Contains($"else c.SetValue({dp}, __default);", src);
        Assert.True(src.IndexOf("if (!mine) return;", StringComparison.Ordinal)
            < src.IndexOf($"else c.SetValue({dp}, __default);", StringComparison.Ordinal));
        // The property itself is cleared only inside Release.
        var clearDp = $"c.ClearValue({dp})";
        Assert.Contains(clearDp, src);
        Assert.Equal(src.IndexOf(clearDp, StringComparison.Ordinal), src.LastIndexOf(clearDp, StringComparison.Ordinal));

        // Mount drops any snapshot an earlier lifetime left, then every write snapshots first.
        Assert.Contains(
            "c.ClearValue(__BannerContentSlot.Owned);\n                __BannerContentSlot.Release(c, false);\n                if (e.BannerContent is not null)\n                {\n                    __BannerContentSlot.Take(c);\n                    var __child = ctx.MountChild(e.BannerContent);",
            src.Replace("\r\n", "\n"));
        Assert.Contains("else if (e.BannerText is not null) { __BannerContentSlot.Take(c); c.Banner = e.BannerText; }", src);
        // A text write over a value another writer put where the slot's previous value was
        // drops the old snapshot first: after text, after an element, and after Empty().
        Assert.Contains($"if (__n.BannerText is not null) {{ if (__o.BannerText is not null && !(c.ReadLocalValue({dp}) is string __prevText && __prevText == __o.BannerText)) __BannerContentSlot.Release(c, false); __BannerContentSlot.Take(c); c.Banner = __n.BannerText; }}", src);
        Assert.Contains($"if (__n.BannerText is not null) {{ if (!ReferenceEquals(c.ReadLocalValue({dp}), __owned)) __BannerContentSlot.Release(c, false); __BannerContentSlot.Take(c); c.Banner = __n.BannerText; }}", src);
        Assert.Contains($"if (__n.BannerText is not null) {{ if (c.ReadLocalValue({dp}) is not null) __BannerContentSlot.Release(c, false); __BannerContentSlot.Take(c); c.Banner = __n.BannerText; }}", src);
        // Rewriting over another writer's value first forgets the old snapshot, so Take remembers that value.
        Assert.Contains($"if (__o.BannerContent is not null ? !ReferenceEquals(c.ReadLocalValue({dp}), __owned) : __o.BannerText is not null && !(c.ReadLocalValue({dp}) is string __prevText && __prevText == __o.BannerText)) __BannerContentSlot.Release(c, false);", src);
        // The displacement check also runs when Empty() writes nothing (a foreign null), and
        // otherwise only before a write.
        Assert.Contains($"if (__next is null || !ReferenceEquals({read}, __next))", src);
        Assert.Contains(
            "__BannerContentSlot.Release(c, false);\n                        if (!ReferenceEquals(c.GetValue(global::App.DpSlotControl.BannerProperty), __next)) { __BannerContentSlot.Take(c); c.Banner = __next!; }",
            src.Replace("\r\n", "\n"));

        // Every release goes through the snapshot, and ownership of a null or a string is judged
        // by the local value, so a value another writer cleared is not taken for the slot's own.
        const string release = "__BannerContentSlot.Release(c, ";
        const string local = $"c.ReadLocalValue({dp})";
        Assert.Contains($"else {release}ReferenceEquals({read}, __owned));", src);                                  // element removed
        Assert.Contains($"else {release}{local} is null);", src);                                                    // empty element unset, no text
        Assert.Contains($"else {release}{local} is string __oldText && __oldText == __o.BannerText);", src);           // text unset
        Assert.Contains($"                    {release}ReferenceEquals({read}, __owned));", src);                   // unmount
        Assert.Contains($"if (__e.BannerContent is not null) {{ {release}{local} is null); }}", src);                 // unmount, empty element
        Assert.Contains($"else if (__e.BannerText is not null) {release}{local} is string __unmountText && __unmountText == __e.BannerText);", src); // unmount, text
        // A DP-backed property is read through GetValue, never the typed getter, so a style value
        // of another type can't throw; writes still use the setter.
        Assert.DoesNotContain("ReferenceEquals(c.Banner,", src);
        Assert.DoesNotContain("c.Banner is", src);
        Assert.DoesNotContain("c.Banner = null!", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_DpBackedSlot_Without_Text_Releases_Through_The_Snapshot()
    {
        var result = Run(Stubs + SlotStubs + @"
namespace Microsoft.UI.Xaml { public class DependencyProperty { } }
namespace App
{
    public class DpSlotControl : Microsoft.UI.Xaml.Controls.Control
    {
        public static readonly Microsoft.UI.Xaml.DependencyProperty HeaderIconProperty = null!;
        public Microsoft.UI.Xaml.Controls.IconElement HeaderIcon { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.DpSlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""HeaderIcon"")]
public partial record DpSlotControlElement;
");
        var src = WrapperFor(result, "DpSlotControlElement");

        Assert.Contains("__HeaderIconSlot.Take(c);", src);
        const string local = "c.ReadLocalValue(global::App.DpSlotControl.HeaderIconProperty)";
        const string read = "c.GetValue(global::App.DpSlotControl.HeaderIconProperty)";
        // HeaderIcon is an icon slot: putting the kept icon back over a foreign value also retakes the snapshot.
        Assert.Contains($"if (!ReferenceEquals({read}, __owned)) {{ if (!ReferenceEquals({local}, __owned)) __HeaderIconSlot.Release(c, false); __HeaderIconSlot.Take(c); c.HeaderIcon = (global::Microsoft.UI.Xaml.Controls.IconElement)__owned!; }}", src);
        Assert.Contains($"if (__o.HeaderIcon is not null && !ReferenceEquals({local}, __owned)) __HeaderIconSlot.Release(c, false);", src);
        Assert.Contains("c.HeaderIcon = (global::Microsoft.UI.Xaml.Controls.IconElement)__next!;", src);
        Assert.Contains($"__HeaderIconSlot.Release(c, ReferenceEquals({read}, __owned));", src);
        // Reads go through GetValue: a style value of another type would throw in the typed getter.
        Assert.DoesNotContain("ReferenceEquals(c.HeaderIcon,", src);
        Assert.Contains($"__HeaderIconSlot.Release(c, __o.HeaderIcon is not null && {local} is null);", src);
        Assert.Contains($"if (__e.HeaderIcon is not null) __HeaderIconSlot.Release(c, {local} is null);", src);
        Assert.DoesNotContain("c.HeaderIcon = null!", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_ControlPropertyMapping_Writes_TargetProperty()
    {
        // ControlProperty renames the element-facing slot relative to the control
        // property it writes: element prop `Marker` -> control `Badge`.
        var result = Run(Stubs + SlotStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""Marker"", ControlProperty = ""Badge"")]
public partial record SlotControlElement;
");
        var src = WrapperFor(result, "SlotControlElement");

        Assert.Contains("public global::Microsoft.UI.Reactor.Core.Element? Marker { get; init; }", src);
        Assert.Contains("var __child = ctx.MountChild(e.Marker);", src);
        Assert.Contains("c.Badge = (global::Microsoft.UI.Xaml.FrameworkElement)__child!;", src);
        Assert.Contains("var __next = ctx.ReconcileChild(__owned is null ? null : __o.Marker, __n.Marker, __owned);", src);
        // The explicit slot claims Badge, so no inferred Badge slot writes it too.
        Assert.DoesNotContain("Element? Badge {", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_DescriptorOnly_Emits_Bridge_Without_InitProp_Or_Factory()
    {
        // Descriptor-only mode: the author-written record declares the Element?
        // slot prop itself, so the generator emits ONLY the ImperativeBridged chain
        // entry — no init prop, no factory.
        var result = Run(Stubs + SlotStubs + @"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(App.SlotControl))]
public partial record SlotControlElement : Microsoft.UI.Reactor.Core.Element
{
    public Microsoft.UI.Reactor.Core.Element? Content { get; init; }
    public Microsoft.UI.Reactor.Core.Element? HeaderIcon { get; init; }
}
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""HeaderIcon"")]
public partial record SlotControlElement;
");
        var src = DescriptorFor(result, "SlotControlElement");

        Assert.Contains(".ImperativeBridged(", src);
        Assert.Contains("var __next = ctx.ReconcileChild(__owned is null ? null : __o.HeaderIcon, __n.HeaderIcon, __owned);", src);
        // Descriptor-only: no init-prop declarations, no factory.
        Assert.DoesNotContain("{ get; init; }", src);
        Assert.DoesNotContain("public static SlotControlElement SlotControl(", src);

        Assert.Empty(result.Diagnostics);
    }

    // A ButtonBase-derived card (issue #1793): native ICommand Command + CommandParameter and Click on
    // ButtonBase, an object Content, a DP-backed object Header, a plain object Description and an
    // IconElement HeaderIcon. SlotStubs supplies IconElement.
    private const string ButtonBaseStubs = @"
namespace Microsoft.UI.Xaml
{
    public class DependencyProperty {}
}
namespace Microsoft.UI.Xaml.Controls
{
    public class TextBlock : Microsoft.UI.Xaml.FrameworkElement {}
}
namespace Microsoft.UI.Xaml.Controls.Primitives
{
    public class ButtonBase : Microsoft.UI.Xaml.Controls.Control
    {
        public object Content { get; set; }
        public global::System.Windows.Input.ICommand Command { get; set; }
        public object CommandParameter { get; set; }
#pragma warning disable CS0067
        public event Microsoft.UI.Xaml.RoutedEventHandler Click;
#pragma warning restore CS0067
    }
}
namespace App
{
    public class Card : Microsoft.UI.Xaml.Controls.Primitives.ButtonBase
    {
        public static readonly Microsoft.UI.Xaml.DependencyProperty HeaderProperty = new();
        public object Header { get; set; }
        public object Description { get; set; }
        public Microsoft.UI.Xaml.Controls.IconElement HeaderIcon { get; set; }
        public bool IsClickEnabled { get; set; }
        public Microsoft.UI.Xaml.Controls.TextBlock Caption { get; set; }
    }
}
";

    private const string CommandFqn = "global::Microsoft.UI.Reactor.Core.Command";
    private const string CommandBindingsFqn = "global::Microsoft.UI.Reactor.Core.CommandBindings";

    [Fact]
    public void ButtonBase_Wrapper_Surfaces_Reactor_Command_With_Button_Dispatch()
    {
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card))]
public partial record CardElement;
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.FakeControl))]
public partial record FakeControlElement;
");
        var src = WrapperFor(result, "CardElement");

        // The Reactor command replaces the native ICommand under the Command name.
        Assert.Contains($"public {CommandFqn}? Command {{ get; init; }}", src);
        Assert.DoesNotContain("System.Windows.Input.ICommand", src);
        Assert.Contains("public object? CommandParameter { get; init; }", src);
        Assert.Contains($"{CommandFqn}? command = null", src);
        Assert.Contains("Command = command", src);

        // Click runs OnClick when present, else the command; the subscription gate agrees.
        Assert.Contains("if (__target.OnClick is not null) __target.OnClick();", src);
        Assert.Contains($"else if (__target.Command is {{ IsEnabled: true }} __command) {CommandBindingsFqn}.Invoke(__command);", src);
        Assert.Contains($"callbackPresent: static el => {CommandBindingsFqn}.EffectiveCallback(el.OnClick, el.Command),", src);

        // Enabled state + metadata through the public entry, description applied as a tooltip.
        Assert.Contains($"{CommandBindingsFqn}.BindCommand(", src);
        // A command with an action turns on IsClickEnabled like OnClick does (issue #1794 pairing).
        Assert.Contains($"{CommandBindingsFqn}.EffectiveCallback(e.OnClick, e.Command) is not null)", src);
        Assert.Contains("            static e => e.Command);", src);
        Assert.DoesNotContain("applyDescription", src);
        Assert.DoesNotContain("OrCommand", src);
        // A fluent modifier sets it, like the built-in Button(...).Command(cmd).
        Assert.Contains($"static CardElement Command(this CardElement element, {CommandFqn}? value)", src);
        Assert.Contains("=> element with { Command = value };", src);

        // A control that doesn't derive from ButtonBase gets no Reactor command.
        var other = WrapperFor(result, "FakeControlElement");
        Assert.DoesNotContain("CommandBindings", other);
        Assert.DoesNotContain($"{CommandFqn}?", other);

        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData(@"[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card), Exclude = new[] { ""Command"" })]")]
    [InlineData(@"[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card), Exclude = new[] { ""Click"" })]")]
    [InlineData(@"[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card), AutoDiscover = false, Include = new[] { ""Header"" })]")]
    public void ButtonBase_Wrapper_Without_Command_Or_Click_Emits_No_Reactor_Command(string attribute)
    {
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + attribute + @"
public partial record CardElement;
");
        var src = WrapperFor(result, "CardElement");

        Assert.DoesNotContain("CommandBindings", src);
        Assert.DoesNotContain($"{CommandFqn}?", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void ButtonBase_Wrapper_Aliased_Native_Command_Keeps_Both()
    {
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card))]
[Microsoft.UI.Reactor.Wrappers.WrapAlias(""NativeCommand"", ""Command"")]
public partial record CardElement;
");
        var src = WrapperFor(result, "CardElement");

        Assert.Contains($"public {CommandFqn}? Command {{ get; init; }}", src);
        Assert.Contains("public global::System.Windows.Input.ICommand? NativeCommand { get; init; }", src);
        Assert.Contains("c.Command = v", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void ButtonBase_Wrapper_Include_Command_Brings_Click()
    {
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card), AutoDiscover = false, Include = new[] { ""Command"" })]
public partial record CardElement;
");
        var src = WrapperFor(result, "CardElement");

        Assert.Contains($"public {CommandFqn}? Command {{ get; init; }}", src);
        Assert.Contains("public global::System.Action? OnClick { get; init; }", src);
        Assert.Contains($"{CommandBindingsFqn}.Invoke(__command)", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapCommand_Maps_Metadata_Onto_Props_And_Slots()
    {
        // ObjectPropertyMode.Value keeps Header and Description as object value props.
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card), ObjectProperties = Microsoft.UI.Reactor.Wrappers.ObjectPropertyMode.Value)]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""HeaderIcon"")]
[Microsoft.UI.Reactor.Wrappers.WrapCommand(Label = ""Header"", Description = ""Description"", Icon = ""HeaderIcon"")]
public partial record CardElement;
");
        var src = WrapperFor(result, "CardElement");

        // DP-backed Header: the element's Optional wins, else the label, else Unset (ClearValue).
        Assert.Contains("private static global::Microsoft.UI.Reactor.Optional<object> __HeaderOrCommand(CardElement e) =>", src);
        Assert.Contains("e.Header.HasValue ? e.Header : e.Command?.Label is { } __v ? global::Microsoft.UI.Reactor.Optional<object>.Of(__v) : global::Microsoft.UI.Reactor.Optional<object>.Unset;", src);
        Assert.Contains(".OneWay<object>(static e => __HeaderOrCommand(e), static (c, v) => c.Header = v, global::App.Card.HeaderProperty)", src);

        // Plain object Description: written when either is non-null.
        Assert.Contains("private static object? __DescriptionOrCommand(CardElement e) => e.Description ?? e.Command?.Description;", src);
        // ...and reset to null when it disappears (the command is removed).
        Assert.Contains("mount: static (c, e) => { if (__DescriptionOrCommand(e) is { } __v) c.Description = __v; },", src);
        Assert.Contains("if (__v is not null ? !global::System.Object.Equals(__v, __DescriptionOrCommand(__o)) : __DescriptionOrCommand(__o) is not null)", src);

        // The icon mounts through the slot as an Icon(...) element when the slot is unset.
        Assert.Contains("private static global::Microsoft.UI.Reactor.Core.IconData? __HeaderIconOrCommand(CardElement e) =>", src);
        Assert.Contains("e.HeaderIcon ?? e.Command?.Icon;", src);
        Assert.Contains("if (__HeaderIconOrCommand(e) is not null)", src);
        Assert.Contains("var __child = ctx.MountChild(global::Microsoft.UI.Reactor.Factories.Icon(__HeaderIconOrCommand(e)!));", src);
        Assert.Contains("var __next = ctx.ReconcileChild(__owned is null || __HeaderIconOrCommand(__o) is null ? null : global::Microsoft.UI.Reactor.Factories.Icon(__HeaderIconOrCommand(__o)!), global::Microsoft.UI.Reactor.Factories.Icon(__HeaderIconOrCommand(__n)!), __owned);", src);
        Assert.Contains("if (__HeaderIconOrCommand(__e) is not null && c.HeaderIcon is null)", src);

        // The description is shown on the card, so it isn't also a tooltip.
        Assert.Contains("static e => e.Command, applyDescription: false);", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapCommand_Maps_Onto_Inferred_Slots_Of_A_Bare_Card()
    {
        // With slot inference (issue #1797) Header and Description are text-or-element slots and
        // HeaderIcon an IconData slot, so the SettingsCard mapping needs no [WrapElementSlot].
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card))]
[Microsoft.UI.Reactor.Wrappers.WrapCommand(Label = ""Header"", Description = ""Description"", Icon = ""HeaderIcon"")]
public partial record CardElement;
");
        var src = WrapperFor(result, "CardElement");

        // Label and description are written as the native string of each text-or-element slot.
        Assert.Contains("private static string? __HeaderContentTextOrCommand(CardElement e) => e.Header ?? e.Command?.Label;", src);
        Assert.Contains("private static string? __DescriptionContentTextOrCommand(CardElement e) => e.Description ?? e.Command?.Description;", src);
        Assert.Contains("c.Header = __HeaderContentTextOrCommand(e)!;", src);
        Assert.Contains("c.Description = __DescriptionContentTextOrCommand(e)!;", src);
        // The icon fills the inferred icon slot.
        Assert.Contains("e.HeaderIcon ?? e.Command?.Icon;", src);
        Assert.Contains("ctx.MountChild(global::Microsoft.UI.Reactor.Factories.Icon(__HeaderIconOrCommand(e)!));", src);
        // The description shows on the card, so it isn't also a tooltip.
        Assert.Contains("static e => e.Command, applyDescription: false);", src);
        Assert.DoesNotContain("__HeaderOrCommand", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapCommand_Label_To_Text_Slot_Writes_Native_String()
    {
        // A text-or-element slot takes the label as its string, not as a TextBlock element.
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""HeaderContent"", ControlProperty = ""Header"", TextProperty = ""Header"")]
[Microsoft.UI.Reactor.Wrappers.WrapCommand(Label = ""Header"")]
public partial record CardElement;
");
        var src = WrapperFor(result, "CardElement");

        Assert.Contains("private static string? __HeaderContentTextOrCommand(CardElement e) => e.Header ?? e.Command?.Label;", src);
        Assert.Contains("else if (__HeaderContentTextOrCommand(e) is not null) { __HeaderContentSlot.Take(c); c.Header = __HeaderContentTextOrCommand(e)!; }", src);
        Assert.Contains("if (__HeaderContentTextOrCommand(__o) == __HeaderContentTextOrCommand(__n)) return;", src);
        // The element side is untouched: no TextBlock fallback.
        Assert.DoesNotContain("__HeaderContentOrCommand", src);
        Assert.DoesNotContain("Factories.TextBlock", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapCommand_Icon_To_Text_Slot_Yields_To_Explicit_Text()
    {
        // The command's icon fills a text-or-element slot only when neither its element nor its
        // text is set, so `header: "Custom"` still shows the text.
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""HeaderContent"", ControlProperty = ""Header"", TextProperty = ""Header"")]
[Microsoft.UI.Reactor.Wrappers.WrapCommand(Icon = ""Header"")]
public partial record CardElement;
");
        var src = WrapperFor(result, "CardElement");

        Assert.Contains("e.HeaderContent ?? (e.Header is null && e.Command?.Icon is { } __v ? global::Microsoft.UI.Reactor.Factories.Icon(__v) : null);", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapCommand_Label_To_TextBlock_Slot_Is_Accepted()
    {
        // A TextBlock-typed slot holds the label's TextBlock fallback.
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""Caption"")]
[Microsoft.UI.Reactor.Wrappers.WrapCommand(Label = ""Caption"")]
public partial record CardElement;
");
        var src = WrapperFor(result, "CardElement");

        Assert.Contains("e.Caption ?? (e.Command?.Label is { } __v ? global::Microsoft.UI.Reactor.Factories.TextBlock(__v) : null);", src);
        Assert.Empty(result.Diagnostics);
    }
    [Fact]
    public void WrapCommand_Label_To_Content_Slot_Renders_TextBlock()
    {
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card))]
[Microsoft.UI.Reactor.Wrappers.WrapCommand(Label = ""Content"")]
public partial record CardElement;
");
        var src = WrapperFor(result, "CardElement");

        Assert.Contains("GetChild: static e => __ContentOrCommand(e),", src);
        Assert.Contains("e.Content ?? (e.Command?.Label is { } __v ? global::Microsoft.UI.Reactor.Factories.TextBlock(__v) : null);", src);
        Assert.Contains("            static e => e.Command);", src);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapCommand_Text_Into_Icon_Slot_Reports_REACTORGEN024()
    {
        // The label would mount as a TextBlock, which an IconElement property can't hold.
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""HeaderIcon"")]
[Microsoft.UI.Reactor.Wrappers.WrapCommand(Label = ""HeaderIcon"", Icon = ""HeaderIcon"")]
public partial record CardElement;
");
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("REACTORGEN024", diagnostic.Id);
        Assert.Contains("Label target 'HeaderIcon' is an icon slot, which can't hold text",
            diagnostic.GetMessage(), StringComparison.Ordinal);
        // The icon mapping onto the same slot is still valid and emitted.
        var src = WrapperFor(result, "CardElement");
        Assert.Contains("private static global::Microsoft.UI.Reactor.Core.IconData? __HeaderIconOrCommand(CardElement e) =>", src);
        Assert.Contains("e.HeaderIcon ?? e.Command?.Icon;", src);
    }

    [Theory]
    // The author declares Command themselves.
    [InlineData("", @"
{
    public Microsoft.UI.Reactor.Core.Command? Command { get; init; }
}", "the element declares its own Command member")]
    // Click is projected into a typed callback, so it can't dispatch the command.
    [InlineData(@"[Microsoft.UI.Reactor.Wrappers.WrapEvent(""Click"")]", ";", "projected with [WrapEvent]")]
    public void ButtonBase_Wrapper_OptOuts_Emit_No_Reactor_Command(string extraAttribute, string body, string reason)
    {
        var declaration = extraAttribute + @"
public partial record CardElement" + body + @"
";
        var plain = Run(Stubs + SlotStubs + ButtonBaseStubs + "#nullable enable\n[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card))]\n" + declaration);
        var src = WrapperFor(plain, "CardElement");
        Assert.DoesNotContain("CommandBindings", src);
        Assert.DoesNotContain($"public {CommandFqn}? Command", src);
        Assert.Empty(plain.Diagnostics);

        var mapped = Run(Stubs + SlotStubs + ButtonBaseStubs
            + "#nullable enable\n[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Card))]\n[Microsoft.UI.Reactor.Wrappers.WrapCommand(Label = \"Header\")]\n"
            + declaration);
        var diagnostic = Assert.Single(mapped.Diagnostics);
        Assert.Equal("REACTORGEN024", diagnostic.Id);
        Assert.Contains(reason, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    // An icon can't be written to an object value property.
    [InlineData("typeof(App.Card), ObjectProperties = Microsoft.UI.Reactor.Wrappers.ObjectPropertyMode.Value", @"Icon = ""Header""", "Icon target 'Header'")]
    // A bool property can't show text, and an unknown name maps nothing.
    [InlineData("typeof(App.Card)", @"Label = ""IsClickEnabled""", "Label target 'IsClickEnabled'")]
    [InlineData("typeof(App.Card)", @"Description = ""Nope""", "Description target 'Nope'")]
    // A control without ButtonBase has no Reactor command to map.
    [InlineData("typeof(App.FakeControl)", @"Label = ""Header""", "doesn't derive from ButtonBase")]
    public void WrapCommand_Unmappable_Target_Reports_REACTORGEN024(string control, string mapping, string reason)
    {
        var result = Run(Stubs + SlotStubs + ButtonBaseStubs + $@"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper({control})]
[Microsoft.UI.Reactor.Wrappers.WrapCommand({mapping})]
public partial record CardElement;
");
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("REACTORGEN024", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains(reason, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void WrapElementSlot_TextProperty_FullWrapper_Declares_Text_And_Writes_It_While_Slot_Is_Null()
    {
        // TextProperty shares the object-typed control property between a string and an
        // element: the element wins, otherwise the string is written natively.
        var result = Run(Stubs + SlotStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""BannerContent"", ControlProperty = ""Banner"", TextProperty = ""BannerText"")]
public partial record SlotControlElement;
");
        var src = WrapperFor(result, "SlotControlElement");

        Assert.Contains("public string? BannerText { get; init; }", src);
        Assert.Contains("string? bannerText = null", src);
        Assert.Contains("BannerText = bannerText", src);
        Assert.Contains("var __child = ctx.MountChild(e.BannerContent);", src);
        Assert.Contains("else if (e.BannerText is not null) c.Banner = e.BannerText;", src);
        // Text-only updates write only on change, and unset text is cleared only while the
        // property still holds the slot's own string.
        Assert.Contains("if (__o.BannerContent is null && __n.BannerContent is null)", src);
        Assert.Contains("if (__o.BannerText == __n.BannerText) return;", src);
        Assert.Contains("else if (c.Banner is string __oldText && __oldText == __o.BannerText) c.Banner = null!;", src);
        // An empty element wrote null without mounting a child; unsetting it releases that null.
        Assert.Contains("if (__o.BannerContent is not null && c.Banner is null) c.Banner = null!;", src);
        Assert.Contains("if (__n.BannerText is not null) c.Banner = __n.BannerText;", src);
        // After an element the old text was never written, so a string already there is foreign.
        Assert.DoesNotContain("__text == __o.BannerText", src);
        // A remount starts without an earlier lifetime's owned child.
        Assert.Contains("c.ClearValue(__BannerContentSlot.Owned);\n                if (e.BannerContent is not null)", src.Replace("\r\n", "\n"));
        // Neither the text nor the slot target surfaces as a value prop.
        Assert.DoesNotContain("c.Banner = v", src);
        Assert.DoesNotContain("public object? Banner", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_TextProperty_DescriptorOnly_Uses_The_Record_Text()
    {
        var result = Run(Stubs + SlotStubs + @"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""BannerContent"", ControlProperty = ""Banner"", TextProperty = ""Banner"")]
public partial record SlotControlElement(string? Banner) : Microsoft.UI.Reactor.Core.Element
{
    public Microsoft.UI.Reactor.Core.Element? Content { get; init; }
    public Microsoft.UI.Reactor.Core.Element? BannerContent { get; init; }
}
");
        var src = DescriptorFor(result, "SlotControlElement");

        Assert.Contains("else if (e.Banner is not null) c.Banner = e.Banner;", src);
        Assert.DoesNotContain("{ get; init; }", src);
        // The record's string Banner is the slot's text, not an auto-mapped value prop.
        Assert.DoesNotContain("OneWayConditional<string>(static e => e.Banner", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Inferred_Slots_Make_Only_Exact_IconElement_An_Icon_Slot()
    {
        // Typed exactly IconElement ⇒ IconData icon slot. A concrete icon (FontIcon) can't hold
        // every IconData kind, so it stays an element slot, as does a FrameworkElement.
        var result = Run(Stubs + SlotStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.SlotControl))]
public partial record SlotControlElement;
");
        var src = WrapperFor(result, "SlotControlElement");
        const string Element = "global::Microsoft.UI.Reactor.Core.Element";

        Assert.Contains("public global::Microsoft.UI.Reactor.Core.IconData? HeaderIcon { get; init; }", src);
        Assert.Contains("global::Microsoft.UI.Reactor.Core.IconData? headerIcon = null", src);
        Assert.Contains("var __child = ctx.MountChild(global::Microsoft.UI.Reactor.Factories.Icon(e.HeaderIcon));", src);
        Assert.Contains($"public {Element}? GlyphIcon {{ get; init; }}", src);
        Assert.Contains("var __child = ctx.MountChild(e.GlyphIcon);", src);
        Assert.Contains("c.GlyphIcon = (global::Microsoft.UI.Xaml.Controls.FontIcon)__child!;", src);
        Assert.Contains($"public {Element}? Badge {{ get; init; }}", src);
        // A narrow element slot says which control its element must render.
        Assert.Contains("The element must render a <see cref=\"global::Microsoft.UI.Xaml.Controls.FontIcon\"/>.", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Bare_SettingsCard_Wrapper_Infers_Text_Or_Element_And_Icon_Slots()
    {
        // Issue #1797: the Toolkit SettingsCard shape (ButtonBase → ContentControl) needs no
        // [WrapElementSlot]. Header and Description have no {Prop}Template companion, so the
        // name rule picks them up; HeaderIcon and ActionIcon are IconElements, so icon slots.
        var result = Run(@"
namespace Microsoft.UI.Xaml
{
    public class DependencyObject {}
    public class DependencyProperty {}
    public class UIElement : DependencyObject {}
    public class FrameworkElement : UIElement {}
    public class DataTemplate {}
    public delegate void RoutedEventHandler(object sender, object e);
}
namespace Microsoft.UI.Xaml.Controls
{
    public class Control : Microsoft.UI.Xaml.FrameworkElement {}
    public class IconElement : Microsoft.UI.Xaml.FrameworkElement {}
    public class ContentControl : Control
    {
        public object Content { get; set; }
        public Microsoft.UI.Xaml.DataTemplate ContentTemplate { get; set; }
    }
}
namespace Microsoft.UI.Xaml.Controls.Primitives
{
    public class ButtonBase : Microsoft.UI.Xaml.Controls.ContentControl
    {
        public object CommandParameter { get; set; }
#pragma warning disable CS0067
        public event Microsoft.UI.Xaml.RoutedEventHandler Click;
#pragma warning restore CS0067
    }
}
namespace CommunityToolkit.WinUI.Controls
{
    public class SettingsCard : Microsoft.UI.Xaml.Controls.Primitives.ButtonBase
    {
        public static readonly Microsoft.UI.Xaml.DependencyProperty HeaderProperty = null!;
        public static readonly Microsoft.UI.Xaml.DependencyProperty DescriptionProperty = null!;
        public static readonly Microsoft.UI.Xaml.DependencyProperty HeaderIconProperty = null!;
        public static readonly Microsoft.UI.Xaml.DependencyProperty ActionIconProperty = null!;
        public object Header { get; set; }
        public object Description { get; set; }
        public Microsoft.UI.Xaml.Controls.IconElement HeaderIcon { get; set; }
        public Microsoft.UI.Xaml.Controls.IconElement ActionIcon { get; set; }
        public string ActionIconToolTip { get; set; }
        public bool IsClickEnabled { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.SettingsCard),
    Exclude = new[] { ""CommandParameter"" })]
public partial record SettingsCardElement;
");
        var src = WrapperFor(result, "SettingsCardElement");
        const string Element = "global::Microsoft.UI.Reactor.Core.Element";

        // Text-or-element pairs: a native string plus an element, sharing the control property.
        Assert.Contains("public string? Header { get; init; }", src);
        Assert.Contains($"public {Element}? HeaderContent {{ get; init; }}", src);
        Assert.Contains("public string? Description { get; init; }", src);
        Assert.Contains($"public {Element}? DescriptionContent {{ get; init; }}", src);
        Assert.Contains("var __child = ctx.MountChild(e.HeaderContent);", src);
        // Inferred DP-backed slots snapshot before writing and restore on release (#1807).
        Assert.Contains("else if (e.Header is not null) { __HeaderContentSlot.Take(c); c.Header = e.Header; }", src);
        Assert.Contains("else if (e.Description is not null) { __DescriptionContentSlot.Take(c); c.Description = e.Description; }", src);
        Assert.Contains("internal static void Release(global::CommunityToolkit.WinUI.Controls.SettingsCard c, bool mine)", src);
        Assert.Contains("__ActionIconSlot.Take(c);", src);
        Assert.Contains("__ActionIconSlot.Release(c, ", src);
        Assert.Contains("c.ClearValue(global::CommunityToolkit.WinUI.Controls.SettingsCard.HeaderProperty)", src);

        // The IconElement properties are icon slots: IconData mounted through Icon(data) (#1800).
        const string IconData = "global::Microsoft.UI.Reactor.Core.IconData";
        Assert.Contains($"public {IconData}? HeaderIcon {{ get; init; }}", src);
        Assert.Contains($"public {IconData}? ActionIcon {{ get; init; }}", src);
        Assert.DoesNotContain("Element? HeaderIcon", src);
        Assert.Contains("var __child = ctx.MountChild(global::Microsoft.UI.Reactor.Factories.Icon(e.HeaderIcon));", src);
        Assert.Contains("c.HeaderIcon = (global::Microsoft.UI.Xaml.Controls.IconElement)__child!;", src);
        Assert.Contains("c.ActionIcon = (global::Microsoft.UI.Xaml.Controls.IconElement)__child!;", src);
        Assert.Contains("c.ClearValue(global::CommunityToolkit.WinUI.Controls.SettingsCard.ActionIconProperty)", src);

        // Factory parameters for every slot, and the content child is still the content slot.
        // The text keeps the old value prop's position; the new element parameters come after
        // the events, so a positional call written before inference binds the same way.
        Assert.Contains("string? header = default", src);
        Assert.Contains("string? description = default", src);
        foreach (var param in new[] { "headerContent", "descriptionContent" })
            Assert.Contains($"{Element}? {param} = null", src);
        foreach (var param in new[] { "headerIcon", "actionIcon" })
            Assert.Contains($"{IconData}? {param} = null", src);
        int At(string p) => src.IndexOf(p, StringComparison.Ordinal);
        Assert.True(At("string? header = default") < At("? content = null"));
        Assert.True(At("string? description = default") < At("? content = null"));
        Assert.True(At("onClick = null") < At("? headerContent = null"));
        Assert.True(At("onClick = null") < At("? actionIcon = null"));
        Assert.Contains("GetChild: static e => e.Content,", src);
        // With #1803, a bare card's onClick also turns on IsClickEnabled.
        Assert.Contains("When unset, <c>true</c> is written while <c>OnClick</c> or a <c>Command</c> with an action is set", src);

        // None of them is also an object? value prop.
        Assert.DoesNotContain("object? Header", src);
        Assert.DoesNotContain("Optional<object> Header", src);
        Assert.DoesNotContain("c.Header = v", src);
        Assert.DoesNotContain("c.Description = v", src);
        Assert.DoesNotContain("CommandParameter", src);

        Assert.Empty(result.Diagnostics);
    }

    // A control with content-like and data-like object properties, for the inference rule.
    private const string ObjectPropStubs = @"
namespace Microsoft.UI.Xaml { public class DataTemplate {} }
namespace App
{
    public class Shelf : Microsoft.UI.Xaml.Controls.Control
    {
        public object Header { get; set; }
        public object PopupFooter { get; set; }
        public object Badge { get; set; }
        public Microsoft.UI.Xaml.DataTemplate BadgeTemplate { get; set; }
        public object Banner { get; set; }
        public object Title { get; set; }
        public string TitleContent { get; set; }
        public object PaneContent { get; set; }
        public object Tag2 { get; set; }
        public object ItemsSource { get; set; }
        public object SelectedItem { get; set; }
        public object ItemTemplate { get; set; }
        public object Value { get; set; }
        public Microsoft.UI.Xaml.DataTemplate ValueTemplate { get; set; }
        public Microsoft.UI.Xaml.UIElement Pane { get; set; }
        public Microsoft.UI.Xaml.UIElement TargetControl { get; set; }
        public Microsoft.UI.Xaml.FrameworkElement SemanticZoomOwner { get; set; }
    }
}
";

    [Fact]
    public void Object_Props_Become_Slots_Only_When_Content_Like()
    {
        var result = Run(Stubs + ObjectPropStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Shelf))]
public partial record ShelfElement;
");
        var src = WrapperFor(result, "ShelfElement");
        const string Element = "global::Microsoft.UI.Reactor.Core.Element";

        // Name rule (Header, *Footer) and template companion (BadgeTemplate).
        Assert.Contains($"public {Element}? HeaderContent {{ get; init; }}", src);
        Assert.Contains($"public {Element}? PopupFooterContent {{ get; init; }}", src);
        Assert.Contains($"public {Element}? BadgeContent {{ get; init; }}", src);
        Assert.Contains("public string? Badge { get; init; }", src);
        // A name already ending in Content keeps its string and pairs with {P}Element.
        Assert.Contains("public string? PaneContent { get; init; }", src);
        Assert.Contains($"public {Element}? PaneContentElement {{ get; init; }}", src);
        Assert.DoesNotContain("PaneContentContent", src);
        // A UIElement property is an element slot.
        Assert.Contains($"public {Element}? Pane {{ get; init; }}", src);
        Assert.Contains("c.Pane = __child!;", src);
        // UIElement properties that reference another control are not children to mount.
        Assert.DoesNotContain("TargetControl", src);
        Assert.DoesNotContain("SemanticZoomOwner", src);

        // Not content-like, or data, so they stay values, even Value with a ValueTemplate.
        foreach (var value in new[] { "Banner", "Tag2", "ItemsSource", "SelectedItem", "ItemTemplate", "Value" })
        {
            Assert.Contains($"public object? {value} {{ get; init; }}", src);
            Assert.DoesNotContain(value + "Content", src);
        }
        // Title would need a TitleContent, which the control already has, so it stays a value.
        Assert.Contains("public object? Title { get; init; }", src);
        Assert.DoesNotContain($"{Element}? TitleContent", src);
        // New element parameters come after every value parameter.
        Assert.True(src.IndexOf("object? value = default", StringComparison.Ordinal) < src.IndexOf("? headerContent = null", StringComparison.Ordinal));

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_TextProperty_Naming_A_Control_Member_Is_Not_A_Value_Prop()
    {
        // HeaderText is a real control property, so without the slot owning it the full wrapper
        // would also surface it as a value prop that writes c.HeaderText.
        var result = Run(Stubs + SlotStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""BannerContent"", ControlProperty = ""Banner"", TextProperty = ""HeaderText"")]
public partial record SlotControlElement;
");
        var src = WrapperFor(result, "SlotControlElement");

        Assert.Contains("else if (e.HeaderText is not null) c.Banner = e.HeaderText;", src);
        Assert.DoesNotContain("c.HeaderText =", src);
        Assert.Single(global::System.Text.RegularExpressions.Regex.Matches(src, @"public string\? HeaderText \{ get; init; \}"));

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void ObjectProperties_Mode_And_WrapOneWay_Opt_Out_Of_Inference()
    {
        var result = Run(Stubs + ObjectPropStubs + @"
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Shelf), ObjectProperties = Microsoft.UI.Reactor.Wrappers.ObjectPropertyMode.Value)]
public partial record ValueShelfElement;
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Shelf))]
[Microsoft.UI.Reactor.Wrappers.WrapOneWay(""Header"")]
public partial record OneWayShelfElement;
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Shelf), ObjectProperties = Microsoft.UI.Reactor.Wrappers.ObjectPropertyMode.TextOrElement)]
public partial record AllShelfElement;
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Shelf), AutoDiscover = false, Include = new[] { ""Header"" })]
public partial record IncludedShelfElement;
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Shelf), Exclude = new[] { ""Pane"" })]
public partial record ExcludedShelfElement;
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Shelf))]
public partial record DeclaredShelfElement { public object? Pane { get; init; } }
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Shelf))]
public partial record AutoShelfElement;
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Shelf))]
[Microsoft.UI.Reactor.Wrappers.WrapAlias(""Header"", ""Header"")]
public partial record AliasedShelfElement;
");
        // An alias, even one that keeps the name, keeps the property a value.
        var aliased = WrapperFor(result, "AliasedShelfElement");
        Assert.Contains("public object? Header { get; init; }", aliased);
        Assert.DoesNotContain("HeaderContent", aliased);
        Assert.Contains("BadgeContent", aliased);
        // Positional calls keep their bindings: the inferred wrapper's parameters start with the
        // same names in the same order as the pre-#1797 (Value) shape, and only append new ones.
        static string[] Params(string src) => global::System.Text.RegularExpressions.Regex
            .Matches(src, @"^\s+\S+ @?(\w+) = (?:default|null),?\r?$", global::System.Text.RegularExpressions.RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToArray();
        var before = Params(WrapperFor(result, "ValueShelfElement")).Where(p => p != "pane").ToArray();
        var after = Params(WrapperFor(result, "AutoShelfElement"));
        Assert.True(before.Length > 5, string.Join(",", before));
        Assert.Equal(before, after.Take(before.Length));
        Assert.Contains("headerContent", after.Skip(before.Length));
        // Value: every object property keeps the old object? shape; the UIElement slot remains.
        var values = WrapperFor(result, "ValueShelfElement");
        Assert.Contains("public object? Header { get; init; }", values);
        Assert.Contains("public object? Badge { get; init; }", values);
        Assert.DoesNotContain("HeaderContent", values);
        Assert.Contains("public global::Microsoft.UI.Reactor.Core.Element? Pane { get; init; }", values);

        // WrapOneWay keeps one property a value; the rest are still inferred.
        var oneWay = WrapperFor(result, "OneWayShelfElement");
        Assert.Contains("public object? Header { get; init; }", oneWay);
        Assert.DoesNotContain("HeaderContent", oneWay);
        Assert.Contains("BadgeContent", oneWay);

        // TextOrElement: any non-data name, but data names stay values.
        var all = WrapperFor(result, "AllShelfElement");
        Assert.Contains("public global::Microsoft.UI.Reactor.Core.Element? BannerContent { get; init; }", all);
        Assert.Contains("public global::Microsoft.UI.Reactor.Core.Element? Tag2Content { get; init; }", all);
        Assert.Contains("public object? ItemsSource { get; init; }", all);
        Assert.Contains("public object? Value { get; init; }", all);

        // AutoDiscover = false: the included Header is still inferred (the made-up HeaderContent
        // can't be listed in Include), and nothing that wasn't included becomes a slot.
        var included = WrapperFor(result, "IncludedShelfElement");
        Assert.Contains("public string? Header { get; init; }", included);
        Assert.Contains("public global::Microsoft.UI.Reactor.Core.Element? HeaderContent { get; init; }", included);
        Assert.DoesNotContain("Pane", included);
        Assert.DoesNotContain("Badge", included);

        // Exclude and an author-declared member keep a UIElement property from becoming a slot.
        foreach (var src in new[] { "ExcludedShelfElement", "DeclaredShelfElement" }.Select(name => WrapperFor(result, name)))
        {
            Assert.DoesNotContain("Element? Pane {", src);
            Assert.DoesNotContain("c.Pane = __child", src);
            Assert.Contains("HeaderContent", src);
        }

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Content_Of_An_Items_Host_Becomes_An_Element_Only_Slot_In_Place()
    {
        // With an items host the control's `object Content` is not the content slot, so it is
        // inferred as an element-only Content, in the old value prop's factory position.
        var result = Run(Stubs + @"
namespace Microsoft.UI.Xaml { public class DependencyProperty {} }
namespace App
{
    public class Expanderish : Microsoft.UI.Xaml.Controls.Control
    {
        public static readonly Microsoft.UI.Xaml.DependencyProperty ContentProperty = null!;
        public object Content { get; set; }
        public bool IsOpen { get; set; }
        public System.Collections.Generic.IList<object> Items { get; } = new System.Collections.Generic.List<object>();
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(App.Expanderish))]
public partial record ExpanderishElement;
");
        var src = WrapperFor(result, "ExpanderishElement");
        const string Element = "global::Microsoft.UI.Reactor.Core.Element";

        Assert.Contains($"public {Element}? Content {{ get; init; }}", src);
        Assert.Contains("var __child = ctx.MountChild(e.Content);", src);
        Assert.Contains("c.ClearValue(global::App.Expanderish.ContentProperty)", src);
        Assert.DoesNotContain("string? Content", src);
        Assert.DoesNotContain("ContentElement", src);
        Assert.DoesNotContain("c.Content = v", src);
        // Declared once, and its factory parameter keeps its place ahead of IsOpen and the items.
        Assert.Equal(1, src.Split($"{Element}? Content {{ get; init; }}").Length - 1);
        Assert.True(src.IndexOf($"{Element}? content = default", StringComparison.Ordinal)
            < src.IndexOf("bool? isOpen = default", StringComparison.Ordinal));
        Assert.Contains("params object[] items", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void WrapElementSlot_DescriptorOnly_Slot_Is_Not_Inferred_As_Content()
    {
        // The record's only Element member is the slot: it must not also mount as Content.
        var result = Run(Stubs + SlotStubs + @"
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(App.SlotControl))]
[Microsoft.UI.Reactor.Wrappers.WrapElementSlot(""BannerContent"", ControlProperty = ""Banner"", TextProperty = ""Banner"")]
public partial record SlotControlElement(string? Banner) : Microsoft.UI.Reactor.Core.Element
{
    public Microsoft.UI.Reactor.Core.Element? BannerContent { get; init; }
}
");
        var src = DescriptorFor(result, "SlotControlElement");

        Assert.Contains(".ImperativeBridged(", src);
        Assert.DoesNotContain("GetChild", src);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void DescriptorOnly_Nullable_Items_Coalesce_To_Empty()
    {
        var result = Run(Stubs + @"
#nullable enable
namespace Microsoft.UI.Reactor.Core { public abstract record Element; }
namespace App
{
    public class ListControl : Microsoft.UI.Xaml.Controls.Control
    {
        public System.Collections.Generic.IList<object> Items { get; set; }
    }
}
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(App.ListControl))]
public partial record ListControlElement(Microsoft.UI.Reactor.Core.Element[]? Items) : Microsoft.UI.Reactor.Core.Element;
[Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(App.ListControl))]
public partial record StrictListElement(Microsoft.UI.Reactor.Core.Element[] Items) : Microsoft.UI.Reactor.Core.Element;
");

        Assert.Contains("GetItems:      static e => e.Items ?? (global::System.Collections.Generic.IReadOnlyList<object>)global::System.Array.Empty<object>(),",
            DescriptorFor(result, "ListControlElement"));
        Assert.Contains("GetItems:      static e => e.Items,", DescriptorFor(result, "StrictListElement"));
    }
}
