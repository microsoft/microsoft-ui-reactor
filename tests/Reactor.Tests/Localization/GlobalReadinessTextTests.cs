using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Microsoft.UI.Reactor.Cli.Check;
using Microsoft.UI.Reactor.Cli.Loc;
using Microsoft.UI.Reactor.Controls;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.Internal;
using Microsoft.UI.Reactor.Data;
using Microsoft.UI.Reactor.Data.Providers;
using Microsoft.UI.Reactor.Hosting.Persistence;
using Microsoft.UI.Reactor.Localization;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Localization;

/// <summary>
/// Global Readiness: user text in any script, including GB18030 4-byte characters and
/// CJK Extension B-G, survives every Reactor text path, and search and sort follow the
/// user's culture. The live-control half (TextBox, RichEditBox, TextBlock,
/// AutoSuggestBox, FlowDirection, DataGrid) is the GlobalReadinessText selftest.
/// </summary>
[Collection("PersistenceEtw")]
public class GlobalReadinessTextTests : IDisposable
{
    // GB18030-2022 4-byte characters (all outside the BMP, so surrogate pairs in UTF-16)
    // from CJK Extension B through G, plus BMP CJK and a precomposed/decomposed pair.
    internal const string ExtB = "\U00020000\U0002A6D6";   // 𠀀 𪛖
    internal const string ExtC = "\U0002A700";             // 𪜀
    internal const string ExtD = "\U0002B740";             // 𫝀
    internal const string ExtE = "\U0002B820";             // 𫠠
    internal const string ExtF = "\U0002CEB0";             // 𬺰
    internal const string ExtG = "\U00030000";             // 𰀀
    internal const string AllExt = ExtB + ExtC + ExtD + ExtE + ExtF + ExtG;
    internal const string Mixed =
        "中文 " + AllExt + " العربية עברית हिन्दी ไทย 한국어 日本語 e\u0301 👩‍💻";

    private readonly string _tempDir = Path.Join(Path.GetTempPath(), $"reactor-gr-{Guid.NewGuid():N}");

