# MarkdownAdmonition

A GitHub-style alert (`> [!NOTE]`, `[!TIP]`, `[!IMPORTANT]`, `[!WARNING]`, `[!CAUTION]`) passed to [`MarkdownOptions.Admonition`](MarkdownOptions.md#admonition).

```csharp
public sealed record MarkdownAdmonition
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

**Learn more:** [Text and Media](../../text-and-media.md)

## Constructors

### `MarkdownAdmonition`

```csharp
public MarkdownAdmonition()
```

## Properties

### `Content`

The rendered body blocks (paragraphs, lists, code, nested quotes) without the header or border. Wrap it in custom chrome to restyle the alert.

```csharp
public required Element Content  // get, init
```

### `DefaultElement`

The element Reactor renders when no override is supplied.

```csharp
public required Element DefaultElement  // get, init
```

### `Title`

The title shown in the header, resolved through [`ReactorStrings`](../localization/ReactorStrings.md) from the `Markdown.Alert.*` keys, so it follows the app's translations (English default, for example `"Warning"`).

```csharp
public required string Title  // get, init
```

### `Type`

Which alert marker opened the block.

```csharp
public required MarkdownAdmonitionType Type  // get, init
```
