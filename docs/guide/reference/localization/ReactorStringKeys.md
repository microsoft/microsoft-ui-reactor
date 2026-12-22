# ReactorStringKeys

Keys for the strings Reactor itself renders into an app: placeholder and error text, default button and command labels, validation messages, and the names and announcements read by screen readers. Each constant's documentation shows its English default.

```csharp
public static class ReactorStringKeys
```

Namespace: `Microsoft.UI.Reactor.Localization`.

**Learn more:** [Localization](../../localization.md)

## Remarks

Override a key per locale by adding it to `Strings/<locale>/Reactor.resw` (the [`ReactorStrings.ResourceNamespace`](ReactorStrings.md#resourcenamespace) namespace of the active [`IStringResourceProvider`](IStringResourceProvider.md)), or for every locale through [`ReactorStrings.Resolver`](ReactorStrings.md#resolver). [`ReactorStrings.Defaults`](ReactorStrings.md#defaults) lists every key with its English default.

A `{name}` token in a default is a placeholder Reactor fills in. Keep the same tokens in a translation; you can move them. A key that takes `{chartType}` (a resolved `Chart.Type.*` string) also takes `{chartTypeLower}`, the same text lowercased. Docking strings have their own keys on `Microsoft.UI.Reactor.Docking.DockingStringKeys` and resolve the same way.

## Fields

### `AutoSuggestEmpty`

"No results found."

```csharp
public const string AutoSuggestEmpty = "AutoSuggest.Empty"
```

### `AutoSuggestError`

"Search failed. Please try again."

```csharp
public const string AutoSuggestError = "AutoSuggest.Error"
```

### `ChartAnnounceBrush`

"Selected points \{start\} through \{end\} of \{total\}"

```csharp
public const string ChartAnnounceBrush = "Chart.Announce.Brush"
```

### `ChartAnnounceDataUpdate`

"Data updated: \{seriesCount\} series, \{pointCount\} points"

```csharp
public const string ChartAnnounceDataUpdate = "Chart.Announce.DataUpdate"
```

### `ChartAnnounceFilter`

"Showing \{visible\} of \{total\} series"

```csharp
public const string ChartAnnounceFilter = "Chart.Announce.Filter"
```

### `ChartAnnounceMovedToPoint`

"Moved to point \{index\} of \{total\} in \\"\{series\}\\""

```csharp
public const string ChartAnnounceMovedToPoint = "Chart.Announce.MovedToPoint"
```

### `ChartAnnounceNoDataInRange`

"No data in selected range."

```csharp
public const string ChartAnnounceNoDataInRange = "Chart.Announce.NoDataInRange"
```

### `ChartAnnouncePan`

"Viewing range \{min\} to \{max\}"

```csharp
public const string ChartAnnouncePan = "Chart.Announce.Pan"
```

### `ChartAnnounceSeriesHidden`

"Series \\"\{series\}\\" hidden"

```csharp
public const string ChartAnnounceSeriesHidden = "Chart.Announce.SeriesHidden"
```

### `ChartAnnounceSeriesNoPoints`

"Series \\"\{series\}\\" has no visible data points"

```csharp
public const string ChartAnnounceSeriesNoPoints = "Chart.Announce.SeriesNoPoints"
```

### `ChartAnnounceSeriesShown`

"Series \\"\{series\}\\" shown"

```csharp
public const string ChartAnnounceSeriesShown = "Chart.Announce.SeriesShown"
```

### `ChartAnnounceShowingChart`

"Showing chart"

```csharp
public const string ChartAnnounceShowingChart = "Chart.Announce.ShowingChart"
```

### `ChartAnnounceShowingDataTable`

"Showing data table"

```csharp
public const string ChartAnnounceShowingDataTable = "Chart.Announce.ShowingDataTable"
```

### `ChartAnnounceZoom`

"Zoomed to \{zoom\}"

```csharp
public const string ChartAnnounceZoom = "Chart.Announce.Zoom"
```

### `ChartAxisLabeled`

"\{axis\}: \{label\}"

```csharp
public const string ChartAxisLabeled = "Chart.Axis.Labeled"
```

### `ChartAxisX`

"X axis"

```csharp
public const string ChartAxisX = "Chart.Axis.X"
```

### `ChartAxisY`

"Y axis"

```csharp
public const string ChartAxisY = "Chart.Axis.Y"
```

### `ChartDefaultSeriesName`

"Series 1". The name of an unnamed line, bar or area series.

```csharp
public const string ChartDefaultSeriesName = "Chart.DefaultSeriesName"
```

### `ChartForceEdgeDescription`

"\{source\} to \{target\}, weight \{weight\}"

```csharp
public const string ChartForceEdgeDescription = "Chart.ForceEdgeDescription"
```

### `ChartForceEdgeSeriesName`

"Edges". The name of a force graph's series.

```csharp
public const string ChartForceEdgeSeriesName = "Chart.ForceEdgeSeriesName"
```

### `ChartItemStatus`

"\{seriesCount\} series, \{pointCount\} points"

```csharp
public const string ChartItemStatus = "Chart.ItemStatus"
```

### `ChartItemStatusWithUnits`

"\{status\} (\{units\})"

```csharp
public const string ChartItemStatusWithUnits = "Chart.ItemStatusWithUnits"
```

### `ChartNameEmpty`

"Empty \{chartTypeLower\} chart"

```csharp
public const string ChartNameEmpty = "Chart.Name.Empty"
```

### `ChartNameManySeries`

"\{chartType\} chart with \{seriesCount\} series"

```csharp
public const string ChartNameManySeries = "Chart.Name.ManySeries"
```

### `ChartNameOneSeries`

"\{chartType\} chart with 1 series"

```csharp
public const string ChartNameOneSeries = "Chart.Name.OneSeries"
```

### `ChartNodeName`

"Node \{index\}"

```csharp
public const string ChartNodeName = "Chart.NodeName"
```

### `ChartPieItemStatus`

"1 series, \{sliceCount\} slices"

```csharp
public const string ChartPieItemStatus = "Chart.PieItemStatus"
```

### `ChartPieSeriesName`

"Slices". The name of a pie chart's series.

```csharp
public const string ChartPieSeriesName = "Chart.PieSeriesName"
```

### `ChartPieSliceName`

"Slice \{index\}"

```csharp
public const string ChartPieSliceName = "Chart.PieSliceName"
```

### `ChartPlotArea`

"Plot area". The accessible name of an untitled chart's plot area.

```csharp
public const string ChartPlotArea = "Chart.PlotArea"
```

### `ChartPointFallbackName`

"Point \{index\}"

```csharp
public const string ChartPointFallbackName = "Chart.Point.FallbackName"
```

### `ChartPointName`

"\{series\}, \{x\}: \{y\}"

```csharp
public const string ChartPointName = "Chart.Point.Name"
```

### `ChartPointNameWithPosition`

"\{series\}, \{x\}: \{y\}, point \{index\} of \{total\}"

```csharp
public const string ChartPointNameWithPosition = "Chart.Point.NameWithPosition"
```

### `ChartSummaryAxisRange`

"\{label\}: \{min\} to \{max\}"

```csharp
public const string ChartSummaryAxisRange = "Chart.Summary.AxisRange"
```

### `ChartSummaryAxisRangeWithUnits`

"\{label\}: \{min\} \{units\} to \{max\} \{units\}"

```csharp
public const string ChartSummaryAxisRangeWithUnits = "Chart.Summary.AxisRangeWithUnits"
```

### `ChartSummaryEmpty`

"Empty \{chartTypeLower\} chart."

```csharp
public const string ChartSummaryEmpty = "Chart.Summary.Empty"
```

### `ChartSummaryOutlier`

"\{series\} point \{index\} (\{value\})"

```csharp
public const string ChartSummaryOutlier = "Chart.Summary.Outlier"
```

### `ChartSummaryOutliers`

"Outliers: \{outliers\}."

```csharp
public const string ChartSummaryOutliers = "Chart.Summary.Outliers"
```

### `ChartSummaryOverview`

"\{chartType\} chart, \{seriesCount\} series, \{points\}."

```csharp
public const string ChartSummaryOverview = "Chart.Summary.Overview"
```

### `ChartSummaryPoints`

"\{count\} points"

```csharp
public const string ChartSummaryPoints = "Chart.Summary.Points"
```

### `ChartSummaryPointsEach`

"\{count\} points each"

```csharp
public const string ChartSummaryPointsEach = "Chart.Summary.PointsEach"
```

### `ChartSummaryPointsTotal`

"\{count\} points total"

```csharp
public const string ChartSummaryPointsTotal = "Chart.Summary.PointsTotal"
```

### `ChartSummarySeriesStats`

"\{series\}: min \{min\}, max \{max\}."

```csharp
public const string ChartSummarySeriesStats = "Chart.Summary.SeriesStats"
```

### `ChartSummarySeriesStatsWithTrend`

"\{series\}: min \{min\}, max \{max\}, \{trend\}."

```csharp
public const string ChartSummarySeriesStatsWithTrend = "Chart.Summary.SeriesStatsWithTrend"
```

### `ChartSummaryTrendDecreasing`

"decreasing"

```csharp
public const string ChartSummaryTrendDecreasing = "Chart.Summary.TrendDecreasing"
```

### `ChartSummaryTrendIncreasing`

"increasing"

```csharp
public const string ChartSummaryTrendIncreasing = "Chart.Summary.TrendIncreasing"
```

### `ChartTreeSeriesName`

"Nodes". The name of a tree chart's series.

```csharp
public const string ChartTreeSeriesName = "Chart.TreeSeriesName"
```

### `ChartTypeArea`

"Area"

```csharp
public const string ChartTypeArea = "Chart.Type.Area"
```

### `ChartTypeBar`

"Bar"

```csharp
public const string ChartTypeBar = "Chart.Type.Bar"
```

### `ChartTypeChart`

"Chart". The type name of a chart that reports none.

```csharp
public const string ChartTypeChart = "Chart.Type.Chart"
```

### `ChartTypeForceGraph`

"Force graph"

```csharp
public const string ChartTypeForceGraph = "Chart.Type.ForceGraph"
```

### `ChartTypeLine`

"Line"

```csharp
public const string ChartTypeLine = "Chart.Type.Line"
```

### `ChartTypePie`

"Pie"

```csharp
public const string ChartTypePie = "Chart.Type.Pie"
```

### `ChartTypeTree`

"Tree"

```csharp
public const string ChartTypeTree = "Chart.Type.Tree"
```

### `CommandBackward`

"Backward".

```csharp
public const string CommandBackward = "StandardCommand.Backward"
```

### `CommandClose`

"Close".

```csharp
public const string CommandClose = "StandardCommand.Close"
```

### `CommandCopy`

"Copy".

```csharp
public const string CommandCopy = "StandardCommand.Copy"
```

### `CommandCut`

"Cut".

```csharp
public const string CommandCut = "StandardCommand.Cut"
```

### `CommandDelete`

"Delete".

```csharp
public const string CommandDelete = "StandardCommand.Delete"
```

### `CommandForward`

"Forward".

```csharp
public const string CommandForward = "StandardCommand.Forward"
```

### `CommandOpen`

"Open".

```csharp
public const string CommandOpen = "StandardCommand.Open"
```

### `CommandPaste`

"Paste".

```csharp
public const string CommandPaste = "StandardCommand.Paste"
```

### `CommandPause`

"Pause".

```csharp
public const string CommandPause = "StandardCommand.Pause"
```

### `CommandPlay`

"Play".

```csharp
public const string CommandPlay = "StandardCommand.Play"
```

### `CommandRedo`

"Redo".

```csharp
public const string CommandRedo = "StandardCommand.Redo"
```

### `CommandSave`

"Save".

```csharp
public const string CommandSave = "StandardCommand.Save"
```

### `CommandSelectAll`

"Select all".

```csharp
public const string CommandSelectAll = "StandardCommand.SelectAll"
```

### `CommandShare`

"Share".

```csharp
public const string CommandShare = "StandardCommand.Share"
```

### `CommandStop`

"Stop".

```csharp
public const string CommandStop = "StandardCommand.Stop"
```

### `CommandUndo`

"Undo".

```csharp
public const string CommandUndo = "StandardCommand.Undo"
```

### `ContentDialogPrimaryButton`

"OK". The default `ContentDialog` primary button text.

```csharp
public const string ContentDialogPrimaryButton = "ContentDialog.PrimaryButton"
```

### `DataGridCancel`

"Cancel". The row-edit cancel button.

```csharp
public const string DataGridCancel = "DataGrid.Cancel"
```

### `DataGridDismiss`

"Dismiss". Closes a failed-commit error bar.

```csharp
public const string DataGridDismiss = "DataGrid.Dismiss"
```

### `DataGridEdit`

"Edit". The row-edit button.

```csharp
public const string DataGridEdit = "DataGrid.Edit"
```

### `DataGridEmpty`

"No data to display"

```csharp
public const string DataGridEmpty = "DataGrid.Empty"
```

### `DataGridItemCount`

"\{count\} items"

```csharp
public const string DataGridItemCount = "DataGrid.ItemCount"
```

### `DataGridLoadFailed`

"Failed to load data"

```csharp
public const string DataGridLoadFailed = "DataGrid.LoadFailed"
```

### `DataGridLoading`

"Loading..."

```csharp
public const string DataGridLoading = "DataGrid.Loading"
```

### `DataGridSave`

"Save". The row-edit commit button.

```csharp
public const string DataGridSave = "DataGrid.Save"
```

### `ErrorFallbackDetailHeader`

"Render error: \{type\}: \{message\}". Heads the detailed fallback Reactor shows for a render error when the app installs no render-error handler and details are shown (a Debug build or an attached debugger).

```csharp
public const string ErrorFallbackDetailHeader = "ErrorFallback.DetailHeader"
```

### `ErrorFallbackSafeMessage`

"Something went wrong." Shown in place of a render error when exception details are hidden (a Release build without a debugger) or the app's render-error handler itself fails.

```csharp
public const string ErrorFallbackSafeMessage = "ErrorFallback.SafeMessage"
```

### `MarkdownAlertCaution`

"Caution". The title of a `> [!CAUTION]` alert in `Markdown(...)`.

```csharp
public const string MarkdownAlertCaution = "Markdown.Alert.Caution"
```

### `MarkdownAlertImportant`

"Important". The title of a `> [!IMPORTANT]` alert in `Markdown(...)`.

```csharp
public const string MarkdownAlertImportant = "Markdown.Alert.Important"
```

### `MarkdownAlertNote`

"Note". The title of a `> [!NOTE]` alert in `Markdown(...)`.

```csharp
public const string MarkdownAlertNote = "Markdown.Alert.Note"
```

### `MarkdownAlertTip`

"Tip". The title of a `> [!TIP]` alert in `Markdown(...)`.

```csharp
public const string MarkdownAlertTip = "Markdown.Alert.Tip"
```

### `MarkdownAlertWarning`

"Warning". The title of a `> [!WARNING]` alert in `Markdown(...)`.

```csharp
public const string MarkdownAlertWarning = "Markdown.Alert.Warning"
```

### `PropertyGridAddItem`

"Add \{name\} item"

```csharp
public const string PropertyGridAddItem = "PropertyGrid.AddItem"
```

### `PropertyGridArrayHeader`

"\{name\} (\{count\})". The header of an array property.

```csharp
public const string PropertyGridArrayHeader = "PropertyGrid.ArrayHeader"
```

### `PropertyGridArrayItemValue`

"Value". The label of an array item's row.

```csharp
public const string PropertyGridArrayItemValue = "PropertyGrid.ArrayItemValue"
```

### `PropertyGridEditorName`

"Editor: \{name\}"

```csharp
public const string PropertyGridEditorName = "PropertyGrid.EditorName"
```

### `PropertyGridEmpty`

"No properties to display"

```csharp
public const string PropertyGridEmpty = "PropertyGrid.Empty"
```

### `PropertyGridExpandEditorName`

"Expand \{name\}"

```csharp
public const string PropertyGridExpandEditorName = "PropertyGrid.ExpandEditorName"
```

### `PropertyGridExpandEditorTooltip`

"Expand editor"

```csharp
public const string PropertyGridExpandEditorTooltip = "PropertyGrid.ExpandEditorTooltip"
```

### `PropertyGridFilterPlaceholder`

"Filter properties..."

```csharp
public const string PropertyGridFilterPlaceholder = "PropertyGrid.FilterPlaceholder"
```

### `PropertyGridGeneralCategory`

"General". The header of the category for properties that declare none.

```csharp
public const string PropertyGridGeneralCategory = "PropertyGrid.GeneralCategory"
```

### `PropertyGridLabelName`

"Label: \{name\}"

```csharp
public const string PropertyGridLabelName = "PropertyGrid.LabelName"
```

### `PropertyGridMoveItemDown`

"Move item \{index\} down"

```csharp
public const string PropertyGridMoveItemDown = "PropertyGrid.MoveItemDown"
```

### `PropertyGridMoveItemUp`

"Move item \{index\} up"

```csharp
public const string PropertyGridMoveItemUp = "PropertyGrid.MoveItemUp"
```

### `PropertyGridRemoveItem`

"Remove item \{index\}"

```csharp
public const string PropertyGridRemoveItem = "PropertyGrid.RemoveItem"
```

### `SemanticPanelControlType`

"group". The control type a `Semantics(...)` panel without a role reports to screen readers.

```csharp
public const string SemanticPanelControlType = "SemanticPanel.ControlType"
```

### `ValidationEmail`

"Must be a valid email address."

```csharp
public const string ValidationEmail = "Validation.Email"
```

### `ValidationInvalidFormat`

"Invalid format."

```csharp
public const string ValidationInvalidFormat = "Validation.InvalidFormat"
```

### `ValidationMaxLength`

"Must be at most \{n\} characters."

```csharp
public const string ValidationMaxLength = "Validation.MaxLength"
```

### `ValidationMinLength`

"Must be at least \{n\} characters."

```csharp
public const string ValidationMinLength = "Validation.MinLength"
```

### `ValidationMustBeChecked`

"Must be checked."

```csharp
public const string ValidationMustBeChecked = "Validation.MustBeChecked"
```

### `ValidationRange`

"Must be between \{min\} and \{max\}."

```csharp
public const string ValidationRange = "Validation.Range"
```

### `ValidationRequired`

"This field is required."

```csharp
public const string ValidationRequired = "Validation.Required"
```

### `ValidationUrl`

"Must be a valid URL."

```csharp
public const string ValidationUrl = "Validation.Url"
```

### `ValidationValuesMustMatch`

"Values must match."

```csharp
public const string ValidationValuesMustMatch = "Validation.ValuesMustMatch"
```
