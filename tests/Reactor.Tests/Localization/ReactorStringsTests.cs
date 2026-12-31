using System.Diagnostics.Tracing;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.UI.Reactor.Charting.Accessibility;
using Microsoft.UI.Reactor.Cli.Pack;
using Microsoft.UI.Reactor.Controls;
using Microsoft.UI.Reactor.Controls.Validation;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.Diagnostics;
using Microsoft.UI.Reactor.Data;
using Microsoft.UI.Reactor.Docking;
using Microsoft.UI.Reactor.Localization;
using Microsoft.UI.Reactor.Tests.Diagnostics;
using Xunit;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.Tests.Localization;

/// <summary>
/// Reactor's built-in end-user strings (<see cref="ReactorStrings"/>): every key resolves through
/// the app's resources, the render-scope plumbing picks up the nearest <c>LocaleProvider</c>, and
/// each site that renders one of these strings still routes through its key. Runs alone because
/// the docking tests install catch-all <see cref="DockingStrings.Resolver"/>s.
/// </summary>
[Collection("ReactorStringsResolver")]
public class ReactorStringsTests
{
    private const string Fr = "fr-FR";
    private const string Ns = ReactorStrings.ResourceNamespace;

    // ── Catalog ──────────────────────────────────────────────────────

    public static IEnumerable<object[]> AllKeys()
        => KeyFields().Select(f => new object[] { (string)f.GetRawConstantValue()! });

