using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>
/// REACTOR_A11Y_001: Icon-only buttons need <c>.AutomationName()</c> for screen readers.
/// Detects <c>Button(icon, action)</c> where the first argument is not a string
/// (literal or <c>string</c>-typed expression, e.g. a localized resource lookup)
/// and no <c>.AutomationName()</c> is present in the fluent chain.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class IconButtonAccessibilityAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_A11Y_001";

    private static readonly LocalizableString Title =
        "Icon-only button needs an accessible name";
    private static readonly LocalizableString MessageFormat =
        "Icon-only buttons need .AutomationName() for screen readers";
    private static readonly LocalizableString Description =
        "Buttons whose content is an icon or element (not a text string) must have " +
        ".AutomationName() so screen readers can announce them.";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        Title,
        MessageFormat,
        "Microsoft.UI.Reactor.Accessibility",
        DiagnosticSeverity.Warning,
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

    // <snippet:a11y-rule>
    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        // Match: Button(expr, action) as a factory call (IdentifierNameSyntax, not member access)
        if (invocation.Expression is not IdentifierNameSyntax identifier)
            return;
        if (identifier.Identifier.Text != "Button")
            return;

        var args = invocation.ArgumentList.Arguments;
        if (args.Count != 2)
            return;

        // If the first argument is a string literal, it's a text button — no diagnostic needed
        var firstArg = args[0].Expression;
        if (firstArg is LiteralExpressionSyntax literal
            && literal.IsKind(SyntaxKind.StringLiteralExpression))
            return;

        // Check the fluent chain for .AutomationName()
        if (HasModifierInChain(invocation, "AutomationName"))
            return;

        // Button(string label, action) is a text button even when the label is not a
        // literal (for example a localized resource lookup); its content names it.
        if (IsStringTyped(firstArg, context))
            return;

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            invocation.GetLocation()));
    }

    private static bool IsStringTyped(ExpressionSyntax expression, SyntaxNodeAnalysisContext context)
    {
        // ConvertedType covers a label type with an implicit conversion to string that
        // binds to the Button(string, ...) overload.
        var info = context.SemanticModel.GetTypeInfo(expression, context.CancellationToken);
        return info.Type?.SpecialType == SpecialType.System_String
            || info.ConvertedType?.SpecialType == SpecialType.System_String;
    }
    // </snippet:a11y-rule>

    private static bool HasModifierInChain(SyntaxNode node, params string[] modifierNames)
    {
        var current = node.Parent;
        while (current is not null)
        {
            if (current is InvocationExpressionSyntax inv
                && inv.Expression is MemberAccessExpressionSyntax ma
                && modifierNames.Contains(ma.Name.Identifier.Text))
                return true;

            if (current is StatementSyntax or MemberDeclarationSyntax)
                break;

            current = current.Parent;
        }
        return false;
    }
}

/// <summary>
/// REACTOR_A11Y_002: Images need alt text or <c>.AccessibilityHidden()</c>.
/// Detects <c>Image(uri)</c> factory calls without <c>.AutomationName()</c> or
/// <c>.AccessibilityHidden()</c> in the fluent chain.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ImageAccessibilityAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_A11Y_002";

    private static readonly LocalizableString Title =
        "Image needs alt text or AccessibilityHidden()";
    private static readonly LocalizableString MessageFormat =
        "Images need .AutomationName() for alt text, or .AccessibilityHidden() if decorative";
    private static readonly LocalizableString Description =
        "Images must have an accessible name for screen readers, or be explicitly " +
        "marked as decorative with .AccessibilityHidden().";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        Title,
        MessageFormat,
        "Microsoft.UI.Reactor.Accessibility",
        DiagnosticSeverity.Warning,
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

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        if (invocation.Expression is not IdentifierNameSyntax identifier)
            return;
        if (identifier.Identifier.Text != "Image")
            return;

        // Check the fluent chain for .AutomationName() or .AccessibilityHidden()
        if (HasModifierInChain(invocation, "AutomationName", "AccessibilityHidden"))
            return;

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            invocation.GetLocation()));
    }

    private static bool HasModifierInChain(SyntaxNode node, params string[] modifierNames)
    {
        var current = node.Parent;
        while (current is not null)
        {
            if (current is InvocationExpressionSyntax inv
                && inv.Expression is MemberAccessExpressionSyntax ma
                && modifierNames.Contains(ma.Name.Identifier.Text))
                return true;

            if (current is StatementSyntax or MemberDeclarationSyntax)
                break;

            current = current.Parent;
        }
        return false;
    }
}

