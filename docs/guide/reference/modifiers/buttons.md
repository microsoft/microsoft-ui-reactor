# Control modifiers: Buttons

Modifiers that only the controls in the Buttons area have.

Modifiers are extension methods that return a changed copy of the element, so you can chain them.

**Learn more:** [Controls](../../controls.md), [Commanding](../../commanding.md)

## `AccentButton`

Applies the WinUI `AccentButtonStyle` — the accent-color primary-button look. The Style is resolved from `Application.Current.Resources` once; its colors still follow light/dark/contrast switches because the Style's own setters use `{ThemeResource}` values, which WinUI re-resolves on theme change.

**Applied at mount only.** Like [`ApplyStyle`](appearance.md#applystyle) this runs through `OnMount`, which the reconciler gates on first mount — so conditionally chaining it (e.g. `isPrimary ? btn.AccentButton() : btn`) will *not* apply or remove the style when the condition flips on an in-place update. Give the two variants different [`WithKey`](lifecycle.md#withkey) values to force a remount when the style must change.

```csharp
ButtonElement AccentButton(this ButtonElement el)
DropDownButtonElement AccentButton(this DropDownButtonElement el)
SplitButtonElement AccentButton(this SplitButtonElement el)
ToggleSplitButtonElement AccentButton(this ToggleSplitButtonElement el)
```

Declared in `ElementExtensions`.

**Applies to:** [`ButtonElement`](../elements/buttons.md#buttonelement), [`DropDownButtonElement`](../elements/buttons.md#dropdownbuttonelement), [`SplitButtonElement`](../elements/buttons.md#splitbuttonelement), [`ToggleSplitButtonElement`](../elements/buttons.md#togglesplitbuttonelement).

## `CheckedState`

Sets the three-state value (`null` = indeterminate). Active only when `IsThreeState` is true.

```csharp
ToggleButtonElement CheckedState(this ToggleButtonElement el, bool? state)
```

Declared in `ElementExtensions`.

**Applies to:** [`ToggleButtonElement`](../elements/buttons.md#togglebuttonelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `state` | `bool?` |  |

## `Delay`

```csharp
RepeatButtonElement Delay(this RepeatButtonElement el, int delay)
```

Declared in `ElementExtensions`.

**Applies to:** [`RepeatButtonElement`](../elements/buttons.md#repeatbuttonelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `delay` | `int` |  |

## `Interval`

```csharp
RepeatButtonElement Interval(this RepeatButtonElement el, int interval)
```

Declared in `ElementExtensions`.

**Applies to:** [`RepeatButtonElement`](../elements/buttons.md#repeatbuttonelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `interval` | `int` |  |

## `IsDisabledFocusable`

Keeps the button keyboard-focusable while presenting it as disabled (visually dimmed, click suppressed). Use for submit buttons gated on validation: a true `.IsEnabled(false)` removes the button from tab order, which combined with commit-on-blur inputs like NumberBox/ DatePicker produces a focus trap where Tab skips a Submit that is \*about\* to become valid. Conceptually the Fluent UI React `disabledFocusable` / ARIA `aria-disabled` pattern; UIA still sees the button as enabled (a custom AutomationPeer override for full AT "unavailable" reporting is a tracked follow-up).

```csharp
ButtonElement IsDisabledFocusable(this ButtonElement el, bool disabled = true)
```

Declared in `ElementExtensions`.

**Applies to:** [`ButtonElement`](../elements/buttons.md#buttonelement).

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `disabled` | `bool` | `true` |  |

## `IsThreeState`

Enable the three-state cycle. Pair with `.CheckedState(...)` and the `.CheckedStateChanged(...)` event fluent.

```csharp
ToggleButtonElement IsThreeState(this ToggleButtonElement el, bool isThreeState = true)
```

Declared in `ElementExtensions`.

**Applies to:** [`ToggleButtonElement`](../elements/buttons.md#togglebuttonelement).

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `isThreeState` | `bool` | `true` |  |

## `NavigateUri`

Sets the navigation target for the hyperlink. Pairs naturally with the `HyperlinkButton(Command)` factory when a command-driven hyperlink also needs an external URI.

```csharp
HyperlinkButtonElement NavigateUri(this HyperlinkButtonElement el, Uri uri)
```

Declared in `ElementExtensions`.

**Applies to:** [`HyperlinkButtonElement`](../elements/buttons.md#hyperlinkbuttonelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `uri` | `Uri` |  |

## `SubtleButton`

Applies the WinUI `SubtleButtonStyle` — chromeless transparent-background button look. Theme-aware. Applied at mount only — see [`ApplyStyle`](appearance.md#applystyle).

```csharp
ButtonElement SubtleButton(this ButtonElement el)
DropDownButtonElement SubtleButton(this DropDownButtonElement el)
SplitButtonElement SubtleButton(this SplitButtonElement el)
ToggleSplitButtonElement SubtleButton(this ToggleSplitButtonElement el)
```

Declared in `ElementExtensions`.

**Applies to:** [`ButtonElement`](../elements/buttons.md#buttonelement), [`DropDownButtonElement`](../elements/buttons.md#dropdownbuttonelement), [`SplitButtonElement`](../elements/buttons.md#splitbuttonelement), [`ToggleSplitButtonElement`](../elements/buttons.md#togglesplitbuttonelement).

## `TextLink`

Applies the WinUI `TextBlockButtonStyle` — chromeless inline-link rendering. Use for the "Learn more" pattern inside body text. Theme-aware. Applied at mount only — see [`ApplyStyle`](appearance.md#applystyle).

```csharp
ButtonElement TextLink(this ButtonElement el)
HyperlinkButtonElement TextLink(this HyperlinkButtonElement el)
```

Declared in `ElementExtensions`.

**Applies to:** [`ButtonElement`](../elements/buttons.md#buttonelement), [`HyperlinkButtonElement`](../elements/buttons.md#hyperlinkbuttonelement).
