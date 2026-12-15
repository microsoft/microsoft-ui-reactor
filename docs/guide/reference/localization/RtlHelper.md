# RtlHelper

Determines text direction for a locale based on CLDR data.

```csharp
public static class RtlHelper
```

Namespace: `Microsoft.UI.Reactor.Localization`.

**Learn more:** [Localization](../../localization.md)

## Methods

### `IsRtlLocale`

Returns true if the given locale uses right-to-left script. Handles bare language codes ("ar"), full BCP 47 tags ("ar-SA"), and tags with an explicit script subtag ("pa-Arab-PK" is RTL, "ha-Latn-NG" and "sd-Deva-IN" are LTR).

```csharp
public static bool IsRtlLocale(string locale)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `locale` | `string` |  |
