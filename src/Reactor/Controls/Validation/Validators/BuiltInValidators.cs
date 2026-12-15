using System.Text.RegularExpressions;
using Microsoft.UI.Reactor.Localization;

namespace Microsoft.UI.Reactor.Controls.Validation;

/// <summary>
/// Factory methods for built-in validators.
/// </summary>
public static class Validate
{
    /// <summary>
    /// Value must be non-null, non-empty string, and non-default.
    /// </summary>
    public static IValidator Required(string? message = null) =>
        new RequiredValidator(new(message, ReactorStringKeys.ValidationRequired));

    /// <summary>
    /// String length must be >= n.
    /// </summary>
    public static IValidator MinLength(int n, string? message = null) =>
        new MinLengthValidator(n, new(message, ReactorStringKeys.ValidationMinLength, ("n", n.ToString())));

    /// <summary>
    /// String length must be &lt;= n.
    /// </summary>
    public static IValidator MaxLength(int n, string? message = null) =>
        new MaxLengthValidator(n, new(message, ReactorStringKeys.ValidationMaxLength, ("n", n.ToString())));

    /// <summary>
    /// Numeric value must be within [min, max].
    /// </summary>
    public static IValidator Range(double min, double max, string? message = null) =>
        new RangeValidator(min, max, new(message, ReactorStringKeys.ValidationRange, ("min", min.ToString()), ("max", max.ToString())));

    /// <summary>
    /// String must match the given regex pattern.
    /// </summary>
    public static IValidator Match(string regex, string? message = null) =>
        new MatchValidator(regex, new(message, ReactorStringKeys.ValidationInvalidFormat));

    /// <summary>
    /// String must be a valid email address.
    /// </summary>
    public static IValidator Email(string? message = null) =>
        new MatchValidator(
            @"^[a-zA-Z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*$",
            new(message, ReactorStringKeys.ValidationEmail),
            "EMAIL");

    /// <summary>
    /// String must be a valid URL.
    /// </summary>
    public static IValidator Url(string? message = null) =>
        new UrlValidator(new(message, ReactorStringKeys.ValidationUrl));

    /// <summary>
    /// Custom synchronous predicate validator.
    /// </summary>
    public static IValidator Must<T>(Func<T, bool> predicate, string message) =>
        new MustValidator<T>(predicate, message);

    /// <summary>
    /// Custom asynchronous predicate validator.
    /// </summary>
    public static IAsyncValidator MustAsync<T>(Func<T, Task<bool>> predicate, string message) =>
        new MustAsyncValidator<T>(predicate, message);

    /// <summary>
    /// Boolean value must be true (e.g., for checkboxes).
    /// </summary>
    public static IValidator MustBeTrue(string? message = null) =>
        new MustBeTrueValidator(new(message, ReactorStringKeys.ValidationMustBeChecked));

    /// <summary>
    /// Value must equal another value (for cross-field equality like password confirmation).
    /// </summary>
    public static IValidator EqualTo<T>(T otherValue, string? message = null) =>
        new EqualToValidator<T>(otherValue, new(message, ReactorStringKeys.ValidationValuesMustMatch));
}

// ════════════════════════════════════════════════════════════════
//  Validator implementations
// ════════════════════════════════════════════════════════════════

internal sealed class RequiredValidator(DefaultableMessage message) : IValidator
{
    public ValidationMessage? Validate(object? value, string field)
    {
        var invalid = value switch
        {
            null => true,
            string s => string.IsNullOrWhiteSpace(s),
            _ => false,
        };
        return invalid ? new ValidationMessage(field, message.Text, Severity.Error, "REQUIRED") : null;
    }
}

internal sealed class MinLengthValidator(int minLength, DefaultableMessage message) : IValidator
{
    public ValidationMessage? Validate(object? value, string field)
    {
        if (value is not string s) return null; // non-string skips
        return s.Length < minLength
            ? new ValidationMessage(field, message.Text, Severity.Error, "MIN_LENGTH")
            : null;
    }
}

internal sealed class MaxLengthValidator(int maxLength, DefaultableMessage message) : IValidator
{
    public ValidationMessage? Validate(object? value, string field)
    {
        if (value is not string s) return null;
        return s.Length > maxLength
            ? new ValidationMessage(field, message.Text, Severity.Error, "MAX_LENGTH")
            : null;
    }
}

