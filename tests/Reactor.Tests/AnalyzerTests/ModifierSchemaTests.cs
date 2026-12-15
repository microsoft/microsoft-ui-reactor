using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.UI.Reactor.Analyzers.Modifiers;
using Microsoft.UI.Reactor.Core;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.AnalyzerTests;

/// <summary>
/// Spec 067 §10.1, layer 1: the invariants <c>ModifierSchema</c> keeps about itself, each checked
/// against an independent source (reflection over the records and WinUI, or a Roslyn read of the
/// reconciler) rather than against another copy of the schema. For the helpers listed in
/// <c>ModifierEmitter.GeneratedHelpers</c> (spec 067 layer 3) the Roslyn read sees generated code, so
/// the independent receiver and unset oracle there is the frozen §10.2 <c>ModifierMatrix_*</c> selftest.
/// </summary>
/// <remarks>
/// Completeness, skip equality and merge are checked by <see cref="ModifierFieldContractTests"/>,
/// which reads its field table from the schema. The analyzer side is pinned by
/// <see cref="ModifierTableParitySnapshotTests"/>.
/// </remarks>
[global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Test-only: resolves the receiver and DP-owner type names the schema declares with Assembly.GetType. JIT-only host, never trimmed.")]
[global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Test-only: reflects static members of the receiver and DP-owner types the schema names. JIT-only host, never trimmed.")]
[global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Test-only: reflects static members of the receiver and DP-owner types the schema names. JIT-only host, never trimmed.")]
public class ModifierSchemaTests
{
    [Fact]
    public void Slot_Names_Are_Unique_Across_Buckets()
    {
        var duplicates = ModifierSchema.Slots.GroupBy(s => s.Name).Where(g => g.Count() > 1).Select(g => g.Key);
        Assert.Empty(duplicates);
        Assert.All(ModifierSchema.Slots, slot => Assert.Same(slot, ModifierSchema.Find(slot.Name)));
    }

    [Fact]
    public void Declarations_Are_Internally_Consistent()
    {
        foreach (var slot in ModifierSchema.Slots)
        {
            Assert.True((slot.Skip == SkipEquality.NotCompared) == !string.IsNullOrWhiteSpace(slot.SkipReason),
                $"{slot.Name}: a SkipReason is required exactly when Skip is NotCompared.");
            Assert.True(slot.GateOnlyInReconcilerReason is null || slot.GateOnlyInReconcilerReason.Trim().Length > 0,
                $"{slot.Name}: an empty GateOnlyInReconciler reason.");
            Assert.False(slot.GateOnlyInReconcilerReason is not null && slot.AnalyzerControlGate is not null,
                $"{slot.Name}: declares an analyzer control gate AND a GateOnlyInReconciler reason. The gate wins, so the reason is dead.");
            Assert.True(slot.TakesVisualAtMount == (slot.IdentityValue is not null)
                    && slot.TakesVisualAtMount == !string.IsNullOrWhiteSpace(slot.VisualOwningReason),
                $"{slot.Name}: an IdentityValue and a VisualOwningReason are declared exactly when TakesVisualAtMount is.");
            if (slot.TakesVisualAtMount)
                Assert.True(slot.RestorableOwner, $"{slot.Name}: TakesVisualAtMount needs RestorableOwner.");

            // Each shape carries the data a generator needs for it.
            switch (slot.Shape)
            {
                case ApplyShape.Converted:
                    Assert.True(slot.Converter is not null, $"{slot.Name}: a Converted slot needs a Converter.");
                    break;
                case ApplyShape.Attached:
                    Assert.True(slot.AttachedOwner is not null, $"{slot.Name}: an Attached slot needs an AttachedOwner.");
                    break;
                case ApplyShape.Composite:
                    Assert.True(slot.CompositeFamily is not null && slot.HandCodedMethod is not null, $"{slot.Name}: a Composite slot needs its family and method.");
                    break;
                case ApplyShape.HandCoded:
                    Assert.True(slot.HandCodedMethod is not null, $"{slot.Name}: a HandCoded slot needs its method.");
                    break;
                case ApplyShape.ReferenceEdge:
                    Assert.Equal("ApplyModifierReferenceEdges", slot.HandCodedMethod);
                    break;
                case ApplyShape.Behavior:
                    Assert.True(slot.Receivers.Count == 0, $"{slot.Name}: a Behavior slot writes no property, so it has no receivers.");
                    break;
            }
            if (slot.Shape is ApplyShape.Simple or ApplyShape.Converted or ApplyShape.Attached or ApplyShape.Composite)
                Assert.True(slot.ReceiversWith(ReceiverRole.Apply).Any(), $"{slot.Name}: a {slot.Shape} slot needs at least one Apply receiver.");
            if (slot.Converter is not null) Assert.Equal(ApplyShape.Converted, slot.Shape);
        }

        // Slots of one composite family write the same DP on the same receivers.
        foreach (var family in ModifierSchema.Slots.Where(s => s.CompositeFamily is not null).GroupBy(s => s.CompositeFamily))
        {
            var lists = family.Select(s => string.Join(",", s.Receivers.Select(r => r.Type + "." + r.Property))).Distinct().ToList();
            Assert.True(lists.Count == 1, $"Composite family {family.Key} has differing receivers: {string.Join(" / ", lists)}");
        }
    }

    [Fact]
    public void Behavior_Slots_Write_No_Property_The_Reconciler_Gates()
    {
        // A field the reconciler writes behind a type gate is a property write; tagging it Behavior
        // would exempt it from the order and fluent checks below.
        var gates = ModifierTableIntegrityTests.ReadApplyModifierControlGates();
        var mislabelled = ModifierSchema.Slots.Where(s => s.Shape == ApplyShape.Behavior && gates.ContainsKey(s.Name)).Select(s => s.Name);
        Assert.Empty(mislabelled);

        // In the frozen order, the only non-marker entries after the handler wiring are lifecycle/ref slots.
        var order = ModifierApplyOrderTests.FrozenOrder;
        var afterHandlers = order.Skip(Array.IndexOf(order, "→ModifierEvents.ApplyEventHandlers")).Where(o => !o.StartsWith('→'));
        Assert.All(afterHandlers, name => Assert.Equal(ApplyShape.Behavior, ModifierSchema.Find(name)!.Shape));
    }

    [Fact]
    public void Write_Equality_Matches_The_Apply_Arm_Guards()
    {
        // Reference-written slots guard with ReferenceEquals (spec 067 §6.6); value-written slots
        // with `!=`, or with the skip gate's BrushesEqual / FontFamiliesEqual for brushes and font
        // families. Read the guards out of the apply family, the accessibility arms
        // and ForegroundModifier.Apply (#1687), following locals seeded from `m.X`.
        var root = Microsoft.UI.Reactor.Cli.Pack.RepoRootFinder.FindRepoRoot()!;
        var foreground = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree
            .ParseText(global::System.IO.File.ReadAllText(global::System.IO.Path.Join(root, "src", "Reactor", "Core", "ForegroundModifier.cs")),
                cancellationToken: TestContext.Current.CancellationToken)
            .GetRoot(TestContext.Current.CancellationToken)
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == "Apply");
        var methods = ReconcilerSource.ApplyModifiersFamily()
            .Concat(ReconcilerSource.ApplyAccessibilityFamily())
            .Concat(foreground);

        // `m` is the ElementModifiers bag, `a` the accessibility bag (ApplyAccessibilityModifiers).
        static string? Field(ExpressionSyntax e) =>
            e is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "m" or "a" } } access ? access.Name.Identifier.Text : null;
        static string? OldField(ExpressionSyntax e) => e switch
        {
            ConditionalAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "oldM" or "oldA" }, WhenNotNull: MemberBindingExpressionSyntax binding }
                => binding.Name.Identifier.Text,
            MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "oldM" or "oldA" } } access => access.Name.Identifier.Text,
            _ => null,
        };

        var byReference = new HashSet<string>(StringComparer.Ordinal);
        var byValue = new HashSet<string>(StringComparer.Ordinal);
        foreach (var method in methods)
        {
            var initializers = method.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Where(v => v.Initializer is not null)
                .GroupBy(v => v.Identifier.Text, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Initializer!.Value, StringComparer.Ordinal);
            string? Seeded(ExpressionSyntax e) =>
                Field(e) ?? (e is IdentifierNameSyntax id && initializers.TryGetValue(id.Identifier.Text, out var init) ? Field(init) : null);

            // A comparison counts only as the guard of the write it protects: it sits in an `if`
            // condition (or in a local that condition reads, like `marginInlineChanged`) whose
            // then-branch writes the slot's receiver property, or returns early. A ReferenceEquals
            // elsewhere, such as BorderBrush's interaction-state branch, guards no write.
            foreach (var guard in method.DescendantNodes().OfType<IfStatementSyntax>())
            {
                var condition = guard.Condition.DescendantNodesAndSelf()
                    .Concat(guard.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                        .Select(id => initializers.GetValueOrDefault(id.Identifier.Text))
                        .OfType<ExpressionSyntax>()
                        .SelectMany(init => init.DescendantNodesAndSelf()))
                    .ToList();

                // Value guards: `m.X != oldM?.X`, or a resolved local (`resolvedMargin != oldM?.Margin`).
                foreach (var compare in condition.OfType<BinaryExpressionSyntax>().Where(b => b.IsKind(SyntaxKind.NotEqualsExpression)))
                {
                    var (old, current) = OldField(compare.Right) is { } r ? (r, compare.Left) : (OldField(compare.Left), compare.Right);
                    if (old is not null && (Field(current) == old || current is IdentifierNameSyntax) && Protects(guard.Statement, old))
                        byValue.Add(old);
                }
                foreach (var name in condition.OfType<InvocationExpressionSyntax>()
                             .Where(i => ReconcilerSource.InvokedName(i) == "ReferenceEquals")
                             .SelectMany(i => i.ArgumentList.Arguments)
                             .Select(argument => Seeded(argument.Expression))
                             .OfType<string>()
                             .Where(n => Protects(guard.Statement, n)))
                    byReference.Add(name);
                // Structural value guards: `!BrushesEqual(m.X, oldM?.X)`, `!Element.FontFamiliesEqual(…)`,
                // and ForegroundModifier.Unchanged, which value-compares unless an interaction tracker is attached.
                foreach (var name in condition.OfType<InvocationExpressionSyntax>()
                             .Where(i => ReconcilerSource.InvokedName(i) is "BrushesEqual" or "FontFamiliesEqual" or "Unchanged")
                             .SelectMany(i => i.ArgumentList.Arguments)
                             .Select(argument => Seeded(argument.Expression))
                             .OfType<string>()
                             .Where(n => Protects(guard.Statement, n)))
                    byValue.Add(name);
            }
        }

        static bool Protects(StatementSyntax then, string slot)
        {
            if (then is ReturnStatementSyntax or BlockSyntax { Statements: [ReturnStatementSyntax] }) return true;
            var properties = (ModifierSchema.Find(slot)?.ReceiversWith(ReceiverRole.Apply).Select(r => r.Property) ?? [])
                .Append(slot).ToHashSet(StringComparer.Ordinal);
            return then.DescendantNodesAndSelf().Any(node => node switch
            {
                AssignmentExpressionSyntax { Left: MemberAccessExpressionSyntax target } => properties.Contains(target.Name.Identifier.Text),
                AssignmentExpressionSyntax { Left: IdentifierNameSyntax target } => properties.Contains(target.Identifier.Text),
                InvocationExpressionSyntax call => ReconcilerSource.InvokedName(call) is { } invoked
                    && invoked.StartsWith("Set", StringComparison.Ordinal) && properties.Contains(invoked[3..]),
                // A hand-coded writer that takes the new value: `ApplyDeclaredOpacity(fe, m.Opacity.Value, …)`.
                ArgumentSyntax argument => argument.Expression.DescendantNodesAndSelf().OfType<ExpressionSyntax>().Any(e => Field(e) == slot),
                _ => false,
            });
        }
        Assert.Contains("Background", byValue);       // positive controls: direct, and through a local
        Assert.Contains("Foreground", byValue);
        Assert.Contains("BorderBrush", byValue);      // the write branch's guard, not the interaction-state branch
        Assert.Contains("FontFamily", byValue);
        Assert.Contains("Width", byValue);            // positive controls: both bags, and a resolved local
        Assert.Contains("HelpText", byValue);
        Assert.Contains("Margin", byValue);

        // Arms that always reconcile (flyouts, rich tooltip) have no change guard, and behaviour /
        // reference-edge slots are not property arms.
        var guarded = ModifierSchema.Slots.Where(s =>
            s.Shape is not (ApplyShape.Behavior or ApplyShape.ReferenceEdge) && s.Skip != SkipEquality.BlocksSkipWhenSet);
        foreach (var slot in guarded)
        {
            Assert.True((slot.Write == WriteEquality.Reference) == byReference.Contains(slot.Name),
                $"{slot.Name}: schema Write is {slot.Write}, but the apply arm {(byReference.Contains(slot.Name) ? "uses" : "does not use")} ReferenceEquals.");
            if (slot.Write == WriteEquality.Value)
                Assert.True(byValue.Contains(slot.Name),
                    $"{slot.Name}: schema Write is Value, but no apply arm compares it with its old value, so equal-value updates would write again.");
        }
    }

    [Fact]
    public void Clr_Types_Match_The_Record_Properties()
    {
        foreach (var slot in ModifierSchema.Slots)
        {
            var record = slot.Bucket switch
            {
                ModifierBucket.Layout => typeof(LayoutModifiers),
                ModifierBucket.Visual => typeof(VisualModifiers),
                ModifierBucket.Accessibility => typeof(AccessibilityModifiers),
                _ => typeof(ElementModifiers),
            };
            var property = record.GetProperty(slot.Name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.True(property is not null, $"{slot.Name}: no such property on {record.Name}.");
            var type = Nullable.GetUnderlyingType(property!.PropertyType) ?? property.PropertyType;
            Assert.Equal(CSharpName(type), slot.ClrType);
        }
    }

    private static string CSharpName(Type type)
    {
        if (type == typeof(object)) return "object";
        if (type == typeof(string)) return "string";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(int)) return "int";
        if (type == typeof(double)) return "double";
        if (type == typeof(float)) return "float";
        if (!type.IsGenericType) return type.FullName!;
        var name = type.GetGenericTypeDefinition().FullName!;
        return name[..name.IndexOf('`')] + "<" + string.Join(", ", type.GetGenericArguments().Select(CSharpName)) + ">";
    }

    // ── Order (spec 067 §5) ─────────────────────────────────────────────

    [Fact]
    public void Slot_Order_Matches_The_Frozen_Apply_Order()
    {
        // Property slots of the main bag, in schema order, against the arms ApplyModifiers reads. A
        // handoff marker stands for the slot whose hand-coded method it calls
        // (→ForegroundModifier.Apply is the Foreground arm since #1687).
        var byMethod = ModifierSchema.Slots.Where(s => s.HandCodedMethod?.Contains('.') == true)
            .ToDictionary(s => "→" + s.HandCodedMethod, s => s.Name, StringComparer.Ordinal);
        var frozenMain = ModifierApplyOrderTests.FrozenOrder
            .Select(o => byMethod.TryGetValue(o, out var slot) ? slot : o)
            .Where(o => !o.StartsWith('→') && o != "Accessibility").ToList();
        var schemaMain = ModifierSchema.Slots.Where(s => frozenMain.Contains(s.Name)).Select(s => s.Name).ToList();
        Assert.True(schemaMain.SequenceEqual(frozenMain),
            "ModifierSchema.Slots order differs from ApplyModifiers:\n  schema: " + string.Join(", ", schemaMain)
            + "\n  frozen: " + string.Join(", ", frozenMain));

        var frozenA11y = ModifierApplyOrderTests.FrozenAccessibilityOrder;
        var schemaA11y = ModifierSchema.Slots.Where(s => frozenA11y.Contains(s.Name)).Select(s => s.Name).ToList();
        Assert.True(schemaA11y.SequenceEqual(frozenA11y),
            "Accessibility slot order differs from ApplyAccessibilityModifiers:\n  schema: " + string.Join(", ", schemaA11y));

        // The accessibility arms sit where ApplyModifiers hands off to AccessibilityApplier.
        int Index(string name) => Array.FindIndex(ModifierSchema.Slots, s => s.Name == name);
        Assert.True(Index("XYFocusKeyboardNavigation") < Index(frozenA11y[0]) && Index(frozenA11y[^1]) < Index("FontFamily"));

        // Every property-writing slot is pinned by one of the two frozen lists, so none can move unnoticed.
        var unpinned = ModifierSchema.Slots
            .Where(s => s.Shape is not (ApplyShape.Behavior or ApplyShape.ReferenceEdge))
            .Where(s => !frozenMain.Contains(s.Name) && !frozenA11y.Contains(s.Name))
            .Select(s => s.Name)
            .ToList();
        Assert.True(unpinned.Count == 0, "Property slots with no position in a frozen apply order: " + string.Join(", ", unpinned));
    }

    [Fact]
    public void Every_HandCoded_Method_Owner_Is_A_Reconciler_Method()
    {
        // A dotted owner is a handoff (checked above); an undotted one names the reconciler helper
        // that owns the arm, so a helper rename has to carry the schema rows with it.
        var owners = ModifierSchema.Slots.Where(s => s.HandCodedMethod is { } m && !m.Contains('.'))
            .Select(s => (s.Name, Method: s.HandCodedMethod!)).ToList();
        Assert.NotEmpty(owners);
        var missing = owners.Where(o => ReconcilerSource.Methods(o.Method).Count == 0).ToList();
        Assert.True(missing.Count == 0,
            "Schema .Method owners that name no reconciler method: " + string.Join(", ", missing.Select(o => $"{o.Name} → {o.Method}")));
    }

    // ── Receivers ───────────────────────────────────────────────────────

    [Fact]
    public void Every_Receiver_Type_And_Dependency_Property_Exists()
    {
        var problems = new List<string>();
        var checkedCount = 0;
        foreach (var slot in ModifierSchema.Slots)
        {
            foreach (var receiver in slot.Receivers)
            {
                checkedCount++;
                if (ResolveType(receiver.Type) is null)
                    problems.Add($"{slot.Name}: receiver type {receiver.Type} does not exist");
                if (ResolveType(receiver.DpOwner) is not { } owner)
                {
                    problems.Add($"{slot.Name}: DP owner {receiver.DpOwner} does not exist");
                    continue;
                }
                if (!HasDependencyProperty(owner, receiver.Property))
                    problems.Add($"{slot.Name}: {receiver.DpOwner} has no {receiver.Property}Property");
            }
        }
        Assert.True(checkedCount > 60, $"Only {checkedCount} receivers checked.");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Apply_Receivers_Match_The_Type_Gates_ApplyModifiers_Writes_To()
    {
        // The reconciler is the runtime authority. Its gates are read with Roslyn
        // (ModifierTableIntegrityTests), independently of the schema.
        var gates = ModifierTableIntegrityTests.ReadApplyModifierControlGates();
        Assert.True(gates.Count >= 8, $"Only {gates.Count} gates read out of ApplyModifiers.");

        // The content-alignment pair is gated by a bare `if (fe is Control …)` the reader can't
        // attribute to a property (see ModifierTable.GateOnlyInReconciler's remarks).
        var unattributable = new HashSet<string>(StringComparer.Ordinal) { "HorizontalContentAlignment", "VerticalContentAlignment" };

        var problems = new List<string>();
        foreach (var slot in ModifierSchema.Slots.Where(s => s.Bucket != ModifierBucket.Accessibility))
        {
            var apply = slot.ReceiversWith(ReceiverRole.Apply).Select(r => r.SimpleType).ToHashSet(StringComparer.Ordinal);
            var gated = apply.Count > 0 && !apply.SetEquals(["FrameworkElement"]);
            if (gates.TryGetValue(slot.Name, out var actual))
            {
                if (!apply.SetEquals(actual))
                    problems.Add($"{slot.Name}: schema [{Join(apply)}], ApplyModifiers [{Join(actual)}]");
            }
            else if (gated && !unattributable.Contains(slot.Name))
            {
                problems.Add($"{slot.Name}: schema gates it on [{Join(apply)}] but ApplyModifiers has no type gate for it");
            }
        }
        foreach (var name in gates.Keys.Where(n => ModifierSchema.Find(n) is null))
            problems.Add($"{name}: ApplyModifiers gates it, but the schema has no slot");

        Assert.True(problems.Count == 0, "ModifierSchema receivers disagree with ApplyModifiers:\n  " + string.Join("\n  ", problems));
    }

    [Fact]
    public void Theme_Receivers_Match_GetDependencyPropertyName()
    {
        // Since layer 2 the rows this reads are generated from these same receivers, so this is a
        // check of the gate reader and the emitter, not an independent oracle. The independent one
        // is ModifierTableIntegrityTests.GetDependencyPropertyName_Agrees_With_ApplyModifiers_And_The_Table,
        // which compares the generated rows with the hand-written brush apply arms.
        var themeGates = ModifierTableIntegrityTests.ReadGetDependencyPropertyNameGates();
        Assert.True(themeGates.Count >= 3);
        themeGates.Remove("PaneBackground");   // SplitView's own property, not a common modifier

        var schema = ModifierSchema.Slots
            .Where(s => s.ReceiversWith(ReceiverRole.Theme).Any())
            .ToDictionary(s => s.Name, s => s.ReceiversWith(ReceiverRole.Theme).Select(r => r.SimpleType).ToHashSet(StringComparer.Ordinal));

        Assert.Equal(themeGates.Keys.Order(StringComparer.Ordinal), schema.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, actual) in themeGates)
            Assert.True(schema[name].SetEquals(actual), $"{name}: schema theme receivers [{Join(schema[name])}], GetDependencyPropertyName [{Join(actual)}]");
    }

    // ── Composition (spec 066) ──────────────────────────────────────────

    [Fact]
    public void Composition_Flags_Match_The_Frozen_Sets()
    {
        // Both predicates are generated from the schema since layer 6, so pin what they read: a
        // schema edit that moves a slot between the two sets is a behaviour change (spec 067 §6.2).
        // DeclaresRestorableModifier reads `v.X.HasValue`; DeclaresTransform reads `m.X is { } …`.
        var restorable = ReconcilerSource.Methods("DeclaresRestorableModifier").Single()
            .DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Where(a => a.Expression is IdentifierNameSyntax { Identifier.Text: "v" })
            .Select(a => a.Name.Identifier.Text)
            .ToHashSet(StringComparer.Ordinal);
        var transform = ReconcilerSource.Methods("DeclaresTransform").Single()
            .DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Where(a => a.Expression is IdentifierNameSyntax { Identifier.Text: "m" })
            .Select(a => a.Name.Identifier.Text)
            .ToHashSet(StringComparer.Ordinal);

        string[] frozenTransforms = ["CenterPoint", "Rotation", "Scale", "TransformOrigin", "Translation"];
        Assert.Equal(frozenTransforms, transform.Order(StringComparer.Ordinal));
        Assert.Equal(frozenTransforms.Append("Opacity").Order(StringComparer.Ordinal), restorable.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ClearRemovedTransformModifiers_Releases_Every_Visual_Taking_Slot()
    {
        // Hand-written because it releases TransformOrigin after CenterPoint, the reverse of schema
        // order (spec 067 §4.4), so pin its field set instead. Its remaining-owner lambdas read `m.X`.
        var released = ReconcilerSource.Methods("ClearRemovedTransformModifiers").Single()
            .DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Where(a => a.Expression is IdentifierNameSyntax { Identifier.Text: "m" })
            .Select(a => a.Name.Identifier.Text)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(
            ModifierSchema.Slots.Where(s => s.TakesVisualAtMount).Select(s => s.Name).Order(StringComparer.Ordinal),
            released.Order(StringComparer.Ordinal));
    }

    // ── Fluent API (spec 067 §4.4) ──────────────────────────────────────

    [Fact]
    public void Every_Property_Slot_Has_Its_Generic_Fluent_Modifiers()
    {
        var declared = ModifierTableIntegrityTests.DeclaredGenericModifiers.Value;
        Assert.Contains("Padding", declared);   // positive control for the reflection

        var missing = ModifierSchema.Slots
            .Where(s => s.Shape is not ApplyShape.Behavior)
            .SelectMany(s => s.FluentNames.Select(name => (s.Name, Fluent: name)))
            .Where(pair => !declared.Contains(pair.Fluent))
            .Select(pair => $"{pair.Name} → .{pair.Fluent}<T>(this T …)")
            .ToList();
        Assert.True(missing.Count == 0,
            "Slots whose fluent modifier doesn't exist as a generic extension. If the public modifier has a "
            + "different name, declare it with .Fluent(\"<Name>\", …) on the slot in ModifierSchema.cs; otherwise "
            + "add the generic extension:\n  " + string.Join("\n  ", missing));

        var nameless = ModifierSchema.Slots.Where(s => s.Shape is not ApplyShape.Behavior && s.FluentNames.Length == 0).Select(s => s.Name);
        Assert.Empty(nameless);
    }

    [Fact]
    public void Every_Declared_Fluent_Modifier_Writes_Its_Slot()
    {
        // A name match alone let `.Drag(bool)`, which sets the window-drag attached flag, pass as a
        // DragSource writer. Require some overload of each declared fluent, in any slot shape, to
        // assign the slot's property (`new ElementModifiers { X = … }`, `existing with { X = … }`).
        var root = Microsoft.UI.Reactor.Cli.Pack.RepoRootFinder.FindRepoRoot()!;
        var all = global::System.IO.Directory.GetFiles(global::System.IO.Path.Join(root, "src", "Reactor", "Elements"), "*.cs")
            .SelectMany(file => CSharpSyntaxTree.ParseText(global::System.IO.File.ReadAllText(file), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Where(m => m.Modifiers.Any(SyntaxKind.StaticKeyword) && !IsTypedExtension(m))
            .ToLookup(m => m.Identifier.Text, StringComparer.Ordinal);
        // Roots are the generic `X<T>(this T el, …)` modifiers. A typed overload such as
        // FontSize(this TextBlockElement, …) assigns the element's own same-named property, not the
        // common slot, so it may neither certify a root nor be followed from one.
        var methods = all.SelectMany(g => g)
            .Where(m => m.ParameterList.Parameters.FirstOrDefault()?.Modifiers.Any(SyntaxKind.ThisKeyword) == true)
            .ToLookup(m => m.Identifier.Text, StringComparer.Ordinal);

        static bool IsTypedExtension(MethodDeclarationSyntax m) =>
            m.ParameterList.Parameters.FirstOrDefault() is { } first
            && first.Modifiers.Any(SyntaxKind.ThisKeyword)
            && !(m.TypeParameterList?.Parameters.Any(tp => tp.Identifier.Text == first.Type?.ToString()) ?? false);

        // Direct assignment, or through a forwarder (`.Margin(double)` → `.Margin(Thickness)`,
        // `.Backdrop` → its helper), followed by name a few calls deep.
        bool Writes(MethodDeclarationSyntax method, string slot, int depth = 3) =>
            method.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.Left is IdentifierNameSyntax { Identifier.Text: var name } && name == slot)
            || (depth > 0 && method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Select(ReconcilerSource.InvokedName).OfType<string>().Distinct()
                .Any(called => all[called].Any(callee => callee != method && Writes(callee, slot, depth - 1))));

        Assert.Contains(methods["Width"], m => Writes(m, "Width"));        // positive controls: direct,
        var marginForwarder = methods["Margin"].Single(m => m.ParameterList.Parameters is [_, { Identifier.Text: "uniform" }]);
        Assert.Empty(marginForwarder.DescendantNodes().OfType<AssignmentExpressionSyntax>());
        Assert.True(Writes(marginForwarder, "Margin"));                     // and through a forwarder
        Assert.DoesNotContain(methods["Drag"], m => Writes(m, "DragSource"));
        Assert.DoesNotContain(methods["FontSize"], m => m.TypeParameterList is null);   // the typed overload is excluded

        var wrong = ModifierSchema.Slots
            .SelectMany(s => s.FluentNames.Select(name => (s.Name, Fluent: name)))
            .Where(pair => !methods[pair.Fluent].Any(m => Writes(m, pair.Name)))
            .Select(pair => $"{pair.Name} → .{pair.Fluent}({(methods[pair.Fluent].Any() ? "never assigns it" : "no extension found")})")
            .ToList();
        Assert.True(wrong.Count == 0,
            "Declared fluent modifiers that don't write their slot. Fix the slot's .Fluent(…) names in ModifierSchema.cs:\n  "
            + string.Join("\n  ", wrong));
    }

    [Fact]
    public void Reference_Edge_Order_Matches_ApplyModifierReferenceEdges()
    {
        // First mention of each reference-edge field in the wiring method, in source order.
        var edges = ModifierSchema.Slots.Where(s => s.Shape == ApplyShape.ReferenceEdge).Select(s => s.Name).ToList();
        var body = ReconcilerSource.Methods("ApplyModifierReferenceEdges").Single();
        var wired = body.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Select(id => id.Identifier.Text)
            .Where(edges.Contains)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        Assert.Equal(9, wired.Count);
        Assert.Equal(wired, edges);
    }

    /// <summary>
    /// Spec 067 §6.3, issue #1784: on a shared target a layer skips the property fields a layer
    /// above declares. These non-behaviour slots still apply per layer: element content mounted
    /// per layer and the reference edges wired once their target resolves.
    /// </summary>
    internal static readonly string[] PerLayerSlots =
    [
        "RichToolTip", "AttachedFlyout", "ContextFlyout",
        "XYFocusUpRef", "XYFocusDownRef", "XYFocusLeftRef", "XYFocusRightRef", "ToolTipPlacementTargetRef",
        "LabeledByRef", "DescribedByRefs", "FlowsToRefs", "FlowsFromRefs",
    ];

    [Fact]
    public void Shared_Target_Layering_Covers_Every_Property_Slot_But_The_Frozen_Per_Layer_Set()
    {
        var perLayer = PerLayerSlots;
        var root = Microsoft.UI.Reactor.Cli.Pack.RepoRootFinder.FindRepoRoot()!;
        var generated = global::System.IO.File.ReadAllText(
            global::System.IO.Path.Join(root, "src", "Reactor", "Core", "Element.Modifiers.Generated.cs"));
        var start = generated.IndexOf("internal ElementModifiers WithoutPropertiesOf(", StringComparison.Ordinal);
        Assert.True(start > 0, "WithoutPropertiesOf not found in Element.Modifiers.Generated.cs");
        var end = generated.IndexOf("internal bool DeclaresPropertiesNotIn(", start, StringComparison.Ordinal);
        var layered = global::System.Text.RegularExpressions.Regex
            .Matches(generated[start..end], @"^\s+(\w+) = declared\.", global::System.Text.RegularExpressions.RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
        var expected = ModifierSchema.Slots
            .Where(s => s.Shape != ApplyShape.Behavior && !perLayer.Contains(s.Name))
            .Select(s => s.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("Width", layered);        // positive controls: a bucket field and a root field
        Assert.Contains("IsEnabled", layered);
        Assert.DoesNotContain(perLayer, name => ModifierSchema.Find(name) is null);
        Assert.True(expected.SetEquals(layered),
            $"Layered by the generator but not expected: [{string.Join(", ", layered.Except(expected))}]; "
            + $"expected but not layered: [{string.Join(", ", expected.Except(layered))}].");
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static readonly Assembly[] SearchAssemblies =
    [
        typeof(Microsoft.UI.Xaml.FrameworkElement).Assembly,
        typeof(Element).Assembly,
    ];

    private static Type? ResolveType(string fullName) =>
        SearchAssemblies.Select(a => a.GetType(fullName)).FirstOrDefault(t => t is not null);

    private static bool HasDependencyProperty(Type owner, string property)
    {
        // DeclaredOnly: the owner must declare the identifier the reconciler names, not inherit it.
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var dp = typeof(Microsoft.UI.Xaml.DependencyProperty);
        return owner.GetProperty(property + "Property", Flags)?.PropertyType == dp
            || owner.GetField(property + "Property", Flags)?.FieldType == dp;
    }

    private static string Join(IEnumerable<string> values) => string.Join("|", values.Order(StringComparer.Ordinal));
}
