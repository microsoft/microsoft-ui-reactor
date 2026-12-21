// Port of windows-rs crates/tests/libs/reactor_perf/src/contexts.rs (`--workload contexts`).
//
// --count retained leaf components each read all --contexts values. The root provides every
// context; each leaf also gets its own value for the first --provider-depth of them. A driver
// alternates a broad update (the root's provided values change) and a local one (one leaf's
// own state changes), waiting for the target's commit each time, and checks that
// exactly the expected number of leaves re-rendered.
//
// Rust nests one provider node per overridden context. A Reactor element carries all of its
// provided values in one dictionary, so each leaf here has one provider holding
// --provider-depth values; the values each leaf reads are the same.

using System.Globalization;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using static Microsoft.UI.Reactor.Factories;

namespace StressPerf.LightUi;

internal static class ContextsWorkload
{
    public const string Title = "Reactor context benchmark";
    public const double ClientWidthDip = 700;
    public const double ClientHeightDip = 500;
    private const int Broad = -1;

    public static LightUiOptions Options { get; set; } = new();

    private sealed class Pending
    {
        public required int Target { get; init; }
        public required long Start { get; init; }
        public required long Bytes { get; init; }
        public required long Views { get; init; }
        public required long ExpectedViews { get; init; }
        public bool EffectRan { get; set; }
        public (double Ms, long Bytes)? Committed { get; set; }
    }

    private sealed record Sample(bool Broad, double Ms, long Bytes, long Live, long Private, long Working);

    public sealed class Shared(LightUiOptions options)
    {
        public LightUiOptions Options { get; } = options;
        public Context<int>[] Contexts { get; } = Enumerable.Range(0, options.ContextCount).Select(_ => new Context<int>(0)).ToArray();
        public Action? Root { get; set; }
        public Action?[] Leaves { get; } = new Action?[options.Count];
        public long Views { get; set; }

        private Pending? _pending;
        private readonly List<Sample> _samples = new(options.Cycles * 2);
        private int _step;

        /// <summary>The target's effect ran for the pending update (see <see cref="PassComplete"/>).</summary>
        public void Commit(int target)
        {
            if (_pending is { Committed: null } pending && pending.Target == target)
                pending.EffectRan = true;
        }

        /// <summary>
        /// Ends the interval at the end of the render pass whose effect matched: Reactor flushes a
        /// nested component's effects before its output is reconciled onto WinUI (see TaskViewer).
        /// </summary>
        public void PassComplete()
        {
            if (_pending is not { Committed: null, EffectRan: true } pending) return;
            if (Views - pending.Views != pending.ExpectedViews)
                Probe.Fail("contexts", $"unexpected leaf renders: {Views - pending.Views}, expected {pending.ExpectedViews}");
            pending.Committed = (Probe.MsSince(pending.Start), Probe.Bytes() - pending.Bytes);
        }

        /// <summary>contexts.rs Driver::update. Returns false once the report is written.</summary>
        public bool Tick()
        {
            if (_pending is { } pending)
            {
                if (pending.Committed is not { } committed)
                {
                    if (Probe.MsSince(pending.Start) >= 10_000)
                        throw new InvalidOperationException("context update did not commit");
                    return true;
                }
                if (_step > 2)
                {
                    var (privateBytes, workingSet) = StressPerf.Shared.ProcessMemory.Read();
                    _samples.Add(new Sample(pending.Target == Broad, committed.Ms, committed.Bytes, GC.GetTotalMemory(false), privateBytes, workingSet));
                }
                _pending = null;
            }
            if (_step == (Options.Cycles + 1) * 2)
            {
                File.WriteAllText(Probe.ReportPath("contexts"), Report());
                return false;
            }
            int target = _step % 2 == 1 ? (_step / 2) % Options.Count : Broad;
            var send = target == Broad ? Root : Leaves[target];
            _pending = new Pending
            {
                Target = target,
                Start = Probe.Now(),
                Bytes = Probe.Bytes(),
                Views = Views,
                ExpectedViews = target != Broad ? 1 : Options.ContextCount > Options.ProviderDepth ? Options.Count : 0,
            };
            (send ?? throw new InvalidOperationException($"no sender for target {target}"))();
            _step++;
            return true;
        }

