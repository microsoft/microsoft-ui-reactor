using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.UI.Reactor.Diagnostics;
using Microsoft.UI.Reactor.SourceMap.Generator;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Spec 010 — drives <see cref="SourceMapInterceptorGenerator"/> directly to cover the
/// <c>[ReactorSourceTransparent]</c> shapes that cannot be exercised from a live
/// interception suite.
///
/// <para><b>Why a driver and not more live tests.</b> Every unusable annotation reports
/// <c>REACTOR_SOURCEMAP_001</c>, and Release builds this repo with warnings as errors — so
/// a suite containing one annotated instance method, one annotated local function, one
/// annotated generic-type member and so on would need a <c>#pragma</c> for each just to
/// compile, and would still only prove that a warning appeared somewhere. Running the
/// generator over a synthetic compilation asserts the exact id, the exact target, and the
/// exact reason.</para>
///
/// <para><b>The snippet declares its own Reactor surface</b> rather than referencing the
/// real assembly: the generator matches types by metadata name, so a self-contained
/// snippet exercises the same code paths without dragging WinUI into a headless suite.
/// <see cref="AttributeMetadataName_MatchesTheRealAttribute"/> is the drift guard that
/// makes that safe — if the shipping attribute is ever renamed or moved, these hermetic
/// tests would otherwise keep passing against a name nothing uses.</para>
/// </summary>
public sealed class SourceMapTransparentGeneratorTests
{
    /// <summary>
    /// A minimal stand-in for the Reactor DSL surface the generator keys off. Only the
    /// metadata names matter.
    /// </summary>
    private const string ReactorSurface = """
        namespace Microsoft.UI.Reactor.Core
        {
            public abstract record Element
            {
                public SourceLocation? CallSite { get; init; }

                // The conversion argument-position stamping exists for. Without it the
                // stand-in cannot express a convertible argument at all, and every
                // driver test that thinks it is exercising one is really exercising
                // a compile error.
                //
                // Built with a CONSTRUCTOR, not `Factories.TextBlock`, to stay faithful to
                // the real thing: `Element.cs`'s operator lives in Microsoft.UI.Reactor.dll, a different
                // compilation, so its body is never intercepted and the converted element
                // arrives unstamped. Calling a factory here would put an extra
                // interceptable call site inside this compilation and inflate every
                // interceptor count in this file.
                public static implicit operator Element(string text) => new TextBlockElement(text);
            }
            public record TextBlockElement(string Content) : Element;

            // Hook surface for the static-info pass (declared names / hook names).
            public sealed class RenderContext
            {
                public (T Value, global::System.Action<T> Set) UseState<T>(T initial) => (initial, _ => { });
                public T UseRef<T>(T initial) => initial;
                public void UseEffect(global::System.Action effect, params object[] dependencies) { }
                public bool UseIsActive() => true;
                public (object Ref, global::System.Action RequestFocus) UseElementFocus() => (new object(), () => { });
            }
            public abstract class Component
            {
                public abstract Element Render();
                public RenderContext Context { get; } = new();
                protected (T Value, global::System.Action<T> Set) UseState<T>(T initial) => (initial, _ => { });
                protected T UseRef<T>(T initial) => initial;
                protected void UseEffect(global::System.Action effect, params object[] dependencies) { }
            }
            public record EmptyElement : Element;
            public readonly record struct SourceLocation(string FilePath, int LineNumber, int ColumnNumber);
        }
        namespace Microsoft.UI.Reactor
        {
            public static class Factories
            {
                public static Microsoft.UI.Reactor.Core.TextBlockElement TextBlock(string content)
                    => new(content);

                public static Microsoft.UI.Reactor.Core.Element Memo(
                    global::System.Func<Microsoft.UI.Reactor.Core.RenderContext, Microsoft.UI.Reactor.Core.Element> render,
                    params object?[] dependencies)
                    => render(new Microsoft.UI.Reactor.Core.RenderContext());

                public static Microsoft.UI.Reactor.Core.Element VStack(
                    params Microsoft.UI.Reactor.Core.Element?[] children)
                    => children.Length > 0 && children[0] is { } first
                        ? first
                        : new Microsoft.UI.Reactor.Core.EmptyElement();
            }
        }
        namespace Microsoft.UI.Reactor.Hooks
        {
            // A component-extension hook: takes the Component, forwards to its RenderContext.
            public static class UseElementFocusExtensions
            {
                public static (object Ref, global::System.Action RequestFocus) UseElementFocus(
                    this Microsoft.UI.Reactor.Core.Component component)
                    => component.Context.UseElementFocus();
            }

            // A Reactor hook on a type of its own whose name this generator counts as one
            // slot: only "declared in Reactor" makes it a single slot, not its body.
            public static class UseMemoExtensions
            {
                public static T UseMemo<T>(this Microsoft.UI.Reactor.Core.Component component, global::System.Func<T> factory)
                    => factory();
            }

            // Reactor's typed element-ref hook: one UseMemo slot, on either overload.
            public static class UseElementRefExtensions
            {
                public static T UseElementRef<T>(this Microsoft.UI.Reactor.Core.RenderContext ctx) where T : new()
                    => ctx.UseRef(new T());
                public static T UseElementRef<T>(this Microsoft.UI.Reactor.Core.Component component) where T : new()
                    => component.Context.UseElementRef<T>();
            }
        }
        namespace Microsoft.UI.Reactor.Diagnostics
        {
            [global::System.AttributeUsage(global::System.AttributeTargets.Method, Inherited = false)]
            public sealed class ReactorSourceTransparentAttribute : global::System.Attribute { }
            public static class ReactorSourceMap
            {
                public static bool Enabled { get; set; }
                public static void RegisterStaticInfo(global::System.Reflection.Assembly assembly, global::System.Action<ReactorStaticInfoBuilder> fill) { }
                public static object? EnterRootMountSite(string filePath, int lineNumber, int columnNumber) => null;
                public static void ExitRootMountSite(object? token) { }
                public static TDelegate? FindForwarder<TDelegate, TTypeArguments>(global::System.Type owner, string method) where TDelegate : global::System.Delegate => null;
                public static TDelegate AddForwarder<TDelegate, TTypeArguments>(global::System.Type owner, string method, TDelegate forwarder) where TDelegate : global::System.Delegate => forwarder;
                public static global::System.Type SignatureArray(global::System.Type element, int rank) => element;
            }
            public sealed class ReactorStaticInfoBuilder
            {
                public void Name(string filePath, int lineNumber, int columnNumber, string name) { }
                public void ComponentHooks(string componentTypeFullName, string hooks) { }
                public void RenderFunctionHooks(string filePath, int lineNumber, int columnNumber, string hooks) { }
                public void Roots(string projectDirectory, string? rootDirectory) { }
                public void Source(string filePath, string fingerprint) { }
            }
        }
        """;

