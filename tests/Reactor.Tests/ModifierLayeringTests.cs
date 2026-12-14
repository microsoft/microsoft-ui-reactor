using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Reactor.Analyzers.Modifiers;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Tests.AnalyzerTests;
using Xunit;
using Bucket = Microsoft.UI.Reactor.Analyzers.Modifiers.ModifierBucket;
using Field = Microsoft.UI.Reactor.Tests.ModifierFieldContractTests.Field;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Spec 067 §6.3, issue #1784: the shared-target layering helpers <c>ModifierGen</c> writes into
/// <c>Element.Modifiers.Generated.cs</c> (<c>WithoutPropertiesOf</c>, <c>DeclaresPropertiesNotIn</c>,
/// <c>DeclaredFamilies</c>, <c>PhysicalFamilies</c>, <c>FamiliesNotCoveredBy</c>, <c>WithoutFamilies</c>),
/// run on real bags for every layered slot of <c>ModifierSchema.Slots</c>. Values are written and read
/// back by reflection, so the oracle is the record shape, not another copy of the emitter.
/// </summary>
/// <remarks>
/// The layered set is every non-behaviour slot but <see cref="ModifierSchemaTests.PerLayerSlots"/>,
/// which that class pins against the generated code. Brush and FontFamily slots can't get a value
/// headless (<see cref="ModifierFieldContractSelfTestFields.Names"/>), so for them
/// <see cref="The_Xaml_Typed_Slots_Generated_Arms_Name_Their_Own_Field"/> reads the generated source instead.
/// </remarks>
[global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Test-only: constructs empty modifier bucket records by type. JIT-only host, never trimmed.")]
public class ModifierLayeringTests
{
    /// <summary>Slots whose value is a XAML object, which a headless test can't construct.</summary>
    private static readonly string[] NonHeadlessSlots = ModifierFieldContractSelfTestFields.Names;

    /// <summary>The physical field of each composite family. Its inline edges are the family's other slots.</summary>
    private static readonly Dictionary<string, string> PhysicalField = new(StringComparer.Ordinal)
    {
        ["Margin"] = "Margin",
        ["Padding"] = "Padding",
        ["Border"] = "BorderThickness",
    };

    private static readonly ModifierSlot[] Layered = ModifierSchema.Slots
        .Where(s => s.Shape != ApplyShape.Behavior && !ModifierSchemaTests.PerLayerSlots.Contains(s.Name))
        .ToArray();

    private static readonly ModifierSlot[] Testable = Layered.Where(s => !NonHeadlessSlots.Contains(s.Name)).ToArray();

    /// <summary>Slots every layer applies itself (behaviours, per-layer content, reference edges) that a
    /// headless test can give a value.</summary>
    private static readonly ModifierSlot[] PerLayer = ModifierSchema.Slots
        .Where(s => !Layered.Contains(s) && !NonHeadlessSlots.Contains(s.Name))
        .ToArray();

    public static TheoryData<string> LayeredSlots() => Names(_ => true);

    public static TheoryData<string> PerLayerSlotNames()
    {
        var data = new TheoryData<string>();
        foreach (var slot in PerLayer) data.Add(slot.Name);
        return data;
    }

    public static TheoryData<string> PlainSlots() => Names(s => s.CompositeFamily is null);

    public static TheoryData<string> CompositeSlots() => Names(s => s.CompositeFamily is not null);

    public static TheoryData<string> PhysicalSlots() => Names(s => s.CompositeFamily is not null && !IsInlineEdge(s));

    private static TheoryData<string> Names(Func<ModifierSlot, bool> predicate)
    {
        var data = new TheoryData<string>();
        foreach (var slot in Testable.Where(predicate)) data.Add(slot.Name);
        return data;
    }

    // ════════════════════════════════════════════════════════════════
    //  The test inputs themselves
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void Only_The_Frozen_Xaml_Typed_Slots_Are_Left_Out()
    {
        var xamlTyped = Layered
            .Where(s =>
            {
                // A XAML class (Brush, FontFamily) needs the WinUI runtime. XAML structs and enums don't.
                var type = ModifierFieldContractTests.Property(F(s)).PropertyType;
                type = Nullable.GetUnderlyingType(type) ?? type;
                return !type.IsValueType && type.Namespace?.StartsWith("Microsoft.UI.Xaml", StringComparison.Ordinal) == true;
            })
            .Select(s => s.Name)
            .Order(StringComparer.Ordinal);
        // Every Brush / FontFamily slot is layered today. A new one that isn't fails here too, as it would go untested.
        Assert.Equal(NonHeadlessSlots.Order(StringComparer.Ordinal), xamlTyped);
        Assert.All(Testable.Concat(PerLayer), s => Assert.NotNull(ModifierFieldContractTests.Samples(ModifierFieldContractTests.Property(F(s)).PropertyType).V2));
        Assert.NotEmpty(PerLayer);
    }

    [Fact]
    public void The_Xaml_Typed_Slots_Generated_Arms_Name_Their_Own_Field()
    {
        // The headless tests can't set these slots, so check the generated source names the slot's own field
        // in each of its layering arms: the WithoutPropertiesOf detection clause and drop assignment, and the
        // DeclaresPropertiesNotIn clause. The rules are checked on every arm, so a positive control is built in.
        var root = Microsoft.UI.Reactor.Cli.Pack.RepoRootFinder.FindRepoRoot()!;
        var source = global::System.IO.File.ReadAllText(
            global::System.IO.Path.Join(root, "src", "Reactor", "Core", "Element.Modifiers.Generated.cs"));
        var start = source.IndexOf("internal ElementModifiers WithoutPropertiesOf(", StringComparison.Ordinal);
        var end = source.IndexOf("internal ModifierFamilies DeclaredFamilies(", StringComparison.Ordinal);
        Assert.True(start > 0 && end > start, "Layering helpers not found in Element.Modifiers.Generated.cs.");
        var layering = source[start..end];

        (string Rule, string Pattern)[] rules =
        [
            ("detection", @"\((?:\w+\.)?(?<a>\w+) is not null && !\(declared\.(?:\w+\?\.)?(?<b>\w+) is null"),
            ("drop", @"^\s+(?<a>\w+) = declared\.(?:\w+\?\.)?(?<b>\w+) is null.*\? (?:\w+\.)?(?<c>\w+) : null,"),
            ("not-in", @"\(this\.(?:\w+\?\.)?(?<a>\w+) is not null && other\?\.(?:\w+\?\.)?(?<b>\w+) is null"),
        ];
        foreach (var (rule, pattern) in rules)
        {
            var matches = global::System.Text.RegularExpressions.Regex.Matches(
                layering, pattern, global::System.Text.RegularExpressions.RegexOptions.Multiline);
            var wrong = matches
                .Where(m => m.Groups["b"].Value != m.Groups["a"].Value
                    || (m.Groups["c"].Success && m.Groups["c"].Value != m.Groups["a"].Value))
                .Select(m => m.Value.Trim());
            Assert.Empty(wrong);
            var named = matches.Select(m => m.Groups["a"].Value).ToHashSet(StringComparer.Ordinal);
            Assert.All(NonHeadlessSlots, n => Assert.True(named.Contains(n), $"No {rule} arm for {n}."));
            Assert.All(Testable.Where(s => !s.RestorableOwner || rule != "not-in"),
                s => Assert.True(named.Contains(s.Name), $"No {rule} arm for {s.Name}."));
        }
    }

    [Fact]
    public void Every_Composite_Family_Has_A_Physical_Field_And_A_ModifierFamilies_Flag()
    {
        var families = ModifierSchema.Slots.Select(s => s.CompositeFamily).OfType<string>().Distinct().Order(StringComparer.Ordinal);
        Assert.Equal(PhysicalField.Keys.Order(StringComparer.Ordinal), families);
        foreach (var (family, physical) in PhysicalField)
        {
            Assert.Equal(family, ModifierSchema.Find(physical)?.CompositeFamily);
            Assert.True(Enum.TryParse<ModifierFamilies>(family, out _), $"No ModifierFamilies.{family}.");
        }
        // Positive control: the inline edges exist, so the covering checks below aren't vacuous.
        Assert.Contains(Testable, s => IsInlineEdge(s));
    }

    // ════════════════════════════════════════════════════════════════
    //  WithoutPropertiesOf
    // ════════════════════════════════════════════════════════════════

    [Theory]
    [MemberData(nameof(LayeredSlots))]
    public void WithoutPropertiesOf_Drops_A_Slot_Only_When_The_Declared_Layer_Covers_It(string name)
    {
        var slot = ModifierSchema.Find(name)!;
        var mine = Build([slot], second: true);

        foreach (var coverer in Coverers(slot))
        {
            var result = mine.WithoutPropertiesOf(Build([coverer], second: false));
            Assert.True(Read(slot, result) is null, $"{name}: kept although the declared layer sets {coverer.Name}.");
        }

        // Nothing overlaps: the same instance comes back, whatever else the declared layer sets.
        Assert.Same(mine, mine.WithoutPropertiesOf(new ElementModifiers()));
        Assert.Same(mine, mine.WithoutPropertiesOf(Build(Testable.Except(Coverers(slot)), second: false)));
    }

    [Theory]
    [MemberData(nameof(LayeredSlots))]
    public void WithoutPropertiesOf_Leaves_Every_Slot_The_Declared_Layer_Does_Not_Cover(string name)
    {
        var slot = ModifierSchema.Find(name)!;
        var mine = Build(Testable, second: true);
        var result = mine.WithoutPropertiesOf(Build([slot], second: false));

        Assert.NotSame(mine, result);
        var dropped = Testable.Where(s => Coverers(s).Contains(slot)).ToHashSet();
        Assert.Contains(slot, dropped);
        foreach (var s in Testable)
        {
            if (dropped.Contains(s))
                Assert.True(Read(s, result) is null, $"Declaring {name}: {s.Name} should go.");
            else
                Assert.True(Equals(Read(s, mine), Read(s, result)), $"Declaring {name}: {s.Name} should stay.");
        }
    }

    [Theory]
    [MemberData(nameof(LayeredSlots))]
    public void WithoutPropertiesOf_Keeps_Each_Slot_Its_Own_Value(string name)
    {
        // Samples are per type, so a bag of every slot can't tell Width from Height. Here the bag holds only the
        // kept slot (second sample) and the declared one (first sample): a kept slot that reads a sibling field
        // comes back as the other sample or null.
        var slot = ModifierSchema.Find(name)!;
        var declared = Build([slot], second: false);
        foreach (var s in Testable.Where(s => s != slot))
        {
            var mine = Build([(s, true), (slot, false)]);
            var result = mine.WithoutPropertiesOf(declared);
            if (Coverers(s).Contains(slot))
                Assert.True(Read(s, result) is null, $"Declaring {name}: {s.Name} should go.");
            else
                Assert.True(Equals(Read(s, mine), Read(s, result)), $"Declaring {name}: {s.Name} should keep its own value, got {Read(s, result) ?? "null"}.");
        }
    }

    [Theory]
    [MemberData(nameof(PerLayerSlotNames))]
    public void A_Per_Layer_Slot_Is_Never_Masked_Or_Reported(string name)
    {
        // Handlers, per-layer content and reference edges: every layer applies its own (spec 067 §6.3).
        var slot = ModifierSchema.Find(name)!;
        var mine = Build([slot], second: true);

        Assert.Same(mine, mine.WithoutPropertiesOf(Build([slot], second: false)));
        Assert.False(mine.DeclaresPropertiesNotIn(null));
        Assert.Equal(ModifierFamilies.None, mine.DeclaredFamilies());
        Assert.Equal(ModifierFamilies.None, mine.FamiliesNotCoveredBy(null));

        // Alongside a layered slot the declared layer does mask, it still keeps its own value.
        var layered = Testable[0];
        var both = Build([(slot, true), (layered, true)]);
        var result = both.WithoutPropertiesOf(Build(Testable.Append(slot), second: false));
        Assert.True(Read(layered, result) is null, $"{layered.Name} should go.");
        Assert.True(Equals(Read(slot, both), Read(slot, result)), $"{name} should stay.");
    }

    // ════════════════════════════════════════════════════════════════
    //  DeclaresPropertiesNotIn
    // ════════════════════════════════════════════════════════════════

    [Theory]
    [MemberData(nameof(LayeredSlots))]
    public void DeclaresPropertiesNotIn_Reports_A_Slot_Other_Does_Not_Cover(string name)
    {
        var slot = ModifierSchema.Find(name)!;
        var mine = Build([slot], second: true);
        // The restorable composition fields are restored by the remaining-owner walk instead.
        var expected = !slot.RestorableOwner;

        Assert.Equal(expected, mine.DeclaresPropertiesNotIn(null));
        Assert.Equal(expected, mine.DeclaresPropertiesNotIn(new ElementModifiers()));
        Assert.Equal(expected, mine.DeclaresPropertiesNotIn(Build(Testable.Except(Coverers(slot)), second: false)));
        foreach (var coverer in Coverers(slot))
            Assert.False(mine.DeclaresPropertiesNotIn(Build([coverer], second: false)), $"{name}: {coverer.Name} covers it.");
        Assert.False(new ElementModifiers().DeclaresPropertiesNotIn(null));
    }

    [Fact]
    public void Only_The_Composition_Slots_Are_Restorable()
    {
        // Positive control for the RestorableOwner branch above: it has to be taken for some slots and not others.
        var restorable = Testable.Where(s => s.RestorableOwner).ToArray();
        Assert.NotEmpty(restorable);
        Assert.All(restorable, s => Assert.Equal(ModifierFamily.Composition, s.Family));
        Assert.Contains(Testable, s => !s.RestorableOwner);
    }

    // ════════════════════════════════════════════════════════════════
    //  Composite families
    // ════════════════════════════════════════════════════════════════

    [Theory]
    [MemberData(nameof(PlainSlots))]
    public void A_Slot_Outside_The_Composite_Families_Declares_None(string name)
    {
        var slot = ModifierSchema.Find(name)!;
        var mine = Build([slot], second: true);

        Assert.Equal(ModifierFamilies.None, mine.DeclaredFamilies());
        Assert.Equal(ModifierFamilies.None, mine.PhysicalFamilies());
        Assert.Equal(ModifierFamilies.None, mine.FamiliesNotCoveredBy(null));
        Assert.Same(mine, mine.WithoutFamilies(ModifierFamilies.Margin | ModifierFamilies.Padding | ModifierFamilies.Border));
    }

    [Theory]
    [MemberData(nameof(CompositeSlots))]
    public void A_Composite_Slot_Reports_Its_Family(string name)
    {
        var slot = ModifierSchema.Find(name)!;
        var family = Enum.Parse<ModifierFamilies>(slot.CompositeFamily!);
        var mine = Build([slot], second: true);

        Assert.Equal(family, mine.DeclaredFamilies());
        Assert.Equal(IsInlineEdge(slot) ? ModifierFamilies.None : family, mine.PhysicalFamilies());

        Assert.Equal(family, mine.FamiliesNotCoveredBy(null));
        Assert.Equal(family, mine.FamiliesNotCoveredBy(new ElementModifiers()));
        Assert.Equal(family, mine.FamiliesNotCoveredBy(Build(Testable.Except(Coverers(slot)), second: false)));
        foreach (var coverer in Coverers(slot))
            Assert.Equal(ModifierFamilies.None, mine.FamiliesNotCoveredBy(Build([coverer], second: false)));
    }

    [Theory]
    [MemberData(nameof(PhysicalSlots))]
    public void A_Physical_Field_Is_Not_Covered_By_Its_Inline_Edges(string name)
    {
        var slot = ModifierSchema.Find(name)!;
        var family = Enum.Parse<ModifierFamilies>(slot.CompositeFamily!);
        var edges = Testable.Where(s => s.CompositeFamily == slot.CompositeFamily && IsInlineEdge(s)).ToArray();
        Assert.NotEmpty(edges);

        var mine = Build([slot], second: true);
        var declared = Build(edges, second: false);
        Assert.Equal(family, mine.FamiliesNotCoveredBy(declared));
        Assert.True(mine.DeclaresPropertiesNotIn(declared));
        Assert.Same(mine, mine.WithoutPropertiesOf(declared));
    }

    [Theory]
    [MemberData(nameof(CompositeSlots))]
    public void WithoutFamilies_Drops_Every_Field_Of_The_Named_Families_Only(string name)
    {
        var slot = ModifierSchema.Find(name)!;
        var family = Enum.Parse<ModifierFamilies>(slot.CompositeFamily!);
        var others = (ModifierFamilies.Margin | ModifierFamilies.Padding | ModifierFamilies.Border) & ~family;

        var alone = Build([slot], second: true);
        Assert.Same(alone, alone.WithoutFamilies(others));
        Assert.Same(alone, alone.WithoutFamilies(ModifierFamilies.None));
        Assert.True(Read(slot, alone.WithoutFamilies(family)) is null, $"{name}: kept by WithoutFamilies({family}).");

        var mine = Build(Testable, second: true);
        var result = mine.WithoutFamilies(family);
        foreach (var s in Testable)
        {
            if (s.CompositeFamily == slot.CompositeFamily)
                Assert.True(Read(s, result) is null, $"WithoutFamilies({family}): {s.Name} should go.");
            else
                Assert.True(Equals(Read(s, mine), Read(s, result)), $"WithoutFamilies({family}): {s.Name} should stay.");
        }

        // Per-type samples can't tell same-typed fields apart above: each kept slot alone with this one.
        foreach (var s in Testable.Where(s => s.CompositeFamily != slot.CompositeFamily))
        {
            var pair = Build([(s, true), (slot, false)]);
            Assert.True(Equals(Read(s, pair), Read(s, pair.WithoutFamilies(family))),
                $"WithoutFamilies({family}): {s.Name} should keep its own value.");
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  Helpers
    // ════════════════════════════════════════════════════════════════

    private static Field F(ModifierSlot slot) => ModifierFieldContractTests.Fields.Single(f => f.Name == slot.Name);

    private static bool IsInlineEdge(ModifierSlot slot) =>
        slot.CompositeFamily is { } family && PhysicalField[family] != slot.Name;

    /// <summary>The slots whose presence on a layer above masks <paramref name="slot"/>: itself, plus the
    /// family's physical field for an inline edge.</summary>
    private static ModifierSlot[] Coverers(ModifierSlot slot) =>
        IsInlineEdge(slot) ? [slot, ModifierSchema.Find(PhysicalField[slot.CompositeFamily!])!] : [slot];

    private static object? Read(ModifierSlot slot, ElementModifiers m) => ModifierFieldContractTests.Read(F(slot), m);

    /// <summary>A bag that sets each of <paramref name="slots"/> to its first or second sample value,
    /// written into the bucket record directly so the root shims aren't involved.</summary>
    private static ElementModifiers Build(IEnumerable<ModifierSlot> slots, bool second) =>
        Build(slots.Select(s => (s, second)));

    private static ElementModifiers Build(IEnumerable<(ModifierSlot Slot, bool Second)> values)
    {
        var root = new ElementModifiers();
        var buckets = new Dictionary<Bucket, object>();
        foreach (var (slot, second) in values)
        {
            var f = F(slot);
            var property = ModifierFieldContractTests.Property(f);
            var samples = ModifierFieldContractTests.Samples(property.PropertyType);
            object holder = f.Bucket == Bucket.Root
                ? root
                : buckets.TryGetValue(f.Bucket, out var b) ? b : buckets[f.Bucket] = Activator.CreateInstance(ModifierFieldContractTests.BucketType(f.Bucket))!;
            property.SetValue(holder, second ? samples.V2 : samples.V1);
        }
        return root with
        {
            Layout = buckets.TryGetValue(Bucket.Layout, out var layout) ? (LayoutModifiers)layout : null,
            Visual = buckets.TryGetValue(Bucket.Visual, out var visual) ? (VisualModifiers)visual : null,
            Accessibility = buckets.TryGetValue(Bucket.Accessibility, out var accessibility) ? (AccessibilityModifiers)accessibility : null,
        };
    }
}
