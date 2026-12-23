using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;

/// <summary>
/// Describes an owned element slot for <see cref="ControlDescriptor{TElement,TControl}.ElementSlot"/>:
/// a control property that shows a Reactor child element, optionally falling back to a string.
/// </summary>
/// <remarks>
/// <para>The options only say where the slot's values are. Reactor owns how the slot is reconciled,
/// so generated code that built a slot against an older Reactor keeps working, and picks up fixes,
/// when the app moves to a newer one.</para>
/// <para>Set <see cref="GetChild"/> and <see cref="Write"/>, and either <see cref="GetProperty"/> or
/// <see cref="Read"/>. An icon slot also sets <see cref="GetIcon"/>.</para>
/// <para>The rules every slot follows:</para>
/// <list type="bullet">
///   <item>A declared element wins over the text. The slot runs with the descriptor's properties,
///   before <c>.Set(...)</c> setters, so a setter that writes the same property wins over both.</item>
///   <item>The slot only releases values it wrote. A value someone else put in the property is left
///   alone, and the slot's own child is still torn down.</item>
///   <item>When a slot backed by a dependency property lets go of it, it puts back the local value
///   the property held before the slot first wrote it (a constructor default, a setter value or a
///   binding), or clears the property when there was none so a style value shows again.</item>
/// </list>
/// </remarks>
public sealed class ElementSlotOptions<TElement, TControl>
    where TElement : Element
    where TControl : FrameworkElement
{
    /// <summary>The element the slot shows, or <see langword="null"/> when it shows none.</summary>
    public Func<TElement, Element?>? GetChild { get; init; }

    /// <summary>For an icon slot, the icon data <see cref="GetChild"/> builds the element from
    /// (<c>Factories.Icon(data)</c>). Equal data keeps the mounted icon without building or
    /// reconciling an element.</summary>
    public Func<TElement, IconData?>? GetIcon { get; init; }

    /// <summary>The string written while the slot shows no element, or <see langword="null"/> for none.</summary>
    public Func<TElement, string?>? GetText { get; init; }

    /// <summary>The dependency property behind the control property, if there is one. It is read
    /// on the UI thread when the slot first mounts. With it, the slot reads the property's local
    /// value and gives back what it found; without it, the slot releases by writing
    /// <see langword="null"/>.</summary>
    public Func<DependencyProperty>? GetProperty { get; init; }

    /// <summary>Reads the control property. Needed when <see cref="GetProperty"/> is not set; with
    /// it, set this only when the typed getter cannot throw (it is cheaper than reading the
    /// dependency property).</summary>
    public Func<TControl, object?>? Read { get; init; }

    /// <summary>Writes the control property: a mounted child, the text, or <see langword="null"/>.</summary>
    public Action<TControl, object?>? Write { get; init; }
}

