using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.UI.Reactor.Core.Internal;

namespace Microsoft.UI.Reactor.Controls;

/// <summary>
/// Result returned by an <see cref="InputFormatter"/>: the transformed output text
/// paired with the adjusted cursor position.
/// </summary>
/// <param name="Output">The transformed output text.</param>
/// <param name="CursorPos">The cursor position in the output.</param>
public readonly record struct FormatResult(string Output, int CursorPos);

/// <summary>
/// Base class for input formatters that transform text as the user types.
/// </summary>
public abstract class InputFormatter
{
    /// <summary>
    /// Formats the input and adjusts cursor position.
    /// </summary>
    public abstract FormatResult Format(string input, int cursorPos);

    /// <summary>
    /// Parses a formatted value back to a raw model value.
    /// Default implementation returns the formatted value as-is.
    /// </summary>
    public virtual string Parse(string formatted) => formatted;

    // ════════════════════════════════════════════════════════════════
    //  Built-in formatters
    // ════════════════════════════════════════════════════════════════

    /// <summary>US phone format: (555) 123-4567</summary>
    public static InputFormatter PhoneUS => new PhoneUSFormatter();

    /// <summary>International phone with configurable country code.</summary>
    public static InputFormatter PhoneIntl(string countryCode = "+1") => new PhoneIntlFormatter(countryCode);

    /// <summary>Currency format: $1,234.56</summary>
    public static InputFormatter Currency(string symbol = "$") => new CurrencyFormatter(symbol);

    /// <summary>
    /// Force uppercase, using the casing rules of <see cref="CultureInfo.CurrentCulture"/>
    /// (Turkish and Azerbaijani map "i" to "İ"). For codes and identifiers that must stay
    /// ASCII, use <c>Custom(s =&gt; s.ToUpperInvariant(), s =&gt; s)</c>.
    /// </summary>
    public static InputFormatter UpperCase => new UpperCaseFormatter();

    /// <summary>
    /// Force lowercase, using the casing rules of <see cref="CultureInfo.CurrentCulture"/>
    /// (Turkish and Azerbaijani map "I" to "ı"). For codes and identifiers that must stay
    /// ASCII, use <c>Custom(s =&gt; s.ToLowerInvariant(), s =&gt; s)</c>.
    /// </summary>
    public static InputFormatter LowerCase => new LowerCaseFormatter();

    /// <summary>
    /// Title case (first letter of each word uppercase), using the casing rules of
    /// <see cref="CultureInfo.CurrentCulture"/>.
    /// </summary>
    public static InputFormatter TitleCase => new TitleCaseFormatter();

    /// <summary>Trim leading and trailing whitespace.</summary>
    public static InputFormatter TrimWhitespace => new TrimWhitespaceFormatter();

    /// <summary>
    /// Truncate to at most <paramref name="n"/> UTF-16 code units (the unit
    /// <c>TextBox.MaxLength</c> counts). The cut never splits a surrogate pair (an emoji
    /// or a CJK Extension B-G character) or a character from its combining marks: a
    /// character whose marks don't all fit is dropped whole, so the result can be shorter
    /// than <paramref name="n"/>, and typing a combining mark at the limit removes the
    /// character it would combine with.
    /// </summary>
    public static InputFormatter MaxLength(int n) => new MaxLengthFormatter(n);

    /// <summary>
    /// Only allow characters matching the regex. A surrogate pair is kept or removed as a
    /// whole: it is kept when one match covers the whole pair or when each half matches on
    /// its own, so negated ASCII classes such as <c>[^&lt;&gt;]</c> keep CJK Extension B-G
    /// characters and emoji. .NET regex categories such as <c>\p{L}</c> match UTF-16 code
    /// units, so they do not match supplementary-plane characters; use <see cref="Custom"/>
    /// with <see cref="global::System.Text.Rune"/> when those must pass.
    /// </summary>
    public static InputFormatter AllowOnly(string regex) => new AllowOnlyFormatter(regex);

    /// <summary>
    /// Remove characters matching the regex. A surrogate pair is removed as a whole when one
    /// match covers the whole pair or when each half matches on its own.
    /// </summary>
    public static InputFormatter DenyOnly(string regex) => new DenyOnlyFormatter(regex);

    /// <summary>Custom formatter with format and parse functions.</summary>
    public static InputFormatter Custom(Func<string, string> format, Func<string, string> parse)
        => new CustomFormatter(format, parse);
}

/// <summary>
/// Chains multiple formatters into a pipeline.
/// </summary>
public sealed class FormatterPipeline
{
    private readonly InputFormatter[] _formatters;

    public FormatterPipeline(params InputFormatter[] formatters)
    {
        _formatters = formatters;
    }

