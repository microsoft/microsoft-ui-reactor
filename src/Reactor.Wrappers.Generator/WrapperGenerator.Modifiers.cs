using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.UI.Reactor.SourceMap.Generator;

namespace Microsoft.UI.Reactor.Wrappers.Generator;

// Spec 058 §5.5 (issue #1792) — fluent modifiers for full wrappers. Every surfaced value
// property, element slot, controlled change callback and event gets a type-preserving
// extension in a generated `static partial class {Element}Extensions`:
//
//   card.Header("Title").ActionIconToolTip("Open").Click(onClick)
//
// They are extension methods rather than static or instance members of the record because a
// method cannot share its name with the property it sets (CS0102); member lookup for an
// invocation drops the non-invocable property and falls back to the extension. Events use
// the bare event name (`Click`, `IsExpandedChanged`), never `On{Event}`: that name is the
// record's delegate property, which is invocable and would win (`card.OnClick(h)` invokes it).
public sealed partial class WrapperGenerator
{
    private static readonly DiagnosticDescriptor ModifierSkipped = new(
        id: "REACTORGEN022",
        title: "Generated fluent modifier skipped",
        messageFormat: "No fluent modifier '{0}' is generated for '{1}': the name is {2}. Set '{3}' through the factory parameter or 'with {{ {3} = ... }}'.",
        category: "Reactor.Wrappers",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "A [GenerateReactorWrapper] record gets one fluent modifier per surfaced member. A modifier whose name is already a core Reactor modifier (it would silently outrank it), a member of the record, an extension already written for the record or for every element, or another generated modifier is not emitted. Rename a value property with [WrapAlias] to get its modifier under another name, or write the modifier yourself in your half of the static partial {Element}Extensions.");

