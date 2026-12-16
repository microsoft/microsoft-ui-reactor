---
title: "Layout"
description: "Reactor provides a small set of layout primitives that compose to build any screen structure. Every layout element accepts children and optional spacing."
---

Every Microsoft.UI.Reactor (Reactor) layout is a composition of single-responsibility panels —
you pick by *direction* (`HStack` for a row, `VStack` for a column),
*wrap behavior* (`WrapGrid` when items should flow into new rows), or
*grid axes* (`Grid` when you want explicit rows × columns). The panels
do not overlap each other's job: a `Stack` is for one axis, a `Grid` is
for two, a `Canvas` is for absolute coordinates, and a `FlexPanel` (see
[flex-layout](/microsoft-ui-reactor/main/guides/flex-layout)) is for the CSS-Flexbox feature set
including `flex-grow`, `flex-shrink`, and `flex-basis`. The reason this
matters: the right panel keeps the layout cost linear in the child
count. The wrong panel — say, a `VStack` of `HStack`s where a `Grid`
would do — forces every nested measure-and-arrange pass through
multiple panels' code paths, which both costs more and reads worse.
Start with `VStack` for a screen's top-level scaffold; switch to `Grid`
the moment you have row-and-column alignment; switch to
[`FlexRow`/`FlexColumn`](/microsoft-ui-reactor/main/guides/flex-layout) when you need ratio-based
sizing or multi-line wrapping with gaps.