    private static IEnumerable<FieldInfo> KeyFields()
        => typeof(ReactorStringKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string));

    [Fact]
    public void EveryKeyConstant_HasAnEnglishDefault_AndNoDefaultIsOrphaned()
    {
        var keys = KeyFields().Select(f => (string)f.GetRawConstantValue()!).ToHashSet();
        Assert.Equal(keys.OrderBy(k => k), ReactorStrings.Defaults.Keys.OrderBy(k => k));
        Assert.All(ReactorStrings.Defaults.Values, v => Assert.False(string.IsNullOrWhiteSpace(v)));
    }

    [Theory]
    [MemberData(nameof(AllKeys))]
    public void EveryKey_IsOverridable_ThroughTheResourceProvider(string key)
    {
        var provider = new InMemoryResourceProvider().Add(Fr, Ns, key, "traduit");
        Assert.Equal("traduit", ReactorStrings.Get(key, Accessor(provider)));
    }

    [Fact]
    public void MissingTranslation_FallsBackToDefaultLocale_ThenEnglish()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", Ns, ReactorStringKeys.DataGridLoading, "Fetching...");
        var intl = Accessor(provider);

        Assert.Equal("Fetching...", ReactorStrings.Get(ReactorStringKeys.DataGridLoading, intl));
        Assert.Equal("No data to display", ReactorStrings.Get(ReactorStringKeys.DataGridEmpty, intl));
    }

    [Fact]
    public void EmptyTranslation_FallsBackToDefaultLocale()
    {
        var provider = new InMemoryResourceProvider()
            .Add(Fr, Ns, ReactorStringKeys.DataGridLoading, "")
            .Add("en-US", Ns, ReactorStringKeys.DataGridLoading, "Fetching...");
        Assert.Equal("Fetching...", ReactorStrings.Get(ReactorStringKeys.DataGridLoading, Accessor(provider)));
    }

    [Fact]
    public void UnknownKey_ReturnsTheKey()
        => Assert.Equal("Nope.Missing", ReactorStrings.Get("Nope.Missing", Accessor(new InMemoryResourceProvider())));

    [Fact]
    public void ThrowingProvider_FallsBackToEnglish_AndReportsOnce()
    {
        using var collector = ReactorTraceCollector.Capture(EventLevel.Warning, ReactorEventSource.Keywords.Errors);
        var intl = Accessor(new ThrowingProvider());

        Assert.Equal("Loading...", ReactorStrings.Get(ReactorStringKeys.DataGridLoading, intl));
        Assert.Equal("Loading...", ReactorStrings.Get(ReactorStringKeys.DataGridLoading, intl));

        Assert.Single(collector.ByName(nameof(ReactorEventSource.SwallowedError)),
            e => (e.Payload[1] as string) == $"ReactorStrings[{Ns}.{ReactorStringKeys.DataGridLoading}]");
    }

    [Fact]
    public void BidiOverrides_AreStrippedFromTranslations()
    {
        var provider = new InMemoryResourceProvider().Add(Fr, Ns, ReactorStringKeys.DataGridEdit, "Mod\u202Eifier");
        Assert.Equal("Modifier", ReactorStrings.Get(ReactorStringKeys.DataGridEdit, Accessor(provider)));
    }

    [Fact]
    public void Substitute_IsSinglePass_AndKeepsUnknownTokens()
    {
        Assert.Equal("{b}-2 {c}", ReactorStrings.Substitute("{a}-{b} {c}", [("a", "{b}"), ("b", "2")]));
        Assert.Equal("2 avant 1", ReactorStrings.Substitute("{b} avant {a}", [("a", "1"), ("b", "2")]));
    }

    // ── Render scope: sites pick up the nearest LocaleProvider ───────

    private static InMemoryResourceProvider French() => new InMemoryResourceProvider()
        .Add(Fr, Ns, ReactorStringKeys.CommandCut, "Couper")
        .Add(Fr, Ns, ReactorStringKeys.ValidationRequired, "Ce champ est obligatoire.")
        .Add(Fr, Ns, ReactorStringKeys.ValidationMinLength, "Au moins {n} caractères.")
        .Add(Fr, Ns, ReactorStringKeys.ContentDialogPrimaryButton, "D'accord")
        .Add(Fr, Ns, ReactorStringKeys.PropertyGridLabelName, "Étiquette : {name}")
        .Add(Fr, Ns, ReactorStringKeys.PropertyGridRemoveItem, "Supprimer l'élément {index}")
        .Add(Fr, Ns, ReactorStringKeys.ErrorFallbackSafeMessage, "Un problème est survenu.")
        .Add(Fr, Ns, ReactorStringKeys.AutoSuggestEmpty, "Aucun résultat.")
        .Add(Fr, Ns, ReactorStringKeys.ChartAnnounceShowingChart, "Affichage du graphique")
        .Add(Fr, Ns, ReactorStringKeys.ChartSummaryEmpty, "Graphique {chartTypeLower} vide.")
        .Add(Fr, Ns, ReactorStringKeys.ChartTypeLine, "Courbe")
        .Add(Fr, Ns, ReactorStringKeys.MarkdownAlertWarning, "Avertissement")
        .Add(Fr, Ns, DockingStringKeys.SplitterName, "Redimensionner")
        .Add(Fr, Ns, DockingStringKeys.DropTargetNotAllowed, "{target} (interdit)");

    [Fact]
    public void Sites_RenderTranslations_InsideALocaleProvider_AndEnglishOutsideIt()
    {
        var validator = Validate.MinLength(3);

        InRender(French(), () =>
        {
            Assert.Equal("Couper", StandardCommand.Cut(() => { }).Label);
            Assert.Equal("Ce champ est obligatoire.", Validate.Required().Validate(null, "f")!.Text);
            Assert.Equal("Au moins 3 caractères.", validator.Validate("a", "f")!.Text);
            Assert.Equal("D'accord", ContentDialog("t", TextBlock("x")).PrimaryButtonText);
            Assert.Equal("Oui", ContentDialog("t", TextBlock("x"), "Oui").PrimaryButtonText);
            Assert.Equal("Étiquette : X",
                PropertyGridDefaults.PropertyLabelTemplate(Field("x", "X"), 0).Modifiers?.AutomationName);
            Assert.Equal("Un problème est survenu.",
                ((TextBlockElement)ErrorFallback.BuildSafeElement(new InvalidOperationException())).Content);
            Assert.Equal("Aucun résultat.", new AutoSuggestElement<string>(null).EmptyMessage);
            Assert.Equal("Graphique courbe vide.", ChartSummarizer.Summarize(new EmptyChart(), "Courbe").Overview);
            Assert.Equal("Redimensionner", DockingStrings.Get(DockingStringKeys.SplitterName));
            Assert.Equal("Avertissement", MarkdownAlertTitle("> [!WARNING]\n> x"));
        });

        // The provider's scope has unwound: back to the English defaults.
        Assert.Equal("Warning", MarkdownAlertTitle("> [!WARNING]\n> x"));
        Assert.Equal("Cut", StandardCommand.Cut(() => { }).Label);
        Assert.Equal("Must be at least 3 characters.", validator.Validate("a", "f")!.Text);
        Assert.Equal("OK", ContentDialog("t", TextBlock("x")).PrimaryButtonText);
        Assert.Equal("Label: X", PropertyGridDefaults.PropertyLabelTemplate(Field("x", "X"), 0).Modifiers?.AutomationName);
        Assert.Equal("Resize", DockingStrings.Get(DockingStringKeys.SplitterName));
    }

    [Fact]
    public void BuiltInStrings_ArePseudoLocalized_WithTheProvider()
    {
        InRender(new InMemoryResourceProvider(), () =>
        {
            Assert.Equal(PseudoLocalizer.Transform("Cut"), StandardCommand.Cut(() => { }).Label);
            Assert.Equal(PseudoLocalizer.Transform("Resize"), DockingStrings.Get(DockingStringKeys.SplitterName));
        }, pseudoLocalize: true);
    }

    [Fact]
    public void BidiOverrides_AreStrippedFromArguments()
        => Assert.Equal("Expand evil.exe",
            ReactorStrings.Format(ReactorStringKeys.PropertyGridExpandEditorName, ("name", "evil\u202E.exe")));

    // ── Render scope binding ─────────────────────────────────────────

    [Fact]
    public void RootRender_KeepsTheEnclosingScope()
    {
        // A window opened synchronously from a component's render renders its root with no
        // scope of its own; that must not blank out the parent's LocaleProvider.
        var scope = FrenchScope();
        ReactorStrings.SetRenderScope(scope);
        try
        {
            new RenderContext().BeginRender(() => { }, (IContentOwner?)null);
            Assert.Equal(Fr, ReactorStrings.CurrentAccessor.Locale);
        }
        finally { ReactorStrings.SetRenderScope(null); }
    }

    [Fact]
    public void ReconcilerFrames_UseTheirOwnScope_AndRestoreTheCallers()
    {
        // A row realized during layout runs between other hosts' renders, and a reconcile pass
        // can run inside another host's render: each must read its own reconciler's providers
        // and hand the caller's back afterwards.
        var scope = FrenchScope();
        ReactorStrings.SetRenderScope(scope);
        try
        {
            var reconciler = new Reconciler();
            using (reconciler.EnterRealization(null, null))
                Assert.Same(RenderContext.DefaultIntlAccessor, ReactorStrings.CurrentAccessor);
            Assert.Equal(Fr, ReactorStrings.CurrentAccessor.Locale);

            reconciler.Reconcile(null, null, null, () => { });
            Assert.Equal(Fr, ReactorStrings.CurrentAccessor.Locale);
        }
        finally { ReactorStrings.SetRenderScope(null); }
    }

    private static ContextScope FrenchScope()
    {
        var scope = new ContextScope();
        scope.Push(new Dictionary<ContextBase, object?>
        {
            [IntlContexts.Locale] = new IntlAccessor(Fr, new InMemoryResourceProvider(), new MessageCache(), "en-US"),
        });
        return scope;
    }
    [Fact]
    public void PseudoLocalization_MarksEachTemplateOnce_AndLeavesArgumentsAlone()
    {
        InRender(new InMemoryResourceProvider(), () =>
        {
            var inner = ReactorStrings.Format(ReactorStringKeys.ChartItemStatus, ("seriesCount", "2"), ("pointCount", "5"));
            var outer = ReactorStrings.Format(ReactorStringKeys.ChartItemStatusWithUnits, ("status", inner), ("units", "kg"));

            // The inner piece is embedded exactly as resolved, not pseudo-localized a second time,
            // and the app-data argument "kg" is not accented.
            Assert.Equal(PseudoLocalizer.Transform("{status} ({units})")
                .Replace("{status}", inner).Replace("{units}", "kg"), outer);
            Assert.Equal(2, outer.Split("[!!").Length - 1);
        }, pseudoLocalize: true);
    }
    private static void InRender(IStringResourceProvider provider, Action body, bool pseudoLocalize = false)
    {
        var scope = new ContextScope();
        scope.Push(new Dictionary<ContextBase, object?>
        {
            [IntlContexts.Locale] = new IntlAccessor(Fr, provider, new MessageCache(), "en-US", pseudoLocalize),
        });
        try
        {
            new RenderContext().BeginRender(() => { }, scope);
            body();
        }
        finally
        {
            scope.Pop(1);
        }
    }

    // ── Source gate: each site keeps routing through its key ────────

    /// <summary>
    /// The file that renders each built-in string. A site that goes back to a hard-coded literal
    /// stops being translatable without any behavioural test noticing, so this pins both halves:
    /// the file names the key, and the English default is no longer a literal in it.
    /// </summary>
    private static readonly Dictionary<string, string> Sites = BuildSites();

    private static Dictionary<string, string> BuildSites()
    {
        const string core = "src/Reactor/";
        const string adv = "src/Reactor.Advanced/";
        const string charts = adv + "Charting/";
        const string a11y = charts + "Accessibility/";
        var map = new Dictionary<string, string>
        {
            ["ErrorFallbackSafeMessage"] = core + "Core/ErrorFallback.cs",
            ["ErrorFallbackDetailHeader"] = core + "Core/ErrorFallback.cs",
            ["ContentDialogPrimaryButton"] = core + "Elements/Dsl.cs",
            ["SemanticPanelControlType"] = core + "Accessibility/SemanticPanel.cs",
            ["AutoSuggestError"] = core + "Controls/AutoSuggest/AutoSuggestElement.cs",
            ["AutoSuggestEmpty"] = core + "Controls/AutoSuggest/AutoSuggestElement.cs",
            ["ChartTypeChart"] = a11y + "IChartAccessibilityData.cs",
            ["ChartTypeTree"] = charts + "Charts.Tree.cs",
            ["ChartTypeForceGraph"] = charts + "Charts.Tree.cs",
            ["ChartTreeSeriesName"] = charts + "Charts.Tree.cs",
            ["ChartNodeName"] = charts + "Charts.Tree.cs",
            ["ChartForceEdgeSeriesName"] = charts + "Charts.Tree.cs",
            ["ChartForceEdgeDescription"] = charts + "Charts.Tree.cs",
            ["ChartNameEmpty"] = a11y + "ChartAutomationPeer.cs",
            ["ChartNameOneSeries"] = a11y + "ChartAutomationPeer.cs",
            ["ChartNameManySeries"] = a11y + "ChartAutomationPeer.cs",
            ["ChartPointFallbackName"] = a11y + "ChartAutomationPeer.cs",
            ["ChartAxisX"] = a11y + "ChartAxisProvider.cs",
            ["ChartAxisY"] = a11y + "ChartAxisProvider.cs",
            ["ChartAxisLabeled"] = a11y + "ChartAxisProvider.cs",
            ["ChartPointName"] = a11y + "ChartPointProvider.cs",
            ["ChartPointNameWithPosition"] = a11y + "ChartPointProvider.cs",
            ["ChartAnnounceSeriesNoPoints"] = a11y + "ChartFocusContext.cs",
            ["ChartAnnounceMovedToPoint"] = a11y + "ChartFocusContext.cs",
            ["ChartAnnounceShowingDataTable"] = a11y + "ChartAlternateViewWrapper.cs",
            ["ChartAnnounceShowingChart"] = a11y + "ChartAlternateViewWrapper.cs",
            ["MarkdownAlertNote"] = adv + "Markdown/MarkdownBuilder.cs",
            ["MarkdownAlertTip"] = adv + "Markdown/MarkdownBuilder.cs",
            ["MarkdownAlertImportant"] = adv + "Markdown/MarkdownBuilder.cs",
            ["MarkdownAlertWarning"] = adv + "Markdown/MarkdownBuilder.cs",
            ["MarkdownAlertCaution"] = adv + "Markdown/MarkdownBuilder.cs",
        };
        foreach (var f in KeyFields().Select(f => f.Name).Where(name => !map.ContainsKey(name)))
        {
            var site =
                f.StartsWith("Command", StringComparison.Ordinal) ? core + "Core/StandardCommand.cs"
                : f.StartsWith("Validation", StringComparison.Ordinal) ? core + "Controls/Validation/Validators/BuiltInValidators.cs"
                : f is "PropertyGridLabelName" or "PropertyGridEditorName" or "PropertyGridArrayHeader"
                    or "PropertyGridAddItem" or "PropertyGridMoveItemUp" or "PropertyGridMoveItemDown"
                    or "PropertyGridRemoveItem" ? core + "Controls/PropertyGrid/PropertyGridDefaults.cs"
                : f.StartsWith("PropertyGrid", StringComparison.Ordinal) ? core + "Controls/PropertyGrid/PropertyGridComponent.cs"
                : f.StartsWith("DataGrid", StringComparison.Ordinal) ? adv + "Controls/DataGrid/DataGridComponent.cs"
                : f.StartsWith("ChartSummary", StringComparison.Ordinal) ? a11y + "ChartSummarizer.cs"
                : f.StartsWith("ChartAnnounce", StringComparison.Ordinal) ? a11y + "ChartLiveAnnouncer.cs"
                : f.StartsWith("Chart", StringComparison.Ordinal) ? charts + "Charts.cs"
                : null;
            if (site is not null) map[f] = site;
        }
        return map;
    }

    /// <summary>Keys whose English default legitimately stays a literal in the site file.</summary>
    private static readonly Dictionary<string, string> LiteralExemptions = new()
    {
        // Kept as the English constant the render-error selftests look for.
        ["ErrorFallbackSafeMessage"] = "ErrorFallback.SafeMessage",
        // Also the verdict tokens DetectTrend returns; TrendText maps them to the spoken words.
        ["ChartSummaryTrendIncreasing"] = "DetectTrend verdict",
        ["ChartSummaryTrendDecreasing"] = "DetectTrend verdict",
        // Also the stable identity of the default PropertyGrid category (grouping and expand state).
        ["PropertyGridGeneralCategory"] = "PropertyGridComponent.DefaultCategory",
    };

    public static IEnumerable<object[]> SiteKeys() => KeyFields().Select(f => new object[] { f.Name });

    [Theory]
    [MemberData(nameof(SiteKeys))]
    public void EverySite_RoutesThroughItsKey_InsteadOfAnEnglishLiteral(string fieldName)
    {
        Assert.True(Sites.TryGetValue(fieldName, out var site), $"No site recorded for ReactorStringKeys.{fieldName}.");
        var english = ReactorStrings.Defaults[(string)typeof(ReactorStringKeys).GetField(fieldName)!.GetRawConstantValue()!];
        AssertSiteRoutes(site, @"\b(ReactorStringKeys|K)\." + fieldName + @"\b",
            LiteralExemptions.ContainsKey(fieldName) ? null : english);
    }

    [Theory]
    [InlineData(nameof(DockingStringKeys.DropTargetGeneric), "Docking/Native/DockDropTargetOverlayControl.cs", "Dock target")]
    [InlineData(nameof(DockingStringKeys.DropTargetNotAllowed), "Docking/Native/DockDropTargetOverlayControl.cs", " (not allowed)")]
    [InlineData(nameof(DockingStringKeys.DropTargetGroupControlType), "Docking/Native/DockDropTargetOverlayControl.cs", "dock target group")]
    [InlineData(nameof(DockingStringKeys.SplitterName), "Docking/Native/DockSplitterControl.cs", "Resize")]
    [InlineData(nameof(DockingStringKeys.SplitterControlType), "Docking/Native/DockSplitterControl.cs", "splitter")]
    [InlineData(nameof(DockingStringKeys.NavigatorUnnamed), "Docking/Native/DockNavigatorPopup.cs", "(unnamed)")]
    public void DockingSites_RouteThroughDockingStrings(string fieldName, string file, string english)
        => AssertSiteRoutes("src/Reactor.Advanced/" + file, @"\bDockingStringKeys\." + fieldName + @"\b", english);

    private static void AssertSiteRoutes(string relativePath, string keyPattern, string? english)
    {
        var path = global::System.IO.Path.Combine(RepoRootFinder.FindRepoRoot()!, relativePath);
        var source = StripComments(global::System.IO.File.ReadAllText(path));

        Assert.Matches(new Regex(keyPattern), source);
        if (english is null) return;

        // A default with placeholders is checked by its literal text up to the first token.
        var brace = english.IndexOf('{');
        var literal = brace < 0 ? english : english[..brace];
        if (brace < 0)
            Assert.DoesNotContain("\"" + literal + "\"", source);
        else if (literal.Length >= 4)
            Assert.DoesNotContain("\"" + literal, source);
    }

    /// <summary>
    /// Drops comments, glyph names (<c>SymbolIconData("Save")</c>) and switch-arm patterns
    /// (<c>"group" =&gt;</c>), which can spell a default without rendering it.
    /// </summary>
    private static string StripComments(string source)
    {
        source = Regex.Replace(source, @"//[^\r\n]*", string.Empty);
        source = Regex.Replace(source, @"SymbolIconData\(""[^""]*""\)", string.Empty);
        return Regex.Replace(source, @"""[^""]*""(?=\s*(=>|or\b))", string.Empty);
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private static IntlAccessor Accessor(IStringResourceProvider provider)
        => new(Fr, provider, new MessageCache(), "en-US");

    // The default alert's header: Border → VStack(header, body) → HStack(icon, title).
    private static string MarkdownAlertTitle(string markdown)
    {
        var doc = (StackElement)Microsoft.UI.Reactor.Advanced.Factories.Markdown(markdown);
        var alert = (BorderElement)doc.Children[0]!;
        var header = (StackElement)((StackElement)alert.Child!).Children[0]!;
        return ((TextBlockElement)header.Children[1]!).Content;
    }

    private static FieldDescriptor Field(string name, string displayName) => new()
    {
        Name = name,
        DisplayName = displayName,
        FieldType = typeof(string),
        GetValue = _ => null,
    };

    private sealed class ThrowingProvider : IStringResourceProvider
    {
        public string? GetString(string locale, string ns, string key) => throw new InvalidOperationException("boom");
    }

    private sealed class EmptyChart : IChartAccessibilityData
    {
        public string? Name => null;
        public string? Description => null;
        public IReadOnlyList<ChartSeriesDescriptor> Series => [];
        public IReadOnlyList<ChartAxisDescriptor> Axes => [];
        public ChartViewport? Viewport => null;
    }
}

/// <summary>
/// <see cref="ReactorStrings.Resolver"/> is process-wide, so these tests run alone.
/// </summary>
[Collection("ReactorStringsResolver")]
public class ReactorStringsResolverTests
{
    [Fact]
    public void Resolver_WinsOverResources_AndSeesKeyAndLocale()
    {
        var provider = new InMemoryResourceProvider()
            .Add("fr-FR", ReactorStrings.ResourceNamespace, ReactorStringKeys.DataGridEdit, "Modifier");
        var intl = new IntlAccessor("fr-FR", provider, new MessageCache(), "en-US");
        (string Key, string Locale)? seen = null;
        try
        {
            ReactorStrings.Resolver = (key, locale) => { seen = (key, locale); return key == ReactorStringKeys.DataGridEdit ? "Éditer" : null; };

            Assert.Equal("Éditer", ReactorStrings.Get(ReactorStringKeys.DataGridEdit, intl));
            Assert.Equal((ReactorStringKeys.DataGridEdit, "fr-FR"), seen);
            Assert.Equal("Cancel", ReactorStrings.Get(ReactorStringKeys.DataGridCancel, intl));
        }
        finally
        {
            ReactorStrings.Resolver = null;
        }
    }

    /// <summary>
    /// Behavioural sweep: with a resolver that returns a marker naming the key it was asked for,
    /// every headless-reachable site must show its own key's marker. Catches a site that swaps
    /// two keys or reads <see cref="ReactorStrings.Defaults"/> directly, which the source gate
    /// can't see.
    /// </summary>
    [Fact]
    public void EveryHeadlessSite_AsksForItsOwnKey()
    {
        static string M(string key) => "«" + key + "»";
        try
        {
            ReactorStrings.Resolver = (key, _) => M(key);

            Action a = () => { };
            (Func<Command> Make, string Key)[] commands =
            [
                (() => StandardCommand.Cut(a), ReactorStringKeys.CommandCut),
                (() => StandardCommand.Copy(a), ReactorStringKeys.CommandCopy),
                (() => StandardCommand.Paste(a), ReactorStringKeys.CommandPaste),
                (() => StandardCommand.Undo(a), ReactorStringKeys.CommandUndo),
                (() => StandardCommand.Redo(a), ReactorStringKeys.CommandRedo),
                (() => StandardCommand.Delete(a), ReactorStringKeys.CommandDelete),
                (() => StandardCommand.SelectAll(a), ReactorStringKeys.CommandSelectAll),
                (() => StandardCommand.Save(a), ReactorStringKeys.CommandSave),
                (() => StandardCommand.Open(a), ReactorStringKeys.CommandOpen),
                (() => StandardCommand.Close(a), ReactorStringKeys.CommandClose),
                (() => StandardCommand.Share(a), ReactorStringKeys.CommandShare),
                (() => StandardCommand.Play(a), ReactorStringKeys.CommandPlay),
                (() => StandardCommand.Pause(a), ReactorStringKeys.CommandPause),
                (() => StandardCommand.Stop(a), ReactorStringKeys.CommandStop),
                (() => StandardCommand.Forward(a), ReactorStringKeys.CommandForward),
                (() => StandardCommand.Backward(a), ReactorStringKeys.CommandBackward),
            ];
            foreach (var (make, key) in commands)
                Assert.Equal(M(key), make().Label);

            Assert.Equal(M(ReactorStringKeys.ValidationRequired), Validate.Required().Validate(null, "f")!.Text);
            Assert.Equal(M(ReactorStringKeys.ValidationMinLength), Validate.MinLength(3).Validate("a", "f")!.Text);
            Assert.Equal(M(ReactorStringKeys.ValidationMaxLength), Validate.MaxLength(1).Validate("ab", "f")!.Text);
            Assert.Equal(M(ReactorStringKeys.ValidationRange), Validate.Range(1, 2).Validate(5, "f")!.Text);
            Assert.Equal(M(ReactorStringKeys.ValidationInvalidFormat), Validate.Match("^a$").Validate("b", "f")!.Text);
            Assert.Equal(M(ReactorStringKeys.ValidationEmail), Validate.Email().Validate("x", "f")!.Text);
            Assert.Equal(M(ReactorStringKeys.ValidationUrl), Validate.Url().Validate("x", "f")!.Text);
            Assert.Equal(M(ReactorStringKeys.ValidationMustBeChecked), Validate.MustBeTrue().Validate(false, "f")!.Text);
            Assert.Equal(M(ReactorStringKeys.ValidationValuesMustMatch), Validate.EqualTo(1).Validate(2, "f")!.Text);

            Assert.Equal(M(ReactorStringKeys.ContentDialogPrimaryButton), ContentDialog("t", TextBlock("x")).PrimaryButtonText);
            var suggest = new AutoSuggestElement<string>(null);
            Assert.Equal(M(ReactorStringKeys.AutoSuggestError), suggest.ErrorMessage);
            Assert.Equal(M(ReactorStringKeys.AutoSuggestEmpty), suggest.EmptyMessage);
            Assert.Equal(M(ReactorStringKeys.ErrorFallbackSafeMessage),
                ((TextBlockElement)ErrorFallback.BuildSafeElement(new InvalidOperationException())).Content);

            var field = new FieldDescriptor { Name = "x", FieldType = typeof(string), GetValue = _ => null };
            Assert.Equal(M(ReactorStringKeys.PropertyGridLabelName),
                PropertyGridDefaults.PropertyLabelTemplate(field, 0).Modifiers?.AutomationName);
            var array = Flatten(PropertyGridDefaults.ArrayItemTemplate(0, "s", false, _ => { }, a, a, a));
            Assert.Contains(M(ReactorStringKeys.PropertyGridMoveItemUp), array);
            Assert.Contains(M(ReactorStringKeys.PropertyGridMoveItemDown), array);
            Assert.Contains(M(ReactorStringKeys.PropertyGridRemoveItem), array);
            var toolbar = Flatten(PropertyGridDefaults.ArrayToolbarTemplate("Items", 2, () => Task.CompletedTask));
            Assert.Contains(M(ReactorStringKeys.PropertyGridArrayHeader), toolbar);
            Assert.Contains(M(ReactorStringKeys.PropertyGridAddItem), toolbar);

            Assert.Equal(M(ReactorStringKeys.ChartAnnounceZoom), ChartLiveAnnouncer.ZoomMessage(2));
            Assert.Equal(M(ReactorStringKeys.ChartAnnouncePan), ChartLiveAnnouncer.PanMessage(0, 1));
            Assert.Equal(M(ReactorStringKeys.ChartAnnounceBrush), ChartLiveAnnouncer.BrushMessage(0, 1, 2));
            Assert.Equal(M(ReactorStringKeys.ChartAnnounceFilter), ChartLiveAnnouncer.FilterMessage(1, 2));
            Assert.Equal(M(ReactorStringKeys.ChartAnnounceDataUpdate), ChartLiveAnnouncer.DataUpdateMessage(1, 2));
            Assert.Equal(M(ReactorStringKeys.ChartAnnounceSeriesShown), ChartLiveAnnouncer.SeriesToggleMessage("s", true));
            Assert.Equal(M(ReactorStringKeys.ChartAnnounceSeriesHidden), ChartLiveAnnouncer.SeriesToggleMessage("s", false));
            Assert.Equal(M(ReactorStringKeys.ChartAnnounceNoDataInRange), ChartLiveAnnouncer.NoDataInRangeMessage());

            var series = new ChartSeriesDescriptor("s", [new ChartPointDescriptor("x", 1)]);
            Assert.Equal(M(ReactorStringKeys.ChartPointName), ChartPointProvider.FormatDefaultLabel(series, series.Points[0]));
            Assert.Equal(M(ReactorStringKeys.ChartPointNameWithPosition), ChartPointProvider.FormatDefaultLabel(series, series.Points[0], 0));
        }
        finally
        {
            ReactorStrings.Resolver = null;
        }
    }

    private static string Flatten(Element element) => element switch
    {
        TextBlockElement t => (t.Content ?? "") + "|" + t.Modifiers?.AutomationName,
        FlexElement f => string.Join("|", f.Children.Select(Flatten)),
        _ => element.Modifiers?.AutomationName ?? "",
    };
    [Fact]
    public void ThrowingResolver_FallsBackToResources()
    {
        var provider = new InMemoryResourceProvider()
            .Add("fr-FR", ReactorStrings.ResourceNamespace, ReactorStringKeys.DataGridEdit, "Modifier");
        var intl = new IntlAccessor("fr-FR", provider, new MessageCache(), "en-US");
        using var collector = ReactorTraceCollector.Capture(EventLevel.Warning, ReactorEventSource.Keywords.Errors);
        try
        {
            ReactorStrings.Resolver = (_, _) => throw new InvalidOperationException("boom");
            Assert.Equal("Modifier", ReactorStrings.Get(ReactorStringKeys.DataGridEdit, intl));
            Assert.Contains(collector.ByName(nameof(ReactorEventSource.SwallowedError)), e => e.Payload.SequenceEqual(
                new object?[] { "Intl", $"ReactorStrings.Resolver[{ReactorStringKeys.DataGridEdit}]", nameof(InvalidOperationException) }));
        }
        finally
        {
            ReactorStrings.Resolver = null;
        }
    }

    [Fact]
    public void Resolver_AlsoTranslatesDockingKeys_AfterTheDockingResolver()
    {
        try
        {
            ReactorStrings.Resolver = (key, _) => key == DockingStringKeys.SplitterName ? "Größe ändern" : null;
            Assert.Equal("Größe ändern", DockingStrings.Get(DockingStringKeys.SplitterName));

            DockingStrings.Resolver = key => key == DockingStringKeys.SplitterName ? "Docking wins" : null;
            Assert.Equal("Docking wins", DockingStrings.Get(DockingStringKeys.SplitterName));
        }
        finally
        {
            ReactorStrings.Resolver = null;
            DockingStrings.Resolver = null;
        }
    }
}
