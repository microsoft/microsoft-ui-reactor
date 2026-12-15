// `mur check --trace <path>` writer. Appends one JSON row per surfaced
// diagnostic to <path> alongside the normal stdout output. The agent never
// reads the trace; it is for offline mining (spec 037 / 038).
//
// Schema is the source of truth (mirrored in spec 038 §0.3):
//
//   { ts, code, severity, file, line, col, msg, receiver_type?, member?, mode }
//
// Constraints:
// - Source code text never appears in the trace. (`msg` is the diagnostic
//   message; bounded to 1024 chars to keep individual rows under the 2 KB cap
//   the unit test enforces.)
// - Absolute paths outside the project root are replaced with "<external>"
//   so traces never carry information about a user's machine layout.
// - Absolute paths inside the project root are normalized to project-relative
//   form (forward-slash separators) — same rationale: don't carry the
//   `C:\Users\<name>\...` prefix into a trace file that ships off-machine.
// - `mode` is always "iteration" until Phase 2 lands the ranker — present as
//   a stable schema field so traces written today join cleanly later.

using System.Text.Json;

namespace Microsoft.UI.Reactor.Cli.Check;

internal sealed class TraceWriter : IDisposable
{
    readonly StreamWriter writer;
    readonly string projectRoot;
    readonly string mode;

    public const int MaxMessageChars = 1024;
    /// <summary>Default mode tag when the writer is opened without an explicit
    /// mode. Phase-0 traces and unit tests that don't care about mode use this.</summary>
    public const string DefaultMode = "iteration";

    TraceWriter(StreamWriter writer, string projectRoot, string mode)
    {
        this.writer = writer;
        this.projectRoot = projectRoot;
        this.mode = mode;
    }

