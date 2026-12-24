---
title: "Localization"
description: "Microsoft.UI.Reactor (Reactor)'s localization system wraps your component tree in a LocaleProvider that supplies an IntlAccessor to every descendant via context. You look up messages, format numbers and dates, and detect RTL layouts — all locale-aware, all reactive."
---

| API | Purpose |
|-----|---------|
| `LocaleProvider` | Wraps a subtree with the active locale and resource provider |
| `UseIntl()` | Hook returning the `IntlAccessor` for messages, formatting, and direction |
| `IStringResourceProvider` | Pluggable string source (`.resw`, in-memory, custom) |
| `RtlHelper.IsRtlLocale(tag)` | Static check for right-to-left locales |
| `pseudoLocalize: true` | `LocaleProvider` flag that accents and pads strings for testing |
| `ReactorStrings` | Translates the strings Reactor itself renders, through `Reactor.resw` or a resolver |

## String Resource Provider [#string-resource-provider]

You start by implementing `IStringResourceProvider`. It maps a locale,
namespace, and key to a translated string. For production apps, use
`ReswResourceProvider` to load `.resw` files. For demos and tests, an
in-memory dictionary works:

```csharp
class DemoResourceProvider : IStringResourceProvider
{
    private readonly Dictionary<string, Dictionary<string, string>> _strings = new()
    {
        ["en-US"] = new() {
            ["App.Title"] = "My Application",
            ["App.Greeting"] = "Hello, {name}!",
        },
        ["fr-FR"] = new() {
            ["App.Title"] = "Mon Application",
            ["App.Greeting"] = "Bonjour, {name} !",
        },
        ["ar-SA"] = new() {
            ["App.Title"] = "\u062a\u0637\u0628\u064a\u0642\u064a",
            ["App.Greeting"] = "\u0645\u0631\u062d\u0628\u0627\u060c {name}!",
        }
    };

    public string? GetString(string locale, string ns, string key)
    {
        var fullKey = $"{ns}.{key}";
        return _strings.TryGetValue(locale, out var s)
            && s.TryGetValue(fullKey, out var v) ? v : null;
    }
}
```

The `GetString` method receives the full locale tag (e.g., `"fr-FR"`), the
namespace (matching the `.resw` file name), and the key. Return `null` for
missing keys — the system falls back to the default locale automatically.

## LocaleProvider [#localeprovider]

Wrap your app tree with `LocaleProvider`. It takes a locale string, a child
element, and an optional resource provider:

```csharp
class LocaleSwitcher : Component
{
    public override Element Render()
    {
        var (localeIndex, setLocaleIndex) = UseState(0);
        var locales = new[] { "en-US", "fr-FR", "ar-SA" };
        var locale = locales[localeIndex];
        var provider = new DemoResourceProvider();

        return VStack(16,
            ComboBox(["English (US)", "Fran\u00e7ais", "\u0627\u0644\u0639\u0631\u0628\u064a\u0629"],
                localeIndex, setLocaleIndex)
                .Header("Locale"),
            LocaleProvider(locale,
                Component<LocalizedContent>(),
                resourceProvider: provider,
                defaultLocale: "en-US")
        ).Padding(24);
    }
}
```

![Locale switcher with LocaleProvider](/microsoft-ui-reactor/0.1.0-preview.19/images/localization/locale-provider.png)

When the locale changes (here via a `ComboBox`), `LocaleProvider` re-renders
its subtree with a new `IntlAccessor`. Every component that calls `UseIntl()`
picks up the new locale automatically.

## Message Lookup [#message-lookup]

Call `UseIntl()` in any descendant — it is a [hook](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks) — to get the
`IntlAccessor`. Use `.Message()` to look up translated strings by key. Pass
arguments as `("name", value)` tuples for interpolation — the first item is
the placeholder name as a string literal (matching the `{name}` in the
`.resw` pattern), the second is the value. This is the compact, AOT-safe
shape supported by the tuple-params overload:

```csharp
class LocalizedContent : Component
{
    public override Element Render()
    {
        var intl = UseIntl();
        var title = intl.Message(new MessageKey("App", "Title"));
        var greeting = intl.Message(
            new MessageKey("App", "Greeting"),
            ("name", "Alice"));

        return VStack(12,
            TextBlock(title).FontSize(24).Bold(),
            TextBlock(greeting).FontSize(16),
            TextBlock($"Locale: {intl.Locale}").Opacity(0.6),
            TextBlock($"Direction: {intl.Direction}").Opacity(0.6)
        );
    }
}
```

![Localized messages](/microsoft-ui-reactor/0.1.0-preview.19/images/localization/useintl-messages.png)

`MessageKey` takes a namespace and key. The namespace maps to your `.resw`
file name (e.g., `"App"` for `App.resw`). The accessor also exposes the
current `Locale`, `Direction`, and `IsRtl` flag.

In `.resw`-backed apps, `Reactor.Localization.Generator` reads the default
locale's files at build time and emits the same keys as generated fields
(for example, `Loc.App.Title`). These self-contained snippets spell out
`new MessageKey(...)` so the in-memory provider remains visible.

