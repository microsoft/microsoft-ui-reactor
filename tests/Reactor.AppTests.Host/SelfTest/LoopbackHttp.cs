using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest;

/// <summary>
/// Shared plumbing for the selftests that run a loopback HTTP server (the devtools MCP
/// server and the preview capture server). Issue #1718: the first use of that path in a
/// JIT-compiled host has stalled for up to 53 s on hosted runners, synchronously on the UI
/// thread, which turned one fixture into a <c>_TIMEOUT</c> or <c>HANG_DETECTED</c> that
/// aborted the whole shard.
/// </summary>
internal static class LoopbackHttp
{
    /// <summary>
    /// Client timeout for a fixture's request. Longer than the devtools server's longest
    /// dispatcher bound (<c>screenshot</c>, 10 s), so a slow tool reaches the fixture as the
    /// server's structured error rather than a client-side <see cref="TaskCanceledException"/>.
    /// </summary>
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long a fixture's server bring-up and requests may take in total. It ends before
    /// the runner's default 30 s <c>FixtureTimeout</c>, so a stall fails its own fixture
    /// (<c>_CRASH</c>) instead of a <c>_TIMEOUT</c>, which aborts the rest of the shard.
    /// </summary>
    internal static readonly TimeSpan FixtureBudget = TimeSpan.FromSeconds(25);

    /// <summary>
    /// A client for a server on <c>127.0.0.1</c> that skips the system proxy (the hosted
    /// image has proxy auto-detect on, which puts a WinHTTP lookup in every request's path)
    /// and follows no redirects. Each request is bounded by <paramref name="timeout"/>
    /// (default <see cref="RequestTimeout"/>) and, when given, by what is left of
    /// <paramref name="deadline"/>, so a fixture's requests together can't outlast its budget.
    /// </summary>
    internal static HttpClient CreateClient(
        int port,
        TimeSpan? timeout = null,
        Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>>? connect = null,
        FixtureDeadline? deadline = null)
    {
        var sockets = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false };
        if (connect is not null) sockets.ConnectCallback = connect;
        HttpMessageHandler handler = deadline is null ? sockets : new DeadlineHandler(deadline, sockets);
        return new HttpClient(handler)
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
            Timeout = timeout ?? RequestTimeout,
        };
    }

    /// <summary>
    /// Cancels a request when its fixture's deadline passes and reports that as a
    /// <see cref="LoopbackStallException"/> naming the request, instead of a bare
    /// <see cref="TaskCanceledException"/>. The response body is buffered here, under the
    /// deadline: the inner handler returns at the headers, and the body
    /// <see cref="HttpClient"/> buffers afterwards would otherwise be bounded only by its
    /// own timeout.
    /// </summary>
    private sealed class DeadlineHandler(FixtureDeadline deadline, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
            var awaiting = "response";
            try
            {
                var response = await base.SendAsync(request, linked.Token);
                awaiting = "response body";
                try
                {
                    await response.Content.LoadIntoBufferAsync(linked.Token);
                }
                catch
                {
                    // The caller gets the response only once its body is buffered.
                    response.Dispose();
                    throw;
                }
                return response;
            }
            catch (OperationCanceledException ex) when (deadline.Token.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new LoopbackStallException(
                    $"{request.Method} {request.RequestUri?.AbsolutePath} got no {awaiting} " +
                    $"before the {deadline.Budget.TotalSeconds:0} s fixture budget ran out (t={deadline.ElapsedMs} ms).", ex);
            }
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> on the thread pool and waits at most
    /// <paramref name="budget"/> for it, so a stall can neither block the UI thread nor
    /// outlast the fixture. On timeout it throws <see cref="LoopbackStallException"/>; the
    /// work keeps running and, if it later succeeds, <paramref name="disposeIfLate"/> gets
    /// its result on the thread pool, while a late fault is observed. Work that finishes just
    /// as the budget runs out is treated as late, so its result is still disposed. A budget
    /// that is already spent throws a plain <see cref="TimeoutException"/> without starting
    /// the work.
    /// </summary>
    internal static async Task<T> RunWithinAsync<T>(Func<T> work, TimeSpan budget, string what, Action<T>? disposeIfLate = null)
    {
        if (budget <= TimeSpan.Zero)
            throw new TimeoutException($"{what} was not started: the fixture budget is already spent.");
        var started = Stopwatch.GetTimestamp();
        var task = Task.Run(work);
        using var timer = new CancellationTokenSource();
        // WhenAny, not WaitAsync: which task won decides it, so a timeout can't be misread
        // when the work completes while the timeout is being handled.
        if (await Task.WhenAny(task, Task.Delay(budget, timer.Token)) == task)
        {
            timer.Cancel();
            return await task;
        }
        _ = task.ContinueWith(
            t =>
            {
                if (t.IsCompletedSuccessfully) disposeIfLate?.Invoke(t.Result);
                else _ = t.Exception; // observed, so it can't fail an unrelated fixture (LoopbackHttpLateFaultTests)
            },
            TaskScheduler.Default);
        throw new LoopbackStallException(
            $"{what} did not finish within {budget.TotalMilliseconds:0} ms " +
            $"(fixture budget {FixtureBudget.TotalSeconds:0} s, waited {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms).");
    }

    /// <summary>
    /// Starts <paramref name="server"/> with <see cref="RunWithinAsync{T}"/> and returns it.
    /// The server is disposed exactly once on every path other than success: right away if
    /// the budget is already spent, by the worker if <c>Start</c> throws (in time or late),
    /// and on the thread pool if a stalled <c>Start</c> later succeeds. A server's
    /// <c>Dispose</c> takes the lock its <c>Start</c> holds, so it never waits on the UI thread.
    /// </summary>
    internal static async Task<T> StartWithinAsync<T>(T server, Action<T> start, TimeSpan budget, string what)
        where T : IDisposable
    {
        if (budget <= TimeSpan.Zero)
        {
            server.Dispose();
            throw new TimeoutException($"{what} was not started: the fixture budget is already spent.");
        }
        return await RunWithinAsync(
            () =>
            {
                try
                {
                    start(server);
                }
                catch
                {
                    server.Dispose();
                    throw;
                }
                return server;
            },
            budget,
            what,
            s => s.Dispose());
    }
}

