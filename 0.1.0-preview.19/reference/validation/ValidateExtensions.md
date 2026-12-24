---
title: "ValidateExtensions"
description: "Fluent extension methods for attaching validation to Reactor elements."
---

```csharp
public static class ValidateExtensions
```

Namespace: `Microsoft.UI.Reactor.Controls.Validation`.

**Learn more:** [Forms and Input](/microsoft-ui-reactor/0.1.0-preview.19/controls/forms)

## Methods [#methods]

### `GetValidation` [#getvalidation]

Gets the ValidationAttached metadata from an element, if any.

```csharp
public static ValidationAttached? GetValidation<T>(this T el) where T : Element
```

### `RunAsyncValidators` [#runasyncvalidators]

Runs all async validators attached to an element against a value.

```csharp
public static Task<IReadOnlyList<ValidationMessage>> RunAsyncValidators(this ValidationAttached attached, object? value, CancellationToken cancellationToken = default)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `value` | `object?` |  |  |
| `cancellationToken` | `CancellationToken` | `default` |  |

### `RunValidators` [#runvalidators]

Runs all synchronous validators attached to an element against a value. Returns the list of validation messages (empty if all pass).

```csharp
public static IReadOnlyList<ValidationMessage> RunValidators(this ValidationAttached attached, object? value)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | `object?` |  |

## Modifiers [#modifiers]

- [`Validate`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/validation#validate)
- [`ValidateAsync`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/validation#validateasync)