/// <summary>
/// REACTOR_A11Y_003: Form fields need a label for screen readers.
/// Detects <c>TextBox(...)</c>, <c>NumberBox(...)</c>, <c>PasswordBox(...)</c>,
/// <c>AutoSuggestBox(...)</c>, <c>ComboBox(...)</c>, and <c>ToggleSwitch(...)</c> factory calls
/// without a header (argument, <c>.Header()</c>, or <c>with { Header = ... }</c>),
/// <c>.AutomationName()</c>, or <c>.LabeledBy()</c>. A <c>ToggleSwitch</c> is also labeled by its
/// on/off content, which WinUI's peer and Reactor's caption mirror both use as its name. A field
/// passed into a call that names it at runtime — a factory declaring <c>[NamesContentFrom]</c>,
/// such as <c>FormField(field, label: ...)</c> or a Community Toolkit
/// <c>SettingsCard(header: ..., content: field)</c> wrapper, or a source helper that applies a
/// label modifier to that parameter — is labeled too.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FormFieldLabelAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_A11Y_003";

    private static readonly LocalizableString Title =
        "Form field needs a label";
    private static readonly LocalizableString MessageFormat =
        "Form fields need a header, .AutomationName(), or .LabeledBy() for screen readers";
    private static readonly LocalizableString Description =
        "Form input fields must be labeled so screen readers can announce their purpose. " +
        "Use a header (header: argument or .Header()), .AutomationName(), or .LabeledBy() to " +
        "associate a label. A ToggleSwitch is also labeled by its on/off content.";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        Title,
        MessageFormat,
        "Microsoft.UI.Reactor.Accessibility",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description);

    // ComboBox and ToggleSwitch were added for issue #1007. A ComboBox's UIA Name comes only from
    // an explicit name or its Header — PlaceholderText feeds HelpText, not Name — so a placeholder
    // does not satisfy the rule for it (nor for any other field).
    private static readonly ImmutableHashSet<string> FormFieldMethods =
        ImmutableHashSet.Create(
            "TextBox", "NumberBox", "PasswordBox", "AutoSuggestBox", "ComboBox", "ToggleSwitch");

    private static readonly ImmutableHashSet<string> HeaderLabels =
        ImmutableHashSet.Create("header", "Header");

    // ToggleSwitchAutomationPeer names the switch from Header, then OnContent, then OffContent.
    private static readonly ImmutableHashSet<string> ToggleSwitchLabels =
        ImmutableHashSet.Create("header", "Header", "onContent", "OnContent", "offContent", "OffContent");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        if (invocation.Expression is not IdentifierNameSyntax identifier)
            return;
        var factory = identifier.Identifier.Text;
        if (!FormFieldMethods.Contains(factory))
            return;

        var labels = factory == "ToggleSwitch" ? ToggleSwitchLabels : HeaderLabels;

        if (HasLabelArgument(context, invocation, factory, labels))
            return;

        // Check the field's own fluent chain for a label-bearing modifier or `with` initializer.
        //
        // `.Header(...)` counts: TextBox/ComboBox/Slider/ToggleSwitch/PasswordBox/AutoSuggestBox
        // all expose it (ElementExtensions.cs), and it renders a *visible* label that WinUI already
        // projects to the field's automation name. Omitting it here made the rule demand a
        // redundant `.AutomationName("Password")` next to a `.Header("Password")` that was doing
        // the job, which is worse guidance than the rule was written to give. The match is on the
        // exact identifier, so `PaneHeader` / `TabStripHeader` / `RightHeader` do not satisfy it.
        var outermost = ScanOwnChain(
            invocation, labels, out var labeled, out var wrapped, context.SemanticModel, context.CancellationToken);
        if (labeled)
            return;

        // Once the field is wrapped (`.ShowErrors()`), anything outside labels the wrapper.
        if (!wrapped && IsLabeledByEnclosingCall(context, outermost))
            return;

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            invocation.GetLocation()));
    }

    private static readonly string[] LabelModifiers = { "Header", "AutomationName", "LabeledBy" };

    /// <summary>
    /// Walks outward through the field's own expression — fluent calls, <c>with</c>, parentheses,
    /// casts, <c>!</c>, and <c>?:</c> branches — and returns the outermost node of it.
    /// <paramref name="labeled"/> is set when a link of that chain is a label modifier or a
    /// <c>with</c> initializer assigning a label property. The walk stops at the first node that
    /// is not part of the field's own value, so a label on an enclosing container
    /// (<c>Expander(ComboBox(items)).Header("Advanced")</c>) does not count for the field.
    /// With a <paramref name="model"/>, it also stops before a fluent call that returns a
    /// different element (<c>.ShowErrors()</c> wraps the field in a
    /// <c>ValidationVisualizerElement</c>) and sets <paramref name="wrapped"/>: past that point a
    /// label names the wrapper. Without one, the whole value expression is walked, which is what
    /// discarded-result detection needs.
    /// </summary>
    private static ExpressionSyntax ScanOwnChain(
        InvocationExpressionSyntax field,
        ImmutableHashSet<string> labels,
        out bool labeled,
        out bool wrapped,
        SemanticModel? model = null,
        System.Threading.CancellationToken ct = default)
    {
        labeled = false;
        wrapped = false;
        ExpressionSyntax node = field;
        while (true)
        {
            switch (node.Parent)
            {
                case MemberAccessExpressionSyntax ma
                    when ma.Expression == node
                        && ma.Parent is InvocationExpressionSyntax chained
                        && chained.Expression == ma:
                    if (LabelModifiers.Contains(ma.Name.Identifier.ValueText))
                    {
                        labeled = true;
                    }
                    else if (model is not null && IsWrappingCall(model, node, chained, ct))
                    {
                        wrapped = true;
                        return node;
                    }
                    node = chained;
                    continue;
                case WithExpressionSyntax withExpr when withExpr.Expression == node:
                    if (WithSetsLabel(withExpr, labels))
                        labeled = true;
                    node = withExpr;
                    continue;
                case ParenthesizedExpressionSyntax parenthesized:
                    node = parenthesized;
                    continue;
                case CastExpressionSyntax cast when cast.Expression == node:
                    node = cast;
                    continue;
                case PostfixUnaryExpressionSyntax suppress
                    when suppress.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    node = suppress;
                    continue;
                case ConditionalExpressionSyntax conditional
                    when conditional.WhenTrue == node || conditional.WhenFalse == node:
                    node = conditional;
                    continue;
            }
            return node;
        }
    }

    /// <summary>
    /// True when <paramref name="call"/> (a fluent call on <paramref name="receiver"/>) binds to a
    /// method that returns a different element than it was given. Unbound calls (dynamic,
    /// mid-edit) are not treated as wrapping.
    /// </summary>
    private static bool IsWrappingCall(
        SemanticModel model, ExpressionSyntax receiver, InvocationExpressionSyntax call,
        System.Threading.CancellationToken ct)
    {
        if (model.GetSymbolInfo(call, ct).Symbol is not IMethodSymbol method
            || model.GetTypeInfo(receiver, ct).Type is not { TypeKind: not TypeKind.Error } receiverType)
            return false;
        return !PreservesReceiver(method, receiverType);
    }

    /// <summary>
    /// True for Reactor's <c>T M&lt;T&gt;(this T)</c> modifier shape, or any method returning
    /// exactly its receiver's type.
    /// </summary>
    private static bool PreservesReceiver(IMethodSymbol method, ITypeSymbol receiverType)
    {
        var original = method.ReducedFrom ?? method;
        if (original.IsExtensionMethod
            && original.Parameters.Length > 0
            && original.Parameters[0].Type is ITypeParameterSymbol
            && SymbolEqualityComparer.Default.Equals(original.ReturnType, original.Parameters[0].Type))
            return true;
        return SymbolEqualityComparer.Default.Equals(method.ReturnType, receiverType);
    }

    /// <summary>
    /// True for <c>(Field(...) with { Header = "..." })</c> — the record-initializer spelling of a
    /// header, which the docs use for controls without a fluent <c>.Header()</c>.
    /// </summary>
    private static bool WithSetsLabel(WithExpressionSyntax withExpr, ImmutableHashSet<string> labels)
    {
        foreach (var expression in withExpr.Initializer.Expressions)
        {
            if (expression is AssignmentExpressionSyntax { Left: IdentifierNameSyntax property } assignment
                && labels.Contains(property.Identifier.ValueText)
                && !IsNullLiteral(assignment.Right))
                return true;
        }
        return false;
    }

    /// <summary>
    /// True when a label-bearing parameter (<paramref name="labels"/>) receives a non-null argument,
    /// whether named or positional. Positional arguments are mapped through the bound method so
    /// <c>TextBox(v, set, "placeholder", "Header")</c> counts; when binding fails (dynamic
    /// arguments, mid-edit code) the Reactor factory layout is assumed instead.
    /// </summary>
    private static bool HasLabelArgument(
        SyntaxNodeAnalysisContext context,
        InvocationExpressionSyntax invocation,
        string factory,
        ImmutableHashSet<string> labels)
    {
        var args = invocation.ArgumentList.Arguments;
        if (args.Count == 0)
            return false;

        IMethodSymbol? method = null;
        var resolved = false;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (IsNullLiteral(arg.Expression))
                continue;

            if (arg.NameColon is null && !resolved)
            {
                method = ResolveMethod(context, invocation);
                resolved = true;
            }

            var parameterName = ParameterName(arg, i, method)
                ?? (method is null ? ReactorPositionalParameter(factory, i) : null);
            if (parameterName is not null && labels.Contains(parameterName))
                return true;
        }
        return false;
    }

    /// <summary>
    /// True when the field's outermost expression (<see cref="ScanOwnChain"/>) is passed straight
    /// into a call that labels it:
    /// <list type="bullet">
    /// <item>a labeling container, one whose factory declares <c>[NamesContentFrom]</c>
    /// (<see cref="ContentLabel"/>) such as Reactor's <c>FormField(content, label: "...")</c>,
    /// given a string-typed label;</item>
    /// <item>a helper declared in source whose body applies <c>.AutomationName</c>,
    /// <c>.Header</c>, or <c>.LabeledBy</c> to the very parameter the field is bound to — e.g. a
    /// <c>SettingsRow(string label, Element control) =&gt; HStack(TextBlock(label),
    /// control.AutomationName(label))</c>.</item>
    /// </list>
    /// A plain container (<c>VStack</c>, <c>HStack</c>, …) is neither, so a field merely sitting
    /// next to a caption <c>TextBlock</c> is still reported. A field inside an explicit array or
    /// collection expression (<c>Panel(new Element[] { field })</c>, <c>Panel([field])</c>) is
    /// traced to that argument, the same as a <c>params</c> element.
    /// </summary>
    private static bool IsLabeledByEnclosingCall(
        SyntaxNodeAnalysisContext context, ExpressionSyntax node)
    {
        switch (node.Parent)
        {
            case InitializerExpressionSyntax
            {
                Parent: ExpressionSyntax creation and (ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax),
            }:
                node = creation;
                break;
            case ExpressionElementSyntax { Parent: CollectionExpressionSyntax collection }:
                node = collection;
                break;
        }

        if (node.Parent is not ArgumentSyntax
            {
                Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call } list,
            } argument)
            return false;

        var method = ResolveMethod(context, call);
        if (method is null)
            return false;

        var parameterName = ParameterName(argument, list.Arguments.IndexOf(argument), method);
        if (parameterName is null)
            return false;

        if (ContentLabel(method) is { } declared)
        {
            if (!string.Equals(parameterName, declared.Content, StringComparison.OrdinalIgnoreCase))
                return false;
            var args = list.Arguments;
            bool stringLabel = false, elementLabel = false;
            for (var i = 0; i < args.Count; i++)
            {
                var name = ParameterName(args[i], i, method);
                if (name is null || IsNullLiteral(args[i].Expression))
                    continue;
                // A text-or-element slot's element form (`headerContent:`) wins over the string, so
                // the container's label is an element and doesn't name the content.
                if (string.Equals(name, declared.ElementLabel, StringComparison.OrdinalIgnoreCase))
                    elementLabel = true;
                // String-typed only: an element label (an icon, a TextBlock) names nothing.
                else if (string.Equals(name, declared.Label, StringComparison.OrdinalIgnoreCase)
                    && context.SemanticModel.GetTypeInfo(args[i].Expression, context.CancellationToken)
                        .Type?.SpecialType == SpecialType.System_String)
                    stringLabel = true;
            }
            return FinalLabelIsString(call, declared.Label, declared.ElementLabel, stringLabel, elementLabel,
                value => context.SemanticModel.GetTypeInfo(value, context.CancellationToken)
                    .Type?.SpecialType == SpecialType.System_String);
        }

        return ForwardsLabel(context, method.ReducedFrom ?? method.OriginalDefinition, parameterName, depth: 0);
    }

    /// <summary>
    /// True when <paramref name="method"/>'s source body applies a label modifier to
    /// <paramref name="parameterName"/>, directly or by handing it to another helper on the same
    /// type that does (e.g. <c>OptionPanel(params Element[] options)</c> →
    /// <c>NameOptionsFromCaptions(options)</c> → <c>options[i].AutomationName(...)</c>). A label
    /// call, or a call to a value-returning helper, whose result is discarded as a statement does
    /// not count: element records are immutable, so <c>control.AutomationName("x");</c> or
    /// <c>Name(control);</c> leaves <c>control</c> unnamed. A <c>void</c> helper called as a
    /// statement is followed with <paramref name="writeBackOnly"/>: there a label counts only when
    /// it is assigned into the caller's array (<c>items[i] = items[i].AutomationName(...)</c>) or
    /// through a <c>ref</c>/<c>out</c> parameter, since reassigning a local or a by-value
    /// parameter never reaches the caller. The walk is bounded so a recursive helper cannot loop.
    /// </summary>
    private static bool ForwardsLabel(
        SyntaxNodeAnalysisContext context, IMethodSymbol method, string parameterName, int depth,
        bool writeBackOnly = false)
    {
        var parameter = method.Parameters.FirstOrDefault(p => p.Name == parameterName);
        if (parameter is null)
            return false;

        var ct = context.CancellationToken;
        var bodies = method.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax(ct) switch
        {
            MethodDeclarationSyntax m => (SyntaxNode?)m.Body ?? m.ExpressionBody,
            LocalFunctionStatementSyntax l => (SyntaxNode?)l.Body ?? l.ExpressionBody,
            _ => null,
        });
        foreach (var body in bodies.OfType<SyntaxNode>())
        {
            foreach (var inner in body.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (inner.Expression is MemberAccessExpressionSyntax labelCall
                    && LabelModifiers.Contains(labelCall.Name.Identifier.Text)
                    && IsParameterReceiver(context, labelCall.Expression, parameter)
                    && (writeBackOnly ? WritesBackToCaller(inner, parameter) : !IsDiscarded(inner)))
                    return true;

                if (depth < MaxForwardingDepth
                    && inner.Expression is IdentifierNameSyntax helperName
                    && method.ContainingType is { } type
                    && (!writeBackOnly || CanWriteBack(parameter)))
                {
                    var args = inner.ArgumentList.Arguments;
                    for (var i = 0; i < args.Count; i++)
                    {
                        if (args[i].Expression is not IdentifierNameSyntax passed
                            || passed.Identifier.Text != parameterName)
                            continue;

                        if (ResolveHelper(context, inner, type, helperName.Identifier.Text) is not { } helper
                            || ParameterName(args[i], i, helper) is not { } next)
                            continue;

                        // In write-back mode only caller-visible writes matter, so any helper the
                        // array or ref parameter is handed to is followed in the same mode.
                        var discarded = IsDiscarded(inner);
                        if ((writeBackOnly || !discarded || helper.ReturnsVoid)
                            && ForwardsLabel(context, helper.ReducedFrom ?? helper.OriginalDefinition, next, depth + 1,
                                writeBackOnly: writeBackOnly || discarded))
                            return true;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Whether writes made through <paramref name="parameter"/> can reach the method's caller: an
    /// array shares its elements, and a <c>ref</c>/<c>out</c> parameter aliases the caller's variable.
    /// </summary>
    private static bool CanWriteBack(IParameterSymbol parameter) =>
        parameter.Type is IArrayTypeSymbol || parameter.RefKind is RefKind.Ref or RefKind.Out;

    /// <summary>
    /// True when a label call's result is assigned somewhere the caller can see:
    /// an element of the array <paramref name="parameter"/>, or <paramref name="parameter"/>
    /// itself when it is <c>ref</c>/<c>out</c>.
    /// </summary>
    private static bool WritesBackToCaller(InvocationExpressionSyntax labelCall, IParameterSymbol parameter)
    {
        var value = ScanOwnChain(labelCall, HeaderLabels, out _, out _);
        if (value.Parent is not AssignmentExpressionSyntax assignment || assignment.Right != value)
            return false;

        return assignment.Left switch
        {
            ElementAccessExpressionSyntax { Expression: IdentifierNameSyntax array } =>
                array.Identifier.ValueText == parameter.Name && parameter.Type is IArrayTypeSymbol,
            IdentifierNameSyntax target =>
                target.Identifier.ValueText == parameter.Name && parameter.RefKind is RefKind.Ref or RefKind.Out,
            _ => false,
        };
    }

    /// <summary>True when a call's value (with any fluent chain on it) is thrown away as a statement.</summary>
    private static bool IsDiscarded(InvocationExpressionSyntax call) =>
        ScanOwnChain(call, HeaderLabels, out _, out _).Parent is ExpressionStatementSyntax;

    private const int MaxForwardingDepth = 3;

    /// <summary>
    /// The method a call inside a helper body binds to. In the tree being analyzed it is bound
    /// through that tree's semantic model; elsewhere (no model is created for another tree) it is
    /// accepted only when the containing type has exactly one method of that name, so an unbound
    /// overload group can never stand in for the overload actually called.
    /// </summary>
    private static IMethodSymbol? ResolveHelper(
        SyntaxNodeAnalysisContext context, InvocationExpressionSyntax call, INamedTypeSymbol type, string name)
    {
        if (call.SyntaxTree == context.SemanticModel.SyntaxTree)
            return ResolveMethod(context, call);

        IMethodSymbol? single = null;
        foreach (var candidate in type.GetMembers(name).OfType<IMethodSymbol>())
        {
            if (single is not null)
                return null;
            single = candidate;
        }
        return single;
    }

    /// <summary>
    /// True when the container a labeling factory call builds ends up with the string label it
    /// names its content from. Starts from the factory's own label arguments, then follows
    /// <c>with { ... }</c> initializers and the fluent modifiers for the label and its element form,
    /// in order: a non-null element form wins over the string,
    /// a null or non-string label removes it, and a later call can restore either.
    /// </summary>
    private static bool FinalLabelIsString(
        InvocationExpressionSyntax call, string label, string elementForm, bool stringLabel, bool elementLabel,
        Func<ExpressionSyntax, bool> isString)
    {
        SyntaxNode node = call;
        while (true)
        {
            switch (node.Parent)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    node = parenthesized;
                    continue;
                case WithExpressionSyntax with when with.Expression == node:
                    foreach (var assignment in with.Initializer.Expressions.OfType<AssignmentExpressionSyntax>()
                        .Where(a => a.Left is IdentifierNameSyntax))
                    {
                        Apply(((IdentifierNameSyntax)assignment.Left).Identifier.Text, assignment.Right);
                    }
                    node = with;
                    continue;
                case MemberAccessExpressionSyntax access
                    when access.Expression == node && access.Parent is InvocationExpressionSyntax fluent:
                    if (fluent.ArgumentList.Arguments.Count == 1)
                        Apply(access.Name.Identifier.Text, fluent.ArgumentList.Arguments[0].Expression);
                    node = fluent;
                    continue;
                default:
                    return stringLabel && !elementLabel;
            }
        }

        void Apply(string member, ExpressionSyntax value)
        {
            if (string.Equals(member, elementForm, StringComparison.OrdinalIgnoreCase))
                elementLabel = !IsNullLiteral(value);
            else if (string.Equals(member, label, StringComparison.OrdinalIgnoreCase))
                stringLabel = !IsNullLiteral(value) && isString(value);
        }
    }

    /// <summary>
    /// The label and content parameter names a <c>[NamesContentFrom]</c> declaration gives
    /// <paramref name="method"/>: one on the method itself (Reactor's <c>FormField(content, label)</c>),
    /// or one on the element record when the method is one of the record's own static factories (a
    /// generated wrapper's factory, such as a Community Toolkit <c>SettingsCard</c> wrapper declaring
    /// <c>[NamesContentFrom("Header")]</c>). Null when neither declares it.
    /// </summary>
    private static (string Label, string Content, string ElementLabel)? ContentLabel(IMethodSymbol method)
    {
        var definition = method.ReducedFrom ?? method.OriginalDefinition;
        if (NamesContentFrom(definition.GetAttributes()) is { } onMethod)
            return onMethod;
        if (definition.IsStatic && definition.ContainingType is { } type
            && SymbolEqualityComparer.Default.Equals(definition.ReturnType.OriginalDefinition, type.OriginalDefinition))
            return NamesContentFrom(type.GetAttributes());
        return null;
    }

    private static (string Label, string Content, string ElementLabel)? NamesContentFrom(ImmutableArray<AttributeData> attributes)
    {
        foreach (var attribute in attributes)
        {
            if (attribute.AttributeClass is not { Name: "NamesContentFromAttribute" } attributeClass
                || attributeClass.ContainingNamespace?.ToDisplayString() != "Microsoft.UI.Reactor.Wrappers"
                || attribute.ConstructorArguments.Length != 1
                || attribute.ConstructorArguments[0].Value is not string { Length: > 0 } label)
                continue;
            var content = "Content";
            var elementLabel = label + "Content";
            foreach (var named in attribute.NamedArguments)
            {
                if (named.Value.Value is not string { Length: > 0 } value)
                    continue;
                if (named.Key == "Content")
                    content = value;
                else if (named.Key == "ElementLabel")
                    elementLabel = value;
            }
            return (label, content, elementLabel);
        }
        return null;
    }

    /// <summary>
    /// True when a label call's receiver is <paramref name="parameter"/> itself (or an element of
    /// it, for <c>options[i]</c>), possibly passed through fluent modifiers first. Each modifier
    /// must be <em>type-preserving</em>, as Reactor's <c>T Width&lt;T&gt;(this T)</c> family is: a
    /// call that returns a different element, such as <c>.ShowErrors()</c> wrapping the field in a
    /// <c>ValidationVisualizerElement</c>, would leave the name on the wrapper. Modifiers are
    /// resolved with <c>LookupSymbols</c> at the field being analyzed, since no semantic model is
    /// created for the helper's own file; an unresolvable modifier counts as not preserving.
    /// </summary>
    private static bool IsParameterReceiver(
        SyntaxNodeAnalysisContext context, ExpressionSyntax receiver, IParameterSymbol parameter)
    {
        var modifiers = new List<string>();
        var indexed = false;
        var expression = receiver;
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax p: expression = p.Expression; continue;
                case CastExpressionSyntax c: expression = c.Expression; continue;
                case PostfixUnaryExpressionSyntax u when u.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    expression = u.Operand; continue;
                case ElementAccessExpressionSyntax e when !indexed:
                    indexed = true;
                    expression = e.Expression;
                    continue;
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax fluent } when !indexed:
                    modifiers.Add(fluent.Name.Identifier.ValueText);
                    expression = fluent.Expression;
                    continue;
            }
            break;
        }

        if (expression is not IdentifierNameSyntax root || root.Identifier.ValueText != parameter.Name)
            return false;
        if (modifiers.Count == 0)
            return true;

        var type = indexed ? (parameter.Type as IArrayTypeSymbol)?.ElementType : parameter.Type;
        if (type is null)
            return false;

        // `modifiers` was collected outermost-first; apply them innermost-first.
        for (var i = modifiers.Count - 1; i >= 0; i--)
        {
            if (!IsTypePreserving(context, type, modifiers[i]))
                return false;
        }
        return true;
    }

    private static bool IsTypePreserving(SyntaxNodeAnalysisContext context, ITypeSymbol receiverType, string name)
    {
        var found = false;
        foreach (var symbol in context.SemanticModel.LookupSymbols(
            context.Node.SpanStart, receiverType, name, includeReducedExtensionMethods: true))
        {
            if (symbol is not IMethodSymbol method)
                return false;
            found = true;
            if (!PreservesReceiver(method, receiverType))
                return false;
        }
        return found;
    }

    private static IMethodSymbol? ResolveMethod(
        SyntaxNodeAnalysisContext context, InvocationExpressionSyntax invocation)
    {
        var info = context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken);
        return info.Symbol as IMethodSymbol
            ?? (info.CandidateSymbols.Length == 1 ? info.CandidateSymbols[0] as IMethodSymbol : null);
    }

    /// <summary>The parameter an argument binds to: by name if named, else by position.</summary>
    private static string? ParameterName(ArgumentSyntax argument, int index, IMethodSymbol? method)
    {
        if (argument.NameColon is not null)
            return argument.NameColon.Name.Identifier.Text;
        if (method is null || method.Parameters.Length == 0)
            return null;
        if (index < method.Parameters.Length)
            return method.Parameters[index].Name;
        var last = method.Parameters[method.Parameters.Length - 1];
        return last.IsParams ? last.Name : null;
    }

    /// <summary>Label-bearing positional slots of the Reactor factories (Dsl.cs).</summary>
    private static string? ReactorPositionalParameter(string factory, int index) => (factory, index) switch
    {
        ("TextBox", 3) => "header",
        ("NumberBox", 2) => "header",
        ("ToggleSwitch", 2) => "onContent",
        ("ToggleSwitch", 3) => "offContent",
        ("ToggleSwitch", 4) => "header",
        _ => null,
    };

    private static bool IsNullLiteral(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                case CastExpressionSyntax cast:
                    expression = cast.Expression;
                    continue;
            }
            return expression.IsKind(SyntaxKind.NullLiteralExpression)
                || expression.IsKind(SyntaxKind.DefaultLiteralExpression)
                || expression.IsKind(SyntaxKind.DefaultExpression);
        }
    }
}