/// <summary>
/// A loopback server step outlived its budget. The step is still running on the thread pool.
/// </summary>
internal sealed class LoopbackStallException : TimeoutException
{
    internal LoopbackStallException(string message) : base(message) { }
    internal LoopbackStallException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// One fixture's share of <see cref="LoopbackHttp.FixtureBudget"/>, started when the fixture
/// starts. Pass <see cref="Remaining"/> to each server step and the deadline to
/// <see cref="LoopbackHttp.CreateClient"/>, so bring-up and requests together end before the
/// runner's 30 s <c>FixtureTimeout</c>.
/// </summary>
internal sealed class FixtureDeadline : IDisposable
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _cts;

    internal FixtureDeadline(TimeSpan? budget = null)
    {
        Budget = budget ?? LoopbackHttp.FixtureBudget;
        _cts = new CancellationTokenSource(Budget);
    }

    internal TimeSpan Budget { get; }

    /// <summary>What is left of <see cref="Budget"/>; zero or less when spent.</summary>
    internal TimeSpan Remaining => Budget - _clock.Elapsed;

    internal long ElapsedMs => _clock.ElapsedMilliseconds;

    /// <summary>Cancelled when <see cref="Budget"/> runs out.</summary>
    internal CancellationToken Token => _cts.Token;

    public void Dispose() => _cts.Dispose();
}

