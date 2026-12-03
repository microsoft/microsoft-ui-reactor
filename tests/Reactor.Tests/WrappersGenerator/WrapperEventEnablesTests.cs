using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.UI.Reactor.Wrappers.Generator;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.WrappersGenerator;

/// <summary>
/// Issue #1794: an event's presence turns on the bool property that gates it
/// (<c>Is{Event}Enabled</c> by convention, or <c>[WrapEvent(Enables = …)]</c>).
/// The generated source is compiled against the real Reactor and WinUI
/// references, so every descriptor channel's projection is type-checked.
/// </summary>
public class WrapperEventEnablesTests
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);
    private static readonly ImmutableArray<MetadataReference> References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        .Select(p => MetadataReference.CreateFromFile(p))
        .ToImmutableArray<MetadataReference>();

    private const string Controls = """
        namespace Lib;
        public sealed class CardActivatedEventArgs { public int Count { get; set; } }
        public class Card : Microsoft.UI.Xaml.Controls.Primitives.ButtonBase
        {
            public static readonly Microsoft.UI.Xaml.DependencyProperty IsClickEnabledProperty = null!;
            public bool IsClickEnabled { get; set; }
        }
        public class Gallery : Microsoft.UI.Xaml.Controls.Control
        {
            public static Microsoft.UI.Xaml.DependencyProperty IsItemClickEnabledProperty => null!;
            public bool IsItemClickEnabled { get; set; }
            public event Microsoft.UI.Xaml.RoutedEventHandler? ItemClick;
            public void Raise() => ItemClick?.Invoke(this, null!);
        }
        public class Tile : Microsoft.UI.Xaml.Controls.Control
        {
            public bool IsOpenable { get; set; }
            public bool IsActivatable { get; set; }
            public bool? IsClosedEnabled { get; set; }
            public event Microsoft.UI.Xaml.RoutedEventHandler? Opened;
            public event Microsoft.UI.Xaml.RoutedEventHandler? Closed;
            public event Windows.Foundation.TypedEventHandler<Tile, CardActivatedEventArgs>? Activated;
            public void Raise() { Opened?.Invoke(this, null!); Closed?.Invoke(this, null!); Activated?.Invoke(this, null!); }
        }
        """;

    private static CSharpCompilation Compilation(string name, string source, params MetadataReference[] libraries) =>
        CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText("using System;\n" + source, ParseOptions)],
            References.AddRange(libraries),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static MetadataReference Library()
    {
        using var stream = new MemoryStream();
        var emitted = Compilation("Lib", Controls).Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static string Generate(string source, string file)
    {
        var result = Run(source);
        Assert.Empty(result.Diagnostics);
        return result.GeneratedTrees.Single(t => Path.GetFileName(t.FilePath) == file)
            .GetText(TestContext.Current.CancellationToken).ToString();
    }

    private static GeneratorDriverRunResult Run(string source)
    {
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new WrapperGenerator().AsSourceGenerator()], parseOptions: ParseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(Compilation("Consumer", source, Library()), out var output, out _);
        var errors = output.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors.Select(e => e.ToString())));
        return driver.GetRunResult();
    }

    private const string Opt = "global::Microsoft.UI.Reactor.Optional<bool>";

    [Fact]
    public void Convention_Pairs_Click_With_DpBacked_IsClickEnabled()
    {
        var src = Generate("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Lib.Card), RegisterAssembly = false)]
            public partial record CardElement;
            """, "CardElement.Wrapper.g.cs");

        Assert.Contains(
            $".OneWay<bool>(static e => e.IsClickEnabled.HasValue ? e.IsClickEnabled : (global::Microsoft.UI.Reactor.Core.CommandBindings.EffectiveCallback(e.OnClick, e.Command) is not null) ? {Opt}.Of(true) : {Opt}.Unset, " +
            "static (c, v) => c.IsClickEnabled = v, global::Lib.Card.IsClickEnabledProperty)", src);
        Assert.Contains($"public {Opt} IsClickEnabled {{ get; init; }}", src);
        // Lib.Card is a ButtonBase, so a Reactor Command with an action enables the click too (issue #1793).
        Assert.Contains("When unset, <c>true</c> is written while <c>OnClick</c> or a <c>Command</c> with an action is set.", src);
        Assert.Contains("public global::System.Action? OnClick { get; init; }", src);
    }

    [Fact]
    public void Paired_Gate_Uses_A_Static_Property_Dependency_Property()
    {
        // WinUI projections expose dependency properties as static properties, not fields.
        var src = Generate("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Lib.Gallery), RegisterAssembly = false)]
            public partial record GalleryElement;
            """, "GalleryElement.Wrapper.g.cs");

        Assert.Contains($"public {Opt} IsItemClickEnabled {{ get; init; }}", src);
        Assert.Contains(
            $".OneWay<bool>(static e => e.IsItemClickEnabled.HasValue ? e.IsItemClickEnabled : (e.OnItemClick is not null) ? {Opt}.Of(true) : {Opt}.Unset, " +
            "static (c, v) => c.IsItemClickEnabled = v, global::Lib.Gallery.IsItemClickEnabledProperty)", src);
        Assert.Contains($"{Opt} isItemClickEnabled = default", src);
    }

    [Fact]
    public void Empty_Enables_Opts_Out_Of_The_Convention()
    {
        var src = Generate("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Lib.Card), RegisterAssembly = false)]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Click", Enables = "")]
            public partial record CardElement;
            """, "CardElement.Wrapper.g.cs");

        Assert.Contains(".OneWay<bool>(static e => e.IsClickEnabled, static (c, v) => c.IsClickEnabled = v, global::Lib.Card.IsClickEnabledProperty)", src);
        Assert.DoesNotContain("e.OnClick is not null", src);
        Assert.Contains("public global::System.Action? OnClick { get; init; }", src);
    }

    [Fact]
    public void Explicit_Enables_Pairs_Other_Names_Without_Changing_Callback_Shapes()
    {
        var src = Generate("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Lib.Tile), RegisterAssembly = false)]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Opened", Enables = "IsOpenable")]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Activated", Enables = "IsActivatable")]
            public partial record TileElement;
            """, "TileElement.Wrapper.g.cs");

        // No dependency property: the skip-write channel writes true while the callback is set.
        Assert.Contains(".OneWayConditional<bool>(static e => e.IsOpenable.HasValue ? e.IsOpenable.Value : true, static (c, v) => c.IsOpenable = v, " +
            "static e => e.IsOpenable.HasValue || e.OnOpened is not null)", src);
        Assert.Contains(".OneWayConditional<bool>(static e => e.IsActivatable.HasValue ? e.IsActivatable.Value : true, static (c, v) => c.IsActivatable = v, " +
            "static e => e.IsActivatable.HasValue || e.OnActivated is not null)", src);
        // An Enables-only attribute keeps the auto-discovered signatures: a routed event stays
        // parameterless (a bare [WrapEvent] would pass RoutedEventArgs), a typed one keeps its args.
        Assert.Contains("public global::System.Action? OnOpened { get; init; }", src);
        Assert.Contains("public global::System.Action<global::Lib.CardActivatedEventArgs>? OnActivated { get; init; }", src);
        // A nullable bool doesn't pair, even under the Is{Event}Enabled name.
        Assert.Contains(".IsClosedEnabled = v", src);
        Assert.Contains("public global::System.Action? OnClosed { get; init; }", src);
        Assert.DoesNotContain("e.OnClosed is not null", src);
    }

    [Fact]
    public void DescriptorOnly_Pairs_Only_Explicit_Enables_In_Each_Record_Channel()
    {
        var conventional = Generate("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Lib.Card))]
            public partial record CardElement : Microsoft.UI.Reactor.Core.Element
            {
                public bool? IsClickEnabled { get; init; }
                public Action? OnClick { get; init; }
                public Action<Lib.Card>[] Setters { get; init; } = [];
            }
            """, "CardElement.Descriptor.g.cs");
        Assert.DoesNotContain("e.OnClick is not null", conventional);

        var nullable = Generate("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Lib.Card), ClearValueOnUnset = true)]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Click", Enables = "IsClickEnabled")]
            public partial record CardElement : Microsoft.UI.Reactor.Core.Element
            {
                public bool? IsClickEnabled { get; init; }
                public Action? OnClick { get; init; }
                public Action<Lib.Card>[] Setters { get; init; } = [];
            }
            """, "CardElement.Descriptor.g.cs");
        Assert.Contains(
            $".OneWay<bool>(static e => e.IsClickEnabled.HasValue ? {Opt}.Of(e.IsClickEnabled.Value) : (e.OnClick is not null) ? {Opt}.Of(true) : {Opt}.Unset, " +
            "static (c, v) => c.IsClickEnabled = v, global::Lib.Card.IsClickEnabledProperty)", nullable);

        var unconditional = Generate("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Lib.Tile))]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Opened", Enables = "IsOpenable")]
            public partial record TileElement : Microsoft.UI.Reactor.Core.Element
            {
                public bool IsOpenable { get; init; }
                public Action? OnOpened { get; init; }
                public Action<Lib.Tile>[] Setters { get; init; } = [];
            }
            """, "TileElement.Descriptor.g.cs");
        Assert.Contains(".OneWay<bool>(static e => e.IsOpenable || e.OnOpened is not null, static (c, v) => c.IsOpenable = v)", unconditional);

        // A typed event needs a bare [WrapEvent] for whole args here; Enables-only defers to it.
        var typed = Generate("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Lib.Tile))]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Activated", Enables = "IsActivatable")]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Activated")]
            public partial record TileElement : Microsoft.UI.Reactor.Core.Element
            {
                public bool? IsActivatable { get; init; }
                public Action<Lib.CardActivatedEventArgs>? OnActivated { get; init; }
                public Action<Lib.Tile>[] Setters { get; init; } = [];
            }
            """, "TileElement.Descriptor.g.cs");
        Assert.Contains("live.OnActivated?.Invoke(args);", typed);
        Assert.Contains("static e => e.IsActivatable.HasValue || e.OnActivated is not null)", typed);
    }

    [Fact]
    public void Several_Events_Can_Enable_The_Same_Bool()
    {
        var src = Generate("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Lib.Tile), RegisterAssembly = false)]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Opened", Enables = "IsOpenable")]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Activated", Enables = "IsOpenable")]
            public partial record TileElement;
            """, "TileElement.Wrapper.g.cs");

        Assert.Contains("static e => e.IsOpenable.HasValue || e.OnActivated is not null || e.OnOpened is not null)", src);
        Assert.Contains("is written while <c>OnActivated</c> or <c>OnOpened</c> is set; it stays <c>true</c> after the callback is removed.", src);
    }

    [Fact]
    public void DescriptorOnly_Optional_Record_Prop_Pairs_Through_The_SkipWrite_Channel()
    {
        var src = Generate("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Lib.Tile))]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Opened", Enables = "IsOpenable")]
            public partial record TileElement : Microsoft.UI.Reactor.Core.Element
            {
                public Microsoft.UI.Reactor.Optional<bool> IsOpenable { get; init; }
                public Action? OnOpened { get; init; }
                public Action<Lib.Tile>[] Setters { get; init; } = [];
            }
            """, "TileElement.Descriptor.g.cs");

        Assert.Contains(".OneWayConditional<bool>(static e => e.IsOpenable.HasValue ? e.IsOpenable.Value : true, static (c, v) => c.IsOpenable = v, " +
            "static e => e.IsOpenable.HasValue || e.OnOpened is not null)", src);
    }

    [Fact]
    public void Explicit_Enables_That_Pairs_Nothing_Warns_REACTORGEN021()
    {
        var excluded = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Lib.Tile), RegisterAssembly = false, Exclude = new[] { "IsOpenable" })]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Opened", Enables = "IsOpenable")]
            public partial record TileElement;
            """);
        var warning = Assert.Single(excluded.Diagnostics);
        Assert.Equal("REACTORGEN021", warning.Id);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("'IsOpenable' isn't surfaced on the element as a one-way bool property", warning.GetMessage());

        var undeclared = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Lib.Tile))]
            [Microsoft.UI.Reactor.Wrappers.WrapEvent("Closed", Enables = "IsOpenable")]
            public partial record TileElement : Microsoft.UI.Reactor.Core.Element
            {
                public bool? IsOpenable { get; init; }
                public Action<Lib.Tile>[] Setters { get; init; } = [];
            }
            """);
        warning = Assert.Single(undeclared.Diagnostics);
        Assert.Equal("REACTORGEN021", warning.Id);
        Assert.Contains("doesn't surface an OnClosed callback", warning.GetMessage());
    }
}