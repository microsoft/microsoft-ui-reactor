using System.Text;
using Microsoft.UI.Reactor.Analyzers.Modifiers;

namespace Microsoft.UI.Reactor.ModifierGen;

/// <summary>
/// Spec 067 §4.3: turns <see cref="ModifierSchema"/> into checked-in C#. Each output is a
/// repo-relative path and its full text with <c>\n</c> line endings. <c>Program</c> writes them, and
/// <c>ModifierMatrixSchemaAgreementTests.Generated_Files_Are_Fresh</c> (Reactor.Tests) compares them
/// with the checked-in files, ignoring line endings.
/// </summary>
internal static class ModifierEmitter
{
    internal const string ProbeTablePath = "tests/Reactor.AppTests.Host/SelfTest/ModifierMatrix/ModifierProbes.Generated.cs";

    internal const string ElementModifiersPath = "src/Reactor/Core/Element.Modifiers.Generated.cs";
    internal const string AppliedModifierMapPath = "src/Reactor/Core/Diagnostics/AppliedModifierMap.Generated.cs";
    internal const string ThemeBindingsPath = "src/Reactor/Core/ThemeBindingApplier.Generated.cs";
    internal const string ReconcilerModifiersPath = "src/Reactor/Core/Reconciler.Modifiers.Generated.cs";
    internal const string ElementPoolPath = "src/Reactor/Core/ElementPool.Generated.cs";
    internal const string ReconcilerPoolingPath = "src/Reactor/Core/Reconciler.Pooling.Generated.cs";
    internal const string AccessibilityApplierPath = "src/Reactor/Core/AccessibilityApplier.Generated.cs";

    /// <summary>Every generated file.</summary>
    internal static IReadOnlyList<(string RelativePath, string Content)> EmitAll() =>
    [
        (ProbeTablePath, EmitProbeTable()),
        (ElementModifiersPath, EmitElementModifiers()),
        (AppliedModifierMapPath, EmitAppliedModifierMap()),
        (ThemeBindingsPath, EmitThemeBindings()),
        (ReconcilerModifiersPath, EmitReconcilerModifiers()),
        (ElementPoolPath, EmitElementPool()),
        (ReconcilerPoolingPath, EmitReconcilerPooling()),
        (AccessibilityApplierPath, EmitAccessibilityApplier()),
    ];

    /// <summary>One <c>ApplyModifiers</c> family helper layer 3 generates whole.</summary>
    /// <param name="Name">The helper's name. It keeps its call site in <c>ApplyModifiers</c>, so the apply order does not move.</param>
    /// <param name="Summary">Its doc summary.</param>
    /// <param name="First">The first <see cref="ModifierSchema.Slots"/> entry it writes.</param>
    /// <param name="Last">The last; every slot between them, in schema (apply) order, belongs to the helper.</param>
    /// <param name="SharedGate">
    /// Slots gated on one receiver type that share a single <c>if (fe is T Variable) { … }</c> block,
    /// as the hand-written helper does.
    /// </param>
    /// <param name="InlineGates">
    /// Slots gated on one receiver type whose arms carry the type test in each condition,
    /// <c>… &amp;&amp; fe is T Set</c> and <c>… &amp;&amp; fe is T Clear</c> (issue #986). A gated slot must be
    /// declared in exactly one of the two; the shape is never inferred. The pattern-variable names
    /// are declared rather than derived so the output stays token-identical to the hand-written
    /// arms it replaces, which is what reviewers diff it against.
    /// </param>
    /// <param name="ReceiverChains">
    /// Slots written to several receivers, tried in apply order inside the set and the reset arm:
    /// <c>if (fe is T1 v1) … else if (fe is T2 v2) …</c>. Each is declared with one pattern-variable
    /// name per Apply receiver, in schema order.
    /// </param>
    internal sealed record GeneratedHelper(string Name, string Summary, string First, string Last,
        (string Variable, string[] Slots)? SharedGate = null,
        IReadOnlyDictionary<string, (string Set, string Clear)>? InlineGates = null,
        IReadOnlyDictionary<string, string[]>? ReceiverChains = null);

    /// <summary>The helpers layer 3 generates (spec 067 §11 3a–3e), one family PR at a time.</summary>
    internal static readonly GeneratedHelper[] GeneratedHelpers =
    [
        new("ApplySizeAndAlignmentModifiers", "Width/Height, Min/Max sizes, and the (content) alignments.",
            First: "Width", Last: "VerticalContentAlignment",
            SharedGate: ("contentAlignmentControl", ["HorizontalContentAlignment", "VerticalContentAlignment"])),
        new("ApplyAutomationAndFocusModifiers", "AutomationName/Id, IsDragRegion, ElementSoundMode, and the Tier 1 accessibility and focus properties.",
            First: "AutomationName", Last: "XYFocusKeyboardNavigation",
            InlineGates: new Dictionary<string, (string Set, string Clear)>
            {
                ["ElementSoundMode"] = ("ctrl", "ctrlSnd"),
                ["TabIndex"] = ("tabIdxCtrl", "tabIdxCtrl2"),
            }),
        new("ApplyTypographyModifiers", "FontFamily, FontSize, and FontWeight.",
            First: "FontFamily", Last: "FontWeight",
            ReceiverChains: new Dictionary<string, string[]>
            {
                ["FontFamily"] = ["ffCtrl", "ffTb"],
                ["FontSize"] = ["fsCtrl", "fsTb"],
                ["FontWeight"] = ["fwCtrl", "fwTb"],
            }),
        new("ApplyIsEnabledAndCornerRadiusModifiers", "IsEnabled and CornerRadius.",
            First: "IsEnabled", Last: "CornerRadius",
            InlineGates: new Dictionary<string, (string Set, string Clear)> { ["IsEnabled"] = ("enCtrl", "enCtrl2") },
            ReceiverChains: new Dictionary<string, string[]>
            {
                ["CornerRadius"] = ["crCtrl", "crBdr", "crGrid", "crStack", "crRelative"],
            }),
        new("ApplyVisibilityModifier", "IsVisible, written as Visibility.", First: "IsVisible", Last: "IsVisible"),
        new("ApplyToolTipPlacementModifier", "ToolTipPlacement.", First: "ToolTipPlacement", Last: "ToolTipPlacement"),
    ];

    /// <summary>
    /// One row E composite family whose receiver-bound parts layer 4 generates. The BiDi resolver
    /// that computes the value stays hand-written and calls the generated write helper and reader.
    /// </summary>
    /// <param name="Family">The slots' <c>CompositeFamily</c>.</param>
    /// <param name="Physical">The slot written to the receivers; its Apply receivers form the chain.</param>
    /// <param name="Inline">The logical slots the resolver overlays onto it, in schema order.</param>
    /// <param name="ChainNames">One pattern-variable name per receiver of <paramref name="Physical"/>, in schema order.</param>
    internal sealed record GeneratedComposite(string Family, string Physical, string[] Inline, string[] ChainNames);

    /// <summary>The composite families layer 4 generates (spec 067 §11 layer 4), one family per PR.</summary>
    internal static readonly GeneratedComposite[] GeneratedComposites =
    [
        new("Padding", "Padding", ["PaddingInlineStart", "PaddingInlineEnd"], ["padCtrl", "padBdr", "padSp", "padGrid", "padRelative", "padTb"]),
        new("Border", "BorderThickness", ["BorderInlineStart"], ["btCtrl", "btBdr", "btGrid", "btStack", "btRelative"]),
    ];

    /// <summary>
    /// Spec 067 §11 layer 3: the row A–D apply arms, in today's shape (§7): an ungated set/unset
    /// pair on <c>fe</c> (a property write, an attached owner's <c>SetX</c>, or a row C write through
    /// its <c>ModifierConverters</c> method), a declared <see cref="GeneratedHelper.SharedGate"/> run
    /// inside one <c>if (fe is T x) { … }</c> block, a declared <see cref="GeneratedHelper.InlineGates"/>
    /// arm, or a declared <see cref="GeneratedHelper.ReceiverChains"/> arm. Anything else (hand-coded,
    /// a gated converted slot, or a gated slot or chain left undeclared) throws, so a family whose
    /// arms look different gets its emitter support in its own PR instead of being silently reshaped.
    /// </summary>
    internal static string EmitReconcilerModifiers() => EmitReconcilerModifiers(GeneratedHelpers, GeneratedComposites);

