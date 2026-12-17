using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.UI.Reactor.Wrappers.Generator;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.WrappersGenerator;

/// <summary>
/// Issue #1801: wrapper code is generated into consumer assemblies and compiled against the
/// Reactor package it was built with, then runs against whatever newer Reactor the app ships.
/// Every Reactor member generated code calls is therefore a binary contract: removing it or
/// changing its signature throws MissingMethodException in a library nobody rebuilt.
/// </summary>
public class GeneratedCodeContractTests
{
    // Every Reactor member generated wrapper code binds to, with its full signature. A member
    // may only be added here, never removed or changed: retire one behind an [Obsolete]
    // forwarder that keeps working, and teach the generator the replacement.
    private static readonly string[] Frozen =
    [
        "Microsoft.UI.Reactor.Core.Command",
        "Microsoft.UI.Reactor.Core.CommandBindings",
        "Microsoft.UI.Reactor.Core.Element",
        "Microsoft.UI.Reactor.Core.Element? Microsoft.UI.Reactor.Core.Reconciler.GetElementTag(Microsoft.UI.Xaml.FrameworkElement fe)",
        "Microsoft.UI.Reactor.Core.IconData",
        "Microsoft.UI.Reactor.Core.IconData? Microsoft.UI.Reactor.Core.Command.Icon { get; init; }",
        "Microsoft.UI.Reactor.Core.IconElement Microsoft.UI.Reactor.Factories.Icon(Microsoft.UI.Reactor.Core.IconData data)",
        "Microsoft.UI.Reactor.Core.IconElement",
        "Microsoft.UI.Reactor.Core.ReactorBinding",
        "Microsoft.UI.Reactor.Core.Reconciler Microsoft.UI.Reactor.Core.V1Protocol.UnmountContext.Reconciler { get; }",
        "Microsoft.UI.Reactor.Core.Reconciler",
        "Microsoft.UI.Reactor.Core.TextBlockElement Microsoft.UI.Reactor.Factories.TextBlock(string content)",
        "Microsoft.UI.Reactor.Core.V1Protocol.ChildrenStrategy<TElement, TControl>? Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl>.Children { get; set; }",
        "Microsoft.UI.Reactor.Core.V1Protocol.ControlRegistry",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl> Microsoft.UI.Reactor.Core.CommandBindings.BindCommand<TElement, TControl>(Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl> descriptor, System.Func<TElement, Microsoft.UI.Reactor.Core.Command?> getCommand, bool applyDescription)",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl> Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl>.ElementSlot(Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ElementSlotOptions<TElement, TControl> options)",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl> Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl>.HandCodedEvent<TPayload, TDelegate>(System.Action<TControl, TDelegate> subscribe, System.Func<TElement, System.Delegate?> callbackPresent, TDelegate trampoline, System.Func<TPayload, bool> slotIsNull, System.Action<TPayload, TDelegate> setSlot)",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl> Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl>.ImperativeBridged(System.Action<Microsoft.UI.Reactor.Core.V1Protocol.MountContext, TControl, TElement> mount, System.Action<Microsoft.UI.Reactor.Core.V1Protocol.UpdateContext, TControl, TElement, TElement> update)",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl> Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl>.ImperativeBridged(System.Action<Microsoft.UI.Reactor.Core.V1Protocol.MountContext, TControl, TElement> mount, System.Action<Microsoft.UI.Reactor.Core.V1Protocol.UpdateContext, TControl, TElement, TElement> update, System.Action<Microsoft.UI.Reactor.Core.V1Protocol.UnmountContext, TControl> unmount)",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl> Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl>.OneWayConditional<TValue>(System.Func<TElement, TValue> get, System.Action<TControl, TValue> set, System.Func<TElement, bool> shouldWrite, System.Collections.Generic.IEqualityComparer<TValue>? comparer)",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl>",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl>.ControlDescriptor()",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.DescriptorHandler<TElement, TControl>",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.DescriptorHandler<TElement, TControl>.DescriptorHandler(Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl> descriptor)",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ElementSlotOptions<TElement, TControl>",
        "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ElementSlotOptions<TElement, TControl>.ElementSlotOptions()",
        "Microsoft.UI.Reactor.Core.V1Protocol.ItemsHost<TElement, TControl>",
        "Microsoft.UI.Reactor.Core.V1Protocol.ItemsHost<TElement, TControl>.ItemsHost(System.Func<TElement, System.Collections.Generic.IReadOnlyList<object>> GetItems, System.Func<TControl, System.Collections.Generic.IList<object>> GetCollection)",
        "Microsoft.UI.Reactor.Core.V1Protocol.SingleContent<TElement, TControl>",
        "Microsoft.UI.Reactor.Core.V1Protocol.SingleContent<TElement, TControl>.SingleContent(System.Func<TElement, Microsoft.UI.Reactor.Core.Element?> GetChild, System.Action<TControl, Microsoft.UI.Xaml.UIElement?> SetChild)",
        "Microsoft.UI.Reactor.Factories",
        "Microsoft.UI.Reactor.Optional<T> Microsoft.UI.Reactor.Optional<T>.Of(T value)",
        "Microsoft.UI.Reactor.Optional<T>",
        "Microsoft.UI.Reactor.ReactorApp",
        "Microsoft.UI.Xaml.UIElement? Microsoft.UI.Reactor.Core.V1Protocol.MountContext.MountChild(Microsoft.UI.Reactor.Core.Element child)",
        "Microsoft.UI.Xaml.UIElement? Microsoft.UI.Reactor.Core.V1Protocol.UpdateContext.ReconcileChild(Microsoft.UI.Reactor.Core.Element? oldChild, Microsoft.UI.Reactor.Core.Element? newChild, Microsoft.UI.Xaml.UIElement? existing)",
        "System.Action<TControl, object?>? Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ElementSlotOptions<TElement, TControl>.Write { get; init; }",
        "System.Delegate? Microsoft.UI.Reactor.Core.CommandBindings.EffectiveCallback(System.Delegate? userCallback, Microsoft.UI.Reactor.Core.Command? cmd)",
        "System.Func<Microsoft.UI.Xaml.DependencyProperty>? Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ElementSlotOptions<TElement, TControl>.GetProperty { get; init; }",
        "System.Func<TControl, Microsoft.UI.Xaml.UIElement?>? Microsoft.UI.Reactor.Core.V1Protocol.SingleContent<TElement, TControl>.GetCurrentChild { get; init; }",
        "System.Func<TControl, object?>? Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ElementSlotOptions<TElement, TControl>.Read { get; init; }",
        "System.Func<TElement, Microsoft.UI.Reactor.Core.Element?>? Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ElementSlotOptions<TElement, TControl>.GetChild { get; init; }",
        "System.Func<TElement, Microsoft.UI.Reactor.Core.IconData?>? Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ElementSlotOptions<TElement, TControl>.GetIcon { get; init; }",
        "System.Func<TElement, System.Action<TControl>[]>? Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ControlDescriptor<TElement, TControl>.GetSetters { get; init; }",
        "System.Func<TElement, string?>? Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ElementSlotOptions<TElement, TControl>.GetText { get; init; }",
        "T Microsoft.UI.Reactor.Optional<T>.Value { get; }",
        "bool Microsoft.UI.Reactor.Core.Command.IsEnabled { get; }",
        "bool Microsoft.UI.Reactor.Core.ReactorBinding.ShouldSuppressEcho(Microsoft.UI.Xaml.UIElement target)",
        "bool Microsoft.UI.Reactor.Optional<T>.HasValue { get; }",
        "bool Microsoft.UI.Reactor.ReactorApp.TryRegisterControlAssembly(System.Reflection.Assembly assembly)",
        "string Microsoft.UI.Reactor.Core.Command.Label { get; init; }",
        "string? Microsoft.UI.Reactor.Core.Command.Description { get; init; }",
        "void Microsoft.UI.Reactor.Core.CommandBindings.Invoke(Microsoft.UI.Reactor.Core.Command cmd)",
        "void Microsoft.UI.Reactor.Core.Reconciler.UnmountChild(Microsoft.UI.Xaml.UIElement control)",
        "void Microsoft.UI.Reactor.Core.V1Protocol.ControlRegistry.Register<TElement, TControl>(System.Func<Microsoft.UI.Reactor.Core.V1Protocol.IElementHandler<TElement, TControl>> handlerFactory)",
    ];

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);
    private static readonly ImmutableArray<MetadataReference> References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        .Select(p => MetadataReference.CreateFromFile(p))
        .ToImmutableArray<MetadataReference>();

    private static readonly SymbolDisplayFormat Signature = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeType
            | SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeRef,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeParamsRefOut
            | SymbolDisplayParameterOptions.IncludeName,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    // Third-party controls covering the shapes the generator emits: inferred text-or-element and
    // icon slots over dependency properties, an element slot over a plain property, an explicit
    // slot, [WrapCommand] mapping label, icon and description (an element fallback) onto slots,
    // controlled and one-way properties, an event, an items host, and assembly registration.
    private const string Controls = """
        namespace Slots;
        public class Card : Microsoft.UI.Xaml.Controls.Primitives.ButtonBase
        {
            public static Microsoft.UI.Xaml.DependencyProperty HeaderProperty { get; } = null!;
            public static Microsoft.UI.Xaml.DependencyProperty HeaderIconProperty { get; } = null!;
            public object? Header { get; set; }
            public Microsoft.UI.Xaml.Controls.IconElement? HeaderIcon { get; set; }
            public Microsoft.UI.Xaml.UIElement? Badge { get; set; }
        }
        public class Banner : Microsoft.UI.Xaml.Controls.Control
        {
            public object? Caption { get; set; }
        }
        public class Switch : Microsoft.UI.Xaml.Controls.Control
        {
            public static Microsoft.UI.Xaml.DependencyProperty IsOnProperty { get; } = null!;
            public static Microsoft.UI.Xaml.DependencyProperty TitleProperty { get; } = null!;
            public bool IsOn { get; set; }
            public string? Title { get; set; }
            public double Ratio { get; set; }
            #pragma warning disable CS0067
            public event Microsoft.UI.Xaml.RoutedEventHandler? Toggled;
            public event Microsoft.UI.Xaml.RoutedEventHandler? IsOnChanged;
            #pragma warning restore CS0067
        }
        public class Shelf : Microsoft.UI.Xaml.Controls.Control
        {
            public System.Collections.Generic.IList<object> Items { get; } = new System.Collections.Generic.List<object>();
        }
        """;

    private const string Wrappers = """
        [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Slots.Card), RegisterAssembly = false)]
        [Microsoft.UI.Reactor.Wrappers.WrapCommand(Label = "Header", Icon = "HeaderIcon", Description = "Badge")]
        public partial record CardElement;
        [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Slots.Banner), RegisterAssembly = false)]
        [Microsoft.UI.Reactor.Wrappers.WrapElementSlot("CaptionContent", ControlProperty = "Caption", TextProperty = "CaptionText")]
        public partial record BannerElement;
        [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Slots.Switch))]
        public partial record SwitchElement;
        [Microsoft.UI.Reactor.Wrappers.GenerateReactorWrapper(typeof(Slots.Shelf), RegisterAssembly = false)]
        public partial record ShelfElement;
        [Microsoft.UI.Reactor.Wrappers.GenerateReactorDescriptor(typeof(Slots.Banner), RegisterAssembly = false)]
        [Microsoft.UI.Reactor.Wrappers.WrapElementSlot("CaptionContent", ControlProperty = "Caption", TextProperty = "Caption")]
        public partial record BannerDescriptorElement(string? Caption) : Microsoft.UI.Reactor.Core.Element
        {
            public Microsoft.UI.Reactor.Core.Element? CaptionContent { get; init; }
            internal System.Action<Slots.Banner>[] Setters { get; init; } = [];
        }
        """;

    // The [WrapElementSlot] code the generator emitted before issue #1801, trimmed to the Reactor
    // calls it makes. Wrapper libraries compiled against those releases still contain it, so the
    // members it binds stay frozen even though the generator no longer emits them.
    private const string LegacySlotCode = """
        using Microsoft.UI.Reactor.Core;
        using Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;
        public sealed partial record LegacySlotElement(Element? Badge, IconData? Icon) : Element
        {
            private static readonly Microsoft.UI.Xaml.DependencyProperty Owned =
                Microsoft.UI.Xaml.DependencyProperty.RegisterAttached("ReactorOwnedBadge", typeof(object), typeof(LegacySlotElement), new Microsoft.UI.Xaml.PropertyMetadata(null));

            public static readonly ControlDescriptor<LegacySlotElement, Slots.Card> Legacy =
                new ControlDescriptor<LegacySlotElement, Slots.Card>()
                .ImperativeBridged(
                    mount: static (ctx, c, e) =>
                    {
                        if (e.Badge is not null) { var child = ctx.MountChild(e.Badge); c.SetValue(Owned, child); c.Badge = child!; }
                        if (e.Icon is not null) ctx.MountChild(Microsoft.UI.Reactor.Factories.Icon(e.Icon));
                    },
                    update: static (ctx, c, o, n) =>
                    {
                        var owned = c.GetValue(Owned) as Microsoft.UI.Xaml.UIElement;
                        var next = ctx.ReconcileChild(owned is null ? null : o.Badge, n.Badge, owned);
                        if (!ReferenceEquals(owned, next)) c.SetValue(Owned, next);
                    },
                    unmount: static (ctx, c) =>
                    {
                        if (c.GetValue(Owned) is Microsoft.UI.Xaml.UIElement owned) ctx.Reconciler.UnmountChild(owned);
                        if (Reconciler.GetElementTag(c) is not LegacySlotElement) return;
                    });
        }
        """;

    [Fact]
    public void Generated_Code_Binds_Only_To_Frozen_Reactor_Members()
    {
        var bound = BoundReactorMembers();
        var unfrozen = bound.Except(Frozen, StringComparer.Ordinal).ToList();
        Assert.True(unfrozen.Count == 0,
            "Generated code binds to Reactor members that aren't in the frozen contract. Once each is "
            + "a deliberate, permanent addition, add it to GeneratedCodeContractTests.Frozen:"
            + Environment.NewLine + string.Join(Environment.NewLine, unfrozen.Select(s => $"        \"{s}\",")));
    }

    [Fact]
    public void Every_Frozen_Member_Still_Exists_With_Its_Signature()
    {
        var reactor = ReactorCompilation();
        var assembly = reactor.References.Select(reactor.GetAssemblyOrModuleSymbol).OfType<IAssemblySymbol>()
            .Single(a => a.Name == "Microsoft.UI.Reactor");
        var available = new HashSet<string>(StringComparer.Ordinal);
        void Visit(INamespaceOrTypeSymbol container)
        {
            foreach (var member in container.GetMembers())
            {
                if (member is INamespaceOrTypeSymbol nested) Visit(nested);
                available.Add(member.ToDisplayString(Signature));
            }
        }
        Visit(assembly.GlobalNamespace);
        var missing = Frozen.Where(s => !available.Contains(s)).ToList();
        Assert.True(missing.Count == 0,
            "Code generated against an earlier Reactor binds to these members, which no longer exist "
            + "with that signature, so it would throw MissingMethodException:"
            + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    [Fact]
    public void ElementSlotOptions_Is_Only_Settable_Through_Init_Properties()
    {
        // A positional constructor, a record or a required member would turn every added option
        // into a new signature or a compile error in existing generated code; optional init-only
        // properties let a later option default without breaking it.
        var options = ReactorCompilation().GetTypeByMetadataName(
            "Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.ElementSlotOptions`2");
        Assert.NotNull(options);
        Assert.True(options!.TypeKind == TypeKind.Class && options.IsSealed && !options.IsRecord);
        var constructor = Assert.Single(options.InstanceConstructors);
        Assert.Empty(constructor.Parameters);
        var properties = options.GetMembers().OfType<IPropertySymbol>().ToList();
        Assert.NotEmpty(properties);
        Assert.All(properties, p => Assert.True(p.SetMethod is { IsInitOnly: true } && !p.IsRequired, p.Name));
    }

    private static CSharpCompilation ReactorCompilation() =>
        CSharpCompilation.Create("ContractProbe", [], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static SortedSet<string> BoundReactorMembers()
    {
        var library = CSharpCompilation.Create("Slots",
            [CSharpSyntaxTree.ParseText(Controls, ParseOptions)], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var stream = new MemoryStream();
        var emitted = library.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));

        var legacy = CSharpSyntaxTree.ParseText(LegacySlotCode, ParseOptions, path: "LegacySlotCode.cs");
        var consumer = CSharpCompilation.Create("Consumer",
            [CSharpSyntaxTree.ParseText(Wrappers, ParseOptions), legacy],
            References.Add(MetadataReference.CreateFromImage(stream.ToArray())),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new WrapperGenerator().AsSourceGenerator()], parseOptions: ParseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(consumer, out var output, out _, TestContext.Current.CancellationToken);
        Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error));

        var generated = driver.GetRunResult().GeneratedTrees.Select(t => t.FilePath).ToHashSet(StringComparer.Ordinal);
        // Every probe generated, so a generation path that stops emitting can't shrink coverage.
        foreach (var name in new[] { "CardElement.Wrapper", "BannerElement.Wrapper", "SwitchElement.Wrapper", "ShelfElement.Wrapper", "BannerDescriptorElement.Descriptor" })
            Assert.Contains(generated, path => path.EndsWith(name + ".g.cs", StringComparison.Ordinal));
        generated.Add(legacy.FilePath);
        var bound = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var tree in output.SyntaxTrees.Where(t => generated.Contains(t.FilePath)))
        {
            var model = output.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                if (node is not (SimpleNameSyntax or ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax))
                    continue;
                if (model.GetSymbolInfo(node).Symbol is not { } symbol) continue;
                symbol = symbol is IMethodSymbol { ReducedFrom: { } reduced } ? reduced : symbol;
                symbol = symbol.OriginalDefinition;
                if (symbol.ContainingAssembly?.Name != "Microsoft.UI.Reactor") continue;
                if (symbol is INamespaceSymbol or ITypeParameterSymbol or ILocalSymbol or IParameterSymbol) continue;
                bound.Add(symbol.ToDisplayString(Signature));
            }
        }
        Assert.Contains(bound, s => s.Contains(".ElementSlot(", StringComparison.Ordinal));
        return bound;
    }
}
