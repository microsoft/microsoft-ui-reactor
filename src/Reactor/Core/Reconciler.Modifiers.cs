using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Controls.Validation;
using Microsoft.UI.Reactor.Core.Diagnostics;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using WinUI = Microsoft.UI.Xaml.Controls;
using WinPrim = Microsoft.UI.Xaml.Controls.Primitives;
using WinShapes = Microsoft.UI.Xaml.Shapes;
using ReactorSourceMap = Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap;

namespace Microsoft.UI.Reactor.Core;

// Reconciler partial: ApplyModifiers and modifier target tracking.
public sealed partial class Reconciler
{
    internal void ApplyModifiers(FrameworkElement fe, ElementModifiers m, Action requestRerender, bool ownsControl = false)
        => ApplyModifiers(fe, null, m, requestRerender, ownsControl: ownsControl);

    private static void ApplyDragAttached(FrameworkElement fe, DragAttached? attached)
        => DragAttachedProperties.SetIsDragEnabled(fe, attached?.IsEnabled);

    private Element? GetModifierAnimationSource(FrameworkElement control)
    {
        if (_reconcilingElement?.AnimationConfig is not null) return _reconcilingElement;
        if (ReferenceEquals(UpdatingFlyout.Target, control)) return UpdatingFlyout.Decorator;
        return _reconcilingElement is { } element && IsFlyoutDecorator(element) ? element : null;
    }

    internal ModifierMountScope CaptureModifierMounts(Element parent) => new(this, parent);

    // A V1 decorator can mount several children but only the control it returns
    // can share its modifiers. Keep candidates on the reconciler until that return.
    internal readonly ref struct ModifierMountScope
    {
        private readonly Reconciler _owner;
        private readonly Element? _previousParent;
        private readonly int _start;

        internal ModifierMountScope(Reconciler owner, Element parent)
        {
            _owner = owner;
            _previousParent = owner._modifierMountParent;
            _start = owner._modifierMounts?.Count ?? 0;
            owner._modifierMountParent = parent;
        }

        internal void RecordReturnedChild(UIElement control)
        {
            if (_owner._modifierMounts is not { } mounts) return;
            for (int i = mounts.Count - 1; i >= _start; i--)
            {
                if (!ReferenceEquals(mounts[i].Control, control)) continue;
                _owner.RecordModifierTarget(control, _owner._modifierMountParent!, mounts[i].Target);
                break;
            }
        }

        public void Dispose()
        {
            if (_owner._modifierMounts is { } mounts && mounts.Count > _start)
                mounts.RemoveRange(_start, mounts.Count - _start);
            _owner._modifierMountParent = _previousParent;
        }
    }

