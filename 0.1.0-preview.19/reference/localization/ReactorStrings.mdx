---
title: "ReactorStrings"
seo:
  description: "Resolves the strings Reactor itself renders into an app (see ReactorStringKeys), so an app can translate or reword them per locale."
---

Resolves the strings Reactor itself renders into an app (see [`ReactorStringKeys`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReactorStringKeys)), so an app can translate or reword them per locale.

```csharp
public static class ReactorStrings
```

Namespace: `Microsoft.UI.Reactor.Localization`.

**Learn more:** [Localization](/microsoft-ui-reactor/0.1.0-preview.19/guides/localization)

## Remarks [#remarks]

A key resolves in this order, and the first non-empty result wins:

1. [`ReactorStrings.Resolver`](#resolver), when the app installs one.
2. The active [`IntlAccessor`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/IntlAccessor)'s [`IStringResourceProvider`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/IStringResourceProvider), under the [`ReactorStrings.ResourceNamespace`](#resourcenamespace) namespace: the accessor's locale first, then its default locale. With the built-in [`ReswResourceProvider`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReswResourceProvider) that is `Strings/<locale>/Reactor.resw`, so shipping that file is all an app needs.
3. The English default in [`ReactorStrings.Defaults`](#defaults).

The active accessor is the one the nearest `LocaleProvider` supplies while a component renders. Strings resolved outside a render (screen-reader peers on native controls, a validator running later) use the accessor `UseIntl()` falls back to, which follows the OS UI language. Install a [`ReactorStrings.Resolver`](#resolver) when those must follow an in-app locale switch instead.

A `{name}` token is a placeholder Reactor replaces with its value. It is plain substitution, not ICU MessageFormat, so translations need no escaping. When the active `LocaleProvider` pseudo-localizes, built-in strings are pseudo-localized too: each template once, before its placeholders are filled, so composed strings don't pseudo-localize a piece twice.

## Properties [#properties]

### `Defaults` [#defaults]

Every key in [`ReactorStringKeys`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReactorStringKeys) with its English default.

```csharp
public static IReadOnlyDictionary<string, string> Defaults  // get
```

### `Resolver` [#resolver]

Optional app override, consulted first for every built-in string. It receives the key and the active locale, and returns the text to show, or `null` (or empty) to fall through to the resource provider and then the English default.

```csharp
public static Func<string, string, string?>? Resolver  // get, set
```

**Remarks**

Called on the UI thread from render and accessibility paths, so keep it fast and free of side effects. An exception it throws is logged and treated as `null`. Its result gets the same placeholder substitution and pseudo-localization as a `.resw` value.

## Methods [#methods]

### `Format` [#format]

#### `Format(string, ReadOnlySpan<(string Name, string Value)>)` [#formatstring-readonlyspanstring-name-string-value]

Resolves `key` against the active locale and replaces each `{name}` placeholder with its value, as Reactor does for its own strings. Returns `key` itself for an unknown key.

```csharp
public static string Format(string key, params ReadOnlySpan<(string Name, string Value)> args)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |
| `args` | `ReadOnlySpan<(string Name, string Value)>` |  |

**Example**

```csharp
ReactorStrings.Format(ReactorStringKeys.ValidationMinLength, ("n", "3"))
```

#### `Format(string, IntlAccessor, ReadOnlySpan<(string Name, string Value)>)` [#formatstring-intlaccessor-readonlyspanstring-name-string-value]

Resolves `key` against `intl`'s locale and resources and replaces each `{name}` placeholder with its value.

```csharp
public static string Format(string key, IntlAccessor intl, params ReadOnlySpan<(string Name, string Value)> args)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |
| `intl` | [`IntlAccessor`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/IntlAccessor) |  |
| `args` | `ReadOnlySpan<(string Name, string Value)>` |  |

### `Get` [#get]

#### `Get(string)` [#getstring]

Resolves `key` against the active locale, without substituting its placeholders. Returns `key` itself for an unknown key.

```csharp
public static string Get(string key)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |

#### `Get(string, IntlAccessor)` [#getstring-intlaccessor]

Resolves `key` against `intl`'s locale and resources, without substituting its placeholders. Returns `key` itself for an unknown key.

```csharp
public static string Get(string key, IntlAccessor intl)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |
| `intl` | [`IntlAccessor`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/IntlAccessor) |  |

#### `Get(string, string)` [#getstring-string]

Resolves a key that isn't one of Reactor's, in the same order as a built-in key, with `englishDefault` as the last resort. Lets a control library give its own end-user strings the same `Reactor.resw` and [`ReactorStrings.Resolver`](#resolver) route; the docking subsystem resolves its `Docking.*` keys this way.

```csharp
public static string Get(string key, string englishDefault)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |
| `englishDefault` | `string` |  |

## Fields [#fields]

### `ResourceNamespace` [#resourcenamespace]

The [`IStringResourceProvider`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/IStringResourceProvider) namespace Reactor reads its strings from: `"Reactor"`, which [`ReswResourceProvider`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReswResourceProvider) maps to `Reactor.resw`.

```csharp
public const string ResourceNamespace = "Reactor"
```
