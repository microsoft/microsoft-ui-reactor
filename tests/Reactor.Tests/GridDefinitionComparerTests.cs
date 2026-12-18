using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// The Grid descriptor rebuilds its row and column definitions only when the tracks change.
/// <c>Grid(columns, rows, ...)</c> allocates a new <see cref="GridDefinition"/> on every render, so
/// the comparison has to be by value, or an unchanged grid clears and re-adds every track each time.
/// </summary>
public class GridDefinitionComparerTests
{
    private static readonly GridElement.GridDefinitionComparer Comparer = GridElement.GridDefinitionComparer.Instance;

    [Fact]
    public void NewDefinitionWithTheSameTracks_IsEqual()
    {
        var a = new GridDefinition(new[] { GridSize.Px(64), GridSize.Star(1) }, new[] { GridSize.Auto });
        var b = new GridDefinition(new[] { GridSize.Px(64), GridSize.Star(1) }, new[] { GridSize.Auto });

        Assert.NotEqual(a, b); // record equality compares the arrays by reference
        Assert.True(Comparer.Equals(a, b));
        Assert.Equal(Comparer.GetHashCode(a), Comparer.GetHashCode(b));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AnyTrackDifference_IsNotEqual(int variant)
    {
        var a = new GridDefinition(new[] { GridSize.Px(64), GridSize.Star(1) }, new[] { GridSize.Auto });
        var b = variant switch
        {
            0 => new GridDefinition(new[] { GridSize.Px(65), GridSize.Star(1) }, new[] { GridSize.Auto }),
            1 => new GridDefinition(new[] { GridSize.Star(1), GridSize.Px(64) }, new[] { GridSize.Auto }),
            2 => new GridDefinition(new[] { GridSize.Px(64), GridSize.Star(1) }, new[] { GridSize.Auto, GridSize.Auto }),
            _ => new GridDefinition(new[] { GridSize.Px(64), new GridSize(1, GridUnitType.Star, min: 10) }, new[] { GridSize.Auto }),
        };

        Assert.False(Comparer.Equals(a, b));
    }

    [Fact]
    public void GridElements_WithEqualTracks_CompareEqual()
    {
        var children = new Element[] { new TextBlockElement("cell") };
        var a = new GridElement(new GridDefinition(new[] { GridSize.Px(64) }, new[] { GridSize.Auto }), children);
        var b = new GridElement(new GridDefinition(new[] { GridSize.Px(64) }, new[] { GridSize.Auto }), children);
        var wider = new GridElement(new GridDefinition(new[] { GridSize.Px(65) }, new[] { GridSize.Auto }), children);

        Assert.True(Element.OwnPropsEqual(a, b));
        Assert.True(Element.ShallowEquals(a, b));
        Assert.False(Element.OwnPropsEqual(a, wider));
        Assert.False(Element.ShallowEquals(a, wider));
    }

    [Fact]
    public void Null_IsEqualOnlyToNull()
    {
        var a = new GridDefinition(new[] { GridSize.Px(64) }, new[] { GridSize.Auto });
        Assert.True(Comparer.Equals(null, null));
        Assert.False(Comparer.Equals(a, null));
        Assert.False(Comparer.Equals(null, a));
    }
}