    private Element? RecordModifierTarget(UIElement control, Element parent, Element target)
    {
        var state = _hasModifierTargets ? control.GetValue(ReactorAttached.StateProperty) as ReactorState : null;
        var targets = state?.ModifierTargets;
        if (targets is not null)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                if (!ReferenceEquals(targets[i].Parent, parent)) continue;
                var previous = targets[i].Target;
                targets[i] = (parent, target);
                return previous;
            }
        }
        // Keep the shared edge if a modifier on the parent can be handed to keyframes.
        // Its otherwise plain target may introduce a keyframe trigger on a later update.
        if (!HasRestorableModifier(target, targets)
            && (parent.KeyframeAnimations is null || !HasRestorableModifier(parent, null))) return null;
        targets ??= (state ?? GetOrCreateReactorState(control)).ModifierTargets ??= [];
        targets.Add((parent, target));
        _hasModifierTargets = true;
        return null;
    }

    private static bool HasRestorableModifier(Element target, List<(Element Parent, Element Target)>? targets)
    {
        // DeclaresRestorableModifier is generated from the schema's RestorableOwner slots
        // (Reconciler.Pooling.Generated.cs, spec 067 §6.2).
        if (DeclaresRestorableModifier(target.Modifiers)) return true;
        if (targets is not null)
            foreach (var entry in targets)
                if (ReferenceEquals(entry.Parent, target)) return true;
        return false;
    }

    private bool RefreshModifierTarget(UIElement control, Element oldElement, Element newElement)
    {
        if (!_hasModifierTargets || !(newElement is KeyedMemoElement
            || (_v1Handlers.TryGet(newElement.GetType(), out var entry) && entry is IV1SourceTargetResolver))) return false;
        if (control.GetValue(ReactorAttached.StateProperty) is not ReactorState { ModifierTargets: { } targets }) return false;
        // A Memo resource refresh passes a fresh element as both old and new.
        // Rebind using the previously recorded target.
        for (int i = 0; i < targets.Count; i++)
        {
            if (!ReferenceEquals(targets[i].Parent, oldElement)) continue;
            targets[i] = (newElement, targets[i].Target);
            return true;
        }
        return false;
    }

    internal (Element Source, ElementModifiers Modifiers)? FindRemainingModifierOwner(Func<ElementModifiers, bool> declares)
    {
        // During target recursion the mounted decorator still describes the old tree.
        // Resolve one property: outer decorators win over their targets.
        var root = ModifierUpdate.Root;
        for (var depth = 0; root is not null && depth <= ReactorSourceMap.MaxDecoratorDepth; depth++)
        {
            var modifiers = ReferenceEquals(root, ModifierUpdate.Root) ? ModifierUpdate.Modifiers : null;
            if (root.Modifiers is { } inner && declares(inner)) return (root, inner);
            if (modifiers is not null && declares(modifiers)) return (root, modifiers);
            // Match Mount and Update dispatch: a per-host handler can shadow a global decorator.
            var type = root.GetType();
            Element? next = null;
            if (_v1Handlers.TryGet(type, out var handler))
                next = (handler as IV1SourceTargetResolver)?.GetSourceTarget(root);
            else if (!_typeRegistry.ContainsKey(type))
                next = ReactorSourceMap.DecoratorTarget(root);
            if (next is null && ModifierUpdate.Control?.GetValue(ReactorAttached.StateProperty)
                is ReactorState { ModifierTargets: { } targets })
                foreach (var target in targets)
                    if (ReferenceEquals(target.Parent, root)) { next = target.Target; break; }
            root = next;
        }
        return null;
    }

    // Issue #1784, spec 067 §6.3: a shared target (a flyout decorator or keyed Memo over the control
    // it wraps) has several layers declaring modifiers on one control. The outer layer applies last
    // at mount, so its value wins. On update each layer applies its bags without the property fields
    // a layer above declares in either render, a layer above rewrites (and never clears) a field an
    // inner layer declares, and a layer whose wrapper dropped a field declines the shallow skip so
    // the declaration underneath is written. Only a layer, or an element that may wrap one on its control
    // (anything but a control-owning handler), publishes this state; an ordinary control's update leaves it alone.
    // The element whose layer state is published. A layer reads it only when this is its parent on the
    // control, so a parent that published nothing can't hand it an enclosing layer's state.
    private Element? _sharedLayerHost;
    private (ElementModifiers? Old, ElementModifiers? New) _sharedLayersAbove;
    // The current layer's own old and new modifiers, merged into the above set only when a layer under it reads it.
    private (ElementModifiers? Old, ElementModifiers? New) _sharedLayerOwn;
    // What the layers below declared in this update's new and old renders.
    private ElementModifiers? _sharedLayersBelow;
    private ElementModifiers? _sharedLayersBelowOld;
    // The properties a built-in descriptor under this layer wrote this update from its record (or its
    // own unmasked modifier), outside the masked modifiers, so the layer above that declares one
    // writes its own again.
    private DescriptorWrites _sharedWrittenBelow;

    [Flags]
    private enum DescriptorWrites : byte { None = 0, Background = 1, BorderBrush = 2, Foreground = 4, FontFamily = 8 }

    // Mirrors the built-in descriptors (issues #1780, #1781, spec 067 Q5): Border's Background pairs
    // its record with its modifier; Border's BorderBrush and Canvas's Background write, take over or
    // clear the record while no modifier is declared (RecordModifierBrush.Update); TextBlock's
    // FontFamily writes or clears the record while no modifier is declared; RichTextBlock writes its
    // typed Foreground. A custom handler for the same element writes nothing here.
    private static DescriptorWrites DescriptorWritesOf(IV1HandlerEntry entry, Element oldEl, Element newEl)
    {
        // A conservative superset of RecordModifierBrush.Update's writes: an extra flag only costs the
        // layer above a write it would have made before spec 067 Q5.
        static bool RecordWritten(Brush? oldRecord, Brush? oldModifier, Brush? newRecord, Brush? newModifier)
            => newModifier is null && (oldModifier is not null ? newRecord is not null : !Equals(oldRecord, newRecord));

        return (oldEl, newEl) switch
        {
            (BorderElement o, BorderElement n) when IsBuiltIn(entry, BorderElement.Descriptor) =>
                (!RecordModifierBrush.EffectiveComparer.Instance.Equals((o.Background, o.Modifiers?.Background), (n.Background, n.Modifiers?.Background))
                    ? DescriptorWrites.Background : DescriptorWrites.None)
                | (RecordWritten(o.BorderBrush, o.Modifiers?.BorderBrush, n.BorderBrush, n.Modifiers?.BorderBrush)
                    ? DescriptorWrites.BorderBrush : DescriptorWrites.None),
            (CanvasElement o, CanvasElement n) when IsBuiltIn(entry, CanvasElement.Descriptor) =>
                RecordWritten(o.Background, o.Modifiers?.Background, n.Background, n.Modifiers?.Background)
                    ? DescriptorWrites.Background : DescriptorWrites.None,
            (RichTextBlockElement o, RichTextBlockElement n) when IsBuiltIn(entry, RichTextBlockElement.Descriptor) =>
                !ReferenceEquals(o.Foreground, n.Foreground) ? DescriptorWrites.Foreground : DescriptorWrites.None,
            (TextBlockElement o, TextBlockElement n) when IsBuiltIn(entry, TextBlockElement.Descriptor) =>
                !ReferenceEquals(o.Modifiers?.FontFamily is null ? o.FontFamily : null, n.Modifiers?.FontFamily is null ? n.FontFamily : null)
                    ? DescriptorWrites.FontFamily : DescriptorWrites.None,
            _ => DescriptorWrites.None,
        };
    }

    private static bool IsBuiltIn<TElement, TControl>(IV1HandlerEntry entry, V1Protocol.Descriptor.ControlDescriptor<TElement, TControl> descriptor)
        where TElement : Element where TControl : FrameworkElement, new()
        => entry is V1Protocol.V1HandlerAdapter<TElement, TControl> adapter && adapter.IsBackedByDescriptor(descriptor);

    // A layer above on this shared target dropped a property this element's record declares, with no
    // modifier of its own here (whose arm takes it over, issue #1784). The descriptor writes a record
    // only when it changes, so write it here, or make it what a showing state restores, and tell the
    // layer above, which then leaves the property alone instead of clearing it.
    private static DescriptorWrites RestoreRecordsDroppedAbove(IV1HandlerEntry entry, UIElement control, Element el,
        ElementModifiers aboveOld, ElementModifiers? aboveNew, bool foregroundStatesEnding)
    {
        static bool Dropped(object? before, object? after) => before is not null && after is null;

        var restored = DescriptorWrites.None;
        switch (el)
        {
            case BorderElement b when control is WinUI.Border border && IsBuiltIn(entry, BorderElement.Descriptor):
                if (Dropped(aboveOld.Background, aboveNew?.Background) && b.Modifiers?.Background is null && b.Background is { } background)
                {
                    if (InteractionStateApplier.ShowsInteractionBackground(border))
                        InteractionStateApplier.UpdateInteractionBackgroundRestoreValue(border, background);
                    else border.Background = background;
                    restored |= DescriptorWrites.Background;
                }
                if (Dropped(aboveOld.BorderBrush, aboveNew?.BorderBrush) && b.Modifiers?.BorderBrush is null && b.BorderBrush is { } borderBrush)
                {
                    if (InteractionStateApplier.ShowsInteractionBorderBrush(border))
                        InteractionStateApplier.UpdateInteractionBorderBrushRestoreValue(border, borderBrush);
                    else border.BorderBrush = borderBrush;
                    restored |= DescriptorWrites.BorderBrush;
                }
                break;
            case CanvasElement c when control is WinUI.Canvas canvas && IsBuiltIn(entry, CanvasElement.Descriptor):
                if (Dropped(aboveOld.Background, aboveNew?.Background) && c.Modifiers?.Background is null && c.Background is { } canvasBackground)
                {
                    if (InteractionStateApplier.ShowsInteractionBackground(canvas))
                        InteractionStateApplier.UpdateInteractionBackgroundRestoreValue(canvas, canvasBackground);
                    else canvas.Background = canvasBackground;
                    restored |= DescriptorWrites.Background;
                }
                break;
            case TextBlockElement t when control is WinUI.TextBlock text && IsBuiltIn(entry, TextBlockElement.Descriptor):
                if (Dropped(aboveOld.FontFamily, aboveNew?.FontFamily) && t.Modifiers?.FontFamily is null && t.FontFamily is { } family)
                {
                    text.FontFamily = family;
                    restored |= DescriptorWrites.FontFamily;
                }
                break;
            case RichTextBlockElement r when control is WinUI.RichTextBlock rich && IsBuiltIn(entry, RichTextBlockElement.Descriptor):
                if (Dropped(aboveOld.Foreground, aboveNew?.Foreground) && r.Modifiers?.Foreground is null && r.Foreground is { } foreground)
                {
                    // A showing state's foreground stays and the record becomes what it restores, as a
                    // dropped common foreground does under a flyout's hover. When the showing state's
                    // foreground goes away too, its release expects a normal write, so the record is
                    // written now.
                    if (!foregroundStatesEnding && InteractionStateApplier.ShowsInteractionForeground(rich))
                        InteractionStateApplier.UpdateInteractionForegroundRestoreValue(rich, foreground);
                    else
                    {
                        if (InteractionStateApplier.AnyTrackers)
                            InteractionStateApplier.UpdateInteractionForegroundRestoreValue(rich, foreground);
                        rich.Foreground = foreground;
                    }
                    restored |= DescriptorWrites.Foreground;
                }
                break;
        }
        return restored;
    }

    // A property a descriptor below wrote no longer holds this layer's old value, so this layer's arm
    // writes its declaration again (or leaves the record when it dropped its own).
    private static ElementModifiers WithoutWrittenBelow(ElementModifiers old, DescriptorWrites written, ref DescriptorWrites rewritten)
    {
        if (old.Visual is { } visual)
        {
            var updated = visual;
            if ((written & DescriptorWrites.Background) != 0 && updated.Background is not null)
            {
                updated = updated with { Background = null };
                rewritten |= DescriptorWrites.Background;
            }
            if ((written & DescriptorWrites.BorderBrush) != 0 && updated.BorderBrush is not null)
            {
                updated = updated with { BorderBrush = null };
                rewritten |= DescriptorWrites.BorderBrush;
            }
            if ((written & DescriptorWrites.Foreground) != 0 && updated.Foreground is not null)
                updated = updated with { Foreground = null };
            if (!ReferenceEquals(updated, visual)) old = old with { Visual = updated };
        }
        if ((written & DescriptorWrites.FontFamily) != 0 && old.FontFamily is not null)
            old = old with { FontFamily = null };
        return old;
    }
    // The composite families a skipped layer underneath declares (ReportSkippedSharedLayer).
    private ModifierFamilies _sharedFamiliesSkippedBelow;
    // The enclosing layer state saved by EnterSharedLayer, kept off Update's frame (its shallow-skip path is the
    // reconciler's hottest, and pays for every local the method declares).
    private SharedLayerFrame[] _sharedLayerFrames = new SharedLayerFrame[8];
    private int _sharedLayerFrameCount;

    private struct SharedLayerFrame
    {
        public Element? Host;
        public (ElementModifiers? Old, ElementModifiers? New) Above;
        public (ElementModifiers? Old, ElementModifiers? New) Own;
        public ElementModifiers? Below;
        public ElementModifiers? BelowOld;
        public DescriptorWrites WrittenBelow;
        public ModifierFamilies FamiliesSkippedBelow;
    }

    // Publishes the layer state of an element that is a layer or may wrap one, saving the enclosing state.
    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void EnterSharedLayer(Element host, (ElementModifiers? Old, ElementModifiers? New) above,
        ElementModifiers? oldModifiers, ElementModifiers? modifiers)
    {
        if (_sharedLayerFrameCount == _sharedLayerFrames.Length)
            Array.Resize(ref _sharedLayerFrames, _sharedLayerFrames.Length * 2);
        _sharedLayerFrames[_sharedLayerFrameCount++] = new SharedLayerFrame
        {
            Host = _sharedLayerHost, Above = _sharedLayersAbove, Own = _sharedLayerOwn, Below = _sharedLayersBelow,
            BelowOld = _sharedLayersBelowOld, WrittenBelow = _sharedWrittenBelow,
            FamiliesSkippedBelow = _sharedFamiliesSkippedBelow,
        };
        _sharedLayerHost = host;
        // Merged only when a layer under this one reads it (SharedLayersDeclared).
        _sharedLayersAbove = above;
        _sharedLayerOwn = (oldModifiers, modifiers);
        _sharedLayersBelow = null;
        _sharedLayersBelowOld = null;
        _sharedWrittenBelow = DescriptorWrites.None;
        _sharedFamiliesSkippedBelow = ModifierFamilies.None;
    }

    // Restores the enclosing layer state. A layer reports its declarations, and those below it, to the layer above
    // on the same control.
    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void ExitSharedLayer(bool sharedLayer, Element oldEl, Element newEl, ElementModifiers? oldModifiers,
        ElementModifiers? modifiers, DescriptorWrites descriptorWrites)
    {
        ref var saved = ref _sharedLayerFrames[--_sharedLayerFrameCount];
        var declaredBelow = _sharedLayersBelow;
        var declaredBelowOld = _sharedLayersBelowOld;
        _sharedLayerHost = saved.Host;
        _sharedLayersAbove = saved.Above;
        _sharedLayerOwn = saved.Own;
        _sharedLayersBelow = !sharedLayer ? saved.Below
            : UnionDeclared(saved.Below, UnionDeclared(declaredBelow, DeclaredWithRecordBackground(newEl, modifiers)));
        _sharedLayersBelowOld = !sharedLayer ? saved.BelowOld
            : UnionDeclared(saved.BelowOld, UnionDeclared(declaredBelowOld, DeclaredWithRecordBackground(oldEl, oldModifiers)));
        _sharedFamiliesSkippedBelow = !sharedLayer ? saved.FamiliesSkippedBelow
            : saved.FamiliesSkippedBelow | _sharedFamiliesSkippedBelow;
        // A built-in descriptor writes some brushes and the font family from its record, outside the masked modifiers.
        _sharedWrittenBelow = !sharedLayer ? saved.WrittenBelow
            : saved.WrittenBelow | _sharedWrittenBelow | descriptorWrites;
        saved = default;
    }

    // Steady-state renders declare equal bags in both renders, so the merge usually costs nothing.
    private static ElementModifiers? UnionDeclared(ElementModifiers? a, ElementModifiers? b) =>
        a is null ? b : b is null ? a : ReferenceEquals(a, b) || a.Equals(b) ? b : a.Merge(b);

    // What the current layer and every layer above it on this shared target declare.
    private (ElementModifiers? Old, ElementModifiers? New) SharedLayersDeclared() =>
        (UnionDeclared(_sharedLayersAbove.Old, _sharedLayerOwn.Old), UnionDeclared(_sharedLayersAbove.New, _sharedLayerOwn.New));

    // Whether a layer above the one being updated dropped a property it declared, which a declaration here (or
    // below) takes over. Out of line so the shallow-skip path carries none of it.
    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private bool SharedLayerAboveDroppedProperty() =>
        SharedLayersDeclared() is { Old: { } releasedFrom } above && releasedFrom.DeclaresPropertiesNotIn(above.New);

    // A Border's record Background writes the same property as a Background modifier (its descriptor writes
    // the record, else the modifier), so the layer above counts it as declared underneath and never clears it.
    private static ElementModifiers? DeclaredWithRecordBackground(Element element, ElementModifiers? modifiers) =>
        element is BorderElement { Background: { } record } && modifiers?.Background is null
            ? (modifiers ?? s_noModifiers) with { Background = record }
            : modifiers;

    /// <summary>
    /// A shared layer that took the shallow skip still reports the composite families it declares, and
    /// those of every layer it wraps on the same control (a decorator's target, or a keyed Memo's body
    /// through its recorded edge; none of them is visited either), to the layer above, whose family
    /// release depends on whether any layer underneath still declares the family. Only families: any
    /// other field a layer above dropped declines the skip, except the restorable composition fields,
    /// which the remaining-owner walk restores from the layer above.
    /// </summary>
    private void ReportSkippedSharedLayer(Element newEl, ElementModifiers? modifiers, UIElement control)
    {
        var families = modifiers?.DeclaredFamilies() ?? ModifierFamilies.None;
        var layer = SharedTargetOf(newEl, control);
        for (var depth = 0; layer is not null && depth <= ReactorSourceMap.MaxDecoratorDepth; depth++)
        {
            families |= layer.Modifiers?.DeclaredFamilies() ?? ModifierFamilies.None;
            layer = SharedTargetOf(layer, control);
        }
        _sharedFamiliesSkippedBelow |= families;
    }

    // The element a shared layer wraps on its control, resolved as FindRemainingModifierOwner does: the
    // per-host handler's resolver, a built-in decorator's target, else a recorded shared edge (a keyed Memo's body).
    private Element? SharedTargetOf(Element layer, UIElement control)
    {
        var type = layer.GetType();
        Element? next = null;
        if (_v1Handlers.TryGet(type, out var handler))
            next = (handler as IV1SourceTargetResolver)?.GetSourceTarget(layer);
        else if (!_typeRegistry.ContainsKey(type))
            next = ReactorSourceMap.DecoratorTarget(layer);
        if (next is null && _hasModifierTargets
            && control.GetValue(ReactorAttached.StateProperty) is ReactorState { ModifierTargets: { } targets })
            foreach (var target in targets)
                if (ReferenceEquals(target.Parent, layer)) { next = target.Target; break; }
        return next;
    }

    /// <summary>
    /// The old and new modifiers this layer applies on a shared target (issue #1784), the composite
    /// families it releases before applying them, and the brushes it writes again only because a
    /// descriptor below wrote over them.
    /// </summary>
    private (ElementModifiers? Old, ElementModifiers? New, ModifierFamilies Release, DescriptorWrites Rewritten) LayeredModifiers(ElementModifiers? oldModifiers,
        ElementModifiers? modifiers, (ElementModifiers? Old, ElementModifiers? New) layersAbove)
    {
        var above = UnionDeclared(layersAbove.Old, layersAbove.New);
        var belowNew = _sharedLayersBelow;
        var belowOld = _sharedLayersBelowOld;
        if (above is null && belowNew is null && belowOld is null && _sharedWrittenBelow == DescriptorWrites.None
            && _sharedFamiliesSkippedBelow == ModifierFamilies.None)
            return (oldModifiers, modifiers, ModifierFamilies.None, DescriptorWrites.None);

        var release = ModifierFamilies.None;
        var rewritten = DescriptorWrites.None;
        // The families this layer declares before any masking: a wrapper can mask the only field this
        // layer has in a family it still has to rebuild.
        var ownFamilies = modifiers?.DeclaredFamilies() ?? ModifierFamilies.None;
        // Families a layer underneath still declares, including one that skipped, keep their value: no release.
        var keptBelow = (belowNew?.DeclaredFamilies() ?? ModifierFamilies.None) | _sharedFamiliesSkippedBelow;
        // A field a layer above declares in either render is that layer's to write or clear. When this
        // layer's bags and the layers above are unchanged, one mask serves both renders (no family a layer
        // above dropped needs rebuilding). Masking still matters then: an arm can write an unchanged value
        // (a NaN size compares unequal to itself), and a masked field must not be written at all.
        bool steady = above is not null && ReferenceEquals(above, layersAbove.New)
            && oldModifiers is not null && modifiers is not null && oldModifiers.Equals(modifiers);
        if (steady)
            oldModifiers = modifiers = modifiers!.WithoutPropertiesOf(above!);
        else if (above is not null)
        {
            if (oldModifiers is not null) oldModifiers = oldModifiers.WithoutPropertiesOf(above);
            if (layersAbove.New is { } aboveNew && modifiers is not null) modifiers = modifiers.WithoutPropertiesOf(aboveNew);
            // A composite family's inline edge overlays whatever base is on the control (issue #965), so
            // a wrapper that drops part of a family this layer declares leaves its value under or over
            // this layer's. This layer writes its whole declaration again, after releasing the family
            // as dropping its modifier would when it declares only inline edges and is the deepest.
            if (modifiers is not null && layersAbove.Old is { } aboveOld
                && (aboveOld.FamiliesNotCoveredBy(layersAbove.New) & ownFamilies) is var rebuild
                && rebuild != ModifierFamilies.None)
            {
                if (oldModifiers is not null) oldModifiers = oldModifiers.WithoutFamilies(rebuild);
                release = rebuild & ~modifiers.PhysicalFamilies() & ~keptBelow;
            }
        }
        // A field an inner layer declares is kept when this layer dropped it. A field this layer still
        // declares was masked underneath, so no inner arm wrote it and this layer leaves it (and any
        // interaction override on it) alone, except a property a built-in descriptor below wrote from its record. A
        // composite family counts as a whole, since an inner write of any field rewrites the native
        // property, and so does a family an inner layer dropped this update while this layer still
        // declares it.
        if (oldModifiers is not null)
        {
            var belowFamilies = belowNew?.DeclaredFamilies() ?? ModifierFamilies.None;
            var families = belowFamilies;
            // Only a field this layer stopped writing is handed back, so a layer that dropped nothing skips it.
            if (belowNew is not null && (modifiers is null || !oldModifiers.Equals(modifiers)))
                oldModifiers = oldModifiers.WithoutPropertiesOf(modifiers is null ? belowNew : belowNew.WithoutPropertiesOf(modifiers));
            if (_sharedWrittenBelow != DescriptorWrites.None)
                oldModifiers = WithoutWrittenBelow(oldModifiers, _sharedWrittenBelow, ref rewritten);
            if (belowOld is not null && modifiers is not null)
            {
                var dropped = belowOld.DeclaredFamilies() & modifiers.DeclaredFamilies();
                families |= dropped;
                // No layer below declares the family any more, and the inner removal may have been masked,
                // so nothing cleared this layer's departed fields: release the family before rewriting it.
                release |= dropped & ~keptBelow & ~modifiers.PhysicalFamilies();
            }
            oldModifiers = oldModifiers.WithoutFamilies(families);
        }
        return (oldModifiers, modifiers, release, rewritten);
    }

    private static readonly ElementModifiers s_noModifiers = new();
    private static readonly ElementModifiers s_paddingDeclared = new() { Padding = default(Thickness) };
    private static readonly ElementModifiers s_borderThicknessDeclared = new() { BorderThickness = default(Thickness) };

    // Releases each family through the arm's own removal path, as dropping its modifier would.
    private static void ReleaseModifierFamilies(FrameworkElement fe, ModifierFamilies families)
    {
        if ((families & ModifierFamilies.Margin) != 0) fe.ClearValue(FrameworkElement.MarginProperty);
        if ((families & ModifierFamilies.Padding) != 0)
            ApplyResolvedPaddingModifier(fe, s_paddingDeclared, s_noModifiers, null, false);
        if ((families & ModifierFamilies.Border) != 0)
            ApplyResolvedBorderThicknessModifier(fe, s_borderThicknessDeclared, s_noModifiers, null, false);
    }

    private Func<UIElement, AnimateProperty, AnimationConfig?>? _channelAnimationLookup;

    // Passed to AnimationHelper so a modifier write resolves its channel's .Animate() declaration
    // over the whole shared-target chain (spec 066 §5.3, §6.1).
    private Func<UIElement, AnimateProperty, AnimationConfig?> ChannelAnimationLookup => _channelAnimationLookup ??= FindChannelAnimation;

    /// <summary>
    /// The outermost <c>.Animate()</c> declaration in the shared-target chain updating
    /// <paramref name="control"/> whose properties include <paramref name="channel"/>, walked the way
    /// <see cref="FindRemainingModifierOwner"/> walks it: a handler's source target,
    /// a decorator target, then the recorded shared-control edges. Null outside that update.
    /// </summary>
    private AnimationConfig? FindChannelAnimation(UIElement control, AnimateProperty channel)
    {
        if (!ReferenceEquals(ModifierUpdate.Control, control)) return null;
        var root = ModifierUpdate.Root;
        for (var depth = 0; root is not null && depth <= ReactorSourceMap.MaxDecoratorDepth; depth++)
        {
            if (root.AnimationConfig is { } config && (config.Properties & channel) != 0) return config;
            var type = root.GetType();
            Element? next = null;
            if (_v1Handlers.TryGet(type, out var handler))
                next = (handler as IV1SourceTargetResolver)?.GetSourceTarget(root);
            else if (!_typeRegistry.ContainsKey(type))
                next = ReactorSourceMap.DecoratorTarget(root);
            if (next is null && control.GetValue(ReactorAttached.StateProperty) is ReactorState { ModifierTargets: { } targets })
                foreach (var target in targets)
                    if (ReferenceEquals(target.Parent, root)) { next = target.Target; break; }
            root = next;
        }
        return null;
    }

    private Element? GetRetainedModifierAnimationSource(FrameworkElement control, Element owner)
    {
        if (FindMountedElementValue(control, static e => e.AnimationConfig, owner) is not null) return owner;
        return GetModifierAnimationSource(control) ?? ModifierUpdate.Root;
    }

    private void ClearRemovedTransformModifiers(FrameworkElement control, ElementModifiers? old, ElementModifiers? current)
    {
        // Release departing facade values before setters or nested targets can
        // start another animation. Remaining declarations keep their own values.
        if (old?.Scale.HasValue == true && current?.Scale.HasValue != true
            && FindRemainingModifierOwner(static m => m.Scale.HasValue) is null)
            AnimationHelper.ResetCompositionModifier(control, "Scale");
        if (old?.Rotation.HasValue == true && current?.Rotation.HasValue != true
            && FindRemainingModifierOwner(static m => m.Rotation.HasValue) is null)
            AnimationHelper.ResetCompositionModifier(control, "Rotation");
        if (old?.Translation.HasValue == true && current?.Translation.HasValue != true
            && FindRemainingModifierOwner(static m => m.Translation.HasValue) is null)
            AnimationHelper.ResetCompositionModifier(control, "Translation");
        if (old?.CenterPoint.HasValue == true && current?.CenterPoint.HasValue != true
            && FindRemainingModifierOwner(static m => m.CenterPoint.HasValue) is null)
            AnimationHelper.ResetCompositionModifier(control, "CenterPoint");
        // After CenterPoint, so the restored static pivot is the remaining offset.
        if (old?.TransformOrigin.HasValue == true && current?.TransformOrigin.HasValue != true
            && FindRemainingModifierOwner(static m => m.TransformOrigin.HasValue) is null)
            TransformOriginBinding.Deactivate(control);
    }

    private void ApplyDeclaredOpacity(FrameworkElement element, float value, Element? source)
    {
        var state = GetOrCreateReactorState(element);
        bool defer = ShouldDeferOpacityWrite(element, state);
        var previous = state.DeclaredOpacity;
        state.DeclaredOpacity = (value, defer && (previous.Deferred || previous.Value != value));
        if (state.Composition is { } composition) composition.DeferredModifierResets &= ~AnimateProperty.Opacity;

        // XAML pushes a changed local value to the visual on its next frame (#1669).
        // Hold the declaration until the keyframe releases opacity to preserve its controller.
        if (!defer)
            AnimationHelper.SetOrAnimate(element, "Opacity", value, source, ChannelAnimationLookup);
    }

    private static bool ShouldDeferOpacityWrite(UIElement element, ReactorState state)
    {
        if (state.OpacityKeyframe is not { ReplayedWithoutOpacity: false } playback) return false;
        var current = ElementCompositionPreview.GetElementVisual(element).TryGetAnimationController("Opacity");
        return Equals(current, playback.Controller)
            || (current is null && Equals(state.Composition?.OpacityRestart?.Controller, playback.Controller));
    }

    // ownsControl: true when `fe` was created for the element `m` belongs to, as opposed to a
    // flyout decorator or keyed memo layered over another element's control. Only the owner's
    // inline overlays are recorded (issue #965).
    internal void ApplyModifiers(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m, Action requestRerender,
        bool keepRemovedBackground = false, bool ownsControl = false,
        ForegroundModifier.UpdateAction foregroundUpdate = ForegroundModifier.UpdateAction.None,
        bool preserveInteractionBrushes = false, bool keepRemovedBorderBrush = false)
    {
        // Guard each property: only call into WinUI when the value actually changed.
        // Each WinUI property set is a managed→native interop call, so avoiding
        // unnecessary sets is critical for large element counts.
        //
        // Each family helper below owns a set/unset arm pair per modifier, and the calls keep
        // the statement order of the pre-split body. Keep it unless you have a reason: at least
        // RequestedTheme must come before anything theme-resolved, and the OnMount/OnUpdate
        // callbacks must run after the property writes they may override. Add a new modifier's
        // arms to the helper for its family, or add a new `Apply…Modifier(s)(fe, oldM, m, …)`
        // helper at the point in the sequence where its writes belong. The source gates in
        // Reactor.Tests scan every helper with that name and signature (ReconcilerSource.ApplyModifiersFamily).
        // A helper listed in ModifierEmitter.GeneratedHelpers (spec 067 layer 3) lives in
        // Reconciler.Modifiers.Generated.cs: add the field's ModifierSchema slot and run
        // tools/Reactor.ModifierGen instead of editing it.
        ApplyRequestedThemeModifier(fe, oldM, m);
        ApplyMarginModifiers(fe, oldM, m, ownsControl);
        ApplyPaddingModifiers(fe, oldM, m, ownsControl);
        ApplySizeAndAlignmentModifiers(fe, oldM, m);
        ApplyOpacityAndTransformModifiers(fe, oldM, m);
        ApplyVisibilityModifier(fe, oldM, m);
        ApplyToolTipModifiers(fe, oldM, m, requestRerender);
        ApplyToolTipPlacementModifier(fe, oldM, m);
        ApplyFlyoutModifiers(fe, oldM, m, ownsControl, requestRerender);
        ApplyIsEnabledAndCornerRadiusModifiers(fe, oldM, m);
        ApplyBorderModifiers(fe, oldM, m, ownsControl, preserveInteractionBrushes, keepRemovedBorderBrush);
        // Outer Flyout layers can also write common foreground on the shared target.
        ApplyBackgroundAndForegroundModifiers(fe, oldM, m, keepRemovedBackground, foregroundUpdate,
            preserveInteractionBrushes || _retainsFlyoutInteractionStates);
        // An explicit brush modifier owns its property, even over a ThemeRef that an inner
        // layer sharing this control (a Memo, a flyout target) bound earlier in the pass.
        ThemeBindingApplier.SuppressModifierOwnedThemeBindings(fe, m);
        ApplyAutomationAndFocusModifiers(fe, oldM, m);

        // ── Accessibility — Tier 2/3 (lazy sub-record) ─────────────
        var a11y = m.Accessibility;
        var oldA11y = oldM?.Accessibility;
        if (a11y is not null || oldA11y is not null)
            AccessibilityApplier.ApplyAccessibilityModifiers(fe, oldA11y, a11y);

        ApplyTypographyModifiers(fe, oldM, m);

        // ── Declarative event handlers ────────────────────────────
        // Detach previous handler (if any) before attaching new one.
        // Handlers are stored in Tag via a wrapper so we can find them for detach.
        ModifierEvents.ApplyEventHandlers(fe, oldM, m);

        // Gesture recognizers (.OnPan / .OnPinch / .OnRotate)
        GestureDispatch.ApplyGestureHandlers(fe, oldM, m);

        // Drag-and-drop (.OnDragStart / .OnDrop / .OnDragEnter / .OnDragOver / .OnDragLeave)
        DragDropDispatch.ApplyDragDropHandlers(fe, oldM, m);

        ApplyLifecycleCallbackModifiers(fe, oldM, m);
        ApplyRefModifier(fe, oldM, m);

        ReferenceEdgeWiring.ApplyModifierReferenceEdges(fe, oldM, m);
    }

    /// <summary>RequestedTheme.</summary>
    private static void ApplyRequestedThemeModifier(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m)
    {
        // RequestedTheme must be set BEFORE ApplyThemeBindings so that ThemeRef
        // bindings resolve against the correct theme variant.
        if (m.RequestedTheme.HasValue && m.RequestedTheme != oldM?.RequestedTheme)
            fe.RequestedTheme = m.RequestedTheme.Value;
        else if (!m.RequestedTheme.HasValue && oldM?.RequestedTheme.HasValue == true)
            fe.ClearValue(FrameworkElement.RequestedThemeProperty);
    }

    /// <summary>Margin with its BiDi-aware inline overlay (MarginInlineStart/End).</summary>
    private static void ApplyMarginModifiers(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m, bool ownsControl)
    {
        // Apply physical margin, then overlay logical (BiDi-aware) inline margin.
        // The previous render's physical margin is only carried forward as the *base*
        // for that overlay — folding it into resolvedMargin unconditionally would make
        // the value non-null whenever the last render had a margin, which left the unset
        // arm below unreachable and meant `.Margin(x)` → no margin reset nothing (#952).
        var resolvedMargin = m.Margin;
        // Issue #965: the owner's previous overlay, consulted only when the previous render
        // wrote one.
        InlineOverlay? prevMarginOverlay = null;
        if (m.MarginInlineStart.HasValue || m.MarginInlineEnd.HasValue)
        {
            var isRtl = fe.FlowDirection == FlowDirection.RightToLeft;
            if (ownsControl && oldM is { } oldMargins && (oldMargins.MarginInlineStart.HasValue || oldMargins.MarginInlineEnd.HasValue))
                prevMarginOverlay = GetInlineOverlays(fe)?.Margin;
            var baseMargin = resolvedMargin ?? oldM?.Margin ?? UnoverlaidBase(fe.Margin, prevMarginOverlay);
            var left = isRtl ? (m.MarginInlineEnd ?? baseMargin.Left) : (m.MarginInlineStart ?? baseMargin.Left);
            var right = isRtl ? (m.MarginInlineStart ?? baseMargin.Right) : (m.MarginInlineEnd ?? baseMargin.Right);
            resolvedMargin = new Thickness(left, baseMargin.Top, right, baseMargin.Bottom);
            var marginOverlay = new InlineOverlay(baseMargin, resolvedMargin.Value);
            if (ownsControl && prevMarginOverlay != marginOverlay)
                GetOrCreateInlineOverlays(fe).Margin = marginOverlay;
        }
        // Unset goes through ClearValue, never through "write the DP default". A local
        // value outranks every Style setter in WinUI's precedence order, so assigning the
        // default would not restore the styled value — it would permanently override it
        // (issue #952). Same rule for every reset arm in the helpers that follow.
        // The value guard compares against the previous *physical* margin, so dropping or
        // changing an inline edge while the physical margin stays put would resolve back to
        // the old value and skip the write, stranding the previous render's inline edge on
        // the control. An inline delta is a change in its own right — and so is a resolved value
        // that differs from what the previous overlay wrote (a FlowDirection flip under unchanged
        // modifiers can resolve back to the physical value).
        var marginInlineChanged = m.MarginInlineStart != oldM?.MarginInlineStart
            || m.MarginInlineEnd != oldM?.MarginInlineEnd
            || (prevMarginOverlay is { } pm && pm.Written != resolvedMargin);
        if (resolvedMargin.HasValue && (resolvedMargin != oldM?.Margin || marginInlineChanged)) fe.Margin = resolvedMargin.Value;
        else if (!resolvedMargin.HasValue && (oldM?.Margin.HasValue == true || oldM?.MarginInlineStart.HasValue == true || oldM?.MarginInlineEnd.HasValue == true))
            fe.ClearValue(FrameworkElement.MarginProperty);
    }

    /// <summary>Padding with its BiDi-aware inline overlay (PaddingInlineStart/End).</summary>
    private static void ApplyPaddingModifiers(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m, bool ownsControl)
    {
        // Apply physical padding, then overlay logical (BiDi-aware) inline padding.
        //
        // Same shape as Margin: resolve from the new bag only, and carry the previous render's
        // physical padding forward solely as the inline overlay's *base*. Folding it into
        // `resolvedPadding` made the value non-null whenever the last render had padding, so a
        // render that dropped `.Padding(x)` and an inline edge together took the write arm (the
        // inline edge changed) and wrote `x` back, and the release never ran (#1749). The release
        // in ApplyResolvedPaddingModifier tests the bag, as Margin's reset does.
        var resolvedPadding = m.Padding;
        InlineOverlay? prevPadOverlay = null;
        if (m.PaddingInlineStart.HasValue || m.PaddingInlineEnd.HasValue)
        {
            var isRtl = fe.FlowDirection == FlowDirection.RightToLeft;
            if (ownsControl && oldM is { } oldPads && (oldPads.PaddingInlineStart.HasValue || oldPads.PaddingInlineEnd.HasValue))
                prevPadOverlay = GetInlineOverlays(fe)?.Padding;
            var basePad = resolvedPadding ?? oldM?.Padding ?? UnoverlaidBase(ReadPadding(fe), prevPadOverlay);
            var left = isRtl ? (m.PaddingInlineEnd ?? basePad.Left) : (m.PaddingInlineStart ?? basePad.Left);
            var right = isRtl ? (m.PaddingInlineStart ?? basePad.Right) : (m.PaddingInlineEnd ?? basePad.Right);
            resolvedPadding = new Thickness(left, basePad.Top, right, basePad.Bottom);
            var padOverlay = new InlineOverlay(basePad, resolvedPadding.Value);
            if (ownsControl && prevPadOverlay != padOverlay)
                GetOrCreateInlineOverlays(fe).Padding = padOverlay;
        }
        // Same inline-delta rule as Margin (ApplyMarginModifiers): the generated write also fires
        // when an inline edge changed or the previous overlay wrote something else.
        ApplyResolvedPaddingModifier(fe, oldM, m, resolvedPadding, prevPadOverlay is { } pp && pp.Written != resolvedPadding);
    }

    /// <summary>Opacity and the facade transforms (Scale, Rotation, Translation, TransformOrigin, CenterPoint).</summary>
    private void ApplyOpacityAndTransformModifiers(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m)
    {
        if (m.Opacity.HasValue && m.Opacity != oldM?.Opacity)
            ApplyDeclaredOpacity(fe, (float)m.Opacity.Value, GetModifierAnimationSource(fe));
        else if (!m.Opacity.HasValue && oldM?.Opacity.HasValue == true)
        {
            if (FindRemainingModifierOwner(static m => m.Opacity.HasValue) is { } owner)
                ApplyDeclaredOpacity(fe, (float)owner.Modifiers.Opacity!.Value, GetRetainedModifierAnimationSource(fe, owner.Source));
            else
            {
                fe.ClearValue(UIElement.OpacityProperty);
                AnimationHelper.ResetCompositionModifier(fe, "Opacity", removeOpacityDeclaration: true);
                StopPendingEnterFade(fe);
            }
        }
        // These facade properties have no public dependency-property identifiers.
        // Update already released final removals before handlers ran. Here only
        // restore surviving declarations; a second reset would overwrite new setters.
        if (m.Scale.HasValue && m.Scale != oldM?.Scale)
            AnimationHelper.SetOrAnimateVector3(fe, "Scale", m.Scale.Value, GetModifierAnimationSource(fe), ChannelAnimationLookup);
        else if (!m.Scale.HasValue && oldM?.Scale.HasValue == true)
        {
            if (FindRemainingModifierOwner(static m => m.Scale.HasValue) is { } owner)
                AnimationHelper.SetOrAnimateVector3(fe, "Scale", owner.Modifiers.Scale!.Value, GetRetainedModifierAnimationSource(fe, owner.Source), ChannelAnimationLookup);
        }
        if (m.Rotation.HasValue && m.Rotation != oldM?.Rotation)
            AnimationHelper.SetOrAnimate(fe, "Rotation", m.Rotation.Value, GetModifierAnimationSource(fe), ChannelAnimationLookup);
        else if (!m.Rotation.HasValue && oldM?.Rotation.HasValue == true)
        {
            if (FindRemainingModifierOwner(static m => m.Rotation.HasValue) is { } owner)
                AnimationHelper.SetOrAnimate(fe, "Rotation", owner.Modifiers.Rotation!.Value, GetRetainedModifierAnimationSource(fe, owner.Source), ChannelAnimationLookup);
        }
        if (m.Translation.HasValue && m.Translation != oldM?.Translation)
            AnimationHelper.SetOrAnimateVector3(fe, "Translation", m.Translation.Value, GetModifierAnimationSource(fe), ChannelAnimationLookup);
        else if (!m.Translation.HasValue && oldM?.Translation.HasValue == true)
        {
            if (FindRemainingModifierOwner(static m => m.Translation.HasValue) is { } owner)
                AnimationHelper.SetOrAnimateVector3(fe, "Translation", owner.Modifiers.Translation!.Value, GetRetainedModifierAnimationSource(fe, owner.Source), ChannelAnimationLookup);
        }
        // Before CenterPoint (spec 066 §8.2): an origin that starts here takes the current offset,
        // and a CenterPoint change in the same render then writes or animates that offset, so a
        // curve isn't cancelled by the expression starting after it.
        if (m.TransformOrigin.HasValue && m.TransformOrigin != oldM?.TransformOrigin)
            TransformOriginBinding.Apply(fe, m.TransformOrigin.Value);
        else if (!m.TransformOrigin.HasValue && oldM?.TransformOrigin.HasValue == true
            && FindRemainingModifierOwner(static m => m.TransformOrigin.HasValue) is { } originOwner)
            TransformOriginBinding.Apply(fe, originOwner.Modifiers.TransformOrigin!.Value);
        if (m.CenterPoint.HasValue && m.CenterPoint != oldM?.CenterPoint)
            AnimationHelper.SetOrAnimateVector3(fe, "CenterPoint", m.CenterPoint.Value, GetModifierAnimationSource(fe), ChannelAnimationLookup);
        else if (!m.CenterPoint.HasValue && oldM?.CenterPoint.HasValue == true)
        {
            if (FindRemainingModifierOwner(static m => m.CenterPoint.HasValue) is { } owner)
                AnimationHelper.SetOrAnimateVector3(fe, "CenterPoint", owner.Modifiers.CenterPoint!.Value, GetRetainedModifierAnimationSource(fe, owner.Source), ChannelAnimationLookup);
        }
    }

    /// <summary>ToolTip and RichToolTip.</summary>
    private void ApplyToolTipModifiers(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m, Action requestRerender)
    {
        bool droppedElement = m.RichToolTip is null && oldM?.RichToolTip is not null;
        if (m.RichToolTip is not null)
        {
            var tip = _overlayAnchors.TryGetValue(fe, out var overlays) ? overlays.ToolTip : null;
            if (oldM?.RichToolTip is { } oldTipEl && tip is not null && CanUpdate(oldTipEl, m.RichToolTip))
                tip = UpdateHostedChild(oldTipEl, m.RichToolTip, tip, requestRerender) ?? tip;
            else
            {
                ReleaseToolTipContent(fe);
                tip = Mount(m.RichToolTip, requestRerender);
            }
            if (tip is not null) OverlaysOf(fe).ToolTip = tip;
            // A command's description, written by the control's own update, may have taken the slot.
            if (!ReferenceEquals(WinUI.ToolTipService.GetToolTip(fe), tip)) WinUI.ToolTipService.SetToolTip(fe, tip);
        }
        else if (m.ToolTip is not null && (m.ToolTip != oldM?.ToolTip || droppedElement))
        {
            ReleaseToolTipContent(fe, droppedElement);
            WinUI.ToolTipService.SetToolTip(fe, m.ToolTip);
        }
        else if (m.RichToolTip is null && m.ToolTip is null && (oldM?.RichToolTip is not null || oldM?.ToolTip is not null))
        {
            ReleaseToolTipContent(fe, droppedElement);
            fe.ClearValue(WinUI.ToolTipService.ToolTipProperty);
        }
    }

    /// <summary>AttachedFlyout and ContextFlyout.</summary>
    private void ApplyFlyoutModifiers(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m, bool ownsControl, Action requestRerender)
    {
        if (m.AttachedFlyout is not null)
            ApplyFlyoutAttachment(fe, oldM?.AttachedFlyout, m.AttachedFlyout, ownsControl, requestRerender);
        else if (oldM?.AttachedFlyout is not null && UnmountFlyoutAttachmentContent(fe, oldM.AttachedFlyout, ownsControl, out var displaced))
        {
            // A button's own flyout: argument the modifier displaced takes the slot back. A split
            // button's slot may have to wait for the flyout in it to close.
            if (displaced is null && fe is not WinUI.SplitButton) fe.ClearValue(FlyoutSlotProperty(fe));
            else SeatFlyout(fe, displaced);
        }

        if (m.ContextFlyout is not null)
        {
            var existing = (_overlayAnchors.TryGetValue(fe, out var overlays) ? overlays.ContextFlyout : null) ?? fe.ContextFlyout;
            if (oldM?.ContextFlyout is { } oldContextEl && existing is not null && CanUpdateFlyout(existing, m.ContextFlyout))
                UpdateFlyoutInPlace(existing, oldContextEl, m.ContextFlyout, requestRerender);
            else
            {
                ReleaseContextFlyoutContent(fe);
                var created = CreateFlyoutFromElement(m.ContextFlyout, requestRerender);
                fe.ContextFlyout = created;
                if (created is not null) OverlaysOf(fe).ContextFlyout = created;
            }
        }
        else if (oldM?.ContextFlyout is not null)
        {
            ReleaseContextFlyoutContent(fe);
            fe.ClearValue(UIElement.ContextFlyoutProperty);
        }
    }

    /// <summary>BorderBrush and BorderThickness with its BiDi-aware inline overlay (BorderInlineStart).</summary>
    private void ApplyBorderModifiers(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m, bool ownsControl, bool preserveInteractionBrushes,
        bool keepRemovedBorderBrush)
    {
        // BorderBrush / BorderThickness (Control, Border, and concrete panels)
        bool borderBrushChanged = !BrushHelper.BrushesEqual(m.BorderBrush, oldM?.BorderBrush);
        var borderTracker = borderBrushChanged ? GetCompositionState(fe)?.InteractionTracker : null;
        bool hasInteractionStates = _reconcilingElement?.InteractionStates is not null || preserveInteractionBrushes;
        bool keepBorderBrush = false;
        if (borderTracker is { BorderBrushOverrideApplied: true }
            && (hasInteractionStates || borderTracker.PreserveUpdatedBorderBrush))
        {
            keepBorderBrush = hasInteractionStates
                && (!(preserveInteractionBrushes || borderTracker.PreserveUpdatedBorderBrush)
                    || InteractionStateApplier.OwnsInteractionBorderBrush(fe, borderTracker.ActiveBorderBrush));
            // Even a native write after setters must replace the old restore value: the
            // new normal brush can be the same object as the active interaction brush. A removal
            // the descriptor handled already set the record brush as the restore value.
            if (!keepRemovedBorderBrush)
            {
                borderTracker.NormalBorderBrush = m.BorderBrush;
                borderTracker.NormalBorderBrushHasLocalValue = m.BorderBrush is not null;
                borderTracker.BorderBrushRestorePrepared = keepBorderBrush;
                borderTracker.NormalBorderBrushThemeBound = false;
                // A removed modifier hands a theme binding it suppressed back to hover-out's restore.
                if (m.BorderBrush is null)
                    ThemeBindingApplier.UnsuppressThemeBinding(fe, "BorderBrush");
            }
        }
        else if (borderTracker is { BorderBrushOverrideApplied: true } && !keepRemovedBorderBrush)
        {
            // Issue #1814: a layer that doesn't own the states (a flyout over its target) writes a new brush over the
            // state's. That brush is the normal one now, so leaving the state must not bring the old one back.
            borderTracker.NormalBorderBrush = m.BorderBrush;
            borderTracker.NormalBorderBrushHasLocalValue = m.BorderBrush is not null;
        }
        if (!keepBorderBrush && m.BorderBrush is not null && borderBrushChanged)
        {
            if (fe is WinUI.Control bbCtrl) bbCtrl.BorderBrush = m.BorderBrush;
            else if (fe is WinUI.Border bbBdr) bbBdr.BorderBrush = m.BorderBrush;
            else if (fe is WinUI.Grid bbGrid) bbGrid.BorderBrush = m.BorderBrush;
            else if (fe is WinUI.StackPanel bbStack) bbStack.BorderBrush = m.BorderBrush;
            else if (fe is WinUI.RelativePanel bbRelative) bbRelative.BorderBrush = m.BorderBrush;
        }
        else if (!keepBorderBrush && !keepRemovedBorderBrush && m.BorderBrush is null && oldM?.BorderBrush is not null)
        {
            if (fe is WinUI.Control bbCtrl) bbCtrl.ClearValue(WinUI.Control.BorderBrushProperty);
            else if (fe is WinUI.Border bbBdr) bbBdr.ClearValue(WinUI.Border.BorderBrushProperty);
            else if (fe is WinUI.Grid bbGrid) bbGrid.ClearValue(WinUI.Grid.BorderBrushProperty);
            else if (fe is WinUI.StackPanel bbStack) bbStack.ClearValue(WinUI.StackPanel.BorderBrushProperty);
            else if (fe is WinUI.RelativePanel bbRelative) bbRelative.ClearValue(WinUI.RelativePanel.BorderBrushProperty);
            ThemeBindingApplier.RestoreSuppressedThemeBinding(fe, "BorderBrush");
        }
        // Apply physical border thickness, then overlay logical (BiDi-aware) inline border
        var resolvedBorder = m.BorderThickness;
        InlineOverlay? prevBorderOverlay = null;
        if (m.BorderInlineStart.HasValue)
        {
            var isRtl = fe.FlowDirection == FlowDirection.RightToLeft;
            if (ownsControl && oldM?.BorderInlineStart is not null)
                prevBorderOverlay = GetInlineOverlays(fe)?.Border;
            // Same base rule as Margin/Padding: the previous render's physical thickness, else the
            // control's value minus the previous inline overlay (issue #965).
            var baseBorder = resolvedBorder ?? oldM?.BorderThickness ?? UnoverlaidBase(ReadBorderThickness(fe), prevBorderOverlay);
            var inlineStartThickness = m.BorderInlineStart.Value;
            if (isRtl)
                resolvedBorder = new Thickness(baseBorder.Left, baseBorder.Top, inlineStartThickness.Left, baseBorder.Bottom);
            else
                resolvedBorder = new Thickness(inlineStartThickness.Left, baseBorder.Top, baseBorder.Right, baseBorder.Bottom);
            var borderOverlay = new InlineOverlay(baseBorder, resolvedBorder.Value);
            if (ownsControl && prevBorderOverlay != borderOverlay)
                GetOrCreateInlineOverlays(fe).Border = borderOverlay;
        }
        // Same inline-delta rule as Margin/Padding: the generated write also fires when the inline
        // edge changed or the previous overlay wrote something else, and the release fires when
        // the old bag carried only an inline border too, or that edge would never be released.
        ApplyResolvedBorderThicknessModifier(fe, oldM, m, resolvedBorder, prevBorderOverlay is { } pb2 && pb2.Written != resolvedBorder);
    }

    /// <summary>Background and Foreground.</summary>
    private void ApplyBackgroundAndForegroundModifiers(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m, bool keepRemovedBackground,
        ForegroundModifier.UpdateAction foregroundUpdate, bool preserveInteractionBrushes)
    {
        // Background (Panel, Control, or Border)
        if (m.Background is not null && !BrushHelper.BrushesEqual(m.Background, oldM?.Background))
        {
            if (preserveInteractionBrushes || InteractionStateApplier.AnyTrackers)
                InteractionStateApplier.UpdateInteractionBackgroundRestoreValue(fe, m.Background);
            if (fe is WinUI.Panel panel) panel.Background = m.Background;
            else if (fe is WinUI.Control ctrl2) ctrl2.Background = m.Background;
            else if (fe is WinUI.Border bdr) bdr.Background = m.Background;
        }
        else if (m.Background is null && oldM?.Background is not null && !keepRemovedBackground)
        {
            if (preserveInteractionBrushes || InteractionStateApplier.AnyTrackers)
                InteractionStateApplier.UpdateInteractionBackgroundRestoreValue(fe, DependencyProperty.UnsetValue);
            if (fe is WinUI.Panel panel) panel.ClearValue(WinUI.Panel.BackgroundProperty);
            else if (fe is WinUI.Control ctrl2) ctrl2.ClearValue(WinUI.Control.BackgroundProperty);
            else if (fe is WinUI.Border bdr) bdr.ClearValue(WinUI.Border.BackgroundProperty);
            ThemeBindingApplier.RestoreSuppressedThemeBinding(fe, "Background");
        }

        ForegroundModifier.Apply(fe, oldM, m, foregroundUpdate, this, preserveInteractionBrushes);
    }

    internal InteractionStatesConfig? FindUpdatingInteractionStates(FrameworkElement fe)
    {
        if (ReferenceEquals(ModifierUpdate.Control, fe) && ModifierUpdate.ClearsInteractionStates) return null;
        // Use the new shared-target chain so removing interaction states still writes the
        // normal foreground. A resource-refreshed Memo exposes its rebuilt Flyout during recursion.
        var source = ReferenceEquals(ModifierUpdate.Control, fe) ? ModifierUpdate.Root : _reconcilingElement;
        var interactionStates = FindMountedElementValue(fe, static e => e.InteractionStates, source)
            ?? (ReferenceEquals(UpdatingFlyout.Target, fe)
                ? FindMountedElementValue(fe, static e => e.InteractionStates, UpdatingFlyout.Decorator) : null);
        // A keyed Memo has no declarative target; its inner update has already installed it.
        if (interactionStates is null && _reconcilingElement is KeyedMemoElement)
            interactionStates = FindMountedElementValue(fe, static e => e.InteractionStates);
        return interactionStates;
    }

    /// <summary>OnMount, OnUpdate, and OnUnmount callbacks.</summary>
    private void ApplyLifecycleCallbackModifiers(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m)
    {
        // OnMountAction — only run on initial mount (oldM is null). Spec 066 §9 row 1: name the
        // modifier when WinUI rejects a facade write the callback makes after the handoff; the
        // filter returns false, so the exception is unchanged.
        if (m.OnMountAction is not null && oldM is null)
        {
            // What the callback writes replaces the motion under this layer (#1682), so that starts first.
            StartPendingMotion();
            var opacityProbe = new OpacityRestartProbe(fe);
            try { m.OnMountAction(fe); }
            catch (UnauthorizedAccessException) when (FacadeConflictDiagnostic.ReportRejectedSetter(fe, "'.OnMount(...)' callback")) { throw; }
            opacityProbe.Complete();
        }

        // OnUpdateAction — the update-time counterpart, run on every in-place
        // update (oldM is not null) but never at mount. Runs after child
        // reconciliation (ApplyModifiers is invoked post-dispatch in the update
        // path), so descendants realized during this update are already in the
        // visual tree. Chart label a11y uses it to re-hide newly realized
        // focusable descendants that OnMountAction (mount-only) would miss (#162).
        if (m.OnUpdateAction is not null && oldM is not null)
        {
            var opacityProbe = new OpacityRestartProbe(fe);
            m.OnUpdateAction(fe);
            opacityProbe.Complete();
        }

        // OnUnmountAction — captured here (authoritative modifier set) so it fires
        // reliably at teardown regardless of the tagged element's identity. Keep the
        // latest action across re-renders; don't clear an inner target's registration
        // when a shared-control wrapper drops its own callback. Owner identity prevents
        // a retained control from firing a disposed reconciler's callback in a new host.
        // Known limitation: a shared control has one slot, so a wrapper's callback
        // replaces the target's. If the wrapper later drops it while the target update is
        // shallow-skipped, nothing re-registers the target's callback and it is lost.
        if (m.OnUnmountAction is not null)
        {
            var callbackState = GetOrCreateReactorState(fe);
            callbackState.UnmountAction = m.OnUnmountAction;
            callbackState.UnmountActionOwner = _unmountActionOwner;
            _boundaryMountJournal?.Add(fe);
        }
        else if (oldM?.OnUnmountAction is not null
            && TryGetReactorState(fe, out var unmountState)
            && ReferenceEquals(unmountState.UnmountActionOwner, _unmountActionOwner)
            && ReferenceEquals(unmountState.UnmountAction, oldM.OnUnmountAction))
        {
            unmountState.UnmountAction = null;
            unmountState.UnmountActionOwner = null;
        }
    }

    /// <summary>The element ref (.Ref).</summary>
    private static void ApplyRefModifier(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m)
    {
        // Element ref — populate on mount/update so imperative APIs (FocusManager.Focus)
        // can target the mounted control. Writing on every update is cheap (single field
        // write) and keeps the ref fresh when the pool recycles elements. When the ref is
        // swapped or removed (oldM.Ref differs from m.Ref), clear the old cell first so it
        // doesn't dangle pointing at a control it no longer represents (CR-001).
        var oldRef = oldM?.Ref;
        var newRef = m.Ref;
        if (oldRef is not null && !ReferenceEquals(oldRef, newRef))
        {
            oldRef.SetCurrent(null);
            UntrackProducerRef(fe, oldRef);
        }
        if (newRef is not null)
        {
            // Every write that points a ref at this control is recorded, so a ref already
            // pointing here is already tracked and the steady-state update skips the DP read.
            // Record it before SetCurrent, whose CurrentChanged dispatch can throw.
            if (!ReferenceEquals(newRef.Current, fe)) TrackProducerRef(fe, newRef);
            newRef.SetCurrent(fe);
            ReferenceEdgeWiring.AssertTypedRefMatch(newRef, fe);
        }
    }
}