## Formatting Numbers and Dates [#formatting-numbers-and-dates]

`IntlAccessor` provides locale-aware formatting for numbers, dates, and
lists. Each method returns a string formatted according to the current
locale's rules:

```csharp
class FormattingDemo : Component
{
    public override Element Render()
    {
        var intl = UseIntl();
        var price = intl.FormatNumber(1234.56,
            new NumberFormatOptions { Style = NumberStyle.Currency });
        var percent = intl.FormatNumber(0.875,
            new NumberFormatOptions { Style = NumberStyle.Percent });
        var date = intl.FormatDate(DateTimeOffset.Now,
            new DateFormatOptions { Style = DateStyle.Long });
        var items = intl.FormatList(
            new[] { "Apples", "Bananas", "Cherries" },
            ListFormatType.Conjunction);

        return VStack(8,
            SubHeading("Formatting"),
            TextBlock($"Price: {price}"),
            TextBlock($"Rate: {percent}"),
            TextBlock($"Date: {date}"),
            TextBlock($"List: {items}")
        ).Padding(24);
    }
}
```

![Formatted numbers and dates](/microsoft-ui-reactor/0.1.0-preview.19/images/localization/format-numbers-dates.png)

| Method | Options |
|--------|---------|
| `FormatNumber(value, options?)` | `NumberStyle.Default`, `.Currency`, `.Percent`; fraction digit control |
| `FormatDate(value, options?)` | `DateStyle.Short`, `.Long`, `.Full`, `.Default` |
| `FormatList(values, type)` | `ListFormatType.Conjunction` ("and") or `.Disjunction` ("or") |

Formatting follows the locale's conventions — decimal separators, date order,
currency symbols, and list conjunctions all adapt automatically.

## RTL Detection [#rtl-detection]

Use `RtlHelper.IsRtlLocale()` to check whether a locale is right-to-left.
The `IntlAccessor` exposes `IsRtl` and `Direction` for the active locale:

```csharp
class RtlDemo : Component
{
    public override Element Render()
    {
        var intl = UseIntl();
        var locales = new[] { "en-US", "fr-FR", "ar-SA", "he-IL", "ja-JP" };

        return VStack(8,
            SubHeading("RTL Detection"),
            VStack(4,
                locales.Select(loc =>
                    HStack(8,
                        TextBlock(loc).Width(60),
                        TextBlock(RtlHelper.IsRtlLocale(loc) ? "RTL" : "LTR")
                            .Bold()
                            .Foreground(RtlHelper.IsRtlLocale(loc)
                                ? Theme.SystemCritical : Theme.SystemSuccess)
                    )
                    .WithKey(loc)
                ).ToArray()
            ),
            When(intl.IsRtl, () =>
                TextBlock("Current layout is right-to-left")
                    .Foreground(Theme.SystemCritical).SemiBold())
        ).Padding(24);
    }
}
```

![RTL detection](/microsoft-ui-reactor/0.1.0-preview.19/images/localization/rtl-detection.png)

Arabic, Hebrew, Persian, Urdu, and several other languages are detected as RTL.
Use `intl.Direction` to set `FlowDirection` on your [layout](/microsoft-ui-reactor/0.1.0-preview.19/guides/layout)
containers so text and UI elements flow correctly.

## Pseudo-Localization [#pseudo-localization]

Pseudo-localization replaces characters with accented equivalents and adds
padding to expose hardcoded strings and truncation issues. Enable it by
setting `pseudoLocalize: true` on `LocaleProvider`:

```csharp
class PseudoLocDemo : Component
{
    public override Element Render()
    {
        var (pseudo, setPseudo) = UseState(false);
        var provider = new DemoResourceProvider();

        return VStack(12,
            SubHeading("Pseudo-Localization"),
            ToggleSwitch(pseudo, setPseudo,
                header: "Enable pseudo-localization"),
            LocaleProvider("en-US",
                RenderEachTime(ctx =>
                {
                    var intl = ctx.UseIntl();
                    var title = intl.Message(new MessageKey("App", "Title"));
                    var greeting = intl.Message(
                        new MessageKey("App", "Greeting"),
                        ("name", "World"));
                    return VStack(4,
                        TextBlock(title).FontSize(18).Bold(),
                        TextBlock(greeting));
                }),
                resourceProvider: provider,
                pseudoLocalize: pseudo)
        ).Padding(24);
    }
}
```

![Pseudo-localization](/microsoft-ui-reactor/0.1.0-preview.19/images/localization/pseudo-localization.png)

Run pseudo-localization during development to catch problems early: strings
that were not routed through `intl.Message()` appear unchanged, making them
easy to spot. The padded text reveals truncation in fixed-width layouts.

## Translating Reactor's Built-in Strings [#translating-reactors-built-in-strings]

