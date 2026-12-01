using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Microsoft.UI.Reactor.Analyzers.Modifiers;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>
/// REACTOR_MOD_004: a common property modifier whose value a later declaration replaces in the
/// same expression, so the earlier value never takes effect. Two shapes:
/// <list type="bullet">
/// <item>a plain chain, <c>TextBlock("t").Width(100).Width(50)</c> (50 wins);</item>
/// <item>a shared target, <c>Flyout(TextBlock("t").Width(100), menu).Width(50)</c>: a flyout
/// decorator or keyed <c>Memo(key, factory)</c> puts its modifiers on the control of the element it
/// wraps, and the wrapper applies last, so its 50 wins (issue #1784, spec 067 §6.3).</item>
/// </list>
/// </summary>
/// <remarks>
/// <para>
/// A nudge, not a correctness rule: the result is well defined (last wins), but the earlier value
/// is dead code that reads as if it mattered. Only literal, same-expression cases are visible to
/// an analyzer; a helper returning <c>Card().Padding(8)</c> with the caller adding
/// <c>.Padding(16)</c> is out of reach.
/// </para>
/// <para>
/// <b>Which modifiers.</b> The property slots in <see cref="ModifierSchema.Slots"/> that layer on a
/// shared target: everything but behaviours (handlers, gestures, lifecycle, <c>.Ref</c>), reference
/// edges, and the element-content slots (<c>.WithToolTip</c>/<c>.WithFlyout</c>/<c>.WithContextFlyout</c>),
/// which apply per layer. <see cref="Writers"/> maps each fluent modifier to the slots it writes;
/// <c>OverlappingModifierAnalyzerTests</c> re-derives that map from the <c>ElementExtensions</c>
/// source, so a new or changed modifier can't drift from it. Overloads taking a <c>ThemeRef</c>
/// (a theme binding, not a modifier field) or an <c>ElementRef</c> (a reference edge) are skipped.
/// </para>
/// <para>
/// <b>Composite families.</b> <c>Margin</c>/<c>Padding</c>/<c>BorderThickness</c> compose with their
/// inline edges. In one chain both land on the same record and the edge overlays the physical value
/// whatever the call order, so only the same field twice is dead. Across layers a wrapper's
/// physical value replaces the target's inline edges too, while a wrapper's inline edge overlays the
/// target's physical value, which stays live. A call is reported only when every field it writes is
/// replaced.
/// </para>
/// <para>
/// <b>Conservative chain walk.</b> A call is compared only with calls on the same element: the walk
/// crosses Reactor extensions that return their receiver's type and stops at anything else (a user
/// helper could read the earlier value). Across layers, every chain involved must be free of such
/// stops.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OverlappingModifierAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_MOD_004";

    private const string ReactorNamespace = "Microsoft.UI.Reactor";
    private const string ElementExtensionsName = "ElementExtensions";
    private const string FactoriesName = "Factories";
    private const string KeyedMemoTypeName = "KeyedMemoElement";
    private const string ReactorCoreNamespace = "Microsoft.UI.Reactor.Core";

    /// <summary>The <c>where</c> phrase for a value replaced later in its own chain.</summary>
    internal const string SameChainPhrase = "later in this chain";

    /// <summary>
    /// Generic <c>ElementExtensions</c> modifier → the <see cref="ModifierSchema"/> slots it writes.
    /// A <c>Name/N</c> key pins the overload with N parameters (after <c>this</c>) where overloads
    /// differ; a bare name covers every overload. Slots outside <see cref="LayeredSlots"/> may
    /// appear (<c>WithToolTip/2</c> writes <c>RichToolTip</c>): such a call can replace an earlier
    /// value but is never reported itself. Kept in step with the source by
    /// <c>OverlappingModifierAnalyzerTests.Writers_Match_The_ElementExtensions_Source</c>.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string[]> Writers =
        new Dictionary<string, string[]>(System.StringComparer.Ordinal)
        {
            ["AccessibilityHidden"] = new[] { "AccessibilityView" },
            ["AccessibilityView"] = new[] { "AccessibilityView" },
            ["AccessKey"] = new[] { "AccessKey" },
            ["AutomationId"] = new[] { "AutomationId" },
            ["AutomationName"] = new[] { "AutomationName" },
            ["Background"] = new[] { "Background" },
            ["BorderBrush"] = new[] { "BorderBrush" },
            ["BorderInlineStart"] = new[] { "BorderInlineStart" },
            ["BorderThickness"] = new[] { "BorderThickness" },
            ["Center"] = new[] { "HorizontalAlignment", "VerticalAlignment" },
            ["CenterPoint"] = new[] { "CenterPoint" },
            ["CornerRadius"] = new[] { "CornerRadius" },
            ["Disabled"] = new[] { "IsEnabled" },
            ["FontFamily"] = new[] { "FontFamily" },
            ["FontSize"] = new[] { "FontSize" },
            ["FontWeight"] = new[] { "FontWeight" },
            ["Foreground"] = new[] { "Foreground" },
            ["FullDescription"] = new[] { "FullDescription" },
            ["HAlign"] = new[] { "HorizontalAlignment" },
            ["HeadingLevel"] = new[] { "HeadingLevel" },
            ["Height"] = new[] { "Height" },
            ["HelpText"] = new[] { "HelpText" },
            ["HierarchyLevel"] = new[] { "Level" },
            ["HorizontalAlignment"] = new[] { "HorizontalAlignment" },
            ["HorizontalContentAlignment"] = new[] { "HorizontalContentAlignment" },
            ["IsDragRegion"] = new[] { "IsDragRegion" },
            ["IsEnabled"] = new[] { "IsEnabled" },
            ["IsHitTestVisible"] = new[] { "IsHitTestVisible" },
            ["IsTabStop"] = new[] { "IsTabStop" },
            ["IsVisible"] = new[] { "IsVisible" },
            ["ItemStatus"] = new[] { "ItemStatus" },
            ["LabeledBy"] = new[] { "LabeledBy" },
            ["Landmark"] = new[] { "LandmarkType" },
            ["LiveRegion"] = new[] { "LiveSetting" },
            ["Margin"] = new[] { "Margin" },
            ["MarginInlineEnd"] = new[] { "MarginInlineEnd" },
            ["MarginInlineStart"] = new[] { "MarginInlineStart" },
            ["MaxHeight"] = new[] { "MaxHeight" },
            ["MaxWidth"] = new[] { "MaxWidth" },
            ["MinHeight"] = new[] { "MinHeight" },
            ["MinWidth"] = new[] { "MinWidth" },
            ["Opacity"] = new[] { "Opacity" },
            ["Padding"] = new[] { "Padding" },
            ["PaddingInlineEnd"] = new[] { "PaddingInlineEnd" },
            ["PaddingInlineStart"] = new[] { "PaddingInlineStart" },
            ["PositionInSet"] = new[] { "PositionInSet", "SizeOfSet" },
            ["RequestedTheme"] = new[] { "RequestedTheme" },
            ["Required"] = new[] { "IsRequiredForForm" },
            ["Rotation"] = new[] { "Rotation" },
            ["Scale"] = new[] { "Scale" },
            ["Size"] = new[] { "Width", "Height" },
            ["SoundMode"] = new[] { "ElementSoundMode" },
            ["TabIndex"] = new[] { "TabIndex" },
            ["TabNavigation"] = new[] { "TabFocusNavigation" },
            ["ToolTip/1"] = new[] { "ToolTip" },
            ["ToolTip/2"] = new[] { "ToolTip", "ToolTipPlacement" },
            ["ToolTipPlacement"] = new[] { "ToolTipPlacement" },
            ["TransformOrigin"] = new[] { "TransformOrigin" },
            ["Translation"] = new[] { "Translation" },
            ["VAlign"] = new[] { "VerticalAlignment" },
            ["VerticalAlignment"] = new[] { "VerticalAlignment" },
            ["VerticalContentAlignment"] = new[] { "VerticalContentAlignment" },
            ["Visible"] = new[] { "IsVisible" },
            ["Width"] = new[] { "Width" },
            ["WithBorder"] = new[] { "BorderBrush", "BorderThickness" },
            ["WithToolTip/2"] = new[] { "RichToolTip", "ToolTipPlacement" },
            ["XYFocusKeyboardNavigation"] = new[] { "XYFocusKeyboardNavigation" },
        };

    /// <summary>
    /// The slots a wrapper's declaration wins on a shared target (spec 067 §6.3): every schema slot
    /// but behaviours, reference edges and the element-content slots, which apply per layer.
    /// </summary>
    internal static readonly ImmutableHashSet<string> LayeredSlots = ModifierSchema.Slots
        .Where(s => s.Shape != ApplyShape.Behavior
            && s.Shape != ApplyShape.ReferenceEdge
            && s.ClrType != ReactorCoreNamespace + ".Element")
        .Select(s => s.Name)
        .ToImmutableHashSet(System.StringComparer.Ordinal);

    /// <summary>
    /// Inline edge → the physical slot of its composite family (<c>MarginInlineStart</c> →
    /// <c>Margin</c>). The physical slot is the one that writes its own name's property.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> PhysicalOfInlineEdge = BuildPhysicalOfInlineEdge();

    /// <summary>Modifier names worth a syntactic look, the keys of <see cref="Writers"/> without arity.</summary>
    private static readonly ImmutableHashSet<string> WriterNames = Writers.Keys
        .Select(k => k.IndexOf('/') is var slash && slash >= 0 ? k.Substring(0, slash) : k)
        .ToImmutableHashSet(System.StringComparer.Ordinal);

    /// <summary>Shared-target decorator factories on <c>Factories</c>, by their target parameter.</summary>
    private static readonly ImmutableHashSet<string> FlyoutFactories =
        ImmutableHashSet.Create(System.StringComparer.Ordinal, "Flyout", "MenuFlyout", "CommandBarFlyout");

    private const string MemoFactory = "Memo";

    private static readonly LocalizableString Title =
        "A later modifier replaces this one, so its value has no effect";

    private static readonly LocalizableString MessageFormat =
        "'{0}' is overridden by '{1}' {2}, so it has no effect. {3}.";

    private static readonly LocalizableString Description =
        "A common property modifier keeps one value per element, and the last declaration wins: in " +
        "'TextBlock(t).Width(100).Width(50)' the width is 50. A flyout decorator or keyed " +
        "'Memo(key, factory)' puts its modifiers on the control of the element it wraps and applies " +
        "them last, so 'Flyout(TextBlock(t).Width(100), menu).Width(50)' is 50 too. The earlier value " +
        "is dead code. Remove it, or keep the call that should win. Composite families compose: a later " +
        "'.MarginInlineStart(...)' overlays an earlier '.Margin(...)', so only a declaration the later " +
        "ones fully replace is reported.";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        Title,
        MessageFormat,
        "Reactor.Modifier",
        // Info, like REACTOR_MOD_001: last-wins is well defined, so this is a nudge about dead code.
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: Description);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static Dictionary<string, string> BuildPhysicalOfInlineEdge()
    {
        var map = new Dictionary<string, string>(System.StringComparer.Ordinal);
        foreach (var family in ModifierSchema.Slots.Where(s => s.CompositeFamily is not null).GroupBy(s => s.CompositeFamily))
        {
            var physical = family.Single(s => s.Receivers.Count > 0 && s.Receivers[0].Property == s.Name);
            foreach (var edge in family.Where(s => s != physical))
                map[edge.Name] = physical.Name;
        }
        return map;
    }

    // ── Model ──────────────────────────────────────────────────────────────

    /// <summary>One modifier call in a chain.</summary>
    private sealed class Call
    {
        public Call(InvocationExpressionSyntax node, MemberAccessExpressionSyntax access, string[] slots)
        {
            Node = node;
            Access = access;
            Slots = slots;
            Reportable = slots.All(LayeredSlots.Contains);
        }

        public InvocationExpressionSyntax Node { get; }
        public MemberAccessExpressionSyntax Access { get; }
        public string[] Slots { get; }

        /// <summary>Every slot it writes layers, so the call as a whole can be dead.</summary>
        public bool Reportable { get; }

        public bool Reported { get; set; }
    }

    /// <summary>The modifier calls one element carries in a shared-target stack.</summary>
    private sealed class Layer
    {
        public Layer(List<Call> calls, string? wrapper)
        {
            Calls = calls;
            Wrapper = wrapper;
        }

        public List<Call> Calls { get; }

        /// <summary>The factory that built this layer's element (<c>Flyout</c>, <c>Memo</c>), or null for the target.</summary>
        public string? Wrapper { get; }
    }

    // ── Entry ──────────────────────────────────────────────────────────────

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        // Start from the top of a chain only; the walk below covers the links under it.
        if (IsReceiverOfFluentCall(invocation))
            return;

        // Cheap syntactic gate: two candidate modifier names somewhere in the chain or the
        // shared-target chains under it.
        if (CountCandidateNames(invocation, budget: 2) < 2)
            return;

        var model = context.SemanticModel;
        var ct = context.CancellationToken;

        // A chain that is the target of a shared-target wrapper is analysed from the wrapper's chain.
        if (IsTargetOfSharedWrapper(invocation, model, ct))
            return;

        var stack = Collect(invocation, model, context, ct);
        if (stack.Count > 1)
            ReportAcrossLayers(stack, context);
    }

    /// <summary>
    /// Analyses the chain ending at <paramref name="top"/> on its own, recurses into a shared
    /// wrapper's target, and returns the layer stack (innermost first) usable across layers: empty
    /// when this chain has a stop.
    /// </summary>
    private static List<Layer> Collect(ExpressionSyntax top, SemanticModel model, SyntaxNodeAnalysisContext context, System.Threading.CancellationToken ct)
    {
        var (segments, root, clean) = ParseChain(top, model, ct);
        foreach (var segment in segments)
            ReportWithinSegment(segment, context);

        var stack = new List<Layer>();
        string? wrapper = null;
        if (TryGetSharedTarget(root, model, ct, out var target, out var wrapperName))
        {
            var inner = Collect(target, model, context, ct);
            if (clean)
            {
                stack.AddRange(inner);
                wrapper = wrapperName;
            }
        }

        if (!clean)
            return new List<Layer>();
        stack.Add(new Layer(segments.Count == 0 ? new List<Call>() : segments[0], wrapper));
        return stack;
    }

    // ── Chain walk ─────────────────────────────────────────────────────────

    /// <summary>
    /// Splits the chain ending at <paramref name="top"/> into segments of modifier calls (source
    /// order) separated by stops, and returns its root expression. <c>clean</c> is false when the
    /// chain has a stop.
    /// </summary>
    private static (List<List<Call>> Segments, ExpressionSyntax Root, bool Clean) ParseChain(
        ExpressionSyntax top, SemanticModel model, System.Threading.CancellationToken ct)
    {
        var segments = new List<List<Call>> { new List<Call>() };
        var expr = Unparenthesize(top);
        while (expr is InvocationExpressionSyntax
               {
                   Expression: MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access,
               } invocation)
        {
            var method = model.GetSymbolInfo(invocation, ct).Symbol as IMethodSymbol;
            // A static call such as `Factories.Flyout(...)` is the root, not a link.
            if (method is { IsStatic: true, ReducedFrom: null })
                break;

            switch (Classify(method, access))
            {
                case LinkKind.Modifier:
                    segments[segments.Count - 1].Add(new Call(invocation, access, LookupWriters(method!)!));
                    break;
                case LinkKind.Stop:
                    segments.Add(new List<Call>());
                    break;
            }
            expr = Unparenthesize(access.Expression);
        }

        // Walked outermost-first; flip to source order (innermost link first, then outward).
        segments.Reverse();
        foreach (var segment in segments)
            segment.Reverse();
        return (segments, expr, segments.Count == 1);
    }

    private enum LinkKind { Modifier, Neutral, Stop }

    private static LinkKind Classify(IMethodSymbol? method, MemberAccessExpressionSyntax access)
    {
        if (method?.ReducedFrom is not { } extension)
            return LinkKind.Stop;
        if (!IsInReactorNamespace(extension.ContainingType)
            || !SymbolEqualityComparer.Default.Equals(method.ReturnType, method.ReceiverType))
            return LinkKind.Stop;
        if (WriterNames.Contains(access.Name.Identifier.ValueText) && LookupWriters(method) is not null)
            return LinkKind.Modifier;
        return LinkKind.Neutral;
    }

    /// <summary>The slots the generic <c>ElementExtensions</c> modifier <paramref name="method"/> writes, or null.</summary>
    internal static string[]? LookupWriters(IMethodSymbol method)
    {
        var extension = method.ReducedFrom ?? method;
        if (!extension.IsGenericMethod
            || extension.ContainingType is not { Name: ElementExtensionsName } type
            || type.ContainingNamespace?.ToDisplayString() != ReactorNamespace)
            return null;

        // A ThemeRef overload records a theme binding, and an ElementRef overload a reference edge:
        // neither is the modifier field the other overloads write.
        foreach (var parameter in method.Parameters)
        {
            var parameterType = parameter.Type is IArrayTypeSymbol array ? array.ElementType : parameter.Type;
            if (parameterType.Name is "ThemeRef" or "ElementRef" && IsInReactorNamespace(parameterType))
                return null;
        }

        return LookupWriters(method.Name, method.Parameters.Length);
    }

    /// <summary>The <see cref="Writers"/> row for <paramref name="name"/> with <paramref name="arity"/> parameters after <c>this</c>.</summary>
    internal static string[]? LookupWriters(string name, int arity) =>
        Writers.TryGetValue(name + "/" + arity, out var exact) ? exact
        : Writers.TryGetValue(name, out var any) ? any
        : null;

    private static bool IsInReactorNamespace(ISymbol symbol)
    {
        var ns = symbol.ContainingNamespace?.ToDisplayString();
        return ns is not null && (ns == ReactorNamespace || ns.StartsWith(ReactorNamespace + ".", System.StringComparison.Ordinal));
    }

    private static bool IsReceiverOfFluentCall(ExpressionSyntax node)
    {
        var current = node;
        while (current.Parent is ParenthesizedExpressionSyntax paren)
            current = paren;
        return current.Parent is MemberAccessExpressionSyntax access
            && access.Expression == current
            && access.Parent is InvocationExpressionSyntax;
    }

    private static ExpressionSyntax Unparenthesize(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax paren)
            expression = paren.Expression;
        return expression;
    }

    // ── Shared targets ─────────────────────────────────────────────────────

    /// <summary>
    /// When <paramref name="root"/> is a shared-target wrapper (<c>Flyout</c>, <c>MenuFlyout</c>,
    /// <c>CommandBarFlyout</c> with its <c>target</c>, or a keyed <c>Memo(key, () =&gt; …)</c> with a
    /// movable factory body), returns the wrapped element's expression.
    /// </summary>
    private static bool TryGetSharedTarget(
        ExpressionSyntax root,
        SemanticModel model,
        System.Threading.CancellationToken ct,
        out ExpressionSyntax target,
        out string wrapper)
    {
        target = null!;
        wrapper = null!;
        if (root is not InvocationExpressionSyntax invocation || CalleeName(invocation) is not { } name)
            return false;

        ExpressionSyntax? candidate = null;
        if (FlyoutFactories.Contains(name))
            candidate = TargetArgument(invocation);
        else if (name == MemoFactory
                 && MemoWrapperModifierAnalyzer.TryGetMovableFactory(invocation, out _, out _, out var body))
            candidate = body;
        if (candidate is null)
            return false;

        if (model.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol factory
            || factory.ContainingType is not { Name: FactoriesName } factories
            || factories.ContainingNamespace?.ToDisplayString() != ReactorNamespace)
            return false;
        if (name == MemoFactory
            && !(factory.ReturnType.Name == KeyedMemoTypeName
                 && factory.ReturnType.ContainingNamespace?.ToDisplayString() == ReactorCoreNamespace))
            return false;

        target = Unparenthesize(candidate);
        wrapper = name;
        return true;
    }

    private static ExpressionSyntax? TargetArgument(InvocationExpressionSyntax invocation)
    {
        var arguments = invocation.ArgumentList.Arguments;
        foreach (var argument in arguments)
        {
            if (argument.NameColon?.Name.Identifier.ValueText == "target")
                return argument.Expression;
        }
        return arguments.Count > 0 && arguments[0].NameColon is null ? arguments[0].Expression : null;
    }

    private static string? CalleeName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        IdentifierNameSyntax id => id.Identifier.ValueText,
        GenericNameSyntax generic => generic.Identifier.ValueText,
        MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        _ => null,
    };

    private static bool IsTargetOfSharedWrapper(ExpressionSyntax top, SemanticModel model, System.Threading.CancellationToken ct)
    {
        for (var node = top.Parent; node is not null; node = node.Parent)
        {
            if (node is InvocationExpressionSyntax owner && owner.ArgumentList.Span.Contains(top.Span))
            {
                if (CalleeName(owner) is not { } name || !(FlyoutFactories.Contains(name) || name == MemoFactory))
                    return false;
                return TryGetSharedTarget(owner, model, ct, out var target, out _) && target == Unparenthesize(top);
            }
            if (node is StatementSyntax and not ReturnStatementSyntax and not BlockSyntax)
                return false;
        }
        return false;
    }

    // ── Syntactic gate ─────────────────────────────────────────────────────

    private static int CountCandidateNames(ExpressionSyntax top, int budget)
    {
        var count = 0;
        var expr = Unparenthesize(top);
        while (expr is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } invocation)
        {
            if (WriterNames.Contains(access.Name.Identifier.ValueText) && ++count >= budget)
                return count;
            if (access.Expression is not InvocationExpressionSyntax and not ParenthesizedExpressionSyntax)
            {
                expr = invocation;
                break;
            }
            expr = Unparenthesize(access.Expression);
        }

        if (expr is InvocationExpressionSyntax root && CalleeName(root) is { } name)
        {
            ExpressionSyntax? inner = null;
            if (FlyoutFactories.Contains(name))
                inner = TargetArgument(root);
            else if (name == MemoFactory && MemoWrapperModifierAnalyzer.TryGetMovableFactory(root, out _, out _, out var body))
                inner = body;
            if (inner is not null)
                count += CountCandidateNames(inner, budget - count);
        }
        return count;
    }

    // ── Reporting ──────────────────────────────────────────────────────────

    private static void ReportWithinSegment(List<Call> segment, SyntaxNodeAnalysisContext context)
    {
        for (var i = 0; i < segment.Count; i++)
        {
            var call = segment[i];
            if (!call.Reportable)
                continue;

            Call? winner = null;
            var covered = true;
            foreach (var slot in call.Slots)
            {
                var writer = LastWriter(segment, i + 1, slot);
                if (writer is null) { covered = false; break; }
                winner ??= writer;
            }
            if (!covered || winner is null)
                continue;

            call.Reported = true;
            Report(context, call, winner, SameChainPhrase, "Remove the earlier call");
        }
    }

    private static void ReportAcrossLayers(List<Layer> stack, SyntaxNodeAnalysisContext context)
    {
        for (var layerIndex = 0; layerIndex < stack.Count - 1; layerIndex++)
        {
            var calls = stack[layerIndex].Calls;
            for (var i = 0; i < calls.Count; i++)
            {
                var call = calls[i];
                if (!call.Reportable || call.Reported)
                    continue;

                Call? winner = null;
                string? winnerWrapper = null;
                var covered = true;
                foreach (var slot in call.Slots)
                {
                    if (LastWriter(calls, i + 1, slot) is not null)
                        continue;

                    // The outermost layer that replaces the slot wins.
                    Call? outer = null;
                    string? outerWrapper = null;
                    for (var j = stack.Count - 1; j > layerIndex && outer is null; j--)
                    {
                        outer = LastWriter(stack[j].Calls, 0, slot)
                            ?? (PhysicalOfInlineEdge.TryGetValue(slot, out var physical) ? LastWriter(stack[j].Calls, 0, physical) : null);
                        outerWrapper = stack[j].Wrapper;
                    }
                    if (outer is null) { covered = false; break; }
                    if (winner is null)
                    {
                        winner = outer;
                        winnerWrapper = outerWrapper;
                    }
                }
                if (!covered || winner is null)
                    continue;

                call.Reported = true;
                Report(context, call, winner,
                    $"on the enclosing '{winnerWrapper}(...)', which shares this control and applies last",
                    "Remove one of the two calls");
            }
        }
    }

    private static Call? LastWriter(List<Call> calls, int from, string slot)
    {
        for (var k = calls.Count - 1; k >= from; k--)
        {
            if (System.Array.IndexOf(calls[k].Slots, slot) >= 0)
                return calls[k];
        }
        return null;
    }

    private static void Report(SyntaxNodeAnalysisContext context, Call dead, Call winner, string where, string advice)
    {
        var span = TextSpan.FromBounds(dead.Access.OperatorToken.SpanStart, dead.Node.Span.End);
        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            Location.Create(dead.Node.SyntaxTree, span),
            CallText(dead),
            CallText(winner),
            where,
            advice));
    }

    /// <summary><c>.Name(args)</c> on one line, shortened past 40 characters.</summary>
    internal static string CallText(InvocationExpressionSyntax invocation, MemberAccessExpressionSyntax access)
    {
        var text = new StringBuilder(".").Append(access.Name.Identifier.ValueText);
        var whitespace = false;
        foreach (var c in invocation.ArgumentList.ToString())
        {
            if (char.IsWhiteSpace(c))
            {
                whitespace = true;
                continue;
            }
            if (whitespace && text[text.Length - 1] is not '(' and not '[' && c is not ')' and not ']' and not ',')
                text.Append(' ');
            whitespace = false;
            text.Append(c);
        }
        return text.Length <= 40 ? text.ToString() : text.ToString(0, 36) + "...)";
    }

    private static string CallText(Call call) => CallText(call.Node, call.Access);
}
