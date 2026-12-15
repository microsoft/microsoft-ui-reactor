using Microsoft.UI.Reactor.Localization;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Tests for ReswResourceProvider's .resw XML parsing and caching logic.
/// Validates that the resource provider correctly reads, caches, and retrieves
/// localized strings from .resw files without relying on MRT/PRI.
/// </summary>
public class ReswResourceProviderTests : IDisposable
{
    private readonly string _tempDir;

    public ReswResourceProviderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "reactor_resw_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private void WriteReswFile(string locale, string ns, string content)
    {
        var dir = Path.Combine(_tempDir, locale);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"{ns}.resw"), content);
    }

    private const string ValidResw = """
        <?xml version="1.0" encoding="utf-8"?>
        <root>
          <data name="Greeting" xml:space="preserve">
            <value>Hello</value>
          </data>
          <data name="Farewell" xml:space="preserve">
            <value>Goodbye</value>
          </data>
          <data name="Empty" xml:space="preserve">
            <value></value>
          </data>
        </root>
        """;

    private const string SpanishResw = """
        <?xml version="1.0" encoding="utf-8"?>
        <root>
          <data name="Greeting" xml:space="preserve">
            <value>Hola</value>
          </data>
          <data name="Farewell" xml:space="preserve">
            <value>Adiós</value>
          </data>
        </root>
        """;

    // ════════════════════════════════════════════════════════════════
    //  Basic lookup
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void GetString_Returns_Value_For_Existing_Key()
    {
        WriteReswFile("en-US", "Resources", ValidResw);
        var provider = new ReswResourceProvider("en-US", _tempDir);

        Assert.Equal("Hello", provider.GetString("en-US", "Resources", "Greeting"));
        Assert.Equal("Goodbye", provider.GetString("en-US", "Resources", "Farewell"));
    }

    [Fact]
    public void GetString_Returns_Null_For_Missing_Key()
    {
        WriteReswFile("en-US", "Resources", ValidResw);
        var provider = new ReswResourceProvider("en-US", _tempDir);

        Assert.Null(provider.GetString("en-US", "Resources", "NonExistent"));
    }

    [Fact]
    public void GetString_Returns_EmptyString_For_Empty_Value()
    {
        WriteReswFile("en-US", "Resources", ValidResw);
        var provider = new ReswResourceProvider("en-US", _tempDir);

        Assert.Equal("", provider.GetString("en-US", "Resources", "Empty"));
    }

    [Fact]
    public void GetString_Remembers_A_Missing_File()
    {
        // ReactorStrings asks for Reactor.resw on every built-in string, so a missing file must
        // not be probed on disk again; a new provider sees a file added later.
        var provider = new ReswResourceProvider("en-US", _tempDir);
        Assert.Null(provider.GetString("en-US", "Reactor", "Greeting"));

        WriteReswFile("en-US", "Reactor", ValidResw);

        Assert.Null(provider.GetString("en-US", "Reactor", "Greeting"));
        Assert.Equal("Hello", new ReswResourceProvider("en-US", _tempDir).GetString("en-US", "Reactor", "Greeting"));
    }
    // ════════════════════════════════════════════════════════════════
    //  Locale handling
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void GetString_Different_Locales_Return_Different_Values()
    {
        WriteReswFile("en-US", "Resources", ValidResw);
        WriteReswFile("es-ES", "Resources", SpanishResw);
        var provider = new ReswResourceProvider("en-US", _tempDir);

        Assert.Equal("Hello", provider.GetString("en-US", "Resources", "Greeting"));
        Assert.Equal("Hola", provider.GetString("es-ES", "Resources", "Greeting"));
    }

    [Fact]
    public void GetString_Returns_Null_For_Missing_Locale()
    {
        WriteReswFile("en-US", "Resources", ValidResw);
        var provider = new ReswResourceProvider("en-US", _tempDir);

        Assert.Null(provider.GetString("fr-FR", "Resources", "Greeting"));
    }

    // ════════════════════════════════════════════════════════════════
    //  Namespace handling
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void GetString_Returns_Null_For_Missing_Namespace()
    {
        WriteReswFile("en-US", "Resources", ValidResw);
        var provider = new ReswResourceProvider("en-US", _tempDir);

        Assert.Null(provider.GetString("en-US", "NonExistentNamespace", "Greeting"));
    }

    [Fact]
    public void GetString_Different_Namespaces_Are_Independent()
    {
        WriteReswFile("en-US", "Resources", ValidResw);
        WriteReswFile("en-US", "Errors", """
            <?xml version="1.0" encoding="utf-8"?>
            <root>
              <data name="Greeting" xml:space="preserve">
                <value>Error greeting</value>
              </data>
            </root>
            """);
        var provider = new ReswResourceProvider("en-US", _tempDir);

        Assert.Equal("Hello", provider.GetString("en-US", "Resources", "Greeting"));
        Assert.Equal("Error greeting", provider.GetString("en-US", "Errors", "Greeting"));
    }

    // ════════════════════════════════════════════════════════════════
    //  Caching
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void GetString_Caches_Results_After_First_Load()
    {
        WriteReswFile("en-US", "Resources", ValidResw);
        var provider = new ReswResourceProvider("en-US", _tempDir);

        // First call — loads from disk
        Assert.Equal("Hello", provider.GetString("en-US", "Resources", "Greeting"));

        // Delete the file — second call should still work from cache
        File.Delete(Path.Combine(_tempDir, "en-US", "Resources.resw"));
        Assert.Equal("Hello", provider.GetString("en-US", "Resources", "Greeting"));
    }

    // ════════════════════════════════════════════════════════════════
    //  Error handling
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void GetString_Returns_Null_For_Malformed_Xml()
    {
        WriteReswFile("en-US", "Bad", "this is not xml <><>");
        var provider = new ReswResourceProvider("en-US", _tempDir);

        Assert.Null(provider.GetString("en-US", "Bad", "Greeting"));
    }

    [Fact]
    public void GetString_Handles_Missing_Value_Element()
    {
        WriteReswFile("en-US", "NoValue", """
            <?xml version="1.0" encoding="utf-8"?>
            <root>
              <data name="KeyOnly">
              </data>
            </root>
            """);
        var provider = new ReswResourceProvider("en-US", _tempDir);

        // Missing <value> should produce empty string (not crash)
        Assert.Equal("", provider.GetString("en-US", "NoValue", "KeyOnly"));
    }

    [Fact]
    public void GetString_Handles_Missing_Name_Attribute()
    {
        WriteReswFile("en-US", "NoName", """
            <?xml version="1.0" encoding="utf-8"?>
            <root>
              <data>
                <value>orphan</value>
              </data>
              <data name="Valid">
                <value>OK</value>
              </data>
            </root>
            """);
        var provider = new ReswResourceProvider("en-US", _tempDir);

        // Name-less entry is skipped; valid entry works
        Assert.Equal("OK", provider.GetString("en-US", "NoName", "Valid"));
    }

    [Fact]
    public void GetString_Keeps_Text_Exact_Across_Scripts_Escapes_And_Whitespace()
    {
        // GB18030-2022 4-byte and CJK Ext B/G code points, Arabic with digits, a combining
        // sequence, escapes, CDATA and edge whitespace must come back unchanged.
        const string cjk = "中文 \U00020000\U0002A6D6\U00030000 𠀀";
        const string arabic = "أنا اختبار 01 Microsoft";
        WriteReswFile("zh-CN", "Text", $$"""
            <?xml version="1.0" encoding="utf-8"?>
            <root>
              <data name="Cjk" xml:space="preserve"><value>{{cjk}}</value></data>
              <data name="Arabic" xml:space="preserve"><value>{{arabic}}</value></data>
              <data name="Escaped" xml:space="preserve"><value>a &amp; b &lt;c&gt; &#x1F600; e&#x301;</value></data>
              <data name="Cdata" xml:space="preserve"><value><![CDATA[<b>{0}</b>]]></value></data>
              <data name="Spaces" xml:space="preserve"><value>  padded  </value></data>
            </root>
            """);
        var provider = new ReswResourceProvider("zh-CN", _tempDir);

        Assert.Equal(cjk, provider.GetString("zh-CN", "Text", "Cjk"));
        Assert.Equal(arabic, provider.GetString("zh-CN", "Text", "Arabic"));
        Assert.Equal("a & b <c> \U0001F600 e\u0301", provider.GetString("zh-CN", "Text", "Escaped"));
        Assert.Equal("<b>{0}</b>", provider.GetString("zh-CN", "Text", "Cdata"));
        Assert.Equal("  padded  ", provider.GetString("zh-CN", "Text", "Spaces"));
    }

    [Fact]
    public void GetString_Reads_A_Utf16_File()
    {
        var dir = Path.Combine(_tempDir, "ja-JP");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Resources.resw"), """
            <?xml version="1.0" encoding="utf-16"?>
            <root><data name="Greeting"><value>こんにちは 𠮷</value></data></root>
            """, global::System.Text.Encoding.Unicode);

        Assert.Equal("こんにちは 𠮷", new ReswResourceProvider("ja-JP", _tempDir).GetString("ja-JP", "Resources", "Greeting"));
    }

    [Fact]
    public void GetString_Refuses_A_Dtd()
    {
        WriteReswFile("en-US", "Dtd", """
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE root [<!ENTITY x "expanded">]>
            <root><data name="Greeting"><value>&x;</value></data></root>
            """);

        Assert.Null(new ReswResourceProvider("en-US", _tempDir).GetString("en-US", "Dtd", "Greeting"));
    }

    // ════════════════════════════════════════════════════════════════
    //  Constructor defaults
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void Constructor_Defaults_To_EnUS()
    {
        var provider = new ReswResourceProvider();
        // Can create without arguments (uses defaults)
        Assert.NotNull(provider);
    }
}
