# ElementSlotOptions\<TElement, TControl\>

Describes an owned element slot for [`ControlDescriptor.ElementSlot`](ControlDescriptor.md#elementslot): a control property that shows a Reactor child element, optionally falling back to a string.

```csharp
public sealed class ElementSlotOptions<TElement, TControl> where TElement : Element where TControl : FrameworkElement
```

Namespace: `Microsoft.UI.Reactor.Core.V1Protocol.Descriptor`.

**Learn more:** [Extending Reactor with Native Controls](../../extending-reactor-controls.md), [The Control Reconciler Protocol](../../control-reconciler-protocol.md)

## Remarks

The options only say where the slot's values are. Reactor owns how the slot is reconciled, so generated code that built a slot against an older Reactor keeps working, and picks up fixes, when the app moves to a newer one.

Set [`ElementSlotOptions.GetChild`](#getchild) and [`ElementSlotOptions.Write`](#write), and either [`ElementSlotOptions.GetProperty`](#getproperty) or [`ElementSlotOptions.Read`](#read). An icon slot also sets [`ElementSlotOptions.GetIcon`](#geticon).

The rules every slot follows:

- A declared element wins over the text. The slot runs with the descriptor's properties, before `.Set(...)` setters, so a setter that writes the same property wins over both.
- The slot only releases values it wrote. A value someone else put in the property is left alone, and the slot's own child is still torn down.
- When a slot backed by a dependency property lets go of it, it puts back the local value the property held before the slot first wrote it (a constructor default, a setter value or a binding), or clears the property when there was none so a style value shows again.

## Constructors

### `ElementSlotOptions`

```csharp
public ElementSlotOptions()
```

## Properties

### `GetChild`

The element the slot shows, or `null` when it shows none.

```csharp
public Func<TElement, Element?>? GetChild  // get, init
```

### `GetIcon`

For an icon slot, the icon data [`ElementSlotOptions.GetChild`](#getchild) builds the element from (`Factories.Icon(data)`). Equal data keeps the mounted icon without building or reconciling an element.

```csharp
public Func<TElement, IconData?>? GetIcon  // get, init
```

### `GetProperty`

The dependency property behind the control property, if there is one. It is read on the UI thread when the slot first mounts. With it, the slot reads the property's local value and gives back what it found; without it, the slot releases by writing `null`.

```csharp
public Func<DependencyProperty>? GetProperty  // get, init
```

### `GetText`

The string written while the slot shows no element, or `null` for none.

```csharp
public Func<TElement, string?>? GetText  // get, init
```

### `Read`

Reads the control property. Needed when [`ElementSlotOptions.GetProperty`](#getproperty) is not set; with it, set this only when the typed getter cannot throw (it is cheaper than reading the dependency property).

```csharp
public Func<TControl, object?>? Read  // get, init
```

### `Write`

Writes the control property: a mounted child, the text, or `null`.

```csharp
public Action<TControl, object?>? Write  // get, init
```
