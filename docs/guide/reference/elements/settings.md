# Elements: Settings cards

The Windows Community Toolkit's SettingsCard and SettingsExpander, from the Microsoft.UI.Reactor.Advanced package.

Element records are immutable descriptions of a control. You usually create them with a factory method and change them with modifiers.

**Learn more:** [Settings Cards](../../settings-cards.md)

## `SettingsCardElement`

A Windows 11 settings row (issue #1505): an optional icon, a header, an optional description and a control. It renders the Windows Community Toolkit's `SettingsCard`, so it has the Toolkit's look, states, narrow layout, keyboard and UI Automation behavior. Create it with [`SettingsCard`](../factories/settings.md#settingscard).

```csharp
public sealed record SettingsCardElement : Element
```

Namespace: `Microsoft.UI.Reactor.Advanced`. Package: `Microsoft.UI.Reactor.Advanced`. Inherits from [`Element`](Element.md).

**Created by:** [`SettingsCard`](../factories/settings.md#settingscard)

**Modifiers:** [`ActionIcon`](../modifiers/settings.md#actionicon), [`ActionIconToolTip`](../modifiers/settings.md#actionicontooltip), [`ActionIconVisible`](../modifiers/settings.md#actioniconvisible), [`Click`](../modifiers/shared-controls.md#click), [`ClickMode`](../modifiers/settings.md#clickmode), [`Command`](../modifiers/shared-controls.md#command), [`Content`](../modifiers/shared-controls.md#content), [`ContentAlignment`](../modifiers/settings.md#contentalignment), [`ContentTransitions`](../modifiers/animation.md#contenttransitions), [`Description`](../modifiers/shared-controls.md#description), [`DescriptionContent`](../modifiers/settings.md#descriptioncontent), [`Header`](../modifiers/shared-controls.md#header), [`HeaderContent`](../modifiers/shared-controls.md#headercontent), [`HeaderIcon`](../modifiers/settings.md#headericon), [`IsActionIconVisible`](../modifiers/settings.md#isactioniconvisible), [`IsClickEnabled`](../modifiers/settings.md#isclickenabled), [`Set`](../modifiers/native-properties.md#set)

| Property | Type | Description |
| --- | --- | --- |
| `ActionIcon` | [`IconData?`](../controls/icons.md#icondata) | Icon slot (mounts `Icon(data)` to `ReactorSettingsCard.ActionIcon`). |
| `ActionIconToolTip` | [`Optional<string>`](../components/Optional.md) | Maps `ReactorSettingsCard.ActionIconToolTip`. |
| `ClickMode` | `ClickMode?` | Maps `ReactorSettingsCard.ClickMode`. |
| `Command` | [`Command?`](../input/Command.md) | The Reactor command bound to this control, as with `Button(Command)`: a click runs it (an `OnClick` callback takes precedence), the control is disabled while it can't run, and its accelerator and access key are applied. |
| `Content` | [`Element?`](Element.md) | Single content child (maps `ReactorSettingsCard.Content`). |
| `ContentAlignment` | [`Optional<ContentAlignment>`](../components/Optional.md) | Maps `ReactorSettingsCard.ContentAlignment`. |
| `ContentTransitions` | `TransitionCollection?` | Maps `ReactorSettingsCard.ContentTransitions`. |
| `Description` | `string?` | Written to `ReactorSettingsCard.Description` by its element slot. |
| `DescriptionContent` | [`Element?`](Element.md) | Secondary element slot (mounts to `ReactorSettingsCard.Description`). |
| `Header` | `string?` | Written to `ReactorSettingsCard.Header` by its element slot. |
| `HeaderContent` | [`Element?`](Element.md) | Secondary element slot (mounts to `ReactorSettingsCard.Header`). |
| `HeaderIcon` | [`IconData?`](../controls/icons.md#icondata) | Icon slot (mounts `Icon(data)` to `ReactorSettingsCard.HeaderIcon`). |
| `IsActionIconVisible` | [`Optional<bool>`](../components/Optional.md) | Maps `ReactorSettingsCard.IsActionIconVisible`. |
| `IsClickEnabled` | [`Optional<bool>`](../components/Optional.md) | Maps `ReactorSettingsCard.IsClickEnabled`. When unset, `true` is written while `OnClick` or a `Command` with an action is set. |
| `OnClick` | `Action?` | Invoked on `ReactorSettingsCard.Click`. |

## `SettingsExpanderElement`

A settings card that expands to show more settings (issue #1505). It renders the Windows Community Toolkit's `SettingsExpander`. Create it with [`SettingsExpander`](../factories/settings.md#settingsexpander).

```csharp
public sealed record SettingsExpanderElement : Element
```

Namespace: `Microsoft.UI.Reactor.Advanced`. Package: `Microsoft.UI.Reactor.Advanced`. Inherits from [`Element`](Element.md).

**Created by:** [`SettingsExpander`](../factories/settings.md#settingsexpander)

**Modifiers:** [`Content`](../modifiers/shared-controls.md#content), [`Description`](../modifiers/shared-controls.md#description), [`DescriptionContent`](../modifiers/settings.md#descriptioncontent), [`Header`](../modifiers/shared-controls.md#header), [`HeaderContent`](../modifiers/shared-controls.md#headercontent), [`HeaderIcon`](../modifiers/settings.md#headericon), [`IsExpanded`](../modifiers/settings.md#isexpanded), [`IsExpandedChanged`](../modifiers/shared-controls.md#isexpandedchanged), [`ItemContainerStyleSelector`](../modifiers/settings.md#itemcontainerstyleselector), [`ItemTemplate`](../modifiers/settings.md#itemtemplate), [`ItemsFooter`](../modifiers/settings.md#itemsfooter), [`ItemsHeader`](../modifiers/settings.md#itemsheader), [`ItemsSource`](../modifiers/settings.md#itemssource)

| Property | Type | Description |
| --- | --- | --- |
| `Content` | [`Element?`](Element.md) | Written to `SettingsExpander.Content` by its element slot. |
| `Description` | `string?` | Written to `SettingsExpander.Description` by its element slot. |
| `DescriptionContent` | [`Element?`](Element.md) | Secondary element slot (mounts to `SettingsExpander.Description`). |
| `Header` | `string?` | Written to `SettingsExpander.Header` by its element slot. |
| `HeaderContent` | [`Element?`](Element.md) | Secondary element slot (mounts to `SettingsExpander.Header`). |
| `HeaderIcon` | [`IconData?`](../controls/icons.md#icondata) | Icon slot (mounts `Icon(data)` to `SettingsExpander.HeaderIcon`). |
| `IsExpanded` | [`Optional<bool>`](../components/Optional.md) | Controlled `SettingsExpander.IsExpanded` (Unset ⇒ control owns it; a value force-asserts). |
| `ItemContainerStyleSelector` | [`Optional<StyleSelector>`](../components/Optional.md) | Maps `SettingsExpander.ItemContainerStyleSelector`. |
| `ItemTemplate` | [`Optional<object>`](../components/Optional.md) | Maps `SettingsExpander.ItemTemplate`. |
| `Items` | `IReadOnlyList<object>` | Items populated into `SettingsExpander.Items` (strings pass through; `Element` items mount through the reconciler). |
| `ItemsFooter` | [`Element?`](Element.md) | Secondary element slot (mounts to `SettingsExpander.ItemsFooter`). |
| `ItemsHeader` | [`Element?`](Element.md) | Secondary element slot (mounts to `SettingsExpander.ItemsHeader`). |
| `ItemsSource` | [`Optional<object>`](../components/Optional.md) | Maps `SettingsExpander.ItemsSource`. |
| `OnIsExpandedChanged` | `Action<bool>?` | Invoked when the user changes `SettingsExpander.IsExpanded`. |
| `Setters` | `Action<SettingsExpander>[]` | Imperative escape hatch run after every Mount/Update. |

| Member | Description |
| --- | --- |
| `Set(Action<SettingsExpander>)` | Appends an action run against the live [`SettingsExpanderElement.SettingsExpander`](#settingsexpanderelement) after every Mount/Update (imperative escape hatch). Chainable. |
| `SettingsExpander(Element?, string?, string?, Optional<bool>, Action<bool>?, Optional<StyleSelector>, Optional<object>, Optional<object>, Element?, Element?, IconData?, Element?, Element?, object[])` | Creates a [`SettingsExpanderElement`](#settingsexpanderelement) (and guarantees the handler is registered). |
