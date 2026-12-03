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
    // Full framework references validate fixtures; the detector uses selected runtime/Reactor metadata.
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

    // A card can live in a helper, or call one for its body. Each fixture must compile first.
    public static TheoryData<string, string, int> HelperCallCases => new()
    {
        { "same-name-parameter", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string a)=>SampleCard("1",TextBlock(a),"s"); return VStack(Card(a),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "renamed-parameter", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value)=>SampleCard("1",TextBlock(value),"s"); return VStack(Card(a),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "literal-control", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string a)=>SampleCard("1",TextBlock(a),"s"); return VStack(Card("literal"),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "split-slot-control", """class P : Kit { object R() { var(a,s)=UseState("x"); var(b,t)=UseState("y"); object Card(string value)=>SampleCard("1",TextBlock(value),"s"); return VStack(Card(b),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "multiple-helper-hops", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value) { var text=TextBlock(value); return SampleCard("1",text,"s"); } object Forward(string input)=>Card(input); return VStack(Forward(a),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "named-argument", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string ignored,string value)=>SampleCard("1",TextBlock(value),"s"); return VStack(Card(value:a,ignored:"literal"),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "unused-argument-control", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string ignored,string value)=>SampleCard("1",TextBlock(value),"s"); return VStack(Card(value:"literal",ignored:a),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "default-argument-control", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value="literal")=>SampleCard("1",TextBlock(value),"s"); return VStack(Card(),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "setter-parameter", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(Action<string> update)=>SampleCard("1",TextBox("literal",update),"s"); return VStack(Card(s),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "generic-method-helper", """class P : Kit { object Card<T>(T value)=>SampleCard("1",TextBlock(value),"s"); object R() { var(a,s)=UseState("x"); return VStack(Card(a),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "overload-control", """class P : Kit { object Card(string value)=>SampleCard("1",TextBlock(value),"s"); object Card(int value)=>TextBlock(value); object R() { var(a,s)=UseState(42); return VStack(Card("literal"),Card(a),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "captured-slot-in-called-helper", """class P : Kit { object R() { var(a,s)=UseState("x"); object Body()=>TextBlock(a); return VStack(SampleCard("1",Body(),"s"),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "uncalled-helper-control", """class P : Kit { object R() { var(a,s)=UseState("x"); object Body() { object Unused()=>TextBlock(a); return TextBlock("literal"); } return VStack(SampleCard("1",Body(),"s"),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "call-context-control", """class P : Kit { object Body(string value) { var text=TextBlock(value); return text; } object R() { var(a,s)=UseState("x"); var(b,t)=UseState("y"); return VStack(SampleCard("1",Body(a),"s"),SampleCard("2",Body(b),"s")); } }""", 0 },
        { "call-context-shared", """class P : Kit { object Body(string value)=>TextBlock(value); object R() { var(a,s)=UseState("x"); return VStack(SampleCard("1",Body(a),"s"),SampleCard("2",Body(a),"s")); } }""", 1 },
        { "recursive-parameter-hops", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value)=>SampleCard("1",TextBlock(value),"s"); object Forward(string value,int depth)=>depth>0?Forward(value,depth-1):Card(value); return VStack(Forward(a,2),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "recursive-literal-control", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value)=>SampleCard("1",TextBlock(value),"s"); object Forward(string value,int depth)=>depth>0?Forward(value,depth-1):Card(value); return VStack(Forward("literal",2),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "nested-helper-call-context", """class P : Kit { object Body(string value) { object Capture()=>TextBlock(value); return Capture(); } object R() { var(a,s)=UseState("x"); var(b,t)=UseState("y"); return VStack(SampleCard("1",Body(a),"s"),SampleCard("2",Body(b),"s")); } }""", 0 },
        { "captured-helper-parameter", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value) { object Body()=>TextBlock(value); return SampleCard("1",Body(),"s"); } return VStack(Card(a),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "params-argument", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(params object[] values)=>SampleCard("1",TextBlock(values),"s"); return VStack(Card("literal",a),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "named-helper-labels-control", """class P : Kit { object Body(int value)=>TextBlock(value); object R() { var(a,s)=UseState(1); var(b,t)=UseState(2); return VStack(SampleCard("1",Body(value:a),"s"),SampleCard("2",Body(value:b),"s")); } }""", 0 },
        { "named-metadata-labels-control", """class P : Kit { object R() { var(a,s)=UseState(1); var(b,t)=UseState(2); return VStack(SampleCard("1",TextBlock(Math.Abs(value:a)),"s"),SampleCard("2",TextBlock(Math.Abs(value:b)),"s")); } }""", 0 },
        { "recursive-captured-slot", """class P : Kit { object R(bool again) { var(a,s)=UseState("x"); object Body()=>again?Body():TextBlock(a); return VStack(SampleCard("1",Body(),"s"),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
    };

    [Theory]
    [MemberData(nameof(HelperCallCases))]
    public void SharedState_FollowsBoundHelperCalls(string scenario, string source, int expected) =>
        Rules_UseTheDeclarationAtEachOccurrence("card", scenario, source, expected);

    // Regression controls for caller reachability and per-call expansion caches. Both ordering
    // variants must agree, and an uncalled local-function cycle must not bootstrap its own callers.
    public static TheoryData<string, string, int> HelperContextCases => new()
    {
        { "uncalled-caller", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value)=>SampleCard("1",TextBlock(/*probe*/value),"s"); object Never()=>Card(a); return VStack(Card("literal"),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "uncalled-caller-removed", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value)=>SampleCard("1",TextBlock(value),"s"); return VStack(Card("literal"),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "called-caller", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value)=>SampleCard("1",TextBlock(value),"s"); object Forward()=>Card(a); return VStack(Forward(),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "recursive-alias-after-call", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value,int depth) { if(depth==0) return TextBlock("done"); var content=TextBlock(/*probe*/value); return SampleCard("1",VStack(Card("literal",0),content),"s"); } return VStack(Card(a,1),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "recursive-alias-before-call", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value,int depth) { if(depth==0) return TextBlock("done"); var content=TextBlock(value); return SampleCard("1",VStack(content,Card("literal",0)),"s"); } return VStack(Card(a,1),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "recursive-direct-read", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value,int depth) { if(depth==0) return TextBlock("done"); return SampleCard("1",VStack(Card("literal",0),TextBlock(value)),"s"); } return VStack(Card(a,1),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "recursive-literal-alias", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value,int depth) { if(depth==0) return TextBlock("done"); var content=TextBlock(value); return SampleCard("1",VStack(Card("literal",0),content),"s"); } return VStack(Card("literal",1),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "uncalled-caller-chain", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value)=>SampleCard("1",TextBlock(value),"s"); object Never()=>Forward(); object Forward()=>Card(a); return VStack(Card("literal"),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "uncalled-caller-cycle", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value)=>SampleCard("1",TextBlock(value),"s"); object Never(bool again)=>again?Forward():Card(a); object Forward()=>Never(false); return VStack(Card("literal"),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "called-caller-cycle", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value)=>SampleCard("1",TextBlock(value),"s"); object Forward(bool again)=>again?Other():Card(a); object Other()=>Forward(false); return VStack(Other(),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
        { "uncalled-caller-in-called-helper", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value)=>SampleCard("1",TextBlock(value),"s"); object Host() { object Never()=>Card(a); return TextBlock("literal"); } return VStack(Card("literal"),Host(),SampleCard("2",TextBlock(a),"s")); } }""", 0 },
        { "recursive-lifted-lambda", """class P : Kit { object R() { var(a,s)=UseState("x"); object Card(string value,int depth) { if(depth==0) return TextBlock("done"); var content=Wrap(()=>TextBlock(value)); return SampleCard("1",VStack(Card("literal",0),content),"s"); } return VStack(Card(a,1),SampleCard("2",TextBlock(a),"s")); } }""", 1 },
    };

    [Theory]
    [MemberData(nameof(HelperContextCases))]
    public void SharedState_KeepsHelperCallContextsSeparate(string scenario, string source, int expected)
    {
        Rules_UseTheDeclarationAtEachOccurrence("card", scenario, source, expected);

        // Also exercise a standalone page body: hook definitions come from Reactor metadata.
        var root = CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken)
            .GetRoot(TestContext.Current.CancellationToken);
        var render = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "R");
        new GallerySampleLintTests().CrossCardRule_ReportsOnlySlotsSpanningCards(expected,
            string.Concat(render.Body!.Statements.Select(statement => statement.ToFullString())));
    }

    public static TheoryData<string, int> ImplicitUsingCases => new()
    {
        { """class P { void R() { Func<string, Uri> parse = s => new(s); } }""", 1 },
        { """class P { void R() { Func<string, Uri> parse = s => new("https://example.com"); } }""", 0 },
        { """delegate Uri ParseUri(string value); class P { void R() { ParseUri parse = s => new(s); } }""", 1 },
        { """namespace Other { public class Uri { public Uri(string value) {} } } class P { void R() { Func<string, Other.Uri> parse = s => new(s); } }""", 0 },
    };

    [Theory]
    [MemberData(nameof(ImplicitUsingCases))]
    public void UriTargets_BindWithoutExplicitSourceUsings(string source, int expected)
    {
        var root = CompilingImplicitUsingFixture(source);
        Assert.Equal(expected, GallerySampleLintTests.RuntimeUriArguments(root).Count);
    }

    [Fact]
    public void SdkImplicitUsingNames_BindWithoutExplicitSourceUsings()
    {
        var root = CompilingImplicitUsingFixture("""
            class P { void R() {
             Dictionary<string, int> map = new();
             var path = Path.Combine("a", "b");
             var items = Enumerable.Empty<string>();
             using var client = new HttpClient();
             var cancellation = CancellationToken.None;
             Task task = Task.CompletedTask;
            } }
            """);
        var model = GallerySampleLintTests.BindingModel(root);
        foreach (var name in new[] { "Dictionary", "Path", "Enumerable", "HttpClient", "CancellationToken", "Task" })
        {
            var use = root.DescendantNodes().OfType<SimpleNameSyntax>().First(n => n.Identifier.ValueText == name);
            Assert.True(model.GetSymbolInfo(use, TestContext.Current.CancellationToken).Symbol is INamedTypeSymbol,
                $"SDK implicit import did not bind {name}.");
        }
    }

    [Theory]
    [InlineData("UseState")]
    [InlineData("UseReducer")]
    public void ReactorHooksAndHelpers_BindWithoutSourceStubs(string hookName)
    {
        var root = CompilingImplicitUsingFixture($$"""
            class P : Component {
             static Element SampleCard(string title, object body, string snippet) => null!;
             static Element VStack(params Element[] children) => null!;
             public override Element Render() {
              var (value, update) = {{hookName}}("x");
              Element Card(string input) => SampleCard("1", input, "s");
              return VStack(Card(value), SampleCard("2", value, "s"));
             }
            }
            """, reactor: true);
        var model = GallerySampleLintTests.BindingModel(root);
        foreach (var name in new[] { hookName, "Card" })
        {
            var call = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(i => i.Expression.ToString() == name);
            var info = model.GetSymbolInfo(call, TestContext.Current.CancellationToken);
            var method = Assert.IsAssignableFrom<IMethodSymbol>(info.Symbol);
            Assert.Equal(CandidateReason.None, info.CandidateReason);
            if (name == hookName)
            {
                Assert.Equal("Microsoft.UI.Reactor", method.ContainingAssembly.Name);
                Assert.Equal(SpecialType.System_String, Assert.Single(method.TypeArguments).SpecialType);
            }
            else Assert.Single(method.DeclaringSyntaxReferences);
        }
        Assert.Single(GallerySampleLintTests.CrossCardState(root));
    }

    static SyntaxNode CompilingImplicitUsingFixture(string source, bool reactor = false)
    {
        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken);
        var root = tree.GetRoot(TestContext.Current.CancellationToken);
        Assert.Empty(root.DescendantNodes().OfType<UsingDirectiveSyntax>());
        // Independent full-framework oracle: validate the no-using source as the SDK compiles it.
        var imports = SdkImplicitUsings + (reactor ? "\nglobal using Microsoft.UI.Reactor.Core;" : "");
        var compilation = CSharpCompilation.Create("ImplicitUsingFixture",
            [tree, CSharpSyntaxTree.ParseText(imports, cancellationToken: TestContext.Current.CancellationToken)],
            FrameworkReferences.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, $"Invalid implicit-using fixture: {string.Join("\n", errors)}");
        return root;
    }

    const string SdkImplicitUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;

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