    public GlobalReadinessTextTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); }
        catch (IOException) { /* best effort: a locked temp file is cleaned up by the OS later */ }
    }

    private static void AssertWellFormedUtf16(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]))
            {
                Assert.True(i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]), $"lone high surrogate at {i}");
                i++;
            }
            else
            {
                Assert.False(char.IsLowSurrogate(s[i]), $"lone low surrogate at {i}");
            }
        }
    }

    private static T WithCulture<T>(string name, Func<T> body)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        try { return body(); }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void Samples_Are_Supplementary_And_Gb18030_Four_Byte()
    {
        var gb18030 = CodePagesEncodingProvider.Instance.GetEncoding(54936)!;
        foreach (var rune in AllExt.EnumerateRunes())
        {
            Assert.True(rune.Value > 0xFFFF);
            Assert.Equal(4, gb18030.GetByteCount(rune.ToString()));
        }
        Assert.Equal(Mixed, gb18030.GetString(gb18030.GetBytes(Mixed)));
    }

    // ── Truncation never splits a character ─────────────────────────

    [Fact]
    public void TextElements_Truncate_Keeps_Surrogate_Pairs_And_Combining_Marks_Whole()
    {
        Assert.Equal("ab", TextElements.Truncate("ab" + ExtB, 3));
        Assert.Equal("ab" + ExtB[..2], TextElements.Truncate("ab" + ExtB, 4));
        Assert.Equal("ca", TextElements.Truncate("cae\u0301", 3));
        Assert.Equal("cae\u0301", TextElements.Truncate("cae\u0301", 4));
        Assert.Equal("", TextElements.Truncate(ExtG, 1));
        Assert.Equal("abc", TextElements.Truncate("abc", 10));
    }

    [Fact]
    public void TextElements_SnapCaret_Moves_Out_Of_A_Pair()
    {
        var s = "a" + ExtB;
        Assert.Equal(1, TextElements.SnapCaret(s, 2));
        Assert.Equal(3, TextElements.SnapCaret(s, 3));
        Assert.Equal(s.Length, TextElements.SnapCaret(s, 99));
        Assert.Equal(0, TextElements.SnapCaret(s, -1));
    }

    [Fact]
    public void MaxLength_Does_Not_Split_A_Surrogate_Pair_Or_Combining_Sequence()
    {
        var pair = InputFormatter.MaxLength(3).Format("ab" + ExtB, 4);
        Assert.Equal("ab", pair.Output);
        Assert.Equal(2, pair.CursorPos);

        var combining = InputFormatter.MaxLength(3).Format("cae\u0301", 4).Output;
        Assert.Equal("ca", combining);

        // "中文 " + ExtB + ExtC + ExtD is 11 code units; 10 cuts inside ExtD.
        Assert.Equal("中文 " + ExtB + ExtC, InputFormatter.MaxLength(10).Format(Mixed, 0).Output);
    }

    [Fact]
    public void AllowOnly_And_DenyOnly_Keep_Or_Drop_A_Pair_As_A_Whole()
    {
        var denied = InputFormatter.DenyOnly("[0-9]").Format("1" + ExtB + "2中", 7);
        Assert.Equal(ExtB + "中", denied.Output);
        Assert.Equal(denied.Output.Length, denied.CursorPos);

        var allowed = InputFormatter.AllowOnly(@"[^\x00-\x7F]").Format("a" + ExtG + "b", 4);
        Assert.Equal(ExtG, allowed.Output);
        AssertWellFormedUtf16(allowed.Output);
    }

    [Fact]
    public void Anchored_Filters_Give_Pairs_The_Per_Code_Unit_Verdict()
    {
        // Each half matches ^[^<>]$ on its own, as the old per-char filter tested it.
        Assert.Equal("a" + ExtB, InputFormatter.AllowOnly("^[^<>]$").Format("a<" + ExtB, 0).Output);
        Assert.Equal("a", InputFormatter.DenyOnly(@"^[\uD800-\uDFFF]$").Format("a" + ExtB, 0).Output);
    }

    [Fact]
    public void A_Pair_Matches_Only_When_Both_Halves_Do()
    {
        // 😀 and 😃 share a high surrogate; a class written with 😀 must not admit 😃.
        Assert.Equal("😀", InputFormatter.AllowOnly("[😀]").Format("😀😃", 0).Output);
        Assert.Equal("😃", InputFormatter.DenyOnly("[😀]").Format("😀😃", 0).Output);
        // A pattern that matches the whole pair as one span keeps it too.
        Assert.Equal(ExtB[..2], InputFormatter.AllowOnly(@"\uD840\uDC00").Format("x" + ExtB, 0).Output);
        // ...even when an earlier alternative matches only the first half.
        Assert.Equal("😀", InputFormatter.AllowOnly(@"\uD83D|😀").Format("😀😃", 0).Output);
        Assert.Equal("😃", InputFormatter.DenyOnly(@"\uD83D|😀").Format("😀😃", 0).Output);
        // ...and when an extended-mode pattern ends in a comment.
        Assert.Equal("😀", InputFormatter.AllowOnly("(?x) \\uD83D | 😀  # grinning face").Format("😀😃", 0).Output);
    }

    [Fact]
    public void Filter_Caret_Counts_Only_Kept_Text_Before_It()
    {
        var ascii = InputFormatter.AllowOnly(@"\d").Format("a1b2c3", 4);
        Assert.Equal("123", ascii.Output);
        Assert.Equal(2, ascii.CursorPos);

        // Caret after a kept pair, before the end.
        Assert.Equal(2, InputFormatter.DenyOnly("[0-9]").Format("1" + ExtG + "2x", 3).CursorPos);
        // Caret inside a kept pair moves to before it.
        Assert.Equal(0, InputFormatter.AllowOnly(@"[^\x00-\x7F]").Format("a" + ExtG + "b", 2).CursorPos);
    }

    [Fact]
    public void Casing_Formatters_Follow_The_Current_Culture()
    {
        Assert.Equal("İSTANBUL", WithCulture("tr-TR", () => InputFormatter.UpperCase.Format("istanbul", 0).Output));
        Assert.Equal("ıi", WithCulture("tr-TR", () => InputFormatter.LowerCase.Format("Iİ", 0).Output));
        Assert.Equal("İstanbul", WithCulture("tr-TR", () => InputFormatter.TitleCase.Format("istanbul", 0).Output));
        Assert.Equal("ISTANBUL", WithCulture("en-US", () => InputFormatter.UpperCase.Format("istanbul", 0).Output));
        Assert.Equal(Mixed.ToUpper(CultureInfo.GetCultureInfo("zh-CN")),
            WithCulture("zh-CN", () => InputFormatter.UpperCase.Format(Mixed, 0).Output));
    }

    [Fact]
    public void Formatters_Leave_Non_Latin_Text_Untouched()
    {
        foreach (var f in new[] { InputFormatter.TrimWhitespace, InputFormatter.UpperCase, InputFormatter.LowerCase, InputFormatter.MaxLength(500) })
        {
            var result = WithCulture("zh-CN", () => f.Format(AllExt, AllExt.Length));
            Assert.Equal(AllExt, result.Output);
            Assert.Equal(AllExt.Length, result.CursorPos);
        }
    }

    // ── Culture-aware search and sort ────────────────────────────────

    [Fact]
    public void Contains_Matches_Canonically_Equivalent_Text()
    {
        Assert.True(CultureTextComparison.Contains("Cafe\u0301", "Café", CultureInfo.GetCultureInfo("fr-FR")));
        Assert.False("Cafe\u0301".Contains("Café", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Contains_Uses_The_Cultures_Case_Rules()
    {
        var tr = CultureInfo.GetCultureInfo("tr-TR");
        Assert.True(CultureTextComparison.Contains("İSTANBUL", "istanbul", tr));
        Assert.False("İSTANBUL".Contains("istanbul", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Contains_Finds_Supplementary_Characters()
    {
        var zh = CultureInfo.GetCultureInfo("zh-CN");
        Assert.True(CultureTextComparison.Contains("地名" + ExtB + "村", ExtB, zh));
        Assert.True(CultureTextComparison.StartsWith(ExtG + "abc", ExtG, zh));
        Assert.True(CultureTextComparison.EndsWith("abc" + ExtE, ExtE, zh));
        Assert.False(CultureTextComparison.Contains("地名" + ExtC, ExtD, zh));
    }

    // Search-as-you-type: the query usually ends before the vowel sign or tone mark that
    // follows in the data, which a culture match alone never finds.
    [Theory]
    [InlineData("hi-IN", "किताब", "कित")]
    [InlineData("hi-IN", "किताब", "क")]
    [InlineData("th-TH", "ก่า", "ก")]
    [InlineData("en-US", "Café", "caf")]
    public void Contains_Finds_Partial_Queries_That_End_Before_A_Combining_Mark(string culture, string source, string query)
    {
        var ci = CultureInfo.GetCultureInfo(culture);
        Assert.True(CultureTextComparison.Contains(source, query, ci));
        Assert.True(CultureTextComparison.StartsWith(source, query, ci));
    }

    [Fact]
    public void Composed_And_Decomposed_Spellings_Give_The_Same_Result()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        foreach (var source in new[] { "Café", "Cafe\u0301" })
        {
            Assert.True(CultureTextComparison.Contains(source, "CAFÉ", en), source);
            Assert.True(CultureTextComparison.Contains(source, "CAFE\u0301", en), source);
            Assert.False(CultureTextComparison.Contains(source, "CAFE", en), source);
        }
    }

    [Theory]
    [InlineData("किताब", true)]          // Devanagari vowel signs (Mc/Mn)
    [InlineData("ก่า", true)]             // Thai tone mark (Mn)
    [InlineData("Cafe\u0301", true)]      // combining acute (Mn)
    [InlineData("👩‍💻", true)]             // ZWJ sequence (Cf)
    [InlineData("👍🏽", true)]              // skin-tone modifier
    [InlineData("co\u00ADop", true)]      // soft hyphen (Cf, below U+0300)
    [InlineData("\u0958र", true)]          // composition exclusion, NFC decomposes it
    [InlineData("Department 7", false)]
    [InlineData("中文 \U00020000 İzmir", false)]
    [InlineData("مرحبا", false)]
    public void Partial_Fallback_Runs_Only_For_Text_With_Joining_Code_Points(string source, bool joining) =>
        Assert.Equal(joining, CultureTextComparison.HasJoiningCodePoint(source));

    [Fact]
    public void Search_Over_Plain_Text_Does_Not_Allocate()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        string[] cells = ["Department 7", "Emp-000123", "中文 汉字", "İzmir", "مرحبا"];
        foreach (var cell in cells) CultureTextComparison.Contains(cell, "zzz", en);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            foreach (var cell in cells)
                Assert.False(CultureTextComparison.Contains(cell, "zzz", en));
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Partial_Query_Inside_An_Emoji_Sequence_Still_Matches()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        Assert.True(CultureTextComparison.Contains("dev 👩‍💻", "👩", en));
        Assert.True(CultureTextComparison.Contains("ok 👍🏽", "👍", en));
    }

    [Fact]
    public void Canonically_Equivalent_Spellings_Reach_The_Same_Partial_Verdict()
    {
        // U+0958 is excluded from NFC composition, so it normalizes to U+0915 U+093C.
        var hi = CultureInfo.GetCultureInfo("hi-IN");
        var precomposed = CultureTextComparison.Contains("\u0958र", "\u0915", hi);
        var decomposed = CultureTextComparison.Contains("\u0915\u093Cर", "\u0915", hi);
        Assert.True(decomposed);
        Assert.Equal(decomposed, precomposed);
    }

    [Fact]
    public async Task ListDataSource_Range_Filters_Use_The_Query_Culture()
    {
        var source = new ListDataSource<City>(Cities, c => (RowKey)c.Id);
        var ct = TestContext.Current.CancellationToken;
        var previous = CultureInfo.CurrentCulture;
        try
        {
            // The thread culture is en-US (Han by code point); the query asks for zh-CN (pinyin).
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var page = await source.GetPageAsync(new DataRequest
            {
                Filters = [new FilterDescriptor("Name", FilterOperator.GreaterThan, "北京")],
                Culture = CultureInfo.GetCultureInfo("zh-CN"),
            }, ct);
            // After běi in pinyin: guǎng, shàng, shēn.
            Assert.Equal(new[] { "广州", "上海", "深圳" }, page.Items.Select(c => c.Name).Order(StringComparer.Create(CultureInfo.GetCultureInfo("zh-CN"), false)));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public async Task ListDataSource_Pages_Of_One_Query_Keep_One_Culture()
    {
        var source = new ListDataSource<City>(Cities, c => (RowKey)c.Id);
        var zh = CultureInfo.GetCultureInfo("zh-CN");
        var request = new DataRequest { Sort = [new SortDescriptor("Name")], PageSize = 2, Culture = zh };
        var ct = TestContext.Current.CancellationToken;
        var enUs = Pinyin.OrderBy(n => n, StringComparer.Create(CultureInfo.GetCultureInfo("en-US"), false)).ToArray();

        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = zh;
            var first = await source.GetPageAsync(request, ct);
            // The app switches culture, and another consumer of the same source starts its own
            // query, while the first query is still paging.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var other = await source.GetPageAsync(request with { Culture = null, PageSize = 10 }, ct);
            var second = await source.GetPageAsync(request with { ContinuationToken = first.ContinuationToken }, ct);

            Assert.Equal(Pinyin, first.Items.Concat(second.Items).Select(c => c.Name));
            Assert.Equal(enUs, other.Items.Select(c => c.Name));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public async Task Page_Cache_Reloads_An_Evicted_First_Block_In_The_Query_Culture()
    {
        var source = new ListDataSource<City>(Cities, c => (RowKey)c.Id);
        var cache = new DataPageCache<City>(source, blockSize: 2, maxBlocks: 1);
        var ct = TestContext.Current.CancellationToken;

        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
            cache.SetState(new DataRequest { Sort = [new SortDescriptor("Name")], Culture = CultureInfo.CurrentCulture });
            await cache.GetBlockAsync(0, ct);
            var block1 = await cache.GetBlockAsync(1, ct); // evicts block 0

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var block0 = await cache.GetBlockAsync(0, ct); // refetched after the switch

            Assert.Equal(Pinyin, block0.Items.Concat(block1.Items).Select(c => c.Name));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void Turkish_Dotted_And_Dotless_I_Stay_Distinct()
    {
        var tr = CultureInfo.GetCultureInfo("tr-TR");
        Assert.False(CultureTextComparison.Contains("İ", "ı", tr));
        Assert.False(CultureTextComparison.StartsWith("İ", "ı", tr));
        Assert.False(CultureTextComparison.EndsWith("İ", "ı", tr));
        Assert.False(CultureTextComparison.Contains("İzmir", "ız", tr));
        Assert.True(CultureTextComparison.Contains("İzmir", "iz", tr));
    }

    [Fact]
    public void Partial_Query_Fallback_Keeps_The_Cultures_Case_Rules()
    {
        var tr = CultureInfo.GetCultureInfo("tr-TR");
        Assert.False(CultureTextComparison.Contains("ISPARTA", "i", tr));
        Assert.True(CultureTextComparison.Contains("ISPARTA", "ı", tr));
        // Outside Turkish, dotless ı is its own letter, not a lowercase I.
        var en = CultureInfo.GetCultureInfo("en-US");
        Assert.False(CultureTextComparison.Contains("ISPARTA", "ı", en));
        Assert.False(CultureTextComparison.StartsWith("ISPARTA", "ı", en));
        Assert.False(CultureTextComparison.EndsWith("TAI", "aı", en));
    }

    private record City(int Id, string Name);

    private static readonly City[] Cities =
    [
        new(1, "上海"), // shàng
        new(2, "北京"), // běi
        new(3, "深圳"), // shēn
        new(4, "广州"), // guǎng
    ];

    private static readonly string[] Pinyin = ["北京", "广州", "上海", "深圳"];

    // A sort that ignores the current culture can't pass both: the old sorts used
    // System.Collections.Comparer.Default, which keeps whichever culture was current when it
    // was first touched, so it sorts the same under en-US and zh-CN. en-US's order comes
    // from its own comparer, and must differ from pinyin for the check to mean anything.
    private static async Task AssertSortFollowsCulture(Func<Task<IEnumerable<string>>> sort)
    {
        var enUs = Pinyin.OrderBy(n => n, StringComparer.Create(CultureInfo.GetCultureInfo("en-US"), false)).ToArray();
        Assert.NotEqual(Pinyin, enUs);

        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
            Assert.Equal(Pinyin, await sort());
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal(enUs, await sort());
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public Task ListDataSource_Sorts_By_The_Current_Culture()
    {
        var source = new ListDataSource<City>(Cities, c => (RowKey)c.Id);
        var request = new DataRequest { Sort = [new SortDescriptor("Name")] };
        return AssertSortFollowsCulture(async () =>
            (await source.GetPageAsync(request, TestContext.Current.CancellationToken)).Items.Select(c => c.Name));
    }

    [Fact]
    public async Task ListDataSource_Search_And_Filters_Follow_The_Current_Culture()
    {
        var items = new[] { new City(1, "İzmir"), new City(2, "Cafe\u0301 " + ExtB), new City(3, "Ankara") };
        var source = new ListDataSource<City>(items, c => (RowKey)c.Id);
        var ct = TestContext.Current.CancellationToken;

        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var search = await source.GetPageAsync(new DataRequest { SearchQuery = "izm" }, ct);
            Assert.Equal(new[] { 1 }, search.Items.Select(c => c.Id));

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var contains = await source.GetPageAsync(new DataRequest
            {
                Filters = [new FilterDescriptor("Name", FilterOperator.Contains, "café")],
            }, ct);
            Assert.Equal(new[] { 2 }, contains.Items.Select(c => c.Id));

            var endsWith = await source.GetPageAsync(new DataRequest
            {
                Filters = [new FilterDescriptor("Name", FilterOperator.EndsWith, ExtB)],
            }, ct);
            Assert.Equal(new[] { 2 }, endsWith.Items.Select(c => c.Id));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    // A source without server sort/filter makes DataGridState sort and filter itself.
    private sealed class ClientOnlySource(params City[] items) : IDataSource<City>
    {
        public DataSourceCapabilities Capabilities => DataSourceCapabilities.None;
        public RowKey GetRowKey(City item) => (RowKey)item.Id;
        public Task<DataPage<City>> GetPageAsync(DataRequest request, CancellationToken ct = default) =>
            Task.FromResult(new DataPage<City>(items, TotalCount: items.Length));
    }

    private sealed class RecordingSource(IDataSource<City> inner) : IDataSource<City>
    {
        public List<DataRequest> Requests { get; } = [];
        public DataSourceCapabilities Capabilities => inner.Capabilities;
        public RowKey GetRowKey(City item) => inner.GetRowKey(item);
        public Task<DataPage<City>> GetPageAsync(DataRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            return inner.GetPageAsync(request, ct);
        }
    }

    [Fact]
    public async Task DataGrid_Stamps_Its_Query_With_The_Current_Culture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
            var source = new RecordingSource(new ListDataSource<City>(Cities, c => (RowKey)c.Id));
            var state = new DataGridState<City>(source, CityColumns, SelectionMode.None);
            state.ToggleSort("Name");
            await state.LoadDataAsync(TestContext.Current.CancellationToken);

            Assert.NotEmpty(source.Requests);
            Assert.All(source.Requests, r => Assert.Equal("zh-CN", r.Culture?.Name));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    private static readonly FieldDescriptor[] CityColumns =
    [
        new() { Name = "Name", FieldType = typeof(string), GetValue = o => ((City)o).Name },
    ];

    [Fact]
    public Task DataGrid_Client_Sort_Follows_The_Current_Culture() =>
        AssertSortFollowsCulture(async () =>
        {
            var sorted = new DataGridState<City>(new ClientOnlySource(Cities), CityColumns, SelectionMode.None);
            sorted.ToggleSort("Name");
            await sorted.LoadDataAsync(TestContext.Current.CancellationToken);
            return sorted.LoadedItems.Select(c => c.Name);
        });

    // A source whose fetch switches the culture, as a language change landing while the
    // fetch is in flight would.
    private sealed class CultureSwitchingSource(CultureInfo switchTo, params City[] items) : IDataSource<City>
    {
        public DataSourceCapabilities Capabilities => DataSourceCapabilities.None;
        public RowKey GetRowKey(City item) => (RowKey)item.Id;
        public Task<DataPage<City>> GetPageAsync(DataRequest request, CancellationToken ct = default)
        {
            CultureInfo.CurrentCulture = switchTo;
            return Task.FromResult(new DataPage<City>(items, TotalCount: items.Length));
        }
    }

    [Fact]
    public async Task DataGrid_Client_Fallback_Keeps_The_Query_Culture_Across_A_Switch()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var en = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var filtered = new DataGridState<City>(
                new CultureSwitchingSource(en, new City(1, "İzmir"), new City(2, "Ankara")),
                CityColumns, SelectionMode.None);
            filtered.SetFilter(new FilterDescriptor("Name", FilterOperator.Contains, "izm"));
            await filtered.LoadDataAsync(TestContext.Current.CancellationToken);
            Assert.Equal(new[] { 1 }, filtered.LoadedItems.Select(c => c.Id));

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
            var sorted = new DataGridState<City>(new CultureSwitchingSource(en, Cities), CityColumns, SelectionMode.None);
            sorted.ToggleSort("Name");
            await sorted.LoadDataAsync(TestContext.Current.CancellationToken);
            Assert.Equal(Pinyin, sorted.LoadedItems.Select(c => c.Name));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public async Task DataGrid_Client_Filter_Follows_The_Current_Culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try
        {
            var filtered = new DataGridState<City>(
                new ClientOnlySource(new City(1, "İzmir"), new City(2, "Ankara"), new City(3, "किताब")),
                CityColumns, SelectionMode.None);
            filtered.SetFilter(new FilterDescriptor("Name", FilterOperator.Contains, "izm"));
            await filtered.LoadDataAsync(TestContext.Current.CancellationToken);
            Assert.Equal(new[] { 1 }, filtered.LoadedItems.Select(c => c.Id));

            filtered.SetFilter(new FilterDescriptor("Name", FilterOperator.Contains, "कित"));
            await filtered.LoadDataAsync(TestContext.Current.CancellationToken);
            Assert.Equal(new[] { 3 }, filtered.LoadedItems.Select(c => c.Id));

            // Composed and decomposed spellings give the same result, and Turkish ı doesn't
            // match İ.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var cafes = new DataGridState<City>(
                new ClientOnlySource(new City(1, "Café"), new City(2, "Cafe\u0301"), new City(3, "Cab")),
                CityColumns, SelectionMode.None);
            cafes.SetFilter(new FilterDescriptor("Name", FilterOperator.Contains, "CAFÉ"));
            await cafes.LoadDataAsync(TestContext.Current.CancellationToken);
            Assert.Equal(new[] { 1, 2 }, cafes.LoadedItems.Select(c => c.Id));
            cafes.SetFilter(new FilterDescriptor("Name", FilterOperator.Contains, "CAFE"));
            await cafes.LoadDataAsync(TestContext.Current.CancellationToken);
            Assert.Empty(cafes.LoadedItems);

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            filtered.SetFilter(new FilterDescriptor("Name", FilterOperator.Contains, "ı"));
            await filtered.LoadDataAsync(TestContext.Current.CancellationToken);
            Assert.DoesNotContain(1, filtered.LoadedItems.Select(c => c.Id));

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var istanbul = new DataGridState<City>(
                new ClientOnlySource(new City(1, "ISTANBUL")), CityColumns, SelectionMode.None);
            istanbul.SetFilter(new FilterDescriptor("Name", FilterOperator.Contains, "ı"));
            await istanbul.LoadDataAsync(TestContext.Current.CancellationToken);
            Assert.Empty(istanbul.LoadedItems);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    // ── Bidi ────────────────────────────────────────────────────────

    [Theory]
    [InlineData("ar-SA", true)]
    [InlineData("ckb-IQ", true)]
    [InlineData("pa-Arab-PK", true)]
    [InlineData("az-Arab", true)]
    [InlineData("iw", true)]
    [InlineData("ha-Latn-NG", false)]
    [InlineData("sd-Deva-IN", false)]
    [InlineData("ku-Latn-TR", false)]
    [InlineData("ku-Arab-IQ", true)]
    [InlineData("ku", false)]
    [InlineData("ha", false)]
    [InlineData("uz-Arab-AF", true)]
    [InlineData("pa-PK", true)]
    [InlineData("uz-AF", true)]
    [InlineData("az-IR", true)]
    [InlineData("pa-IN", false)]
    [InlineData("sd-IN", false)]
    [InlineData("sd-PK", true)]
    [InlineData("ha-CM", true)]
    [InlineData("ha-SD", true)]
    [InlineData("ha-NG", false)]
    [InlineData("ku-LB", true)]
    [InlineData("kk-CN", true)]
    [InlineData("kk-KZ", false)]
    [InlineData("ug-KZ", false)]
    [InlineData("ug-CN", true)]
    [InlineData("ur-Aran-PK", true)]
    [InlineData("syr-Syre", true)]
    [InlineData("arc-Armi", true)]
    [InlineData("arc-Palm", true)]
    [InlineData("wo-Gara-SN", true)]
    [InlineData("xsd-Sidt", true)]
    [InlineData("pal-Phlv", true)]
    [InlineData("ms-zmi-Arab", true)]
    [InlineData("ar-arz-EG", true)]
    [InlineData("zh-yue-Hant-HK", false)]
    [InlineData("zh-yue", false)]
    [InlineData("zh-Hans-CN", false)]
    [InlineData("en_US", false)]
    [InlineData("", false)]
    public void RtlHelper_Honours_Script_Subtags(string locale, bool rtl) =>
        Assert.Equal(rtl, RtlHelper.IsRtlLocale(locale));

    // ── UIA name, tray and thumbnail tips ───────────────────────────

    [Fact]
    public void Default_Automation_Name_Cut_Keeps_Characters_Whole()
    {
        var caption = new string('x', 99) + ExtB;
        var name = AccessibilityApplier.DefaultAutomationNameFromCaption(caption)!;
        Assert.Equal(new string('x', 99), name);
        AssertWellFormedUtf16(name);
    }

    // ── mur loc: .resw and source round-trips ───────────────────────

    private static KeyedLocString Entry(string key, string value, string file = "App.cs") => new()
    {
        ReswFileName = "Main",
        Key = key,
        Value = value,
        Source = new LocalizableString
        {
            FilePath = file, ClassName = "Main", Context = "TextBlock", Value = value, SpanStart = 0, SpanLength = 0,
        },
    };

    [Fact]
    public void Resw_Write_Then_Read_Round_Trips_Every_Script_As_Utf8()
    {
        ReswWriter.Write(_tempDir, [Entry("Mixed", Mixed), Entry("Rtl", "أنا اختبار إدخال النص في لغات مختلفة 01 لأحد منتجات Microsoft")]);

        var path = Path.Join(_tempDir, "Main.resw");
        var loaded = ReswWriter.LoadExisting(_tempDir);
        Assert.Equal(Mixed, loaded[("Main", "Mixed")]);
        Assert.Equal(Mixed, ReswReader.ParseReswFile(path).Single(e => e.Key == "Mixed").Value);

        var bytes = File.ReadAllBytes(path);
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        var text = strict.GetString(bytes);
        Assert.Contains(AllExt, text, StringComparison.Ordinal);
        Assert.Contains("encoding=\"utf-8\"", text, StringComparison.OrdinalIgnoreCase);

        // Appending to the file keeps what was already there.
        ReswWriter.Write(_tempDir, [Entry("Second", ExtG)]);
        loaded = ReswWriter.LoadExisting(_tempDir);
        Assert.Equal(Mixed, loaded[("Main", "Mixed")]);
        Assert.Equal(ExtG, loaded[("Main", "Second")]);
    }

    [Fact]
    public void XmlSafe_Keeps_Supplementary_Characters()
    {
        Assert.Equal(Mixed, ReswWriter.XmlSafe(Mixed));
    }

    [Fact]
    public void Loc_Extract_And_Rewrite_Keep_Gb18030_Text_And_The_Files_Bom()
    {
        var file = Path.Join(_tempDir, "GreetingPage.cs");
        var source = "using static Microsoft.UI.Reactor.Factories;\nclass GreetingPage : Component\n{\n    public override Element Render()\n    {\n        return TextBlock(\"欢迎 " + AllExt + "\");\n    }\n}\n";
        File.WriteAllText(file, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var read = SourceFileText.Read(file);
        var extracted = LocalizableStringScanner.Scan(read, file);
        Assert.Equal("欢迎 " + AllExt, Assert.Single(extracted).Value);

        var keyed = KeyNamer.AssignKeys(extracted);
        AssertWellFormedUtf16(keyed[0].Key);
        ReswWriter.Write(_tempDir, keyed);
        Assert.Equal("欢迎 " + AllExt, ReswWriter.LoadExisting(_tempDir).Values.Single());

        Assert.Equal(1, SourceRewriter.Rewrite(keyed));
        var bytes = File.ReadAllBytes(file);
        Assert.True(bytes is [0xEF, 0xBB, 0xBF, ..], "BOM was dropped");
        Assert.DoesNotContain(AllExt, Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void Loc_Source_Without_Bom_Stays_Without_Bom()
    {
        var file = Path.Join(_tempDir, "Plain.cs");
        File.WriteAllText(file, "// " + Mixed, new UTF8Encoding(false));
        var text = SourceFileText.Read(file, out var encoding);
        SourceFileText.Write(file, text, encoding);
        Assert.Equal(new UTF8Encoding(false).GetBytes("// " + Mixed), File.ReadAllBytes(file));
    }

    [Fact]
    public void Loc_Refuses_Source_In_A_Legacy_Code_Page_Instead_Of_Corrupting_It()
    {
        var file = Path.Join(_tempDir, "Gbk.cs");
        var gbk = CodePagesEncodingProvider.Instance.GetEncoding(936)!;
        File.WriteAllBytes(file, gbk.GetBytes("var s = \"中文\";"));
        Assert.Throws<SourceFileText.NotUtf8Exception>(() => SourceFileText.Read(file));
    }

    [Fact]
    public void Loc_Reads_Utf16_Source_With_A_Bom()
    {
        var file = Path.Join(_tempDir, "Utf16.cs");
        File.WriteAllText(file, Mixed, Encoding.Unicode);
        Assert.Equal(Mixed, SourceFileText.Read(file, out var encoding));
        Assert.Equal(1200, encoding.CodePage);
    }

    // ── mur check trace and telemetry cuts ──────────────────────────

    [Fact]
    public void Mur_Check_Trace_And_Telemetry_Cuts_Keep_Pairs_Whole()
    {
        var trace = TraceWriter.CutMessage(new string('x', TraceWriter.MaxMessageChars - 1) + ExtB);
        Assert.Equal(TraceWriter.MaxMessageChars - 1, trace.Length);
        AssertWellFormedUtf16(trace);
        // A letter whose combining mark falls past the limit is dropped with it.
        Assert.Equal(TraceWriter.MaxMessageChars - 1,
            TraceWriter.CutMessage(new string('x', TraceWriter.MaxMessageChars - 1) + "e\u0301").Length);

        // 'x' * 253 is 253 UTF-8 bytes; the pair is 4 more, so the budget cuts inside it.
        var telemetry = Telemetry.Truncate(new string('x', Telemetry.MaxFieldBytes - 3) + ExtB);
        AssertWellFormedUtf16(telemetry);
        Assert.True(Encoding.UTF8.GetByteCount(telemetry) <= Telemetry.MaxFieldBytes);
    }

    // ── Persistence ─────────────────────────────────────────────────

    [Fact]
    public void JsonFileStore_Round_Trips_Non_Ascii_Ids_And_Payloads()
    {
        var path = Path.Join(_tempDir, "state.json");
        var payload = Encoding.UTF8.GetBytes(Mixed);
        var id = "窗口-" + ExtB;

        new JsonFileStore(path).Write(id, payload);

        Assert.True(new JsonFileStore(path).TryRead(id, out var read));
        Assert.Equal(Mixed, Encoding.UTF8.GetString(read!));
        Assert.Contains(id, new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)), StringComparison.Ordinal);
    }
}

// mur loc extract writes to the console, so it runs in the console collection.
[Collection("ConsoleTests")]
public class GlobalReadinessLocExtractTests : IDisposable
{
    private readonly string _dir = Path.Join(Path.GetTempPath(), $"reactor-gr-extract-{Guid.NewGuid():N}");

    public GlobalReadinessLocExtractTests() => Directory.CreateDirectory(Path.Join(_dir, "src"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { /* best effort: a locked temp file is cleaned up by the OS later */ }
    }

    [Fact]
    public void Extract_Fails_And_Leaves_A_Legacy_Code_Page_File_Untouched()
    {
        var src = Path.Join(_dir, "src");
        File.WriteAllText(Path.Join(src, "Ok.cs"),
            "using static Microsoft.UI.Reactor.Factories;\nclass OkPage : Component\n{\n    public override Element Render()\n    {\n        return TextBlock(\"欢迎\");\n    }\n}\n",
            new UTF8Encoding(false));
        var gbkPath = Path.Join(src, "Gbk.cs");
        var gbkBytes = CodePagesEncodingProvider.Instance.GetEncoding(936)!.GetBytes(
            "using static Microsoft.UI.Reactor.Factories;\nclass GbkPage : Component\n{\n    public override Element Render()\n    {\n        return TextBlock(\"中文\");\n    }\n}\n");
        File.WriteAllBytes(gbkPath, gbkBytes);

        var originalOut = Console.Out;
        var originalErr = Console.Error;
        using var err = new StringWriter();
        int code;
        try
        {
            Console.SetOut(TextWriter.Null);
            Console.SetError(err);
            code = ExtractCommand.Run(["--source", src, "--output", Path.Join(_dir, "Strings", "en-US"), "--rewrite"]);
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalErr);
        }

        Assert.Equal(1, code);
        Assert.Contains("not valid UTF-8", err.ToString(), StringComparison.Ordinal);
        // The rewrite ran (the UTF-8 file now reads its string from Loc) but skipped the GBK file.
        Assert.Contains("Loc.", File.ReadAllText(Path.Join(src, "Ok.cs")), StringComparison.Ordinal);
        Assert.Equal(gbkBytes, File.ReadAllBytes(gbkPath));
        Assert.Equal("欢迎", ReswWriter.LoadExisting(Path.Join(_dir, "Strings", "en-US")).Values.Single());
    }
}
