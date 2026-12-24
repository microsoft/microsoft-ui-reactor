---
title: "UseIntl"
description: "Returns an IntlAccessor for the current locale. Re-renders this component when the locale changes via a parent LocaleProvider. If no LocaleProvider is present, returns a default accessor using the OS locale. Uses Context internally — the context system handles re-renders automatically."
---

```csharp
public IntlAccessor UseIntl()
```

Declared on [`RenderContext`](/microsoft-ui-reactor/latest/reference/components/RenderContext).

**Learn more:** [Localization](/microsoft-ui-reactor/latest/guides/localization), [Hooks](/microsoft-ui-reactor/latest/guides/hooks)

## Use from a class component [#use-from-a-class-component]

Class components can call the same hook directly. These overloads forward to the ones above:

```csharp
protected IntlAccessor UseIntl()
```
