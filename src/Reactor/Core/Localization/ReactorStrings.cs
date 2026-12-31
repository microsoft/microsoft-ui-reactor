using System.Collections.Frozen;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.Diagnostics;

namespace Microsoft.UI.Reactor.Localization;

/// <summary>
/// Resolves the strings Reactor itself renders into an app (see <see cref="ReactorStringKeys"/>),
/// so an app can translate or reword them per locale.
/// </summary>
/// <remarks>
/// <para>A key resolves in this order, and the first non-empty result wins:</para>
/// <list type="number">
///   <item><description><see cref="Resolver"/>, when the app installs one.</description></item>
///   <item><description>The active <see cref="IntlAccessor"/>'s <see cref="IStringResourceProvider"/>,
///   under the <see cref="ResourceNamespace"/> namespace: the accessor's locale first, then its
///   default locale. With the built-in <see cref="ReswResourceProvider"/> that is
///   <c>Strings/&lt;locale&gt;/Reactor.resw</c>, so shipping that file is all an app needs.</description></item>
///   <item><description>The English default in <see cref="Defaults"/>.</description></item>
/// </list>
/// <para>
/// The active accessor is the one the nearest <c>LocaleProvider</c> supplies while a component
/// renders. Strings resolved outside a render (screen-reader peers on native controls, a
/// validator running later) use the accessor <c>UseIntl()</c> falls back to, which follows the
/// OS UI language. Install a <see cref="Resolver"/> when those must follow an in-app locale
/// switch instead.
/// </para>
/// <para>
/// A <c>{name}</c> token is a placeholder Reactor replaces with its value. It is plain
/// substitution, not ICU MessageFormat, so translations need no escaping. When the active
/// <c>LocaleProvider</c> pseudo-localizes, built-in strings are pseudo-localized too: each template once,
/// before its placeholders are filled, so composed strings don't pseudo-localize a piece twice.
/// </para>
/// </remarks>
public static class ReactorStrings
{
    /// <summary>
    /// The <see cref="IStringResourceProvider"/> namespace Reactor reads its strings from:
    /// <c>"Reactor"</c>, which <see cref="ReswResourceProvider"/> maps to <c>Reactor.resw</c>.
    /// </summary>
    public const string ResourceNamespace = "Reactor";

    /// <summary>
    /// Optional app override, consulted first for every built-in string. It receives the key
    /// and the active locale, and returns the text to show, or <c>null</c> (or empty) to fall
    /// through to the resource provider and then the English default.
    /// </summary>
    /// <remarks>
    /// Called on the UI thread from render and accessibility paths, so keep it fast and free of
    /// side effects. An exception it throws is logged and treated as <c>null</c>. Its result
    /// gets the same placeholder substitution and pseudo-localization as a <c>.resw</c> value.
    /// </remarks>
    public static Func<string, string, string?>? Resolver { get; set; }

    /// <summary>Every key in <see cref="ReactorStringKeys"/> with its English default.</summary>
    public static IReadOnlyDictionary<string, string> Defaults => s_defaults;

    /// <summary>
    /// Resolves <paramref name="key"/> against the active locale, without substituting its
    /// placeholders. Returns <paramref name="key"/> itself for an unknown key.
    /// </summary>
    public static string Get(string key) => Resolve(null, key, default);

    /// <summary>
    /// Resolves <paramref name="key"/> against <paramref name="intl"/>'s locale and resources,
    /// without substituting its placeholders. Returns <paramref name="key"/> itself for an
    /// unknown key.
    /// </summary>
    public static string Get(string key, IntlAccessor intl) => Resolve(intl, key, default);

    /// <summary>
    /// Resolves <paramref name="key"/> against the active locale and replaces each <c>{name}</c>
    /// placeholder with its value, as Reactor does for its own strings. Returns
    /// <paramref name="key"/> itself for an unknown key.
    /// </summary>
    /// <example><code>ReactorStrings.Format(ReactorStringKeys.ValidationMinLength, ("n", "3"))</code></example>
    public static string Format(string key, params ReadOnlySpan<(string Name, string Value)> args)
        => Resolve(null, key, args);

    /// <summary>
    /// Resolves <paramref name="key"/> against <paramref name="intl"/>'s locale and resources and
    /// replaces each <c>{name}</c> placeholder with its value.
    /// </summary>
    public static string Format(string key, IntlAccessor intl, params ReadOnlySpan<(string Name, string Value)> args)
        => Resolve(intl, key, args);

