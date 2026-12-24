---
title: "AccessibilityScanner"
description: "Post-reconciliation accessibility scanner that walks the Reactor virtual element tree and produces structured diagnostics. Intended for DEBUG builds only — call via ReactorHostControl.EnableAccessibilityDiagnostics."
---

The scanner produces AI-agent-friendly JSON output: each diagnostic includes rich contextual clues (sibling texts, parent names, child content) so an AI agent can generate semantically correct fixes in a single pass without re-reading source code.

```csharp
public static class AccessibilityScanner
```

Namespace: `Microsoft.UI.Reactor.Core`.

**Learn more:** [Accessibility](/microsoft-ui-reactor/0.1.0-preview.19/guides/accessibility)

## Methods [#methods]

### `ExportJson` [#exportjson]

Exports diagnostics as structured JSON to the specified file path.

```csharp
public static void ExportJson(List<A11yDiagnostic> diagnostics, string filePath)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `diagnostics` | `List<A11yDiagnostic>` |  |
| `filePath` | `string` |  |

### `Scan` [#scan]

Scans the virtual element tree for accessibility issues. Returns a list of diagnostics, each with rich context for AI-agent consumption.

```csharp
public static List<A11yDiagnostic> Scan(Element root)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `root` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