    /// <summary>
    /// Runs all formatters in sequence.
    /// </summary>
    public FormatResult Format(string input, int cursorPos)
    {
        var result = new FormatResult(input, cursorPos);
        foreach (var formatter in _formatters)
        {
            result = formatter.Format(result.Output, result.CursorPos);
        }
        return result;
    }

    /// <summary>
    /// Parses a formatted value through all formatters in reverse order.
    /// </summary>
    public string Parse(string formatted)
    {
        var result = formatted;
        for (int i = _formatters.Length - 1; i >= 0; i--)
        {
            result = _formatters[i].Parse(result);
        }
        return result;
    }
}

// ════════════════════════════════════════════════════════════════
//  Formatter implementations
// ════════════════════════════════════════════════════════════════

internal static class InputDigits
{
    internal const int StackLimit = 256;

    // Count first only on large pastes, so discarded text never sizes a heap buffer.
    internal static int BufferLength(string source, bool keepDecimalPoint = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length <= StackLimit) return source.Length;
        int count = 0;
        foreach (char c in source)
            if (Accepts(c, keepDecimalPoint)) count++;
        return count;
    }

    private static bool Accepts(char c, bool keepDecimalPoint) => char.IsDigit(c) || (keepDecimalPoint && c == '.');

    internal static ReadOnlySpan<char> Copy(string source, Span<char> buffer, bool keepDecimalPoint = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (buffer.IsEmpty) return [];
        int written = 0;
        foreach (char c in source)
        {
            if (Accepts(c, keepDecimalPoint))
            {
                buffer[written++] = c;
                if (written == buffer.Length) break;
            }
        }
        return buffer[..written];
    }

    internal static string Extract(string input)
    {
        int length = BufferLength(input);
        if (input.Length > StackLimit)
            return string.Create(length, input, static (result, source) => Copy(source, result));
        return new string(Copy(input, stackalloc char[length]));
    }
}

internal sealed class PhoneUSFormatter : InputFormatter
{
    public override FormatResult Format(string input, int cursorPos)
    {
        var digits = InputDigits.Copy(input, stackalloc char[10]);

        var formatted = digits.Length switch
        {
            >= 7 => $"({digits[..3]}) {digits[3..6]}-{digits[6..]}",
            >= 4 => $"({digits[..3]}) {digits[3..]}",
            >= 1 => $"({digits}",
            _ => ""
        };

        return new FormatResult(formatted, formatted.Length);
    }

    public override string Parse(string formatted) => InputDigits.Extract(formatted);
}

internal sealed class PhoneIntlFormatter(string countryCode) : InputFormatter
{
    public override FormatResult Format(string input, int cursorPos)
    {
        int length = InputDigits.BufferLength(input);
        Span<char> buffer = length <= InputDigits.StackLimit ? stackalloc char[length] : new char[length];
        var digits = InputDigits.Copy(input, buffer);
        if (digits.Length == 0) return new("", 0);
        var formatted = $"{countryCode} {digits}";
        return new(formatted, formatted.Length);
    }

    public override string Parse(string formatted)
    {
        var stripped = formatted.Replace(countryCode, "").Trim();
        return InputDigits.Extract(stripped);
    }
}

internal sealed class CurrencyFormatter(string symbol) : InputFormatter
{
    public override FormatResult Format(string input, int cursorPos)
    {
        int length = InputDigits.BufferLength(input, keepDecimalPoint: true);
        Span<char> buffer = length <= InputDigits.StackLimit ? stackalloc char[length] : new char[length];
        var clean = InputDigits.Copy(input, buffer, keepDecimalPoint: true);
        int dot = clean.IndexOf('.');
        var intPart = dot < 0 ? clean : clean[..dot];
        // Keep the first dot (even while typing "1.") and at most two digits before the next.
        var fraction = dot < 0 ? default : clean.Slice(dot, Math.Min(3, clean.Length - dot));
        int nextDot = fraction.IsEmpty ? -1 : fraction[1..].IndexOf('.');
        if (nextDot >= 0) fraction = fraction[..(nextDot + 1)];

        var formatted = long.TryParse(intPart, out var intVal)
            ? string.Create(CultureInfo.InvariantCulture, $"{symbol}{intVal:N0}{fraction}")
            : string.Concat(symbol, intPart, fraction);

        return new(formatted, formatted.Length);
    }

    public override string Parse(string formatted)
    {
        var clean = formatted.Replace(symbol, "").Replace(",", "").Trim();
        return clean;
    }
}

// The casing formatters use the user's culture, so Turkish and Azerbaijani map
// "i" to "İ" and "I" to "ı". Culture casing maps UTF-16 code unit for code unit,
// so the caret stays where it was.
internal sealed class UpperCaseFormatter : InputFormatter
{
    public override FormatResult Format(string input, int cursorPos)
    {
        var output = CultureInfo.CurrentCulture.TextInfo.ToUpper(input);
        return new(output, TextElements.SnapCaret(output, cursorPos));
    }

