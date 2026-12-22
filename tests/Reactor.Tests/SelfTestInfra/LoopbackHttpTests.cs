using System.Runtime.CompilerServices;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.SelfTestInfra;

/// <summary>
/// Issue #1718: the loopback selftests start their servers through
/// <see cref="LoopbackHttp.RunWithinAsync{T}"/> / <see cref="LoopbackHttp.StartWithinAsync{T}"/>
/// so a stall fails one fixture instead of aborting the shard. These paths only run when a
/// real stall happens, so a green selftest run never reaches them.
/// </summary>
public sealed class LoopbackHttpStallTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Stall_ThrowsLoopbackStall_AndDisposesTheLateResultOnceItArrives()
    {
        using var gate = new ManualResetEventSlim();
        var disposed = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposeCount = 0;

        // Exactly LoopbackStallException: callers skip their own Dispose for it, because a
        // server's Dispose takes the lock its stalled Start still holds.
        var ex = await Assert.ThrowsAsync<LoopbackStallException>(() => LoopbackHttp.RunWithinAsync(
            () => { gate.Wait(); return 42; },
            Short,
            "probe step",
            r => { Interlocked.Increment(ref disposeCount); disposed.TrySetResult(r); }));

        Assert.Contains("probe step", ex.Message);
        Assert.Equal(0, Volatile.Read(ref disposeCount));
        gate.Set();
        Assert.Equal(42, await disposed.Task.WaitAsync(Generous, TestContext.Current.CancellationToken));
        Assert.Equal(1, Volatile.Read(ref disposeCount));
    }

    [Fact]
    public async Task SpentBudget_ThrowsPlainTimeout_WithoutStartingTheWork()
    {
        var started = false;

        // A plain TimeoutException, not a stall: nothing is running, so the caller may
        // dispose what it holds right away.
        await Assert.ThrowsAsync<TimeoutException>(() => LoopbackHttp.RunWithinAsync(
            () => started = true, TimeSpan.Zero, "start"));

        await Task.Delay(Short, TestContext.Current.CancellationToken);
        Assert.False(Volatile.Read(ref started));
    }

    [Fact]
    public async Task FailedStart_DisposesTheServerBeforeReturning()
    {
        var server = new FakeServer();

        await Assert.ThrowsAsync<InvalidOperationException>(() => LoopbackHttp.StartWithinAsync(
            server, _ => throw new InvalidOperationException("bind failed"), Generous, "start"));

        Assert.Equal(1, server.DisposeCount);
    }

    [Fact]
    public async Task StalledStart_LeavesTheServerAlone_UntilTheStartEnds()
    {
        using var gate = new ManualResetEventSlim();
        var server = new FakeServer();

        await Assert.ThrowsAsync<LoopbackStallException>(() => LoopbackHttp.StartWithinAsync(
            server, _ => gate.Wait(), Short, "start"));

        Assert.Equal(0, server.DisposeCount);
        gate.Set();
        await server.Disposed.Task.WaitAsync(Generous, TestContext.Current.CancellationToken);
        Assert.Equal(1, server.DisposeCount);
    }

    [Fact]
    public async Task StalledStartThatLaterFails_IsDisposedExactlyOnce()
    {
        using var gate = new ManualResetEventSlim();
        var server = new FakeServer();

        await Assert.ThrowsAsync<LoopbackStallException>(() => LoopbackHttp.StartWithinAsync(
            server, _ => { gate.Wait(); throw new InvalidOperationException("bind failed late"); }, Short, "start"));

        Assert.Equal(0, server.DisposeCount);
        gate.Set();
        await server.Disposed.Task.WaitAsync(Generous, TestContext.Current.CancellationToken);
        await Task.Delay(Short, TestContext.Current.CancellationToken);
        Assert.Equal(1, server.DisposeCount);
    }

    [Fact]
    public async Task DeadlineClient_ReportsARequestThatOutlivesTheFixtureBudget()
    {
        using var deadline = new FixtureDeadline(TimeSpan.FromMilliseconds(200));
        // The connect never completes, so only the deadline can end the request; the
        // client's own 15 s timeout is far longer than this test.
        using var client = LoopbackHttp.CreateClient(
            port: 9,
            connect: async (_, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                throw new InvalidOperationException("unreachable");
            },
            deadline: deadline);

        var ex = await Assert.ThrowsAsync<LoopbackStallException>(() => client.GetAsync("status", TestContext.Current.CancellationToken))
            .WaitAsync(Generous, TestContext.Current.CancellationToken);

        Assert.Contains("/status", ex.Message);
        Assert.InRange(deadline.Remaining, TimeSpan.MinValue, TimeSpan.Zero);
    }

    [Fact]
    public async Task DeadlineClient_ReportsABodyThatStallsAfterTheHeaders()
    {
        using var deadline = new FixtureDeadline(TimeSpan.FromMilliseconds(300));
        // Headers arrive at once and the body never does. HttpClient buffers the body after
        // the handler returns, under only its own 15 s timeout, so the deadline handler has
        // to buffer it itself.
        using var client = LoopbackHttp.CreateClient(
            port: 9,
            connect: (_, _) => ValueTask.FromResult<Stream>(new HeadersThenStallStream()),
            deadline: deadline);

        var ex = await Assert.ThrowsAsync<LoopbackStallException>(() => client.GetAsync("status", TestContext.Current.CancellationToken))
            .WaitAsync(Generous, TestContext.Current.CancellationToken);

        Assert.Contains("response body", ex.Message);
    }

    /// <summary>A connection that answers any request with headers for a 10-byte body, then stalls.</summary>
    private sealed class HeadersThenStallStream : Stream
    {
        private readonly byte[] _headers = "HTTP/1.1 200 OK\r\nContent-Length: 10\r\n\r\n"u8.ToArray();
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _sent;

        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_sent < _headers.Length)
            {
                var n = Math.Min(buffer.Length, _headers.Length - _sent);
                _headers.AsMemory(_sent, n).CopyTo(buffer);
                _sent += n;
                return n;
            }
            await _closed.Task.WaitAsync(cancellationToken);
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.CompletedTask;
        public override void Write(byte[] buffer, int offset, int count) { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            _closed.TrySetResult();
            base.Dispose(disposing);
        }
    }

    private sealed class FakeServer : IDisposable
    {
        private int _disposeCount;
        public int DisposeCount => Volatile.Read(ref _disposeCount);
        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Dispose()
        {
            Interlocked.Increment(ref _disposeCount);
            Disposed.TrySetResult();
        }
    }
}