/// <summary>
/// REACTOR_A11Y_004: Clickable containers need keyboard focus.
/// Detects a non-focusable container factory (<c>Border</c>, <c>Grid</c>, <c>Canvas</c>,
/// <c>Rectangle</c>, <c>Ellipse</c>, <c>VStack</c>, <c>HStack</c>) carrying an actionable
/// <c>.OnTapped(...)</c> handler but no <c>.IsTabStop(true)</c> in the fluent chain. Such an
/// element is mouse/touch-hittable but skipped by Tab, so keyboard users can never reach it.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ClickableContainerKeyboardAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_A11Y_004";

    private static readonly LocalizableString Title =
        "Clickable container is not keyboard-focusable";
    private static readonly LocalizableString MessageFormat =
        "Clickable container has .OnTapped but is not keyboard-reachable; add .IsTabStop(true) " +
        "(and pair with .OnKeyDown for Enter/Space activation)";
    private static readonly LocalizableString Description =
        "A non-focusable container (Border, Grid, Canvas, Rectangle, Ellipse, VStack, HStack) with " +
        "a tap handler is hit-testable for pointer input but not in the keyboard tab order, so " +
        "keyboard users cannot reach it. Add .IsTabStop(true) to put it in the tab order, and pair " +
        "it with .OnKeyDown for Enter/Space activation.";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        Title,
        MessageFormat,
        "Microsoft.UI.Reactor.Accessibility",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description);

    /// <summary>
    /// Bare factory methods that produce a non-focusable WinUI container or shape. None of the
    /// backing types (Border → FrameworkElement, Grid/Canvas/StackPanel → Panel,
    /// Rectangle/Ellipse → Shape) derive from <c>Control</c>, so none is a tab stop by default —
    /// a tap handler on any of them is unreachable from the keyboard. Focus-bearing controls
    /// (Button, ScrollView, …) are deliberately excluded: they are already in the tab order.
    /// </summary>
    private static readonly ImmutableHashSet<string> NonFocusableContainerFactories =
        ImmutableHashSet.Create(
            "Border", "Grid", "Canvas", "Rectangle", "Ellipse", "VStack", "HStack");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        // Match a bare factory call — Border(...), Grid(...), etc. — as an IdentifierNameSyntax,
        // never a member access. That keeps the attached-layout modifier `.Grid(row:.., column:..)`
        // (always invoked on a receiver) out of the gate.
        if (invocation.Expression is not IdentifierNameSyntax identifier)
            return;
        if (!NonFocusableContainerFactories.Contains(identifier.Identifier.Text))
            return;

        var hasActionableTap = false;
        var hasFocusAffordance = false;

        // Inspect only the fluent chain applied directly to this factory result
        // (Border(x).A(..).OnTapped(..).B(..)); never ascend past the point where the chain
        // result is passed as an argument, so modifiers on an enclosing element are not
        // mis-attributed to this container.
        //
        // Suppress only when the chain enables the one affordance that actually makes these
        // non-Control containers keyboard-reachable: `.IsTabStop(true)` (the reconciler applies
        // IsTabStop to any FrameworkElement). `.TabIndex(n)` is a no-op here — the reconciler applies
        // it only to Controls — and `.OnKeyDown` does not add the element to the tab order, so
        // neither suppresses; `.IsTabStop(false)` explicitly opts out and must not suppress either.
        foreach (var modifier in EnumerateChainModifiers(invocation))
        {
            var name = modifier.MemberAccess.Name.Identifier.Text;
            if (name == "IsTabStop")
            {
                // Attached modifiers are last-wins, so a trailing .IsTabStop(false) overrides an
                // earlier .IsTabStop(true): the chain suppresses only if the final value enables it.
                hasFocusAffordance = !IsExplicitlyFalse(modifier.Invocation);
            }
            else if (name == "OnTapped" && !IsPureHandledSwallow(modifier.Invocation))
            {
                hasActionableTap = true;
            }
        }

        if (hasActionableTap && !hasFocusAffordance)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, invocation.GetLocation()));
        }
    }

    /// <summary>
    /// Yields each <c>receiver.Member(args)</c> invocation in the fluent chain applied to
    /// <paramref name="factory"/>, walking outward. Only genuine method-chain links
    /// (<c>factory.M(..).M2(..)</c>) are followed; enumeration stops as soon as the chain result
    /// becomes an argument or another expression's operand.
    /// </summary>
    private static IEnumerable<(MemberAccessExpressionSyntax MemberAccess, InvocationExpressionSyntax Invocation)>
        EnumerateChainModifiers(InvocationExpressionSyntax factory)
    {
        SyntaxNode current = factory;
        while (current.Parent is MemberAccessExpressionSyntax memberAccess
            && memberAccess.Expression == current
            && memberAccess.Parent is InvocationExpressionSyntax outer
            && outer.Expression == memberAccess)
        {
            yield return (memberAccess, outer);
            current = outer;
        }
    }

    /// <summary>
    /// True when the call passes an explicit <c>false</c> as its first argument — e.g.
    /// <c>.IsTabStop(false)</c>, which turns the affordance OFF. Such a call must NOT suppress the
    /// diagnostic: it leaves the container out of the tab order, so it is still unreachable.
    /// <c>.IsTabStop()</c> (argument omitted, defaults to <c>true</c>) and <c>.IsTabStop(true)</c>
    /// both enable it and so do suppress.
    /// </summary>
    private static bool IsExplicitlyFalse(InvocationExpressionSyntax invocation)
    {
        var args = invocation.ArgumentList.Arguments;
        return args.Count >= 1 && args[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression);
    }

    /// <summary>
    /// True when the tap handler does nothing but mark the event handled
    /// (<c>(_, e) =&gt; e.Handled = true</c>, or a block whose sole statement is that assignment).
    /// Such a handler is a pointer-event sink — e.g. a modal backdrop that blocks clicks reaching
    /// the content beneath — not an actionable command, so there is nothing to make
    /// keyboard-reachable. The assignment target must be the handler's own event-args parameter, so
    /// an unrelated <c>somethingElse.Handled = true</c> does not falsely suppress.
    /// </summary>
    private static bool IsPureHandledSwallow(InvocationExpressionSyntax onTapped)
    {
        var args = onTapped.ArgumentList.Arguments;
        if (args.Count != 1)
            return false;

        // The tap handler is Action<object, TappedRoutedEventArgs>; the event-args parameter (the
        // one carrying .Handled) is the last lambda parameter.
        IReadOnlyList<ParameterSyntax> parameters;
        CSharpSyntaxNode? body;
        switch (args[0].Expression)
        {
            case ParenthesizedLambdaExpressionSyntax p:
                parameters = p.ParameterList.Parameters;
                body = p.Body;
                break;
            case SimpleLambdaExpressionSyntax s:
                parameters = new[] { s.Parameter };
                body = s.Body;
                break;
            default:
                return false;
        }

        if (parameters.Count == 0 || body is null)
            return false;

        // A discard `_` can't be dereferenced, so it can't be the swallow shape.
        var eventArgsName = parameters[parameters.Count - 1].Identifier.Text;
        if (eventArgsName is "_" or "")
            return false;

        return body switch
        {
            AssignmentExpressionSyntax assign => IsHandledTrue(assign, eventArgsName),
            BlockSyntax block when block.Statements.Count == 1
                && block.Statements[0] is ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax a }
                => IsHandledTrue(a, eventArgsName),
            _ => false,
        };
    }

    /// <summary>True for <c>&lt;eventArgsName&gt;.Handled = true</c>.</summary>
    private static bool IsHandledTrue(AssignmentExpressionSyntax assign, string eventArgsName) =>
        assign.IsKind(SyntaxKind.SimpleAssignmentExpression)
        && assign.Left is MemberAccessExpressionSyntax
        {
            Expression: IdentifierNameSyntax receiver,
            Name.Identifier.Text: "Handled"
        }
        && receiver.Identifier.Text == eventArgsName
        && assign.Right.IsKind(SyntaxKind.TrueLiteralExpression);
}
