using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Issue #1999. Hot Reload adds an interceptor to the running app for every call added in an
/// edit, and Roslyn loses an added type parameter's type constraints (dotnet/roslyn#73448), so
/// a call through such an interceptor throws <c>VerificationException</c>. It also re-emits only
/// the members that were edited, so the interceptors other members call have to survive. These
/// tests run the generator on both sides of an edit and check what Hot Reload would have to add
/// or change. <c>Run</c> fails if the generated code has an error or a warning.
/// </summary>
public sealed class SourceMapHotReloadGeneratorTests
{
    // Its own surface rather than SourceMapTransparentGeneratorTests': adding to that one would
    // change what its other tests bind to.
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
            using Microsoft.UI.Reactor;
            using Microsoft.UI.Reactor.Core;
            using Microsoft.UI.Reactor.Diagnostics;

            public abstract class View { }
            public class Main : View { }
            public interface IRow { }
            public class Row : IRow { }
            public class Pair<T> : IRow { public class Inner<U> { } }
            public class Grid<T> where T : IRow { }
            public class Pool<T> where T : new() { }
            public class @event : IRow { }
            [global::System.Obsolete] public class Old : IRow { }
            [global::System.Diagnostics.CodeAnalysis.Experimental("TEST001")] public class Trial : IRow { }
            file class Local : IRow { }