    private static readonly ImmutableArray<MetadataReference> s_references = BuildReferences();

    // The real Reactor assemblies are on the test host's TPA. In-source stand-ins win over
    // them (CS0436, a warning), but a stand-in compiled as its own assembly is ambiguous
    // with them (CS0433), so the project-reference shape leaves them out.
    private static readonly ImmutableArray<MetadataReference> s_referencesWithoutReactor = s_references
        .Where(static r => global::System.IO.Path.GetFileName(r.Display) is not { } name
            || !(name.StartsWith("Reactor", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Microsoft.UI.Reactor", StringComparison.OrdinalIgnoreCase)))
        .ToImmutableArray();

    private static ImmutableArray<MetadataReference> BuildReferences()
    {
        var tpa = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty;
        return tpa
            .Split(global::System.IO.Path.PathSeparator)
            .Where(static p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && global::System.IO.File.Exists(p))
            .Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToImmutableArray();
    }

    /// <summary>
    /// Runs the generator over <paramref name="userCode"/> plus the stand-in surface and
    /// returns what it produced.
    ///
    /// <para>Asserts the snippet binds BEFORE generation and that the compilation still
    /// binds AFTER it. The second half is the one that matters: this generator's whole
    /// job is emitting C# that forwards to arbitrary consumer methods, and every failure
    /// mode worth catching — an unnameable type, a parameter whose open and constructed
    /// forms differ, a `params` slot written with the wrong type — shows up as a compile
    /// error in the emitted file rather than as a wrong string in it.</para>
    /// </summary>
    /// <param name="userCode">The consumer source to compile in the probe.</param>
    /// <param name="enabled">The default value of the generator's <c>ReactorSourceMap</c> option.</param>
    /// <param name="buildProperties">Optional MSBuild properties exposed to the generator.</param>
    /// <param name="surface">Where the stand-in surface lives. With anything but
    /// <see cref="SurfaceShape.InSource"/> it is its own assembly, referenced from the
    /// probe — see <see cref="SurfaceShape"/>.</param>
    /// <param name="librarySource">Optional extra project, compiled against the surface and
    /// referenced the same way (requires a referenced <paramref name="surface"/>).</param>
    /// <param name="extraFiles">Additional source files and their paths in the probe compilation.</param>
    /// <param name="completeAfterGeneration">Companion generator output included in the binding and final compilation checks.</param>
    /// <param name="outputKind">The kind of assembly the compilations produce.</param>
    /// <param name="extraReferences">Assemblies the probe references besides the framework.</param>
    internal static (ImmutableArray<Diagnostic> Diagnostics, string GeneratedSource) Run(
        string userCode,
        bool enabled = true,
        IReadOnlyDictionary<string, string>? buildProperties = null,
        SurfaceShape surface = SurfaceShape.InSource,
        string? librarySource = null,
        IReadOnlyList<(string Path, string Source)>? extraFiles = null,
        string? completeAfterGeneration = null,
        OutputKind outputKind = OutputKind.DynamicallyLinkedLibrary,
        IEnumerable<MetadataReference>? extraReferences = null)
    {
        Assert.True(librarySource is null || surface != SurfaceShape.InSource, "a library project needs a referenced surface");

        // Interceptors are opt-in per namespace; without this the emitted
        // [InterceptsLocation] attributes are CS9137 and the post-generation check below
        // would fail for a reason that has nothing to do with the code under test.
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview)
            .WithFeatures([new KeyValuePair<string, string>(
                "InterceptorsNamespaces", SourceMapInterceptorGenerator.InterceptorNamespace)]);
        var compilationOptions = new CSharpCompilationOptions(outputKind,
            nullableContextOptions: NullableContextOptions.Enable);

        var surfaceTree = CSharpSyntaxTree.ParseText(ReactorSurface, parseOptions, path: "Surface.cs");
        var userTree = CSharpSyntaxTree.ParseText(userCode, parseOptions, path: "User.cs");
        var references = s_references;
        SyntaxTree[] trees;
        if (surface != SurfaceShape.InSource)
        {
            var surfaceProject = CSharpCompilation.Create("Microsoft.UI.Reactor", [surfaceTree], s_referencesWithoutReactor, compilationOptions);
            references = s_referencesWithoutReactor.Add(Reference(surfaceProject, "surface project", surface));
            if (librarySource is not null)
            {
                var library = CSharpCompilation.Create(
                    "SourceMapDriverLibrary",
                    [CSharpSyntaxTree.ParseText(librarySource, parseOptions, path: "Library.cs")],
                    references,
                    compilationOptions);
                references = references.Add(Reference(library, "library project", surface));
            }
            trees = [userTree];
        }
        else
        {
            trees = [surfaceTree, userTree];
        }

        if (extraFiles is not null)
            trees = [.. trees, .. extraFiles.Select(f => CSharpSyntaxTree.ParseText(f.Source, parseOptions, path: f.Path))];

        if (extraReferences is not null) references = references.AddRange(extraReferences);

        var compilation = CSharpCompilation.Create("SourceMapDriverProbe", trees, references, compilationOptions);

        // The snippet must bind, or an "expected diagnostic missing" result would just be
        // measuring a broken probe. Binding errors are a test bug, not a product signal.
        // "Bind" as in the real build: with the other generator's half added when there is
        // one, since a call to a factory only that generator emits binds to nothing here.
        var probe = completeAfterGeneration is null
            ? compilation
            : compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(completeAfterGeneration, parseOptions, path: "OtherGenerator.g.cs"));
        var bindErrors = probe.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        Assert.True(bindErrors.Count == 0, "probe snippet failed to compile: " + string.Join("; ", bindErrors));

        var driver = CSharpGeneratorDriver.Create(
            [new SourceMapInterceptorGenerator().AsSourceGenerator()],
            optionsProvider: new StubOptions(enabled, buildProperties),
            parseOptions: parseOptions);

        driver = (CSharpGeneratorDriver)driver.RunGeneratorsAndUpdateCompilation(
            compilation, out var outputCompilation, out _);
        var result = driver.GetRunResult();

        // A generator that threw emits nothing, which would satisfy any "no interceptor"
        // assertion; Roslyn records the exception here, not as a compilation diagnostic.
        var crashed = result.Results.Where(static r => r.Exception is not null).ToList();
        Assert.True(crashed.Count == 0, "a generator threw: " + string.Join("; ", crashed.Select(static r => r.Exception)));

        // What another generator adds in the real build (the half of a [GenerateReactorWrapper]
        // record this generator cannot see), so the emitted interceptors are checked against
        // the compilation they will actually be part of.
        if (completeAfterGeneration is not null)
            outputCompilation = outputCompilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(completeAfterGeneration, parseOptions, path: "OtherGenerator.g.cs"));

        var emitErrors = outputCompilation.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        Assert.True(
            emitErrors.Count == 0,
            "the GENERATED code does not compile: " + string.Join("; ", emitErrors));

        // A warning in a generated file is one the user cannot suppress, and an error under
        // TreatWarningsAsErrors. CS0436 is the stand-in surface shadowing the real assembly.
        var generatedWarnings = outputCompilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Warning && d.Id != "CS0436" && result.GeneratedTrees.Contains(d.Location.SourceTree!))
            .ToList();
        Assert.True(
            generatedWarnings.Count == 0,
            "the GENERATED code has warnings: " + string.Join("; ", generatedWarnings));

