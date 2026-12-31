using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Tests for the bucketed <see cref="LayoutModifiers"/> sub-record introduced
/// by spec 034 §A. Mirrors <see cref="VisualModifiersTests"/>.
/// </summary>
public class LayoutModifiersTests
{
    [Fact]
    public void Merge_With_Empty_Other_Returns_This_Equivalent()
    {
        var a = new LayoutModifiers { Padding = new Thickness(2) };
        var merged = a.Merge(new LayoutModifiers());
        Assert.Equal(a, merged);
    }

    [Fact]
    public void Merge_Partial_Other_Takes_Other_Where_Set()
    {
        var a = new LayoutModifiers { Padding = new Thickness(2), Width = 10 };
        var b = new LayoutModifiers { Padding = new Thickness(8) };
        var merged = a.Merge(b);
        Assert.Equal(new Thickness(8), merged.Padding);
        Assert.Equal(10, merged.Width);
    }

    [Fact]
    public void Merge_Full_Other_Returns_Other_Equivalent()
    {
        var a = new LayoutModifiers { Padding = new Thickness(2) };
        var b = new LayoutModifiers
        {
            Margin = new Thickness(1),
            Padding = new Thickness(3),
            Width = 5,
            Height = 6,
            MinWidth = 1,
            MinHeight = 2,
            MaxWidth = 100,
            MaxHeight = 200,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = true,
            MarginInlineStart = 1,
            MarginInlineEnd = 2,
            PaddingInlineStart = 3,
            PaddingInlineEnd = 4,
            BorderInlineStart = new Thickness(0.5),
            RequestedTheme = ElementTheme.Dark,
        };
        var merged = a.Merge(b);
        Assert.Equal(b, merged);
    }