    /// <summary>Emits <paramref name="helpers"/> and <paramref name="composites"/>; tests pass invalid declarations to pin the validation.</summary>
    internal static string EmitReconcilerModifiers(IReadOnlyList<GeneratedHelper> helpers, IReadOnlyList<GeneratedComposite>? composites = null)
    {
        var sb = new StringBuilder();
        sb.Append("// <auto-generated>\n");
        sb.Append("// Generated by tools/Reactor.ModifierGen from src/Reactor.Analyzers/Modifiers/ModifierSchema.cs.\n");
        sb.Append("// Do not edit. Regenerate with: dotnet run --project tools/Reactor.ModifierGen\n");
        sb.Append("// </auto-generated>\n");
        sb.Append("#nullable enable\n\n");
        sb.Append("using Microsoft.UI.Xaml;\n");
        sb.Append("using WinUI = Microsoft.UI.Xaml.Controls;\n\n");
        sb.Append("namespace Microsoft.UI.Reactor.Core;\n\n");
        sb.Append("public sealed partial class Reconciler\n{");
        foreach (var helper in helpers)
        {
            var first = Array.FindIndex(ModifierSchema.Slots, s => s.Name == helper.First);
            var last = Array.FindIndex(ModifierSchema.Slots, s => s.Name == helper.Last);
            if (first < 0 || last < first)
                throw new InvalidOperationException($"{helper.Name}: First '{helper.First}' and Last '{helper.Last}' must name slots in ModifierSchema.Slots, in that order.");
            var slots = ModifierSchema.Slots.Skip(first).Take(last - first + 1).ToList();
            var shared = helper.SharedGate?.Slots ?? [];
            var inline = helper.InlineGates ?? new Dictionary<string, (string Set, string Clear)>();
            var chains = helper.ReceiverChains ?? new Dictionary<string, string[]>();
            foreach (var slot in slots)
            {
                if (slot.Shape is not (ApplyShape.Simple or ApplyShape.Attached or ApplyShape.Converted))
                    throw new InvalidOperationException($"{helper.Name}: {slot.Name} is {slot.Shape}, and only Simple, Attached and Converted slots are emitted so far. "
                        + "Add its shape to EmitReconcilerModifiers in the PR that generates it, or end the helper's slot range before it.");
                if (slot.Shape == ApplyShape.Converted && slot.Converter is null)
                    throw new InvalidOperationException($"{helper.Name}: {slot.Name} is Converted but declares no Converter. "
                        + "Add .Converted(\"<method>\") to its schema row and the method to ModifierConverters.");
                if (slot.Shape == ApplyShape.Converted
                    && slot.ReceiversWith(ReceiverRole.Apply).ToList() is var convertedReceivers
                    && (convertedReceivers.Count != 1 || convertedReceivers[0].Type != ModifierSchema.FrameworkElement))
                    throw new InvalidOperationException($"{helper.Name}: {slot.Name} is Converted with Apply receivers "
                        + $"({string.Join(", ", convertedReceivers.Select(r => r.SimpleType))}), and only a single ungated FrameworkElement receiver is emitted so far. "
                        + "Add gated converted arms to EmitReconcilerModifiers in the PR that generates it, or end the helper's slot range before it.");
                if (slot.Write == WriteEquality.Reference && !ReferenceTypes.Contains(slot.ClrType))
                    throw new InvalidOperationException($"{helper.Name}: {slot.Name} compares by reference, but {slot.ClrType} is not in ReferenceTypes. "
                        + "Add it there if it is a reference type.");
                var receivers = slot.ReceiversWith(ReceiverRole.Apply).ToList();
                var inGate = shared.Contains(slot.Name) || inline.ContainsKey(slot.Name);
                if (receivers.Count > 1 || chains.ContainsKey(slot.Name))
                {
                    if (!chains.TryGetValue(slot.Name, out var names) || names.Length != receivers.Count || receivers.Count < 2 || inGate)
                        throw new InvalidOperationException($"{helper.Name}: {slot.Name} has {receivers.Count} Apply receiver{(receivers.Count == 1 ? "" : "s")} ({string.Join(", ", receivers.Select(r => r.SimpleType))}). "
                            + "A chain of two or more is declared in ReceiverChains only, with one pattern-variable name per receiver in schema order.");
                    continue;
                }
                var receiver = receivers.Single();
                var declared = (shared.Contains(slot.Name) ? 1 : 0) + (inline.ContainsKey(slot.Name) ? 1 : 0);
                if ((receiver.Type == ModifierSchema.FrameworkElement) != (declared == 0) || declared > 1)
                    throw new InvalidOperationException(receiver.Type == ModifierSchema.FrameworkElement
                        ? $"{helper.Name}: {slot.Name} is ungated, so it cannot be in SharedGate or InlineGates."
                        : $"{helper.Name}: {slot.Name} is gated on {receiver.SimpleType}; declare its arm shape in exactly one of SharedGate or InlineGates.");
            }
            foreach (var name in shared.Concat(inline.Keys).Concat(chains.Keys))
                if (!slots.Any(s => s.Name == name))
                    throw new InvalidOperationException($"{helper.Name}: '{name}' is declared as gated but is not in the helper's slot range.");

            sb.Append("\n    /// <summary>").Append(helper.Summary).Append("</summary>\n");
            sb.Append("    private static void ").Append(helper.Name).Append("(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m)\n    {\n");
            for (var i = 0; i < slots.Count;)
            {
                if (i > 0) sb.Append('\n');
                var slot = slots[i];
                var (set, unset, value) = Guards(slot);
                var indent = "        ";
                var armSeparator = "\n" + indent + "    ";
                if (chains.TryGetValue(slot.Name, out var chainNames))
                {
                    var chain = slot.ReceiversWith(ReceiverRole.Apply).ToList();
                    sb.Append(indent).Append("if (").Append(set).Append(")\n");
                    AppendChain(sb, indent, chain, chainNames, (r, v) => $"{v}.{r.Property} = {value}");
                    sb.Append(indent).Append("else if (").Append(unset).Append(")\n");
                    AppendChain(sb, indent, chain, chainNames, (r, v) => Clear(r, r.Type, v));
                    i++;
                    continue;
                }
                var receiver = slot.ReceiversWith(ReceiverRole.Apply).Single();
                if (receiver.Type == ModifierSchema.FrameworkElement)
                {
                    sb.Append(indent).Append("if (").Append(set).Append(')').Append(armSeparator).Append(Write(slot, receiver, "fe", value)).Append(";\n");
                    sb.Append(indent).Append("else if (").Append(unset).Append(')').Append(armSeparator).Append(Clear(receiver, receiver.DpOwner, "fe")).Append(";\n");
                    i++;
                    continue;
                }
                if (inline.TryGetValue(slot.Name, out var vars))
                {
                    var type = TypeRef(receiver.Type);
                    sb.Append(indent).Append("// The reset arm re-tests the type under its own variable: reaching the else only proves the\n");
                    sb.Append(indent).Append("// set condition was false, which every non-").Append(receiver.SimpleType).Append(" satisfies, and dropping the modifier\n");
                    sb.Append(indent).Append("// must not clear a value a non-").Append(receiver.SimpleType).Append(" carries on its own (issue #986).\n");
                    sb.Append(indent).Append("if (").Append(set).Append(" && fe is ").Append(type).Append(' ').Append(vars.Set).Append(')').Append(armSeparator)
                        .Append(vars.Set).Append('.').Append(receiver.Property).Append(" = ").Append(value).Append(";\n");
                    sb.Append(indent).Append("else if (").Append(unset).Append(" && fe is ").Append(type).Append(' ').Append(vars.Clear).Append(')').Append(armSeparator)
                        .Append(Clear(receiver, receiver.Type, vars.Clear)).Append(";\n");
                    i++;
                    continue;
                }

                var run = slots.Skip(i).TakeWhile(s => shared.Contains(s.Name)).ToList();
                if (run.Count != shared.Length || run.Any(s => s.ReceiversWith(ReceiverRole.Apply).Single().Type != receiver.Type))
                    throw new InvalidOperationException($"{helper.Name}: the SharedGate slots must be consecutive and gated on one receiver type.");
                var variable = helper.SharedGate!.Value.Variable;
                sb.Append(indent).Append("if (fe is ").Append(TypeRef(receiver.Type)).Append(' ').Append(variable).Append(")\n").Append(indent).Append("{\n");
                for (var j = 0; j < run.Count; j++)
                {
                    var gated = run[j].ReceiversWith(ReceiverRole.Apply).Single();
                    var (gSet, gUnset, gValue) = Guards(run[j]);
                    if (j > 0) sb.Append('\n');
                    sb.Append("            if (").Append(gSet).Append(")\n                ").Append(variable).Append('.').Append(gated.Property).Append(" = ").Append(gValue).Append(";\n");
                    sb.Append("            else if (").Append(gUnset).Append(")\n                ").Append(Clear(gated, gated.Type, variable)).Append(";\n");
                }
                sb.Append(indent).Append("}\n");
                i += run.Count;
            }
            sb.Append("    }\n");
        }
        foreach (var composite in composites ?? [])
            EmitComposite(sb, composite);
        sb.Append("}\n");
        return sb.ToString();
    }

    // Spec 067 layer 4: a row E family's receiver-bound parts, from its physical slot's Apply
    // receivers. The write fires when the resolved value differs from the previous physical value,
    // an inline slot changed, or the previous overlay wrote something else (overlayStale). The
    // release fires when no slot of the family is set and one was before. Both are the
    // hand-written conditions over the bag, but the release is the write's else branch, so a
    // resolver must hand back null for a family the bag no longer sets (issue #1749).
    private static void EmitComposite(StringBuilder sb, GeneratedComposite composite)
    {
        var family = ModifierSchema.Slots.Where(s => s.CompositeFamily == composite.Family).Select(s => s.Name).ToList();
        if (family.Count == 0)
            throw new InvalidOperationException($"Composite {composite.Family}: no schema slot declares CompositeFamily \"{composite.Family}\". Known families: "
                + string.Join(", ", ModifierSchema.Slots.Select(s => s.CompositeFamily).OfType<string>().Distinct()) + ".");
        string[] declared = [composite.Physical, .. composite.Inline];
        if (!family.SequenceEqual(declared, StringComparer.Ordinal))
            throw new InvalidOperationException($"Composite {composite.Family}: declare the physical slot, then its inline slots, as the schema orders them: [{string.Join(", ", family)}].");
        var physical = ModifierSchema.Slots.Single(s => s.Name == composite.Physical);
        var chain = physical.ReceiversWith(ReceiverRole.Apply).ToList();
        if (chain.Count < 2 || chain.Count != composite.ChainNames.Length || chain.Any(r => r.Type == ModifierSchema.FrameworkElement))
            throw new InvalidOperationException($"Composite {composite.Family}: {physical.Name} has Apply receivers ({string.Join(", ", chain.Select(r => r.SimpleType))}). "
                + "A generated composite needs a chain of two or more gated receivers and one ChainNames entry per receiver; a single FrameworkElement receiver has nothing to generate.");
        var resolver = physical.HandCodedMethod
            ?? throw new InvalidOperationException($"Composite {composite.Family}: {physical.Name} names no resolver method.");
        var p = physical.Name;
        var name = "ApplyResolved" + p + "Modifier";

        sb.Append("\n    /// <summary>").Append(p).Append(" written to its receivers once <c>").Append(resolver)
            .Append("</c> has resolved the BiDi overlay into <paramref name=\"resolved\"/>.</summary>\n");
        sb.Append("    private static void ").Append(name)
            .Append("(FrameworkElement fe, ElementModifiers? oldM, ElementModifiers m, Thickness? resolved, bool overlayStale)\n    {\n");
        sb.Append("        if (resolved.HasValue && (resolved != oldM?.").Append(p);
        foreach (var x in composite.Inline) sb.Append(" || m.").Append(x).Append(" != oldM?.").Append(x);
        sb.Append(" || overlayStale))\n");
        AppendChain(sb, "        ", chain, composite.ChainNames, (r, v) => $"{v}.{r.Property} = resolved.Value");
        sb.Append("        // Released through ClearValue, never a zero local, so the styled value shows again (#952).\n");
        sb.Append("        else if (").Append(string.Join(" && ", declared.Select(x => $"!m.{x}.HasValue")))
            .Append("\n            && (").Append(string.Join(" || ", declared.Select(x => $"oldM?.{x}.HasValue == true"))).Append("))\n");
        AppendChain(sb, "        ", chain, composite.ChainNames, (r, v) => Clear(r, r.Type, v));
        sb.Append("    }\n");

        sb.Append("\n    /// <summary>The ").Append(p).Append(" the element holds now, the overlay's base when the bag has none.</summary>\n");
        sb.Append("    private static Thickness Read").Append(p).Append("(FrameworkElement fe) => fe switch\n    {\n");
        for (var k = 0; k < chain.Count; k++)
            sb.Append("        ").Append(TypeRef(chain[k].Type)).Append(' ').Append(composite.ChainNames[k]).Append(" => ")
                .Append(composite.ChainNames[k]).Append('.').Append(chain[k].Property).Append(",\n");
        sb.Append("        _ => new Thickness(),\n    };\n");
    }