Reactor renders a few strings of its own into your app: placeholder text such
as the DataGrid's "Loading..." and "No data to display", default labels such
as the `ContentDialog` "OK" button and the `StandardCommand` labels, the
built-in validator messages, the neutral "Something went wrong." render-error
text, the names and announcements screen readers read for charts, PropertyGrid
rows and docking, and the titles of `Markdown(...)` alerts. Each keeps its English text by default, and
each has a key in `ReactorStringKeys`.

To translate them, add a `Reactor.resw` to the locale folders you translate.
`ReswResourceProvider` reads `Strings/<locale>/Reactor.resw` the same way it
reads your other `.resw` files, so if your project already copies
`Strings\**\*.resw` to the output folder, nothing else is needed. If it
doesn't, add the copy rule `ReswResourceProvider` needs:

```xml
<ItemGroup>
  <Content Include="Strings\**\*.resw" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

```xml
<!-- Strings/fr-FR/Reactor.resw -->
<data name="DataGrid.Loading" xml:space="preserve">
  <value>Chargement...</value>
</data>
<data name="Validation.MinLength" xml:space="preserve">
  <value>Au moins {n} caractères.</value>
</data>
```

`Reactor.resw` holds no keys of your own, so `Reactor.Localization.Generator`
generates no `Loc` members for it and doesn't report its keys as missing in
other locales, and `mur loc prune` never removes them.

A key resolves in this order: `ReactorStrings.Resolver` if you install one,
then the active `LocaleProvider`'s resource provider (its locale, then its
default locale), then the English default. A key you leave out keeps its
English text, so you can translate as few or as many as you like.
`ReactorStrings.Defaults` lists every `ReactorStringKeys` key with its English
default.

A `{name}` token in a default is a placeholder Reactor fills in with text it
has already formatted. Keep the same tokens in your translation, in any order.
These are plain substitutions, not ICU MessageFormat like your own `.resw`
messages, so you don't need to escape anything, but there are no `plural` or
`select` forms either. Where a number appears, choose wording that reads well
for any count (for example "Éléments : {count}"), or return per-count text from
a resolver. Built-in strings are pseudo-localized along with yours when
`pseudoLocalize: true` is set.

Strings resolved while a component renders follow the nearest
`LocaleProvider`, and so do validator messages when the validation runs during
render. DataGrid and PropertyGrid re-render when the locale changes. A
built-in string your own component creates, such as a `StandardCommand` label
or a `ContentDialog` button, is resolved when it's created: it follows a locale
switch only if your component rebuilds it then, so call `UseIntl()` in that
component and add `intl.Locale` to the dependencies of a memoized command. A
command hoisted to a static field keeps the language it was first created in.

A few strings are read outside any render: screen-reader names on native
controls such as charts and docking, and a validator's message when validation
runs later, on submit or on a DataGrid commit. Those use the OS UI language.
If your app switches locale in-app, install a resolver that reads your current
locale so those follow it too:

```csharp
static class BuiltInStringTranslations
{
    // Your app's own catalog, keyed by locale and ReactorStringKeys key.
    static readonly Dictionary<(string Locale, string Key), string> Catalog = new()
    {
        [("fr-FR", ReactorStringKeys.DataGridLoading)] = "Chargement...",
    };

    // The locale your app switched to in-app.
    public static string CurrentLocale { get; set; } = "en-US";

    public static void Install() =>
        ReactorStrings.Resolver = (key, _) =>
            Catalog.TryGetValue((CurrentLocale, key), out var text) ? text : null;
}
```

Docking strings use the keys on `DockingStringKeys` and resolve the same way,
after `DockingStrings.Resolver`.

## Tips [#tips]

**Always wrap with `LocaleProvider` at the root.** Components that call
`UseIntl()` without a provider fall back to the OS locale, but you lose
control over locale switching and resource loading.

**Use namespaced keys.** Organize your `.resw` files by feature area
(`"Settings"`, `"Checkout"`, `"Common"`) so translations stay manageable as
the app grows.

**Test with pseudo-localization early.** Turn it on in debug builds. It costs
nothing at runtime and catches layout issues that only surface in German or
Arabic.

**Format all user-visible numbers and dates.** Never call `.ToString()`
directly. `FormatNumber` and `FormatDate` handle thousands separators, decimal
symbols, and date ordering for every locale.

**Check `intl.IsRtl` for layout-sensitive logic.** If you have directional
icons (arrows, chevrons) or absolute positioning, flip them when the locale
is RTL.

## Next Steps [#next-steps]

- **[Accessibility](/microsoft-ui-reactor/0.1.0-preview.19/guides/accessibility)** — previous topic: label controls, set landmarks, and support screen readers
- **[Animation](/microsoft-ui-reactor/0.1.0-preview.19/guides/animation)** — next topic: add transitions and layout animations to your UI
- **[Context](/microsoft-ui-reactor/0.1.0-preview.19/guides/context)** — understand the provider pattern that `LocaleProvider` uses under the hood
- **[Forms and Input](/microsoft-ui-reactor/0.1.0-preview.19/controls/forms)** — localize form labels, placeholders, and validation messages
