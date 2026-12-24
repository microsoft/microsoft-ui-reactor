---
title: "IValidator"
description: "A synchronous validator that checks a value and returns a validation message on failure."
---

```csharp
public interface IValidator
```

Namespace: `Microsoft.UI.Reactor.Controls.Validation`.

**Learn more:** [Forms and Input](/microsoft-ui-reactor/0.1.0-preview.19/controls/forms)

## Methods [#methods]

### `Validate` [#validate]

Validates the given value. Returns a ValidationMessage on failure, or null on success. The returned message's Field property may be empty — the caller sets the correct field name.

```csharp
public ValidationMessage? Validate(object? value, string field)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | `object?` |  |
| `field` | `string` |  |