        private string Report()
        {
            if (_samples.Count != Options.Cycles * 2)
                throw new InvalidOperationException($"expected {Options.Cycles * 2} samples, got {_samples.Count}");
            var inv = CultureInfo.InvariantCulture;
            var report = new StringBuilder();
            report.Append(inv, $"Context workload: {Options.Count} leaves, {Options.ContextCount} contexts, {Options.ProviderDepth} provider depth, {Options.Cycles} cycles\n");
            report.Append("One broad/local warmup cycle excluded. Commit excludes later layout/presentation.\n");
            report.Append("Live = managed heap bytes (GC.GetTotalMemory(false), includes uncollected garbage); private/working = process bytes at next timer tick.\n");
            report.Append("Bytes = managed bytes allocated on the UI thread through the effect; .NET has no allocation-call counter (calls n/a).\n");
            report.Append("action samples median_ms p95_ms mean_bytes mean_calls median_live median_private median_working live_first live_last\n");
            foreach (bool broad in new[] { true, false })
            {
                var samples = _samples.Where(s => s.Broad == broad).ToList();
                int n = samples.Count;
                var times = samples.Select(s => s.Ms).Order().ToList();
                var live = samples.Select(s => s.Live).Order().ToList();
                var priv = samples.Select(s => s.Private).Order().ToList();
                var working = samples.Select(s => s.Working).Order().ToList();
                report.Append(inv, $"{(broad ? "broad" : "local")} {n} {times[n / 2]:0.0000} {times[(n * 95 + 99) / 100 - 1]:0.0000} {samples.Sum(s => s.Bytes) / (double)n:0} n/a {live[n / 2]} {priv[n / 2]} {working[n / 2]} {samples[0].Live} {samples[n - 1].Live}\n");
            }
            return report.ToString();
        }
    }

    /// <summary>`.Provide()` for the first <paramref name="count"/> contexts, all with <paramref name="value"/>.</summary>
    private static Element ProvideFirst(Element element, Context<int>[] contexts, int count, int value)
    {
        for (int i = 0; i < count; i++)
            element = element.Provide(contexts[i], value);
        return element;
    }

    public sealed class Root : Component
    {
        private Shared? _shared;
        private Action? _send;

        public override Element Render()
        {
            var shared = _shared ??= new Shared(Options);
            if (shared.Root is null)
                ReactorApp.PrimaryWindow!.Host.OnRenderComplete = (_, _, _) => shared.PassComplete();
            var (counter, update) = UseReducer(0);
            shared.Root ??= _send ??= () => update(static n => n + 1);
            UseEffect(() => shared.Commit(Broad), counter);
            var forest = ProvideFirst(Component<Forest, Shared>(shared), shared.Contexts, shared.Contexts.Length, counter);
            return Grid([GridSize.Star()], [GridSize.Star()], forest, Component<Driver, Shared>(shared));
        }
    }

    public sealed class Forest : Component<Shared>
    {
        // Rust's Forest keeps its input and is never re-rendered; its leaves still see a broad
        // update because the provider above them changed. Reactor's component memo skip does
        // not look for context consumers below a skipped component, so with the default
        // ShouldUpdate a broad update commits with none of the leaves updated (they catch up
        // on the next pass that renders Forest). So Forest renders with its parent, and returns
        // the tree it built on its first render, as Rust's Forest keeps its one view: the
        // reconciler then skips each unchanged leaf by reference, and its context check sends
        // through exactly the leaves whose consumed values changed. Return to the default once
        // Reactor propagates context through component memo skips (#1917).
        protected override bool ShouldUpdate(Shared? oldProps, Shared? newProps) => true;

        private Element? _tree;

        public override Element Render() => _tree ??= Build(Props);

        private static Element Build(Shared shared)
        {
            var leaves = new Element[shared.Options.Count];
            for (int index = 0; index < leaves.Length; index++)
            {
                Element leaf = Component<Leaf, LeafProps>(new LeafProps(index, shared)).WithKey(index.ToString(CultureInfo.InvariantCulture));
                leaves[index] = ProvideFirst(leaf, shared.Contexts, shared.Options.ProviderDepth, index);
            }
            return ScrollViewer(VStack(0, leaves));
        }
    }

    public sealed record LeafProps(int Index, Shared Shared);

    public sealed class Leaf : Component<LeafProps>
    {
        private Action? _send;

        public override Element Render()
        {
            var (index, shared) = Props;
            var (counter, update) = UseReducer(0);
            if (_send is null)
            {
                _send = () => update(static n => n + 1);
                shared.Leaves[index] = _send;
            }
            shared.Views++;
            int sum = 0;
            foreach (var context in shared.Contexts)
                sum += UseContext(context);
            UseEffect(() => shared.Commit(index), counter);
            return TextBlock(index.ToString(CultureInfo.InvariantCulture) + ": " + sum.ToString(CultureInfo.InvariantCulture) + "/" + counter.ToString(CultureInfo.InvariantCulture));
        }
    }

    public sealed class Driver : Component<Shared>
    {
        public override Element Render()
        {
            var shared = Props;
            UseEffect(() =>
            {
                var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
                timer.Interval = Probe.Tick;
                timer.IsRepeating = false;
                timer.Tick += (t, _) => Probe.Guard("contexts", () =>
                {
                    if (shared.Tick())
                        t.Start();
                    else
                        Probe.Exit();
                });
                timer.Start();
                return timer.Stop;
            }, Array.Empty<object>());
            return Grid([GridSize.Star()], [GridSize.Star()]).Width(0).Height(0);
        }
    }
}