    [Fact]
    public void Equal_Records_Have_Equal_HashCode()
    {
        var a = new LayoutModifiers { Padding = new Thickness(2), Width = 10 };
        var b = new LayoutModifiers { Padding = new Thickness(2), Width = 10 };
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Different_Records_Are_Not_Equal()
    {
        var a = new LayoutModifiers { Padding = new Thickness(2) };
        var b = new LayoutModifiers { Padding = new Thickness(3) };
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Merge_With_Both_Empty_Is_Empty()
    {
        var merged = new LayoutModifiers().Merge(new LayoutModifiers());
        Assert.Equal(new LayoutModifiers(), merged);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Fluent_Updates_Match_Merge_Without_Changing_Previous_Snapshots(int seedKind)
    {
        var populated = new TaggedLayout("layout")
        {
            Margin = new Thickness(1), Padding = new Thickness(2),
            Width = 10, Height = 20, MinWidth = 3, MinHeight = 4,
            MaxWidth = 100, MaxHeight = 200,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalContentAlignment = HorizontalAlignment.Right,
            VerticalContentAlignment = VerticalAlignment.Bottom,
            IsVisible = true, RequestedTheme = ElementTheme.Dark,
            MarginInlineStart = 5, MarginInlineEnd = 6,
            PaddingInlineStart = 7, PaddingInlineEnd = 8,
            BorderInlineStart = new Thickness(9),
        };
        ElementModifiers? mods = seedKind == 0 ? null : new TaggedModifiers("parent")
        {
            Layout = seedKind switch { 1 => null, 2 => new LayoutModifiers(), _ => populated },
            Visual = new VisualModifiers { Opacity = 0.7 },
            FontSize = 17,
            OnTapped = static (_, _) => { },
        };
        var source = new TestElement("leaf") { Key = "key", Modifiers = mods };
        var snapshot = source with
        {
            Modifiers = mods is null ? null : mods with
            {
                Layout = mods.Layout is { } layout ? layout with { } : null,
            },
        };

        var updates = new (Func<TestElement, TestElement> Apply, LayoutModifiers Delta)[]
        {
            (el => el.Margin(0), new() { Margin = new Thickness(0) }),
            (el => el.Margin(11, 12), new() { Margin = new Thickness(11, 12, 11, 12) }),
            (el => el.Margin(top: 13), new() { Margin = new Thickness(0, 13, 0, 0) }),
            (el => el.Margin(new Thickness(11, 12, 13, 14)), new() { Margin = new Thickness(11, 12, 13, 14) }),
            (el => el.Padding(0), new() { Padding = new Thickness(0) }),
            (el => el.Padding(11, 12), new() { Padding = new Thickness(11, 12, 11, 12) }),
            (el => el.Padding(bottom: 13), new() { Padding = new Thickness(0, 0, 0, 13) }),
            (el => el.Padding(new Thickness(11, 12, 13, 14)), new() { Padding = new Thickness(11, 12, 13, 14) }),
            (el => el.MarginInlineStart(0), new() { MarginInlineStart = 0 }),
            (el => el.MarginInlineEnd(0), new() { MarginInlineEnd = 0 }),
            (el => el.PaddingInlineStart(0), new() { PaddingInlineStart = 0 }),
            (el => el.PaddingInlineEnd(0), new() { PaddingInlineEnd = 0 }),
            (el => el.BorderInlineStart(new Thickness(0)), new() { BorderInlineStart = new Thickness(0) }),
            (el => el.Width(double.NaN), new() { Width = double.NaN }),
            (el => el.Height(0), new() { Height = 0 }),
            (el => el.Size(31, 32), new() { Width = 31, Height = 32 }),
            (el => el.MinWidth(0), new() { MinWidth = 0 }),
            (el => el.MinHeight(0), new() { MinHeight = 0 }),
            (el => el.MaxWidth(double.PositiveInfinity), new() { MaxWidth = double.PositiveInfinity }),
            (el => el.MaxHeight(double.PositiveInfinity), new() { MaxHeight = double.PositiveInfinity }),
            (el => el.HAlign(HorizontalAlignment.Stretch), new() { HorizontalAlignment = HorizontalAlignment.Stretch }),
            (el => el.VAlign(VerticalAlignment.Stretch), new() { VerticalAlignment = VerticalAlignment.Stretch }),
            (el => el.HorizontalAlignment(HorizontalAlignment.Center), new() { HorizontalAlignment = HorizontalAlignment.Center }),
            (el => el.VerticalAlignment(VerticalAlignment.Center), new() { VerticalAlignment = VerticalAlignment.Center }),
            (el => el.HorizontalContentAlignment(HorizontalAlignment.Stretch), new() { HorizontalContentAlignment = HorizontalAlignment.Stretch }),
            (el => el.VerticalContentAlignment(VerticalAlignment.Stretch), new() { VerticalContentAlignment = VerticalAlignment.Stretch }),
            (el => el.Center(), new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }),
            (el => el.RequestedTheme(ElementTheme.Default), new() { RequestedTheme = ElementTheme.Default }),
            (el => el.IsVisible(false), new() { IsVisible = false }),
        };

        foreach (var (apply, delta) in updates)
        {
            var expectedMods = mods?.Merge(new ElementModifiers { Layout = delta })
                ?? new ElementModifiers { Layout = delta };
            var result = apply(source);
            Assert.Equal(source with { Modifiers = expectedMods }, result);
            Assert.Equal(snapshot, source);
            Assert.NotSame(source, result);
            Assert.Same(mods?.Visual, result.Modifiers!.Visual);
            if (seedKind == 3)
            {
                Assert.IsType<TaggedModifiers>(result.Modifiers);
                Assert.IsType<TaggedLayout>(result.Modifiers.Layout);
            }
        }
    }

    [Fact]
    public void Fluent_Chain_Preserves_Factory_Type_And_Explicitly_Unset_Fields()
    {
        var original = TextBlock("cell").Padding(8).Size(120, 32).Center();
        var unset = original with
        {
            Modifiers = original.Modifiers! with { Width = null, HorizontalAlignment = null },
        };
        TextBlockElement result = unset.Height(0).Padding(0).VAlign(VerticalAlignment.Bottom);
        Assert.Null(result.Modifiers!.Width);
        Assert.Null(result.Modifiers.HorizontalAlignment);
        Assert.Equal(0, result.Modifiers.Height);
        Assert.Equal(new Thickness(0), result.Modifiers.Padding);
        Assert.Equal(VerticalAlignment.Bottom, result.Modifiers.VerticalAlignment);
        Assert.Equal(120, original.Modifiers!.Width);
        Assert.Equal(32, original.Modifiers.Height);
        Assert.Equal(new Thickness(8), original.Modifiers.Padding);
        Assert.Equal(HorizontalAlignment.Center, original.Modifiers.HorizontalAlignment);
        Assert.Equal(VerticalAlignment.Center, unset.Modifiers!.VerticalAlignment);
        Assert.Equal(41, result.Width(40).Width(41).Modifiers!.Width);
        Assert.Null(TextBlock("fresh").Height(32).Modifiers!.Width);
    }

    [Fact]
    public void Direct_Cell_Does_Not_Pay_For_Unused_Modifier_Groups()
    {
        var bytes = Measure(() => new TestElement("cell")
        {
            Modifiers = new ElementModifiers
            {
                Layout = new LayoutModifiers { Padding = new Thickness(2, 1, 2, 1) },
                Visual = new VisualModifiers { Opacity = 0.5 },
            },
        });

        // Include the leaf as well as all three records.
        Assert.InRange(bytes, 1, 480);
    }

    [Fact]
    public void Empty_Modifier_Records_Stay_At_Their_Measured_Sizes()
    {
        Check(static () => new ElementModifiers(), 168);
        Check(static () => new LayoutModifiers(), 160);
        Check(static () => new VisualModifiers(), 72);

        static void Check<T>(Func<T> build, int expected) where T : class
        {
            var bytes = Measure(build);
            Assert.True(Math.Abs(bytes - expected) < 0.5,
                $"{typeof(T).Name} allocates {bytes:F2} B/instance, expected {expected}. " +
                "If the size change is intentional, update the measured number here and in " +
                "docs/_pipeline/templates/modifier-system.md.dt and regenerate the guide.");
        }
    }

    [Fact]
    public void Packed_Values_Distinguish_Unset_From_Default_And_Clear_The_Previous_Payload()
    {
        var empty = new LayoutModifiers();
        var sized = empty with
        {
            Width = double.NaN, Height = 0, MinWidth = 1, MaxWidth = double.PositiveInfinity,
            Padding = default(Thickness), RequestedTheme = ElementTheme.Default,
        };
        Assert.NotEqual(empty, empty with { Height = 0 });
        Assert.NotEqual(empty, empty with { Padding = default(Thickness) });
        Assert.NotEqual(empty, empty with { RequestedTheme = ElementTheme.Default });
        Assert.Equal(sized, sized.Merge(empty));
        Assert.True(double.IsNaN(sized.Width!.Value));
        var partial = sized with { Width = null, Padding = null };
        Assert.Null(partial.Width);
        Assert.Null(partial.Padding);
        Assert.Equal(0, partial.Height);
        Assert.Equal(ElementTheme.Default, partial.RequestedTheme);
        Assert.Equal(sized, partial with { Width = double.NaN, Padding = default(Thickness) });
        var cleared = sized with
        {
            Width = null, Height = null, MinWidth = null, MaxWidth = null, Padding = null, RequestedTheme = null,
        };
        Assert.Equal(empty, cleared);
        Assert.Equal(empty.GetHashCode(), cleared.GetHashCode());
        Assert.Equal(Measure(() => new LayoutModifiers()), Measure(() => new LayoutModifiers
        {
            MinWidth = 1, MinHeight = 2, MaxWidth = 3, MaxHeight = 4,
        }));
    }

    [Fact]
    public void TextBlock_Clone_RoundTrips_Explicit_Defaults_Without_Allocating_Options()
    {
        var plain = new TextBlockElement("label");
        var styled = plain with
        {
            FontSize = 16, LineHeight = 20, TextTrimming = TextTrimming.WordEllipsis,
            HorizontalAlignment = HorizontalAlignment.Right, FontStyle = global::Windows.UI.Text.FontStyle.Italic,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        };
        Assert.NotEqual(plain, plain with { FontSize = 0 });
        Assert.NotEqual(plain, plain with { TextTrimming = default(TextTrimming) });
        var defaults = styled with { FontSize = 0, TextTrimming = default(TextTrimming) };
        var copy = defaults with { Content = "copy" };
        Assert.Equal(0d, copy.FontSize);
        Assert.Equal(default(TextTrimming), copy.TextTrimming);
        var cleared = styled with
        {
            FontSize = null, LineHeight = null, TextTrimming = null, HorizontalAlignment = null,
            FontStyle = null, TextWrapping = null, TextAlignment = null,
        };
        Assert.Equal(plain, cleared);
        Assert.Null(cleared.FontSize);
        Assert.Null(cleared.TextTrimming);
        Assert.Equal(plain.GetHashCode(), cleared.GetHashCode());
        Assert.Equal(TextTrimming.WordEllipsis, styled.TextTrimming);
        Assert.Equal(20, styled.LineHeight);
        var bytes = Measure(() => plain with { Content = "next" });
        Assert.InRange(bytes, 1, 128);
        Assert.Equal(bytes, Measure(() => plain with { MaxLines = 3, TextTrimming = TextTrimming.WordEllipsis }));
    }

    [Fact]
    public void Clearing_Unset_Cold_Slots_Allocates_Only_The_Record_Copy()
    {
        var source = new LayoutModifiers();
        var copyBytes = Measure(() => source with { });
        Assert.True(copyBytes > 0);
        Assert.Equal(copyBytes, Measure(() => source with { MarginInlineStart = null, PaddingInlineEnd = null }));
        Assert.Equal(1, (source with { MarginInlineStart = 1 }).MarginInlineStart);
    }

    [Fact]
    public void Cold_Fields_Survive_Merge_And_Clear_Back_To_Empty_Record_Equality()
    {
        var empty = new ElementModifiers { Layout = new LayoutModifiers(), Visual = new VisualModifiers() };
        var first = empty with
        {
            OnTapped = static (_, _) => { },
            OnMountAction = static _ => { },
            ToolTip = "hint",
            IsDragRegion = false,
            MarginInlineStart = 0,
            Rotation = 0,
            BorderThickness = new Thickness(4),
        };
        var second = empty with
        {
            OnLostFocus = static (_, _) => { },
            OnUpdateAction = static _ => { },
            ToolTipPlacement = Microsoft.UI.Xaml.Controls.Primitives.PlacementMode.Top,
            ElementSoundMode = ElementSoundMode.Off,
            PaddingInlineEnd = 12,
            Scale = new(2),
            CornerRadius = new CornerRadius(3),
        };
        var merged = first.Merge(second);
        Assert.Equal(first with
        {
            OnLostFocus = second.OnLostFocus,
            OnUpdateAction = second.OnUpdateAction,
            ToolTipPlacement = second.ToolTipPlacement,
            ElementSoundMode = second.ElementSoundMode,
            PaddingInlineEnd = 12,
            Scale = new(2),
            CornerRadius = new CornerRadius(3),
        }, merged);
        Assert.Null(first.Scale);
        Assert.Null(second.OnTapped);

        var cleared = merged with
        {
            OnTapped = null, OnLostFocus = null,
            OnMountAction = null, OnUpdateAction = null,
            ToolTip = null, ToolTipPlacement = null, IsDragRegion = null, ElementSoundMode = null,
            MarginInlineStart = null, PaddingInlineEnd = null,
            Rotation = null, Scale = null, BorderThickness = null, CornerRadius = null,
        };
        Assert.Equal(empty, cleared);
        Assert.Equal(empty.GetHashCode(), cleared.GetHashCode());
        Assert.Same(first.OnTapped, merged.OnTapped);
    }

    [Fact]
    public void Repeated_Spacing_Reuses_Only_The_Layout_And_Preserves_Other_Modifiers()
    {
        var source = new TestElement("cell") { Modifiers = new TaggedModifiers("custom") { FontSize = 13 } };
        var first = source.Padding(2, 1);
        var margin = source.Margin(2, 1);
        var bare = new TestElement("second");
        var next = bare.Padding(2, 1, 2, 1);
        Assert.Same(first.Modifiers!.Layout, next.Modifiers!.Layout);
        Assert.Same(margin.Modifiers!.Layout, bare.Margin(new Thickness(2, 1, 2, 1)).Modifiers!.Layout);
        Assert.Null(margin.Modifiers.Padding);
        Assert.Null(next.Modifiers.Margin);
        Assert.Null(next.Modifiers.FontSize);
        Assert.Equal(13, Assert.IsType<TaggedModifiers>(first.Modifiers).FontSize);
        Assert.Equal(new Thickness(2, 1, 2, 1), first.Margin(9).Modifiers!.Padding);
        Assert.Null(first.Modifiers.Margin);
        Assert.True(Measure(() => source.Padding(2, 1)) < Measure(() => source with
        {
            Modifiers = source.Modifiers with { Layout = new LayoutModifiers { Padding = new Thickness(2, 1, 2, 1) } },
        }));
    }

    [Fact]
    public void Spacing_Caches_Are_Isolated_Per_Thread()
    {
        var source = new TestElement("cell");
        var margin = source.Margin(3).Modifiers!.Layout;
        var padding = source.Padding(4).Modifiers!.Layout;
        LayoutModifiers? workerMargin = null, workerPadding = null;
        Exception? error = null;
        var worker = new Thread(() => error = Record.Exception(() =>
        {
            workerMargin = source.Margin(3).Modifiers!.Layout;
            workerPadding = source.Padding(4).Modifiers!.Layout;
            _ = source.Margin(5);
            _ = source.Padding(6);
        }));
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(10)));
        Assert.Null(error);
        Assert.NotSame(margin, workerMargin);
        Assert.NotSame(padding, workerPadding);
        Assert.Same(margin, source.Margin(3).Modifiers!.Layout);
        Assert.Same(padding, source.Padding(4).Modifiers!.Layout);
    }