    // Reference-typed field types; the rest are value types read through Nullable<T>.
    private static readonly HashSet<string> ReferenceTypes = new(StringComparer.Ordinal) { "string", "Microsoft.UI.Xaml.Media.FontFamily" };

    // The changed / released guards and the value expression of a set/unset pair (spec 067 §6.6).
    // A reference-compared field (WriteEquality.Reference) is changed when it is a different instance.
    private static (string Set, string Unset, string Value) Guards(ModifierSlot slot)
    {
        var x = slot.Name;
        if (!ReferenceTypes.Contains(slot.ClrType))
            return ($"m.{x}.HasValue && m.{x} != oldM?.{x}", $"!m.{x}.HasValue && oldM?.{x}.HasValue == true", $"m.{x}.Value");
        var changed = slot.Write == WriteEquality.Reference ? $"!ReferenceEquals(m.{x}, oldM?.{x})"
            : slot.Skip == SkipEquality.FontFamilyValue ? $"!Element.FontFamiliesEqual(m.{x}, oldM?.{x})"
            : slot.Skip == SkipEquality.BrushValue ? $"!global::Microsoft.UI.Reactor.BrushHelper.BrushesEqual(m.{x}, oldM?.{x})"
            : $"m.{x} != oldM?.{x}";
        return ($"m.{x} is not null && {changed}", $"m.{x} is null && oldM?.{x} is not null", $"m.{x}");
    }

    // One arm body of a receiver chain: the first receiver the element is wins.
    private static void AppendChain(StringBuilder sb, string indent, List<ModifierReceiver> chain, string[] names, Func<ModifierReceiver, string, string> body)
    {
        sb.Append(indent).Append("{\n");
        for (var k = 0; k < chain.Count; k++)
        {
            sb.Append(indent).Append("    ").Append(k > 0 ? "else if (fe is " : "if (fe is ").Append(TypeRef(chain[k].Type)).Append(' ').Append(names[k]).Append(") ")
                .Append(body(chain[k], names[k])).Append(";\n");
        }
        sb.Append(indent).Append("}\n");
    }

    // The write of an ungated arm. A row C slot converts the value through ModifierConverters first.
    private static string Write(ModifierSlot slot, ModifierReceiver receiver, string target, string value)
    {
        if (slot.Converter is { } converter)
            value = $"ModifierConverters.{converter}({value})";
        return slot.AttachedOwner is { } owner
            ? $"{TypeRef(owner)}.Set{receiver.Property}({target}, {value})"
            : $"{target}.{receiver.Property} = {value}";
    }

    // An ungated arm clears the DP through its declaring type; a gated one through the receiver it
    // tested (WinUI.Control.TabIndexProperty resolves to UIElement's), as the hand-written arms do.
    private static string Clear(ModifierReceiver receiver, string owner, string target) =>
        $"{target}.ClearValue({TypeRef(owner)}.{receiver.Property}Property)";
    // The names the hand-written reconciler uses, through the generated file's usings: a type
    // directly in Microsoft.UI.Xaml.Controls as WinUI.X, directly in Microsoft.UI.Xaml as X.
    private static string TypeRef(string fullName)
    {
        var ns = fullName[..fullName.LastIndexOf('.')];
        return ns switch
        {
            "Microsoft.UI.Xaml.Controls" => "WinUI." + Simple(fullName),
            "Microsoft.UI.Xaml" => Simple(fullName),
            _ => fullName,
        };
    }
    private const string ControlsNamespace = "Microsoft.UI.Xaml.Controls.";

    /// <summary>
    /// Spec 067 §11 layer 2: <c>AppliedModifierMap.Entries</c> and its owner helpers. A slot is
    /// reported against its <see cref="ModifierSlot.ReportTarget"/>, its hand-written owner, or its
    /// Apply receivers: an ungated <c>FrameworkElement</c> receiver as <c>&lt;DpOwner&gt;.&lt;Property&gt;</c>, a
    /// gated chain as <c>&lt;Receiver&gt;.&lt;Property&gt;</c> tested in apply order. Entries follow
    /// <see cref="ModifierSchema.AppliedReportOrder"/>.
    /// </summary>
    internal static string EmitAppliedModifierMap()
    {
        var reported = ModifierSchema.Slots
            .Where(s => s.ReportTarget is not null || s.ReportHandWritten || s.ReceiversWith(ReceiverRole.Apply).Any())
            .ToDictionary(s => s.Name, StringComparer.Ordinal);
        var order = ModifierSchema.AppliedReportOrder;
        var missing = reported.Keys.Except(order).ToList();
        var extra = order.Except(reported.Keys).ToList();
        var duplicated = order.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (missing.Count > 0 || extra.Count > 0 || duplicated.Count > 0)
            throw new InvalidOperationException(
                $"ModifierSchema.AppliedReportOrder must list every reported slot once. Missing: [{string.Join(", ", missing)}]; "
                + $"not reported: [{string.Join(", ", extra)}]; duplicated: [{string.Join(", ", duplicated)}].");

        var sb = Header("Microsoft.UI.Reactor.Core.Diagnostics");
        sb.Append("internal static partial class AppliedModifierMap\n{\n");
        var owners = new List<(string Name, List<ModifierReceiver> Chain)>();
        var entries = new List<string>();
        foreach (var slot in order.Select(name => reported[name]))
        {
            var modifier = slot.Bucket == ModifierBucket.Accessibility ? "Accessibility." + slot.Name : slot.Name;
            var read = slot.Bucket == ModifierBucket.Accessibility ? $"m.Accessibility?.{slot.Name}" : $"m.{slot.Name}";
            if (slot.ReportSuppressedBy is { } suppressor)
                read = $"m.{suppressor} is null ? {read} : null";
            entries.Add($"new(\"{modifier}\", m => {read}, {Owner(slot, owners)}),");
        }
        sb.Append("    internal static readonly Entry[] Entries =\n    [\n");
        foreach (var entry in entries) sb.Append("        ").Append(entry).Append('\n');
        sb.Append("    ];\n");
        foreach (var (ownerName, chain) in owners)
        {
            sb.Append("\n    private static string? ").Append(ownerName).Append("(global::System.Type t) =>\n        ");
            foreach (var receiver in chain)
                sb.Append("Is<global::").Append(receiver.Type).Append(">(t) ? \"").Append(receiver.SimpleType).Append('.')
                    .Append(receiver.Property).Append("\"\n        : ");
            sb.Append("null;\n");
        }
        sb.Append("}\n");
        return sb.ToString();
    }

    private static string Owner(ModifierSlot slot, List<(string Name, List<ModifierReceiver> Chain)> owners)
    {
        if (slot.ReportTarget is { } target) return $"Always(\"{target}\")";
        if (slot.ReportHandWritten) return slot.Name + "Owner";
        var receivers = slot.ReceiversWith(ReceiverRole.Apply).ToList();
        if (receivers is [{ Type: ModifierSchema.FrameworkElement } only])
            return $"Always(\"{Simple(only.DpOwner)}.{only.Property}\")";
        if (receivers.Any(r => r.Type == ModifierSchema.FrameworkElement || !r.Type.StartsWith(ControlsNamespace, StringComparison.Ordinal)))
            throw new InvalidOperationException($"{slot.Name}: a gated report chain must name Microsoft.UI.Xaml.Controls receivers only. "
                + "Declare .Report(target: \"Owner.Property\") on the slot, or .Report(handWritten: true) and write "
                + $"{slot.Name}Owner in AppliedModifierMap.cs.");
        var key = string.Join("|", receivers.Select(r => r.Type + "." + r.Property));
        foreach (var (name, chain) in owners)
            if (string.Join("|", chain.Select(r => r.Type + "." + r.Property)) == key)
                return name;
        owners.Add((slot.Name + "Owner", receivers));
        return slot.Name + "Owner";
    }

