# ReactorStrings

Resolves the strings Reactor itself renders into an app (see [`ReactorStringKeys`](ReactorStringKeys.md)), so an app can translate or reword them per locale.

```csharp
public static class ReactorStrings
```

Namespace: `Microsoft.UI.Reactor.Localization`.

**Learn more:** [Localization](../../localization.md)

## Remarks

A key resolves in this order, and the first non-empty result wins:

1. [`ReactorStrings.Resolver`](#resolver), when the app installs one.
2. The active [`IntlAccessor`](IntlAccessor.md)'s [`IStringResourceProvider`](IStringResourceProvider.md), under the [`ReactorStrings.ResourceNamespace`](#resourcenamespace) namespace: the accessor's locale first, then its default locale. With the built-in [`ReswResourceProvider`](ReswResourceProvider.md) that is `Strings/<locale>/Reactor.resw`, so shipping that file is all an app needs.
3. The English default in [`ReactorStrings.Defaults`](#defaults).

The active accessor is the one the nearest `LocaleProvider` supplies while a component renders. Strings resolved outside a render (screen-reader peers on native controls, a validator running later) use the accessor `UseIntl()` falls back to, which follows the OS UI language. Install a [`ReactorStrings.Resolver`](#resolver) when those must follow an in-app locale switch instead.

A `{name}` token is a placeholder Reactor replaces with its value. It is plain substitution, not ICU MessageFormat, so translations need no escaping. When the active `LocaleProvider` pseudo-localizes, built-in strings are pseudo-localized too: each template once, before its placeholders are filled, so composed strings don't pseudo-localize a piece twice.

## Properties

### `Defaults`

Every key in [`ReactorStringKeys`](ReactorStringKeys.md) with its English default.

```csharp
public static IReadOnlyDictionary<string, string> Defaults  // get
```

### `Resolver`

Optional app override, consulted first for every built-in string. It receives the key and the active locale, and returns the text to show, or `null` (or empty) to fall through to the resource provider and then the English default.

```csharp
public static Func<string, string, string?>? Resolver  // get, set
```

**Remarks**

Called on the UI thread from render and accessibility paths, so keep it fast and free of side effects. An exception it throws is logged and treated as `null`. Its result gets the same placeholder substitution and pseudo-localization as a `.resw` value.

## Methods

### `Format`

#### `Format(string, ReadOnlySpan<(string Name, string Value)>)`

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

#### `Format(string, IntlAccessor, ReadOnlySpan<(string Name, string Value)>)`

Resolves `key` against `intl`'s locale and resources and replaces each `{name}` placeholder with its value.

```csharp
public static string Format(string key, IntlAccessor intl, params ReadOnlySpan<(string Name, string Value)> args)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |
| `intl` | [`IntlAccessor`](IntlAccessor.md) |  |
| `args` | `ReadOnlySpan<(string Name, string Value)>` |  |

### `Get`

#### `Get(string)`

Resolves `key` against the active locale, without substituting its placeholders. Returns `key` itself for an unknown key.

```csharp
public static string Get(string key)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |

#### `Get(string, IntlAccessor)`

Resolves `key` against `intl`'s locale and resources, without substituting its placeholders. Returns `key` itself for an unknown key.

```csharp
public static string Get(string key, IntlAccessor intl)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |
| `intl` | [`IntlAccessor`](IntlAccessor.md) |  |

#### `Get(string, string)`

Resolves a key that isn't one of Reactor's, in the same order as a built-in key, with `englishDefault` as the last resort. Lets a control library give its own end-user strings the same `Reactor.resw` and [`ReactorStrings.Resolver`](#resolver) route; the docking subsystem resolves its `Docking.*` keys this way.

```csharp
public static string Get(string key, string englishDefault)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |
| `englishDefault` | `string` |  |

## Fields

### `ResourceNamespace`

The [`IStringResourceProvider`](IStringResourceProvider.md) namespace Reactor reads its strings from: `"Reactor"`, which [`ReswResourceProvider`](ReswResourceProvider.md) maps to `Reactor.resw`.

```csharp
public const string ResourceNamespace = "Reactor"
```