/// <summary>
/// A stalled step that later faults must not surface as an unobserved task exception:
/// several fixtures count <see cref="TaskScheduler.UnobservedTaskException"/>, so it would
/// turn one stall into a failure in an unrelated fixture. The wait uses <c>Task.WhenAny</c>,
/// which doesn't observe the fault, so the late-result continuation must.
/// </summary>
[Collection("UnobservedTaskException")]
public sealed class LoopbackHttpLateFaultTests
{
    [Fact]
    public async Task StalledStepThatLaterFaults_IsObserved()
    {
        var marker = "late loopback fault " + Guid.NewGuid().ToString("N");
        var seen = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
        {
            if (e.Exception.InnerExceptions.Any(x => x.Message == marker)) Interlocked.Increment(ref seen);
        };
        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            await StallThenFaultAsync(marker);
            for (var i = 0; i < 10 && Volatile.Read(ref seen) == 0; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
            Assert.Equal(0, Volatile.Read(ref seen));
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    // Separate frame so nothing here keeps the faulted task reachable.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task StallThenFaultAsync(string marker)
    {
        using var gate = new ManualResetEventSlim();
        var threw = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Assert.ThrowsAsync<LoopbackStallException>(() => LoopbackHttp.RunWithinAsync<int>(
            () =>
            {
                gate.Wait();
                threw.TrySetResult();
                throw new InvalidOperationException(marker);
            },
            TimeSpan.FromMilliseconds(50),
            "start"));
        gate.Set();
        await threw.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        // Let the task fault and its continuation run.
        await Task.Delay(100, TestContext.Current.CancellationToken);
    }
}
