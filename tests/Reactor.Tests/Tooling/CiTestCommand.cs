using System.Text;

namespace Microsoft.UI.Reactor.Tests.Tooling;

/// <summary>Recognize one direct test invocation, never a matching line inside an arbitrary script.</summary>
internal static class CiTestCommand
{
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

    internal static bool TryGetTarget(string run, out string target)
    {
        target = ".";
        var command = new StringBuilder();
        var continued = false;
        foreach (var line in run.Split('\n'))
        {
            var text = line.Trim();
            if (text.Length == 0 || text.StartsWith('#')) continue;
            // Multiple commands can mask dotnet's exit code in pwsh. Only an
            // explicit line continuation belongs to the same invocation.
            if (command.Length != 0 && !continued) return false;
            continued = text.EndsWith('`') || text.EndsWith('\\');
            command.Append(continued ? text[..^1] : text).Append(' ');
        }
        if (continued || !TryTokenize(command.ToString().Trim(), out var tokens)) return false;
        if (tokens.Count < 2 || tokens[0] != "dotnet" || tokens[1] != "test") return false;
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
                if (value.Length == 0 || value.StartsWith('-')) return false;
                if (option is "--project" or "--solution")
                {
                    if (selector is not null) return false;
                    selector = value;
                }
            }
            else if (Switches.Contains(token)) continue;
            else if (token.StartsWith('-')) return false; // includes discovery/help and exit-code suppression
            else
            {
                if (selector is not null) return false;
                selector = token;
            }
        }
        target = selector ?? ".";
        return !target.Contains('$'); // matrix/env paths require an explicit, reviewable execution contract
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