    [Fact]
    public void Spacing_Cache_Preserves_The_Exact_Requested_Values()
    {
        var source = new TestElement("cell");
        var prior = source.Margin(0);
        var negative = source.Margin(bottom: -0.0);
        Assert.True(double.IsNegative(negative.Modifiers!.Margin!.Value.Bottom));
        Assert.False(double.IsNegative(prior.Modifiers!.Margin!.Value.Bottom));
        Assert.Equal(new Thickness(1, 2, 3, 4), source.Padding(1, 2, 3, 4).Modifiers!.Padding);
        Assert.Equal(new Thickness(1, 2, 5, 4), source.Padding(1, 2, 5, 4).Modifiers!.Padding);
        Assert.Equal(new Thickness(6, 2, 5, 4), source.Padding(6, 2, 5, 4).Modifiers!.Padding);

        const long firstNaN = 0x7ff8_0000_0000_0001;
        const long secondNaN = 0x7ff8_0000_0000_0002;
        var first = source.Padding(6, BitConverter.Int64BitsToDouble(firstNaN), 5, 4);
        var second = source.Padding(6, BitConverter.Int64BitsToDouble(secondNaN), 5, 4);
        Assert.Equal(firstNaN, BitConverter.DoubleToInt64Bits(first.Modifiers!.Padding!.Value.Top));
        Assert.Equal(secondNaN, BitConverter.DoubleToInt64Bits(second.Modifiers!.Padding!.Value.Top));
    }

