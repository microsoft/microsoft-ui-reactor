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
        catch (IOException) { }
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

        var mixed = InputFormatter.MaxLength(11).Format(Mixed, 0).Output;
        AssertWellFormedUtf16(mixed);
        Assert.StartsWith(mixed, Mixed, StringComparison.Ordinal);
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
    public void AllowOnly_Caret_Counts_Only_Kept_Text_Before_It()
    {
        var result = InputFormatter.AllowOnly(@"\d").Format("a1b2c3", 4);
        Assert.Equal("123", result.Output);
        Assert.Equal(2, result.CursorPos);
    }

    [Fact]
    public void Casing_Formatters_Follow_The_Current_Culture()
    {
        Assert.Equal("İSTANBUL", WithCulture("tr-TR", () => InputFormatter.UpperCase.Format("istanbul", 0).Output));
        Assert.Equal("ıi", WithCulture("tr-TR", () => InputFormatter.LowerCase.Format("Iİ", 0).Output));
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

    private record City(int Id, string Name);

    private static readonly City[] Cities =
    [
        new(1, "上海"), // shàng
        new(2, "北京"), // běi
        new(3, "深圳"), // shēn
        new(4, "广州"), // guǎng
    ];

    [Fact]
    public async Task ListDataSource_Sorts_Chinese_By_The_Current_Culture()
    {
        var source = new ListDataSource<City>(Cities, c => (RowKey)c.Id);
        var request = new DataRequest { Sort = [new SortDescriptor("Name")] };

        var previous = CultureInfo.CurrentCulture;
        // The old sort used System.Collections.Comparer.Default, which keeps the culture that
        // was current when it was first touched. Touch it under en-US so a regression to it
        // sorts by en-US rules (Han by code point), not pinyin.
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        _ = global::System.Collections.Comparer.Default;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
        try
        {
            var page = await source.GetPageAsync(request, TestContext.Current.CancellationToken);
            Assert.Equal(new[] { "北京", "广州", "上海", "深圳" }, page.Items.Select(c => c.Name));
        }
        finally { CultureInfo.CurrentCulture = previous; }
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

    private static readonly FieldDescriptor[] CityColumns =
    [
        new() { Name = "Name", FieldType = typeof(string), GetValue = o => ((City)o).Name },
    ];

    [Fact]
    public async Task DataGrid_Client_Sort_And_Filter_Follow_The_Current_Culture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
            var sorted = new DataGridState<City>(new ClientOnlySource(Cities), CityColumns, SelectionMode.None);
            sorted.ToggleSort("Name");
            await sorted.LoadDataAsync(TestContext.Current.CancellationToken);
            Assert.Equal(new[] { "北京", "广州", "上海", "深圳" }, sorted.LoadedItems.Select(c => c.Name));

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var filtered = new DataGridState<City>(
                new ClientOnlySource(new City(1, "İzmir"), new City(2, "Ankara")), CityColumns, SelectionMode.None);
            filtered.SetFilter(new FilterDescriptor("Name", FilterOperator.Contains, "izm"));
            await filtered.LoadDataAsync(TestContext.Current.CancellationToken);
            Assert.Equal(new[] { 1 }, filtered.LoadedItems.Select(c => c.Id));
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

        var path = Path.Combine(_tempDir, "Main.resw");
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
        var file = Path.Combine(_tempDir, "GreetingPage.cs");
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
        var file = Path.Combine(_tempDir, "Plain.cs");
        File.WriteAllText(file, "// " + Mixed, new UTF8Encoding(false));
        var text = SourceFileText.Read(file, out var encoding);
        SourceFileText.Write(file, text, encoding);
        Assert.Equal(new UTF8Encoding(false).GetBytes("// " + Mixed), File.ReadAllBytes(file));
    }

    [Fact]
    public void Loc_Refuses_Source_In_A_Legacy_Code_Page_Instead_Of_Corrupting_It()
    {
        var file = Path.Combine(_tempDir, "Gbk.cs");
        var gbk = CodePagesEncodingProvider.Instance.GetEncoding(936)!;
        File.WriteAllBytes(file, gbk.GetBytes("var s = \"中文\";"));
        Assert.Throws<SourceFileText.NotUtf8Exception>(() => SourceFileText.Read(file));
    }

    [Fact]
    public void Loc_Reads_Utf16_Source_With_A_Bom()
    {
        var file = Path.Combine(_tempDir, "Utf16.cs");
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

        // 'x' * 253 is 253 UTF-8 bytes; the pair is 4 more, so the budget cuts inside it.
        var telemetry = Telemetry.Truncate(new string('x', Telemetry.MaxFieldBytes - 3) + ExtB);
        AssertWellFormedUtf16(telemetry);
        Assert.True(Encoding.UTF8.GetByteCount(telemetry) <= Telemetry.MaxFieldBytes);
    }

    // ── Persistence ─────────────────────────────────────────────────

    [Fact]
    public void JsonFileStore_Round_Trips_Non_Ascii_Ids_And_Payloads()
    {
        var path = Path.Combine(_tempDir, "state.json");
        var payload = Encoding.UTF8.GetBytes(Mixed);
        var id = "窗口-" + ExtB;

        new JsonFileStore(path).Write(id, payload);

        Assert.True(new JsonFileStore(path).TryRead(id, out var read));
        Assert.Equal(Mixed, Encoding.UTF8.GetString(read!));
        Assert.Contains(id, new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)), StringComparison.Ordinal);
    }
}
