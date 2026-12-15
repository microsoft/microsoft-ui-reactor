namespace Microsoft.UI.Reactor.Localization;

/// <summary>
/// Keys for the strings Reactor itself renders into an app: placeholder and error text,
/// default button and command labels, validation messages, and the names and announcements
/// read by screen readers. Each constant's documentation shows its English default.
/// </summary>
/// <remarks>
/// <para>
/// Override a key per locale by adding it to <c>Strings/&lt;locale&gt;/Reactor.resw</c>
/// (the <see cref="ReactorStrings.ResourceNamespace"/> namespace of the active
/// <see cref="IStringResourceProvider"/>), or for every locale through
/// <see cref="ReactorStrings.Resolver"/>. <see cref="ReactorStrings.Defaults"/> lists every key
/// with its English default.
/// </para>
/// <para>
/// A <c>{name}</c> token in a default is a placeholder Reactor fills in. Keep the same tokens
/// in a translation; you can move them. A key that takes <c>{chartType}</c> (a resolved
/// <c>Chart.Type.*</c> string) also takes <c>{chartTypeLower}</c>, the same text lowercased.
/// Docking strings have their own keys on
/// <c>Microsoft.UI.Reactor.Docking.DockingStringKeys</c> and resolve the same way.
/// </para>
/// </remarks>
public static class ReactorStringKeys
{
    // ── Render errors ────────────────────────────────────────────────

    /// <summary>"Something went wrong." Shown in place of a render error when exception details are hidden (a Release build without a debugger) or the app's render-error handler itself fails.</summary>
    public const string ErrorFallbackSafeMessage = "ErrorFallback.SafeMessage";

    /// <summary>"Render error: {type}: {message}". Heads the detailed fallback Reactor shows for a render error when the app installs no render-error handler and details are shown (a Debug build or an attached debugger).</summary>
    public const string ErrorFallbackDetailHeader = "ErrorFallback.DetailHeader";

    // ── ContentDialog ────────────────────────────────────────────────

    /// <summary>"OK". The default <c>ContentDialog</c> primary button text.</summary>
    public const string ContentDialogPrimaryButton = "ContentDialog.PrimaryButton";

    // ── Accessibility ────────────────────────────────────────────────

    /// <summary>"group". The control type a <c>Semantics(...)</c> panel without a role reports to screen readers.</summary>
    public const string SemanticPanelControlType = "SemanticPanel.ControlType";

    // ── StandardCommand labels ───────────────────────────────────────

    /// <summary>"Cut".</summary>
    public const string CommandCut = "StandardCommand.Cut";
    /// <summary>"Copy".</summary>
    public const string CommandCopy = "StandardCommand.Copy";
    /// <summary>"Paste".</summary>
    public const string CommandPaste = "StandardCommand.Paste";
    /// <summary>"Undo".</summary>
    public const string CommandUndo = "StandardCommand.Undo";
    /// <summary>"Redo".</summary>
    public const string CommandRedo = "StandardCommand.Redo";
    /// <summary>"Delete".</summary>
    public const string CommandDelete = "StandardCommand.Delete";
    /// <summary>"Select all".</summary>
    public const string CommandSelectAll = "StandardCommand.SelectAll";
    /// <summary>"Save".</summary>
    public const string CommandSave = "StandardCommand.Save";
    /// <summary>"Open".</summary>
    public const string CommandOpen = "StandardCommand.Open";
    /// <summary>"Close".</summary>
    public const string CommandClose = "StandardCommand.Close";
    /// <summary>"Share".</summary>
    public const string CommandShare = "StandardCommand.Share";
    /// <summary>"Play".</summary>
    public const string CommandPlay = "StandardCommand.Play";
    /// <summary>"Pause".</summary>
    public const string CommandPause = "StandardCommand.Pause";
    /// <summary>"Stop".</summary>
    public const string CommandStop = "StandardCommand.Stop";
    /// <summary>"Forward".</summary>
    public const string CommandForward = "StandardCommand.Forward";
    /// <summary>"Backward".</summary>
    public const string CommandBackward = "StandardCommand.Backward";

    // ── Built-in validators (Validate.*) ─────────────────────────────