    public static TraceWriter Open(string path, string projectRoot, string mode = DefaultMode)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        var sw = new StreamWriter(stream) { AutoFlush = true };
        return new TraceWriter(sw, NormalizeRoot(projectRoot), mode);
    }

    public void Write(CheckCommand.Diag d)
    {
        var row = ToRow(d, projectRoot, mode);
        var json = JsonSerializer.Serialize(row, CliJsonContext.Default.TraceRow);
        writer.WriteLine(json);
    }

    /// <summary>
    /// Spec 038 §8 "Tracing": record the *full* effective `dotnet build`
    /// command line — including any defaults mur injected — at the head of
    /// the trace, so replays are bit-faithful even when default-merging
    /// changes between mur versions. Schema:
    ///
    ///   { ts, kind: "command", argv: ["dotnet", "build", ...], mode }
    ///
    /// Each value in `argv` is at most 256 chars (defensive truncation) to
    /// keep the row under the 2 KB cap the writer enforces on diag rows.
    /// </summary>
    public void WriteCommand(IReadOnlyList<string> effectiveBuildArgs, string mode)
    {
        var argv = new List<string>(effectiveBuildArgs.Count + 1) { "dotnet" };
        foreach (var a in effectiveBuildArgs)
            argv.Add(a.Length > 256 ? a[..256] : a);
        var row = new CommandRow(
            ts: DateTime.UtcNow.ToString("o"),
            kind: "command",
            argv: argv,
            mode: mode);
        var json = JsonSerializer.Serialize(row, CliJsonContext.Default.CommandRow);
        writer.WriteLine(json);
    }

    /// <summary>
    /// Spec 038 §3.1a residual — structured warning when the registry self-
    /// disables a rule because one of its declared targets did not resolve
    /// against the live compilation. The signal is for maintainers: a Reactor
    /// minor release that renames or removes a rule's target should be loud
    /// in trace logs the first time the agent runs `mur check` against the
    /// new package, not silent. Schema:
    ///
    ///   { ts, kind: "rule_self_disabled", rule, unresolved_target, mode }
    ///
    /// Stdout deliberately stays clean — agents don't read trace files, but
    /// the rule simply not firing is the only behavioral effect they see, so
    /// adding noise to their channel is counterproductive. Maintainer
    /// dashboards and post-run mining find this row instead.
    /// </summary>
    public void WriteRuleSelfDisabled(string ruleName, string unresolvedTarget)
    {
        var row = new RuleSelfDisabledRow(
            ts: DateTime.UtcNow.ToString("o"),
            kind: "rule_self_disabled",
            rule: ruleName,
            unresolved_target: unresolvedTarget,
            mode: mode);
        var json = JsonSerializer.Serialize(row, CliJsonContext.Default.RuleSelfDisabledRow);
        writer.WriteLine(json);
    }

    /// <summary>
    /// Spec 038 EC3-final watch-item: emit one structured row per Tier-3 rule
    /// fire so per-rule firing-rate audits are a 1-line grep against the trace
    /// JSONL instead of a multi-step content scan against agent tool outputs.
    /// Schema:
    ///
    ///   { ts, kind: "rule_fired", rule, code, confidence, evidence, file, line, mode }
    ///
    /// `evidence` is truncated to <see cref="MaxMessageChars"/> to keep the row
    /// under the 2 KB cap the writer enforces. Tier-2 suggestions deliberately
    /// do not emit this row — Tier-2 firing rates are derivable from telemetry
    /// (~/.mur/telemetry/*.jsonl); the trace event exists specifically to make
    /// Tier-3 rule firings discoverable without telemetry opt-in.
    /// </summary>
    public void WriteRuleFired(
        string ruleName,
        string code,
        double confidence,
        string evidence,
        string file,
        int line)
    {
        var ev = CutMessage(evidence);
        var row = new RuleFiredRow(
            ts: DateTime.UtcNow.ToString("o"),
            kind: "rule_fired",
            rule: ruleName,
            code: code,
            confidence: confidence,
            evidence: ev,
            file: SanitizePath(file, projectRoot),
            line: line,
            mode: mode);
        var json = JsonSerializer.Serialize(row, CliJsonContext.Default.RuleFiredRow);
        writer.WriteLine(json);
    }

    internal static TraceRow ToRow(CheckCommand.Diag d, string projectRoot, string mode = DefaultMode)
    {
        var msg = CutMessage(d.Message);
        return new TraceRow(
            ts: DateTime.UtcNow.ToString("o"),
            code: d.Code,
            severity: SeverityShort(d.Severity),
            file: SanitizePath(d.File, projectRoot),
            line: d.Line,
            col: d.Col,
            msg: msg,
            receiver_type: null,
            member: null,
            mode: mode);
    }

    static string SeverityShort(string sev) => sev switch
    {
        "error" => "E",
        "warning" => "W",
        "info" => "I",
        _ => sev,
    };

    static string NormalizeRoot(string root)
    {
        try { return Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch { return root; }
    }

    // Messages and evidence quote user source, so the cut must not split a surrogate
    // pair (an emoji or a CJK Extension B-G character) into invalid UTF-16.
    internal static string CutMessage(string s)
    {
        if (s.Length <= MaxMessageChars) return s;
        var end = char.IsHighSurrogate(s[MaxMessageChars - 1]) ? MaxMessageChars - 1 : MaxMessageChars;
        return s[..end];
    }

    internal static string SanitizePath(string raw, string projectRoot)
    {
        if (string.IsNullOrEmpty(raw)) return raw;
        if (!Path.IsPathRooted(raw))
            return raw.Replace('\\', '/'); // already relative — keep as-is, normalize separators
        string full;
        try { full = Path.GetFullPath(raw); }
        catch { return "<external>"; }
        var rootWithSep = projectRoot + Path.DirectorySeparatorChar;
        if (full.Equals(projectRoot, StringComparison.OrdinalIgnoreCase))
            return ".";
        if (full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            return full[rootWithSep.Length..].Replace('\\', '/');
        return "<external>";
    }

    public void Dispose() => writer.Dispose();

    internal sealed record TraceRow(
        string ts,
        string code,
        string severity,
        string file,
        int line,
        int col,
        string msg,
        string? receiver_type,
        string? member,
        string mode);

    internal sealed record CommandRow(
        string ts,
        string kind,
        IReadOnlyList<string> argv,
        string mode);

    internal sealed record RuleSelfDisabledRow(
        string ts,
        string kind,
        string rule,
        string unresolved_target,
        string mode);

    internal sealed record RuleFiredRow(
        string ts,
        string kind,
        string rule,
        string code,
        double confidence,
        string evidence,
        string file,
        int line,
        string mode);
}
