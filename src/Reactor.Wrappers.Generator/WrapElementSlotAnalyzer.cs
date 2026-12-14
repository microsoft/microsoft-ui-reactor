using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.UI.Reactor.Wrappers.Generator;

/// <summary>
/// Validates <c>[WrapElementSlot("Prop", ControlProperty="...")]</c>:
/// <list type="bullet">
/// <item>REACTORGEN013 — the target control property must be a public settable property.</item>
/// <item>REACTORGEN014 — that property's type must be assignable from a mounted
/// <c>UIElement</c> (i.e. <c>object</c> or a <c>UIElement</c>-derived type); otherwise the
/// generated assignment can never succeed.</item>
/// <item>REACTORGEN015 — the element-facing slot property name (the attribute's first
/// argument) must be a valid C# identifier, since it becomes a generated member name.
/// The same holds for <c>TextProperty</c>.</item>
/// <item>REACTORGEN017 — a <c>TextProperty</c> writes a string into the control property,
/// so that property must be <c>object</c>-typed.</item>
/// <item>REACTORGEN018 — a <c>TextProperty</c> must name a <c>string</c> member other than the
/// slot (a descriptor-only record must declare it).</item>
/// </list>
/// Applies under both <c>[GenerateReactorWrapper]</c> and <c>[GenerateReactorDescriptor]</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WrapElementSlotAnalyzer : DiagnosticAnalyzer
{
    private const string WrapperAttrFqn = "Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapperAttribute";
    private const string DescriptorAttrFqn = "Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptorAttribute";
    private const string SlotAttrFqn = "Microsoft.UI.Reactor.Wrappers.WrapElementSlotAttribute";

    private static readonly DiagnosticDescriptor UnknownProperty = new(
        id: "REACTORGEN013",
        title: "Unknown WrapElementSlot control property",
        messageFormat: "WrapElementSlot target property '{0}' is not a public settable property of control '{1}' (set ControlProperty= if the control property name differs from the slot name)",
        category: "Reactor.Wrappers",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NotElementTyped = new(
        id: "REACTORGEN014",
        title: "WrapElementSlot control property is not element-typed",
        messageFormat: "WrapElementSlot target property '{0}' on control '{1}' is type '{2}', which is not assignable from a mounted UIElement (use object or a UIElement-derived type)",
        category: "Reactor.Wrappers",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor InvalidSlotName = new(
        id: "REACTORGEN015",
        title: "Invalid WrapElementSlot property name",
        messageFormat: "WrapElementSlot property name '{0}' is not a valid C# identifier; it is emitted as a generated member name",
        category: "Reactor.Wrappers",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor TextNeedsObject = new(
        id: "REACTORGEN017",
        title: "WrapElementSlot TextProperty needs an object-typed control property",
        messageFormat: "WrapElementSlot TextProperty '{0}' writes a string to '{1}' on control '{2}', whose type '{3}' is not object; remove TextProperty, or point ControlProperty at an object-typed property",
        category: "Reactor.Wrappers",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor TextNotAString = new(
        id: "REACTORGEN018",
        title: "WrapElementSlot TextProperty must name a separate string property",
        messageFormat: "WrapElementSlot TextProperty '{0}' on '{1}' {2}; it must name a string? property other than the slot",
        category: "Reactor.Wrappers",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(UnknownProperty, NotElementTyped, InvalidSlotName, TextNeedsObject, TextNotAString);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSymbolAction(Analyze, SymbolKind.NamedType);
    }

    private static void Analyze(SymbolAnalysisContext ctx)
    {
        var type = (INamedTypeSymbol)ctx.Symbol;

        INamedTypeSymbol? control = null;
        var descriptorOnly = false;
        var slots = new List<AttributeData>();
        foreach (var a in type.GetAttributes())
        {
            var name = a.AttributeClass?.ToDisplayString();
            if ((name == WrapperAttrFqn || name == DescriptorAttrFqn) &&
                a.ConstructorArguments.Length >= 1 &&
                a.ConstructorArguments[0].Value is INamedTypeSymbol c)
            {
                control = c;
                descriptorOnly = name == DescriptorAttrFqn;
            }
            else if (name == SlotAttrFqn)
                slots.Add(a);
        }
        if (control is null || slots.Count == 0) return;

        foreach (var a in slots.Where(a => a.ConstructorArguments.Length >= 1 && a.ConstructorArguments[0].Value is string))
        {
            var slotName = (string)a.ConstructorArguments[0].Value!;
            var controlProp = slotName;
            string? textProp = null;
            foreach (var na in a.NamedArguments)
            {
                if (na.Key == "ControlProperty" && na.Value.Value is string cp) controlProp = cp;
                else if (na.Key == "TextProperty" && na.Value.Value is string tp) textProp = tp;
            }

            var loc = a.ApplicationSyntaxReference?.GetSyntax(ctx.CancellationToken).GetLocation() ?? Location.None;

            if (!IsValidIdentifier(slotName))
            {
                ctx.ReportDiagnostic(Diagnostic.Create(InvalidSlotName, loc, slotName));
                continue;
            }
            if (textProp is not null && !IsValidIdentifier(textProp))
            {
                ctx.ReportDiagnostic(Diagnostic.Create(InvalidSlotName, loc, textProp));
                continue;
            }
            if (textProp is not null && TextPropertyProblem(type, slotName, textProp, descriptorOnly) is { } problem)
            {
                ctx.ReportDiagnostic(Diagnostic.Create(TextNotAString, loc, textProp, type.Name, problem));
                continue;
            }

            var prop = FindSettableProperty(control, controlProp);
            if (prop is null)
            {
                ctx.ReportDiagnostic(Diagnostic.Create(UnknownProperty, loc, controlProp, control.Name));
                continue;
            }
            if (!IsElementAssignable(prop.Type))
                ctx.ReportDiagnostic(Diagnostic.Create(
                    NotElementTyped, loc, controlProp, control.Name, prop.Type.ToDisplayString()));
            else if (textProp is not null && prop.Type.SpecialType != SpecialType.System_Object)
                ctx.ReportDiagnostic(Diagnostic.Create(
                    TextNeedsObject, loc, textProp, controlProp, control.Name, prop.Type.ToDisplayString()));
        }
    }

    // The generator writes `e.{TextProperty}` into an object-typed control property, so it must be a
    // string member distinct from the slot. Full wrappers declare it when the author has not.
    private static string? TextPropertyProblem(INamedTypeSymbol record, string slotName, string textProp, bool descriptorOnly)
    {
        if (textProp == slotName) return "is the slot itself";
        ISymbol? member = null;
        for (var t = record; t is not null && member is null; t = t.BaseType)
            member = t.GetMembers(textProp).FirstOrDefault(m => m is IPropertySymbol or IFieldSymbol);
        if (member is null) return descriptorOnly ? $"is not declared on the record; declare 'public string? {textProp} {{ get; init; }}'" : null;
        var memberType = member is IPropertySymbol p ? p.Type : ((IFieldSymbol)member).Type;
        return memberType.SpecialType == SpecialType.System_String ? null : $"is '{memberType.ToDisplayString()}', not string";
    }

    // The slot name becomes a generated init-property / member identifier; reject
    // anything that isn't a valid C# identifier or that collides with a reserved keyword.
    // Contextual keywords are allowed (they are legal identifiers).
    private static bool IsValidIdentifier(string name) =>
        SyntaxFacts.IsValidIdentifier(name) &&
        SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None;

    private static IPropertySymbol? FindSettableProperty(INamedTypeSymbol control, string name)
    {
        for (ITypeSymbol? t = control; t is not null; t = t.BaseType)
            foreach (var p in t.GetMembers(name).OfType<IPropertySymbol>()
                .Where(p => p.DeclaredAccessibility == Accessibility.Public && !p.IsStatic && !p.IsIndexer &&
                    p.SetMethod is { DeclaredAccessibility: Accessibility.Public }))
                return p;
        return null;
    }

    // Assignable from a mounted UIElement: `object`, or a UIElement-derived type.
    private static bool IsElementAssignable(ITypeSymbol type)
    {
        if (type.SpecialType == SpecialType.System_Object) return true;
        for (ITypeSymbol? t = type; t is not null; t = t.BaseType)
            if (t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == "global::Microsoft.UI.Xaml.UIElement")
                return true;
        return false;
    }
}
