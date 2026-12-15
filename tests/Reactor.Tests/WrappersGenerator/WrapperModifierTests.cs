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
/// Spec 058 §5.5 (issue #1792) — the fluent modifiers a full wrapper gets in its generated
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
                public bool? IsThreeState { get; set; }
                public Placement Placement { get; set; }
                public new double Opacity { get; set; }
                public double Value { get; set; }
                // Non-nullable on the control (a `string?` one trips existing descriptor nullable
                // warnings); the modifier must still accept null as an explicit value.
                public string Selection { get; set; } = "";
                public object? Content { get; set; }
                public Microsoft.UI.Xaml.UIElement? Footer { get; set; }
                public object? Badge { get; set; }
                public Microsoft.UI.Xaml.Controls.IconElement? HeaderIcon { get; set; }
        #pragma warning disable CS0067
                public event Windows.Foundation.TypedEventHandler<TestCard, TestCardChangedEventArgs>? ValueChanged;
                public event Microsoft.UI.Xaml.RoutedEventHandler? Click;
                public event Windows.Foundation.TypedEventHandler<TestCard, TestCardChangedEventArgs>? SelectionChanged;
                public event Windows.Foundation.TypedEventHandler<TestCard, TestCardChangedEventArgs>? Committed;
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
                            .IsClickEnabled()
                            .IsThreeState(null)
                            .Placement(Placement.Right)
                            .Value(3)
                            .ValueChanged(v => { })
                            .Selection(null)
                            .Content(child)
                            .Footer(child)
                            .Click(() => { })
                            .Committed(args => { });
                }
            }
            """);

        var calls = CallsIn(output);
        Assert.Equal(
            ["Committed", "Click", "Footer", "Content", "Selection", "ValueChanged", "Value", "Placement", "IsThreeState", "IsClickEnabled", "Tags", "Description", "Header"],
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
        // A bool flag defaults to true like `.IsEnabled()`; a tri-state bool? does not.
        Assert.Contains("public static TestCardElement IsClickEnabled(this TestCardElement element, bool value = true)\n        => element with { IsClickEnabled = value };", src);
        Assert.Contains("public static TestCardElement IsThreeState(this TestCardElement element, bool? value)\n        => element with { IsThreeState = global::Microsoft.UI.Reactor.Optional<bool?>.Of(value) };", src);
        Assert.Contains("public static TestCardElement Committed(this TestCardElement element, global::System.Action<global::Local.TestCardChangedEventArgs>? handler)\n        => element with { OnCommitted = handler };", src);
        // A controlled reference prop takes null as an explicit value (Optional<T>.Of(null), not Unset).
        Assert.Contains("public static TestCardElement Selection(this TestCardElement element, string? value)\n        => element with { Selection = global::Microsoft.UI.Reactor.Optional<string>.Of(value!) };", src);
        Assert.Contains("public static TestCardElement Value(this TestCardElement element, double value)\n        => element with { Value = global::Microsoft.UI.Reactor.Optional<double>.Of(value) };", src);
        Assert.Contains("public static TestCardElement ValueChanged(this TestCardElement element, global::System.Action<double>? handler)\n        => element with { OnValueChanged = handler };", src);
        Assert.Contains("public static TestCardElement Content(this TestCardElement element, global::Microsoft.UI.Reactor.Core.Element? value)\n        => element with { Content = value };", src);
        Assert.Contains("public static TestCardElement Footer(this TestCardElement element, global::Microsoft.UI.Reactor.Core.Element? value)\n        => element with { Footer = value };", src);
        Assert.Contains("public static TestCardElement Click(this TestCardElement element, global::System.Action? handler)\n        => element with { OnClick = handler };", src);
        // .Click(...) sets OnClick, the member #1803's pairing reads, so it also turns on IsClickEnabled.
        Assert.Contains("e.OnClick is not null", src);
        Assert.Contains("public static partial class TestCardElementExtensions", src);
        // `On{Event}` would collide with the record's invocable delegate property.
        Assert.DoesNotContain("TestCardElement OnClick(", src);
    }

    [Fact]
    public void TextOrElementSlot_GetsAModifierForBothMembers()
    {
        // [WrapElementSlot(TextProperty = ...)] (spec 058, #1799) surfaces an Element? slot and
        // the string written while it is null; both get a modifier.
        var (result, output) = Run(Control + """
            namespace Local
            {
                [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(TestCard), RegisterAssembly = false)]
                [Microsoft.UI.Reactor.Wrappers.WrapElementSlot("BadgeContent", ControlProperty = "Badge", TextProperty = "Badge")]
                public partial record TestCardElement;
                public static class Usage
                {
                    public static TestCardElement Use(TestCardElement card, Microsoft.UI.Reactor.Core.Element child) =>
                        card.Badge("New").BadgeContent(child);
                }
            }
            """);

        var src = WrapperSource(result);
        Assert.Contains("public static TestCardElement Badge(this TestCardElement element, string? value)\n        => element with { Badge = value };", src);
        Assert.Contains("public static TestCardElement BadgeContent(this TestCardElement element, global::Microsoft.UI.Reactor.Core.Element? value)\n        => element with { BadgeContent = value };", src);
        Assert.All(CallsIn(output), c => Assert.Equal("Local.TestCardElementExtensions", c.ContainingType.ToDisplayString()));
        Assert.Equal(2, CallsIn(output).Length);
    }

    [Fact]
    public void IconSlot_ModifierTakesIconData()
    {
        // An IconElement-typed slot is IconData? on the record (#1795), so its modifier takes
        // IconData too: `card.HeaderIcon(FontIcon(...))`, not an element.
        var (result, output) = Run(Control + """
            namespace Local
            {
                [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(TestCard), RegisterAssembly = false)]
                [Microsoft.UI.Reactor.Wrappers.WrapElementSlot("HeaderIcon")]
                public partial record TestCardElement;
                public static class Usage
                {
                    public static TestCardElement Use(TestCardElement card) =>
                        card.HeaderIcon(Microsoft.UI.Reactor.Factories.FontIcon("\uE701"));
                }
            }
            """);

        Assert.Contains("public static TestCardElement HeaderIcon(this TestCardElement element, global::Microsoft.UI.Reactor.Core.IconData? value)\n        => element with { HeaderIcon = value };", WrapperSource(result));
        Assert.Equal("Local.TestCardElementExtensions", Assert.Single(CallsIn(output)).ContainingType.ToDisplayString());
    }

    [Fact]
    public void SlotMemberTheAuthorDeclares_GetsNoModifierAndNoDiagnostic()
    {
        // The record's own slot member decides its type (#1795); like any author-declared
        // member, it is the author's to give a modifier.
        var (result, _) = Run(Control + """
            namespace Local
            {
                [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(TestCard), RegisterAssembly = false)]
                [Microsoft.UI.Reactor.Wrappers.WrapElementSlot("HeaderIcon")]
                public partial record TestCardElement
                {
                    public Microsoft.UI.Reactor.Core.Element? HeaderIcon { get; init; }
                }
            }
            """);

        Assert.DoesNotContain("TestCardElement HeaderIcon(this", WrapperSource(result));
        Assert.DoesNotContain(result.Diagnostics, d => d.GetMessage().Contains("'HeaderIcon'"));
    }

    [Fact]
    public void InferredSlots_GetModifiers_AndClickKeepsItsEnabledPairing()
    {
        // A SettingsCard-shaped control with no slot attributes: object Header/Description become
        // inferred text-or-element slots (#1808), IconElement properties icon slots, and Click
        // sets OnClick, which turns on IsClickEnabled (#1803).
        var (result, output) = Run("""
            namespace Local
            {
                public class Card : Microsoft.UI.Xaml.Controls.Control
                {
                    public object? Header { get; set; }
                    public object? Description { get; set; }
                    public Microsoft.UI.Xaml.Controls.IconElement? HeaderIcon { get; set; }
                    public Microsoft.UI.Xaml.Controls.IconElement? ActionIcon { get; set; }
                    public bool IsClickEnabled { get; set; }
            #pragma warning disable CS0067
                    public event Microsoft.UI.Xaml.RoutedEventHandler? Click;
            #pragma warning restore CS0067
                }
                [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Card), RegisterAssembly = false)]
                public partial record CardElement;
                public static class Usage
                {
                    public static CardElement Use(CardElement card, Microsoft.UI.Reactor.Core.Element child) =>
                        card.Header("Title").HeaderContent(child)
                            .Description("Details").DescriptionContent(child)
                            .HeaderIcon(Microsoft.UI.Reactor.Factories.FontIcon("\uE701"))
                            .ActionIcon(Microsoft.UI.Reactor.Factories.FontIcon("\uE702"))
                            .Click(() => { });
                }
            }
            """);

        var calls = CallsIn(output);
        Assert.Equal(["Click", "ActionIcon", "HeaderIcon", "DescriptionContent", "Description", "HeaderContent", "Header"], calls.Select(c => c.Name));
        Assert.All(calls, c => Assert.Equal("Local.CardElementExtensions", c.ContainingType.ToDisplayString()));
        var src = WrapperSource(result, "CardElement");
        Assert.Contains("public static CardElement Header(this CardElement element, string? value)", src);
        Assert.Contains("public static CardElement HeaderContent(this CardElement element, global::Microsoft.UI.Reactor.Core.Element? value)", src);
        Assert.Contains("public static CardElement HeaderIcon(this CardElement element, global::Microsoft.UI.Reactor.Core.IconData? value)", src);
        Assert.Contains("e.OnClick is not null", src);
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
        Assert.Equal("REACTORGEN022", skipped.Id);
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
        Assert.Contains(result.Diagnostics, d => d.Id == "REACTORGEN022" && d.GetMessage().Contains("'Click'") && d.GetMessage().Contains("member of the record"));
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
        Assert.Contains(result.Diagnostics, d => d.Id == "REACTORGEN022" && d.GetMessage().Contains("'Header'") && d.GetMessage().Contains("hand-written extension"));
        Assert.Equal("Local.HandWritten", Assert.Single(CallsIn(output)).ContainingType.ToDisplayString());
    }

    [Fact]
    public void ProjectExtensionForEveryElement_IsNotOutranked()
    {
        // A non-generic generated Header(this TestCardElement) would silently win over the
        // app's own element-wide modifier, as it would over a core one.
        var (result, output) = Run(Control + Wrapper + """
            namespace Local
            {
                public static class AppModifiers
                {
                    public static T Header<T>(this T element, string? header) where T : Microsoft.UI.Reactor.Core.Element => element;
                }
                public static class Usage
                {
                    public static TestCardElement Use(TestCardElement card) => card.Header("Title");
                }
            }
            """);

        Assert.DoesNotContain("TestCardElement Header(this", WrapperSource(result));
        Assert.Contains(result.Diagnostics, d => d.Id == "REACTORGEN022" && d.GetMessage().Contains("'Header'") && d.GetMessage().Contains("every element"));
        Assert.Equal("Local.AppModifiers", Assert.Single(CallsIn(output)).ContainingType.ToDisplayString());
    }

    [Fact]
    public void OrdinaryMemberInTheAuthorsHalf_BlocksTheSameNamedModifier()
    {
        // `this` is not part of a C# signature: a plain static Header(TestCardElement, string?)
        // in the merged class would collide with the generated extension (CS0111).
        var (result, _) = Run(Control + Wrapper + """
            namespace Local
            {
                public static partial class TestCardElementExtensions
                {
                    public static TestCardElement Header(TestCardElement card, string? header) => card with { Header = header };
                }
            }
            """);

        Assert.DoesNotContain("TestCardElement Header(this", WrapperSource(result));
        Assert.Contains("TestCardElement Description(this", WrapperSource(result));
        Assert.Contains(result.Diagnostics, d => d.Id == "REACTORGEN022" && d.GetMessage().Contains("'Header'") && d.GetMessage().Contains("already declared in 'TestCardElementExtensions'"));
    }

    [Fact]
    public void TwoMembersWantingOneName_KeepTheFirstAndReportTheOther()
    {
        // Placement aliased to ValueChanged: the aliased prop's modifier and the controlled
        // Value's callback modifier both want `ValueChanged`. Two same-named extensions would be
        // a duplicate or an ambiguous overload.
        var (result, _) = Run(Control + """
            namespace Local
            {
                [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(TestCard), RegisterAssembly = false)]
                [Microsoft.UI.Reactor.Wrappers.WrapAlias("ValueChanged", "Placement")]
                public partial record TestCardElement;
            }
            """);

        var src = WrapperSource(result);
        Assert.Contains("public static TestCardElement ValueChanged(this TestCardElement element, global::System.Action<double>? handler)", src);
        Assert.Single(global::System.Text.RegularExpressions.Regex.Matches(src, @"TestCardElement ValueChanged\("));
        Assert.Contains(result.Diagnostics, d => d.Id == "REACTORGEN022" && d.GetMessage().Contains("'ValueChanged'") && d.GetMessage().Contains("another generated modifier"));
    }

    [Fact]
    public void InternalRecord_MergedIntoAPublicHalf_KeepsItsModifiersInternal()
    {
        // The author's public half sets the class's accessibility; the generated methods must
        // not expose the internal record (CS0050/CS0051), which Run's compile check catches.
        var (result, _) = Run(Control + """
            namespace Local
            {
                [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(TestCard), RegisterAssembly = false)]
                internal partial record TestCardElement;
                public static partial class TestCardElementExtensions { }
            }
            """);

        Assert.Contains("internal static TestCardElement Header(this TestCardElement element, string? value)", WrapperSource(result));
    }

    [Fact]
    public void SlotNamedLikeTheGeneratedClass_IsSkipped()
    {
        // A member cannot share its enclosing type's name (CS0542).
        var (result, _) = Run(Control + """
            namespace Local
            {
                [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(TestCard), RegisterAssembly = false)]
                [Microsoft.UI.Reactor.Wrappers.WrapElementSlot("TestCardElementExtensions", ControlProperty = "Footer")]
                public partial record TestCardElement;
            }
            """);

        Assert.DoesNotContain("TestCardElement TestCardElementExtensions(this", WrapperSource(result));
        Assert.Contains(result.Diagnostics, d => d.Id == "REACTORGEN022" && d.GetMessage().Contains("the name of the generated class"));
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
        var conflict = Assert.Single(result.Diagnostics, d => d.Id == "REACTORGEN023");
        Assert.Equal(DiagnosticSeverity.Warning, conflict.Severity);
    }
}
