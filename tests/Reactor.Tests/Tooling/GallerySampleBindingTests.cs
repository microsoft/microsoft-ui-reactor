using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Tooling;

/// <summary>Compiling positive and negative controls for issue #1058's source binding rules.</summary>
public sealed class GallerySampleBindingTests
{
    // Full framework references validate fixtures; the detector itself uses only corlib and Uri.
    // The bare-model comparison below separately pins lexical declaration identity without references.
    static readonly Lazy<MetadataReference[]> FrameworkReferences = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(global::System.IO.Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)).ToArray());

    public static TheoryData<string, string, string, int> BindingCases => new()
    {
        { "uri", "constant-control", """class P { const string url = "https://example.com"; void R() { _ = new Uri(/*probe*/url); } }""", 0 },
        { "uri", "ordinary-local", """class P { const string url = "https://example.com"; void R(string input) { var url = input; _ = new Uri(/*probe*/url); } }""", 1 },
        { "uri", "lambda-parameter", """class P { const string url = "https://example.com"; void R(string[] items) { _ = items.Select(url => new Uri(/*probe*/url)); } }""", 1 },
        { "uri", "local-function-parameter", """class P { const string url = "https://example.com"; void R(string input) { Uri F(string url) => new Uri(/*probe*/url); _ = F(input); } }""", 1 },
        { "uri", "local-function-name", """class P { const string url = "https://example.com"; void R(string input) { string url() => input; _ = new Uri(/*probe*/url + ""); } }""", 1 },
        { "uri", "for-variable", """class P { const string url = "https://example.com"; void R(string input) { for (var url = input; url.Length > 0;) { _ = new Uri(/*probe*/url); break; } } }""", 1 },
        { "uri", "using-statement", """class P { const string url = "https://example.com"; void R(string input) { using (var url = new StringReader(input)) { _ = new Uri(/*probe*/url + ""); } } }""", 1 },
        { "uri", "using-declaration", """class P { const string url = "https://example.com"; void R(string input) { using var url = new StringReader(input); _ = new Uri(/*probe*/url + ""); } }""", 1 },
        { "uri", "foreach-variable", """class P { const string url = "https://example.com"; void R(string[] items) { foreach (var url in items) _ = new Uri(/*probe*/url); } }""", 1 },
        { "uri", "foreach-deconstruction", """class P { const string url = "https://example.com"; void R((string,string)[] items) { foreach (var (url, _) in items) _ = new Uri(/*probe*/url); } }""", 1 },
        { "uri", "pattern-same-statement", """class P { const string url = "https://example.com"; void R(object input) { if (input is string url) _ = new Uri(/*probe*/url); } }""", 1 },
        { "uri", "pattern-prior-statement", """class P { const string url = "https://example.com"; void R(object input) { if (input is not string url) return; _ = new Uri(/*probe*/url); } }""", 1 },
        { "uri", "out-prior-if", """class P { const string url = "https://example.com"; void R(string input) { if (!int.TryParse(input, out var url)) return; _ = new Uri(/*probe*/url + ""); } }""", 1 },
        { "uri", "out-prior-expression", """class P { const string url = "https://example.com"; void R(string input) { int.TryParse(input, out var url); _ = new Uri(/*probe*/url + ""); } }""", 1 },
        { "uri", "catch-variable", """class P { const string url = "https://example.com"; Uri R() { try { return new Uri(url); } catch (UriFormatException url) { return new Uri(/*probe*/url + ""); } } }""", 1 },
        { "uri", "query-from", """class P { const string url = "https://example.com"; void R(string[] items) { _ = from url in items select new Uri(/*probe*/url); } }""", 1 },
        { "uri", "query-let", """class P { const string url = "https://example.com"; void R(string[] items) { _ = from s in items let url = s.Trim() select new Uri(/*probe*/url); } }""", 1 },
        { "uri", "query-join-into", """class P { const string url = "https://example.com"; void R(string[] items) { _ = from s in items join t in items on s equals t into url select new Uri(/*probe*/url + ""); } }""", 1 },
        { "uri", "query-continuation", """class P { const string url = "https://example.com"; void R(string[] items) { _ = from s in items select s into url select new Uri(/*probe*/url); } }""", 1 },
        { "uri", "query-initial-source-field", """class P { const string url = "https://example.com"; void R() { _ = from url in new[] { new Uri(/*probe*/url).ToString() } select url; } }""", 0 },
        { "uri", "query-expired-range-field", """class P { const string url = "https://example.com"; void R(string[] items) { _ = from url in items select url into s select new Uri(/*probe*/url); } }""", 0 },
        { "uri", "primary-constructor", """class Outer { const string url = "https://example.com"; class P(string url) { void R() { _ = new Uri(/*probe*/url); } } }""", 1 },
        { "uri", "primary-constructor-control", """class Outer { const string url = "https://example.com"; class P(string input) { void R() { _ = new Uri(/*probe*/url); } } }""", 0 },
        { "card", "split-control", """class P : Kit { object R(string[] items) { var (a,s) = UseState("x"); var (b,t) = UseState("y"); return VStack(SampleCard("1", TextBlock(a), "s"),SampleCard("2",TextBlock(b),"s")); } }""", 0 },
        { "card", "shared-control", """class P : Kit { object R(string[] items) { var (a,s) = UseState("x"); return VStack(SampleCard("1", TextBlock(a), "s"),SampleCard("2",TextBlock(/*probe*/a),"s")); } }""", 1 },
        { "card", "lambda-shadow", """class P : Kit { object R(string[] items) { var (a,s) = UseState("x"); return VStack(SampleCard("1", TextBlock(a), "s"),SampleCard("2",ItemsRepeater(items,a=>TextBlock(/*probe*/a)),"s")); } }""", 0 },
        { "card", "member-name-collision", """class P : Kit { object R(string[] items) { var (a,s) = UseState("x"); return VStack(SampleCard("1", TextBlock(a), "s"),SampleCard("2",TextBlock(new Payload()./*probe*/a),"s")); } }""", 0 },
        { "card", "nested-state-deconstruction", """class P : Kit { object R(string[] items) { var ((a,b),s) = UseState(("x","y")); return VStack(SampleCard("1",TextBlock(a),"s"),SampleCard("2",TextBlock(/*probe*/b),"s")); } }""", 1 },
        { "card", "nested-reducer-deconstruction", """class P : Kit { object R(string[] items) { var ((a,b),s) = UseReducer(("x","y")); return VStack(SampleCard("1",TextBlock(a),"s"),SampleCard("2",TextBlock(/*probe*/b),"s")); } }""", 1 },
        { "card", "same-names-independent-scopes", """class P : Kit { void R() { {var(a,s)=UseState("x"); _=SampleCard("1",TextBlock(a),"s");} {var(a,s)=UseState("y"); _=SampleCard("2",TextBlock(/*probe*/a),"s");} } }""", 0 },
        { "card", "same-names-independent-methods", """class P : Kit { void R() {var(a,s)=UseState("x"); _=SampleCard("1",TextBlock(a),"s");} void S() {var(a,s)=UseState("y"); _=SampleCard("2",TextBlock(/*probe*/a),"s");} }""", 0 },
        { "uri", "query-initial-source-control", """class P { const string url = "https://example.com"; void R() { _ = from item in new[] { new Uri(/*probe*/url).ToString() } select item; } }""", 0 },
        { "uri", "query-expired-range-control", """class P { const string url = "https://example.com"; void R(string[] items) { _ = from item in items select item into s select new Uri(/*probe*/url); } }""", 0 },
        { "uri", "local-function-name-renamed-field", """class P { const string fixedUrl = "https://example.com"; void R(string input) { string url() => input; _ = new Uri(/*probe*/url + ""); } }""", 1 },
        { "uri", "for-variable-renamed-field", """class P { const string fixedUrl = "https://example.com"; void R(string input) { for (var url = input; url.Length > 0;) { _ = new Uri(/*probe*/url); break; } } }""", 1 },
        { "uri", "using-statement-renamed-field", """class P { const string fixedUrl = "https://example.com"; void R(string input) { using (var url = new StringReader(input)) { _ = new Uri(/*probe*/url + ""); } } }""", 1 },
        { "uri", "pattern-prior-statement-renamed-field", """class P { const string fixedUrl = "https://example.com"; void R(object input) { if (input is not string url) return; _ = new Uri(/*probe*/url); } }""", 1 },
        { "uri", "out-prior-if-renamed-field", """class P { const string fixedUrl = "https://example.com"; void R(string input) { if (!int.TryParse(input, out var url)) return; _ = new Uri(/*probe*/url + ""); } }""", 1 },
        { "uri", "primary-constructor-renamed-field", """class Outer { const string fixedUrl = "https://example.com"; class P(string url) { void R() { _ = new Uri(/*probe*/url); } } }""", 1 },
        { "uri", "nested-type-runtime-field", """class Outer { const string url = "https://example.com"; class P { static readonly string url=Environment.GetEnvironmentVariable("URL") ?? ""; void R() { _ = new Uri(/*probe*/url); } } }""", 1 },
        { "uri", "initializer-uses-own-scope", """class P { const string Base = "https://example.com"; static readonly string U = Base; void R(string Base) { _ = new Uri(/*probe*/U); } }""", 0 },
        { "uri", "initializer-uses-runtime-shadow", """class Outer { const string Base = "https://example.com"; class P { static readonly string Base = Environment.GetEnvironmentVariable("URL"); static readonly string U = Base; void R() { _ = new Uri(/*probe*/U); } } }""", 1 },
        { "uri", "assignment-target-in-for", """class P { string u; void R(string input) { for (Uri u = null; u is null;) { u = new(/*probe*/input); break; } } }""", 1 },
        { "uri", "lambda-target-runtime", """class P { void R() { Func<string, Uri> parse = s => new(/*probe*/s); } }""", 1 },
        { "uri", "lambda-target-literal", """class P { void R() { Func<string, Uri> parse = s => new("https://example.com"); } }""", 0 },
        { "uri", "custom-delegate-target-runtime", """delegate Uri ParseUri(string input); class P { void R() { ParseUri parse = s => new(/*probe*/s); } }""", 1 },
        { "uri", "lambda-target-other-uri", """namespace Other { public class Uri { public Uri(string value) { } } } class P { void R() { Func<string, Other.Uri> parse = s => new(/*probe*/s); } }""", 0 },
        { "uri", "declared-target-other-uri", """namespace Other { public class Uri { public Uri(string value) { } } } class P { void R(string input) { Other.Uri value = new(/*probe*/input); } }""", 0 },
    };

    [Theory]
    [MemberData(nameof(BindingCases))]
    public void Rules_UseTheDeclarationAtEachOccurrence(string rule, string scenario, string source, int expected)
    {
        source = "using System; using System.Linq; using System.IO; using System.Collections.Generic; " + source;
        if (rule == "card") source += "\n" + CardHelpers;
        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken);
        var root = tree.GetRoot(TestContext.Current.CancellationToken);
        var referenced = CSharpCompilation.Create("BindingFixture", [tree], FrameworkReferences.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = referenced.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, $"Invalid {scenario} fixture: {string.Join("\n", errors)}");

        var position = source.IndexOf("/*probe*/", global::System.StringComparison.Ordinal);
        if (position >= 0)
        {
            var identifier = root.DescendantNodes().OfType<IdentifierNameSyntax>()
                .First(node => node.SpanStart >= position + "/*probe*/".Length);
            var bare = CSharpCompilation.Create("BareBindingFixture", [tree]).GetSemanticModel(tree);
            var typed = referenced.GetSemanticModel(tree);
            var actual = Binding(bare, identifier);
            var oracle = Binding(typed, identifier);
            Assert.Equal(oracle.Kind, actual.Kind);
            Assert.Equal(oracle.DeclaringSyntaxReferences.Single().Span, actual.DeclaringSyntaxReferences.Single().Span);
            Assert.True(SymbolEqualityComparer.Default.Equals(actual,
                bare.GetDeclaredSymbol(actual.DeclaringSyntaxReferences.Single().GetSyntax(TestContext.Current.CancellationToken),
                    TestContext.Current.CancellationToken)));
        }

        var count = rule == "card"
            ? GallerySampleLintTests.CrossCardState(root).Count
            : GallerySampleLintTests.RuntimeUriArguments(root).Count;
        Assert.Equal(expected, count);
    }

    [Fact]
    public void UnresolvedUriArgument_IsNeverTrusted()
    {
        // Missing referenced declarations are possible in the incomplete page compilation. A null use-site
        // symbol cannot stand in for either an accepted declaration or another null symbol.
        var tree = CSharpSyntaxTree.ParseText("class P { const string url = \"https://example.com\"; void R() { _ = new Uri(missing); } }",
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Single(GallerySampleLintTests.RuntimeUriArguments(tree.GetRoot(TestContext.Current.CancellationToken)));
    }

    static ISymbol Binding(SemanticModel model, IdentifierNameSyntax identifier)
    {
        var info = model.GetSymbolInfo(identifier, TestContext.Current.CancellationToken);
        // A method group in string concatenation is legal (CS8974), but yields a candidate,
        // not Symbol. It must never inherit the safety of an unrelated same-named constant.
        return info.Symbol ?? Assert.Single(info.CandidateSymbols);
    }

    const string CardHelpers = """
        class Kit {
         protected static (T, Action<T>) UseState<T>(T value) => (value, _ => {});
         protected static (T, Action<T>) UseReducer<T>(T value) => (value, _ => {});
         protected static object SampleCard(string title, object body, string snippet) => body;
         protected static object VStack(params object[] items) => items;
         protected static object TextBlock(object value) => value;
         protected static object TextBox(object value, object setter) => value;
         protected static object ItemsRepeater(string[] items, Func<string, object> build) => items;
         protected static object Wrap(Func<object> build) => build();
        }
        class Payload { public string a = "literal"; }
        """;
}
