// Slot-heavy first frame for the startup comparison in issue #1801: the button family with text
// and element content, TabView's generated header/footer slots, and eight distinct generated
// third-party controls, each with a text-or-element slot and an icon slot over dependency
// properties. Distinct control types matter: generated code is per type, while the shared
// ElementSlot runtime is compiled once for all of them.
//
// Opt in with REACTOR_STARTUP_SCENARIO=slots; the default blank frame is unchanged.
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Wrappers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace BlankReactor;

public sealed partial class SlotCard1 : Control
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(object), typeof(SlotCard1), new PropertyMetadata(null));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(Microsoft.UI.Xaml.Controls.IconElement), typeof(SlotCard1), new PropertyMetadata(null));
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Microsoft.UI.Xaml.Controls.IconElement? Icon { get => (Microsoft.UI.Xaml.Controls.IconElement?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
}

[GenerateReactorWrapper(typeof(SlotCard1), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "HeaderText")]
[WrapElementSlot("Icon")]
public partial record SlotCard1Element;

public sealed partial class SlotCard2 : Control
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(object), typeof(SlotCard2), new PropertyMetadata(null));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(Microsoft.UI.Xaml.Controls.IconElement), typeof(SlotCard2), new PropertyMetadata(null));
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Microsoft.UI.Xaml.Controls.IconElement? Icon { get => (Microsoft.UI.Xaml.Controls.IconElement?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
}

[GenerateReactorWrapper(typeof(SlotCard2), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "HeaderText")]
[WrapElementSlot("Icon")]
public partial record SlotCard2Element;

public sealed partial class SlotCard3 : Control
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(object), typeof(SlotCard3), new PropertyMetadata(null));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(Microsoft.UI.Xaml.Controls.IconElement), typeof(SlotCard3), new PropertyMetadata(null));
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Microsoft.UI.Xaml.Controls.IconElement? Icon { get => (Microsoft.UI.Xaml.Controls.IconElement?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
}

[GenerateReactorWrapper(typeof(SlotCard3), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "HeaderText")]
[WrapElementSlot("Icon")]
public partial record SlotCard3Element;

public sealed partial class SlotCard4 : Control
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(object), typeof(SlotCard4), new PropertyMetadata(null));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(Microsoft.UI.Xaml.Controls.IconElement), typeof(SlotCard4), new PropertyMetadata(null));
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Microsoft.UI.Xaml.Controls.IconElement? Icon { get => (Microsoft.UI.Xaml.Controls.IconElement?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
}

[GenerateReactorWrapper(typeof(SlotCard4), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "HeaderText")]
[WrapElementSlot("Icon")]
public partial record SlotCard4Element;

public sealed partial class SlotCard5 : Control
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(object), typeof(SlotCard5), new PropertyMetadata(null));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(Microsoft.UI.Xaml.Controls.IconElement), typeof(SlotCard5), new PropertyMetadata(null));
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Microsoft.UI.Xaml.Controls.IconElement? Icon { get => (Microsoft.UI.Xaml.Controls.IconElement?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
}

[GenerateReactorWrapper(typeof(SlotCard5), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "HeaderText")]
[WrapElementSlot("Icon")]
public partial record SlotCard5Element;

public sealed partial class SlotCard6 : Control
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(object), typeof(SlotCard6), new PropertyMetadata(null));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(Microsoft.UI.Xaml.Controls.IconElement), typeof(SlotCard6), new PropertyMetadata(null));
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Microsoft.UI.Xaml.Controls.IconElement? Icon { get => (Microsoft.UI.Xaml.Controls.IconElement?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
}

[GenerateReactorWrapper(typeof(SlotCard6), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "HeaderText")]
[WrapElementSlot("Icon")]
public partial record SlotCard6Element;

public sealed partial class SlotCard7 : Control
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(object), typeof(SlotCard7), new PropertyMetadata(null));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(Microsoft.UI.Xaml.Controls.IconElement), typeof(SlotCard7), new PropertyMetadata(null));
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Microsoft.UI.Xaml.Controls.IconElement? Icon { get => (Microsoft.UI.Xaml.Controls.IconElement?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
}

[GenerateReactorWrapper(typeof(SlotCard7), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "HeaderText")]
[WrapElementSlot("Icon")]
public partial record SlotCard7Element;

public sealed partial class SlotCard8 : Control
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(object), typeof(SlotCard8), new PropertyMetadata(null));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(Microsoft.UI.Xaml.Controls.IconElement), typeof(SlotCard8), new PropertyMetadata(null));
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Microsoft.UI.Xaml.Controls.IconElement? Icon { get => (Microsoft.UI.Xaml.Controls.IconElement?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
}

[GenerateReactorWrapper(typeof(SlotCard8), AutoDiscover = false, RegisterAssembly = false)]
[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "HeaderText")]
[WrapElementSlot("Icon")]
public partial record SlotCard8Element;

internal static class SlotScenario
{
    public static bool Enabled =>
        string.Equals(Environment.GetEnvironmentVariable("REACTOR_STARTUP_SCENARIO"), "slots", StringComparison.OrdinalIgnoreCase);

    public static Element Render() =>
        ScrollViewer(VStack(
            Button("Text"),
            Button(TextBlock("Element")),
            HyperlinkButton("Link"),
            HyperlinkButton("Link") with { ContentElement = TextBlock("Link element") },
            RepeatButton("Repeat"),
            ToggleButton("Toggle"),
            ToggleButton("Toggle") with { ContentElement = TextBlock("Toggle element") },
            DropDownButton("Drop"),
            SplitButton("Split"),
            ToggleSplitButton("Toggle split"),
            CheckBox(false, _ => { }, "Check"),
            CheckBox(false, _ => { }, "Check") with { ContentElement = TextBlock("Check element") },
            RadioButton("Radio", false, _ => { }),
            TabView(new TabViewItemData("Tab", TextBlock("Body"))) with
            {
                TabStripHeader = TextBlock("Header"),
                TabStripFooter = TextBlock("Footer"),
            },
            new SlotCard1Element { HeaderText = "Card 1", Icon = new SymbolIconData("Setting") },
            new SlotCard1Element { HeaderContent = TextBlock("Card 1 element") },
            new SlotCard2Element { HeaderText = "Card 2", Icon = new SymbolIconData("Setting") },
            new SlotCard2Element { HeaderContent = TextBlock("Card 2 element") },
            new SlotCard3Element { HeaderText = "Card 3", Icon = new SymbolIconData("Setting") },
            new SlotCard3Element { HeaderContent = TextBlock("Card 3 element") },
            new SlotCard4Element { HeaderText = "Card 4", Icon = new SymbolIconData("Setting") },
            new SlotCard4Element { HeaderContent = TextBlock("Card 4 element") },
            new SlotCard5Element { HeaderText = "Card 5", Icon = new SymbolIconData("Setting") },
            new SlotCard5Element { HeaderContent = TextBlock("Card 5 element") },
            new SlotCard6Element { HeaderText = "Card 6", Icon = new SymbolIconData("Setting") },
            new SlotCard6Element { HeaderContent = TextBlock("Card 6 element") },
            new SlotCard7Element { HeaderText = "Card 7", Icon = new SymbolIconData("Setting") },
            new SlotCard7Element { HeaderContent = TextBlock("Card 7 element") },
            new SlotCard8Element { HeaderText = "Card 8", Icon = new SymbolIconData("Setting") },
            new SlotCard8Element { HeaderContent = TextBlock("Card 8 element") },
            TextBlock("Slot scenario")));
}
