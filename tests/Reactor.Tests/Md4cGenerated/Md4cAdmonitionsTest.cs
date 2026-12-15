using Microsoft.UI.Reactor.Markdown;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Md4cGenerated;

/// <summary>
/// Ported from md4c/test/spec-admonitions.txt (md4c v0.6.0)
/// </summary>
public class Md4cAdmonitionsTest
{
    [Theory]
    [InlineData("NOTE", "note")]
    [InlineData("TIP", "tip")]
    [InlineData("IMPORTANT", "important")]
    [InlineData("WARNING", "warning")]
    [InlineData("CAUTION", "caution")]
    public void Examples_0001_To_0005(string marker, string tag)
    {
        var md = $"> [!{marker}]\n> My {tag} text.";
        var expected = $"<div class=\"admonition-{tag}\"><p class=\"admonition-title\">{tag}</p><p>My {tag} text.</p>\n</div>\n";
        var actual = Md4cTestHelper.SpecToHtml(md, MarkdownParserFlags.Admonitions);
        Assert.Equal(Md4cTestHelper.NormalizeHtml(expected), Md4cTestHelper.NormalizeHtml(actual));
    }
}
