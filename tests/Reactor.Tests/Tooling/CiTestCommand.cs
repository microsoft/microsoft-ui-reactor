using System.Text;

namespace Microsoft.UI.Reactor.Tests.Tooling;

/// <summary>Recognize one direct test invocation, never a matching line inside an arbitrary script.</summary>
internal static class CiTestCommand
{
    internal const string ExitCodeIgnoreVariable = "TESTINGPLATFORM_EXITCODE_IGNORE";

    private static readonly HashSet<string> ValueOptions = new(StringComparer.Ordinal)
    {
        "--project", "--solution", "-c", "--configuration", "-f", "--framework", "-r", "--runtime",
        "-a", "--arch", "--os", "-e", "--environment", "-v", "--verbosity", "--results-directory",
        "--max-parallel-test-modules", "--filter", "--filter-class", "--filter-not-class", "--filter-method",
        "--filter-not-method", "--filter-namespace", "--filter-not-namespace", "--filter-trait", "--filter-not-trait",
        "--hangdump-timeout", "--hangdump-type", "--report-trx-filename",
    };

    private static readonly HashSet<string> Switches = new(StringComparer.Ordinal)
    {
        "--no-build", "--no-restore", "--no-banner", "--report-trx", "--hangdump", "--no-ansi",
    };

    internal static bool TryGetTarget(string run, out string target, out string reason, out string? exitCodeIgnore)
    {
        target = "";
        reason = "";
        exitCodeIgnore = null;
        var command = new StringBuilder();
        var continued = false;
        foreach (var line in run.Split('\n'))
        {
            var text = line.Trim();
            if (text.Length == 0 || text.StartsWith('#')) continue;
            if (command.Length != 0 && !continued)
            {
                reason = "multiple commands can hide the test exit code";
                return false;
            }
            continued = text.EndsWith('`') || text.EndsWith('\\');
            command.Append(continued ? text[..^1] : text).Append(' ');
        }
        if (continued)
        {
            reason = "unfinished command line continuation";
            return false;
        }
        if (!TryTokenize(command.ToString().Trim(), out var tokens))
        {
            reason = "unsupported shell syntax or unmatched quoting";
            return false;
        }
        if (tokens.Count < 2 || tokens[0] != "dotnet" || tokens[1] != "test")
        {
            reason = "expected a direct dotnet test invocation";
            return false;
        }
        string? selector = null;
        for (var i = 2; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.StartsWith("-p:", StringComparison.Ordinal) || token.StartsWith("-property:", StringComparison.Ordinal)) continue;
            var equals = token.IndexOf('=');
            var option = equals < 0 ? token : token[..equals];
            if (ValueOptions.Contains(option))
            {
                var value = equals >= 0 ? token[(equals + 1)..] : ++i < tokens.Count ? tokens[i] : "";
                if (value.Length == 0 || value.StartsWith('-'))
                {
                    reason = $"option '{option}' requires a value";
                    return false;
                }
                if (option is "-e" or "--environment")
                {
                    var separator = value.IndexOf('=');
                    if (separator < 1 || value[..separator].Contains('$'))
                    {
                        reason = "environment options require a literal NAME=VALUE assignment";
                        return false;
                    }
                    // dotnet applies CLI variables after inherited env; repeated
                    // assignments use the last value. Empty explicitly clears it.
                    // Match case-insensitively for the Windows CI test runners.
                    if (string.Equals(value[..separator], ExitCodeIgnoreVariable, StringComparison.OrdinalIgnoreCase))
                        exitCodeIgnore = value[(separator + 1)..];
                    continue;
                }
                if (option is not ("--project" or "--solution")) continue;
                if (selector is not null)
                {
                    reason = "multiple project/solution selectors are not supported";
                    return false;
                }
                selector = target = value;
            }
            else if (Switches.Contains(token)) continue;
            else if (token.StartsWith('-'))
            {
                reason = option switch
                {
                    "--list-tests" => "discovery-only commands do not execute tests",
                    "--help" or "-h" => "help-only commands do not execute tests",
                    "--ignore-exit-code" => "exit-code suppression is not accepted",
                    _ => $"option '{option}' is not supported by this wiring check",
                };
                return false;
            }
            else
            {
                if (selector is not null)
                {
                    reason = "multiple project/solution selectors are not supported";
                    return false;
                }
                selector = target = token;
            }
        }
        target = selector ?? ".";
        if (!target.Contains('$')) return true;
        reason = "project/solution selector is dynamic";
        return false;
    }

    private static bool TryTokenize(string text, out List<string> tokens)
    {
        tokens = [];
        if (text.StartsWith("& ", StringComparison.Ordinal)) text = text[2..].TrimStart();
        if (text.Contains("$(", StringComparison.Ordinal)) return false;
        var token = new StringBuilder();
        char quote = '\0';
        foreach (var ch in text)
        {
            if (quote != '\0')
            {
                if (ch == quote) quote = '\0';
                else token.Append(ch);
            }
            else if (ch is '\'' or '"') quote = ch;
            else if (ch is ';' or '|' or '&' or '<' or '>' or '`' or '#' or '(' or ')') return false;
            else if (char.IsWhiteSpace(ch))
            {
                if (token.Length == 0) continue;
                tokens.Add(token.ToString());
                token.Clear();
            }
            else token.Append(ch);
        }
        if (quote != '\0') return false;
        if (token.Length != 0) tokens.Add(token.ToString());
        return true;
    }
}
