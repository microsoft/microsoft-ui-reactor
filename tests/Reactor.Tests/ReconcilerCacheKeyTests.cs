using Microsoft.UI.Reactor.Core;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Tests for ThemeBindingApplier.BuildCacheKey — a pure function that generates deterministic
/// cache keys for themed WinUI styles. Keys must be order-independent and stable.
/// </summary>
public class ReconcilerCacheKeyTests
{
    [Fact]
    public void BuildCacheKey_SingleBinding()
    {
        var bindings = new Dictionary<string, ThemeRef>
        {
            { "Background", new ThemeRef("AccentBrush") }
        };
        var key = ThemeBindingApplier.BuildCacheKey("Button", bindings);
        Assert.Equal("Button|Background=AccentBrush", key);
    }

    [Fact]
    public void BuildCacheKey_SingleBindingEscapesPropertyAndValue()
    {
        var bindings = new Dictionary<string, ThemeRef> { ["A|B=C"] = new(@"D\E") };
        Assert.Equal(@"Button|A\|B\=C=D\\E", ThemeBindingApplier.BuildCacheKey("Button", bindings));
    }

    [Theory]
    [InlineData(null, "TextBlock|Foreground=TextFillColorPrimaryBrush")]
    [InlineData(37, "37#TextBlock|Foreground=TextFillColorPrimaryBrush")]
    public void SingleBinding_CacheHitDoesNotAllocateAKey(int? baseId, string expected)
    {
        var bindings = new Dictionary<string, ThemeRef> { ["Foreground"] = new("TextFillColorPrimaryBrush") };
        var cache = new global::System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        cache[expected] = 1;
        var lookup = cache.GetAlternateLookup<ReadOnlySpan<char>>();
        Span<char> buffer = stackalloc char[128];
        const int iterations = 1024;
        for (int i = 0; i < 128; i++)
            lookup.TryGetValue(ThemeBindingApplier.FormatCacheKey("TextBlock", bindings, baseId, buffer, out _), out _);

        int hits = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
        {
            var key = ThemeBindingApplier.FormatCacheKey("TextBlock", bindings, baseId, buffer, out _);
            if (lookup.TryGetValue(key, out int value)) hits += value;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(iterations, hits);
        Assert.InRange(allocated, 0, iterations);
        var fallback = ThemeBindingApplier.FormatCacheKey("TextBlock", bindings, baseId, buffer[..4], out _);
        Assert.Equal(expected, fallback.ToString());
    }

    [Fact]
    public void BuildCacheKey_MultipleBindings_Sorted()
    {
        var bindings = new Dictionary<string, ThemeRef>
        {
            { "Foreground", new ThemeRef("TextPrimary") },
            { "Background", new ThemeRef("AccentBrush") }
        };
        var key = ThemeBindingApplier.BuildCacheKey("Button", bindings);
        // Properties sorted ordinally: Background before Foreground
        Assert.Equal("Button|Background=AccentBrush|Foreground=TextPrimary", key);
    }

    [Fact]
    public void BuildCacheKey_OrderIndependent()
    {
        var bindings1 = new Dictionary<string, ThemeRef>
        {
            { "A", new ThemeRef("Val1") },
            { "B", new ThemeRef("Val2") },
            { "C", new ThemeRef("Val3") }
        };
        var bindings2 = new Dictionary<string, ThemeRef>
        {
            { "C", new ThemeRef("Val3") },
            { "A", new ThemeRef("Val1") },
            { "B", new ThemeRef("Val2") }
        };
        Assert.Equal(
            ThemeBindingApplier.BuildCacheKey("Grid", bindings1),
            ThemeBindingApplier.BuildCacheKey("Grid", bindings2));
    }

    [Fact]
    public void BuildCacheKey_EmptyBindings()
    {
        var bindings = new Dictionary<string, ThemeRef>();
        var key = ThemeBindingApplier.BuildCacheKey("TextBlock", bindings);
        Assert.Equal("TextBlock", key);
    }

    [Fact]
    public void BuildCacheKey_DifferentTargetType_DifferentKey()
    {
        var bindings = new Dictionary<string, ThemeRef>
        {
            { "Background", new ThemeRef("Accent") }
        };
        var key1 = ThemeBindingApplier.BuildCacheKey("Button", bindings);
        var key2 = ThemeBindingApplier.BuildCacheKey("TextBlock", bindings);
        Assert.NotEqual(key1, key2);
    }

    [Fact]
    public void BuildCacheKey_DifferentValues_DifferentKey()
    {
        var b1 = new Dictionary<string, ThemeRef> { { "Background", new ThemeRef("Accent") } };
        var b2 = new Dictionary<string, ThemeRef> { { "Background", new ThemeRef("Secondary") } };
        Assert.NotEqual(
            ThemeBindingApplier.BuildCacheKey("Button", b1),
            ThemeBindingApplier.BuildCacheKey("Button", b2));
    }

    [Fact]
    public void BuildCacheKey_SeparatorsInResourceKey_DoNotCollideWithAnotherBindingSet()
    {
        var oneBinding = new Dictionary<string, ThemeRef> { { "Background", new ThemeRef("A|Foreground=B") } };
        var twoBindings = new Dictionary<string, ThemeRef>
        {
            { "Background", new ThemeRef("A") },
            { "Foreground", new ThemeRef("B") },
        };
        Assert.NotEqual(
            ThemeBindingApplier.BuildCacheKey("Button", oneBinding),
            ThemeBindingApplier.BuildCacheKey("Button", twoBindings));
        // The escape character itself is escaped, so "A\" + "|..." can't pose as "A" + "\|...".
        Assert.NotEqual(
            ThemeBindingApplier.BuildCacheKey("Button", new Dictionary<string, ThemeRef> { { "Background", new ThemeRef("A\\|B") } }),
            ThemeBindingApplier.BuildCacheKey("Button", new Dictionary<string, ThemeRef> { { "Background", new ThemeRef("A|B") } }));
    }

    [Fact]
    public void ClearStyleCache_DoesNotThrow()
    {
        // Just verifying the static method is callable
        ThemeBindingApplier.ClearStyleCache();
    }

    [Theory]
    [InlineData("AccentBrush", "{ThemeResource 'AccentBrush'}")]
    [InlineData("Key,With,Commas", "{ThemeResource 'Key,With,Commas'}")]
    [InlineData("Key}Brace", "{ThemeResource 'Key}Brace'}")]
    [InlineData("Key=Equals", "{ThemeResource 'Key=Equals'}")]
    [InlineData("Key With Space", "{ThemeResource 'Key With Space'}")]
    [InlineData("Key\\Slash", "{ThemeResource 'Key\\\\Slash'}")]
    [InlineData("Key'Quote", "{ThemeResource \"Key'Quote\"}")]
    [InlineData("Key\"Quote", "{ThemeResource 'Key\"Quote'}")]
    [InlineData("A&B<C>", "{ThemeResource 'A&B<C>'}")]
    public void FormatThemeResourceReference_QuotesAndEscapesKey(string key, string expectedReference)
    {
        var value = ThemeBindingApplier.FormatThemeResourceReference(key);
        Assert.NotNull(value);
        // The value goes into an XML attribute: it must carry no raw markup characters,
        // and unescaping it must give back the quoted markup-extension reference.
        Assert.DoesNotContain('<', value);
        Assert.DoesNotContain('"', value);
        Assert.DoesNotContain('\'', value);
        var attribute = global::System.Xml.Linq.XElement.Parse($"<S V=\"{value}\"/>").Attribute("V")!.Value;
        Assert.Equal(expectedReference, attribute);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Both'And\"Quotes")]
    [InlineData("Tab\tKey")]
    [InlineData("Line\nBreak")]
    public void FormatThemeResourceReference_RejectsUnrepresentableKey(string? key)
        => Assert.Null(ThemeBindingApplier.FormatThemeResourceReference(key));

    // A lone surrogate doesn't survive InlineData serialization, so it is built here.
    [Fact]
    public void FormatThemeResourceReference_RejectsLoneSurrogate()
        => Assert.Null(ThemeBindingApplier.FormatThemeResourceReference("Lone" + '\uD800' + "Surrogate"));
}
