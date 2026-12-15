using System.Numerics;
using Microsoft.UI.Reactor.Core;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

public class RemainingModifierOwnerTests
{
    private static readonly Func<ElementModifiers, bool> HasScale = static m => m.Scale.HasValue;
    private delegate (Element Source, ElementModifiers Modifiers)? Lookup(Func<ElementModifiers, bool> declares);
    private sealed record Leaf(int Id) : Element;

    [Fact]
    public void Decorator_Declaration_Wins_Before_Its_Target()
    {
        var inner = new Leaf(1) { Modifiers = Mods(2) };
        var outer = new FlyoutElement(inner, new Leaf(2)) { Modifiers = Mods(3) };
        var found = Bind(outer)(HasScale)!.Value;
        Assert.Same(outer, found.Source);
        Assert.Same(outer.Modifiers, found.Modifiers);
        Assert.Same(inner, Bind(outer with { Modifiers = null })(HasScale)!.Value.Source);
    }

    [Fact]
    public void Wrapper_Depth_Remains_Bounded()
    {
        var leaf = new Leaf(1) { Modifiers = Mods(2) };
        Element Nest(int depth)
        {
            Element root = leaf;
            for (int i = 0; i < depth; i++) root = new FlyoutElement(root, new Leaf(2));
            return root;
        }
        // Positive control: a shallow chain reaches the leaf's declaration.
        Assert.Same(leaf, Bind(Nest(10))(HasScale)!.Value.Source);
        Assert.Null(Bind(Nest(100))(HasScale));
    }

    private static ElementModifiers Mods(float? scale) => new()
    {
        Width = 120,
        Opacity = 0.4,
        Scale = scale.HasValue ? new Vector3(scale.Value) : null,
    };

    private static Reconciler Prepare(Element root) => new() { ModifierUpdate = (null, root, root.Modifiers, false) };

    private static Lookup Bind(Element root) => Prepare(root).FindRemainingModifierOwner;

    [Fact]
    public void Merged_Bag_Does_Not_Require_Cloning_The_Element()
    {
        var root = new Leaf(1) { Modifiers = new() { Rotation = 30 } };
        var merged = root.Modifiers.Merge(Mods(2));
        using var reconciler = new Reconciler { ModifierUpdate = (null, root, merged, false) };
        var owner = reconciler.FindRemainingModifierOwner(HasScale)!.Value;
        Assert.Same(root, owner.Source);
        Assert.Same(merged, owner.Modifiers);
        Assert.Same(root, reconciler.ModifierUpdate.Root);
        Assert.False(root.Modifiers.Scale.HasValue);
    }
}