/// <summary>
/// What the process did between two points: <c>cpu</c> (process CPU time, all threads),
/// <c>jit</c> (methods compiled / time compiling, all threads; zero under NativeAOT),
/// <c>asm</c> (assemblies loaded), <c>gc</c> (GC pause time) and <c>tp</c> (thread-pool
/// threads / queued work items, at the later point). A span that is mostly <c>jit</c> is
/// paying for first use; one with little <c>cpu</c> was waiting.
/// </summary>
internal readonly record struct ProcessCounters(
    TimeSpan Cpu, long JitMethods, TimeSpan JitTime, int Assemblies, TimeSpan GcPause, int PoolThreads, long PoolPending)
{
    internal static ProcessCounters Now() => new(
        Environment.CpuUsage.TotalTime,
        global::System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: false),
        global::System.Runtime.JitInfo.GetCompilationTime(currentThread: false),
        AppDomain.CurrentDomain.GetAssemblies().Length,
        GC.GetTotalPauseDuration(),
        ThreadPool.ThreadCount,
        ThreadPool.PendingWorkItemCount);

    internal string Since(ProcessCounters before) =>
        $"cpu=+{(Cpu - before.Cpu).TotalMilliseconds:0}ms " +
        $"jit=+{JitMethods - before.JitMethods}/+{(JitTime - before.JitTime).TotalMilliseconds:0}ms " +
        $"asm=+{Assemblies - before.Assemblies} " +
        $"gc=+{(GcPause - before.GcPause).TotalMilliseconds:0}ms " +
        $"tp={PoolThreads}/{PoolPending}";

    /// <summary>
    /// Whether a CLR profiler is attached (the Coverage lane's <c>dotnet-coverage collect</c>
    /// sets <c>CORECLR_ENABLE_PROFILING</c>), whether this assembly's JIT optimizer is off
    /// (Debug), and whether code is JIT-compiled at all (not under NativeAOT).
    /// </summary>
    internal static string DescribeRuntime()
    {
        var profiler = Environment.GetEnvironmentVariable("CORECLR_ENABLE_PROFILING") == "1" ? "on" : "off";
        var debuggable = Attribute.GetCustomAttribute(
            typeof(ProcessCounters).Assembly, typeof(DebuggableAttribute)) as DebuggableAttribute;
        var optimized = debuggable?.IsJITOptimizerDisabled == true ? "off" : "on";
        var jit = RuntimeFeature.IsDynamicCodeCompiled ? "on" : "off";
        return $"profiler={profiler} optimizer={optimized} jit={jit}";
    }

    /// <summary>
    /// The per-user settings .NET's system proxy reads: an <c>autoDetect</c> or <c>pac</c> of
    /// on makes every request through a default handler call <c>WinHttpGetProxyForUrl</c>,
    /// loopback included. Read from the registry, not <c>HttpClient.DefaultProxy</c>, whose
    /// first access can itself block.
    /// </summary>
    internal static string DescribeSystemProxy()
    {
        try
        {
            using var key = global::Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            using var connections = key?.OpenSubKey("Connections");
            // Byte 8 of DefaultConnectionSettings holds the PROXY_TYPE_* flags; 0x08 is AUTO_DETECT.
            var autoDetect = connections?.GetValue("DefaultConnectionSettings") is byte[] { Length: > 8 } settings
                ? ((settings[8] & 0x08) != 0 ? "on" : "off")
                : "unset";
            var pac = string.IsNullOrEmpty(key?.GetValue("AutoConfigURL") as string) ? "off" : "on";
            var manual = key?.GetValue("ProxyEnable") is int enabled && enabled != 0 ? "on" : "off";
            return $"autoDetect={autoDetect} pac={pac} manual={manual}";
        }
        catch (Exception ex) when (ex is global::System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return $"unknown ({ex.GetType().Name})";
        }
    }
}

/// <summary>
/// Takes at most one heap dump of the host per process while the loopback warm-up is stalled,
/// so the stalled stack can be read afterwards (issue #1718: the cause of the stall is
/// unknown). Only the warm-up arms it: a dump suspends the process while it is written, and
/// the warm-up is the one loopback step no fixture timeout is counting. Off unless
/// <see cref="DirVariable"/> names a directory; CI sets it in the lanes that have stalled,
/// and prints the dump's stacks on the runner without publishing it
/// (<c>Show-LoopbackStallDumps.ps1</c>). NativeAOT has no diagnostics server, and that lane
/// has never stalled.
/// </summary>
internal static class StallDump
{
    internal const string DirVariable = "REACTOR_SELFTEST_DIAG_DIR";
    internal const string Marker = "# Loopback stall: ";

    /// <summary>How long a step must have been running before the dump is taken.</summary>
    internal static readonly TimeSpan Threshold = TimeSpan.FromSeconds(10);

    private static int s_taken;

    /// <summary>
    /// Starts a timer that takes the dump if the returned handle isn't disarmed within
    /// <see cref="Threshold"/>. Disarm with <see cref="Armed.DisarmAsync"/>, which also waits
    /// for a dump that had already started, so its process pause can't spill into whatever
    /// runs next.
    /// </summary>
    internal static Armed Arm(string what)
    {
        var dir = Environment.GetEnvironmentVariable(DirVariable);
        if (string.IsNullOrWhiteSpace(dir) || Volatile.Read(ref s_taken) != 0) return Armed.None;
        var cts = new CancellationTokenSource();
        var pending = Task.Delay(Threshold, cts.Token).ContinueWith(
            _ => Take(dir, what),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.Default);
        return new Armed(cts, pending);
    }

    internal sealed class Armed
    {
        internal static readonly Armed None = new(null, Task.CompletedTask);