/// <summary>The <see cref="ControlDescriptor{TElement,TControl}.ElementSlot"/> entry.</summary>
/// <remarks>
/// <para>Each control keeps its slot's state on itself, in attached properties registered per entry
/// the first time a control needs them, so nothing is keyed on a managed wrapper WinRT may replace:
/// one holds the owned child, the other the local value to give back. Both hold only values WinRT
/// already wraps (no per-control managed object, which would cost a COM wrapper per write). Whether
/// the slot holds the property is mostly not stored: it holds it while the previous element showed
/// a child, an empty element or text. The one exception, an empty element that wrote nothing, is
/// marked in the snapshot property.</para>
/// <para>Built-in WinUI controls created by Reactor (a descriptor with no custom <c>Factory</c> or
/// <c>PoolPolicy</c>, and a slot that names its dependency property) take three shortcuts, each resting on something Reactor controls: their slot
/// properties hold nothing to give back when the slot first writes them (a new control sets no
/// local value, and the null the pool writes into a reused one is Reactor's own, so neither is
/// read); a control that leaves the tree without anything to give back is pooled, which resets the
/// property, or dropped, so the slot does not release its own text there; and a child in
/// <c>ContentControl.Content</c> is torn down by the engine's generic walk, so owning one does not
/// tag the control. Such a content slot tags the control whenever that walk would go wrong: a
/// lifecycle action that may put other UI in <c>Content</c>, a setter that replaced the slot's
/// child, or a value the slot snapshotted. A snapshot is rare there (another writer replaced the
/// slot's previous value, such as the pool detaching a child of a different type). Every other
/// control is tagged at mount so unmount always reaches the slot.</para>
/// </remarks>
internal sealed class ElementSlotPropEntry<TElement, TControl> : PropEntry<TElement, TControl>
    where TElement : Element
    where TControl : FrameworkElement
{
    // Sentinels stored in the snapshot property: a snapshot of a local null, and an empty element
    // that wrote nothing so the slot doesn't hold the property. Shared, so WinRT wraps each once.
    private static readonly object NullSnapshot = new();
    private static readonly object NotHoldingMarker = new();
    private static int s_registrations;

    private readonly Func<TElement, Element?> _getChild;
    private readonly Func<TElement, IconData?>? _getIcon;
    private readonly Func<TElement, string?>? _getText;
    private readonly Func<DependencyProperty>? _getProperty;
    private readonly Func<TControl, object?>? _read;
    private readonly Action<TControl, object?> _write;
    private readonly bool _builtIn;
    private readonly Lock _gate = new();

    private DependencyProperty? _property;
    private bool _walkReachesContent; // the property is ContentControl.Content
    private bool _contentSlot;
    private volatile bool _resolved;
    // Registered under _gate and published with Volatile.Read; a control only ever reads them on
    // its own UI thread after that thread wrote its state, so plain reads elsewhere are safe.
    private DependencyProperty? _ownedProperty;
    private DependencyProperty? _snapshotProperty;

    public ElementSlotPropEntry(ElementSlotOptions<TElement, TControl> options, bool reactorCreatesControl)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.GetChild is null)
            throw new ArgumentException("GetChild is required.", nameof(options));
        if (options.Write is null)
            throw new ArgumentException("Write is required.", nameof(options));
        if (options.GetProperty is null && options.Read is null)
            throw new ArgumentException("Set GetProperty or Read.", nameof(options));
        _getChild = options.GetChild;
        _getIcon = options.GetIcon;
        _getText = options.GetText;
        _getProperty = options.GetProperty;
        _read = options.Read;
        _write = options.Write;
        // A custom factory or pool reset may leave local values behind, so only controls Reactor
        // creates and resets itself take the built-in shortcuts. They also need the dependency
        // property, to know when the slot is ContentControl.Content.
        _builtIn = reactorCreatesControl && options.GetProperty is not null
            && typeof(TControl).Assembly == typeof(Microsoft.UI.Xaml.Controls.Control).Assembly;
    }

    internal override bool HasUnmount => true;

    // A built-in control is tagged only when the slot needs teardown the generic walk can't do.
    internal override bool ForcesTagAtMount => !_builtIn;

    internal override bool ObservesSetters => _builtIn;

    // An icon is built from data, so it has no components in it.
    internal override bool OwnsChild => _getIcon is null;

    // Asked after Mount or Update. An update that wrote nothing may not have resolved the slot yet,
    // and then it shows no child either.
    // A setter can put something else in Content while the slot still owns and updates its child. So
    // can a lifecycle action, which hasn't run yet when this is asked.
    internal override bool HidesChild(TControl ctrl, TElement el)
        => _getChild(el) is not null
            && (!_walkReachesContent || HasLifecycle(el)
                || Reconciler.HasSetters(el) && _ownedProperty is { } p && ctrl.GetValue(p) is UIElement owned && !ReferenceEquals(Value(ctrl), owned));

    internal override void VisitChild(TControl ctrl, Action<UIElement> visit)
    {
        if (_ownedProperty is { } p && ctrl.GetValue(p) is UIElement owned) visit(owned);
    }

    public override void Mount(TControl ctrl, TElement el)
        => throw new InvalidOperationException("ElementSlot entry requires MountContext.");

    public override void Update(TControl ctrl, TElement oldEl, TElement newEl)
        => throw new InvalidOperationException("ElementSlot entry requires UpdateContext.");

    public override void Mount(in MountContext ctx, TControl c, TElement e)
    {
        Resolve();
        // Lifecycle actions run after the slot and may put UI the slot doesn't own in Content, even
        // when nothing is declared; the generic walk would pool it, so unmount must come here.
        if (_builtIn && _contentSlot && HasLifecycle(e)) EnsureTagged(c, e);
        // A control mounted again must not take an earlier lifetime's child or snapshot as its own.
        if (_ownedProperty is { } ownedProperty) c.ClearValue(ownedProperty);
        if (_snapshotProperty is { } snapshotProperty) c.ClearValue(snapshotProperty);
        var s = new SlotData { Loaded = true, SnapshotLoaded = true };
        var held = Hold.Known(false);
        if (Has(e))
        {
            Take(c, ref s, ref held, atMount: true);
            var child = ctx.MountChild(ChildOf(e));
            s.Owned = child;
            _write(c, child);
        }
        else if (_getText?.Invoke(e) is { } text)
        {
            Take(c, ref s, ref held, atMount: true);
            _write(c, text);
        }
        else
            return;
        Save(c, ref s);
        if (_builtIn && (s.Snapshot is not null || s.Owned is not null && !_contentSlot))
            EnsureTagged(c, e);
    }

    public override void Update(in UpdateContext ctx, TControl c, TElement o, TElement n)
    {
        if (_builtIn && HasLifecycle(n) && !HasLifecycle(o))
        {
            Resolve();
            if (_contentSlot) EnsureTagged(c, n);
        }
        var hasO = Has(o);
        var hasN = Has(n);
        string? textO = null, textN = null;
        if (_getText is not null)
        {
            textO = _getText(o);
            textN = _getText(n);
        }
        if (!hasO && !hasN)
        {
            // Only the text can have changed, and there is no owned child to read.
            if (_getText is null || textO == textN) return;
            Resolve();
            var t = new SlotData();
            // An empty element that wrote nothing is never the previous element here.
            var heldText = Hold.Known(textO is not null);
            if (textN is not null)
                Write(c, ref t, textN, ref heldText,
                    displaced: textO is not null && _property is not null && !OwnsText(c, textO));
            else
                Release(c, ref t, Local(c) is string old && old == textO, ref heldText);
            Save(c, ref t);
            if (_builtIn && t.Snapshot is not null && t.LoadedSnapshot is null) EnsureTagged(c, n);
            return;
        }

        Resolve();
        var s = new SlotData();
        Load(c, ref s);
        var owned = s.Owned;
        // The slot holds the property while the previous element showed something, unless an empty
        // element wrote nothing over a null that was already there. That exception lives in the
        // snapshot property, read only if a write or release needs it.
        var held = Hold.Derived(hasO || textO is not null);
        if (hasN)
        {
            if (_getIcon is not null && owned is not null && Equals(_getIcon(o), _getIcon(n)))
            {
                // Equal icon data patches nothing. Put the icon back if it was replaced.
                if (!ReferenceEquals(Value(c), owned))
                    Write(c, ref s, owned, ref held, displaced: _property is not null && !ReferenceEquals(Local(c), owned));
            }
            else
            {
                var oldChild = owned is null ? null : OldChild(o);
                var newChild = ChildOf(n);
                // A child that is replaced rather than updated is forgotten before it is torn down,
                // so a cleanup that unmounts this control doesn't find it and tear it down again.
                if (owned is not null && (oldChild is null || !ctx.Reconciler.CanUpdate(oldChild, newChild)))
                    ForgetOwned(c, ref s);
                var next = ctx.ReconcileChild(oldChild, newChild, owned);
                s.Owned = next;
                var current = Value(c);
                if (_property is not null)
                {
                    // When another writer replaced the slot's previous value, drop the old snapshot
                    // so a rewrite remembers that value instead. An empty element writes nothing over
                    // a foreign null, so it is checked even when no write follows.
                    if (next is null || !ReferenceEquals(current, next))
                    {
                        var displaced = hasO
                            ? owned is not null ? !ReferenceEquals(current, owned) : Local(c) is not null
                            : textO is not null && !OwnsText(c, textO, current);
                        if (displaced) Release(c, ref s, mine: false, ref held);
                        if (!ReferenceEquals(current, next))
                        {
                            Take(c, ref s, ref held, atMount: false);
                            _write(c, next);
                        }
                    }
                }
                else if (!ReferenceEquals(current, next))
                    _write(c, next);
            }
        }
        else if (owned is not null)
        {
            ForgetOwned(c, ref s);
            ctx.ReconcileChild(OldChild(o), null, owned);
            if (textN is not null)
                Write(c, ref s, textN, ref held, displaced: _property is not null && !ReferenceEquals(Value(c), owned));
            else
                Release(c, ref s, ReferenceEquals(Value(c), owned), ref held);
        }
        else if (_getText is not null)
        {
            // An empty element is gone. It wrote null, and the old text was never written while it
            // was declared, so a string already there belongs to someone else.
            if (_property is not null)
            {
                if (textN is not null) Write(c, ref s, textN, ref held, displaced: Local(c) is not null);
                else Release(c, ref s, Local(c) is null, ref held);
            }
            else
            {
                Release(c, ref s, Value(c) is null, ref held);
                if (textN is not null) _write(c, textN);
            }
        }
        else
            Release(c, ref s, Local(c) is null, ref held);

        // An empty element that wrote nothing over a value already there never took the property.
        // Resolve the hold, so that is remembered and its removal leaves the value alone.
        if (!held.IsKnown && !held.Value && hasN && _property is not null)
            IsHeld(c, ref s, ref held);
        if (held.IsKnown && _property is not null)
            s.NotHolding = !held.Value && (hasN || textN is not null);
        Save(c, ref s);
        if (_builtIn && (s.Snapshot is not null && s.LoadedSnapshot is null
                || s.Owned is not null && s.LoadedOwned is null && !_contentSlot))
            EnsureTagged(c, n);
    }

    internal override void Unmount(in UnmountContext ctx, TControl c)
    {
        Resolve();
        var s = new SlotData();
        Load(c, ref s);
        var held = Hold.Derived(true);
        if (s.Owned is { } owned)
        {
            // Forget the child before tearing it down, so a cleanup that unmounts this control
            // again doesn't find it and tear it down twice.
            ForgetOwned(c, ref s);
            ctx.Reconciler.UnmountChild(owned);
            Release(c, ref s, ReferenceEquals(Value(c), owned), ref held);
            s.NotHolding = false;
            Save(c, ref s);
            return;
        }
        // A built-in control with nothing to give back is pooled, which resets the property, or dropped.
        LoadSnapshot(c, ref s);
        if (_builtIn && s.Snapshot is null) return;
        if (Reconciler.GetElementTag(c) is TElement e)
        {
            // No child: an empty element wrote null, or the slot wrote its text. Release that value so
            // a style shows again, but leave anything else alone.
            if (_getText is not null)
            {
                if (Has(e))
                    Release(c, ref s, Local(c) is null, ref held);
                else if (_getText(e) is { } text)
                    Release(c, ref s, Local(c) is string current && current == text, ref held);
            }
            else if (Has(e))
                Release(c, ref s, Local(c) is null, ref held);
        }
        s.NotHolding = false;
        Save(c, ref s);
    }

    internal override void AfterSetters(TControl c, TElement e)
    {
        // The generic walk tears down whatever UI is in Content. A setter that replaced the slot's
        // child (with UI, text or null) hides that child from it, and setter UI isn't the slot's to
        // pool. Either way, tag the control, so unmount comes here.
        if (!_contentSlot) return;
        var current = Value(c);
        var s = new SlotData();
        Load(c, ref s);
        if (s.Owned is not null ? !ReferenceEquals(current, s.Owned) : current is UIElement)
            EnsureTagged(c, e);
    }

    // An icon slot answers presence from its data, without building an element.
    private bool Has(TElement e) => _getIcon is not null ? _getIcon(e) is not null : _getChild(e) is not null;

    private Element ChildOf(TElement e) => _getChild(e)!;

    private Element? OldChild(TElement e) => _getChild(e);

    // The typed getter when there is one: ReadLocalValue on a string Content costs about fifteen
    // times as much, and GetValue twice as much, so the hot ownership checks (is the property
    // still the slot's child, or its text?) read through it.
    private object? Value(TControl c) => _read is not null ? _read(c) : c.GetValue(_property!);

    // A null is judged by the local value, so a value another writer cleared (leaving a null
    // default) is not taken for the slot's own. Only the empty-element and release paths need it.
    private object? Local(TControl c) => _property is { } p ? c.ReadLocalValue(p) : _read!(c);

    // Whether the property still holds the slot's own text. A different effective string settles
    // it cheaply. An equal one may still be a style or binding showing the same text, which only
    // the local value tells apart; built-in controls skip that read, because their slot text is on
    // the hot update path and a same-text style or binding there is not a pattern Reactor supports.
    private bool OwnsText(TControl c, string text, object? current = null)
    {
        if ((current ?? Value(c)) is not string shown || shown != text) return false;
        return _builtIn || Local(c) is string local && local == text;
    }

    private static bool HasLifecycle(TElement e)
        => e.Modifiers is { OnMountAction: not null } or { OnUpdateAction: not null } or { OnUnmountAction: not null };

    private static void EnsureTagged(TControl c, TElement e)
    {
        if (!Reconciler.TryGetReactorState(c, out _))
            Reconciler.SetElementTag(c, e);
    }

    private void Resolve()
    {
        if (_resolved) return;
        if (_getProperty is not null)
        {
            var property = _getProperty();
            _property = property;
            _walkReachesContent = typeof(Microsoft.UI.Xaml.Controls.ContentControl).IsAssignableFrom(typeof(TControl))
                && property.Equals(Microsoft.UI.Xaml.Controls.ContentControl.ContentProperty);
            _contentSlot = _builtIn && _walkReachesContent;
        }
        _resolved = true;
    }

    // Writes a value the slot owns. A dependency-property-backed slot first remembers the local
    // value it writes over, once per hold; when another writer replaced the slot's previous value
    // (displaced), it forgets the old snapshot and remembers that value instead.
    private void Write(TControl c, ref SlotData s, object? value, ref Hold held, bool displaced)
    {
        if (_property is not null)
        {
            if (displaced) Release(c, ref s, mine: false, ref held);
            Take(c, ref s, ref held, atMount: false);
        }
        _write(c, value);
    }

    // Takes hold of the property before the slot's first write of a hold.
    private void Take(TControl c, ref SlotData s, ref Hold held, bool atMount)
    {
        if (_property is not { } p || IsHeld(c, ref s, ref held)) return;
        held = Hold.Known(true);
        LoadSnapshot(c, ref s);
        s.Snapshot = null;
        if (atMount && _builtIn) return;
        var local = c.ReadLocalValue(p);
        if (local == DependencyProperty.UnsetValue) return;
        // A binding is kept as its Binding, read through the typed GetBindingExpression: the raw
        // local value does not reliably project as a BindingExpression under NativeAOT.
        s.Snapshot = local is null ? NullSnapshot : (object?)c.GetBindingExpression(p)?.ParentBinding ?? local;
    }

    // Lets go of the property. A slot that doesn't hold it leaves it alone. While it still holds
    // the slot's own value (mine), the snapshot is put back (a binding is set again, so it keeps
    // following its source), or the property is cleared when there was none, or when the
    // remembered UIElement now has another visual parent.
    private void Release(TControl c, ref SlotData s, bool mine, ref Hold held)
    {
        if (_property is not { } p)
        {
            if (mine) _write(c, null);
            return;
        }
        if (!IsHeld(c, ref s, ref held)) return;
        held = Hold.Known(false);
        LoadSnapshot(c, ref s);
        var snapshot = s.Snapshot;
        s.Snapshot = null;
        if (!mine) return;
        if (snapshot is null
            || snapshot is UIElement u && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(u) is not null)
            c.ClearValue(p);
        else if (ReferenceEquals(snapshot, NullSnapshot))
            c.SetValue(p, null);
        else if (snapshot is BindingBase binding)
            c.SetBinding(p, binding);
        else
            c.SetValue(p, snapshot);
    }

    // The owned child, read once per operation from its attached property.
    private void Load(TControl c, ref SlotData s)
    {
        if (s.Loaded) return;
        s.Loaded = true;
        if (_ownedProperty is { } p && c.GetValue(p) is UIElement owned)
            s.Owned = s.LoadedOwned = owned;
    }

    // Drops the owned child right away rather than at Save, before it is torn down.
    private void ForgetOwned(TControl c, ref SlotData s)
    {
        if (s.LoadedOwned is not null) c.ClearValue(_ownedProperty!);
        s.Owned = s.LoadedOwned = null;
    }

    // The snapshot and the not-holding mark share a second property, read only when needed: a
    // button never takes a snapshot, so on its hot paths this property is never registered.
    private void LoadSnapshot(TControl c, ref SlotData s)
    {
        if (s.SnapshotLoaded) return;
        s.SnapshotLoaded = true;
        switch (_snapshotProperty is { } p ? c.GetValue(p) : null)
        {
            case null:
                break;
            case var marker when ReferenceEquals(marker, NotHoldingMarker):
                s.NotHolding = s.LoadedNotHolding = true;
                break;
            case var snapshot:
                s.Snapshot = s.LoadedSnapshot = snapshot;
                break;
        }
    }

    private bool IsHeld(TControl c, ref SlotData s, ref Hold held)
    {
        if (!held.IsKnown)
        {
            LoadSnapshot(c, ref s);
            held = Hold.Known(held.Value && !s.NotHolding);
        }
        return held.Value;
    }

    // Whether the slot holds the property: known, or derived from the previous element and
    // confirmed against the not-holding mark only when a write or release needs it.
    private readonly struct Hold
    {
        private Hold(bool value, bool isKnown)
        {
            Value = value;
            IsKnown = isKnown;
        }

        public bool Value { get; }
        public bool IsKnown { get; }

        public static Hold Known(bool value) => new(value, isKnown: true);
        public static Hold Derived(bool value) => new(value, isKnown: false);
    }

    private void Save(TControl c, ref SlotData s)
    {
        if (s.Loaded && !ReferenceEquals(s.Owned, s.LoadedOwned))
        {
            if (s.Owned is null) c.ClearValue(_ownedProperty!);
            else c.SetValue(Register(ref _ownedProperty), s.Owned);
        }
        if (s.SnapshotLoaded && (!ReferenceEquals(s.Snapshot, s.LoadedSnapshot) || s.NotHolding != s.LoadedNotHolding))
        {
            var value = s.NotHolding ? NotHoldingMarker : s.Snapshot;
            if (value is null) c.ClearValue(_snapshotProperty!);
            else c.SetValue(Register(ref _snapshotProperty), value);
        }
    }

    private DependencyProperty Register(ref DependencyProperty? field)
    {
        if (Volatile.Read(ref field) is { } existing) return existing;
        lock (_gate)
        {
            return field ??= DependencyProperty.RegisterAttached(
                "ReactorElementSlot" + NextRegistration(),
                typeof(object), typeof(ElementSlotPropEntry<TElement, TControl>), new PropertyMetadata(null));
        }
    }

    private static int NextRegistration() => Interlocked.Increment(ref s_registrations);

    private struct SlotData
    {
        public bool Loaded;
        public UIElement? Owned;
        public UIElement? LoadedOwned;
        public bool SnapshotLoaded;
        public object? Snapshot;
        public object? LoadedSnapshot;
        public bool NotHolding;
        public bool LoadedNotHolding;
    }
}