        var generated = string.Concat(result.GeneratedTrees.Select(static t => t.ToString()));
        return (result.Diagnostics, generated);
    }

    private static MetadataReference Reference(CSharpCompilation project, string what, SurfaceShape shape)
    {
        var errors = project.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, $"{what} failed to compile: " + string.Join("; ", errors));
        if (shape == SurfaceShape.ProjectReference) return project.ToMetadataReference();
        using var image = new global::System.IO.MemoryStream();
        var emitted = project.Emit(image);
        Assert.True(emitted.Success, $"{what} failed to emit: " + string.Join("; ", emitted.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    /// <summary>How the probe sees the Reactor stand-in surface (and any library project).</summary>
    public enum SurfaceShape
    {
        /// <summary>Compiled into the probe itself (the default for every older test).</summary>
        InSource,
        /// <summary>A <see cref="CompilationReference"/>: a project reference in a workspace
        /// (<c>dotnet watch</c>) compilation, whose symbols carry syntax from trees that are
        /// not part of the probe's compilation.</summary>
        ProjectReference,
        /// <summary>An emitted assembly: what a command-line build sees, with no source.</summary>
        MetadataReference,
    }

    /// <summary>
    /// Counts attribute APPLICATIONS, not every mention of the name. The generated file
    /// also declares a file-local <c>InterceptsLocationAttribute</c> polyfill (the .NET 10
    /// BCL has none), whose class header and constructor would otherwise be counted as two
    /// phantom interceptors and make every expectation here off by two.
    /// </summary>
    private static int InterceptorCount(string generated)
        => generated.Split(
            new[] { "[global::System.Runtime.CompilerServices.InterceptsLocationAttribute(" },
            StringSplitOptions.None).Length - 1;

    // ── Drift guard ───────────────────────────────────────────────────────

    [Fact]
    public void AttributeMetadataName_MatchesTheRealAttribute()
    {
        // Everything in this file is hermetic, so a rename of the shipping attribute would
        // leave these tests green while the feature silently stopped working for every
        // real consumer. This is the one assertion that ties the two together.
        Assert.Equal(
            SourceMapInterceptorGenerator.TransparentAttributeMetadataName,
            typeof(ReactorSourceTransparentAttribute).FullName);
    }

    // ── Unusable annotations report REACTOR_SOURCEMAP_001 ─────────────────

    [Theory]
    [InlineData("private", "generated code cannot reach it")]
    [InlineData("protected", "generated code cannot reach it")]
    public void InaccessibleHelper_IsReported(string accessibility, string expectedReason)
    {
        var (diagnostics, _) = Run($$"""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                [ReactorSourceTransparent]
                {{accessibility}} static Element Helper(string s) => TextBlock(s);
            }
            """);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("REACTOR_SOURCEMAP_001", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.DefaultSeverity);
        Assert.Contains(expectedReason, diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Helper", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void InstanceHelper_IsReported()
    {
        var (diagnostics, _) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                [ReactorSourceTransparent]
                public Element Helper(string s) => TextBlock(s);
            }
            """);

        Assert.Contains("instance method", Assert.Single(diagnostics).GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void LocalFunction_IsReported()
    {
        // C# interceptors cannot intercept local functions at all, so the annotation can
        // never be honoured there however it is written.
        var (diagnostics, _) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                public static Element Render()
                {
                    [ReactorSourceTransparent]
                    static Element Helper(string s) => TextBlock(s);
                    return Helper("x");
                }
            }
            """);

        Assert.Contains("local function", Assert.Single(diagnostics).GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void HelperInAGenericType_IsReported()
    {
        // "Interceptors cannot be declared in generic types at any level of nesting", and
        // an interceptor for a member of one would additionally have to restate the
        // containing type's arity.
        var (diagnostics, _) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host<T>
            {
                [ReactorSourceTransparent]
                public static Element Helper(string s) => TextBlock(s);
            }
            """);

        Assert.Contains("generic type", Assert.Single(diagnostics).GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void HelperInAFileLocalType_IsReported()
    {
        var (diagnostics, _) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            file class Host
            {
                [ReactorSourceTransparent]
                public static Element Helper(string s) => TextBlock(s);
            }
            """);

        Assert.Contains("file-local type", Assert.Single(diagnostics).GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void NonElementReturningHelper_IsReported()
    {
        var (diagnostics, _) = Run("""
            using Microsoft.UI.Reactor.Diagnostics;

            public class Host
            {
                [ReactorSourceTransparent]
                public static string Helper(string s) => s;
            }
            """);

        Assert.Contains("does not return", Assert.Single(diagnostics).GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void ByRefParameterHelper_IsReported()
    {
        // The interceptor must call the original with exactly the arguments it received,
        // which needs matching ref kinds on both sides.
        var (diagnostics, _) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                [ReactorSourceTransparent]
                public static Element Helper(string s, out int len)
                {
                    len = s.Length;
                    return TextBlock(s);
                }
            }
            """);

        Assert.Contains("by-ref parameter", Assert.Single(diagnostics).GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void NonOrdinaryMethodHelper_IsReported()
    {
        // A conversion operator is a method as far as `AttributeTargets.Method` is
        // concerned, but interceptors reach only ordinary methods.
        var (diagnostics, _) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Badge
            {
                [ReactorSourceTransparent]
                public static implicit operator Element(Badge b) => TextBlock("badge");
            }
            """);

        Assert.Contains("ordinary methods", Assert.Single(diagnostics).GetMessage(), StringComparison.Ordinal);
    }

    // ── The post-generation compile check earns its place ─────────────────

    [Fact]
    public void GenericHelperInstantiatedAtElement_EmitsCompilingCode()
    {
        // The shape that makes `Run`'s post-generation compile assertion load-bearing.
        // `Wrap<Element>("x")` has a constructed parameter of exactly `Element` and a real
        // implicit user-defined conversion, so it looks like it should get an argument
        // stamp — but the emitted interceptor declares that parameter from the OPEN
        // definition as `T __a0`, and writing an `Element?` into it is
        // CS1503. The generator therefore declines, and this test fails the moment someone
        // "improves" CouldHaveConvertedArguments to consult the constructed method.
        //
        // Verified to be a real tripwire rather than a hopeful one: switching that filter
        // over makes this assertion fail with the CS1503 quoted above.
        var (diagnostics, generated) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                [ReactorSourceTransparent]
                internal static Element Wrap<T>(T value) => (Element)(object)value!;

                public static Element Render() => Wrap<Element>("x");
            }
            """);

        Assert.Empty(diagnostics);

        // The call IS intercepted — the guard is specific to the argument slot, not a
        // blanket refusal to touch generic helpers.
        Assert.Equal(1, InterceptorCount(generated));
        Assert.DoesNotContain("__ReactorStampArgument(__a0", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void ConvertedArgumentOnANonGenericFactory_IsStamped_ControlForTheGenericGuard()
    {
        // The positive control for the test above: the same converted-string argument on a
        // NON-generic params factory does get an argument stamp. Without it, the
        // DoesNotContain assertion above would also pass if argument stamping had stopped
        // working entirely, or if the stand-in surface could not express a conversion at
        // all — which was in fact true until this suite's `Element` gained the implicit
        // operator, and is exactly how that omission was found.
        var (diagnostics, generated) = Run("""
            using Microsoft.UI.Reactor.Core;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                public static Element Render() => VStack("a", "b");
            }
            """);

        Assert.Empty(diagnostics);
        Assert.Contains("__ReactorStampArgument(__a0[0]", generated, StringComparison.Ordinal);
        Assert.Contains("__ReactorStampArgument(__a0[1]", generated, StringComparison.Ordinal);
    }

    // ── Usable annotations report nothing ─────────────────────────────────

    [Fact]
    public void UsableHelper_IsNotReported()
    {
        // The positive control for every assertion above. Without it, a generator that
        // reported REACTOR_SOURCEMAP_001 unconditionally — or one whose reason strings had
        // drifted into always matching — would look identical.
        var (diagnostics, generated) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                [ReactorSourceTransparent]
                internal static Element Helper(string s) => TextBlock(s);

                public static Element Render() => Helper("x");
            }
            """);

        Assert.Empty(diagnostics);

        // And it really was honoured: the call TO the helper is intercepted, the call
        // inside it is not. One interceptor, not two, and not zero.
        Assert.Equal(1, InterceptorCount(generated));
        Assert.Contains("Host.Helper", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void NullableElementReturningHelper_IsNotReported()
    {
        // Regression guard for the display-string comparison that used to back the
        // "returns an Element" test: `Element?` rendered as "…Element?", never matched the
        // metadata name, and the base-type walk went straight past Element to object. A
        // conditional helper declared to return Element? was therefore reported as not
        // returning an Element, and silently skipped.
        var (diagnostics, generated) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                [ReactorSourceTransparent]
                internal static Element? Helper(bool show, string s) => show ? TextBlock(s) : null;

                public static Element? Render() => Helper(true, "x");
            }
            """);

        Assert.Empty(diagnostics);
        Assert.Equal(1, InterceptorCount(generated));
    }

    // ── Rule 1 is conditioned on forwardability ───────────────────────────

    [Fact]
    public void ForwardableTransparentHelper_SuppressesTheInterceptorInsideItsBody()
    {
        var (_, generated) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                [ReactorSourceTransparent]
                internal static Element Helper(string s) => TextBlock(s);
            }
            """);

        // The helper is never called here, so the ONLY candidate call site in the file is
        // the TextBlock inside its body — and rule 1 removes it.
        Assert.Equal(0, InterceptorCount(generated));
    }

    [Fact]
    public void NonForwardableTransparentHelper_KeepsTheInterceptorInsideItsBody()
    {
        // The asymmetry that makes a bad annotation harmless. Same body, same attribute,
        // only the accessibility differs — and because no rule-2 interceptor can exist to
        // re-stamp at the caller, suppressing here would trade "the helper's line" for no
        // line at all. Paired with the test above, this is a differential oracle: one
        // input character apart, opposite expected outputs.
        var (diagnostics, generated) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                [ReactorSourceTransparent]
                private static Element Helper(string s) => TextBlock(s);
            }
            """);

        Assert.Equal(1, InterceptorCount(generated));
        Assert.Single(diagnostics);
    }

    [Fact]
    public void NestedTransparentHelpers_EmitOnlyTheOutermostInterceptor()
    {
        var (_, generated) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                [ReactorSourceTransparent]
                internal static Element Inner(string s) => TextBlock(s);

                [ReactorSourceTransparent]
                internal static Element Outer(string s) => Inner(s);

                public static Element Render() => Outer("x");
            }
            """);

        // Three candidate calls — TextBlock inside Inner, Inner inside Outer, Outer inside
        // Render — and only the last one survives, because the first two are inside a
        // transparent method. That is rule 3 in one number.
        Assert.Equal(1, InterceptorCount(generated));
        Assert.Contains("Host.Outer", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Host.Inner", generated, StringComparison.Ordinal);
    }

    // ── The opt-in gate covers diagnostics too ────────────────────────────

    [Fact]
    public void DisabledGenerator_ReportsNothingAndEmitsNothing()
    {
        // In a compilation where no interceptors are generated the attribute is inert by
        // design, so warning about it would be pure noise.
        var (diagnostics, generated) = Run("""
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;
            using static Microsoft.UI.Reactor.Factories;

            public class Host
            {
                [ReactorSourceTransparent]
                private static Element Helper(string s) => TextBlock(s);
            }
            """, enabled: false);

        Assert.Empty(diagnostics);
        Assert.Equal(string.Empty, generated);
    }

    /// <summary>
    /// Supplies <c>build_property.ReactorSourceMap</c>, which is normally provided by
    /// <c>CompilerVisibleProperty</c> in the consuming project.
    /// </summary>
    private sealed class StubOptions : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global;

        public StubOptions(bool enabled, IReadOnlyDictionary<string, string>? buildProperties = null)
            => _global = new Options(enabled, buildProperties);

        public override AnalyzerConfigOptions GlobalOptions => _global;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Options.Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Options.Empty;

        private sealed class Options : AnalyzerConfigOptions
        {
            internal static readonly Options Empty = new(null);

            private readonly string? _reactorSourceMap;
            private readonly IReadOnlyDictionary<string, string>? _buildProperties;

            internal Options(bool enabled, IReadOnlyDictionary<string, string>? buildProperties)
            {
                _reactorSourceMap = enabled ? "true" : "false";
                _buildProperties = buildProperties;
            }

            private Options(string? value) => _reactorSourceMap = value;

            public override bool TryGetValue(string key, out string value)
            {
                if (_buildProperties is not null
                    && key.StartsWith("build_property.", StringComparison.Ordinal)
                    && _buildProperties.TryGetValue(key.Substring("build_property.".Length), out var property))
                {
                    value = property;
                    return true;
                }
                if (key == "build_property.ReactorSourceMap" && _reactorSourceMap is not null)
                {
                    value = _reactorSourceMap;
                    return true;
                }

                value = string.Empty;
                return false;
            }
        }
    }
}
