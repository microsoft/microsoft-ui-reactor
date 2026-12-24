---
title: "A11yFixSuggestion"
description: "Tells an AI agent exactly which modifier to add and what value to use."
---

```csharp
public record A11yFixSuggestion
```

Namespace: `Microsoft.UI.Reactor.Core`.

**Learn more:** [Accessibility](/microsoft-ui-reactor/0.1.0-preview.19/guides/accessibility)

## Constructors [#constructors]

### `A11yFixSuggestion` [#a11yfixsuggestion_1]

```csharp
public A11yFixSuggestion()
```

## Properties [#properties]

### `CodeSnippet` [#codesnippet]

Example code snippet (e.g., ".AutomationName(\\"...\\")").

```csharp
public string? CodeSnippet  // get, init
```

### `Modifier` [#modifier]

The Reactor modifier method name (e.g., "AutomationName").

```csharp
public required string Modifier  // get, init
```

### `SuggestedValue` [#suggestedvalue]

A suggested value, or null if the agent must infer from context.

```csharp
public string? SuggestedValue  // get, init
```
