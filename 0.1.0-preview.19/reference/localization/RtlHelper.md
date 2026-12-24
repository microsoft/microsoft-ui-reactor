---
title: "RtlHelper"
description: "Determines text direction for a locale based on CLDR data."
---

```csharp
public static class RtlHelper
```

Namespace: `Microsoft.UI.Reactor.Localization`.

**Learn more:** [Localization](/microsoft-ui-reactor/0.1.0-preview.19/guides/localization)

## Methods [#methods]

### `IsRtlLocale` [#isrtllocale]

Returns true if the given locale uses right-to-left script. Handles bare language codes ("ar"), full BCP 47 tags ("ar-SA"), tags with an explicit script subtag ("pa-Arab-PK" is RTL, "ha-Latn-NG" and "sd-Deva-IN" are LTR), and regions whose usual script differs from the language's ("pa-PK" and "uz-AF" are RTL).

```csharp
public static bool IsRtlLocale(string locale)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `locale` | `string` |  |
