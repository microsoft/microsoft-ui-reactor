using System.Globalization;
using Microsoft.UI.Reactor.Controls;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Data;
using Microsoft.UI.Reactor.Data.Providers;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Advanced.Factories;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Global Readiness evidence on live WinUI controls: text in every script, including
/// GB18030-2022 4-byte characters from CJK Extension B through G, surrogate pairs, combining
/// marks and right-to-left text, round-trips through TextBox, PasswordBox, RichEditBox,
/// AutoSuggestBox and TextBlock without loss; LocaleProvider flows right to left for RTL
/// locales; and DataGrid sort and search follow the user's culture. Every text comparison is
/// ordinal, so a single changed code unit fails. IME composition cannot be driven from here.
/// The pure-logic half is <c>GlobalReadinessTextTests</c> in Reactor.Tests.
/// </summary>
internal static class GlobalReadinessTextFixture
{
    // 𠀀 𪛖 (Ext B), 𪜀 (C), 𫝀 (D), 𫠠 (E), 𬺰 (F), 𰀀 (G): GB18030 4-byte, UTF-16 surrogate pairs.
    internal const string Gb18030FourByte = "\U00020000\U0002A6D6\U0002A700\U0002B740\U0002B820\U0002CEB0\U00030000";
    internal const string Mixed =
        "中文 " + Gb18030FourByte + " 汉字 العربية עברית हिन्दी ไทย 한국어 日本語 Ελληνικά e\u0301 👩‍💻";
    // The ADO directionality quick-test string.
    internal const string ArabicQuickTest = "أنا اختبار إدخال النص في لغات مختلفة 01 لأحد منتجات Microsoft";
    internal const string UserEdit = Gb18030FourByte + " 用户输入 עִבְרִית ña\u0303 🇨🇳";

    internal class Execution(Harness h) : SelfTestFixtureBase(h)
    {
        private const string Fixture = "GlobalReadinessText";

        public override async Task RunAsync()
        {
            await RoundTrip(Scenario("TextBox",
                (v, c) => TextBox(v, c), h => h.FindControl<WinUI.TextBox>(_ => true), c => c.Text, (c, v) => c.Text = v));
            await RoundTrip(Scenario("PasswordBox",
                (v, c) => PasswordBox(v, c), h => h.FindControl<WinUI.PasswordBox>(_ => true), c => c.Password, (c, v) => c.Password = v));
            await RoundTrip(Scenario("RichEditBox",
                (v, c) => RichEditBox(v, c), h => h.FindControl<WinUI.RichEditBox>(_ => true), GetRichEditText,
                (c, v) => c.Document.SetText(TextSetOptions.None, v)));
            await RoundTrip(Scenario("AutoSuggestBox",
                (v, c) => AutoSuggestBox(v, c), h => h.FindControl<WinUI.AutoSuggestBox>(_ => true), c => c.Text,
                (c, v) =>
                {
                    if (FindDescendant<WinUI.TextBox>(c) is { } inner) inner.Text = v;
                    else c.Text = v;
                }));

            await TextBlockDisplay();
            await FlowDirectionFromLocale("ar-SA", FlowDirection.RightToLeft);
            await FlowDirectionFromLocale("he-IL", FlowDirection.RightToLeft);
            await FlowDirectionFromLocale("pa-Arab-PK", FlowDirection.RightToLeft);
            await FlowDirectionFromLocale("zh-CN", FlowDirection.LeftToRight);
            await DataGridSortAndSearch();
        }

        private static ControlledOptionalSelfTestHelpers.Scenario<TControl, string> Scenario<TControl>(
            string name,
            Func<Optional<string>, Action<string>, Element> create,
            Func<Harness, TControl?> find,
            Func<TControl, string> get,
            Action<TControl, string> set)
            where TControl : DependencyObject =>
            new(name, create, find, get, set, Mixed, ArabicQuickTest, UserEdit);

        // Mount writes Mixed and a state write replaces it with the Arabic quick-test string:
        // the native text must equal each exactly (ordinal) after both writes. Then a user edit
        // with GB18030 4-byte text must reach the callback unchanged, with every echo spent.
        private async Task RoundTrip<TControl>(ControlledOptionalSelfTestHelpers.Scenario<TControl, string> scenario)
            where TControl : DependencyObject
        {
            await ControlledOptionalSelfTestHelpers.RunBoundUpdatesControlAsync(H, Fixture, scenario);
            await ControlledOptionalSelfTestHelpers.RunUserEditAfterStateWriteAsync(
                H, Fixture, scenario, "RoundTrip", scenario.SecondValue);
        }

