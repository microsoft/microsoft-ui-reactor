using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Issue #1999. Hot Reload adds an interceptor to the running app for every call added in an
/// edit, and Roslyn loses an added type parameter's type constraints (dotnet/roslyn#73448), so
/// a call through such an interceptor throws <c>VerificationException</c>. It also rejects an
/// edit that gives an existing name a different signature. These tests run the generator on
/// both sides of an edit and check what Hot Reload would have to add or change.
/// </summary>
public sealed class SourceMapHotReloadGeneratorTests
{
    // Its own surface rather than SourceMapTransparentGeneratorTests': that one has no
    // Component factories, and adding them there would change what its other tests bind to.
    private const string Surface = """

        namespace Microsoft.UI.Reactor
        {
            using Microsoft.UI.Reactor.Core;

            public abstract class ReactorApp
            {
                public static void Run<TRoot>(string title) where TRoot : App.View, new() { }
            }
        }

        namespace App
        {
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;

            public abstract class View { }
            public class Main : View { }
            public interface IRow { }
            public class Row : IRow { }
            public class Pair<T> : IRow { }
            public class @event : IRow { }
            [global::System.Obsolete] public class Old : IRow { }

            public static class Helpers
            {
                [ReactorSourceTransparent] public static Element Show<T>(T row) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Show<T, TKey>(T row, TKey key) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Number<T>(T value) where T : struct => new EmptyElement();
                [ReactorSourceTransparent] public static Element Flags<T>(T value) where T : class, new() => new EmptyElement();
            }

            public static class Screen
            {
                private class Hidden : IRow { }

                public static void Render<TOuter>(TOuter outer) where TOuter : IRow
                {
                    BODY
                }
            }
        }
        """;

    /// <summary>The generated interceptors, by name. <c>Run</c> fails if they do not compile.</summary>
    private static Dictionary<string, MethodDeclarationSyntax> Interceptors(string body)
    {
        var (_, generated) = SourceMapTransparentGeneratorTests.Run(Surface.Replace("BODY", body, global::System.StringComparison.Ordinal));
        return CSharpSyntaxTree.ParseText(generated, cancellationToken: TestContext.Current.CancellationToken)
            .GetRoot(TestContext.Current.CancellationToken)
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(static m => m.AttributeLists.ToString().Contains("InterceptsLocation", global::System.StringComparison.Ordinal))
            .ToDictionary(static m => m.Identifier.ValueText);
    }

    private static MethodDeclarationSyntax Interceptor(string body) => Assert.Single(Interceptors(body)).Value;

    private static string Shape(MethodDeclarationSyntax m)
        => $"{m.ReturnType} {m.TypeParameterList}{m.ParameterList} {string.Join(" ", m.ConstraintClauses)}";

    [Theory]
    [InlineData("Helpers.Show(new Row());", "Show<global::App.Row>(__a0)")]
    [InlineData("Helpers.Show(new Pair<string[]>(), 1);", "Show<global::App.Pair<string[]>, int>(__a0, __a1)")]
    [InlineData("Helpers.Number(1);", "Number<int>(__a0)")]
    [InlineData("Helpers.Show(new @event());", "Show<global::App.@event>(__a0)")]
    [InlineData("Microsoft.UI.Reactor.ReactorApp.Run<Main>(\"t\");", "Run<global::App.Main>(__a0)")]
    public void AConstrainedGeneric_IsInterceptedByANonGenericMethod(string body, string forwardsTo)
    {
        var interceptor = Interceptors(body).Values.Single(m => m.Body!.ToString().Contains(forwardsTo, global::System.StringComparison.Ordinal));

        Assert.Null(interceptor.TypeParameterList);
        Assert.Empty(interceptor.ConstraintClauses);
    }

    [Theory]
    [InlineData("Helpers.Show(new Hidden());")]
    [InlineData("Helpers.Show(outer);")]
    [InlineData("Helpers.Show(new Pair<Hidden>());")]
    // Nameable, but naming it would report CS0612 in the generated file.
    [InlineData("Helpers.Show(new Old());")]
    public void ATypeGeneratedCodeCannotName_StaysGeneric(string body)
    {
        // Still intercepted: a build works, and only adding the call under Hot Reload does not.
        Assert.Equal("where T : global::App.IRow", Assert.Single(Interceptor(body).ConstraintClauses).ToString().Trim());
    }

    [Fact]
    public void ConstraintsThatAreOnlyFlags_StayGeneric()
        => Assert.Equal("where T : class, new()", Assert.Single(Interceptor("Helpers.Flags(new Row());").ConstraintClauses).ToString().Trim());

    [Fact]
    public void AnInsertedCall_AddsOnlyItsOwnInterceptor()
    {
        const string Before = "Helpers.Show(new Hidden()); Helpers.Show(new Hidden(), 1); Helpers.Show(new Row());";
        var before = Interceptors(Before);
        var after = Interceptors("Microsoft.UI.Reactor.Factories.TextBlock(\"new\"); Helpers.Show(new Row(), 2); " + Before);

        Assert.Equal(3, before.Count);
        Assert.Equal(5, after.Count);
        // Every old name is still there with the signature it had, so nothing is rejected and
        // the constrained interceptors are updated, not added.
        Assert.All(before, b => Assert.Equal(Shape(b.Value), Shape(after[b.Key])));
        Assert.All(after.Where(a => !before.ContainsKey(a.Key)), a => Assert.Empty(a.Value.ConstraintClauses));
    }

    [Fact]
    public void AnInsertedCallOfTheSameName_NeverChangesWhatANameMeans()
    {
        // Overloads share a method name, so numbering by name alone would shift Show<T, TKey>
        // onto the name Show<T> had.
        var before = Interceptors("Helpers.Show(new Hidden()); Helpers.Show(new Hidden(), 1);");
        var after = Interceptors("Helpers.Show(new Hidden()); Helpers.Show(new Hidden()); Helpers.Show(new Hidden(), 1);");

        Assert.Equal(3, after.Count);
        Assert.All(before, b => Assert.Equal(Shape(b.Value), Shape(after[b.Key])));
    }
}
