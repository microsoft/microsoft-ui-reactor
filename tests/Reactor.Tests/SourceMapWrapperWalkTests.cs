using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Spec 010 — how the source-map generator decides that a DSL call can be trusted in a
/// compilation that declares <c>[GenerateReactorWrapper]</c> records, for the parts of that
/// decision that cache their answers. A wrong cached answer stamps a call the real compilation
/// may bind differently, so each case checks that a call that cannot be trusted stays
/// unstamped, beside one that can.
/// </summary>
public sealed class SourceMapWrapperWalkTests
{
    private const string TextBlockInterceptor = @"__Reactor_TextBlock_\d+\(";

    private const string Declarations = """
        namespace App
        {
            public class Gauge { public double Value { get; set; } }

            [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Gauge))]
            public partial record GaugeElement;

            public static class Helpers
            {
                public static GaugeElement? Stored;
                public static object? Pick(int index, object? state) => state;
                public static Microsoft.UI.Reactor.Core.Element Use(
                    global::System.Func<int, Microsoft.UI.Reactor.Core.Element> view,
                    global::System.Func<int, object?> state) => view(0);
            }
        }
        """;

    [Theory]
    [InlineData("GaugeElementExtensions", false)]
    [InlineData("OtherExtensions", true)]
    public void SimpleNameInTheAuthorsHalfOfTheModifierClass_IsNotTrusted(string className, bool stamped)
    {
        // Inside GaugeElementExtensions the generated Value(this GaugeElement, double) modifier
        // joins the class and is found before anything outside it, so the call is left alone.
        // The same code in any other class only ever sees the hand-written Value.
        var user = $$"""
            namespace App
            {
                public static partial class {{className}}
                {
                    public static GaugeElement? Mentioned;
                    public static string Value(int target, double value) => "";
                    public static Microsoft.UI.Reactor.Core.Element Render() => Microsoft.UI.Reactor.Factories.TextBlock(Value(0, 5));
                }
            }
            """;

        var (_, generated) = SourceMapTransparentGeneratorTests.Run(
            user,
            extraFiles: [("Declarations.cs", Declarations)],
            completeAfterGeneration: """
                namespace App
                {
                    partial record GaugeElement : Microsoft.UI.Reactor.Core.Element;
                    public static partial class GaugeElementExtensions
                    {
                        public static GaugeElement Value(this GaugeElement element, double value) => element;
                    }
                }
                """);

        if (stamped) Assert.Matches(TextBlockInterceptor, generated);
        else Assert.DoesNotMatch(TextBlockInterceptor, generated);
    }

    [Fact]
    public void CallFinishedInsideAWalkThatReachesAWrapper_IsNotTrustedLater()
    {
        // The VStack is asked first. Its walk follows x into the second lambda, whose y leads
        // back into the first lambda and so to the TextBlock below, cut short as a cycle; only
        // then does the second lambda reach the wrapper-typed Stored. The TextBlock depends on
        // that same Stored through x, so its own question, asked afterwards, must not reuse an
        // answer the cycle cut short.
        const string user = """
            namespace App
            {
                public static class Screen
                {
                    public static Microsoft.UI.Reactor.Core.Element Render() => Helpers.Use(
                        x => Microsoft.UI.Reactor.Factories.VStack(Microsoft.UI.Reactor.Factories.TextBlock(x.ToString())),
                        y => Helpers.Pick(y, Helpers.Stored));
                }
            }
            """;

        var (_, generated) = SourceMapTransparentGeneratorTests.Run(
            user,
            extraFiles: [("Declarations.cs", Declarations)],
            completeAfterGeneration: "namespace App { partial record GaugeElement : Microsoft.UI.Reactor.Core.Element; }");

        Assert.DoesNotMatch(TextBlockInterceptor, generated);
    }
}
