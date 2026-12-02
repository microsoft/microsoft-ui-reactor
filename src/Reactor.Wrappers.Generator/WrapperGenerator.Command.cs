using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Microsoft.UI.Reactor.Wrappers.Generator;

// Issue #1793 — Reactor Command support for ButtonBase-derived full wrappers. The element gets a
// `Command? Command` property and factory parameter; the Click trampoline runs OnClick when present
// and the command otherwise (CommandBindings.EffectiveCallback / Invoke); the descriptor gains the
// public CommandBindings.BindCommand entry (enabled state + metadata, as Button(Command)); and
// [WrapCommand] fills the named control properties from the command when the element leaves them unset.
public sealed partial class WrapperGenerator
{
    private const string CommandFqn = "global::Microsoft.UI.Reactor.Core.Command";
    private const string CommandBindingsFqn = "global::Microsoft.UI.Reactor.Core.CommandBindings";
    private const string FactoriesFqn = "global::Microsoft.UI.Reactor.Factories";

    private static readonly DiagnosticDescriptor UnmappableWrapCommand = new(
        id: "REACTORGEN017",
        title: "WrapCommand can't be applied",
        messageFormat: "WrapCommand on '{0}' can't be applied: {1}",
        category: "Reactor.Wrappers",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <summary>The resolved [WrapCommand] mappings. Each map goes from the element-facing member
    /// name to the <c>Command</c> member (<c>Label</c>, <c>Description</c> or <c>Icon</c>) it falls back to.</summary>
    private sealed record CommandInfo(
        ImmutableDictionary<string, string> ValueProps,
        ImmutableDictionary<string, string> Slots,
        string? ContentMember,
        bool DescriptionMapped);

    private static CommandInfo ResolveCommand(
        AttributeData? wrapCommand,
        ImmutableArray<PropInfo> props,
        string? contentProp,
        IReadOnlyList<ElementSlotInfo> elementSlots,
        INamedTypeSymbol element,
        out Diagnostic? diagnostic)
    {
        diagnostic = null;
        var valueProps = ImmutableDictionary.CreateBuilder<string, string>(System.StringComparer.Ordinal);
        var slots = ImmutableDictionary.CreateBuilder<string, string>(System.StringComparer.Ordinal);
        string? contentMember = null;
        var descriptionMapped = false;
        if (wrapCommand is null)
            return new CommandInfo(valueProps.ToImmutable(), slots.ToImmutable(), null, false);

        var problems = new List<string>();
        foreach (var na in wrapCommand.NamedArguments)
        {
            if (na.Key is not ("Label" or "Description" or "Icon") || na.Value.Value is not string target) continue;
            var member = na.Key;
            var isIcon = member == "Icon";
            var slot = elementSlots.FirstOrDefault(s => s.ControlProp == target);
            var prop = props.FirstOrDefault(p => p.ControlProp == target);
            if (slot is not null)
                slots[slot.Name] = member;
            else if (contentProp is not null && contentProp == target)
                contentMember = member;
            else if (!isIcon && prop is { Controlled: false, Convert: null, Unconditional: false }
                && prop.ValueType is "string" or "object")
                valueProps[prop.Name] = member;
            else
            {
                problems.Add(isIcon
                    ? $"Icon target '{target}' is not the content slot or a [WrapElementSlot] slot"
                    : $"{member} target '{target}' is not a surfaced one-way string or object property, the content slot, or a [WrapElementSlot] slot");
                continue;
            }
            if (member == "Description") descriptionMapped = true;
        }
        if (problems.Count > 0)
            diagnostic = Diagnostic.Create(UnmappableWrapCommand,
                wrapCommand.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? element.Locations.FirstOrDefault(),
                element.Name, string.Join("; ", problems));
        return new CommandInfo(valueProps.ToImmutable(), slots.ToImmutable(), contentMember, descriptionMapped);
    }

    // The element a slot (or the content slot) mounts: its own element, else the command's metadata
    // as an element (an icon through Icon(...), text through TextBlock(...)).
    private static void EmitCommandSlotFallback(StringBuilder sb, string elementName, string helper, string slot, string member)
    {
        var build = member == "Icon" ? $"{FactoriesFqn}.Icon(__v)" : $"{FactoriesFqn}.TextBlock(__v)";
        sb.AppendLine($"    private static global::Microsoft.UI.Reactor.Core.Element? {helper}({elementName} e) =>");
        sb.AppendLine($"        e.{slot} ?? (e.Command?.{member} is {{ }} __v ? {build} : null);");
        sb.AppendLine();
    }

    // The value a one-way prop writes: its own value, else the command's text metadata.
    private static void EmitCommandValueFallback(StringBuilder sb, string elementName, PropInfo p, string member)
    {
        if (p.Dp is not null)
        {
            var optional = $"global::Microsoft.UI.Reactor.Optional<{p.ValueType}>";
            sb.AppendLine($"    private static {optional} __{p.Name}OrCommand({elementName} e) =>");
            sb.AppendLine($"        e.{p.Name}.HasValue ? e.{p.Name} : e.Command?.{member} is {{ }} __v ? {optional}.Of(__v) : {optional}.Unset;");
        }
        else
        {
            sb.AppendLine($"    private static {p.ValueType}? __{p.Name}OrCommand({elementName} e) => e.{p.Name} ?? e.Command?.{member};");
        }
        sb.AppendLine();
    }
}