    /// <summary>
    /// Resolves a key that isn't one of Reactor's, in the same order as a built-in key, with
    /// <paramref name="englishDefault"/> as the last resort. Lets a control library give its own
    /// end-user strings the same <c>Reactor.resw</c> and <see cref="Resolver"/> route; the
    /// docking subsystem resolves its <c>Docking.*</c> keys this way.
    /// </summary>
    public static string Get(string key, string englishDefault)
    {
        var intl = CurrentAccessor;
        var text = IntlAccessor.SanitizeBidi(TryGetOverride(intl, key) ?? englishDefault);
        return intl.ApplyPseudoLocalization(text);
    }

    private static string Resolve(IntlAccessor? intl, string key, ReadOnlySpan<(string Name, string Value)> args)
    {
        if (!s_defaults.TryGetValue(key, out var english))
            return key;

        intl ??= CurrentAccessor;
        // Pseudo-localized before substitution: the template is the translatable unit, so an
        // argument that is itself a built-in string (a chart type inside a chart name) is marked
        // once, by its own resolve, and an argument that is app data passes through unchanged.
        var template = intl.ApplyPseudoLocalization(TryGetOverride(intl, key) ?? english);
        // Scrubbed after substitution so an argument (an exception message, a series name)
        // can't smuggle in bidi overrides either, as IntlAccessor.Message guards (TASK-052).
        return IntlAccessor.SanitizeBidi(args.IsEmpty ? template : Substitute(template, args));
    }

    private static string? TryGetOverride(IntlAccessor intl, string key)
    {
        if (Resolver is { } resolver)
        {
            try
            {
                var value = resolver(key, intl.Locale);
                if (!string.IsNullOrEmpty(value))
                    return value;
            }
            catch (Exception ex)
            {
                if (DiagnosticLog.IsWarningEnabled)
                    DiagnosticLog.SwallowedError(LogCategory.Intl, $"ReactorStrings.Resolver[{key}]", ex);
            }
        }

        var fromResources = intl.TryGetBuiltInString(ResourceNamespace, key);
        return string.IsNullOrEmpty(fromResources) ? null : fromResources;
    }

    /// <summary>
    /// Replaces each <c>{name}</c> token with its value in one pass, so a value that itself
    /// contains a token is not substituted again. An unknown token is left as written.
    /// </summary>
    internal static string Substitute(string template, ReadOnlySpan<(string Name, string Value)> args)
    {
        var open = template.IndexOf('{');
        if (open < 0) return template;

        var sb = new global::System.Text.StringBuilder(template.Length + 16);
        int pos = 0;
        while (open >= 0)
        {
            var close = template.IndexOf('}', open + 1);
            if (close < 0) break;
            var name = template.AsSpan(open + 1, close - open - 1);
            int match = -1;
            for (int i = 0; i < args.Length; i++)
            {
                if (name.SequenceEqual(args[i].Name)) { match = i; break; }
            }
            if (match >= 0)
            {
                sb.Append(template, pos, open - pos).Append(args[match].Value);
                pos = close + 1;
            }
            open = template.IndexOf('{', close + 1);
        }
        sb.Append(template, pos, template.Length - pos);
        return sb.ToString();
    }

    // ── Active accessor ──────────────────────────────────────────────

    /// <summary>
    /// The context scope of the reconciler working on this thread. Each reconciler entry and
    /// row realization swaps in its own scope and restores the previous one on exit, and a
    /// component's <c>BeginRender</c> records the scope it renders under, so a read during a
    /// render sees exactly what <c>UseContext</c> sees. Outside a render the scope has unwound,
    /// so it reads no <c>LocaleProvider</c> and resolution falls back to the OS-locale accessor.
    /// </summary>
    [ThreadStatic] private static ContextScope? t_renderScope;

    internal static void SetRenderScope(ContextScope? scope) => t_renderScope = scope;

    /// <summary>Sets the render scope and returns the one it replaced, for the caller to restore.</summary>
    internal static ContextScope? SwapRenderScope(ContextScope? scope)
    {
        var previous = t_renderScope;
        t_renderScope = scope;
        return previous;
    }

    internal static IntlAccessor CurrentAccessor
        => t_renderScope?.Read(IntlContexts.Locale) ?? RenderContext.DefaultIntlAccessor;

    // ── English defaults ─────────────────────────────────────────────