    /// <summary>"This field is required."</summary>
    public const string ValidationRequired = "Validation.Required";
    /// <summary>"Must be at least {n} characters."</summary>
    public const string ValidationMinLength = "Validation.MinLength";
    /// <summary>"Must be at most {n} characters."</summary>
    public const string ValidationMaxLength = "Validation.MaxLength";
    /// <summary>"Must be between {min} and {max}."</summary>
    public const string ValidationRange = "Validation.Range";
    /// <summary>"Invalid format."</summary>
    public const string ValidationInvalidFormat = "Validation.InvalidFormat";
    /// <summary>"Must be a valid email address."</summary>
    public const string ValidationEmail = "Validation.Email";
    /// <summary>"Must be a valid URL."</summary>
    public const string ValidationUrl = "Validation.Url";
    /// <summary>"Must be checked."</summary>
    public const string ValidationMustBeChecked = "Validation.MustBeChecked";
    /// <summary>"Values must match."</summary>
    public const string ValidationValuesMustMatch = "Validation.ValuesMustMatch";

    // ── AutoSuggest ──────────────────────────────────────────────────

    /// <summary>"Search failed. Please try again."</summary>
    public const string AutoSuggestError = "AutoSuggest.Error";
    /// <summary>"No results found."</summary>
    public const string AutoSuggestEmpty = "AutoSuggest.Empty";

    // ── PropertyGrid ─────────────────────────────────────────────────

    /// <summary>"No properties to display"</summary>
    public const string PropertyGridEmpty = "PropertyGrid.Empty";
    /// <summary>"General". The header of the category for properties that declare none.</summary>
    public const string PropertyGridGeneralCategory = "PropertyGrid.GeneralCategory";
    /// <summary>"Filter properties..."</summary>
    public const string PropertyGridFilterPlaceholder = "PropertyGrid.FilterPlaceholder";
    /// <summary>"Expand editor"</summary>
    public const string PropertyGridExpandEditorTooltip = "PropertyGrid.ExpandEditorTooltip";
    /// <summary>"Expand {name}"</summary>
    public const string PropertyGridExpandEditorName = "PropertyGrid.ExpandEditorName";
    /// <summary>"Value". The label of an array item's row.</summary>
    public const string PropertyGridArrayItemValue = "PropertyGrid.ArrayItemValue";
    /// <summary>"Label: {name}"</summary>
    public const string PropertyGridLabelName = "PropertyGrid.LabelName";
    /// <summary>"Editor: {name}"</summary>
    public const string PropertyGridEditorName = "PropertyGrid.EditorName";
    /// <summary>"{name} ({count})". The header of an array property.</summary>
    public const string PropertyGridArrayHeader = "PropertyGrid.ArrayHeader";
    /// <summary>"Add {name} item"</summary>
    public const string PropertyGridAddItem = "PropertyGrid.AddItem";
    /// <summary>"Move item {index} up"</summary>
    public const string PropertyGridMoveItemUp = "PropertyGrid.MoveItemUp";
    /// <summary>"Move item {index} down"</summary>
    public const string PropertyGridMoveItemDown = "PropertyGrid.MoveItemDown";
    /// <summary>"Remove item {index}"</summary>
    public const string PropertyGridRemoveItem = "PropertyGrid.RemoveItem";

    // ── DataGrid (Microsoft.UI.Reactor.Advanced) ─────────────────────

    /// <summary>"Loading..."</summary>
    public const string DataGridLoading = "DataGrid.Loading";
    /// <summary>"No data to display"</summary>
    public const string DataGridEmpty = "DataGrid.Empty";
    /// <summary>"Failed to load data"</summary>
    public const string DataGridLoadFailed = "DataGrid.LoadFailed";
    /// <summary>"{count} items"</summary>
    public const string DataGridItemCount = "DataGrid.ItemCount";
    /// <summary>"Save". The row-edit commit button.</summary>
    public const string DataGridSave = "DataGrid.Save";
    /// <summary>"Cancel". The row-edit cancel button.</summary>
    public const string DataGridCancel = "DataGrid.Cancel";
    /// <summary>"Edit". The row-edit button.</summary>
    public const string DataGridEdit = "DataGrid.Edit";
    /// <summary>"Dismiss". Closes a failed-commit error bar.</summary>
    public const string DataGridDismiss = "DataGrid.Dismiss";

    // ── Charts (Microsoft.UI.Reactor.Advanced) ───────────────────────