        private readonly CancellationTokenSource? _cts;
        private readonly Task _pending;

        internal Armed(CancellationTokenSource? cts, Task pending)
        {
            _cts = cts;
            _pending = pending;
        }

        /// <summary>
        /// Stops the timer, then waits for the dump if the timer had already fired
        /// (<see cref="Take"/> bounds the dump at 120 s).
        /// </summary>
        internal async Task DisarmAsync()
        {
            if (_cts is null) return;
            _cts.Cancel();
            try
            {
                await _pending;
            }
            catch (OperationCanceledException)
            {
                // Disarmed before the threshold: no dump.
            }
            _cts.Dispose();
        }
    }

    private static void Take(string dir, string what)
    {
        if (Interlocked.Exchange(ref s_taken, 1) != 0) return;
        var prefix = $"{Marker}{what} still running after {Threshold.TotalSeconds:0} s; ";
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            Console.WriteLine(prefix + "NativeAOT has no diagnostics server, so no dump.");
            return;
        }
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.GetFullPath(Path.Join(dir, $"loopback-stall-{Environment.ProcessId}.dmp"));
            var result = RequestDump(path);
            Console.WriteLine(result == 0 && File.Exists(path)
                ? prefix + $"dump written to {path}"
                : prefix + $"the runtime refused the dump (0x{result:X8}).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            Console.WriteLine(prefix + $"taking the dump failed: {ex.GetType().Name}: {ex.Message}");
        }
        Console.Out.Flush();
    }

    /// <summary>
    /// Asks this process's own runtime for a heap dump through its diagnostics server: the
    /// <c>Dump</c> command set's <c>CreateCoreDump</c> command, which <c>dotnet-dump collect</c>
    /// also sends. The message layout is the one in dotnet/diagnostics
    /// <c>documentation/design-docs/ipc-protocol.md</c>. It goes through the runtime rather
    /// than launching <c>createdump</c> directly because <c>createdump</c> from .NET 9 on
    /// rejects a pid argument (it prints "The pid argument is no longer supported"). Returns
    /// the runtime's HRESULT.
    /// </summary>
    private static uint RequestDump(string path)
    {
        const byte DumpCommandSet = 0x01, CreateCoreDump = 0x01, ServerCommandSet = 0xFF, ServerOk = 0x00;
        const uint WithHeap = 2;

        var payload = new MemoryStream();
        using (var w = new BinaryWriter(payload, global::System.Text.Encoding.Unicode, leaveOpen: true))
        {
            w.Write((uint)(path.Length + 1));
            w.Write(path.ToCharArray());
            w.Write('\0');
            w.Write(WithHeap);
            w.Write(0u); // diagnostics: off
        }
        var message = new MemoryStream();
        using (var w = new BinaryWriter(message))
        {
            w.Write("DOTNET_IPC_V1\0"u8);
            w.Write((ushort)(20 + payload.Length));
            w.Write(DumpCommandSet);
            w.Write(CreateCoreDump);
            w.Write((ushort)0);
            w.Write(payload.ToArray());
        }

        using var pipe = new global::System.IO.Pipes.NamedPipeClientStream(
            ".", $"dotnet-diagnostic-{Environment.ProcessId}", global::System.IO.Pipes.PipeDirection.InOut);
        pipe.Connect(5_000);
        pipe.Write(message.ToArray());
        pipe.Flush();

        // Response: 20-byte header, then a uint32 HRESULT for both OK and error.
        var response = new byte[24];
        var read = 0;
        var readTask = Task.Run(() =>
        {
            while (read < response.Length)
            {
                var n = pipe.Read(response, read, response.Length - read);
                if (n == 0) break;
                read += n;
            }
        });
        try
        {
            // An awaiter, not Task.Wait: a failed read surfaces as its own IOException (which
            // Take reports) rather than an AggregateException.
            readTask.WaitAsync(TimeSpan.FromSeconds(120)).GetAwaiter().GetResult();
        }
        catch (TimeoutException) when (!readTask.IsCompleted)
        {
            throw new TimeoutException("The runtime did not answer the dump request within 120 s.");
        }
        if (read < response.Length)
            throw new IOException($"The runtime closed the diagnostics pipe after {read} bytes.");
        var hresult = BitConverter.ToUInt32(response, 20);
        return response[16] == ServerCommandSet && response[17] == ServerOk ? hresult : (hresult == 0 ? 0x80004005u : hresult);
    }
}