    private static readonly FrozenDictionary<string, string> s_defaults = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ReactorStringKeys.ErrorFallbackSafeMessage] = "Something went wrong.",
        [ReactorStringKeys.ErrorFallbackDetailHeader] = "Render error: {type}: {message}",
        [ReactorStringKeys.ContentDialogPrimaryButton] = "OK",
        [ReactorStringKeys.SemanticPanelControlType] = "group",

        [ReactorStringKeys.CommandCut] = "Cut",
        [ReactorStringKeys.CommandCopy] = "Copy",
        [ReactorStringKeys.CommandPaste] = "Paste",
        [ReactorStringKeys.CommandUndo] = "Undo",
        [ReactorStringKeys.CommandRedo] = "Redo",
        [ReactorStringKeys.CommandDelete] = "Delete",
        [ReactorStringKeys.CommandSelectAll] = "Select all",
        [ReactorStringKeys.CommandSave] = "Save",
        [ReactorStringKeys.CommandOpen] = "Open",
        [ReactorStringKeys.CommandClose] = "Close",
        [ReactorStringKeys.CommandShare] = "Share",
        [ReactorStringKeys.CommandPlay] = "Play",
        [ReactorStringKeys.CommandPause] = "Pause",
        [ReactorStringKeys.CommandStop] = "Stop",
        [ReactorStringKeys.CommandForward] = "Forward",
        [ReactorStringKeys.CommandBackward] = "Backward",

        [ReactorStringKeys.ValidationRequired] = "This field is required.",
        [ReactorStringKeys.ValidationMinLength] = "Must be at least {n} characters.",
        [ReactorStringKeys.ValidationMaxLength] = "Must be at most {n} characters.",
        [ReactorStringKeys.ValidationRange] = "Must be between {min} and {max}.",
        [ReactorStringKeys.ValidationInvalidFormat] = "Invalid format.",
        [ReactorStringKeys.ValidationEmail] = "Must be a valid email address.",
        [ReactorStringKeys.ValidationUrl] = "Must be a valid URL.",
        [ReactorStringKeys.ValidationMustBeChecked] = "Must be checked.",
        [ReactorStringKeys.ValidationValuesMustMatch] = "Values must match.",

        [ReactorStringKeys.AutoSuggestError] = "Search failed. Please try again.",
        [ReactorStringKeys.AutoSuggestEmpty] = "No results found.",

        [ReactorStringKeys.PropertyGridEmpty] = "No properties to display",
        [ReactorStringKeys.PropertyGridGeneralCategory] = "General",
        [ReactorStringKeys.PropertyGridFilterPlaceholder] = "Filter properties...",
        [ReactorStringKeys.PropertyGridExpandEditorTooltip] = "Expand editor",
        [ReactorStringKeys.PropertyGridExpandEditorName] = "Expand {name}",
        [ReactorStringKeys.PropertyGridArrayItemValue] = "Value",
        [ReactorStringKeys.PropertyGridLabelName] = "Label: {name}",
        [ReactorStringKeys.PropertyGridEditorName] = "Editor: {name}",
        [ReactorStringKeys.PropertyGridArrayHeader] = "{name} ({count})",
        [ReactorStringKeys.PropertyGridAddItem] = "Add {name} item",
        [ReactorStringKeys.PropertyGridMoveItemUp] = "Move item {index} up",
        [ReactorStringKeys.PropertyGridMoveItemDown] = "Move item {index} down",
        [ReactorStringKeys.PropertyGridRemoveItem] = "Remove item {index}",

        [ReactorStringKeys.DataGridLoading] = "Loading...",
        [ReactorStringKeys.DataGridEmpty] = "No data to display",
        [ReactorStringKeys.DataGridLoadFailed] = "Failed to load data",
        [ReactorStringKeys.DataGridItemCount] = "{count} items",
        [ReactorStringKeys.DataGridSave] = "Save",
        [ReactorStringKeys.DataGridCancel] = "Cancel",
        [ReactorStringKeys.DataGridEdit] = "Edit",
        [ReactorStringKeys.DataGridDismiss] = "Dismiss",

        [ReactorStringKeys.ChartTypeChart] = "Chart",
        [ReactorStringKeys.ChartTypeLine] = "Line",
        [ReactorStringKeys.ChartTypeBar] = "Bar",
        [ReactorStringKeys.ChartTypeArea] = "Area",
        [ReactorStringKeys.ChartTypePie] = "Pie",
        [ReactorStringKeys.ChartTypeTree] = "Tree",
        [ReactorStringKeys.ChartTypeForceGraph] = "Force graph",
        [ReactorStringKeys.ChartPlotArea] = "Plot area",
        [ReactorStringKeys.ChartItemStatus] = "{seriesCount} series, {pointCount} points",
        [ReactorStringKeys.ChartItemStatusWithUnits] = "{status} ({units})",
        [ReactorStringKeys.ChartPieItemStatus] = "1 series, {sliceCount} slices",
        [ReactorStringKeys.ChartDefaultSeriesName] = "Series 1",
        [ReactorStringKeys.ChartPieSeriesName] = "Slices",
        [ReactorStringKeys.ChartPieSliceName] = "Slice {index}",
        [ReactorStringKeys.ChartTreeSeriesName] = "Nodes",
        [ReactorStringKeys.ChartNodeName] = "Node {index}",
        [ReactorStringKeys.ChartForceEdgeSeriesName] = "Edges",
        [ReactorStringKeys.ChartForceEdgeDescription] = "{source} to {target}, weight {weight}",
        [ReactorStringKeys.ChartNameEmpty] = "Empty {chartTypeLower} chart",
        [ReactorStringKeys.ChartNameOneSeries] = "{chartType} chart with 1 series",
        [ReactorStringKeys.ChartNameManySeries] = "{chartType} chart with {seriesCount} series",
        [ReactorStringKeys.ChartPointFallbackName] = "Point {index}",
        [ReactorStringKeys.ChartAxisX] = "X axis",
        [ReactorStringKeys.ChartAxisY] = "Y axis",
        [ReactorStringKeys.ChartAxisLabeled] = "{axis}: {label}",
        [ReactorStringKeys.ChartPointName] = "{series}, {x}: {y}",
        [ReactorStringKeys.ChartPointNameWithPosition] = "{series}, {x}: {y}, point {index} of {total}",
        [ReactorStringKeys.ChartSummaryEmpty] = "Empty {chartTypeLower} chart.",
        [ReactorStringKeys.ChartSummaryOverview] = "{chartType} chart, {seriesCount} series, {points}.",
        [ReactorStringKeys.ChartSummaryPoints] = "{count} points",
        [ReactorStringKeys.ChartSummaryPointsEach] = "{count} points each",
        [ReactorStringKeys.ChartSummaryPointsTotal] = "{count} points total",
        [ReactorStringKeys.ChartSummaryAxisRange] = "{label}: {min} to {max}",
        [ReactorStringKeys.ChartSummaryAxisRangeWithUnits] = "{label}: {min} {units} to {max} {units}",
        [ReactorStringKeys.ChartSummarySeriesStats] = "{series}: min {min}, max {max}.",
        [ReactorStringKeys.ChartSummarySeriesStatsWithTrend] = "{series}: min {min}, max {max}, {trend}.",
        [ReactorStringKeys.ChartSummaryTrendIncreasing] = "increasing",
        [ReactorStringKeys.ChartSummaryTrendDecreasing] = "decreasing",
        [ReactorStringKeys.ChartSummaryOutlier] = "{series} point {index} ({value})",
        [ReactorStringKeys.ChartSummaryOutliers] = "Outliers: {outliers}.",
        [ReactorStringKeys.ChartAnnounceZoom] = "Zoomed to {zoom}",
        [ReactorStringKeys.ChartAnnouncePan] = "Viewing range {min} to {max}",
        [ReactorStringKeys.ChartAnnounceBrush] = "Selected points {start} through {end} of {total}",
        [ReactorStringKeys.ChartAnnounceFilter] = "Showing {visible} of {total} series",
        [ReactorStringKeys.ChartAnnounceDataUpdate] = "Data updated: {seriesCount} series, {pointCount} points",
        [ReactorStringKeys.ChartAnnounceSeriesShown] = "Series \"{series}\" shown",
        [ReactorStringKeys.ChartAnnounceSeriesHidden] = "Series \"{series}\" hidden",
        [ReactorStringKeys.ChartAnnounceNoDataInRange] = "No data in selected range.",
        [ReactorStringKeys.ChartAnnounceSeriesNoPoints] = "Series \"{series}\" has no visible data points",
        [ReactorStringKeys.ChartAnnounceMovedToPoint] = "Moved to point {index} of {total} in \"{series}\"",
        [ReactorStringKeys.ChartAnnounceShowingDataTable] = "Showing data table",
        [ReactorStringKeys.ChartAnnounceShowingChart] = "Showing chart",

        [ReactorStringKeys.MarkdownAlertNote] = "Note",
        [ReactorStringKeys.MarkdownAlertTip] = "Tip",
        [ReactorStringKeys.MarkdownAlertImportant] = "Important",
        [ReactorStringKeys.MarkdownAlertWarning] = "Warning",
        [ReactorStringKeys.MarkdownAlertCaution] = "Caution",
    }.ToFrozenDictionary(StringComparer.Ordinal);
}