    /// <summary>"Chart". The type name of a chart that reports none.</summary>
    public const string ChartTypeChart = "Chart.Type.Chart";
    /// <summary>"Line"</summary>
    public const string ChartTypeLine = "Chart.Type.Line";
    /// <summary>"Bar"</summary>
    public const string ChartTypeBar = "Chart.Type.Bar";
    /// <summary>"Area"</summary>
    public const string ChartTypeArea = "Chart.Type.Area";
    /// <summary>"Pie"</summary>
    public const string ChartTypePie = "Chart.Type.Pie";
    /// <summary>"Tree"</summary>
    public const string ChartTypeTree = "Chart.Type.Tree";
    /// <summary>"Force graph"</summary>
    public const string ChartTypeForceGraph = "Chart.Type.ForceGraph";
    /// <summary>"Plot area". The accessible name of an untitled chart's plot area.</summary>
    public const string ChartPlotArea = "Chart.PlotArea";
    /// <summary>"{seriesCount} series, {pointCount} points"</summary>
    public const string ChartItemStatus = "Chart.ItemStatus";
    /// <summary>"{status} ({units})"</summary>
    public const string ChartItemStatusWithUnits = "Chart.ItemStatusWithUnits";
    /// <summary>"1 series, {sliceCount} slices"</summary>
    public const string ChartPieItemStatus = "Chart.PieItemStatus";
    /// <summary>"Series 1". The name of an unnamed line, bar or area series.</summary>
    public const string ChartDefaultSeriesName = "Chart.DefaultSeriesName";
    /// <summary>"Slices". The name of a pie chart's series.</summary>
    public const string ChartPieSeriesName = "Chart.PieSeriesName";
    /// <summary>"Slice {index}"</summary>
    public const string ChartPieSliceName = "Chart.PieSliceName";
    /// <summary>"Nodes". The name of a tree chart's series.</summary>
    public const string ChartTreeSeriesName = "Chart.TreeSeriesName";
    /// <summary>"Node {index}"</summary>
    public const string ChartNodeName = "Chart.NodeName";
    /// <summary>"Edges". The name of a force graph's series.</summary>
    public const string ChartForceEdgeSeriesName = "Chart.ForceEdgeSeriesName";
    /// <summary>"{source} to {target}, weight {weight}"</summary>
    public const string ChartForceEdgeDescription = "Chart.ForceEdgeDescription";
    /// <summary>"Empty {chartTypeLower} chart"</summary>
    public const string ChartNameEmpty = "Chart.Name.Empty";
    /// <summary>"{chartType} chart with 1 series"</summary>
    public const string ChartNameOneSeries = "Chart.Name.OneSeries";
    /// <summary>"{chartType} chart with {seriesCount} series"</summary>
    public const string ChartNameManySeries = "Chart.Name.ManySeries";
    /// <summary>"Point {index}"</summary>
    public const string ChartPointFallbackName = "Chart.Point.FallbackName";
    /// <summary>"X axis"</summary>
    public const string ChartAxisX = "Chart.Axis.X";
    /// <summary>"Y axis"</summary>
    public const string ChartAxisY = "Chart.Axis.Y";
    /// <summary>"{axis}: {label}"</summary>
    public const string ChartAxisLabeled = "Chart.Axis.Labeled";
    /// <summary>"{series}, {x}: {y}"</summary>
    public const string ChartPointName = "Chart.Point.Name";
    /// <summary>"{series}, {x}: {y}, point {index} of {total}"</summary>
    public const string ChartPointNameWithPosition = "Chart.Point.NameWithPosition";
    /// <summary>"Empty {chartTypeLower} chart."</summary>
    public const string ChartSummaryEmpty = "Chart.Summary.Empty";
    /// <summary>"{chartType} chart, {seriesCount} series, {points}."</summary>
    public const string ChartSummaryOverview = "Chart.Summary.Overview";
    /// <summary>"{count} points"</summary>
    public const string ChartSummaryPoints = "Chart.Summary.Points";
    /// <summary>"{count} points each"</summary>
    public const string ChartSummaryPointsEach = "Chart.Summary.PointsEach";
    /// <summary>"{count} points total"</summary>
    public const string ChartSummaryPointsTotal = "Chart.Summary.PointsTotal";
    /// <summary>"{label}: {min} to {max}"</summary>
    public const string ChartSummaryAxisRange = "Chart.Summary.AxisRange";
    /// <summary>"{label}: {min} {units} to {max} {units}"</summary>
    public const string ChartSummaryAxisRangeWithUnits = "Chart.Summary.AxisRangeWithUnits";
    /// <summary>"{series}: min {min}, max {max}."</summary>
    public const string ChartSummarySeriesStats = "Chart.Summary.SeriesStats";
    /// <summary>"{series}: min {min}, max {max}, {trend}."</summary>
    public const string ChartSummarySeriesStatsWithTrend = "Chart.Summary.SeriesStatsWithTrend";
    /// <summary>"increasing"</summary>
    public const string ChartSummaryTrendIncreasing = "Chart.Summary.TrendIncreasing";
    /// <summary>"decreasing"</summary>
    public const string ChartSummaryTrendDecreasing = "Chart.Summary.TrendDecreasing";
    /// <summary>"{series} point {index} ({value})"</summary>
    public const string ChartSummaryOutlier = "Chart.Summary.Outlier";
    /// <summary>"Outliers: {outliers}."</summary>
    public const string ChartSummaryOutliers = "Chart.Summary.Outliers";
    /// <summary>"Zoomed to {zoom}"</summary>
    public const string ChartAnnounceZoom = "Chart.Announce.Zoom";
    /// <summary>"Viewing range {min} to {max}"</summary>
    public const string ChartAnnouncePan = "Chart.Announce.Pan";
    /// <summary>"Selected points {start} through {end} of {total}"</summary>
    public const string ChartAnnounceBrush = "Chart.Announce.Brush";
    /// <summary>"Showing {visible} of {total} series"</summary>
    public const string ChartAnnounceFilter = "Chart.Announce.Filter";
    /// <summary>"Data updated: {seriesCount} series, {pointCount} points"</summary>
    public const string ChartAnnounceDataUpdate = "Chart.Announce.DataUpdate";
    /// <summary>"Series \"{series}\" shown"</summary>
    public const string ChartAnnounceSeriesShown = "Chart.Announce.SeriesShown";
    /// <summary>"Series \"{series}\" hidden"</summary>
    public const string ChartAnnounceSeriesHidden = "Chart.Announce.SeriesHidden";
    /// <summary>"No data in selected range."</summary>
    public const string ChartAnnounceNoDataInRange = "Chart.Announce.NoDataInRange";
    /// <summary>"Series \"{series}\" has no visible data points"</summary>
    public const string ChartAnnounceSeriesNoPoints = "Chart.Announce.SeriesNoPoints";
    /// <summary>"Moved to point {index} of {total} in \"{series}\""</summary>
    public const string ChartAnnounceMovedToPoint = "Chart.Announce.MovedToPoint";
    /// <summary>"Showing data table"</summary>
    public const string ChartAnnounceShowingDataTable = "Chart.Announce.ShowingDataTable";
    /// <summary>"Showing chart"</summary>
    public const string ChartAnnounceShowingChart = "Chart.Announce.ShowingChart";

    // ── Markdown alerts (Microsoft.UI.Reactor.Advanced) ──────────────

    /// <summary>"Note". The title of a <c>&gt; [!NOTE]</c> alert in <c>Markdown(...)</c>.</summary>
    public const string MarkdownAlertNote = "Markdown.Alert.Note";
    /// <summary>"Tip". The title of a <c>&gt; [!TIP]</c> alert in <c>Markdown(...)</c>.</summary>
    public const string MarkdownAlertTip = "Markdown.Alert.Tip";
    /// <summary>"Important". The title of a <c>&gt; [!IMPORTANT]</c> alert in <c>Markdown(...)</c>.</summary>
    public const string MarkdownAlertImportant = "Markdown.Alert.Important";
    /// <summary>"Warning". The title of a <c>&gt; [!WARNING]</c> alert in <c>Markdown(...)</c>.</summary>
    public const string MarkdownAlertWarning = "Markdown.Alert.Warning";
    /// <summary>"Caution". The title of a <c>&gt; [!CAUTION]</c> alert in <c>Markdown(...)</c>.</summary>
    public const string MarkdownAlertCaution = "Markdown.Alert.Caution";
}
