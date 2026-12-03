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
        id: "REACTORGEN024",
        title: "WrapCommand can't be applied",
        messageFormat: "WrapCommand on '{0}' can't be applied: {1}",
        category: "Reactor.Wrappers",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <summary>The resolved [WrapCommand] mappings. Each map goes from the element-facing member
    /// name to the <c>Command</c> member (<c>Label</c>, <c>Description</c> or <c>Icon</c>) it falls back to.
    /// <see cref="SlotTexts"/> holds text mapped onto a text-or-element slot's string, so the control
    /// gets a native string rather than a <c>TextBlock</c>.</summary>
    private sealed record CommandInfo(
        ImmutableDictionary<string, string> ValueProps,
        ImmutableDictionary<string, string> Slots,
        ImmutableDictionary<string, string> SlotTexts,
        string? ContentMember,
        bool DescriptionMapped);

    private static CommandInfo ResolveCommand(
        AttributeData? wrapCommand,
        ImmutableArray<PropInfo> props,
        string? contentProp,
        IReadOnlyList<ElementSlotInfo> elementSlots,
        INamedTypeSymbol control,
        INamedTypeSymbol element,
        out Diagnostic? diagnostic)
    {
        diagnostic = null;
        var valueProps = ImmutableDictionary.CreateBuilder<string, string>(System.StringComparer.Ordinal);
        var slots = ImmutableDictionary.CreateBuilder<string, string>(System.StringComparer.Ordinal);
        var slotTexts = ImmutableDictionary.CreateBuilder<string, string>(System.StringComparer.Ordinal);
        string? contentMember = null;
        var descriptionMapped = false;
        if (wrapCommand is null)
            return new CommandInfo(valueProps.ToImmutable(), slots.ToImmutable(), slotTexts.ToImmutable(), null, false);

        var contentTypeFqn = contentProp is not null && FindContentProperty(control, contentProp) is { } cps
            ? cps.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
            : null;
        var problems = new List<string>();
        foreach (var (member, target) in wrapCommand.NamedArguments
            .Where(na => na.Key is "Label" or "Description" or "Icon" && na.Value.Value is string)
            .Select(na => (na.Key, (string)na.Value.Value!)))
        {
            var isIcon = member == "Icon";
            var slot = elementSlots.FirstOrDefault(s => s.ControlProp == target);
            var prop = props.FirstOrDefault(p => p.ControlProp == target);
            var isContent = contentProp is not null && contentProp == target;
            // A slot holds the mounted fallback (an IconElement, or a TextBlock for text), so its
            // control property must accept that element.
            var slotTypeFqn = slot is not null ? slot.ControlPropTypeFqn : isContent ? contentTypeFqn : null;
            // A text-or-element slot writes text as the control's own string.
            if (!isIcon && slot is { TextProp: not null })
            {
                slotTexts[slot.Name] = member;
                if (member == "Description") descriptionMapped = true;
                continue;
            }
            // An IconData slot takes the command's icon as data; it has nowhere to put text.
            if (slot is { Icon: true })
            {
                if (isIcon) slots[slot.Name] = member;
                else problems.Add($"{member} target '{target}' is an icon slot, which can't hold text");
                continue;
            }
            if ((slot is not null || isContent) && !AcceptsFallback(slotTypeFqn, isIcon))
            {
                problems.Add($"{member} target '{target}' is a slot of type '{slotTypeFqn}', which can't hold {(isIcon ? "an icon" : "a TextBlock")}");
                continue;
            }
            if (slot is not null)
                slots[slot.Name] = member;
            else if (isContent)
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
        return new CommandInfo(valueProps.ToImmutable(), slots.ToImmutable(), slotTexts.ToImmutable(), contentMember, descriptionMapped);
    }

    // Whether a slot's control property can hold the mounted fallback: any object/UIElement/
    // FrameworkElement property, plus an IconElement property for an icon or a TextBlock property
    // for text.
    private static bool AcceptsFallback(string? typeFqn, bool isIcon) =>
        typeFqn is null or "object" or "global::System.Object"
            or "global::Microsoft.UI.Xaml.UIElement" or "global::Microsoft.UI.Xaml.FrameworkElement"
        || (isIcon
            ? typeFqn == "global::Microsoft.UI.Xaml.Controls.IconElement"
            : typeFqn == "global::Microsoft.UI.Xaml.Controls.TextBlock");

    // The element a slot (or the content slot) mounts: its own element, else the command's metadata
    // as an element (an icon through Icon(...), text through TextBlock(...)). A text-or-element
    // slot's own text also outranks the command, so the fallback applies only when both are unset.
    private static void EmitCommandSlotFallback(StringBuilder sb, string elementName, string helper, string slot, string member, string? textProp = null, bool iconSlot = false)
    {
        var textUnset = textProp is null ? "" : $"e.{textProp} is null && ";
        if (iconSlot)
        {
            // An IconData slot: the command's icon is the data itself.
            sb.AppendLine($"    private static global::Microsoft.UI.Reactor.Core.IconData? {helper}({elementName} e) =>");
            sb.AppendLine(textProp is null
                ? $"        e.{slot} ?? e.Command?.{member};"
                : $"        e.{slot} ?? ({textUnset}e.Command?.{member} is {{ }} __v ? __v : null);");
            sb.AppendLine();
            return;
        }
        var build = member == "Icon" ? $"{FactoriesFqn}.Icon(__v)" : $"{FactoriesFqn}.TextBlock(__v)";
        sb.AppendLine($"    private static global::Microsoft.UI.Reactor.Core.Element? {helper}({elementName} e) =>");
        sb.AppendLine($"        e.{slot} ?? ({textUnset}e.Command?.{member} is {{ }} __v ? {build} : null);");
        sb.AppendLine();
    }

    // The string a text-or-element slot writes when it has no element: its own text, else the
    // command's text metadata.
    private static void EmitCommandTextFallback(StringBuilder sb, string elementName, string helper, string textProp, string member)
    {
        sb.AppendLine($"    private static string? {helper}({elementName} e) => e.{textProp} ?? e.Command?.{member};");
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