            public static class Helpers
            {
                [ReactorSourceTransparent] public static Element Show<T>(T row) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Show<T, TKey>(T row, TKey key) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Number<T>(T value) where T : struct => new EmptyElement();
                [ReactorSourceTransparent] public static Element Flags<T>(T value) where T : class, new() => new EmptyElement();
                [ReactorSourceTransparent] public static Element Either<T>(T row, Row other) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Either<T>(Row alternate, T other) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Both<T>(T row) where T : class, IRow, new() => new EmptyElement();
                [ReactorSourceTransparent] public static Element Shapes<T>(Pair<T>.Inner<int> nested, (T Row, string? Name) tuple, T?[,] grid, dynamic any, params global::System.Collections.Generic.List<T[]>[] rest) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Loose(dynamic any) => new EmptyElement();
                [ReactorSourceTransparent] public static Element Grid<T>(Grid<T> grid) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Grids<T>(global::System.Func<Grid<T>[]> grids, T row) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Maybe<T>(T? value) where T : struct => new EmptyElement();
                [ReactorSourceTransparent] public static Element Weak<T>(global::System.WeakReference<T> row) where T : Row => new EmptyElement();
                [ReactorSourceTransparent] public static Element Pooled<T>(Pool<T> pool) where T : struct => new EmptyElement();
                [ReactorSourceTransparent] public static Element Sixteen<T>(T a, int b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, int p) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Seventeen<T>(T a, int b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, int p, int q) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Bound<T>(T row, dynamic any) where T : IRow => new EmptyElement();
                [ReactorSourceTransparent] public static Element Reflects<[global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties)] T>(T value) where T : struct => new EmptyElement();
                [ReactorSourceTransparent] public static Element Neighbour<T>(T row) where T : IRow => new EmptyElement();
                [global::System.Diagnostics.CodeAnalysis.RequiresUnreferencedCode("test")] public static Element Neighbour(string row) => new EmptyElement();
            }

            public static class Screen
            {
                private class Hidden : IRow { }
                private class HiddenRow : Row { }
                private class HiddenMain : View { }
                private struct Secret { }

                public static void Render<TOuter>(TOuter outer) where TOuter : IRow
                {
        #pragma warning disable CS0612, CS8631, TEST001
                    BODY
                }

                UNEDITED
            }
        }
        """;

    /// <summary>The generated interceptors, by name.</summary>
    private static Dictionary<string, MethodDeclarationSyntax> Interceptors(
        string body, string unedited = "", MetadataReference[]? references = null, (string, string)[]? files = null)
    {
        var (_, generated) = SourceMapTransparentGeneratorTests.Run(
            Surface.Replace("BODY", body, global::System.StringComparison.Ordinal).Replace("UNEDITED", unedited, global::System.StringComparison.Ordinal),
            extraReferences: references, extraFiles: files);
        return CSharpSyntaxTree.ParseText(generated, cancellationToken: TestContext.Current.CancellationToken)
            .GetRoot(TestContext.Current.CancellationToken)
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(static m => m.AttributeLists.ToString().Contains("InterceptsLocation", global::System.StringComparison.Ordinal))
            .ToDictionary(static m => m.Identifier.ValueText);
    }

    private static string Constraint(IEnumerable<MethodDeclarationSyntax> interceptors)
        => Assert.Single(Assert.Single(interceptors).ConstraintClauses).ToString().Trim();

    /// <summary>The one interceptor is generic, has no constraint, and finds its target with <paramref name="lookup"/>.</summary>
    private static void AssertLooksUp(string lookup, IEnumerable<MethodDeclarationSyntax> interceptors)
    {
        var interceptor = Assert.Single(interceptors);
        Assert.NotNull(interceptor.TypeParameterList);
        Assert.Empty(interceptor.ConstraintClauses);
        Assert.Contains(lookup, interceptor.Body!.ToString());
    }

    [Theory]
    [InlineData("Helpers.Show(new Row());", "Show<global::App.Row>(__a0)")]
    [InlineData("Helpers.Show(new Pair<string[]>(), 1);", "Show<global::App.Pair<string[]>, int>(__a0, __a1)")]
    [InlineData("Helpers.Number(1);", "Number<int>(__a0)")]
    [InlineData("Helpers.Show(new @event());", "Show<global::App.@event>(__a0)")]
    [InlineData("Microsoft.UI.Reactor.ReactorApp.Run<Main>(\"t\");", "Run<global::App.Main>(__a0)")]
    // The written-out argument repeats CS8631, which the snippet suppresses at the call.
    [InlineData("Helpers.Show(default(Row?));", "Show<global::App.Row?>(__a0)")]
    public void AConstrainedGeneric_IsInterceptedByANonGenericMethod(string body, string forwardsTo)
    {
        var interceptor = Assert.Single(Interceptors(body)).Value;

        Assert.Contains(forwardsTo, interceptor.Body!.ToString());
        Assert.Null(interceptor.TypeParameterList);
        Assert.Empty(interceptor.ConstraintClauses);
    }

    [Theory]
    [InlineData("Helpers.Show(new Hidden());")]
    [InlineData("Helpers.Show(outer);")]
    [InlineData("Helpers.Show(new Pair<Hidden>());")]
    [InlineData("Helpers.Show(new Local());")]
    // Nameable, but naming one reports a diagnostic the user can't suppress in a generated file.
    [InlineData("Helpers.Show(new Old());")]
    [InlineData("Helpers.Show(new Trial());")]
    // Closed, both overloads take (Row, Row) and the forwarding call is CS0121.
    [InlineData("Helpers.Either<Row>(row: new Row(), other: new Row());")]
    public void ATypeArgumentGeneratedCodeCannotWrite_IsForwardedWithoutTheConstraint(string body)
        => AssertLooksUp("typeof(global::App.Helpers).GetMethod(@\"", Interceptors(body).Values);

    [Fact]
    public void AForwardedCall_KeepsTheConstraintsHotReloadKeeps()
        => Assert.Equal("where T : class, new()", Constraint(Interceptors("Helpers.Both(new Hidden());").Values));

    [Fact]
    public void AForwardedCall_SelectsTheOverloadByEveryParameterType()
        => AssertLooksUp(
            "typeof(global::App.Pair<>.Inner<>), global::System.Type.MakeGenericMethodParameter(0), typeof(int))"
            + ", global::System.Type.MakeGenericSignatureType(typeof(global::System.ValueTuple<,>), global::System.Type.MakeGenericMethodParameter(0), typeof(string))"
            + ", global::Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.SignatureArray(global::System.Type.MakeGenericMethodParameter(0), 2)"
            + ", typeof(object)"
            + ", global::Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.SignatureArray(global::System.Type.MakeGenericSignatureType(typeof(global::System.Collections.Generic.List<>), "
            + "global::Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.SignatureArray(global::System.Type.MakeGenericMethodParameter(0), 1)), 1)",
            Interceptors("Helpers.Shapes<Hidden>(new(), default, new Hidden[1, 1], 1);").Values);

    /// <summary>
    /// The signature can't be written without the constraint, so the interceptor would break when
    /// Hot Reload adds it. The element goes without a location instead.
    /// </summary>
    [Theory]
    [InlineData("Helpers.Grid(new Grid<Hidden>());")]
    [InlineData("Helpers.Grids(() => new Grid<Hidden>[0], new Hidden());")]
    [InlineData("Helpers.Maybe<Secret>(null);")]
    // WeakReference<T> needs a class, which T is only known to be because of the constraint.
    [InlineData("Helpers.Weak(new global::System.WeakReference<HiddenRow>(new HiddenRow()));")]
    [InlineData("Helpers.Pooled(new Pool<Secret>());")]
    // No Func takes seventeen arguments.
    [InlineData("Helpers.Seventeen(new Hidden(), 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17);")]
    public void ASignatureThatNeedsTheConstraint_IsNotIntercepted(string body)
        => Assert.Empty(Interceptors(body));

    [Theory]
    [InlineData("Helpers.Grid(new Grid<Row>());")]
    [InlineData("Helpers.Maybe<int>(null);")]
    public void ASignatureThatNeedsTheConstraint_IsStillInterceptedWithATypeThatCanBeWritten(string body)
        => Assert.Null(Assert.Single(Interceptors(body)).Value.TypeParameterList);

    /// <summary>The trimmer would warn about the lookup, in a file where nobody can suppress it.</summary>
    [Theory]
    [InlineData("Helpers.Reflects(new Secret());")]
    [InlineData("Helpers.Neighbour(new Hidden());")]
    public void AnOverloadWithTrimAnnotations_IsNotLookedUp(string body)
        => Assert.Empty(Interceptors(body));

    [Fact]
    public void AFuncTakesSixteenArguments()
        => AssertLooksUp("GetMethod(@\"Sixteen\"", Interceptors("Helpers.Sixteen(new Hidden(), 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16);").Values);

    [Fact]
    public void AForwardedStruct_KeepsItsConstructorWhenTrimmed()
        => Assert.Contains("PublicParameterlessConstructor", Assert.Single(Interceptors("Helpers.Number(new Secret());")).Value.TypeParameterList!.ToString());

    [Fact]
    public void ADynamicParameter_DoesNotStopATypeArgumentFromBeingWritten()
        => Assert.Contains("Bound<global::App.Row>(__a0, (object)__a1!)", Assert.Single(Interceptors("Helpers.Bound(new Row(), 1);")).Value.Body!.ToString());

    [Fact]
    public void ARootMountOfAPrivateType_KeepsItsConstraint()
        // Nobody adds Run to an app that is already running, so it needs no way around it.
        => Assert.Equal("where TRoot : global::App.View, new()", Constraint(Interceptors(
            "Microsoft.UI.Reactor.ReactorApp.Run<HiddenMain>(\"t\");").Values));

    [Fact]
    public void AHelperWithADynamicParameter_CompilesWhenIntercepted()
        // Calling it makes the result dynamic too, which the stamping code can't use.
        => Assert.Single(Interceptors("Helpers.Loose(1);"));

    private const string NumberLookup = "typeof(global::App.Helpers).GetMethod(@\"Number\", 1, ";

    [Fact]
    public void ANameDeclaredByTwoReferences_IsForwardedWithoutTheConstraint()
        => AssertLooksUp(NumberLookup, Interceptors(
            "Helpers.Number(LibA.Make());", references: [Library("LibA"), Library("LibB")]).Values);

    [Fact]
    public void ATypeBehindAnExternAlias_IsForwardedWithoutTheConstraint()
        => AssertLooksUp(NumberLookup, Interceptors(
            "Helpers.Number(Bridge.Make());",
            references: [Library("LibA").WithAliases(["Aliased"])],
            files: [("Bridge.cs", "extern alias Aliased; public static class Bridge { public static Aliased::Model.Row Make() => default; }")]).Values);

    [Fact]
    public void AReferencedTypeWhoseNameIsNotCSharp_IsForwardedWithoutTheConstraint()
    {
        // F# and IL can declare one, and C# can still pass a value of it by inference.
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("Odd"), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule("Odd");
        var row = module.DefineType("Odd Row", global::System.Reflection.TypeAttributes.Public | global::System.Reflection.TypeAttributes.Sealed, typeof(global::System.ValueType));
        row.DefineField("Value", typeof(int), global::System.Reflection.FieldAttributes.Public);
        row.CreateType();
        var factory = module.DefineType("OddLib", global::System.Reflection.TypeAttributes.Public);
        factory.DefineField("Value", row, global::System.Reflection.FieldAttributes.Public | global::System.Reflection.FieldAttributes.Static);
        factory.CreateType();
        using var image = new global::System.IO.MemoryStream();
        assembly.Save(image);

        AssertLooksUp(NumberLookup, Interceptors(
            "Helpers.Number(OddLib.Value);", references: [MetadataReference.CreateFromImage(image.ToArray())]).Values);
    }

    private static PortableExecutableReference Library(string name)
    {
        var compilation = CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText($"namespace Model {{ public struct Row {{ }} }} public static class {name} {{ public static Model.Row Make() => default; }}", cancellationToken: TestContext.Current.CancellationToken)],
            [MetadataReference.CreateFromFile(((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(global::System.IO.Path.PathSeparator).First(static p => p.EndsWith("System.Private.CoreLib.dll", global::System.StringComparison.OrdinalIgnoreCase)))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new global::System.IO.MemoryStream();
        Assert.True(compilation.Emit(image, cancellationToken: TestContext.Current.CancellationToken).Success);
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    [Fact]
    public void ConstraintsThatAreOnlyFlags_StayGeneric()
        => Assert.Equal("where T : class, new()", Constraint(Interceptors("Helpers.Flags(new Row());").Values));

    /// <summary>
    /// Hot Reload does not re-emit an unedited member, so it goes on calling the interceptors it
    /// was compiled with. Each must still exist and stamp the line it did before.
    /// </summary>
    [Theory]
    [InlineData("public static void Render() { Factories.TextBlock(\"b\"); Helpers.Show(new Hidden()); }")]
    [InlineData("public static Element Prop => Factories.VStack(Factories.TextBlock(\"b\"), Helpers.Show(new Hidden()));")]
    [InlineData("public static Element Field = Factories.VStack(Factories.TextBlock(\"b\"), Helpers.Show(new Hidden()));")]
    [InlineData("static Screen() { Factories.TextBlock(\"b\"); Helpers.Show(new Hidden()); }")]
    [InlineData("public static void Nested() { global::System.Action a = () => Factories.TextBlock(\"b\"); void L() => Helpers.Show(new Hidden()); a(); L(); }")]
    public void AnEditInOneMember_LeavesTheInterceptorsOfOthersAlone(string unedited)
    {
        const string Before = "Factories.TextBlock(\"a\"); Helpers.Show(new Hidden()); Factories.TextBlock(\"c\");";
        var before = Interceptors(Before, unedited);
        var alone = Interceptors("", unedited);
        Assert.True(alone.Count >= 2);

        string[] edits =
        [
            "",
            "Factories.TextBlock(\"c\");",
            "Factories.TextBlock(\"new\"); Helpers.Show(new Hidden()); Helpers.Show(new Row()); " + Before,
        ];
        foreach (var after in edits.Select(edit => Interceptors(edit, unedited)))
        {
            Assert.All(alone, i =>
            {
                Assert.Equal(Text(i.Value), Text(before[i.Key]));
                Assert.Equal(Text(i.Value), Text(after[i.Key]));
            });
        }

        // Everything but [InterceptsLocation], whose data holds a checksum of the whole file.
        static string Text(MethodDeclarationSyntax m)
            => m.WithAttributeLists(default).NormalizeWhitespace().ToFullString();
    }

    [Fact]
    public void AnEditInOneFile_LeavesAFileLocalTypeOfTheSameNameElsewhereAlone()
    {
        var before = InSecondFile("");
        var after = InSecondFile("Microsoft.UI.Reactor.Factories.TextBlock(\"new\");");

        Assert.Equal(before, after);

        // The one interceptor called from B.cs, after editing the type A.cs declares.
        static (string Name, string Body) InSecondFile(string edit)
        {
            var interceptor = Assert.Single(
                Interceptors("", files: [("A.cs", Same("A", edit)), ("B.cs", Same("B", ""))]).Values,
                static m => m.Body!.ToString().Contains("@\"B.cs\"", global::System.StringComparison.Ordinal));
            return (interceptor.Identifier.ValueText, interceptor.Body!.ToString());
        }

        // The compiler rejects interceptors for files with identical text, hence the comment.
        static string Same(string file, string edit)
            => $"file static class Same {{ static void M() {{ {edit} Microsoft.UI.Reactor.Factories.TextBlock(\"x\"); }} }} // {file}";
    }

    [Fact]
    public void WithinAMember_ANameNeverChangesItsSignature()
    {
        // Overloads share a method name, so numbering by it alone would shift Show<T, TKey>
        // onto the name Show<T> had, which Hot Reload rejects.
        var before = Interceptors("Helpers.Show(new Hidden()); Helpers.Show(new Hidden(), 1);");
        var after = Interceptors("Helpers.Show(new Hidden()); Helpers.Show(new Hidden()); Helpers.Show(new Hidden(), 1);");

        Assert.Equal(3, after.Count);
        Assert.All(before, b => Assert.Equal(b.Value.ParameterList.ToString(), after[b.Key].ParameterList.ToString()));
    }

    [Fact]
    public void Names_AreTheSameInEveryProcess()
        // The build and dotnet watch run the generator in different processes, so a name can't
        // depend on string.GetHashCode, which is seeded per process.
        => Assert.Equal("__Reactor_Number_9225a7bddb379e64_0", Assert.Single(Interceptors("Helpers.Number(1);")).Key);
}