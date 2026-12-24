---
title: "Overview"
description: "Build native Windows apps with WinUI, in plain C#."
---

Microsoft.UI.Reactor (Reactor) is a declarative, component-based framework for
building Windows desktop apps in C#. You write components. Each component has a
`Render()` method that returns a description of the UI for the current state.
When the state changes, Reactor updates the real WinUI controls on screen.
There is no XAML, no data binding and no view model to write.

## At a glance [#at-a-glance]

| Topic | What to know |
|---|---|
| **Language** | C# only. Layout, styling, state and logic all live in `.cs` files. |
| **UI model** | Declarative. `Render()` returns a tree of immutable element records, and Reactor keeps the screen in sync with it. |
| **State** | [Hooks](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks) such as `UseState`, `UseReducer` and `UseEffect`, called inside `Render()`. |
| **Output** | Real WinUI controls such as `Button`, `TextBox` and `NavigationView`. No web view and no custom renderer. |
| **Interop** | Host Reactor content in a XAML app, or XAML controls in a Reactor app. They share one visual tree. |
| **Runs on** | Windows 10 version 1809 or later, and Windows 11, with .NET 10. |
| **Status** | Public preview. The `Microsoft.UI.Reactor` package is on NuGet.org. |

## A first look [#a-first-look]

This is a complete component. It shows two lines of text:

```csharp
class HelloWorld : Component
{
    public override Element Render()
    {
        return VStack(12,
            TextBlock("Hello from Reactor!").FontSize(24).Bold(),
            TextBlock("No XAML. No data binding. Just C#.")
        ).Padding(24);
    }
}
```

![A window with the bold heading "Hello from Reactor!" above the line "No XAML. No data binding. Just C#."](/microsoft-ui-reactor/0.1.0-preview.19/images/readme/hello-world.png)

Add state with one hook call. `UseState(0)` returns the current value and a
setter. Each click calls the setter, and Reactor renders the component again
with the new value:

```csharp
class QuickCounter : Component
{
    public override Element Render()
    {
        var (count, setCount) = UseState(0);

        return HStack(8,
            Button("- 1", () => setCount(count - 1)),
            TextBlock($"{count}").FontSize(20).SemiBold().Width(40)
                .HAlign(HorizontalAlignment.Center),
            Button("+ 1", () => setCount(count + 1))
        ).Padding(24);
    }
}
```

![A counter: a "- 1" button, the number 0, and a "+ 1" button in one row](/microsoft-ui-reactor/0.1.0-preview.19/images/readme/counter.png)

Text styles and theme colors are built in:

```csharp
class StyledText : Component
{
    public override Element Render()
    {
        return VStack(8,
            Heading("Heading element"),
            SubHeading("SubHeading element"),
            TextBlock("Regular text with modifiers")
                .FontSize(14).Foreground(Theme.Accent),
            Caption("Caption for fine print")
        ).Padding(24);
    }
}
```

![Four lines of text in different styles: a heading, a subheading, accent-colored body text and a caption](/microsoft-ui-reactor/0.1.0-preview.19/images/readme/styled-text.png)

## How it works [#how-it-works]

![The Reactor render loop. Your component's Render method returns an element tree of immutable C# records. The reconciler compares it with the previous tree and mounts or updates real WinUI controls, patching only what changed. A user event calls a state setter, and Render runs again.](/microsoft-ui-reactor/0.1.0-preview.19/images/index/render-loop.svg)

1. You write [components](/microsoft-ui-reactor/0.1.0-preview.19/guides/components). A component's `Render()` returns an
   element tree, built from factory methods such as `VStack`, `TextBlock` and
   `Button`.
2. The reconciler compares the new tree with the previous one. It creates the
   WinUI controls on the first render, and after that it changes only the
   properties and children that differ.
3. A user event, such as a click, calls a state setter from a
   [hook](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks). Reactor calls `Render()` again, and the loop repeats.

You do not subscribe to property-changed events or update controls by hand.
[Architecture overview](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/architecture-overview) explains each part of the
runtime in detail.

## Who Reactor is for [#who-reactor-is-for]

- **C# developers who want a Windows desktop UI without XAML.** You stay in
  one language, with full IntelliSense, refactoring and compile-time checks.
- **Developers who know React, SwiftUI or Jetpack Compose.** Components, hooks
  and state that lives next to the render code work the way you expect.
- **XAML, WinUI and WPF developers who want less boilerplate.** You keep the
  same controls and runtime. See [Coming from XAML](/microsoft-ui-reactor/0.1.0-preview.19/get-started/xaml-developers).

Reactor does not replace XAML and MVVM. If those work well for your app, keep
using them. Reactor is another way to describe the same WinUI content.

## Why pick Reactor [#why-pick-reactor]

- **One language.** There is no markup file and no code-behind split. A
  component is a plain C# class that you can test, refactor and search like
  any other code.
- **The UI follows the state.** You describe what the screen should show. You
  do not write code that changes the screen step by step.
- **Native controls.** Your app uses real WinUI controls, with Fluent
  design, keyboard support and accessibility built in.
- **A fast inner loop.** `dotnet watch` applies code changes to the running
  app and keeps component state. Roslyn analyzers catch common mistakes as
  you type. See [Dev tooling](/microsoft-ui-reactor/0.1.0-preview.19/tools).

## Prefer Rust? [#prefer-rust]

The same idea is also being explored in Rust.
[windows-reactor](https://github.com/microsoft/windows-rs/blob/HEAD/docs/crates/windows-reactor.md)
is a declarative WinUI library in [windows-rs](https://github.com/microsoft/windows-rs),
the Rust for Windows project. Components own their state, controls send typed
messages back, and only the WinUI controls that changed are updated. It is a
separate library with its own model, available on
[crates.io](https://crates.io/crates/windows-reactor). These docs cover
Microsoft.UI.Reactor, the C# library.

## Tips [#tips]

**Try it in one file first.** A single `.cs` file with a few `#:` lines at the
top is a complete Reactor app. See
[One file, no project](/microsoft-ui-reactor/0.1.0-preview.19/get-started/install#one-file-no-project).

**Learn `UseState` first.** Most components need only `UseState` and plain
C#. Read [Hooks](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks) when you need effects, reducers or memoization.

**Keep components small.** Move each part of the UI into its own component
early. Small components are easier to read, test and reuse.

## Next Steps [#next-steps]

- **[Installation](/microsoft-ui-reactor/0.1.0-preview.19/get-started/install)**: set up your machine, create a project and
  run it.
- **[Your first app](/microsoft-ui-reactor/0.1.0-preview.19/get-started/first-app)**: build a counter, a list and a todo
  app, one step at a time.
- **[Thinking in Reactor](/microsoft-ui-reactor/0.1.0-preview.19/get-started/thinking-in-reactor)**: the mental model behind
  components, state and rendering.
- **[Coming from XAML](/microsoft-ui-reactor/0.1.0-preview.19/get-started/xaml-developers)**: map XAML, bindings and MVVM to
  Reactor.
- **[Guides](/microsoft-ui-reactor/0.1.0-preview.19/guides/components)**: components, hooks, layout, styling, navigation
  and more, starting with Components.
- **[Controls catalog](/microsoft-ui-reactor/0.1.0-preview.19/controls)**: every built-in control, with examples.
- **[Tools](/microsoft-ui-reactor/0.1.0-preview.19/tools)**: the `mur` CLI, hot reload, devtools and
  analyzers.
- **[API reference](/microsoft-ui-reactor/0.1.0-preview.19/reference)**: every hook, component, factory and
  modifier, generated from the source.