        private async Task TextBlockDisplay()
        {
            var prefix = $"{Fixture}_TextBlock";
            using var host = H.CreateHost();
            Action<string>? setText = null;
            host.Mount(ctx =>
            {
                var (text, set) = ctx.UseState(Mixed);
                setText = set;
                return TextBlock(text);
            });
            await Harness.Render();

            var block = H.FindControl<WinUI.TextBlock>(t => t.Text.Contains("中文", StringComparison.Ordinal));
            H.Check($"{prefix}_Found", block is not null);
            if (block is null) return;
            H.Check($"{prefix}_MountExact", string.Equals(block.Text, Mixed, StringComparison.Ordinal), Describe(block.Text));

            setText!(UserEdit);
            await Harness.Render();
            H.Check($"{prefix}_UpdateExact", string.Equals(block.Text, UserEdit, StringComparison.Ordinal), Describe(block.Text));
        }

        private async Task FlowDirectionFromLocale(string locale, FlowDirection expected)
        {
            var prefix = $"{Fixture}_Flow_{locale}";
            using var host = H.CreateHost();
            host.Mount(_ => LocaleProvider(locale, VStack(
                TextBlock(ArabicQuickTest),
                TextBox(ArabicQuickTest, _ => { }))));
            await Harness.Render();

            var block = H.FindControl<WinUI.TextBlock>(t => t.Text == ArabicQuickTest);
            var box = H.FindControl<WinUI.TextBox>(_ => true);
            H.Check($"{prefix}_ControlsFound", block is not null && box is not null);
            if (block is null || box is null) return;
            H.Check($"{prefix}_TextBlockFlow", block.FlowDirection == expected, $"flow={block.FlowDirection}");
            H.Check($"{prefix}_TextBoxFlow", box.FlowDirection == expected, $"flow={box.FlowDirection}");
            H.Check($"{prefix}_TextBoxTextExact", string.Equals(box.Text, ArabicQuickTest, StringComparison.Ordinal), Describe(box.Text));
        }

        private sealed record City(int Id, string Name, string Region);

        private async Task DataGridSortAndSearch()
        {
            var prefix = $"{Fixture}_DataGrid";
            var previousCurrent = CultureInfo.CurrentCulture;
            var previousDefault = CultureInfo.DefaultThreadCurrentCulture;
            // Set the default too: grid loads run on dispatcher callbacks that don't carry
            // this method's execution context, so they read the thread default.
            void UseCulture(string name)
            {
                var culture = CultureInfo.GetCultureInfo(name);
                CultureInfo.DefaultThreadCurrentCulture = culture;
                CultureInfo.CurrentCulture = culture;
            }

            try
            {
                UseCulture("zh-CN");
                var items = new[]
                {
                    new City(1, "上海", "华东"),   // shàng
                    new City(2, "北京", "华北"),   // běi
                    new City(3, "深圳", "华南"),   // shēn
                    new City(4, "广州", "华南"),   // guǎng
                    new City(5, "İzmir", "Ege"),
                    new City(6, "Ankara", "İç Anadolu"),
                    new City(7, "地名" + Gb18030FourByte, "Ext B-G"),
                    new City(8, "किताब", "भारत"),
                };
                DataGridState<City>? state = null;
                using var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var source = ctx.UseMemo(() => new ListDataSource<City>(items, c => (RowKey)c.Id));
                    var grid = DataGrid(
                        source: source,
                        columns: new FieldDescriptor[]
                        {
                            Column<City>("Name", c => c.Name, width: 220),
                            Column<City>("Region", c => c.Region, width: 160),
                        },
                        rowHeight: 32,
                        showSearch: true).Height(400);
                    return grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };
                });

                H.Check($"{prefix}_Loaded", await Harness.WaitFor(
                    () => state is not null && H.FindText("北京") is not null, maxPasses: 25, perPassMs: 20));
                if (state is null) return;

                H.Check($"{prefix}_Gb18030CellExact",
                    H.FindText("地名" + Gb18030FourByte) is not null);

                state.ToggleSort("Name");
                string[] pinyin = ["北京", "广州", "上海", "深圳"];
                var order = Array.Empty<string>();
                var sorted = await Harness.WaitFor(() =>
                {
                    order = VisualOrder(pinyin);
                    return order.SequenceEqual(pinyin);
                }, maxPasses: 25, perPassMs: 20);
                H.Check($"{prefix}_SortFollowsZhCnCollation", sorted, $"order=[{string.Join(", ", order)}]");

