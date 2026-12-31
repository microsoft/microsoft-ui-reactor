using System.Runtime.CompilerServices;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Diagnostics;
using Xunit;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.SourceMap.Tests;

/// <summary>
/// Issue #2014. Calls to a constrained <c>[ReactorSourceTransparent]</c> helper with a type
/// argument generated code can't write. The interceptor has no constraint, so it finds the helper
/// by reflection, and what that finds only shows when it runs: the right overload, the real
/// <c>T</c>, and the caller's line.
/// </summary>
[Collection("SourceMap")]
public sealed class ConstrainedTransparentHelperTests : IDisposable
{
    public ConstrainedTransparentHelperTests() => ReactorSourceMap.Enabled = true;

    public void Dispose() => ReactorSourceMap.Enabled = false;

    private static int Line([CallerLineNumber] int line = 0) => line;

    private sealed record Item(string Name) : INamed;
    private record struct Slot(string Name) : INamed;
    private struct Raw { public int Value; }

    private static void AssertBuilt(string expected, int line, Element element)
    {
        Assert.Equal(expected, Assert.IsType<TextBlockElement>(element).Content);
        Assert.Equal(line, element.CallSite?.LineNumber);
    }

    [Fact]
    public void APrivateTypeArgument_ReachesTheHelperAndReportsTheCallersLine()
    {
        AssertBuilt("one Item a", Line(), NamedRows.Row(new Item("a")));
        AssertBuilt("one Slot b", Line(), NamedRows.Row(new Slot("b")));
        AssertBuilt("raw Raw 3", Line(), NamedRows.Unmanaged(new Raw { Value = 3 }));
        AssertBuilt("none Item", Line(), NamedRows.None<Item>());
        AssertBuilt("none Slot", Line(), NamedRows.None<Slot>());
    }

    [Fact]
    public void TheCallersOwnTypeParameter_ReachesTheHelper()
    {
        AssertBuilt("one Item a", OwnLine, Own(new Item("a")));
        AssertBuilt("one Slot b", OwnLine, Own(new Slot("b")));
    }

    private static readonly int OwnLine = Line() + 1;
    private static Element Own<TOuter>(TOuter item) where TOuter : INamed => NamedRows.Row(item);

    [Fact]
    public void Overloads_AreToldApartByTheirParameterTypes()
    {
        Item a = new("a");
        // With an object, both this and Row<T>(T) accept a T.
        AssertBuilt("object Item", Line(), NamedRows.Row<Item>((object)a));
        AssertBuilt("int Item 2", Line(), NamedRows.Row(a, 2));
        AssertBuilt("string Item x", Line(), NamedRows.Row(a, "x"));
        AssertBuilt("items Item 1+2", Line(), NamedRows.Row(new List<Item> { a }, a, a));
        AssertBuilt("grid Item 6", Line(), NamedRows.Row(new Item[2, 3]));
        AssertBuilt("tuple Item a y", Line(), NamedRows.Row((a, "y")));
        AssertBuilt("func Item a", Line(), NamedRows.Row(() => a));
        AssertBuilt("pair Item Slot", Line(), NamedRows.Row(a, new Slot("b")));
        AssertBuilt("pair Slot Item", Line(), NamedRows.Row(new Slot("b"), a));
    }

    [Fact]
    public void ADynamicParameter_ReachesTheOverloadTheCallWasBoundTo()
    {
        // Passed on as dynamic, the value would select Loose(int), and calling a delegate whose
        // type mentions a private Item would throw.
        AssertBuilt("loose dynamic 1", Line(), NamedRows.Loose((object)1));
        AssertBuilt("loose dynamic Item 1", Line(), NamedRows.Loose(new Item("a"), (object)1));
        AssertBuilt("loose dynamic PublicItem 1", Line(), NamedRows.Loose(new PublicItem("a"), (object)1));
    }