    [Fact]
    public void Fluent_Layout_Updates_Allocate_Only_The_Returned_Records()
    {
        var source = new TestElement("cell")
        {
            Modifiers = new ElementModifiers { Layout = new LayoutModifiers { Padding = new Thickness(8) } },
        };
        var directBytes = Measure(() => source with
        {
            Modifiers = source.Modifiers with { Layout = source.Modifiers.Layout with { Width = 120 } },
        });
        Assert.True(directBytes > 0);
        Assert.Equal(directBytes, Measure(() => source.Width(120)));
        Assert.Equal(directBytes, Measure(() => source.Size(120, 32)));
        Assert.Equal(directBytes, Measure(() => source.Center()));

        var fresh = new TestElement("cell");
        var firstWriteBytes = Measure(() => fresh with
        {
            Modifiers = new ElementModifiers { Layout = new LayoutModifiers { Width = 120 } },
        });
        Assert.Equal(firstWriteBytes, Measure(() => fresh.Width(120)));
    }

    // While other threads allocate, as they do in the parallel suite, a single pass sometimes
    // reads high. Issue #1704 reproduced this with background allocating threads, and no
    // pass ever read low. So take the minimum of a few passes. An extra allocation in the
    // code under test shows in every pass and still fails the check.
    private static double Measure<T>(Func<T> build) where T : class
    {
        var sink = new T[256];
        for (var i = 0; i < sink.Length; i++)
            sink[i] = build();
        var min = long.MaxValue;
        for (var pass = 0; pass < 5; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < sink.Length; i++)
                sink[i] = build();
            min = Math.Min(min, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        GC.KeepAlive(sink);
        return min / (double)sink.Length;
    }

    private sealed record TestElement(string Label) : Element;
    private sealed record TaggedLayout(string Tag) : LayoutModifiers;
    private sealed record TaggedModifiers(string Tag) : ElementModifiers;
}