internal sealed class RangeValidator(double min, double max, DefaultableMessage message) : IValidator
{
    public ValidationMessage? Validate(object? value, string field)
    {
        double? num = value switch
        {
            double d => d,
            float f => f,
            int i => i,
            long l => l,
            decimal m => (double)m,
            short s => s,
            byte b => b,
            _ => null,
        };
        if (num is null) return null; // non-numeric skips
        return num < min || num > max
            ? new ValidationMessage(field, message.Text, Severity.Error, "RANGE")
            : null;
    }
}

internal sealed class MatchValidator : IValidator
{
    private readonly Regex _regex;
    private readonly DefaultableMessage _message;
    private readonly string _code;

    /// <summary>
    /// Hard cap on user-supplied pattern length. TASK-094: validation
    /// patterns must be developer-authored constants; an enormous pattern
    /// is itself a backtracking hazard.
    /// </summary>
    public const int MaxPatternLength = 4096;

    public MatchValidator(string pattern, DefaultableMessage message, string code = "MATCH")
    {
        if (pattern is null) throw new ArgumentNullException(nameof(pattern));
        if (pattern.Length > MaxPatternLength)
            throw new ArgumentException($"Match pattern too long (>{MaxPatternLength} chars).", nameof(pattern));
        // SECURITY (TASK-094): cap regex execution so a pathological pattern
        // can't tarpit the UI thread on every keystroke. 1s rather than the
        // 200ms used by diagnostic paths (DevtoolsPropertyTools, LogCaptureBuffer):
        // RegexMatchTimeout is wall-clock, and under threadpool starvation a
        // non-pathological match against a short input can blow past 200ms even
        // though CPU time is microseconds. False-invalid validation on legitimate
        // input is worse UX than slower tarpit detection on adversarial input,
        // since the former affects every user on every CI-loaded environment.
        _regex = new Regex(pattern, RegexOptions.Compiled, TimeSpan.FromSeconds(1));
        _message = message;
        _code = code;
    }

    public ValidationMessage? Validate(object? value, string field)
    {
        if (value is not string s || string.IsNullOrEmpty(s)) return null; // empty handled by Required
        bool ok;
        try { ok = _regex.IsMatch(s); }
        catch (RegexMatchTimeoutException) { ok = false; }
        return !ok
            ? new ValidationMessage(field, _message.Text, Severity.Error, _code)
            : null;
    }
}

internal sealed class UrlValidator(DefaultableMessage message) : IValidator
{
    public ValidationMessage? Validate(object? value, string field)
    {
        if (value is not string s || string.IsNullOrEmpty(s)) return null;
        return Uri.TryCreate(s, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https")
            ? null
            : new ValidationMessage(field, message.Text, Severity.Error, "URL");
    }
}

internal sealed class MustValidator<T>(Func<T, bool> predicate, string message) : IValidator
{
    public ValidationMessage? Validate(object? value, string field)
    {
        if (value is not T typed) return null;
        return !predicate(typed)
            ? new ValidationMessage(field, message, Severity.Error, "MUST")
            : null;
    }
}

internal sealed class MustAsyncValidator<T>(Func<T, Task<bool>> predicate, string message) : IAsyncValidator
{
    public async Task<ValidationMessage?> ValidateAsync(object? value, string field, CancellationToken cancellationToken = default)
    {
        if (value is not T typed) return null;
        var result = await predicate(typed);
        cancellationToken.ThrowIfCancellationRequested();
        return !result
            ? new ValidationMessage(field, message, Severity.Error, "MUST_ASYNC")
            : null;
    }
}

internal sealed class MustBeTrueValidator(DefaultableMessage message) : IValidator
{
    public ValidationMessage? Validate(object? value, string field)
    {
        if (value is bool b && b) return null;
        return new ValidationMessage(field, message.Text, Severity.Error, "MUST_BE_TRUE");
    }
}

internal sealed class EqualToValidator<T>(T otherValue, DefaultableMessage message) : IValidator
{
    public ValidationMessage? Validate(object? value, string field)
    {
        if (value is not T typed) return null;
        return !EqualityComparer<T>.Default.Equals(typed, otherValue)
            ? new ValidationMessage(field, message.Text, Severity.Error, "EQUAL_TO")
            : null;
    }
}

/// <summary>
/// A built-in validator's message: the author's text when given, else the
/// <see cref="ReactorStrings"/> default, resolved each time validation fails so it follows the
/// locale active then rather than when the validator was created.
/// </summary>
internal readonly struct DefaultableMessage(string? message, string key, params (string Name, string Value)[] args)
{
    public string Text => message ?? ReactorStrings.Format(key, args);
}