    [Fact]
    public void TheLookup_HappensOnce()
    {
        ReactorSourceMap.Enabled = false;
        // Only the first call's type argument needs the lookup. Warmed up, both only find a delegate or make a call.
        var found = Allocated(static () => NamedRows.Nothing(new Slot("a")));
        var written = Allocated(static () => NamedRows.Nothing(new PublicSlot("a")));

        Assert.Equal(written, found);

        static long Allocated(Func<Element?> call)
        {
            for (var i = 0; i < 200; i++) call();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) call();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    [Fact]
    public void AnException_ReachesTheCallerAsItWasThrown()
        => Assert.Equal("Item", Assert.Throws<InvalidOperationException>(() => NamedRows.Throws(new Item("a"))).Message);

    [Fact]
    public void AStringArgument_StillReportsWhereItWasWritten()
    {
        var card = Assert.IsType<BorderElement>(NamedRows.Card(new Item("a"),
            "label")); var line = Line();

        Assert.Equal(line, card.Child?.CallSite?.LineNumber);
        Assert.Equal(line - 1, card.CallSite?.LineNumber);
    }

    [Fact]
    public void ASignatureThatNeedsTheConstraint_ReportsNoLocation()
    {
        // The interceptor would have to restate it. With a type that can be written out, it doesn't.
        Assert.Null(NamedRows.Box(new NamedBox<Item>(new("a"))).CallSite);
        AssertBuilt("box PublicItem", Line(), NamedRows.Box(new NamedBox<PublicItem>(new("a"))));
    }
}

public interface INamed { string Name { get; } }
public sealed record PublicItem(string Name) : INamed;
public record struct PublicSlot(string Name) : INamed;
public sealed record NamedBox<T>(T Value) where T : INamed;

public static class NamedRows
{
    [ReactorSourceTransparent]
    public static Element Row<T>(T item) where T : INamed => TextBlock($"one {typeof(T).Name} {item.Name}");
    [ReactorSourceTransparent]
    public static Element Row<T>(object item) where T : INamed => TextBlock($"object {typeof(T).Name}");
    [ReactorSourceTransparent]
    public static Element Row<T>(T item, int n) where T : INamed => TextBlock($"int {typeof(T).Name} {n}");
    [ReactorSourceTransparent]
    public static Element Row<T>(T item, string s) where T : INamed => TextBlock($"string {typeof(T).Name} {s}");
    [ReactorSourceTransparent]
    public static Element Row<T>(IReadOnlyList<T> items, params T[] more) where T : INamed => TextBlock($"items {typeof(T).Name} {items.Count}+{more.Length}");
    [ReactorSourceTransparent]
    public static Element Row<T>(T[,] grid) where T : INamed => TextBlock($"grid {typeof(T).Name} {grid.Length}");
    [ReactorSourceTransparent]
    public static Element Row<T>((T Item, string Text) pair) where T : INamed => TextBlock($"tuple {typeof(T).Name} {pair.Item.Name} {pair.Text}");
    [ReactorSourceTransparent]
    public static Element Row<T>(Func<T> make) where T : INamed => TextBlock($"func {typeof(T).Name} {make().Name}");
    [ReactorSourceTransparent]
    public static Element Row<T, TOther>(T item, TOther other) where T : INamed where TOther : INamed => TextBlock($"pair {typeof(T).Name} {typeof(TOther).Name}");

    // Not called. The trim analyzer checks the lookups of Row against these too, and this project
    // builds with its warnings as errors.
    public static Element Row<T>(T item, long n) where T : INamed, new() => TextBlock("new");
    public static Element Row<T>(T item, char c) where T : struct, INamed => TextBlock("struct");
    public static Element Row<T, TOther, TThird>(T a, TOther b, TThird c) where TThird : new() => TextBlock("three");

    [ReactorSourceTransparent]
    public static Element Loose(dynamic any) => TextBlock($"loose dynamic {any}");
    [ReactorSourceTransparent]
    public static Element Loose(int any) => TextBlock($"loose int {any}");
    [ReactorSourceTransparent]
    public static Element Loose<T>(T item, dynamic any) where T : INamed => TextBlock($"loose dynamic {typeof(T).Name} {any}");
    [ReactorSourceTransparent]
    public static Element Loose<T>(T item, int any) where T : INamed => TextBlock($"loose int {typeof(T).Name} {any}");
    [ReactorSourceTransparent]
    public static Element? Nothing<T>(T item) where T : INamed => null;

    [ReactorSourceTransparent]
    public static Element None<T>() where T : INamed => TextBlock($"none {typeof(T).Name}");
    [ReactorSourceTransparent]
    public static Element Unmanaged<T>(T value) where T : unmanaged => TextBlock($"raw {typeof(T).Name} {Unsafe.As<T, int>(ref value)}");
    [ReactorSourceTransparent]
    public static Element Throws<T>(T item) where T : INamed => throw new InvalidOperationException(typeof(T).Name);
    [ReactorSourceTransparent]
    public static Element Card<T>(T item, Element label) where T : INamed => Border(label);
    [ReactorSourceTransparent]
    public static Element Box<T>(NamedBox<T> box) where T : INamed => TextBlock($"box {typeof(T).Name}");
}
