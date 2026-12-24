---
title: "Parser block and span details"
description: "Details the Markdown parser passes for each block and span."
---

**Learn more:** [Text and Media](/microsoft-ui-reactor/0.1.0-preview.19/controls/text-and-media)

## `MarkdownAttribute` [#markdownattribute]

String attribute used for propagating strings within detail structures (e.g. link titles, code info strings). May contain mixed substring types.

```csharp
public readonly struct MarkdownAttribute
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Constructors [#constructors]

#### `MarkdownAttribute` [#markdownattribute_1]

```csharp
public MarkdownAttribute(string? text, MarkdownTextType[] substrTypes, int[] substrOffsets)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `text` | `string?` |  |
| `substrTypes` | [`MarkdownTextType[]`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#markdowntexttype) |  |
| `substrOffsets` | `int[]` |  |

### Methods [#methods]

#### `Simple` [#simple]

Creates a simple attribute with a single normal-text substring.

```csharp
public static MarkdownAttribute Simple(string? text)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `text` | `string?` |  |

### Fields [#fields]

#### `SubstrOffsets` [#substroffsets]

```csharp
public readonly int[] SubstrOffsets
```

#### `SubstrTypes` [#substrtypes]

```csharp
public readonly MarkdownTextType[] SubstrTypes
```

#### `Text` [#text]

```csharp
public readonly string? Text
```

## `MarkdownBlockAdmonitionDetail` [#markdownblockadmonitiondetail]

Detailed info for [`MarkdownBlockType.Admonition`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_2).

```csharp
public struct MarkdownBlockAdmonitionDetail
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields [#fields_1]

#### `Type` [#type]

Which alert marker opened the block.

```csharp
public MarkdownAdmonitionType Type
```

## `MarkdownBlockCodeDetail` [#markdownblockcodedetail]

Detailed info for [`MarkdownBlockType.Code`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_2).

```csharp
public struct MarkdownBlockCodeDetail
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields [#fields_2]

#### `FenceChar` [#fencechar]

The character used for fenced code block; or '\\0' for indented code block.

```csharp
public char FenceChar
```

#### `Info` [#info]

```csharp
public MarkdownAttribute Info
```

#### `Lang` [#lang]

```csharp
public MarkdownAttribute Lang
```

## `MarkdownBlockHDetail` [#markdownblockhdetail]

Detailed info for [`MarkdownBlockType.H`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_2).

```csharp
public struct MarkdownBlockHDetail
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields [#fields_3]

#### `Level` [#level]

Header level (1-6).

```csharp
public int Level
```

## `MarkdownBlockLiDetail` [#markdownblocklidetail]

Detailed info for [`MarkdownBlockType.Li`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_2).

```csharp
public struct MarkdownBlockLiDetail
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields [#fields_4]

#### `IsTask` [#istask]

True if this is a task list item (requires [`MarkdownParserFlags.TaskLists`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_3)).

```csharp
public bool IsTask
```

#### `TaskMark` [#taskmark]

If IsTask, one of 'x', 'X' or ' '.

```csharp
public char TaskMark
```

#### `TaskMarkOffset` [#taskmarkoffset]

If IsTask, offset in input of the char between '\[' and '\]'.

```csharp
public int TaskMarkOffset
```

## `MarkdownBlockOlDetail` [#markdownblockoldetail]

Detailed info for [`MarkdownBlockType.Ol`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_2).

```csharp
public struct MarkdownBlockOlDetail
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields [#fields_5]

#### `IsTight` [#istight]

True if tight list, false if loose.

```csharp
public bool IsTight
```

#### `MarkDelimiter` [#markdelimiter]

Character delimiting the item marks, e.g. '.' or ')'.

```csharp
public char MarkDelimiter
```

#### `Start` [#start]

Start index of the ordered list.

```csharp
public int Start
```

## `MarkdownBlockTableDetail` [#markdownblocktabledetail]

Detailed info for [`MarkdownBlockType.Table`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_2).

```csharp
public struct MarkdownBlockTableDetail
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields [#fields_6]

#### `BodyRowCount` [#bodyrowcount]

Count of rows in the table body.

```csharp
public int BodyRowCount
```

#### `ColCount` [#colcount]

Count of columns in the table.

```csharp
public int ColCount
```

#### `HeadRowCount` [#headrowcount]

Count of rows in the table header (currently always 1).

```csharp
public int HeadRowCount
```

## `MarkdownBlockTdDetail` [#markdownblocktddetail]

Detailed info for [`MarkdownBlockType.Th`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_2) and [`MarkdownBlockType.Td`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_2).

```csharp
public struct MarkdownBlockTdDetail
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields [#fields_7]

#### `Align` [#align]

```csharp
public MarkdownAlign Align
```

## `MarkdownBlockUlDetail` [#markdownblockuldetail]

Detailed info for [`MarkdownBlockType.Ul`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_2).

```csharp
public struct MarkdownBlockUlDetail
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields [#fields_8]

#### `IsTight` [#istight_1]

True if tight list, false if loose.

```csharp
public bool IsTight
```

#### `Mark` [#mark]

Item bullet character in Markdown source, e.g. '-', '+', '\*'.

```csharp
public char Mark
```

## `MarkdownSpanADetail` [#markdownspanadetail]

Detailed info for [`MarkdownSpanType.A`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_4).

```csharp
public struct MarkdownSpanADetail
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields [#fields_9]

#### `Href` [#href]

```csharp
public MarkdownAttribute Href
```

#### `IsAutolink` [#isautolink]

True if this is an autolink.

```csharp
public bool IsAutolink
```

#### `Title` [#title]

```csharp
public MarkdownAttribute Title
```

## `MarkdownSpanImgDetail` [#markdownspanimgdetail]

Detailed info for [`MarkdownSpanType.Img`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_4).

```csharp
public struct MarkdownSpanImgDetail
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields [#fields_10]

#### `Src` [#src]

```csharp
public MarkdownAttribute Src
```

#### `Title` [#title_1]

```csharp
public MarkdownAttribute Title
```

## `MarkdownSpanWikiLinkDetail` [#markdownspanwikilinkdetail]

Detailed info for [`MarkdownSpanType.WikiLink`](/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums#values_4).

```csharp
public struct MarkdownSpanWikiLinkDetail
```

Namespace: `Microsoft.UI.Reactor.Markdown`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields [#fields_11]

#### `Target` [#target]

```csharp
public MarkdownAttribute Target
```
