using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.UI.Reactor.Wrappers.Generator;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.WrappersGenerator;

public class WrapperMetadataRegistrationTests
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);
    private static readonly ImmutableArray<MetadataReference> References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        .Select(p => MetadataReference.CreateFromFile(p))
        .ToImmutableArray<MetadataReference>();

    private const string ProviderBody = """
        : Microsoft.UI.Xaml.Markup.IXamlMetadataProvider
        {
            public Microsoft.UI.Xaml.Markup.IXamlType GetXamlType(Type type) => null!;
            public Microsoft.UI.Xaml.Markup.IXamlType GetXamlType(string name) => null!;
            public Microsoft.UI.Xaml.Markup.XmlnsDefinition[] GetXmlnsDefinitions() => [];
        }
        """;

    private static CSharpCompilation Compilation(string name, string source, params MetadataReference[] libraries) =>
        Compilation(name, source, OutputKind.DynamicallyLinkedLibrary, libraries);

    private static CSharpCompilation Compilation(string name, string source, OutputKind kind, params MetadataReference[] libraries) =>
        CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText("using System;\n" + source, ParseOptions)],
            References.AddRange(libraries),
            new CSharpCompilationOptions(kind, nullableContextOptions: NullableContextOptions.Enable));

    private static MetadataReference Library(string name, string providers)
    {
        var compilation = Compilation(name, $$"""
            namespace {{name}};
            public class TestControl : Microsoft.UI.Xaml.Controls.Control {}
            {{providers}}
            """);
        return Emitted(compilation);
    }

    private static MetadataReference Emitted(CSharpCompilation compilation)
    {
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static GeneratorDriverRunResult Run(string source, params MetadataReference[] libraries) =>
        Run(source, OutputKind.DynamicallyLinkedLibrary, libraries);

    private static GeneratorDriverRunResult Run(string source, OutputKind kind, params MetadataReference[] libraries)
    {
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new WrapperGenerator().AsSourceGenerator()], parseOptions: ParseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(Compilation("Consumer", source, kind, libraries), out var output, out _);
        Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error));
        return driver.GetRunResult();
    }

    private static string Wrapper(GeneratorDriverRunResult result, string name = "TestElement") =>
        result.GeneratedTrees.Single(t => Path.GetFileName(t.FilePath) == $"{name}.Wrapper.g.cs")
            .GetText(TestContext.Current.CancellationToken).ToString();

    private static string Descriptor(GeneratorDriverRunResult result, string name) =>
        result.GeneratedTrees.Single(t => Path.GetFileName(t.FilePath) == $"{name}.Descriptor.g.cs")
            .GetText(TestContext.Current.CancellationToken).ToString();

    [Fact]
    public void ReferencedProviders_AreStaticallyConstructed_ForEachWrappersOwnLibrary()
    {
        var first = Library("First", "public class Provider " + ProviderBody);
        var second = Library("Second", "public class Container { public class Provider " + ProviderBody + " }");
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(First.TestControl))]
            public partial record FirstElement;
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(First.TestControl))]
            public partial record AnotherFirstElement;
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Second.TestControl))]
            public partial record SecondElement;
            """, first, second);

        foreach (var name in new[] { "FirstElement", "AnotherFirstElement", "SecondElement" })
        {
            var source = Wrapper(result, name);
            var provider = name == "SecondElement" ? "Second.Container.Provider" : "First.Provider";
            Assert.Contains($"static {name}()\n    {{\n        global::Microsoft.UI.Reactor.ReactorApp.RegisterControlAssembly(new global::{provider}());",
                source.Replace("\r\n", "\n"));
            Assert.DoesNotContain("TryRegisterControlAssembly", source);
            Assert.DoesNotContain("ModuleInitializer", source);
        }
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void CodeOnlyLibrary_KeepsTolerantRegistration()
    {
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(CodeOnly.TestControl))]
            public partial record TestElement;
            """, Library("CodeOnly", ""));

        Assert.Contains("TryRegisterControlAssembly(typeof(global::CodeOnly.TestControl).Assembly)", Wrapper(result));
        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData("internal class Provider")]
    [InlineData("public class Provider<T>")]
    [InlineData("public class Outer<T> { public class Provider", "}")]
    [InlineData("internal class Outer { public class Provider", "}")]
    [InlineData("public class Provider", "", "private Provider() {}")]
    [InlineData("public class Provider", "", "public required string Name { get; init; }")]
    [InlineData("public class Provider", "", "public Provider(int value) {}")]
    public void NonConstructibleProviders_WarnAndKeepJitFallback(string declaration, string suffix = "", string member = "")
    {
        var body = ProviderBody.Replace("public Microsoft.UI.Xaml.Markup.IXamlType GetXamlType(Type", member + "\npublic Microsoft.UI.Xaml.Markup.IXamlType GetXamlType(Type");
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Unsupported.TestControl))]
            public partial record TestElement;
            """, Library("Unsupported", declaration + body + suffix));

        Assert.Contains("TryRegisterControlAssembly(typeof(global::Unsupported.TestControl).Assembly)", Wrapper(result));
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("REACTORGEN016", diagnostic.Id);
        Assert.Contains("RegisterAssembly = false", diagnostic.GetMessage());
    }

    [Fact]
    public void AmbiguousProviders_AreNotChosenByEnumerationOrder()
    {
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Ambiguous.TestControl))]
            public partial record TestElement;
            """, Library("Ambiguous", "public class One " + ProviderBody + " public class Two " + ProviderBody));

        Assert.Contains("TryRegisterControlAssembly", Wrapper(result));
        Assert.Equal("REACTORGEN016", Assert.Single(result.Diagnostics).Id);
    }

    [Fact]
    public void ExplicitOptOut_AndDescriptorOnly_DoNotRegisterOrWarn()
    {
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Custom.TestControl), RegisterAssembly = false)]
            public partial record TestElement;
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Custom.TestControl), RegisterAssembly = false)]
            public partial record DescriptorElement : Microsoft.UI.Reactor.Core.Element
            {
                public Action<Custom.TestControl>[] Setters { get; init; } = [];
            }
            """, Library("Custom", "public class One " + ProviderBody + " public class Two " + ProviderBody));

        Assert.All(result.GeneratedTrees, tree => Assert.DoesNotContain("RegisterControlAssembly",
            tree.GetText(TestContext.Current.CancellationToken).ToString()));
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void DescriptorOnly_WithoutRegisterAssembly_WarnsForAThirdPartyLibraryWithMetadata()
    {
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Lib.TestControl))]
            public partial record DescriptorElement : Microsoft.UI.Reactor.Core.Element
            {
                public Action<Lib.TestControl>[] Setters { get; init; } = [];
            }
            """, Library("Lib", "public class Provider " + ProviderBody));

        Assert.DoesNotContain("RegisterControlAssembly", Descriptor(result, "DescriptorElement"));
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("REACTORGEN019", diagnostic.Id);
        Assert.Contains("'Lib'", diagnostic.GetMessage());
    }

    [Fact]
    public void SubclassOfAWinUIControl_ProbesOnlyItsOwnAssembly()
    {
        // The base walk stops at WinUI, whose metadata is always loaded, so a local subclass of a
        // WinUI control keeps the tolerant probe of its own assembly and gets no warning.
        var result = Run("""
            internal sealed class LocalControl : Microsoft.UI.Xaml.Controls.Control {}
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(LocalControl), RegisterAssembly = true)]
            public partial record DescriptorElement : Microsoft.UI.Reactor.Core.Element
            {
                internal Action<LocalControl>[] Setters { get; init; } = [];
            }
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(LocalControl))]
            public partial record QuietElement : Microsoft.UI.Reactor.Core.Element
            {
                internal Action<LocalControl>[] Setters { get; init; } = [];
            }
            """);

        var source = Descriptor(result, "DescriptorElement");
        Assert.Contains("TryRegisterControlAssembly(typeof(global::LocalControl).Assembly)", source);
        Assert.DoesNotContain("RegisterControlAssembly(new ", source);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void DescriptorOnly_RegisterAssemblyOptIn_RegistersTheControlsProvider()
    {
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Lib.TestControl), RegisterAssembly = true)]
            public partial record DescriptorElement : Microsoft.UI.Reactor.Core.Element
            {
                public Action<Lib.TestControl>[] Setters { get; init; } = [];
            }
            """, Library("Lib", "public class Provider " + ProviderBody));

        var source = Descriptor(result, "DescriptorElement");
        Assert.Contains("RegisterControlAssembly(new global::Lib.Provider())", source);
        Assert.Contains("public static readonly", source);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void SourceSubclass_RegistersItsBaseLibrarysProvider_AndKeepsTheDescriptorInternal()
    {
        // A library's internal subclass of a third-party control has no XAML of its own; the
        // default style lives with the base control.
        var result = Run("""
            internal sealed class LocalControl : Lib.TestControl {}
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(LocalControl), RegisterAssembly = true)]
            public partial record DescriptorElement : Microsoft.UI.Reactor.Core.Element
            {
                internal Action<LocalControl>[] Setters { get; init; } = [];
            }
            """, Library("Lib", "public class Provider " + ProviderBody));

        var source = Descriptor(result, "DescriptorElement");
        Assert.Contains("RegisterControlAssembly(new global::Lib.Provider())", source);
        // A class library's own XAML provider is emitted after the generator runs, so its
        // assembly is still probed.
        Assert.Contains("TryRegisterControlAssembly(typeof(global::LocalControl).Assembly)", source);
        Assert.Contains("internal static readonly", source);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void FullWrapper_OfAnInternalSubclass_KeepsTheControlTypedMembersInternal()
    {
        // Run() fails on any compile error, so this also proves the public record compiles while
        // its Setters, Set and factory name an internal control.
        var result = Run("""
            internal sealed class LocalControl : Lib.TestControl {}
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(LocalControl), RegisterAssembly = false)]
            public partial record LocalElement;
            """, Library("Lib", ""));

        var source = Wrapper(result, "LocalElement");
        Assert.Contains("internal global::System.Action<global::LocalControl>[] Setters { get; init; }", source);
        Assert.Contains("internal LocalElement Set(", source);
        Assert.Contains("internal static LocalElement LocalControl(", source);
        Assert.Contains("internal static readonly", source);
        Assert.DoesNotContain("public static LocalElement LocalControl(", source);
    }

    [Fact]
    public void SourceSubclass_InAnApp_RegistersOnlyTheBaseLibrarysProvider()
    {
        // An app's own provider is registered by its Application, so only the base library's is added.
        var result = Run("""
            internal sealed class LocalControl : Lib.TestControl {}
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(LocalControl), RegisterAssembly = true)]
            public partial record DescriptorElement : Microsoft.UI.Reactor.Core.Element
            {
                internal Action<LocalControl>[] Setters { get; init; } = [];
            }
            public static class Program { public static void Main() {} }
            """, OutputKind.WindowsApplication, Library("Lib", "public class Provider " + ProviderBody));

        var source = Descriptor(result, "DescriptorElement");
        Assert.Contains("RegisterControlAssembly(new global::Lib.Provider())", source);
        Assert.DoesNotContain("TryRegisterControlAssembly", source);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void SourceSubclass_SkipsACodeOnlyIntermediateLibrary()
    {
        var toolkit = Library("Lib", "public class Provider " + ProviderBody);
        var middle = Emitted(Compilation("Middle", "namespace Middle; public class MiddleControl : Lib.TestControl {}", toolkit));
        var result = Run("""
            internal sealed class LocalControl : Middle.MiddleControl {}
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(LocalControl), RegisterAssembly = true)]
            public partial record DescriptorElement : Microsoft.UI.Reactor.Core.Element
            {
                internal Action<LocalControl>[] Setters { get; init; } = [];
            }
            """, toolkit, middle);

        Assert.Contains("RegisterControlAssembly(new global::Lib.Provider())", Descriptor(result, "DescriptorElement"));
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void ReferencedCodeOnlySubclass_RegistersItsBaseLibrarysProvider()
    {
        var toolkit = Library("Lib", "public class Provider " + ProviderBody);
        var middle = Emitted(Compilation("Middle", "namespace Middle; public class MiddleControl : Lib.TestControl {}", toolkit));
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Middle.MiddleControl), RegisterAssembly = true)]
            public partial record DescriptorElement : Microsoft.UI.Reactor.Core.Element
            {
                public Action<Middle.MiddleControl>[] Setters { get; init; } = [];
            }
            """, toolkit, middle);

        var source = Descriptor(result, "DescriptorElement");
        Assert.Contains("RegisterControlAssembly(new global::Lib.Provider())", source);
        Assert.DoesNotContain("TryRegisterControlAssembly", source);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void SourceSubclass_ReportsAndProbesTheBaseLibraryWhenItsProvidersAreAmbiguous()
    {
        var result = Run("""
            internal sealed class LocalControl : Ambiguous.TestControl {}
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(LocalControl), RegisterAssembly = true)]
            public partial record DescriptorElement : Microsoft.UI.Reactor.Core.Element
            {
                internal Action<LocalControl>[] Setters { get; init; } = [];
            }
            """, Library("Ambiguous", "public class One " + ProviderBody + " public class Two " + ProviderBody));

        Assert.Contains("TryRegisterControlAssembly(typeof(global::Ambiguous.TestControl).Assembly)", Descriptor(result, "DescriptorElement"));
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("REACTORGEN016", diagnostic.Id);
        Assert.Contains("'Ambiguous'", diagnostic.GetMessage());
    }

    [Fact]
    public void FullWrapper_TextSlot_Compiles()
    {
        // The generated text property, factory parameter and text-or-element bridge must compile
        // against the real Reactor and WinUI surfaces, not just read right.
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Slots.BannerControl), RegisterAssembly = false)]
            [Microsoft.UI.Reactor.Wrappers.WrapElementSlot("BannerContent", ControlProperty = "Banner", TextProperty = "BannerText")]
            public partial record BannerElement;
            """, Library("Slots", """
                public class BannerControl : Microsoft.UI.Xaml.Controls.Control
                {
                    public static Microsoft.UI.Xaml.DependencyProperty BannerProperty { get; } = null!;
                    public object? Banner { get; set; }
                }
                """));

        var source = Wrapper(result, "BannerElement");
        Assert.Contains("public string? BannerText { get; init; }", source);
        Assert.Contains("string? bannerText = null", source);
        Assert.Contains("GetProperty = static () => global::Slots.BannerControl.BannerProperty,", source);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void FullWrapper_InferredSlots_Compile()
    {
        // Slots inferred with no attribute (issue #1797), including a DP-backed IconElement that
        // is read through GetValue, compile against the real Reactor and WinUI surfaces.
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Slots.CardControl), RegisterAssembly = false)]
            public partial record CardElement;
            """, Library("Slots", """
                public class CardControl : Microsoft.UI.Xaml.Controls.Control
                {
                    public static readonly Microsoft.UI.Xaml.DependencyProperty HeaderProperty = null!;
                    public static readonly Microsoft.UI.Xaml.DependencyProperty ActionIconProperty = null!;
                    public object? Header { get; set; }
                    public Microsoft.UI.Xaml.Controls.IconElement? ActionIcon { get; set; }
                }
                """));

        var source = Wrapper(result, "CardElement");
        Assert.Contains("public string? Header { get; init; }", source);
        Assert.Contains("HeaderContent { get; init; }", source);
        Assert.Contains("GetProperty = static () => global::Slots.CardControl.ActionIconProperty,", source);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void FullWrapper_DpTextSlot_ElementSlot_Compiles()
    {
        // A dependency-property-backed text-or-element slot emits one ElementSlot call; its
        // options must compile against the real Reactor and WinUI surface.
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Slots.DpBannerControl), RegisterAssembly = false)]
            [Microsoft.UI.Reactor.Wrappers.WrapElementSlot("BannerContent", ControlProperty = "Banner", TextProperty = "BannerText")]
            public partial record DpBannerElement;
            """, Library("Slots", """
            public class DpBannerControl : Microsoft.UI.Xaml.Controls.Control
            {
                public static readonly Microsoft.UI.Xaml.DependencyProperty BannerProperty = null!;
                public object? Banner { get; set; }
            }
            """));

        var source = Wrapper(result, "DpBannerElement");
        Assert.Contains(".ElementSlot(new global::Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ElementSlotOptions<DpBannerElement, global::Slots.DpBannerControl>", source);
        Assert.Contains("GetProperty = static () => global::Slots.DpBannerControl.BannerProperty,", source);
        Assert.Contains("Read = static c => c.Banner,", source);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void FullWrapper_DpSlot_With_Private_Getter_Compiles()
    {
        // A slot only needs a public setter. With a hidden getter the slot reads through the
        // dependency property, so the wrapper compiles; it must not emit the typed Read.
        var result = Run("""
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Slots.HiddenBannerControl), RegisterAssembly = false)]
            [Microsoft.UI.Reactor.Wrappers.WrapElementSlot("BannerContent", ControlProperty = "Banner")]
            public partial record HiddenBannerElement;
            """, Library("Slots", """
            public class HiddenBannerControl : Microsoft.UI.Xaml.Controls.Control
            {
                public static readonly Microsoft.UI.Xaml.DependencyProperty BannerProperty = null!;
                public object? Banner { private get => GetValue(BannerProperty); set => SetValue(BannerProperty, value); }
            }
            """));

        var source = Wrapper(result, "HiddenBannerElement");
        Assert.Contains("GetProperty = static () => global::Slots.HiddenBannerControl.BannerProperty,", source);
        Assert.DoesNotContain("Read = static c => c.Banner", source);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void SourceProvider_IsSelectedWithoutConstructingAnApplication()
    {
        var result = Run("""
            namespace Local;
            public class TestControl : Microsoft.UI.Xaml.Controls.Control {}
            public class App : Microsoft.UI.Xaml.Application, Microsoft.UI.Xaml.Markup.IXamlMetadataProvider
            {
                public Microsoft.UI.Xaml.Markup.IXamlType GetXamlType(Type type) => null!;
                public Microsoft.UI.Xaml.Markup.IXamlType GetXamlType(string name) => null!;
                public Microsoft.UI.Xaml.Markup.XmlnsDefinition[] GetXmlnsDefinitions() => [];
            }
            """ + "public class Provider " + ProviderBody + """
            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(TestControl))]
            public partial record TestElement;
            """);

        Assert.Contains("RegisterControlAssembly(new global::Local.Provider())", Wrapper(result));
        Assert.Empty(result.Diagnostics);
    }
}