> **WinUI reference:** For the full property surface and design guidance, see [Layout](https://learn.microsoft.com/en-us/windows/apps/design/layout/).

## Decision table [#decision-table]

| Shape | Panel | Why |
|---|---|---|
| Items in one direction | `VStack(spacing, children)` / `HStack(spacing, children)` | Single-axis stacking with built-in spacing. |
| Items in rows × columns | `Grid(columns, rows, children)` | Two-axis with explicit track sizing (`Auto`, `Star`, `Px`). |
| Items that should wrap | `WrapGrid(maxRowsOrColumns, children)` | Auto-flow after a row fills. |
| Items that need ratio sizing or multi-line wrap with gaps | `FlexRow(...)` / `FlexColumn(...)` (see [flex-layout](/microsoft-ui-reactor/main/guides/flex-layout)) | CSS-Flexbox semantics: grow/shrink/basis. |
| Absolute positioning | `Canvas(children)` | Free-form `Canvas.SetLeft` / `SetTop`. |
| Visual container | `Border(child)` / `Card(child)` | Background, corner radius, padding around a single child. |
| Overflow handling | `ScrollView(child)` | Wraps anything that may exceed its allotted space. |
| Collapsible group | `Expander(header, content)` | Header that toggles its content panel. |
| Content baked at an explicit size (charts, `D3Canvas` drawings) that should fill its slot | `FitParent((w, h) => ...)` | Rebuilds the content at the slot's size — see [FitParent](#fitparent-size-baked-content). |

## VStack and HStack [#vstack-and-hstack]

The two most common layouts. VStack stacks children vertically, HStack
horizontally. The first argument is the pixel spacing between children:

```csharp
class StackDemo : Component
{
    public override Element Render()
    {
        return VStack(16,
            SubHeading("VStack and HStack"),
            VStack(4,
                TextBlock("VStack: items top to bottom"),
                TextBlock("Item A"), TextBlock("Item B"), TextBlock("Item C")
            ),
            HStack(8,
                TextBlock("HStack:"),
                Button("One"), Button("Two"), Button("Three")
            )
        );
    }
}
```

![VStack and HStack](/microsoft-ui-reactor/main/images/layout/vstack-hstack.png)

`VStack(16, ...)` puts 16 pixels between each child, top to bottom.
`HStack(8, ...)` puts 8 pixels between each child, left to right. Omit
the spacing argument for zero spacing: `VStack(child1, child2)`.

Nest them freely — an HStack inside a VStack, VStacks inside HStacks,
as deep as you need. **But the moment you find yourself nesting more
than two deep, reach for `Grid` instead** (see
[Common Mistakes](#common-mistakes) for why).

## Grid [#grid]

For row-and-column layouts, use `Grid`. Define columns and rows with
`GridSize` helpers, then place children with the `.Grid()` modifier:

```csharp
class GridDemo : Component
{
    public override Element Render()
    {
        return VStack(8,
            SubHeading("Grid"),
            Grid(
                columns: [GridSize.Px(120), GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto, GridSize.Auto],
                TextBlock("Label").Bold().Grid(row: 0, column: 0),
                TextBox("", _ => { }, placeholderText: "Input...")
                    .AutomationName("Input")
                    .Grid(row: 0, column: 1),
                Button("Go").Grid(row: 0, column: 2),
                TextBlock("Status").Grid(row: 1, column: 0),
                TextBlock("Ready").Foreground(Theme.Accent)
                    .Grid(row: 1, column: 1, columnSpan: 2)
            ).Height(80)
        );
    }
}
```

![Grid layout](/microsoft-ui-reactor/main/images/layout/grid-layout.png)

| Helper | Meaning |
|--------|---------|
| `GridSize.Px(200)` | Fixed 200 pixels |
| `GridSize.Star()` | Proportional — fills available space (weight 1) |
| `GridSize.Star(2)` | Proportional — twice the space of `GridSize.Star()` |
| `GridSize.Auto` | Sizes to content |

Place children with `.Grid(row: 0, column: 1)`. Use `columnSpan` or
`rowSpan` to span multiple cells: `.Grid(row: 1, column: 0, columnSpan: 2)`.

> The former `Grid(["120", "1*", "Auto"], ...)` string-form overload was
> removed — use the typed helpers (`GridSize.Px(120)` / `GridSize.Star(1)` /
> `GridSize.Auto`), which catch typos at compile time.

## Card [#card]

`Card(child)` wraps any element in the canonical WinUI card chrome — 8px
corner radius, 16px padding, theme-aware background and 1px stroke. Use
it instead of hand-rolling a
`Border(...).Background(Theme.CardBackground).WithBorder(...)` pipeline:

```csharp
class CardDemo : Component
{
    public override Element Render()
    {
        return VStack(12,
            SubHeading("Card"),
            Card(
                VStack(8,
                    TextBlock("Recent activity").SemiBold(),
                    TextBlock("3 new messages, 2 mentions")
                        .Foreground(Theme.SecondaryText)
                )
            ).Width(240)
        );
    }
}
```

![Card chrome around a summary block](/microsoft-ui-reactor/main/images/layout/card.png)

Override any preset by chaining further fluents:
`Card(child).Padding(24).CornerRadius(16)`. The background and stroke
resolve through `ThemeRef`, so light/dark/contrast switches re-paint
without code changes — see [styling](/microsoft-ui-reactor/main/guides/styling).

## Type-Ramp Factories [#type-ramp-factories]

For headings and body copy that match the WinUI type ramp, use the
named factories instead of repeating `.FontSize(...).Bold()` chains:

```csharp
class TypeRampDemo : Component
{
    public override Element Render()
    {
        return VStack(8,
            Title("Quarterly results"),
            Subtitle("Q3 2026 highlights"),
            BodyLarge("Revenue grew 18% year over year."),
            BodyStrong("Net income reached an all-time high."),
            Body("Full breakdown on the following pages.")
        ).Padding(24);
    }
}
```

![WinUI type ramp: Title / Subtitle / BodyLarge / BodyStrong / Body](/microsoft-ui-reactor/main/images/layout/type-ramp.png)

| Factory | WinUI style |
|---------|-------------|
| `Display(text)` | `DisplayTextBlockStyle` — 68px Semibold |
| `TitleLarge(text)` | `TitleLargeTextBlockStyle` — 40px Semibold |
| `Title(text)` | `TitleTextBlockStyle` — 28px Semibold |
| `Subtitle(text)` | `SubtitleTextBlockStyle` — 20px Semibold |
| `BodyLarge(text)` | `BodyLargeTextBlockStyle` — 18px regular |
| `BodyStrong(text)` | `BodyStrongTextBlockStyle` — 14px Semibold |
| `Body(text)` | `BodyTextBlockStyle` — 14px regular |

`Display` and `TitleLarge` sit above the range the screenshot shows; reserve
`Display` for a hero banner (at most one per page) and `TitleLarge` for a
primary title on a feature or landing page.

These are factories (not fluents) by design — see
[spec 039](https://github.com/microsoft/microsoft-ui-reactor/blob/main/docs/specs/039-property-and-event-scrub.md) §17.6. Layer
further modifiers on the result (`Title("…").Foreground(Theme.Accent)`)
when you need to deviate.

## ScrollView and Border [#scrollview-and-border]

`ScrollView` wraps content that might overflow. `Border` adds a visual
container with background, corner radius, and padding:

```csharp
class ScrollBorderDemo : Component
{
    public override Element Render()
    {
        return VStack(8,
            SubHeading("ScrollView and Border"),
            Border(
                ScrollView(
                    VStack(4,
                        ForEach(
                            Enumerable.Range(1, 20),
                            i => TextBlock($"Scrollable item {i}").WithKey(i.ToString()))
                    ).Padding(8)
                ).Height(120)
            ).CornerRadius(4).Background(Theme.CardBackground)
        );
    }
}
```

![ScrollView and Border](/microsoft-ui-reactor/main/images/layout/scrollview-border.png)

`ScrollView` takes a single child element. Wrap a `VStack` to scroll a
vertical list. `Border` is purely visual — it renders a rounded
rectangle behind its child and is useful for cards, panels, and
grouping.

**For long lists, prefer [`VirtualList`](/microsoft-ui-reactor/main/controls/collections) over
`ScrollView(VStack(...))`.** A `ScrollView` lays out every child even
when off-screen, which is fast for ≤100 items and visibly slow above
~500; `VirtualList` materializes only the items in view.

## Expander and Canvas [#expander-and-canvas]

`Expander` shows a header and collapses/expands its content on click.
`Canvas` positions children at absolute coordinates:

```csharp
class ExpanderCanvasDemo : Component
{
    public override Element Render()
    {
        return VStack(12,
            SubHeading("Expander"),
            Expander("Click to expand", VStack(8,
                TextBlock("Hidden content revealed!"),
                TextBlock("Expanders are great for optional details.")
            )),
            SubHeading("Canvas"),
            Border(
                Canvas(
                    TextBlock("Top-left").Set(c => {
                        Microsoft.UI.Xaml.Controls.Canvas.SetLeft((UIElement)c, 10);
                        Microsoft.UI.Xaml.Controls.Canvas.SetTop((UIElement)c, 10);
                    }),
                    TextBlock("Center").Set(c => {
                        Microsoft.UI.Xaml.Controls.Canvas.SetLeft((UIElement)c, 120);
                        Microsoft.UI.Xaml.Controls.Canvas.SetTop((UIElement)c, 40);
                    })
                ).Height(90).Width(300)
            ).Background(Theme.CardBackground).CornerRadius(4)
        );
    }
}
```

![Expander and Canvas](/microsoft-ui-reactor/main/images/layout/expander-canvas.png)

`Expander(header, content)` handles the expand/collapse state
internally. Pass `isExpanded: true` to start expanded, or use
`onExpandedChanged` to track the state yourself.

Use `.HeaderContent(element)` for a composed header. Its `Element?` record property
is also named `HeaderContent`; a non-null value overrides the string `Header`.
Reactor mounts this child into the native control's `Header` property and reconciles
its subtree normally. Setting `HeaderContent` back to `null` restores the string
header. The native `HeaderTemplate` is a separate `DataTemplate` property.

`Canvas` positions children using the `.Set()` modifier to call
`Canvas.SetLeft` and `Canvas.SetTop`. Use it for overlays, diagrams, or
any layout that doesn't follow a stack or grid pattern.

### Migration: `Expander.HeaderTemplate` renamed to `HeaderContent` [#migration-expanderheadertemplate-renamed-to-headercontent]

**Breaking change:** the old Element-valued `HeaderTemplate` property and fluent
method have been removed. Rename both call styles:

| Previous API | Replacement |
| --- | --- |
| `.HeaderTemplate(headerElement)` | `.HeaderContent(headerElement)` |
| `with { HeaderTemplate = headerElement }` | `with { HeaderContent = headerElement }` |

Update direct property reads to `.HeaderContent` as well. The value remains an
`Element?`, with the same string-fallback and child-lifecycle behavior; no template
conversion is needed. This is a source and binary breaking change: recompile
consumers that referenced the old API. Native `.Set(c => c.HeaderTemplate = template)`
calls still refer to WinUI's `DataTemplate` property and should retain their name.

## Responsive Layout [#responsive-layout]

Switch between layouts based on window width. Use a state toggle or
[`UseBreakpoint`](/microsoft-ui-reactor/main/guides/hooks) to swap between HStack and VStack:

```csharp
class ResponsiveDemo : Component
{
    public override Element Render()
    {
        var (wide, setWide) = UseState(true);

        var content = new Element[]
        {
            Border(TextBlock("Panel A").Padding(16))
                .Background(Theme.SystemNeutralBackground).CornerRadius(4),
            Border(TextBlock("Panel B").Padding(16))
                .Background(Theme.SystemCautionBackground).CornerRadius(4),
            Border(TextBlock("Panel C").Padding(16))
                .Background(Theme.SystemSuccessBackground).CornerRadius(4),
        };

        return VStack(8,
            SubHeading("Responsive Layout"),
            HStack(8,
                TextBlock("Simulate wide screen:"),
                ToggleSwitch(wide, setWide).AutomationName("Simulate wide screen")
            ),
            If(wide,
                () => HStack(12, content),
                () => VStack(8, content))
        );
    }
}
```

![Responsive layout](/microsoft-ui-reactor/main/images/layout/responsive.png)

For real responsive layouts, use [`UseBreakpoint`](/microsoft-ui-reactor/main/guides/hooks)
`(minWidth)` (or `(window, minWidth)` for an explicit host window), which returns `true` when the window is at least
`minWidth` pixels wide. Pair it with `If()` to swap layouts:

<!-- ai:lock -->
```csharp
var wide = UseBreakpoint(800);
return If(wide,
    () => HStack(12, panelA, panelB),
    () => VStack(8, panelA, panelB));
```
<!-- /ai:lock -->

`UseWindowSize(window)` returns `(Width, Height)` if you need exact
dimensions for more granular control.

## FitParent — size-baked content [#fitparent-size-baked-content]

Most Reactor elements stretch to their slot on their own. Some content
can't: a chart, a `D3Canvas` drawing, or a hand-built shape path computes
its geometry from an explicit width and height when it is built, so
WinUI's stretch layout can only leave it the wrong size. `FitParent`
fills its parent and calls your builder with the slot's size in DIPs:

```csharp
FlexColumn(
    TextBlock("Throughput").Bold(),
    FitParent((w, h) => BuildSparkline(samples, w, h))   // your size-baked builder
        .Flex(grow: 1, basis: 0)
).Height(200)   // a finite height for the column, so the grow child gets one too
```

`render` only ever receives finite sizes greater than zero. It runs again
whenever the committed size changes, and on every render of the
enclosing component. The first usable size commits straight away (you
see one empty placeholder frame). Later size changes are debounced: while
the user drags, the previous content is scaled uniformly about its centre
so it follows the drag, and it is rebuilt crisp at the final size once
the resize goes quiet. Changes of 0.5 DIP or less on both axes are
ignored.

**FitParent needs a finite size on both axes.** It gets one from a Flex
child with grow (`.Flex(grow: 1, basis: 0)`), a Grid `*` track, the
window root, or an explicit `.Width(n)`/`.Height(n)`. Its content sits in
a layer that reports a desired size of zero, so FitParent never sizes
itself from its content. Placed directly inside a `ScrollView` (or
`ScrollViewer`), it fills the viewport. On an **unsized** axis — as a
`VStack` child (unsized height, including a `VStack` inside a
`ScrollView`) or an `HStack` child (unsized width), or in a Grid `Auto`
track — it measures 0 on that axis and stays
an empty placeholder: `render` is never called. There is no loop and no
exception; the content is simply absent. Fix it by giving that axis a
size: `FitParent(...).Height(240)`, Flex grow, or a Grid `*` track. The
[`REACTOR_LAYOUT_001`](/microsoft-ui-reactor/main/tools/analyzers#reactor_layout_001) analyzer flags a
FitParent passed directly to a `VStack` or `HStack` with no size on that axis.

**Modifiers land on the wrapper, not on the content.** FitParent renders
two nested `Border`s. Modifiers you chain on the returned element
(`.Width`, `.Height`, `.Margin`, `.Flex`, `.Grid`, `.OnSizeChanged`,
`.WithKey`) apply to the outer wrapper; FitParent's own inner host fills that
wrapper and does the resize tracking, so the two never collide. That
makes `FitParent(...).Width(800)` mean "the slot is 800 wide", and
`render` is called with `w == 800`. At steady state the content is not
clipped, so anything it draws outside `w × h` overflows exactly as it
would without FitParent. While the host no longer matches the committed
size and nothing is scaling the content (a pending resize with
`ScaleDuringResize = false`, or a host that shrank to zero), FitParent
clips the old content to the host so it can't draw over its neighbours.
FitParent's state follows ordinary positional/key identity. Unkeyed
siblings are matched by position, so after a reorder each slot keeps its
own committed size and the content that moved into it renders at that
size straight away. Give each one a `.WithKey(...)` to move the state
with the content instead.

**Options.** Pass a `FitParentOptions` as the second argument:

```csharp
FitParent(
    (w, h) => BuildHeatmap(cells, w, h),
    new FitParentOptions
    {
        Debounce = TimeSpan.FromMilliseconds(250),
        ScaleDuringResize = false,
        ScopedResize = true,
    })
    .Height(200)
```

| Option | Default | Effect |
|--------|---------|--------|
| `Debounce` | 150 ms | Quiet period after the last size change before the rebuild. Clamped to `[0, 10 s]` (values above 10 s become 10 s; nothing throws). `<= TimeSpan.Zero` commits every usable change immediately, with no transient scale. |
| `Throttle` | `TimeSpan.Zero` (off) | Also rebuild during a continuous resize, about once per `Throttle`, counted from when the resize started or the previous rebuild finished. The content is scaled in between, and the latest size lands within one window of the drag stopping. Clamped to `[0, 10 s]`. It needs a positive `Debounce` (a zero debounce already commits every change, so it is ignored); a throttle longer than the debounce only matters for a drag that never pauses for the debounce. |
| `ScaleDuringResize` | `true` | Scale the previous content about its centre while a rebuild is pending. `false` shows the old content unscaled, clipped to the host, until the commit. |
| `ScopedResize` | `false` | Allow a resize to reuse the surrounding page instead of rendering it again. |

**What a resize rebuilds.** By default, a commit requests a root render.
That runs the enclosing components, even a `Memo`, and can rebuild unrelated
function components on the page. Requests can batch into one pass.

Set `ScopedResize = true` when the builder can use the last rendered inputs
and the new size without running the page's render code or effects again.
This includes the first usable size. Reactor can then follow the existing
tree down to the FitParent and rebuild its content. A normal state update,
another FitParent committing in the same batch, or a resource refresh still
requests a normal page render. Keep the debounce for expensive charts:
scoping avoids rebuilding the page, not the chart itself. Read the size from
the builder's `w` and `h` arguments, not from a local the page computed from
`ActualWidth` or `ActualHeight`, which keeps its old value on a scoped resize.
The [`REACTOR_LAYOUT_002`](/microsoft-ui-reactor/main/tools/analyzers#reactor_layout_002) analyzer suggests
this.

To follow a continuous drag, keep a positive `Debounce` and set `Throttle`
to, for example, 50 ms. This limits how often the chart rebuilds, whether
or not you enable `ScopedResize`.

### When to use Viewbox instead [#when-to-use-viewbox-instead]

`Viewbox(child)` scales a fixed-size child to fit its slot. It costs
nothing — no re-render, no rebuild — but it scales *everything*: stroke
widths, font sizes, and point markers grow and shrink with the container,
and the aspect ratio is preserved. Prefer `Viewbox` for icons, logos, and
decorative drawings where that is acceptable. Use `FitParent` when the
content should be laid out again at the new size — axes that gain ticks,
text that stays 12 px, lines that stay 2 px wide.

## Alignment and Sizing [#alignment-and-sizing]

Every element supports sizing and alignment modifiers:

<!-- ai:lock -->
```csharp
class AlignmentSizingDemo : Component
{
    public override Element Render() => VStack(8,
        SubHeading("Alignment and sizing"),

        TextBlock("Centered").HAlign(HorizontalAlignment.Center),
        Border(TextBlock("Fixed width"))
            .Width(200).Height(40)
            .Background(Theme.ControlFillSecondary),

        VStack(8,
            TextBlock("Item A"),
            TextBlock("Item B")
        ).Margin(24).Padding(16).Background(Theme.ControlFillSecondary)
    );
}
```
<!-- /ai:lock -->

| Modifier | Effect |
|----------|--------|
| `.Width(n)` | Fixed width in pixels |
| `.Height(n)` | Fixed height in pixels |
| `.Margin(n)` / `.Margin(thickness)` | Outer spacing — uniform `n`, or per-side via `Thickness` |
| `.Padding(n)` / `.Padding(thickness)` | Inner spacing — uniform `n`, or per-side via `Thickness` |
| `.HAlign(alignment)` | Horizontal alignment (Left, Center, Right, Stretch) |
| `.VAlign(alignment)` | Vertical alignment (Top, Center, Bottom, Stretch) |
| `.HorizontalContentAlignment(alignment)` | Horizontal child/content alignment inside a Control |
| `.VerticalContentAlignment(alignment)` | Vertical child/content alignment inside a Control |

Use the content-alignment fluents when the control itself should stretch,
but its child content also needs an explicit placement contract. A common
case is a full-width button whose inner row should also stretch:

<!-- ai:lock -->
```csharp
class ContentAlignmentDemo : Component
{
    public override Element Render() => VStack(8,
        SubHeading("Content alignment"),

        // The Button stretches to fill the row, and its inner content
        // stretches too — without HorizontalContentAlignment the label
        // would stay centered in an otherwise full-width button.
        Button(TextBlock("Open"), () => { })
            .AutomationName("Open")
            .HAlign(HorizontalAlignment.Stretch)
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
    ).Width(320);
}
```
<!-- /ai:lock -->

See [modifier-system](/microsoft-ui-reactor/main/how-it-works/modifier-system) for how these chain
internally.

> **Caveat:** `Grid` panels with `*` (star) sizing measure their children twice on
> the first layout pass — once with `Available = Infinity` to determine
> the natural content size, and once with `Available = ActualWidth` to
> resolve the star tracks. The double pass is fast for ≤100 children and
> visible above ~500. For large
> lists rendered into a star-sized cell, wrap the content in
> [`VirtualList`](/microsoft-ui-reactor/main/controls/collections) or `LazyVStack` so the panel only
> materializes the visible window; the host star track measures the
> viewport size once. Fixed (`Px`) and `Auto` tracks do not pay the
> double-measure cost.

## Patterns [#patterns]

### App-shell scaffold [#app-shell-scaffold]

The canonical admin-style app shell — title bar, sidebar, main content,
status bar. One `Grid` declaration; one measure-and-arrange pass:

```csharp
// App shell scaffold: title bar + sidebar + content using a single Grid
// declaration. The two-column / three-row layout is the canonical
// shape for an admin-style app and replaces hand-rolled nested
// HStacks/VStacks.
class AppShellExample : Component
{
    public override Element Render()
    {
        return Grid(
            columns: [GridSize.Px(220), GridSize.Star()],
            rows:    [GridSize.Px(44),  GridSize.Star(), GridSize.Px(28)],
            // Top bar — spans both columns.
            Border(TextBlock("My App").Bold().Padding(12))
                .Background(Theme.LayerFill)
                .Grid(row: 0, column: 0, columnSpan: 2),
            // Sidebar.
            Border(VStack(4,
                    TextBlock("Dashboard"),
                    TextBlock("Reports"),
                    TextBlock("Settings"))
                .Padding(12))
                .Background(Theme.CardBackground)
                .Grid(row: 1, column: 0),
            // Main content.
            ScrollView(VStack(8,
                    Title("Welcome"),
                    Body("Stack -> Grid for the shell, VStack inside the panes.")))
                .Padding(16)
                .Grid(row: 1, column: 1),
            // Status bar.
            TextBlock("Ready").Padding(6)
                .Grid(row: 2, column: 0, columnSpan: 2)
        ).Width(560).Height(360);
    }
}
```

![App shell with title bar, sidebar, content, and status bar](/microsoft-ui-reactor/main/images/layout/app-shell.png)

A naive version with nested `HStack`/`VStack` panels works but couples
the rows to the column widths — resizing the sidebar requires editing
every row that intersects it. The `Grid` keeps the axes independent.

### Auto-grid [#auto-grid]

A photo gallery, a tile dashboard, a chip cloud — anything that should
flow into rows as the container width allows — uses `WrapGrid`:

```csharp
// Auto-grid: WrapGrid wraps a sequence of items into columns once a
// row fills, no manual row/column placement. Picks "max 4 per row".
class AutoGridExample : Component
{
    public override Element Render()
    {
        return WrapGrid(maxRowsOrColumns: 4,
            children: Enumerable.Range(1, 11)
                .Select(i =>
                    Border(TextBlock($"Tile {i}").Padding(12))
                        .Background(Theme.CardBackground)
                        .CornerRadius(6)
                        .Width(110).Height(60))
                .Cast<Element?>()
                .ToArray()
        );
    }
}
```

![WrapGrid auto-flowing 11 tiles into 4-column rows](/microsoft-ui-reactor/main/images/layout/auto-grid.png)

`maxRowsOrColumns` caps the major axis; the panel wraps once that
count is reached. For content that should wrap by available pixel
width (rather than item count), use [`FlexRow(...)`](/microsoft-ui-reactor/main/guides/flex-layout)
with `Wrap = FlexWrap.Wrap`.

### Responsive switcher [#responsive-switcher]

The minimum responsive recipe — different shape at narrow vs. wide:

```csharp
// Responsive switcher: the same content renders as HStack at wide
// widths, VStack when the window narrows past 480px. UseBreakpoint is
// the canonical hook for this pattern.
class ResponsiveSwitcherExample : Component
{
    public override Element Render()
    {
        var (simulated, setSimulated) = UseState(true);  // toy demo without a window handle

        var panels = new Element[]
        {
            Border(TextBlock("Panel A").Padding(16))
                .Background(Theme.CardBackground).CornerRadius(4),
            Border(TextBlock("Panel B").Padding(16))
                .Background(Theme.CardBackground).CornerRadius(4),
            Border(TextBlock("Panel C").Padding(16))
                .Background(Theme.CardBackground).CornerRadius(4),
        };

        return VStack(8,
            HStack(8,
                TextBlock("Simulate wide window:"),
                ToggleSwitch(simulated, setSimulated).AutomationName("Simulate wide window")),
            If(simulated,
                () => HStack(12, panels),
                () => VStack(8, panels))
        ).Padding(24);
    }
}
```

![Responsive switcher between HStack and VStack](/microsoft-ui-reactor/main/images/layout/responsive-switcher.png)

The same `panels` array drops into either container. The real
production version reads `UseBreakpoint(window, 480)` rather than a
manual toggle — see the [Responsive Layout](#responsive-layout) section
above.

## Common Mistakes [#common-mistakes]

### Nesting deep stack hierarchies where Grid would suffice [#nesting-deep-stack-hierarchies-where-grid-would-suffice]

```csharp
// BAD — deeply nested VStack/HStack hierarchies obscure intent and
// produce a layout cost that Grid would absorb in one measure pass.
class DontDeepStack : Component
{
    public override Element Render()
    {
        return HStack(8,
            VStack(4,
                TextBlock("Label").Bold(),
                TextBlock("Sublabel").Foreground(Theme.SecondaryText)),
            VStack(0,
                HStack(4, TextBlock("First:"), TextBlock("Value 1")),
                HStack(4, TextBlock("Second:"), TextBlock("Value 2")),
                HStack(4, TextBlock("Third:"), TextBlock("Value 3")))
        ).Padding(24);
    }
}
```

Three levels of `HStack`/`VStack` to lay out a label-value list is
harder to read than the row × column shape it really is. The same
shape as a `Grid`:

```csharp
// GOOD — same shape as a 2-column Grid. Labels in column 0 are auto-
// sized to their content; column 1 stretches.
class DoGridForForms : Component
{
    public override Element Render()
    {
        return Grid(
            columns: [GridSize.Auto, GridSize.Star()],
            rows:    [GridSize.Auto, GridSize.Auto, GridSize.Auto],
            TextBlock("First:").Margin(4).Grid(row: 0, column: 0),
            TextBlock("Value 1").Margin(4).Grid(row: 0, column: 1),
            TextBlock("Second:").Margin(4).Grid(row: 1, column: 0),
            TextBlock("Value 2").Margin(4).Grid(row: 1, column: 1),
            TextBlock("Third:").Margin(4).Grid(row: 2, column: 0),
            TextBlock("Value 3").Margin(4).Grid(row: 2, column: 1)
        ).Padding(24).Width(300);
    }
}
```

![Two-column Auto/Star Grid form](/microsoft-ui-reactor/main/images/layout/do-grid-for-forms.png)

The `Auto` column hugs the label width; the `Star` column stretches.
Adding a row is one declaration. The nested-Stack version requires
re-indenting every sibling. As a rule: **if any two items in your
layout need to align across rows or columns, use `Grid`.**

### Missing `*` sizing in templates that should fill [#missing-sizing-in-templates-that-should-fill]

```csharp
// Don't:
Grid(
    columns: [GridSize.Px(220), GridSize.Auto],   // content column is auto-sized
    rows: [GridSize.Star()],
    Sidebar(), Content())  // Content shrinks to its intrinsic width
```

`Auto` is "measure my content and use that"; `Star` is "take what's
left". A main-content cell that should fill the remaining horizontal
space must declare `GridSize.Star()` — otherwise it shrinks to its
intrinsic size and the surrounding empty cell appears. The
analyzer's `REACTOR_GRID_001` (when enabled) flags the common
"unused column" symptom.

### Mixing Flex and Stack on the same axis [#mixing-flex-and-stack-on-the-same-axis]

```csharp
// Don't:
FlexRow(
    HStack(8, leftA, leftB),    // Stack inside Flex on the same axis
    HStack(8, rightA, rightB)
)
```

`FlexRow`/`FlexColumn` (backed by `FlexPanel`) and `Stack` both lay out
along an axis, but the flex panel applies CSS-Flexbox semantics
(`flex-grow`, `flex-shrink`, `flex-basis`) and `Stack` applies a simpler
"give every child its natural size with fixed gaps" rule. Mixing them on
the same axis means the outer flex panel's grow/shrink calculations
operate on opaque `Stack` measurements — predictable enough for trivial
cases, surprising for anything dynamic. Pick one per axis. See
[flex-layout](/microsoft-ui-reactor/main/guides/flex-layout) for when each shape is right.

### `HStack`/`VStack` in a `Grid` `Auto` track collapses to nothing [#hstackvstack-in-a-grid-auto-track-collapses-to-nothing]

```csharp
// Don't:
Grid(
    columns: [GridSize.Auto, GridSize.Star()],
    rows: [GridSize.Star()],
    HStack(SaveButton(), CancelButton()).Grid(column: 0))  // row vanishes — measures 0×0
```

A `Grid` `Auto` track measures its content with **infinite** available
space on that axis. A `StackPanel` (`HStack`/`VStack`) measures its
children sequentially and accumulates their desired size — so any child
that relies on *stretch* sizing reports `0`, the stack accumulates `0`,
and the whole column (or row) silently collapses to `0×0`. The action
row just disappears with no error.

Wrapping the stack in a `Border` does **not** help — the `Border` sizes
to its `0`-sized child. The real fixes are:

- Use a `Star` track (`GridSize.Star()`) so the cell hands the stack a
  finite width to stretch into, **or**
- Set an explicit `.Width(...)` (for `HStack`) / `.Height(...)` (for
  `VStack`) — or a `.MinWidth(...)` / `.MinHeight(...)` — on the stack, **or**
- Give the stack's children explicit (or minimum) sizes so they don't
  depend on stretch.

```csharp
// Do:
Grid(
    columns: [GridSize.Star(), GridSize.Star()],   // Star, not Auto
    rows: [GridSize.Star()],
    HStack(SaveButton(), CancelButton()).Grid(column: 0, columnSpan: 2));
```

Reactor surfaces this footgun at debug time: when
`ReactorFeatureFlags.WarnLayoutFootguns` is set (always on in `DEBUG`
builds), the reconciler emits a one-time warning naming the offending
stack and its `Auto` track so you don't have to bisect the collapse.

### FitParent inside an unsized VStack [#fitparent-inside-an-unsized-vstack]

```csharp
// Don't:
ScrollView(VStack(16,
    TextBlock("Revenue"),
    FitParent((w, h) => BuildSparkline(samples, w, h))))   // never renders
```

A `VStack` measures its children with **infinite** height and arranges
them at their desired height, so FitParent gets no height to fit — even
when the `VStack` itself sits in a `ScrollView`. It does not loop or throw: it
measures 0 on that axis, stays an empty placeholder, and never calls
`render`, so the content silently disappears. There is no runtime warning
for this case, but the [`REACTOR_LAYOUT_001`](/microsoft-ui-reactor/main/tools/analyzers#reactor_layout_001)
analyzer flags a FitParent passed directly to the stack. Give the unsized axis a size:

```csharp
// Do:
ScrollView(VStack(16,
    TextBlock("Revenue"),
    FitParent((w, h) => BuildSparkline(samples, w, h)).Height(240)))
```

A FitParent placed *directly* inside a `ScrollView` (no stack in between)
is different: the scroller arranges it at the viewport size, so it renders
once at that size and fills the viewport.

The same applies to a horizontal `HStack` (give it `.Width(n)`) and to a
Grid `Auto` track (use a `*` track instead). Inside a `FlexRow`/`FlexColumn`,
`.Flex(grow: 1, basis: 0)` hands it the remaining space — see
[FitParent](#fitparent-size-baked-content).

## Tips [#tips]

**Start with VStack.** Most screens are a vertical stack of sections.
Add `HStack` for side-by-side content within those sections; reach for
`Grid` when two items need to align across rows or columns.

**Use Grid for forms.** A two-column grid with
`[GridSize.Auto, GridSize.Star()]` columns gives you aligned labels on
the left and stretching inputs on the right — see the
[do-grid-for-forms snippet](#common-mistakes).

**Wrap long content in ScrollView; use VirtualList past ~500 items.**
A `ScrollView(VStack(...))` lays out every child even when off-screen.
[`VirtualList`](/microsoft-ui-reactor/main/controls/collections) materializes only the visible window.

**Prefer spacing over margin.** `VStack(12, ...)` gives consistent
spacing between children. Adding `.Margin(12)` to each child
individually is harder to maintain and creates double-spacing at
boundaries.

**Use Card over hand-rolled Border for grouping.** `Card(content)` is
8px corner radius, 16px padding, theme-aware background, and a 1px
stroke — the canonical WinUI surface. Reach for `Border` only when you
need a non-card chrome (a colored accent, a single-side border, a
non-standard radius).

## Next Steps [#next-steps]

- **[Hooks](/microsoft-ui-reactor/main/guides/hooks)** — Previous: `UseState`, `UseMemo`, and the rest of the hook surface
- **[Flex Layout](/microsoft-ui-reactor/main/guides/flex-layout)** — Next: `FlexRow`/`FlexColumn` for grow/shrink/basis and multi-line wrap with gaps
- **[Styling and Theming](/microsoft-ui-reactor/main/guides/styling)** — Apply colors, typography, and themes to your layouts
- **[Collections](/microsoft-ui-reactor/main/controls/collections)** — `VirtualList` for large data sets that overflow `ScrollView`
- **[Forms and Input](/microsoft-ui-reactor/main/controls/forms)** — Build data entry forms with text fields, checkboxes, and validation
- **[Modifier System](/microsoft-ui-reactor/main/how-it-works/modifier-system)** — How `.Width()`, `.Margin()`, and friends chain internally
