---
title: "AccessibilityModifiers"
description: "Advanced accessibility properties (WCAG Tier 2/3). Stored as a lazy sub-record on ElementModifiers to avoid allocating storage for elements that don't need advanced accessibility annotations. All fluent extension methods create/merge this record automatically — developers never need to construct it directly."
---

```csharp
public record AccessibilityModifiers
```

Namespace: `Microsoft.UI.Reactor.Core`.

**Learn more:** [Modifier System](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/modifier-system), [Accessibility](/microsoft-ui-reactor/0.1.0-preview.19/guides/accessibility)

## Constructors [#constructors]

### `AccessibilityModifiers` [#accessibilitymodifiers_1]

```csharp
public AccessibilityModifiers()
```

## Properties [#properties]

### `AccessibilityView` [#accessibilityview]

AutomationProperties.AccessibilityView — UIA tree visibility (Content, Control, Raw).

```csharp
public AccessibilityView? AccessibilityView  // get, init
```

### `DescribedByRefs` [#describedbyrefs]

AutomationProperties.DescribedBy targets resolved from ElementRefs.

```csharp
public IReadOnlyList<ElementRef>? DescribedByRefs  // get, init
```

### `FlowsFromRefs` [#flowsfromrefs]

AutomationProperties.FlowsFrom targets resolved from ElementRefs.

```csharp
public IReadOnlyList<ElementRef>? FlowsFromRefs  // get, init
```

### `FlowsToRefs` [#flowstorefs]

AutomationProperties.FlowsTo targets resolved from ElementRefs.

```csharp
public IReadOnlyList<ElementRef>? FlowsToRefs  // get, init
```

### `FullDescription` [#fulldescription]

AutomationProperties.FullDescription — extended description for complex elements.

```csharp
public string? FullDescription  // get, init
```

### `HelpText` [#helptext]

AutomationProperties.HelpText — supplemental description read after the Name.

```csharp
public string? HelpText  // get, init
```

### `IsRequiredForForm` [#isrequiredforform]

AutomationProperties.IsRequiredForForm — screen readers announce "required".

```csharp
public bool? IsRequiredForForm  // get, init
```

### `ItemStatus` [#itemstatus]

AutomationProperties.ItemStatus — status string (e.g., "3 unread").

```csharp
public string? ItemStatus  // get, init
```

### `LabeledBy` [#labeledby]

AutomationProperties.LabeledBy target AutomationId — resolved by the reconciler.

```csharp
public string? LabeledBy  // get, init
```

### `LabeledByRef` [#labeledbyref]

AutomationProperties.LabeledBy target resolved from an ElementRef.

```csharp
public ElementRef? LabeledByRef  // get, init
```

### `LandmarkType` [#landmarktype]

AutomationProperties.LandmarkType — landmark region (Main, Navigation, Search, Form).

```csharp
public AutomationLandmarkType? LandmarkType  // get, init
```

### `Level` [#level]

AutomationProperties.Level — hierarchical depth (e.g., tree node level).

```csharp
public int? Level  // get, init
```

### `LiveSetting` [#livesetting]

AutomationProperties.LiveSetting — live region announcement mode (Polite, Assertive).

```csharp
public AutomationLiveSetting? LiveSetting  // get, init
```

### `PositionInSet` [#positioninset]

AutomationProperties.PositionInSet — ordinal position (1-based) in a group.

```csharp
public int? PositionInSet  // get, init
```

### `SizeOfSet` [#sizeofset]

AutomationProperties.SizeOfSet — total count in the group.

```csharp
public int? SizeOfSet  // get, init
```

### `TabFocusNavigation` [#tabfocusnavigation]

UIElement.TabFocusNavigation — Tab behavior within a container (Local, Once, Cycle).

```csharp
public KeyboardNavigationMode? TabFocusNavigation  // get, init
```

## Methods [#methods]

### `Merge` [#merge]

```csharp
public AccessibilityModifiers Merge(AccessibilityModifiers other)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `other` | [`AccessibilityModifiers`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/AccessibilityModifiers) |  |
