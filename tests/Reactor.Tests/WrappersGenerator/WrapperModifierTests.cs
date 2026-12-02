using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.UI.Reactor.Wrappers.Generator;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.WrappersGenerator;

/// <summary>
/// Spec 058 §15 (issue #1792) — the fluent modifiers a full wrapper gets in its generated
/// <c>{Element}Extensions</c> class. Unlike <see cref="WrapperGeneratorTests"/>, these compile
/// the generated output against the real Reactor and WinUI references and check what calls
/// bind to: an extension sharing its name with the property it sets only works because
/// member lookup drops the non-invocable property, and that is what these pin.
/// </summary>
public class WrapperModifierTests
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);
    private static readonly ImmutableArray<MetadataReference> References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        .Select(p => MetadataReference.CreateFromFile(p))
        .ToImmutableArray<MetadataReference>();

    private const string Control = """
        namespace Local
        {
            public enum Placement { Left, Right }
            public sealed class TestCardChangedEventArgs { public double NewValue { get; } }
            public class TestCard : Microsoft.UI.Xaml.Controls.Control
            {
                public static readonly Microsoft.UI.Xaml.DependencyProperty DescriptionProperty = null!;
                public static readonly Microsoft.UI.Xaml.DependencyProperty TagsProperty = null!;
                public System.Collections.Generic.IEnumerable<string>? Tags { get; set; }
                public string? Header { get; set; }
                public string? Description { get; set; }
                public bool IsClickEnabled { get; set; }
                public Placement Placement { get; set; }
                public new double Opacity { get; set; }
                public double Value { get; set; }
                public object? Content { get; set; }
                public Microsoft.UI.Xaml.UIElement? Footer { get; set; }
        #pragma warning disable CS0067
                public event Windows.Foundation.TypedEventHandler<TestCard, TestCardChangedEventArgs>? ValueChanged;
                public event Microsoft.UI.Xaml.RoutedEventHandler? Click;
        #pragma warning restore CS0067
            }
        }
        """;

    private const string Wrapper = """
        namespace Local
        {
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(TestCard), RegisterAssembly = false)]
            [Microsoft.UI.Reactor.Wrappers.WrapElementSlot("Footer")]
            public partial record TestCardElement;
        }
        """;

    private static (GeneratorDriverRunResult Result, Compilation Output) Run(string source, DiagnosticSeverity failAt = DiagnosticSeverity.Warning)
    {
        var input = CSharpCompilation.Create("Consumer",
            [CSharpSyntaxTree.ParseText("using System;\n" + source, ParseOptions)],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new WrapperGenerator().AsSourceGenerator()], parseOptions: ParseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out _, TestContext.Current.CancellationToken);
        // The generated code must compile warning-free, nullable included (the reference-set
        // binding noise has no source location).
        var errors = output.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity >= failAt && d.Location.IsInSource).ToList();
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
        return (driver.GetRunResult(), output);
    }

    private static string WrapperSource(GeneratorDriverRunResult result, string name = "TestCardElement") =>
        result.GeneratedTrees.Single(t => Path.GetFileName(t.FilePath) == $"{name}.Wrapper.g.cs")
            .GetText(TestContext.Current.CancellationToken).ToString().Replace("\r\n", "\n");

    /// <summary>The method each <c>x.Name(...)</c> call in the user's <c>Use</c> method binds to.</summary>
    private static IMethodSymbol[] CallsIn(Compilation output)
    {
        var tree = output.SyntaxTrees.First();
        var model = output.GetSemanticModel(tree);
        var use = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "Use");
        return use.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax)
            .Select(i => (IMethodSymbol)model.GetSymbolInfo(i, TestContext.Current.CancellationToken).Symbol!)
            .Where(m => m.MethodKind == MethodKind.ReducedExtension)
            .ToArray();
    }

    [Fact]
    public void EverySurfacedMember_GetsATypePreservingModifier_ThatBindsOverItsProperty()
    {
        var (result, output) = Run(Control + Wrapper + """
            namespace Local
            {
                using Microsoft.UI.Reactor;
                public static class Usage
                {
                    public static TestCardElement Use(Microsoft.UI.Reactor.Core.Element child) =>
                        TestCardElement.TestCard()
                            .Header("Title")
                            .Description("Details")
                            .Tags(new[] { "a" })
                            .IsClickEnabled(true)
                            .Placement(Placement.Right)
                            .Value(3)
                            .ValueChanged(v => { })
                            .Content(child)
                            .Footer(child)
                            .Click(() => { });
                }
            }
            """);

        var calls = CallsIn(output);
        Assert.Equal(
            ["Click", "Footer", "Content", "ValueChanged", "Value", "Placement", "IsClickEnabled", "Tags", "Description", "Header"],
            calls.Select(c => c.Name));
        Assert.All(calls, c =>
        {
            Assert.Equal("Local.TestCardElementExtensions", c.ContainingType.ToDisplayString());
            Assert.Equal("Local.TestCardElement", c.ReturnType.ToDisplayString());
        });

        var src = WrapperSource(result);
        // Each modifier sets exactly its own member: the event and the controlled callback set
        // their On* delegates, and Optional<T> members (dependency-property backed or controlled) are
        // built with Optional<T>.Of.
        Assert.Contains("public static TestCardElement Header(this TestCardElement element, string? value)\n        => element with { Header = value };", src);
        Assert.Contains("public static TestCardElement Description(this TestCardElement element, string? value)\n        => element with { Description = global::Microsoft.UI.Reactor.Optional<string>.Of(value!) };", src);
        // An interface-typed Optional<T> cannot use the implicit conversion (CS0029).
        Assert.Contains("public static TestCardElement Tags(this TestCardElement element, global::System.Collections.Generic.IEnumerable<string>? value)\n        => element with { Tags = global::Microsoft.UI.Reactor.Optional<global::System.Collections.Generic.IEnumerable<string>>.Of(value!) };", src);
        Assert.Contains("public static TestCardElement IsClickEnabled(this TestCardElement element, bool value)\n        => element with { IsClickEnabled = value };", src);
        Assert.Contains("public static TestCardElement Value(this TestCardElement element, double value)\n        => element with { Value = global::Microsoft.UI.Reactor.Optional<double>.Of(value) };", src);
        Assert.Contains("public static TestCardElement ValueChanged(this TestCardElement element, global::System.Action<double>? handler)\n        => element with { OnValueChanged = handler };", src);
        Assert.Contains("public static TestCardElement Content(this TestCardElement element, global::Microsoft.UI.Reactor.Core.Element? value)\n        => element with { Content = value };", src);
        Assert.Contains("public static TestCardElement Footer(this TestCardElement element, global::Microsoft.UI.Reactor.Core.Element? value)\n        => element with { Footer = value };", src);
        Assert.Contains("public static TestCardElement Click(this TestCardElement element, global::System.Action? handler)\n        => element with { OnClick = handler };", src);
        Assert.Contains("public static partial class TestCardElementExtensions", src);
        // `On{Event}` would collide with the record's invocable delegate property.
        Assert.DoesNotContain("TestCardElement OnClick(", src);
    }

    [Fact]
    public void CoreModifierNames_AreSkipped_AndReported_SoTheCoreModifierStillBinds()
    {
        var (result, output) = Run(Control + Wrapper + """
            namespace Local
            {
                using Microsoft.UI.Reactor;
                public static class Usage
                {
                    public static TestCardElement Use(TestCardElement card) => card.Opacity(0.5);
                }
            }
            """);

        Assert.DoesNotContain("TestCardElement Opacity(", WrapperSource(result));
        var skipped = Assert.Single(result.Diagnostics);
        Assert.Equal("REACTORGEN017", skipped.Id);
        Assert.Equal(DiagnosticSeverity.Info, skipped.Severity);
        Assert.Contains("'Opacity'", skipped.GetMessage());
        Assert.Contains("core Reactor modifier", skipped.GetMessage());

        var opacity = Assert.Single(CallsIn(output));
        Assert.Equal("Microsoft.UI.Reactor.ElementExtensions", opacity.ContainingType.ToDisplayString());
    }

    [Fact]
    public void AuthorDeclaredMember_WinsOverTheModifier_AndIsReported()
    {
        var (result, _) = Run(Control + """
            namespace Local
            {
                [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(TestCard), RegisterAssembly = false)]
                public partial record TestCardElement
                {
                    public TestCardElement Click(int times) => this;
                }
            }
            """);

        Assert.DoesNotContain("TestCardElement Click(this", WrapperSource(result));
        Assert.Contains(result.Diagnostics, d => d.Id == "REACTORGEN017" && d.GetMessage().Contains("'Click'") && d.GetMessage().Contains("member of the record"));
    }

    [Fact]
    public void HandWrittenExtensionOnTheRecord_IsKeptAndTheModifierSkipped()
    {
        // The shape of Reactor's own RectangleElement.Fill: a hand-written extension on the
        // record. A generated one beside it would make every call ambiguous (CS0121).
        var (result, output) = Run(Control + Wrapper + """
            namespace Local
            {
                public static class HandWritten
                {
                    public static TestCardElement Header(this TestCardElement card, string? header) => card with { Header = header };
                }
                public static class Usage
                {
                    public static TestCardElement Use(TestCardElement card) => card.Header("Title");
                }
            }
            """);

        Assert.DoesNotContain("TestCardElement Header(this", WrapperSource(result));
        Assert.Contains(result.Diagnostics, d => d.Id == "REACTORGEN017" && d.GetMessage().Contains("'Header'") && d.GetMessage().Contains("hand-written extension"));
        Assert.Equal("Local.HandWritten", Assert.Single(CallsIn(output)).ContainingType.ToDisplayString());
    }

    [Fact]
    public void GenerateModifiersFalse_EmitsNoModifiersAndNoDiagnostics()
    {
        var (result, _) = Run(Control + """
            namespace Local
            {
                [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(TestCard), RegisterAssembly = false, GenerateModifiers = false)]
                public partial record TestCardElement;
            }
            """);

        Assert.DoesNotContain("TestCardElementExtensions", WrapperSource(result));
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void AuthorStaticPartialClass_MergesWithTheGeneratedOne()
    {
        var (result, output) = Run(Control + Wrapper + """
            namespace Local
            {
                internal static partial class TestCardElementExtensions
                {
                    public static TestCardElement Titled(this TestCardElement card) => card.Header("Title");
                }
                public static class Usage
                {
                    public static TestCardElement Use(TestCardElement card) => card.Titled();
                }
            }
            """);

        Assert.Contains("\nstatic partial class TestCardElementExtensions", WrapperSource(result));
        Assert.Equal("Local.TestCardElementExtensions", Assert.Single(CallsIn(output)).ContainingType.ToDisplayString());
    }

    [Fact]
    public void ConflictingAuthorType_SkipsTheModifiersWithAWarning()
    {
        var (result, _) = Run(Control + Wrapper + "namespace Local { public class TestCardElementExtensions {} }", failAt: DiagnosticSeverity.Error);

        Assert.DoesNotContain("static partial class TestCardElementExtensions", WrapperSource(result));
        var conflict = Assert.Single(result.Diagnostics, d => d.Id == "REACTORGEN018");
        Assert.Equal(DiagnosticSeverity.Warning, conflict.Severity);
    }
}