    /// <summary>
    /// Spec 067 §11 layer 2: the common-modifier rows of <c>GetDependencyPropertyName</c>, from the
    /// receivers with the <see cref="ReceiverRole.Theme"/> role. The element-specific rows
    /// (<c>PaneBackground</c>) stay hand-written in <c>ThemeBindingApplier</c>.
    /// </summary>
    internal static string EmitThemeBindings()
    {
        var themed = ModifierSchema.Slots.Where(s => s.ReceiversWith(ReceiverRole.Theme).Any()).ToList();
        if (themed.Count == 0) throw new InvalidOperationException("No Theme-role receivers: the ThemeRef path would reach nothing.");
        foreach (var slot in themed)
            if (slot.ReceiversWith(ReceiverRole.Theme).Any(r => r.Property != slot.Name))
                throw new InvalidOperationException($"{slot.Name}: a ThemeRef binding names the property it sets, so every Theme receiver must write {slot.Name}.");

        var sb = Header("Microsoft.UI.Reactor.Core");
        sb.Append("internal static partial class ThemeBindingApplier\n{\n");
        sb.Append("    private static string? GetModifierDependencyPropertyName(global::Microsoft.UI.Xaml.FrameworkElement fe, string property)\n    {\n");
        foreach (var slot in themed)
        {
            sb.Append("        if (property == \"").Append(slot.Name).Append("\" && (")
                .Append(string.Join(" || ", slot.ReceiversWith(ReceiverRole.Theme).Select(r => "fe is global::" + r.Type)))
                .Append("))\n            return \"").Append(slot.Name).Append("\";\n");
        }
        sb.Append("        return null;\n    }\n}\n");
        return sb.ToString();
    }

    /// <summary>
    /// One generated pool-reset helper (spec 067 §11 layer 5). <c>CleanElement</c> calls each where
    /// the resets it holds were hand-written, so they keep their place relative to the hand-written
    /// steps around them (the visual reset, the themed Style clear, the type arms).
    /// </summary>
    /// <param name="Name">The helper's name.</param>
    /// <param name="Summary">Its doc summary: where <c>CleanElement</c> calls it.</param>
    /// <param name="Resets">
    /// The (receiver, DP) resets it makes, in order, keyed as <c>Receiver.[AttachedOwner.]Property</c>
    /// like <c>PoolResetExpectations</c>. The order is the hand-written one: a reset can make the
    /// control write another DP (a property-changed callback), so the order is behaviour.
    /// </param>
    internal sealed record PoolResetPhase(string Name, string Summary, string[] Resets);

    /// <summary>
    /// The pool-reset helpers, in call order. Every declared reset that isn't
    /// <see cref="PoolReset.NotReset"/> must be in exactly one, so a new modifier's receiver is placed
    /// here; most belong at the end of <c>ResetStateModifiers</c>.
    /// </summary>
    internal static readonly PoolResetPhase[] PoolResetPhases =
    [
        new("ResetLayoutModifiers", "Size, alignment, Opacity and Visibility. Called before the visual reset.",
        [
            "FrameworkElement.Margin", "FrameworkElement.Width", "FrameworkElement.Height", "FrameworkElement.MinWidth",
            "FrameworkElement.MinHeight", "FrameworkElement.MaxWidth", "FrameworkElement.MaxHeight",
            "FrameworkElement.HorizontalAlignment", "FrameworkElement.VerticalAlignment", "FrameworkElement.Opacity",
            "FrameworkElement.Visibility",
        ]),
        new("ResetThemeAndFlyoutModifiers", "RequestedTheme, ContextFlyout and the .WithFlyout attached flyout (issue #1753). Called after the RenderTransform and FlowDirection clears.",
        [
            "FrameworkElement.RequestedTheme", "FrameworkElement.ContextFlyout", "FrameworkElement.FlyoutBase.AttachedFlyout",
        ]),
        new("ResetStateModifiers", "Automation, focus, tooltip and the per-receiver box, brush, font and state DPs. Called after the themed Style is cleared.",
        [
            "FrameworkElement.AutomationProperties.Name", "FrameworkElement.AutomationProperties.AutomationId",
            "FrameworkElement.AutomationProperties.HelpText", "FrameworkElement.AutomationProperties.FullDescription",
            "FrameworkElement.AutomationProperties.LandmarkType", "FrameworkElement.AutomationProperties.AccessibilityView",
            "FrameworkElement.IsHitTestVisible", "FrameworkElement.IsTabStop", "FrameworkElement.XYFocusKeyboardNavigation",
            "FrameworkElement.TabFocusNavigation",
            "Control.Padding", "Control.CornerRadius", "Control.BorderThickness", "Control.BorderBrush", "Control.Background",
            "Control.IsEnabled", "Control.HorizontalContentAlignment", "Control.VerticalContentAlignment", "Control.Foreground",
            "Control.FontFamily", "Control.FontSize", "Control.FontWeight", "Control.TabIndex", "Control.ElementSoundMode",
            "Border.Padding", "Border.CornerRadius", "Border.BorderThickness", "Border.BorderBrush", "Border.Background",
            "Panel.Background",
            "Grid.Padding", "Grid.CornerRadius", "Grid.BorderThickness", "Grid.BorderBrush",
            "StackPanel.Padding", "StackPanel.CornerRadius", "StackPanel.BorderThickness", "StackPanel.BorderBrush",
            "TextBlock.Padding", "TextBlock.Foreground",
            "FrameworkElement.TitleBar.IsDragRegion", "FrameworkElement.AutomationProperties.IsRequiredForForm",
            "FrameworkElement.AutomationProperties.LiveSetting", "FrameworkElement.AutomationProperties.PositionInSet",
            "FrameworkElement.AutomationProperties.SizeOfSet", "FrameworkElement.AutomationProperties.Level",
            "FrameworkElement.AutomationProperties.ItemStatus", "FrameworkElement.AutomationProperties.LabeledBy",
            "FrameworkElement.AutomationProperties.DescribedBy", "FrameworkElement.AutomationProperties.FlowsTo",
            "FrameworkElement.AutomationProperties.FlowsFrom",
            "FrameworkElement.XYFocusUp", "FrameworkElement.XYFocusDown", "FrameworkElement.XYFocusLeft", "FrameworkElement.XYFocusRight",
            "FrameworkElement.ToolTipService.ToolTip", "FrameworkElement.ToolTipService.Placement",
            "FrameworkElement.ToolTipService.PlacementTarget", "FrameworkElement.AutomationProperties.HeadingLevel",
            "FrameworkElement.AccessKey",
        ]),
        new("ResetTextBlockSizeAndWeight", "TextBlock FontSize and FontWeight. Called in CleanElement's TextBlock arm, after the text is cleared.",
        [
            "TextBlock.FontSize", "TextBlock.FontWeight",
        ]),
        new("ResetTextBlockFontFamily", "TextBlock FontFamily. Called at the end of CleanElement's TextBlock arm.",
        [
            "TextBlock.FontFamily",
        ]),
        new("ResetRichTextBlockForeground", "RichTextBlock Foreground. Called in CleanElement's RichTextBlock arm, after the blocks are cleared.",
        [
            "RichTextBlock.Foreground",
        ]),
    ];

    /// <summary>
    /// Spec 067 §11 layer 5: the <c>ElementPool</c> helpers that reset every (receiver, DP) a modifier
    /// writes on a pooled type, one per <see cref="PoolResetPhases"/> entry. A
    /// <c>FrameworkElement</c> receiver is reset on the element itself, through the DP's declaring
    /// type. A run of resets on another receiver type shares one <c>if (fe is T poolT)</c> block, reset
    /// through that type, as the hand-written arms were. A <see cref="PoolReset.WriteDefault"/>
    /// receiver gets its literal back, and a <see cref="PoolReset.NotReset"/> one nothing. Several
    /// slots writing one DP (a physical slot and its BiDi logical edges) reset it once.
    /// </summary>
    internal static string EmitElementPool()
    {
        var declared = new Dictionary<string, (ModifierReceiver Receiver, string Owner)>(StringComparer.Ordinal);
        foreach (var slot in ModifierSchema.Slots)
        {
            foreach (var receiver in slot.ReceiversWith(ReceiverRole.Apply).Where(r => r.Pool != PoolReset.NotReset))
            {
                var owner = receiver.Type == ModifierSchema.FrameworkElement ? receiver.DpOwner : receiver.Type;
                declared.TryAdd(PoolKey(receiver), (receiver, owner));
            }
        }
        var placed = PoolResetPhases.SelectMany(phase => phase.Resets).ToList();
        var duplicated = placed.GroupBy(key => key).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        var unplaced = declared.Keys.Except(placed).ToList();
        var undeclared = placed.Except(declared.Keys).ToList();
        if (duplicated.Count > 0 || unplaced.Count > 0 || undeclared.Count > 0)
            throw new InvalidOperationException(
                "ModifierEmitter.PoolResetPhases must place every declared pool reset once. "
                + $"Not placed (add each to a phase, usually the end of ResetStateModifiers): [{string.Join(", ", unplaced)}]; "
                + $"not a declared reset (remove it, or fix the receiver's .Pool(...) in ModifierSchema): [{string.Join(", ", undeclared)}]; "
                + $"placed twice: [{string.Join(", ", duplicated)}].");

        var sb = new StringBuilder();
        sb.Append("// <auto-generated>\n");
        sb.Append("// Generated by tools/Reactor.ModifierGen from src/Reactor.Analyzers/Modifiers/ModifierSchema.cs.\n");
        sb.Append("// Do not edit. Regenerate with: dotnet run --project tools/Reactor.ModifierGen\n");
        sb.Append("// </auto-generated>\n");
        sb.Append("#nullable enable\n\n");
        sb.Append("using Microsoft.UI.Xaml;\n");
        sb.Append("using WinUI = Microsoft.UI.Xaml.Controls;\n\n");
        sb.Append("namespace Microsoft.UI.Reactor.Core;\n\n");
        sb.Append("public sealed partial class ElementPool\n{\n");
        sb.Append("    /// <summary>\n");
        sb.Append("    /// The exact runtime types <see cref=\"TryRent(global::System.Type, bool)\"/> and <see cref=\"Return\"/> recycle, from\n");
        sb.Append("    /// <c>ModifierSchema.PoolableTypeNames</c>. Membership is exact-type, so a subclass of a listed type is not pooled.\n");
        sb.Append("    /// </summary>\n");
        sb.Append("    internal static readonly global::System.Collections.Generic.HashSet<global::System.Type> PoolableTypes = new()\n    {\n");
        foreach (var name in ModifierSchema.PoolableTypeNames)
            sb.Append("        typeof(WinUI.").Append(name).Append("),\n");
        sb.Append("    };\n");
        foreach (var phase in PoolResetPhases)
        {
            sb.Append("\n    /// <summary>").Append(phase.Summary).Append("</summary>\n");
            sb.Append("    private static void ").Append(phase.Name).Append("(FrameworkElement fe)\n    {\n");
            string? openType = null;
            foreach (var key in phase.Resets)
            {
                var (receiver, owner) = declared[key];
                if (receiver.Type != openType)
                {
                    if (openType is not null && openType != ModifierSchema.FrameworkElement)
                        sb.Append("        }\n");
                    if (receiver.Type != ModifierSchema.FrameworkElement)
                        sb.Append("        if (fe is ").Append(TypeRef(receiver.Type)).Append(" pool").Append(Simple(receiver.Type)).Append(")\n        {\n");
                    openType = receiver.Type;
                }
                var gated = receiver.Type != ModifierSchema.FrameworkElement;
                var target = gated ? "pool" + Simple(receiver.Type) : "fe";
                sb.Append(gated ? "            " : "        ").Append(receiver.Pool == PoolReset.WriteDefault
                    ? $"{target}.{receiver.Property} = {receiver.PoolDefault};"
                    : Clear(receiver, owner, target) + ";").Append('\n');
            }
            if (openType is not null && openType != ModifierSchema.FrameworkElement)
                sb.Append("        }\n");
            sb.Append("    }\n");
        }
        sb.Append("}\n");
        return sb.ToString();
    }

