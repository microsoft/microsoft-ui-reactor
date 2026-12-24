using System;
using System.Collections.Generic;
using Microsoft.UI.Reactor.Core;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// PR #455 CR item #2 — a bucketed <see cref="Element"/> field written to
/// <c>null</c> must not materialize (or keep) a non-null empty
/// <see cref="ElementExtras"/>. An empty bucket is not <c>Equals</c> to
/// <c>null</c>, so without normalization the synthesized record equality would
/// diverge between an extras-free element and one whose only "extra" is a
/// field explicitly set to null.
/// </summary>
public class ElementExtrasBucketTests
{
    private static readonly TextBlockElement Base = new("hi");

    [Fact]
    public void Setting_Bucketed_Field_To_Null_On_Extras_Free_Element_Stays_Equal()
    {
        var cleared = Base with { Attached = null };

        Assert.Null(cleared.Extensions);
        Assert.Equal(Base, cleared);
        Assert.Equal(Base.GetHashCode(), cleared.GetHashCode());
    }

    [Fact]
    public void Clearing_The_Only_Bucketed_Field_Collapses_Bucket_To_Null()
    {
        var dict = new Dictionary<Type, object> { [typeof(int)] = 1 };
        var withAttached = Base with { Attached = dict };
        Assert.NotNull(withAttached.Extensions);

        var cleared = withAttached with { Attached = null };

        Assert.Null(cleared.Extensions);
        Assert.Equal(Base, cleared);
    }

    [Fact]
    public void Setting_A_Real_Bucketed_Value_Differs_From_Extras_Free()
    {
        var dict = new Dictionary<Type, object> { [typeof(int)] = 1 };
        var withAttached = Base with { Attached = dict };

        Assert.NotEqual(Base, withAttached);
        Assert.NotNull(withAttached.Extensions);
        Assert.Same(dict, withAttached.Attached);
    }

    [Fact]
    public void IndependentCompactHolders_CompareByDictionaryBeforeAndAfterProjection()
    {
        var dict = new Dictionary<Type, object> { [typeof(GridAttached)] = new GridAttached(2, 3) };
        var a = Base with { Attached = dict };
        var b = Base with { Attached = dict };
        Assert.Equal(a, b);
        int hash = a.GetHashCode();
        Assert.Equal(hash, b.GetHashCode());
        Assert.Same(dict, a.Extensions!.Attached);
        Assert.Equal(a, b);
        Assert.Equal(hash, a.GetHashCode());
        Assert.Equal(hash, b.GetHashCode());
        Assert.NotEqual(a, b with { Extensions = new DerivedExtras { Attached = dict } });
    }

    private sealed record DerivedExtras : ElementExtras;

    [Fact]
    public void AttachedOnly_Expansion_Preserves_Identity_Equality_And_Other_Extras()
    {
        var dict = new Dictionary<Type, object> { [typeof(GridAttached)] = new GridAttached(2, 3) };
        var compact = Base with { Attached = dict };
        var clone = compact with { Content = "next" };
        var site = new SourceLocation("Grid.cs", 7, 1);
        var stamped = compact with { CallSite = site };
        var themed = compact with { ThemeBindings = new Dictionary<string, ThemeRef> { ["Foreground"] = Theme.Accent } };
        Assert.Same(dict, stamped.Attached);
        Assert.Equal(site, stamped.CallSite);
        Assert.Null(compact.CallSite);
        Assert.Same(dict, themed.Attached);
        Assert.NotEqual(compact, themed);
        Assert.Null(compact.ThemeBindings);
        Assert.Equal(compact, stamped);
        Assert.Equal(compact.GetHashCode(), stamped.GetHashCode());
        Assert.Same(compact.Extensions, clone.Extensions);
        Assert.Same(dict, clone.Extensions!.Attached);
        Assert.Equal(compact, themed with { ThemeBindings = null });
        Assert.Null((compact with { Attached = null }).Extensions);
    }

    [Fact]
    public void Clearing_One_Of_Several_Fields_Keeps_The_Non_Empty_Bucket()
    {
        var dict = new Dictionary<Type, object> { [typeof(int)] = 1 };
        var both = Base with { Attached = dict, ConnectedAnimationKey = "hero" };

        var clearedAttached = both with { Attached = null };

        Assert.NotNull(clearedAttached.Extensions);
        Assert.Equal("hero", clearedAttached.ConnectedAnimationKey);
        Assert.Null(clearedAttached.Attached);
    }
}