    public override string Parse(string formatted) => formatted;
}

internal sealed class LowerCaseFormatter : InputFormatter
{
    public override FormatResult Format(string input, int cursorPos)
    {
        var output = CultureInfo.CurrentCulture.TextInfo.ToLower(input);
        return new(output, TextElements.SnapCaret(output, cursorPos));
    }

    public override string Parse(string formatted) => formatted;
}

internal sealed class TitleCaseFormatter : InputFormatter
{
    public override FormatResult Format(string input, int cursorPos)
    {
        var ti = CultureInfo.CurrentCulture.TextInfo;
        var output = ti.ToTitleCase(ti.ToLower(input));
        return new(output, TextElements.SnapCaret(output, cursorPos));
    }

    public override string Parse(string formatted) => formatted;
}

internal sealed class TrimWhitespaceFormatter : InputFormatter
{
    public override FormatResult Format(string input, int cursorPos)
    {
        var trimmed = input.Trim();
        return new(trimmed, TextElements.SnapCaret(trimmed, cursorPos));
    }

    public override string Parse(string formatted) => formatted.Trim();
}

// The limit counts UTF-16 code units, like TextBox.MaxLength, but the cut never
// splits a surrogate pair or a base character from its combining marks.
internal sealed class MaxLengthFormatter(int max) : InputFormatter
{
    public override FormatResult Format(string input, int cursorPos)
    {
        if (input.Length <= max) return new(input, cursorPos);
        var truncated = TextElements.Truncate(input, max);
        return new(truncated, TextElements.SnapCaret(truncated, cursorPos));
    }

    public override string Parse(string formatted) => formatted;
}

// Keeps or drops a surrogate pair as a whole. A pair matches when one regex match covers
// both units, or when each half matches on its own (how the old per-char filter tested
// patterns written against single UTF-16 code units, e.g. "^[^<>]$" or "[😀]"). One half
// matching is not enough: "[😀]" must not let "😃", which shares its high surrogate, through.
internal abstract class CodePointFilterFormatter(string pattern) : InputFormatter
{
    private readonly Regex _regex = new(pattern, RegexOptions.Compiled);
    private readonly Regex? _whole = TryAnchored(pattern);

    // An anchored copy finds a match covering the whole pair even when an earlier
    // alternative would match only its first half ("\uD83D|😀"). The pattern already
    // compiled, so wrapping it can only fail when it ends in an extended-mode (?x) comment
    // that swallows the closing ")\z"; a newline ends that comment.
    private static Regex? TryAnchored(string pattern)
    {
        foreach (var close in new[] { @")\z", "\n" + @")\z" })
        {
            try { return new Regex(@"\A(?:" + pattern + close, RegexOptions.Compiled); }
            catch (ArgumentException) { /* try the next closing form */ }
        }
        return null;
    }

    protected abstract bool Keep(bool matches);

    public override FormatResult Format(string input, int cursorPos)
    {
        var sb = new global::System.Text.StringBuilder(input.Length);
        int newCursor = 0;
        for (int i = 0; i < input.Length;)
        {
            bool matches;
            int len;
            if (char.IsHighSurrogate(input[i]) && i + 1 < input.Length && char.IsLowSurrogate(input[i + 1]))
            {
                len = 2;
                matches = MatchesWholeSpan(input.AsSpan(i, 2))
                    || (_regex.IsMatch(input.AsSpan(i, 1)) && _regex.IsMatch(input.AsSpan(i + 1, 1)));
            }
            else
            {
                len = 1;
                matches = _regex.IsMatch(input.AsSpan(i, 1));
            }
            if (Keep(matches))
            {
                sb.Append(input, i, len);
                if (i + len <= cursorPos) newCursor += len;
            }
            i += len;
        }
        var filtered = sb.ToString();
        return new(filtered, TextElements.SnapCaret(filtered, newCursor));
    }

    private bool MatchesWholeSpan(ReadOnlySpan<char> span)
    {
        if (_whole is not null) return _whole.IsMatch(span);
        foreach (var m in _regex.EnumerateMatches(span))
            if (m.Index == 0 && m.Length == span.Length) return true;
        return false;
    }

    public override string Parse(string formatted) => formatted;
}

internal sealed class AllowOnlyFormatter(string pattern) : CodePointFilterFormatter(pattern)
{
    protected override bool Keep(bool matches) => matches;
}

internal sealed class DenyOnlyFormatter(string pattern) : CodePointFilterFormatter(pattern)
{
    protected override bool Keep(bool matches) => !matches;
}

internal sealed class CustomFormatter(Func<string, string> format, Func<string, string> parse) : InputFormatter
{
    public override FormatResult Format(string input, int cursorPos)
    {
        var formatted = format(input);
        return new(formatted, TextElements.SnapCaret(formatted, cursorPos));
    }

    public override string Parse(string formatted) => parse(formatted);
}