    private static readonly DiagnosticDescriptor ModifierClassConflict = new(
        id: "REACTORGEN023",
        title: "Generated modifier class name is taken",
        messageFormat: "'{0}' already declares a type '{1}' that is not a static partial class, so no fluent modifiers are generated for '{2}'. Make '{1}' a static partial class, rename it, or set GenerateModifiers = false.",
        category: "Reactor.Wrappers",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private sealed record ModifierInfo(string Name, string Member, string ParameterType, string ParameterName, string Value, string Summary);

    /// <summary>Diagnostics compared by value, so an unchanged wrapper keeps its cached model.</summary>
    private sealed record DiagnosticList(ImmutableArray<Diagnostic> Items)
    {
        public bool Equals(DiagnosticList? other) => other is not null && Items.SequenceEqual(other.Items);

        public override int GetHashCode() => Items.Length;
    }

    private static (ImmutableArray<ModifierInfo> Modifiers, ImmutableArray<Diagnostic> Diagnostics) PlanModifiers(
        INamedTypeSymbol element,
        INamedTypeSymbol control,
        Compilation compilation,
        ImmutableArray<PropInfo> props,
        string? contentProp,
        IReadOnlyList<ElementSlotInfo> elementSlots,
        ImmutableArray<EventInfo> events,
        ImmutableHashSet<string> authorDeclared,
        bool hasCommand)
    {
        const string Action = "global::System.Action";
        const string ElementFqn = "global::Microsoft.UI.Reactor.Core.Element";

        var core = WrapperModifiers.CoreNames(compilation);
        var elementBase = compilation.GetTypeByMetadataName("Microsoft.UI.Reactor.Core.Element");
        // The author's half of {Element}Extensions, if any: the generated members join it.
        var className = WrapperModifiers.ClassName(element.Name);
        var mergeTarget = compilation.Assembly.GetTypeByMetadataName(
            element.ContainingNamespace.IsGlobalNamespace ? className : element.ContainingNamespace.ToDisplayString() + "." + className);

        // Names an extension cannot take because member lookup would find something
        // invocable on the record first: the generated Set, the factory, object/record
        // members, the author's own members, Element's methods and delegate properties, and
        // the generated On{Event} / On{Property}Changed delegate properties.
        var reserved = new HashSet<string>(System.StringComparer.Ordinal)
        {
            "Set", control.Name, "Equals", "GetHashCode", "ToString", "GetType",
            "MemberwiseClone", "ReferenceEquals", "Deconstruct", "PrintMembers",
        };
        reserved.UnionWith(authorDeclared);
        if (elementBase is not null)
        {
            for (INamedTypeSymbol? t = elementBase; t is not null; t = t.BaseType)
                reserved.UnionWith(t.GetMembers()
                    .Where(static m => m is IMethodSymbol { MethodKind: MethodKind.Ordinary }
                        or IPropertySymbol { Type.TypeKind: TypeKind.Delegate }
                        or IFieldSymbol { Type.TypeKind: TypeKind.Delegate })
                    .Select(static m => m.Name));
        }
        foreach (var p in props.Where(static p => p.Controlled)) reserved.Add("On" + p.Name + "Changed");
        foreach (var e in events) reserved.Add("On" + e.Name);

        var modifiers = ImmutableArray.CreateBuilder<ModifierInfo>();
        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        var taken = new HashSet<string>(System.StringComparer.Ordinal);
        var location = element.Locations.FirstOrDefault();

        void Add(string name, string member, string parameterType, string parameterName, string value, string summary)
        {
            // A member cannot share its enclosing type's name (CS0542).
            var reason = name == className ? $"the name of the generated class '{className}'"
                : core.Contains(name) ? "a core Reactor modifier"
                : reserved.Contains(name) ? "already a member of the record"
                : taken.Contains(name) ? "already used by another generated modifier"
                : ExistingMember(name);
            if (reason is not null)
            {
                diagnostics.Add(Diagnostic.Create(ModifierSkipped, location, name, element.Name, reason, member));
                return;
            }
            taken.Add(name);
            modifiers.Add(new ModifierInfo(name, member, parameterType, parameterName, value, summary));
        }

        foreach (var p in props)
        {
            if (p.Controlled)
            {
                // null is an explicit value for a reference type (Optional<T>.Of(null), not Unset).
                Add(p.Name, p.Name, p.ControlledReference ? p.ValueType + "?" : p.ValueType, "value",
                    OptionalOf(p.ValueType, p.ControlledReference ? "value!" : "value"), $"Sets the controlled <see cref=\"{element.Name}.{p.Name}\"/>.");
                Add(WrapperModifiers.ChangedName(p.Name), $"On{p.Name}Changed", $"{Action}<{p.ValueType}>?", "handler", "handler",
                    $"Sets <see cref=\"{element.Name}.On{p.Name}Changed\"/>, invoked when the user changes it.");
                continue;
            }
            // Optional<T> (dependency-property backed) takes T; a nullable `T?` value type
            // takes T (a modifier call always sets); a reference type stays nullable.
            var optional = p.ElementType.StartsWith("global::Microsoft.UI.Reactor.Optional<", System.StringComparison.Ordinal);
            var parameterType = optional
                ? (p.IsReference ? p.ValueType + "?" : p.ValueType)
                : (p.IsReference ? p.ElementType : p.ValueType);
            Add(p.Name, p.Name, parameterType, "value", optional ? OptionalOf(p.ValueType, p.IsReference ? "value!" : "value") : "value",
                $"Sets <see cref=\"{element.Name}.{p.Name}\"/>.");
        }
        if (contentProp is not null)
            Add(WrapperModifiers.ContentName, "Content", ElementFqn + "?", "value", "value",
                $"Sets the <see cref=\"{element.Name}.Content\"/> child.");
        // The Reactor Command of a ButtonBase wrapper (issue #1793), like the built-in `Button(...).Command(cmd)`.
        if (hasCommand)
            Add("Command", "Command", CommandFqn + "?", "value", "value",
                $"Sets the Reactor <see cref=\"{element.Name}.Command\"/> a click runs.");
        foreach (var slot in elementSlots)
        {
            // An icon slot holds IconData (#1795); a slot member the author declares is theirs.
            if (slot.DeclareSlot)
                Add(slot.Name, slot.Name, (slot.Icon ? IconDataFqn : ElementFqn) + "?", "value", "value",
                    slot.Icon
                        ? $"Sets the <see cref=\"{element.Name}.{slot.Name}\"/> icon slot."
                        : $"Sets the <see cref=\"{element.Name}.{slot.Name}\"/> element slot.");
            // A text-or-element slot's generated string member (written while the slot is null).
            if (slot.DeclareText && slot.TextProp is { } text)
                Add(text, text, "string?", "value", "value",
                    $"Sets <see cref=\"{element.Name}.{text}\"/>, the text shown while <see cref=\"{element.Name}.{slot.Name}\"/> is null.");
        }
        foreach (var e in events)
        {
            var handlerType = e.Typed && !e.ArgTypes.IsDefaultOrEmpty
                ? $"{Action}<{string.Join(", ", e.ArgTypes)}>?"
                : $"{Action}?";
            Add(e.Name, "On" + e.Name, handlerType, "handler", "handler", $"Sets <see cref=\"{element.Name}.On{e.Name}\"/>.");
        }

        return (modifiers.ToImmutable(), diagnostics.ToImmutable());

        // A member of that name the author already wrote: anything in their half of
        // {Element}Extensions (a duplicate, CS0111/CS0102), an extension on this record (an
        // ambiguous call, CS0121), or an extension for every element (which the non-generic
        // generated one would silently outrank). Looked up by name in the declaration table,
        // so only same-named source members are bound.
        string? ExistingMember(string name)
        {
            foreach (var member in compilation.GetSymbolsWithName(name, SymbolFilter.Member))
            {
                if (mergeTarget is not null && SymbolEqualityComparer.Default.Equals(member.ContainingType, mergeTarget))
                    return $"already declared in '{className}'";
                if (member is not IMethodSymbol { IsExtensionMethod: true } method || method.Parameters.Length == 0) continue;
                if (Receives(method.Parameters[0].Type))
                    return $"already a hand-written extension on '{element.Name}'";
                if (elementBase is not null && WrapperModifiers.AppliesToAnyElement(method.Parameters[0].Type, elementBase))
                    return "already an extension for every element in this project";
            }
            return null;
        }

        bool Receives(ITypeSymbol receiver) => receiver is ITypeParameterSymbol parameter
            ? parameter.ConstraintTypes.Any(c => SymbolEqualityComparer.Default.Equals(c.OriginalDefinition, element))
            : SymbolEqualityComparer.Default.Equals(receiver.OriginalDefinition, element);

        // Optional<T>.Of rather than the implicit conversion, which C# does not apply when T
        // is an interface (IColorPalette, IEnumerable<T>).
        static string OptionalOf(string valueType, string argument) => $"global::Microsoft.UI.Reactor.Optional<{valueType}>.Of({argument})";
    }

    private static string EmitModifiers(
        INamedTypeSymbol element,
        Compilation compilation,
        ImmutableArray<ModifierInfo> modifiers,
        ref ImmutableArray<Diagnostic> diagnostics)
    {
        if (modifiers.IsEmpty) return "";

        var className = WrapperModifiers.ClassName(element.Name);
        var ns = element.ContainingNamespace.IsGlobalNamespace ? null : element.ContainingNamespace.ToDisplayString();
        var metadataName = ns is null ? className : ns + "." + className;

        // An author-declared `static partial class {Element}Extensions` merges with this one
        // (and keeps its own accessibility); any other type of that name would collide.
        var accessibility = element.DeclaredAccessibility == Accessibility.Public ? "public " : "internal ";
        // The methods never outgrow the record they take and return, even when an author's
        // public half of the class sets the class's accessibility (CS0050/CS0051).
        var memberAccessibility = accessibility.Trim();
        if (compilation.Assembly.GetTypeByMetadataName(metadataName) is { } existing)
        {
            var mergeable = existing is { TypeKind: TypeKind.Class, IsStatic: true }
                && existing.DeclaringSyntaxReferences.Length > 0
                && existing.DeclaringSyntaxReferences.All(static r =>
                    r.GetSyntax() is ClassDeclarationSyntax c && c.Modifiers.Any(static m => m.ValueText == "partial"));
            if (!mergeable)
            {
                diagnostics = diagnostics.Add(Diagnostic.Create(ModifierClassConflict, existing.Locations.FirstOrDefault() ?? element.Locations.FirstOrDefault(),
                    ns ?? "<global>", className, element.Name));
                return "";
            }
            accessibility = "";
        }

        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine($"/// <summary>Generated fluent modifiers for <see cref=\"{element.Name}\"/> (spec 058 §5.5). Each returns a copy with one member set.</summary>");
        sb.AppendLine($"{accessibility}static partial class {className}");
        sb.AppendLine("{");
        foreach (var m in modifiers)
        {
            sb.AppendLine($"    /// <summary>{m.Summary}</summary>");
            // A bool flag defaults to true, like the built-in `.IsEnabled()`.
            var defaultValue = m.ParameterType == "bool" ? " = true" : "";
            sb.AppendLine($"    {memberAccessibility} static {element.Name} {m.Name}(this {element.Name} element, {m.ParameterType} {m.ParameterName}{defaultValue})");
            sb.AppendLine($"        => element with {{ {m.Member} = {m.Value} }};");
        }
        sb.AppendLine("}");
        return sb.ToString();
    }
}