    /// <summary>
    /// Spec 067 §6.2, layer 6: the composition metadata the visual lane and the remaining-owner
    /// bookkeeping read. They are two flags on purpose. <c>DeclaresTransform</c> asks whether a
    /// declared transform takes the visual at mount (<see cref="ModifierSlot.TakesVisualAtMount"/>,
    /// compared with its <see cref="ModifierSlot.IdentityValue"/>). <c>DeclaresRestorableModifier</c>
    /// asks whether a shared target records its edge (<see cref="ModifierSlot.RestorableOwner"/>, by
    /// presence). Opacity is only the second, so <c>.Opacity(0.5)</c> is not visual-lane demand.
    /// </summary>
    internal static string EmitReconcilerPooling()
    {
        var transforms = ModifierSchema.Slots.Where(s => s.TakesVisualAtMount).ToList();
        var restorable = ModifierSchema.Slots.Where(s => s.RestorableOwner).ToList();
        if (transforms.Count == 0 || restorable.Count == 0)
            throw new InvalidOperationException("No TakesVisualAtMount or RestorableOwner slots: the visual lane or the shared-edge record would never fire.");
        var buckets = restorable.Select(s => s.Bucket).Distinct().ToList();
        if (buckets is not [var bucket] || bucket is ModifierBucket.Root)
            throw new InvalidOperationException(
                $"The RestorableOwner slots span [{string.Join(", ", buckets)}]. DeclaresRestorableModifier reads one bucket record; teach the emitter the others first.");

        var sb = new StringBuilder();
        sb.Append("// <auto-generated>\n");
        sb.Append("// Generated by tools/Reactor.ModifierGen from src/Reactor.Analyzers/Modifiers/ModifierSchema.cs.\n");
        sb.Append("// Do not edit. Regenerate with: dotnet run --project tools/Reactor.ModifierGen\n");
        sb.Append("// </auto-generated>\n");
        sb.Append("#nullable enable\n\n");
        sb.Append("using System.Numerics;\n\n");
        sb.Append("namespace Microsoft.UI.Reactor.Core;\n\n");
        sb.Append("public sealed partial class Reconciler\n{\n");
        sb.Append("    /// <summary>\n");
        sb.Append("    /// Whether a declared transform takes the composition visual at mount (spec 066 layers 4 and 5), from the\n");
        sb.Append("    /// <c>TakesVisualAtMount</c> slots. An identity value doesn't (spec 066 §3 invariant 2). A rented control's\n");
        sb.Append("    /// facades read identity, and setters block the lane anyway, so the declared value decides.\n");
        sb.Append("    /// </summary>\n");
        sb.Append("    private static bool DeclaresTransform(ElementModifiers? m)\n");
        sb.Append("        => m is not null\n");
        for (int i = 0; i < transforms.Count; i++)
        {
            var slot = transforms[i];
            var local = char.ToLowerInvariant(slot.Name[0]) + slot.Name.Substring(1);
            sb.Append(i == 0 ? "            && ((" : "                || (")
                .Append("m.").Append(slot.Name).Append(" is { } ").Append(local)
                .Append(" && ").Append(local).Append(" != ").Append(slot.IdentityValue).Append(')')
                .Append(i == transforms.Count - 1 ? ");\n" : "\n");
        }
        sb.Append("\n    /// <summary>\n");
        sb.Append("    /// Whether <paramref name=\"modifiers\"/> declares a composition modifier a shared target must record its edge\n");
        sb.Append("    /// for, so the remaining owner can restore it (spec 066 §6), from the <c>RestorableOwner</c> slots, by presence.\n");
        sb.Append("    /// </summary>\n");
        sb.Append("    private static bool DeclaresRestorableModifier(ElementModifiers? modifiers)\n");
        sb.Append("        => modifiers?.").Append(bucket).Append(" is { } v\n");
        for (int i = 0; i < restorable.Count; i++)
        {
            sb.Append(i == 0 ? "            && (" : "                || ")
                .Append("v.").Append(restorable[i].Name).Append(".HasValue")
                .Append(i == restorable.Count - 1 ? ");\n" : "\n");
        }
        sb.Append("}\n");
        return sb.ToString();
    }

    /// <summary>
    /// Spec 067 §11 layer 7: the mechanical arms of <c>AccessibilityApplier.ApplyAccessibilityModifiers</c>,
    /// one per Simple or Attached slot of the accessibility bucket, in schema order. The bag itself may
    /// be dropped, so every arm is null-tolerant on <c>a</c> (issue #986): the set arm guards with
    /// <c>a is not null &amp;&amp; …</c> and the reset arm reads <c>a?.X</c>, so a dropped bag takes the same
    /// <c>ClearValue</c> path as one dropped modifier. <c>LabeledBy</c> (deferred resolution) and the
    /// reference-edge slots stay hand-written; any other shape in the bucket throws.
    /// </summary>
    internal static string EmitAccessibilityApplier() => EmitAccessibilityApplier(ModifierSchema.Slots);