                // The same ascending sort under en-US must follow en-US collation instead. A sort
                // that ignores the current culture (the old one kept whichever culture was current
                // when Comparer.Default was first touched) can't pass both checks.
                UseCulture("en-US");
                var enUs = pinyin.OrderBy(n => n, StringComparer.Create(CultureInfo.GetCultureInfo("en-US"), false)).ToArray();
                H.Check($"{prefix}_EnUsOrderDiffersFromPinyin", !enUs.SequenceEqual(pinyin), $"en-US=[{string.Join(", ", enUs)}]");
                // Let each step load: the grid's page cache keeps pages for an unchanged request,
                // and a culture switch alone isn't part of the request.
                state.ToggleSort("Name"); // descending
                await Harness.Render(150);
                state.ToggleSort("Name"); // none
                await Harness.Render(150);
                state.ToggleSort("Name"); // ascending again, under en-US
                var resorted = await Harness.WaitFor(() =>
                {
                    order = VisualOrder(pinyin);
                    return order.SequenceEqual(enUs);
                }, maxPasses: 75, perPassMs: 20);
                H.Check($"{prefix}_SortFollowsEnUsCollation", resorted,
                    $"order=[{string.Join(", ", order.Select(Describe))}], expected=[{string.Join(", ", enUs.Select(Describe))}], sorts=[{string.Join(", ", state.Sorts.Select(s => $"{s.Field}:{s.Direction}"))}]");

                // Type into the grid's own search box, as a user would.
                var searchBox = H.FindControl<WinUI.TextBox>(_ => true);
                H.Check($"{prefix}_SearchBoxFound", searchBox is not null);
                if (searchBox is null) return;

                UseCulture("tr-TR");
                searchBox.Text = "izm";
                var searched = await Harness.WaitFor(
                    () => VisibleText("İzmir") && !VisibleText("Ankara") && !VisibleText("北京"),
                    maxPasses: 25, perPassMs: 20);
                H.Check($"{prefix}_SearchFollowsTurkishCasing", searched,
                    $"İzmir={VisibleText("İzmir")}, Ankara={VisibleText("Ankara")}");

                searchBox.Text = Gb18030FourByte[..4];
                H.Check($"{prefix}_SearchFindsExtBCharacters", await Harness.WaitFor(
                    () => VisibleText("地名" + Gb18030FourByte) && !VisibleText("İzmir"),
                    maxPasses: 25, perPassMs: 20),
                    $"ExtB={VisibleText("地名" + Gb18030FourByte)}, İzmir={VisibleText("İzmir")}, query={Describe(state.SearchQuery ?? "")}");
                H.Check($"{prefix}_SearchBoxKeepsExtBText",
                    string.Equals(searchBox.Text, Gb18030FourByte[..4], StringComparison.Ordinal), Describe(searchBox.Text));

                // Search as you type in Hindi: the query ends before the vowel sign that follows.
                UseCulture("hi-IN");
                searchBox.Text = "कित";
                H.Check($"{prefix}_SearchFindsPartialHindiQuery", await Harness.WaitFor(
                    () => VisibleText("किताब") && !VisibleText("地名" + Gb18030FourByte),
                    maxPasses: 25, perPassMs: 20),
                    $"किताब={VisibleText("किताब")}, query={Describe(state.SearchQuery ?? "")}");
            }
            finally
            {
                CultureInfo.DefaultThreadCurrentCulture = previousDefault;
                CultureInfo.CurrentCulture = previousCurrent;
            }
        }

        // The texts among `names` currently realized, top to bottom.
        private string[] VisualOrder(string[] names) =>
            H.FindAllControls<WinUI.TextBlock>(t => names.Contains(t.Text)
                    && Ancestors(t).All(n => n is not UIElement u || u.Visibility == Visibility.Visible))
                .Select(t => (t.Text, Y: t.TransformToVisual(null).TransformPoint(default).Y))
                .OrderBy(p => p.Y)
                .Select(p => p.Text)
                .ToArray();

        // Recycled grid rows stay in the tree collapsed, so only count text whose whole
        // ancestor chain is visible.
        private bool VisibleText(string text) =>
            H.FindAllControls<WinUI.TextBlock>(t => t.Text == text)
                .Any(t => Ancestors(t).All(n => n is not UIElement u || u.Visibility == Visibility.Visible));

        private static List<DependencyObject> Ancestors(DependencyObject? node)
        {
            var list = new List<DependencyObject>();
            for (; node is not null; node = VisualTreeHelper.GetParent(node)) list.Add(node);
            return list;
        }

        private static string Describe(string s) =>
            $"len={s.Length} [{string.Join(" ", s.Select(c => ((int)c).ToString("X4")))}]";
    }

    private static string GetRichEditText(WinUI.RichEditBox box)
    {
        box.Document.GetText(TextGetOptions.None, out var text);
        if (string.IsNullOrEmpty(text)) return "";
        return text[^1] == '\r' ? text[..^1] : text;
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindDescendant<T>(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }
}
