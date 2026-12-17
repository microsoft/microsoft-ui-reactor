// Reactor AppTests Host — unified test host app for Appium/WinAppDriver UI tests.
// Normal mode: Shows fixture navigator UI for manual testing and Appium interactive tests.
// Self-test mode (--self-test): Runs all non-interactive fixtures in-process at CPU speed
//   using VisualTreeHelper, outputs TAP results to stdout, exits.

using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.AppTests.Host;
using Microsoft.UI.Reactor.AppTests.Host.DevtoolsStress;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Reactor.Tests.Shared;

// `--shard <k>/<n>` selects one CI slice of the selftest corpus, for both `--list-fixtures` and
// `--self-test`, so discovery and execution see the same set. A malformed spec exits 2 before
// anything runs: failing open would run all or none of the suite while still looking sharded.
SelfTestShard? shard = null;
var shardIdx = Array.IndexOf(args, SelfTestShard.Flag);
if (shardIdx >= 0)
{
    var spec = shardIdx + 1 < args.Length ? args[shardIdx + 1] : null;
    if (!SelfTestShard.TryParse(spec, out var parsedShard, out var shardError))
    {
        Console.Error.WriteLine($"{SelfTestShard.Flag}: {shardError}");
        Environment.Exit(2);
    }
    shard = parsedShard;
}

if (args.Contains("--list-fixtures"))
{
    // Fast path: emit the selftest fixture registry, one name per line, and exit.
    // Used by Reactor.SelfTests to discover fixtures without launching WinUI.
    //
    // Deliberately the CURRENT TIER's corpus, not the whole registry: a fixture this host
    // cannot run must not get a test case that could only ever report "skipped" (issue #1154).
    // The two wrappers' list parsers both drop `#` lines, so the trailer below is inert to
    // discovery while still naming the exclusions for a human running this by hand.
    var corpus = SelfTestFixtureRegistry.FixturesForCurrentTier;
    var listed = shard is { } listShard ? listShard.Select(corpus) : corpus;
    foreach (var name in listed)
        Console.WriteLine(name);
    if (shard is { } reportedShard)
        Console.WriteLine($"{SelfTestShard.Marker}{reportedShard}: {listed.Length} of {corpus.Length} fixtures");
    SelfTestRunner.WriteNotApplicableTrailer();
    return;
}

if (args.Contains(ShutdownPolicyProbe.Flag))
{
    // Issue #1204 — one-window process-lifetime probe. Reports via exit code
    // whether the event loop outlived its last window; see ShutdownPolicyProbe.
    Environment.Exit(ShutdownPolicyProbe.Run(args));
}

if (args.Contains(ShutdownPolicyGateProbe.Flag))
{
    // Issue #1204 — the ownership gate's negative case, which needs a process
    // whose Application is NOT a ReactorApplication.
    Environment.Exit(ShutdownPolicyGateProbe.Run());
}

if (args.Contains(ThemeRefProbe.Flag))
{
    // Issue #1534 — a theme-resource read for the other theme, in a process where nothing
    // else has touched the theme dictionaries yet; see ThemeRefProbe.
    Environment.Exit(ThemeRefProbe.Run(args));
}

if (args.Contains(Microsoft.UI.Reactor.AppTests.Host.DevtoolsStress.ScreenshotProbe.Flag))
{
    // Issue #1769 — where the devtools screenshot tool spends its time; see ScreenshotProbe.
    Environment.Exit(Microsoft.UI.Reactor.AppTests.Host.DevtoolsStress.ScreenshotProbe.Run(args));
}

if (args.Contains("--self-test"))
{
    var filterIdx = Array.IndexOf(args, "--filter");
    if (filterIdx >= 0 && filterIdx + 1 < args.Length)
        SelfTestRunner.Filter = args[filterIdx + 1];
    SelfTestRunner.Shard = shard;
    if (args.Contains("--no-aot-skip"))
        SelfTestRunner.SkipAotPatterns = false;
    SelfTestRunner.RunAll();
    // Unreachable in practice: RunAll terminates the process from inside the
    // dispatcher via SelfTestRunner.EndProcessImmediately (a teardown-free
    // TerminateProcess — issue #680). This Environment.Exit is only a last-resort
    // fallback if the message loop ever unwinds without that hard exit firing.
    Environment.Exit(SelfTestRunner.ExitCode);
}
else if (args.Contains("--devtools-stress"))
{
    DevtoolsStressRunner.Run(args);
}
else if (args.Contains("--devtools-stress-e2e"))
{
    DevtoolsStressE2ERunner.Run(args);
}
else if (args.Contains("--stress-child"))
{
    // Child process spawned by the E2E stress parent. Goes through the real
    // ReactorApp.Run<T> path with Reactor.DevtoolsSupport enabled so that
    // --devtools run triggers TryRunDevtools → RunRunSubverb → full MCP init
    // (tool registration + AnnounceReady). That is the same code the
    // customer hits when they launch their app with --devtools.
    ReactorApp.Run<Microsoft.UI.Reactor.AppTests.Host.DevtoolsStress.StressChild>(
        "Stress Child", width: 320, height: 160);
}
else
    ReactorApp.Run<TestHost>(
        "Reactor Test Host",
        width: 1200,
        height: 800,
        // Spec 045 — register the native docking interop so docking E2E
        // fixtures (DockingInput_*) realize their tab/splitter chrome.
        configure: host => Microsoft.UI.Reactor.Docking.Native.DockingNativeInterop.Register(host.Reconciler));