    /// <summary>Emits the arms of <paramref name="schema"/>'s accessibility slots; tests pass invalid slots to pin the validation.</summary>
    internal static string EmitAccessibilityApplier(IReadOnlyList<ModifierSlot> schema)
    {
        var bucket = schema.Where(s => s.Bucket == ModifierBucket.Accessibility).ToList();
        var unexpected = bucket.Where(s => s.Shape is not (ApplyShape.Simple or ApplyShape.Attached or ApplyShape.HandCoded or ApplyShape.ReferenceEdge)).ToList();
        if (unexpected.Count > 0)
            throw new InvalidOperationException($"Accessibility slots [{string.Join(", ", unexpected.Select(s => $"{s.Name} ({s.Shape})"))}] have a shape "
                + "EmitAccessibilityApplier does not emit. Add it in the PR that generates them, or declare them HandCoded.");
        var slots = bucket.Where(s => s.Shape is ApplyShape.Simple or ApplyShape.Attached).ToList();
        if (slots.Count == 0)
            throw new InvalidOperationException("No Simple or Attached accessibility slots: ApplyAccessibilityPropertyModifiers would write nothing.");
        foreach (var slot in slots)
        {
            var receivers = slot.ReceiversWith(ReceiverRole.Apply).ToList();
            if (receivers.Count != 1 || receivers[0].Type != ModifierSchema.FrameworkElement)
                throw new InvalidOperationException($"{slot.Name}: an accessibility arm writes one ungated FrameworkElement receiver, but this slot declares "
                    + $"[{string.Join(", ", receivers.Select(r => r.SimpleType))}]. Declare it HandCoded and write its arm in "
                    + "AccessibilityApplier.ApplyAccessibilityModifiers, or teach EmitAccessibilityApplier the receiver shape.");
            if (slot.Write != WriteEquality.Value || slot.Converter is not null)
                throw new InvalidOperationException($"{slot.Name}: accessibility arms compare by value and write the value unconverted. Declare it HandCoded "
                    + "and write its arm in AccessibilityApplier.ApplyAccessibilityModifiers, or teach EmitAccessibilityApplier the equality or converter.");
        }

        var sb = new StringBuilder();
        sb.Append("// <auto-generated>\n");
        sb.Append("// Generated by tools/Reactor.ModifierGen from src/Reactor.Analyzers/Modifiers/ModifierSchema.cs.\n");
        sb.Append("// Do not edit. Regenerate with: dotnet run --project tools/Reactor.ModifierGen\n");
        sb.Append("// </auto-generated>\n");
        sb.Append("#nullable enable\n\n");
        sb.Append("using Microsoft.UI.Xaml;\n\n");
        sb.Append("namespace Microsoft.UI.Reactor.Core;\n\n");
        sb.Append("internal static partial class AccessibilityApplier\n{\n");
        sb.Append("    /// <summary>\n");
        sb.Append("    /// The accessibility properties with a plain set/reset shape, ").Append(slots[0].Name).Append(" through ").Append(slots[^1].Name)
            .Append(". Null-tolerant on\n");
        sb.Append("    /// <paramref name=\"a\"/>, so a dropped bag resets them through <c>ClearValue</c> (issues #952, #986).\n");
        sb.Append("    /// </summary>\n");
        sb.Append("    private static void ApplyAccessibilityPropertyModifiers(FrameworkElement fe, AccessibilityModifiers? oldA, AccessibilityModifiers? a)\n    {\n");
        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            var receiver = slot.ReceiversWith(ReceiverRole.Apply).Single();
            var x = slot.Name;
            var (set, unset, value) = ReferenceTypes.Contains(slot.ClrType)
                ? ($"a is not null && a.{x} is not null && a.{x} != oldA?.{x}", $"a?.{x} is null && oldA?.{x} is not null", $"a.{x}")
                : ($"a is not null && a.{x}.HasValue && a.{x} != oldA?.{x}", $"a?.{x}.HasValue != true && oldA?.{x}.HasValue == true", $"a.{x}.Value");
            if (i > 0) sb.Append('\n');
            sb.Append("        if (").Append(set).Append(")\n            ").Append(Write(slot, receiver, "fe", value)).Append(";\n");
            sb.Append("        else if (").Append(unset).Append(")\n            ").Append(Clear(receiver, receiver.DpOwner, "fe")).Append(";\n");
        }
        sb.Append("    }\n}\n");
        return sb.ToString();
    }

    // The key PoolResetExpectations and ModifierPoolResetTests use: the receiver, then the DP, with an
    // attached DP's owner in between (FrameworkElement.AutomationProperties.Name).
    private static string PoolKey(ModifierReceiver receiver)
    {
        var owner = Simple(receiver.DpOwner);
        var attached = owner == receiver.SimpleType || owner is "FrameworkElement" or "UIElement" ? "" : owner + ".";
        return receiver.SimpleType + "." + attached + receiver.Property;
    }
    private static StringBuilder Header(string ns)
    {
        var sb = new StringBuilder();
        sb.Append("// <auto-generated>\n");
        sb.Append("// Generated by tools/Reactor.ModifierGen from src/Reactor.Analyzers/Modifiers/ModifierSchema.cs.\n");
        sb.Append("// Do not edit. Regenerate with: dotnet run --project tools/Reactor.ModifierGen\n");
        sb.Append("// </auto-generated>\n");
        sb.Append("#nullable enable\n\n");
        sb.Append("namespace ").Append(ns).Append(";\n\n");
        return sb;
    }

    /// <summary>The slots the §10.2 matrix covers: rows A–D (simple, converted, attached).</summary>
    internal static IEnumerable<ModifierSlot> MatrixSlots() =>
        ModifierSchema.Slots.Where(s => s.Shape is ApplyShape.Simple or ApplyShape.Converted or ApplyShape.Attached);

    /// <summary>
    /// Spec 067 §8 / §10.2: a typed probe per (slot, Apply receiver) — the receiver type, the DP the
    /// schema says it writes, and a setter that puts a value into an <c>ElementModifiers</c> — so the
    /// matrix fixture needs no reflection and runs in the NativeAOT selftest shards too. The fixture
    /// checks each probe's DP name against its own frozen matrix before using it.
    /// </summary>
    internal static string EmitProbeTable()
    {
        var sb = new StringBuilder();
        sb.Append("// <auto-generated>\n");
        sb.Append("// Generated by tools/Reactor.ModifierGen from src/Reactor.Analyzers/Modifiers/ModifierSchema.cs.\n");
        sb.Append("// Do not edit. Regenerate with: dotnet run --project tools/Reactor.ModifierGen\n");
        sb.Append("// </auto-generated>\n");
        sb.Append("#nullable enable\n\n");
        sb.Append("namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.ModifierMatrix;\n\n");
        sb.Append("internal static partial class ModifierProbes\n{\n");
        sb.Append("    internal static readonly ModifierProbe[] All =\n    [\n");
        foreach (var slot in MatrixSlots())
        {
            foreach (var receiver in slot.ReceiversWith(ReceiverRole.Apply))
            {
                sb.Append("        new(\"").Append(slot.Name).Append("\", typeof(global::").Append(receiver.Type).Append("), \"")
                    .Append(Simple(receiver.DpOwner)).Append('.').Append(receiver.Property).Append("Property\",\n");
                sb.Append("            static () => global::").Append(receiver.DpOwner).Append('.').Append(receiver.Property).Append("Property,\n");
                sb.Append("            static (m, v) => ").Append(WithExpression(slot)).Append(",\n");
                sb.Append("            ").Append(slot.Converter is null ? "null" : "\"" + slot.Converter + "\"").Append("),\n");
            }
        }
        sb.Append("    ];\n}\n");
        return sb.ToString();
    }

    /// <summary>
    /// Spec 067 §11 layer 2: the shallow-skip comparison (<c>ModifierEquality</c>) and the four
    /// <c>Merge</c> bodies. Same shape as the hand-written code they replace (§7): the Layout and
    /// Accessibility buckets compare by record <c>Equals</c>, Visual and root fields one by one,
    /// and the routed handlers through <c>ModifierCallbacksEqual</c>. A schema declaration that
    /// shape cannot express throws here rather than emitting something different.
    /// </summary>
    internal static string EmitElementModifiers()
    {
        var root = Bucket(ModifierBucket.Root);
        var layout = Bucket(ModifierBucket.Layout);
        var visual = Bucket(ModifierBucket.Visual);
        var accessibility = Bucket(ModifierBucket.Accessibility);

        Require(layout, s => s.Skip == SkipEquality.Value, "Layout compares by record Equals, so every Layout slot must be SkipEquality.Value");
        // Record Equals compares the ref fields with their own Equals, which for ElementRef and the
        // ref lists is reference equality, so Reference is what record Equals already does.
        Require(accessibility, s => s.Skip is SkipEquality.Value or SkipEquality.Reference,
            "Accessibility compares by record Equals, so its slots must be SkipEquality.Value or Reference");
        Require(visual, s => s.Skip is SkipEquality.Value or SkipEquality.BrushValue, "Visual slots compare with == or BrushesEqual");
        Require(root, s => s.Skip != SkipEquality.BrushValue, "Root slots hold no brushes");
        // A callback compares by reference and is ignored in visible mode; any other declaration
        // would be emitted with a different meaning, so refuse it.
        Require(root, s => !s.CallbackSlot || s.Skip == SkipEquality.Reference, "Callback slots compare by reference");
        Require(layout.Concat(visual).Concat(accessibility).ToList(), s => !s.CallbackSlot,
            "Callback slots live on the root bag; record Equals would compare them in visible mode too");

        var sb = new StringBuilder();
        sb.Append("// <auto-generated>\n");
        sb.Append("// Generated by tools/Reactor.ModifierGen from src/Reactor.Analyzers/Modifiers/ModifierSchema.cs.\n");
        sb.Append("// Do not edit. Regenerate with: dotnet run --project tools/Reactor.ModifierGen\n");
        sb.Append("// </auto-generated>\n");
        sb.Append("#nullable enable\n\n");
        sb.Append("namespace Microsoft.UI.Reactor.Core;\n\n");

        // ── Skip equality ──
        sb.Append("internal static partial class ModifierEquality\n{\n");
        sb.Append("    internal static partial bool ModifiersEqualCore(ElementModifiers? a, ElementModifiers? b, bool visibleOnly)\n    {\n");
        sb.Append("        if (ReferenceEquals(a, b)) return true;\n");
        sb.Append("        if (a is null || b is null)\n        {\n");
        sb.Append("            if (!visibleOnly) return false;\n");
        sb.Append("            a ??= EmptyModifiers;\n            b ??= EmptyModifiers;\n        }\n\n");
        sb.Append("        var al = a.Layout ?? EmptyLayout;\n        var bl = b.Layout ?? EmptyLayout;\n");
        sb.Append("        if (!ReferenceEquals(al, bl) && !al.Equals(bl)) return false;\n\n");
        sb.Append("        if (!VisualModifiersEqual(a.Visual, b.Visual)) return false;\n\n");
        var notCompared = root.Where(s => s.Skip == SkipEquality.NotCompared).Select(s => s.Name).ToList();
        if (notCompared.Count > 0)
            sb.Append("        // Not compared (ModifierSlot.SkipReason): ").Append(string.Join(", ", notCompared)).Append(".\n");
        var terms = new List<string>();
        var handlersPlaced = false;
        foreach (var slot in root)
        {
            if (slot.CallbackSlot && slot.Family == ModifierFamily.Behavior)
            {
                if (!handlersPlaced) terms.Add("(visibleOnly || ModifierCallbacksEqual(a, b))");
                handlersPlaced = true;
                continue;
            }
            var term = slot.Skip switch
            {
                SkipEquality.NotCompared => null,
                SkipEquality.Value => $"a.{slot.Name} == b.{slot.Name}",
                SkipEquality.FontFamilyValue => $"Element.FontFamiliesEqual(a.{slot.Name}, b.{slot.Name})",
                SkipEquality.Reference when slot.CallbackSlot => $"(visibleOnly || ReferenceEquals(a.{slot.Name}, b.{slot.Name}))",
                SkipEquality.Reference => $"ReferenceEquals(a.{slot.Name}, b.{slot.Name})",
                SkipEquality.BlocksSkipWhenSet =>
                    $"(visibleOnly ? (a.{slot.Name} is null) == (b.{slot.Name} is null) : a.{slot.Name} is null && b.{slot.Name} is null)",
                _ => throw new InvalidOperationException($"{slot.Name}: no root comparison for {slot.Skip}."),
            };
            if (term is not null) terms.Add(term);
        }
        terms.Add("AccessibilityEqual(a.Accessibility, b.Accessibility)");
        sb.Append("        return ").Append(string.Join("\n            && ", terms)).Append(";\n    }\n\n");

        sb.Append("    private static partial bool VisualModifiersEqual(VisualModifiers? a, VisualModifiers? b)\n    {\n");
        sb.Append("        if (ReferenceEquals(a, b)) return true;\n");
        sb.Append("        a ??= EmptyVisual;\n        b ??= EmptyVisual;\n");
        sb.Append("        return ").Append(string.Join("\n            && ", visual.Select(s => s.Skip == SkipEquality.BrushValue
            ? $"BrushHelper.BrushesEqual(a.{s.Name}, b.{s.Name})"
            : $"a.{s.Name} == b.{s.Name}"))).Append(";\n    }\n\n");

        var handlers = root.Where(s => s.CallbackSlot && s.Family == ModifierFamily.Behavior).ToList();
        if (handlers.Count == 0) throw new InvalidOperationException("No routed-handler slots: ModifierCallbacksEqual would be empty.");
        sb.Append("    private static partial bool ModifierCallbacksEqual(ElementModifiers a, ElementModifiers b)\n    {\n");
        sb.Append("        return ").Append(string.Join("\n            && ", handlers.Select(s => $"ReferenceEquals(a.{s.Name}, b.{s.Name})"))).Append(";\n    }\n}\n\n");

        // ── Merge ──
        sb.Append("public partial record ElementModifiers\n{\n");
        EmitColdStorage(sb, root);
        sb.Append("    public partial ElementModifiers Merge(ElementModifiers other)\n    {\n");
        sb.Append("        // Merge buckets at sub-record level. Naming a shim'd property inside the with { } here\n");
        sb.Append("        // would clone the bucket once per moved field (each shim's init re-runs).\n");
        sb.Append("        var mergedLayout = other.Layout is not null\n            ? (Layout is not null ? Layout.Merge(other.Layout) : other.Layout)\n            : Layout;\n");
        sb.Append("        var mergedVisual = other.Visual is not null\n            ? (Visual is not null ? Visual.Merge(other.Visual) : other.Visual)\n            : Visual;\n\n");
        sb.Append("        return this with\n        {\n");
        sb.Append("            Layout = mergedLayout,\n            Visual = mergedVisual,\n");
        EmitMergeFields(sb, root, "            ");
        sb.Append("            Accessibility = other.Accessibility is not null\n");
        sb.Append("                ? (Accessibility is not null ? Accessibility.Merge(other.Accessibility) : other.Accessibility)\n");
        sb.Append("                : Accessibility,\n        };\n    }\n}\n");
        EmitBucketMerge(sb, "LayoutModifiers", layout);
        EmitBucketMerge(sb, "VisualModifiers", visual);
        EmitBucketMerge(sb, "AccessibilityModifiers", accessibility);

        // ── Shared-target layering (issue #1784, spec 067 §6.3) ──
        EmitLayering(sb, root, layout, visual, accessibility);
        return sb.ToString();
    }

    // A field whose apply arm writes a property, so on a shared target only the outermost declaring
    // layer writes it. Behaviours, callbacks, reference edges and the presence-compared rich
    // tooltip and flyout content apply per layer.
    private static bool IsLayeredProperty(ModifierSlot slot) =>
        slot.Shape is not (ApplyShape.Behavior or ApplyShape.ReferenceEdge) && !slot.CallbackSlot && slot.Skip != SkipEquality.BlocksSkipWhenSet;

    // The fields of a layer above that cover `slot` underneath. At mount a composite family's physical
    // value (Margin, Padding, BorderThickness) replaces everything below it, while an inline edge
    // overlays whatever base is already on the control (issue #965). So the physical field covers
    // the whole family underneath, and an inline edge covers only the same edge.
    private static List<ModifierSlot> CoveringFields(ModifierSlot slot)
    {
        if (slot.CompositeFamily is not { } family || IsFamilyBase(slot)) return [slot];
        var bases = ModifierSchema.Slots.Where(s => s.CompositeFamily == family && IsFamilyBase(s)).ToList();
        if (bases.Count != 1)
            throw new InvalidOperationException($"Composite family {family} needs exactly one physical field, found {bases.Count}.");
        return [slot, bases[0]];
    }

    private static bool IsFamilyBase(ModifierSlot slot) => !slot.Name.Contains("Inline");

    private static string FieldOf(string bag, ModifierSlot slot, bool nullableBag) => slot.Bucket switch
    {
        ModifierBucket.Root => $"{bag}{(nullableBag ? "?" : "")}.{slot.Name}",
        ModifierBucket.Layout => $"{bag}{(nullableBag ? "?" : "")}.Layout?.{slot.Name}",
        ModifierBucket.Visual => $"{bag}{(nullableBag ? "?" : "")}.Visual?.{slot.Name}",
        _ => $"{bag}{(nullableBag ? "?" : "")}.Accessibility?.{slot.Name}",
    };

    private static void EmitLayering(StringBuilder sb, List<ModifierSlot> root, List<ModifierSlot> layout, List<ModifierSlot> visual,
        List<ModifierSlot> accessibility)
    {
        string NoneDeclared(ModifierSlot slot, string bag, bool nullableBag) =>
            string.Join(" && ", CoveringFields(slot).Select(s => $"{FieldOf(bag, s, nullableBag)} is null"));

        sb.Append("\npublic partial record ElementModifiers\n{\n");
        sb.Append("    /// <summary>\n");
        sb.Append("    /// This bag without the property fields <paramref name=\"declared\"/> sets (spec 067 §6.3). An inline edge of a\n");
        sb.Append("    /// composite family also goes when <paramref name=\"declared\"/> sets the family's physical value. Handlers,\n");
        sb.Append("    /// callbacks, reference edges and the rich tooltip and flyout content stay: every layer of a shared target\n");
        sb.Append("    /// applies its own.\n");
        sb.Append("    /// </summary>\n");
        sb.Append("    internal ElementModifiers WithoutPropertiesOf(ElementModifiers declared)\n");
        EmitFiltered(sb, root, layout, visual, accessibility, (slot, _) => NoneDeclared(slot, "declared", nullableBag: false));

        // One term per field: this bag sets it and `other` sets none of the fields that cover it. A
        // restorable composition field is left out: the remaining-owner walk already restores the
        // declaration underneath without reconciling the element that holds it.
        var layered = root.Concat(layout).Concat(visual).Concat(accessibility).Where(s => IsLayeredProperty(s) && !s.RestorableOwner).ToList();
        sb.Append("    /// <summary>Whether this bag sets a property field <paramref name=\"other\"/> does not cover, leaving out the\n");
        sb.Append("    /// restorable composition fields the remaining-owner walk restores.</summary>\n");
        sb.Append("    internal bool DeclaresPropertiesNotIn(ElementModifiers? other) =>\n        ");
        sb.Append(string.Join("\n        || ", layered.Select(s =>
            $"({FieldOf("this", s, nullableBag: false)} is not null && {NoneDeclared(s, "other", nullableBag: true)})")));
        sb.Append(";\n\n");

        // Composite families: a family a wrapper partly drops is rebuilt by the layers underneath.
        var families = ModifierSchema.Slots.Where(s => s.CompositeFamily is not null && IsLayeredProperty(s))
            .GroupBy(s => s.CompositeFamily!).ToList();

        sb.Append("    /// <summary>The composite families this bag sets any field of (spec 067 §6.3).</summary>\n");
        sb.Append("    internal ModifierFamilies DeclaredFamilies() =>\n        ");
        sb.Append(string.Join("\n        | ", families.Select(g =>
            "(" + string.Join(" || ", g.Select(s => $"{FieldOf("this", s, nullableBag: false)} is not null"))
            + $" ? ModifierFamilies.{g.Key} : ModifierFamilies.None)")));
        sb.Append(";\n\n");
        sb.Append("    /// <summary>The composite families whose physical field (Margin, Padding, BorderThickness) this bag sets.</summary>\n");
        sb.Append("    internal ModifierFamilies PhysicalFamilies() =>\n        ");
        sb.Append(string.Join("\n        | ", families.Select(g =>
            $"({FieldOf("this", g.Single(IsFamilyBase), nullableBag: false)} is not null ? ModifierFamilies.{g.Key} : ModifierFamilies.None)")));
        sb.Append(";\n\n");
        sb.Append("    /// <summary>The composite families with a field this bag sets that <paramref name=\"other\"/> does not cover.</summary>\n");
        sb.Append("    internal ModifierFamilies FamiliesNotCoveredBy(ElementModifiers? other) =>\n        ");
        sb.Append(string.Join("\n        | ", families.Select(g =>
            "(" + string.Join(" || ", g.Select(s => $"({FieldOf("this", s, nullableBag: false)} is not null && {NoneDeclared(s, "other", nullableBag: true)})"))
            + $" ? ModifierFamilies.{g.Key} : ModifierFamilies.None)")));
        sb.Append(";\n\n");
        sb.Append("    /// <summary>This bag without any field of <paramref name=\"families\"/>.</summary>\n");
        sb.Append("    internal ElementModifiers WithoutFamilies(ModifierFamilies families)\n    {\n");
        sb.Append("        if ((families & DeclaredFamilies()) == ModifierFamilies.None) return this;\n");
        foreach (var (name, slots) in new[] { ("Layout", layout), ("Visual", visual), ("Accessibility", accessibility) })
        {
            var members = slots.Where(s => s.CompositeFamily is not null && IsLayeredProperty(s)).ToList();
            if (members.Count == 0) continue;
            sb.Append("        var ").Append(name.ToLowerInvariant()).Append(" = ").Append(name).Append(" is null ? null : ").Append(name).Append(" with\n        {\n");
            foreach (var slot in members)
                sb.Append("            ").Append(slot.Name).Append(" = (families & ModifierFamilies.").Append(slot.CompositeFamily)
                    .Append(") != 0 ? null : ").Append(name).Append('.').Append(slot.Name).Append(",\n");
            sb.Append("        };\n");
        }
        if (root.Any(s => s.CompositeFamily is not null && IsLayeredProperty(s)))
            throw new InvalidOperationException("A root composite-family field: WithoutFamilies only rewrites the buckets.");
        sb.Append("        return this with { ");
        sb.Append(string.Join(", ", new[] { ("Layout", layout), ("Visual", visual), ("Accessibility", accessibility) }
            .Where(b => b.Item2.Any(s => s.CompositeFamily is not null && IsLayeredProperty(s)))
            .Select(b => $"{b.Item1} = {b.Item1.ToLowerInvariant()}")));
        sb.Append(" };\n    }\n}\n\n");

        sb.Append("/// <summary>The composite modifier families, each writing one native property (spec 067 §6.3).</summary>\n");
        sb.Append("[global::System.Flags]\ninternal enum ModifierFamilies\n{\n    None = 0,\n");
        for (int i = 0; i < families.Count; i++)
            sb.Append("    ").Append(families[i].Key).Append(" = ").Append(1 << i).Append(",\n");
        sb.Append("}\n");
    }
    // A copy of this bag keeping only the layered property fields `keep` holds for (an expression over the
    // field's current value), with everything else untouched. Returns `this` when it would keep every field it
    // has, and rebuilds only the buckets that lose a field, so the common no-overlap case allocates nothing.
    private static void EmitFiltered(StringBuilder sb, List<ModifierSlot> root, List<ModifierSlot> layout, List<ModifierSlot> visual,
        List<ModifierSlot> accessibility, Func<ModifierSlot, string, string> keep)
    {
        var buckets = new[] { ("Layout", layout), ("Visual", visual), ("Accessibility", accessibility) };
        var rootProperties = root.Where(IsLayeredProperty).ToList();
        string Drops(ModifierSlot slot, string current) => $"({current} is not null && !({keep(slot, current)}))";
        sb.Append("    {\n");
        foreach (var (name, slots) in buckets)
        {
            var properties = slots.Where(IsLayeredProperty).ToList();
            var local = name.ToLowerInvariant();
            if (properties.Count == 0)
            {
                sb.Append("        var ").Append(local).Append(" = ").Append(name).Append(";\n");
                continue;
            }
            sb.Append("        var ").Append(local).Append(" = ").Append(name).Append(" is null || !(")
                .Append(string.Join("\n            || ", properties.Select(s => Drops(s, $"{name}.{s.Name}"))))
                .Append(")\n            ? ").Append(name).Append("\n            : ").Append(name).Append(" with\n            {\n");
            foreach (var slot in properties)
                sb.Append("                ").Append(slot.Name).Append(" = ").Append(keep(slot, $"{name}.{slot.Name}"))
                    .Append(" ? ").Append(name).Append('.').Append(slot.Name).Append(" : null,\n");
            sb.Append("            };\n");
        }
        sb.Append("        if (ReferenceEquals(layout, Layout) && ReferenceEquals(visual, Visual) && ReferenceEquals(accessibility, Accessibility)");
        if (rootProperties.Count > 0)
            sb.Append("\n            && !(").Append(string.Join("\n                || ", rootProperties.Select(s => Drops(s, s.Name)))).Append(')');
        sb.Append(")\n            return this;\n");
        sb.Append("        return this with\n        {\n");
        sb.Append("            Layout = layout,\n            Visual = visual,\n            Accessibility = accessibility,\n");
        foreach (var slot in rootProperties)
            sb.Append("            ").Append(slot.Name).Append(" = ").Append(keep(slot, slot.Name)).Append(" ? ").Append(slot.Name).Append(" : null,\n");
        sb.Append("        };\n    }\n\n");
    }

    // Physical storage only. These slots stay in their declared bucket for every
    // public API, skip, apply and layering decision. Group fields that are rarely
    // populated on simple leaves, but keep common writes (size, padding, opacity,
    // brushes) inline. Partial property declarations pin the public signatures.
    private static string? ColdGroup(ModifierSlot slot) => slot switch
    {
        { Bucket: ModifierBucket.Root, Family: ModifierFamily.Behavior, CallbackSlot: true } =>
            slot.Name.StartsWith("OnPointer", StringComparison.Ordinal) ? "PointerHandlers" :
            slot.Name.Contains("Key", StringComparison.Ordinal) ? "KeyHandlers" : "Handlers",
        { Bucket: ModifierBucket.Root, Family: ModifierFamily.Behavior } => "Interactions",
        { Bucket: ModifierBucket.Root, Shape: ApplyShape.ReferenceEdge } => "Interactions",
        { Bucket: ModifierBucket.Root, Family: ModifierFamily.ToolTip or ModifierFamily.Flyout } => "Overlays",
        { Bucket: ModifierBucket.Root, Family: ModifierFamily.Lifecycle } => "Lifecycle",
        { Bucket: ModifierBucket.Root, Name: "HeadingLevel" or "IsDragRegion" or "ElementSoundMode"
            or "XYFocusKeyboardNavigation" } => "ControlOptions",
        { Bucket: ModifierBucket.Layout, Shape: ApplyShape.Composite } when !IsFamilyBase(slot) => "Insets",
        { Bucket: ModifierBucket.Visual, Family: ModifierFamily.Composition, Name: not "Opacity" } => "Transforms",
        { Bucket: ModifierBucket.Visual, Family: ModifierFamily.Border } => "Borders",
        _ => null,
    };

    private static string StorageField(string name) => "_" + char.ToLowerInvariant(name[0]) + name[1..];

    // A shared mask preserves every payload, including zero, NaN and undefined enum values.
    internal static void EmitInlineValues(StringBuilder sb, List<ModifierSlot> slots)
    {
        var inline = slots.Where(s => s.Bucket == ModifierBucket.Layout && ColdGroup(s) is null && s.ClrType != "bool").ToList();
        if (inline.Count == 0) return;
        if (inline.Count > 16) throw new InvalidOperationException("Widen the LayoutModifiers presence mask.");

        sb.Append("    [global::System.Flags]\n    private enum Present : ushort\n    {\n");
        for (int i = 0; i < inline.Count; i++)
            sb.Append($"        {inline[i].Name} = 1 << {i},\n");
        sb.Append("    }\n    private readonly Present _present;\n");
        foreach (var slot in inline)
        {
            var field = StorageField(slot.Name);
            var type = Global(slot.ClrType);
            sb.Append($"    private readonly {type} {field};\n");
            sb.Append($"    public partial {type}? {slot.Name}\n    {{\n");
            sb.Append($"        get => (_present & Present.{slot.Name}) != 0 ? {field} : null;\n");
            sb.Append($"        init\n        {{\n            {field} = value.GetValueOrDefault();\n");
            sb.Append($"            _present = value.HasValue ? _present | Present.{slot.Name} : _present & ~Present.{slot.Name};\n        }}\n    }}\n");
        }
    }

    private static void EmitColdStorage(StringBuilder sb, List<ModifierSlot> slots)
    {
        foreach (var group in slots.Where(s => ColdGroup(s) is not null).GroupBy(s => ColdGroup(s)!))
        {
            var name = group.Key;
            var field = StorageField(name);
            // Using a shared empty record rather than null means clearing the
            // last field restores ordinary record equality and hashing even
            // when a clone now holds a distinct, all-null storage record.
            sb.Append($"    private {name} {field} = {name}.Empty;\n");
            sb.Append($"    private sealed record {name}\n    {{\n");
            sb.Append($"        internal static readonly {name} Empty = new();\n");
            foreach (var slot in group)
                sb.Append($"        internal {Global(slot.ClrType)}? {slot.Name} {{ get; init; }}\n");
            sb.Append($"\n        internal {name} Merge({name} other) =>\n");
            sb.Append("            ReferenceEquals(other, Empty) || ReferenceEquals(this, other) ? this :\n");
            sb.Append("            ReferenceEquals(this, Empty) ? other : this with\n            {\n");
            foreach (var slot in group) sb.Append("                ").Append(MergeLine(slot)).Append('\n');
            sb.Append("            };\n    }\n\n");
            foreach (var slot in group)
            {
                var access = slot.Name == "OnUpdateAction" ? "internal" : "public";
                sb.Append($"    {access} partial {Global(slot.ClrType)}? {slot.Name}\n    {{\n");
                sb.Append($"        get => {field}.{slot.Name};\n");
                // Layering writes back null for every unset slot; don't turn
                // one masked property into a copy per absent sibling.
                sb.Append($"        init {{ if (value is not null || {field}.{slot.Name} is not null) {field} = {field} with {{ {slot.Name} = value }}; }}\n    }}\n");
            }
            sb.Append('\n');
        }
    }

    private static void EmitMergeFields(StringBuilder sb, List<ModifierSlot> slots, string indent)
    {
        foreach (var slot in slots.Where(s => ColdGroup(s) is null))
            sb.Append(indent).Append(MergeLine(slot)).Append('\n');
        foreach (var field in slots.Select(ColdGroup).OfType<string>().Distinct().Select(StorageField))
            sb.Append($"{indent}{field} = {field}.Merge(other.{field}),\n");
    }

    private static void EmitBucketMerge(StringBuilder sb, string record, List<ModifierSlot> slots)
    {
        sb.Append("\npublic partial record ").Append(record).Append("\n{\n");
        EmitColdStorage(sb, slots);
        EmitInlineValues(sb, slots);
        sb.Append("    public partial ").Append(record).Append(" Merge(").Append(record).Append(" other) => this with\n    {\n");
        EmitMergeFields(sb, slots, "        ");
        sb.Append("    };\n}\n");
    }

    private static string MergeLine(ModifierSlot slot) => $"{slot.Name} = other.{slot.Name} ?? {slot.Name},";

    private static List<ModifierSlot> Bucket(ModifierBucket bucket) =>
        ModifierSchema.Slots.Where(s => s.Bucket == bucket).ToList();

    private static void Require(List<ModifierSlot> slots, Func<ModifierSlot, bool> ok, string rule)
    {
        foreach (var slot in slots)
            if (!ok(slot))
                throw new InvalidOperationException($"{slot.Name} ({slot.Bucket}, {slot.Skip}): {rule}. Change the emitter in the same PR as the behaviour.");
    }

    // `m with { X = (T?)v }` through the root shims; accessibility fields go through their bucket.
    private static string WithExpression(ModifierSlot slot)
    {
        var cast = "(" + Global(slot.ClrType) + "?)v";
        return slot.Bucket == ModifierBucket.Accessibility
            ? "m with { Accessibility = (m.Accessibility ?? new global::Microsoft.UI.Reactor.Core.AccessibilityModifiers()) with { "
                + slot.Name + " = " + cast + " } }"
            : "m with { " + slot.Name + " = " + cast + " }";
    }

    private static string Global(string clrType) =>
        clrType is "bool" or "int" or "double" or "float" or "string" or "object" ? clrType : "global::" + clrType;

    private static string Simple(string fullName) => fullName[(fullName.LastIndexOf('.') + 1)..];
}
