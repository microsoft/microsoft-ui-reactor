---
title: "Localization"
description: "Message keys, string resources, number and date formatting, and right-to-left helpers."
sidebar:
  label: "Overview"
---

**Learn more:** [Localization](/microsoft-ui-reactor/0.1.0-preview.19/guides/localization)

## Types [#types]

| Type | Description |
| --- | --- |
| [Enums](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/enums) | The enumerations in this category. |
| [`DateFormatOptions`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/DateFormatOptions) |  |
| [`IntlAccessor`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/IntlAccessor) | Provides locale-aware message formatting, number/date formatting, and text direction for the active locale. |
| [`IntlContexts`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/IntlContexts) | Context-based locale context. |
| [`IStringResourceProvider`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/IStringResourceProvider) | Abstracts string resource loading so that the localization system can be tested without MRT/ResourceLoader. |
| [`MessageCache`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/MessageCache) | Caches MessageFormatter instances per locale. |
| [`MessageKey`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/MessageKey) | Identifies a localizable message by namespace and key. |
| [`NumberFormatOptions`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/NumberFormatOptions) |  |
| [`PseudoLocalizer`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/PseudoLocalizer) | Transforms strings for pseudolocalization testing: - Replaces ASCII chars with accented equivalents - Wraps in \[!! ... !!\] markers - Pads ~30% longer to simulate text expansion - Preserves ICU syntax (\{variables\}, \{count, plural, ...\}) untouched |
| [`ReactorStringKeys`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReactorStringKeys) | Keys for the strings Reactor itself renders into an app: placeholder and error text, default button and command labels, validation messages, and the names and announcements read by screen readers. |
| [`ReactorStrings`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReactorStrings) | Resolves the strings Reactor itself renders into an app (see `ReactorStringKeys`), so an app can translate or reword them per locale. |
| [`ReswResourceProvider`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReswResourceProvider) | Production implementation of `IStringResourceProvider` that reads .resw files directly from disk as XML. |
| [`RtlHelper`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/RtlHelper) | Determines text direction for a locale based on CLDR data. |
