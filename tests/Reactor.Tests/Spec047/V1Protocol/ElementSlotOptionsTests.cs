using System;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;
using WinUI = Microsoft.UI.Xaml.Controls;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Spec047.V1Protocol;

/// <summary>
/// Issue #1801 — <see cref="ControlDescriptor{TElement,TControl}.ElementSlot"/> validates its
/// options when the descriptor is built, and only controls Reactor creates and resets itself take
/// the built-in WinUI shortcuts (no snapshot at mount, no tag at mount).
/// </summary>
public class ElementSlotOptionsTests
{
    private sealed record SlotEl(Element? Child, string? Text) : Element;

    private static ElementSlotOptions<SlotEl, WinUI.Button> Valid() => new()
    {
        GetChild = static e => e.Child,
        GetText = static e => e.Text,
        GetProperty = static () => WinUI.ContentControl.ContentProperty,
        Read = static c => c.Content,
        Write = static (c, v) => c.Content = v,
    };

    [Fact]
    public void Null_Options_Throw()
        => Assert.Throws<ArgumentNullException>(() => new ControlDescriptor<SlotEl, WinUI.Button>().ElementSlot(null!));

    [Fact]
    public void Missing_GetChild_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => new ControlDescriptor<SlotEl, WinUI.Button>().ElementSlot(
            new() { Read = static c => c.Content, Write = static (c, v) => c.Content = v }));
        Assert.Contains("GetChild", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_Write_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => new ControlDescriptor<SlotEl, WinUI.Button>().ElementSlot(
            new() { GetChild = static e => e.Child, Read = static c => c.Content }));
        Assert.Contains("Write", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_Both_GetProperty_And_Read_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => new ControlDescriptor<SlotEl, WinUI.Button>().ElementSlot(
            new() { GetChild = static e => e.Child, Write = static (c, v) => c.Content = v }));
        Assert.Contains("GetProperty", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Reactor_Created_WinUI_Control_Is_Tagged_Only_On_Demand()
    {
        var entry = Assert.Single(new ControlDescriptor<SlotEl, WinUI.Button>().ElementSlot(Valid()).Properties);
        Assert.True(entry.HasUnmount);
        Assert.False(entry.ForcesTagAtMount);
        Assert.True(entry.ObservesSetters);
    }

    [Fact]
    public void Custom_Factory_Opts_Out_Of_The_Built_In_Shortcuts()
    {
        // A factory may leave a local value on the control that the slot must give back on release.
        var entry = Assert.Single(new ControlDescriptor<SlotEl, WinUI.Button> { Factory = static () => new WinUI.Button() }
            .ElementSlot(Valid()).Properties);
        Assert.True(entry.ForcesTagAtMount);
        Assert.False(entry.ObservesSetters);
    }

    [Fact]
    public void Custom_PoolPolicy_Opts_Out_Of_The_Built_In_Shortcuts()
    {
        // A pool reset runs last on return, so it may leave a local value behind too.
        var entry = Assert.Single(new ControlDescriptor<SlotEl, WinUI.Button> { PoolPolicy = new PoolPolicy<WinUI.Button>() }
            .ElementSlot(Valid()).Properties);
        Assert.True(entry.ForcesTagAtMount);
        Assert.False(entry.ObservesSetters);
    }

    [Fact]
    public void Slot_Without_GetProperty_Opts_Out_Of_The_Built_In_Shortcuts()
    {
        // Without the property the slot can't tell it is Content, which the generic unmount walk
        // tears down, so a setter's UI there would be pooled unless unmount reaches the slot.
        var entry = Assert.Single(new ControlDescriptor<SlotEl, WinUI.Button>().ElementSlot(new()
        {
            GetChild = static e => e.Child,
            Read = static c => c.Content,
            Write = static (c, v) => c.Content = v,
        }).Properties);
        Assert.True(entry.ForcesTagAtMount);
        Assert.False(entry.ObservesSetters);
    }
}
