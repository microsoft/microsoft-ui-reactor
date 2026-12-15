using Microsoft.UI.Reactor.Core;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Core;

/// <summary>
/// Headless coverage for the render-error hook plumbing (issue #1291). Everything that needs a
/// live WinUI control (built-in fallback, host content swap, dispose) is in the selftest
/// <c>RenderErrorHandlerFixtures</c>.
/// </summary>
[Collection("RenderErrorGlobals")]
public class RenderErrorDispatchTests
{
    private sealed record ProbeElement(string Text) : Element;

    private static RenderError NewError(Exception? ex = null, RenderErrorSource source = RenderErrorSource.ComponentRender) =>
        new(ex ?? new InvalidOperationException("boom"), source, "Probe", isHostLevel: false);

    private static void WithUnhandledCallback(Func<Exception, bool>? callback, Action body)
    {
        var previous = ReactorApplication.OnUnhandledException;
        ReactorApplication.OnUnhandledException = callback;
        // The in-flight marker is thread-static; scope it so it can't leak into the next test.
        using var scope = RenderErrorDispatch.EnterPropagationScope();
        try { body(); }
        finally { ReactorApplication.OnUnhandledException = previous; }
    }

    // ── RenderError ──────────────────────────────────────────────────────────

    [Fact]
    public void RenderError_Exposes_Its_Inputs_And_Starts_Unpropagated()
    {
        var ex = new InvalidOperationException("boom");
        var error = new RenderError(ex, RenderErrorSource.Effects, "MyComponent", isHostLevel: true);

        Assert.Same(ex, error.Exception);
        Assert.Equal(RenderErrorSource.Effects, error.Source);
        Assert.Equal("MyComponent", error.ComponentName);
        Assert.True(error.IsHostLevel);
        Assert.False(error.IsPropagationRequested);

        error.Propagate();
        Assert.True(error.IsPropagationRequested);
    }

    [Fact]
    public void RenderError_Rejects_Null_Exception() =>
        Assert.Throws<ArgumentNullException>(() => new RenderError(null!, RenderErrorSource.Reconcile, null, isHostLevel: true));

    // ── InvokeHandler outcome table ─────────────────────────────────────────

    [Fact]
    public void InvokeHandler_No_Handler_Is_BuiltIn()
    {
        var outcome = RenderErrorDispatch.InvokeHandler(null, NewError(), logger: null, out var element);

        Assert.Equal(RenderErrorDispatch.Outcome.BuiltIn, outcome);
        Assert.Null(element);
    }

    [Fact]
    public void InvokeHandler_Null_Return_Is_BuiltIn()
    {
        var outcome = RenderErrorDispatch.InvokeHandler(_ => null, NewError(), logger: null, out var element);

        Assert.Equal(RenderErrorDispatch.Outcome.BuiltIn, outcome);
        Assert.Null(element);
    }

    [Fact]
    public void InvokeHandler_Returns_The_App_Element_And_Passes_The_Error_Through()
    {
        var error = NewError();
        RenderError? seen = null;
        var probe = new ProbeElement("custom");

        var outcome = RenderErrorDispatch.InvokeHandler(e => { seen = e; return probe; }, error, logger: null, out var element);

        Assert.Equal(RenderErrorDispatch.Outcome.AppElement, outcome);
        Assert.Same(probe, element);
        Assert.Same(error, seen);
    }

    [Fact]
    public void InvokeHandler_A_Throwing_Handler_Fails_Closed_Not_To_The_Detailed_Fallback()
    {
        var outcome = RenderErrorDispatch.InvokeHandler(
            _ => throw new InvalidOperationException("handler bug"), NewError(), logger: null, out var element);

        Assert.Equal(RenderErrorDispatch.Outcome.HandlerFailed, outcome);
        Assert.Null(element);
    }

    [Fact]
    public void InvokeHandler_Propagate_Wins_Over_A_Returned_Element()
    {
        var outcome = RenderErrorDispatch.InvokeHandler(
            e => { e.Propagate(); return new ProbeElement("ignored"); }, NewError(), logger: null, out _);

        Assert.Equal(RenderErrorDispatch.Outcome.Propagate, outcome);
    }

    [Fact]
    public void InvokeHandler_Propagate_Then_Throw_Cancels_The_Propagation()
    {
        var error = NewError();

        var outcome = RenderErrorDispatch.InvokeHandler(
            e => { e.Propagate(); throw new InvalidOperationException("after propagate"); }, error, logger: null, out _);

        Assert.Equal(RenderErrorDispatch.Outcome.HandlerFailed, outcome);
        Assert.False(error.IsPropagationRequested);
    }

    // ── Resolution + guard ───────────────────────────────────────────────────

    [Fact]
    public void Resolve_Host_Handler_Wins_Then_App_Default_Then_Null()
    {
        var previous = ReactorApp.DefaultRenderErrorHandler;
        try
        {
            RenderErrorHandler hostHandler = _ => new ProbeElement("host");
            RenderErrorHandler appDefault = _ => new ProbeElement("default");

            ReactorApp.DefaultRenderErrorHandler = null;
            Assert.Null(RenderErrorDispatch.Resolve(null));
            Assert.Same(hostHandler, RenderErrorDispatch.Resolve(hostHandler));

            ReactorApp.DefaultRenderErrorHandler = appDefault;
            Assert.Same(appDefault, RenderErrorDispatch.Resolve(null));
            Assert.Same(hostHandler, RenderErrorDispatch.Resolve(hostHandler));
        }
        finally
        {
            ReactorApp.DefaultRenderErrorHandler = previous;
        }
    }

    [Fact]
    public void Guard_Wraps_The_App_Element_In_A_Boundary_Whose_Fallback_Is_The_Neutral_One()
    {
        var probe = new ProbeElement("custom");

        var guarded = RenderErrorDispatch.Guard(probe);

        var boundary = Assert.IsType<FallbackGuardElement>(guarded);
        Assert.IsAssignableFrom<ErrorBoundaryElement>(guarded);
        Assert.Same(probe, boundary.Child);
        Assert.True(RenderErrorDispatch.IsAppFallback(guarded));
        Assert.False(RenderErrorDispatch.IsAppFallback(new ErrorBoundaryElement(probe, _ => probe)));
        Assert.False(RenderErrorDispatch.IsAppFallback(null));
        // Method-group identity: the guard must degrade to the detail-free placeholder, never
        // to ErrorFallback.BuildElement (which renders the exception text).
        Assert.Equal(nameof(ErrorFallback.BuildSafeElement), boundary.Fallback.Method.Name);
    }

    // ── Built-in fallback detail gate ───────────────────────────────────────

    private const string RenderErrorDetailsSwitch = "Reactor.RenderErrorDetails";

    // The switch is process-wide AppContext state (this suite's own runtimeconfig sets it from
    // its build configuration): set it for the body, then put back what was there.
    private static void WithRenderErrorDetailsSwitch(bool value, Action body)
    {
        bool original = AppContext.TryGetSwitch(RenderErrorDetailsSwitch, out var on) && on;
        AppContext.SetSwitch(RenderErrorDetailsSwitch, value);
        try { body(); }
        finally { AppContext.SetSwitch(RenderErrorDetailsSwitch, original); }
    }

    [Fact]
    public void ShowsDetails_Follows_The_Build_Switch_Or_The_Debugger()
    {
        WithRenderErrorDetailsSwitch(true, () => Assert.True(ErrorFallback.ShowsDetails));
        // Switch off: only an attached debugger shows details.
        WithRenderErrorDetailsSwitch(false,
            () => Assert.Equal(global::System.Diagnostics.Debugger.IsAttached, ErrorFallback.ShowsDetails));
    }

    [Fact]
    public void OverrideDetails_Wins_Over_The_Build_Switch_And_Restores_The_Previous_Value()
    {
        WithRenderErrorDetailsSwitch(true, () =>
        {
            using (ErrorFallback.OverrideDetails(false))
            {
                Assert.False(ErrorFallback.ShowsDetails);
                using (ErrorFallback.OverrideDetails(true))
                    Assert.True(ErrorFallback.ShowsDetails);
                Assert.False(ErrorFallback.ShowsDetails);
            }
            // Override released: back to the switch.
            Assert.True(ErrorFallback.ShowsDetails);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildInTreeFallback_With_Details_Off_Hides_The_Exception(bool handlerReturnsNull)
    {
        var ex = new InvalidOperationException("secret connection string");
        RenderErrorHandler? handler = handlerReturnsNull ? _ => null : null;
        Element fallback;
        using (ErrorFallback.OverrideDetails(false))
            fallback = RenderErrorDispatch.BuildInTreeFallback(handler, NewError(ex), logger: null);

        var text = Assert.IsType<TextBlockElement>(fallback);
        Assert.Equal(ErrorFallback.SafeMessage, text.Content);
    }

    // ── RaiseUnhandled ───────────────────────────────────────────────────────

    [Fact]
    public void RaiseUnhandled_Returns_When_The_App_Handles_It()
    {
        var ex = new InvalidOperationException("handled");
        Exception? seen = null;
        WithUnhandledCallback(e => { seen = e; return true; }, () =>
        {
            RenderErrorDispatch.RaiseUnhandled(ex);

            Assert.Same(ex, seen);
            // Handled: nothing is rethrown, so nothing is marked in flight or declined.
            Assert.False(RenderErrorDispatch.IsPropagating(ex));
            Assert.False(RenderErrorDispatch.TryConsumeDeclined(ex));
        });
    }

    [Fact]
    public void RaiseUnhandled_Rethrows_The_Same_Exception_Marked_As_Propagating_When_Unhandled()
    {
        var ex = new InvalidOperationException("unhandled");
        WithUnhandledCallback(_ => false, () =>
        {
            var thrown = Assert.Throws<InvalidOperationException>(() => RenderErrorDispatch.RaiseUnhandled(ex));

            Assert.Same(ex, thrown);
            Assert.True(RenderErrorDispatch.IsPropagating(ex));
            // The declined mark is consumed by the first check (Application.UnhandledException).
            Assert.True(RenderErrorDispatch.TryConsumeDeclined(ex));
            Assert.False(RenderErrorDispatch.TryConsumeDeclined(ex));
        });
    }

    [Fact]
    public void RaiseUnhandled_With_No_App_Callback_Rethrows()
    {
        var ex = new InvalidOperationException("no callback");
        WithUnhandledCallback(null, () =>
            Assert.Same(ex, Assert.Throws<InvalidOperationException>(() => RenderErrorDispatch.RaiseUnhandled(ex))));
    }

    // ── Cleanup reporting ────────────────────────────────────────────────────

    [Fact]
    public void ReportCleanup_Notifies_The_Handler_With_Source_Cleanup_And_Ignores_Its_Return()
    {
        var ex = new InvalidOperationException("cleanup");
        RenderError? seen = null;

        var pending = RenderErrorDispatch.ReportCleanup(e => { seen = e; return new ProbeElement("ignored"); },
            ex, "Probe", isHostLevel: false, logger: null);

        Assert.Null(pending);
        Assert.NotNull(seen);
        Assert.Same(ex, seen!.Exception);
        Assert.Equal(RenderErrorSource.Cleanup, seen.Source);
        Assert.Equal("Probe", seen.ComponentName);
        Assert.False(seen.IsHostLevel);
    }

    [Fact]
    public void ReportCleanup_Unhandled_Propagation_Is_Deferred_To_The_Caller()
    {
        var ex = new InvalidOperationException("cleanup");
        WithUnhandledCallback(_ => false, () =>
        {
            var pending = RenderErrorDispatch.ReportCleanup(e => { e.Propagate(); return null; },
                ex, "Probe", isHostLevel: true, logger: null);

            Assert.NotNull(pending);
            Assert.Same(ex, pending!.SourceException);
            Assert.True(RenderErrorDispatch.IsPropagating(ex));
        });
    }

    [Fact]
    public void ReportCleanup_Handled_Propagation_Leaves_Nothing_Pending()
    {
        WithUnhandledCallback(_ => true, () =>
            Assert.Null(RenderErrorDispatch.ReportCleanup(e => { e.Propagate(); return null; },
                new InvalidOperationException("cleanup"), "Probe", isHostLevel: true, logger: null)));
    }

    [Fact]
    public void ReportCleanupFailures_Reports_Every_Collected_Failure_As_Cleanup()
    {
        var a = new InvalidOperationException("a");
        var b = new InvalidOperationException("b");
        var seen = new List<RenderError>();

        var pending = RenderErrorDispatch.ReportCleanupFailures(
            new[] { a, b }, () => e => { seen.Add(e); return null; }, isHostLevel: false, logger: null);

        Assert.Null(pending);
        Assert.Equal(new[] { a, b }, seen.Select(e => e.Exception));
        Assert.All(seen, e => Assert.Equal(RenderErrorSource.Cleanup, e.Source));
    }

    [Fact]
    public void ReportCleanupFailures_Without_A_Handler_Returns_The_First_Failure()
    {
        var a = new InvalidOperationException("a");

        var pending = RenderErrorDispatch.ReportCleanupFailures(
            new[] { a, new InvalidOperationException("b") }, () => null, isHostLevel: false, logger: null);

        Assert.NotNull(pending);
        Assert.Same(a, pending!.SourceException);
    }

    private static RenderContext ContextWithCleanups(params Action[] cleanups)
    {
        var ctx = new RenderContext();
        ctx.BeginRender(() => { });
        foreach (var cleanup in cleanups)
            ctx.UseEffect(() => cleanup, Array.Empty<object>());
        ctx.FlushEffects();
        return ctx;
    }

    [Fact]
    public void RunCleanups_Without_A_Handler_Keeps_The_First_Throw_Escaping()
    {
        bool secondRan = false;
        var ctx = ContextWithCleanups(
            () => throw new InvalidOperationException("first"),
            () => secondRan = true);
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? pending = null;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            RenderErrorDispatch.RunCleanups(ctx, () => null, "Probe", isHostLevel: false, logger: null, ref pending));

        Assert.Equal("first", ex.Message);
        Assert.False(secondRan);
    }

    [Fact]
    public void RunCleanups_Drain_Without_A_Handler_Runs_Every_Cleanup_And_Keeps_The_First()
    {
        bool secondRan = false;
        var ctx = ContextWithCleanups(
            () => throw new InvalidOperationException("first"),
            () => secondRan = true,
            () => throw new InvalidOperationException("third"));
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? pending = null;

        RenderErrorDispatch.RunCleanups(ctx, () => null, "Probe", isHostLevel: true, logger: null, ref pending, drain: true);

        Assert.True(secondRan);
        Assert.Equal("first", pending?.SourceException.Message);
    }

    [Fact]
    public void ReportReleasedTreeCleanupFailures_Without_A_Handler_Logs_Instead_Of_Rethrowing()
    {
        var failures = new List<Exception> { new InvalidOperationException("released") };

        Assert.Null(RenderErrorDispatch.ReportReleasedTreeCleanupFailures(failures, () => null, logger: null));
    }

    [Fact]
    public void ReportReleasedTreeCleanupFailures_Resolves_The_Handler_Per_Failure()
    {
        // The first report clears the handler; the second failure then has none and is
        // logged, not returned for rethrow over the replacement's error.
        RenderErrorHandler? current = null;
        var reported = new List<string>();
        current = e => { reported.Add(e.Exception.Message); current = null; return null; };
        var failures = new List<Exception> { new InvalidOperationException("a"), new InvalidOperationException("b") };

        var propagation = RenderErrorDispatch.ReportReleasedTreeCleanupFailures(failures, () => current, logger: null);

        Assert.Null(propagation);
        Assert.Equal(new[] { "a" }, reported);
    }

    [Fact]
    public void ReportReleasedTreeCleanupFailures_With_A_Handler_Reports_Each_As_Cleanup()
    {
        var reported = new List<RenderError>();
        RenderErrorHandler handler = e => { reported.Add(e); return null; };
        var failures = new List<Exception> { new InvalidOperationException("a"), new InvalidOperationException("b") };

        var propagation = RenderErrorDispatch.ReportReleasedTreeCleanupFailures(failures, () => handler, logger: null);

        Assert.Null(propagation);
        Assert.Equal(new[] { "a", "b" }, reported.Select(e => e.Exception.Message));
        Assert.All(reported, e => Assert.Equal(RenderErrorSource.Cleanup, e.Source));
    }

    [Fact]
    public void RunCleanups_With_A_Handler_Runs_Every_Cleanup_And_Reports_Each_Failure()
    {
        bool lastRan = false;
        var ctx = ContextWithCleanups(
            () => throw new InvalidOperationException("first"),
            () => throw new InvalidOperationException("second"),
            () => lastRan = true);
        var log = new List<RenderError>();
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? pending = null;

        RenderErrorHandler handler = e => { log.Add(e); return null; };
        RenderErrorDispatch.RunCleanups(ctx, () => handler, "Probe", isHostLevel: true, logger: null, ref pending);

        Assert.True(lastRan);
        Assert.Null(pending);
        Assert.Equal(new[] { "first", "second" }, log.Select(e => e.Exception.Message));
        Assert.All(log, e => Assert.Equal(RenderErrorSource.Cleanup, e.Source));
    }

    [Fact]
    public void RunCleanups_With_A_Handler_Keeps_The_First_Unhandled_Propagation_And_Still_Drains()
    {
        bool lastRan = false;
        var ctx = ContextWithCleanups(
            () => throw new InvalidOperationException("first"),
            () => throw new InvalidOperationException("second"),
            () => lastRan = true);
        var reported = new List<string>();
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? pending = null;
        bool markerOnRethrown = false;

        WithUnhandledCallback(_ => false, () =>
        {
            RenderErrorHandler handler = e => { reported.Add(e.Exception.Message); e.Propagate(); return null; };
            RenderErrorDispatch.RunCleanups(ctx, () => handler, "Probe",
                isHostLevel: true, logger: null, ref pending);
            // The in-flight marker names the exception that will be rethrown, not the last
            // one that asked to propagate.
            markerOnRethrown = pending is not null && RenderErrorDispatch.IsPropagating(pending.SourceException);
        });

        Assert.True(lastRan);
        Assert.NotNull(pending);
        Assert.Equal("first", pending!.SourceException.Message);
        // Every failure reaches the handler, including those after the first propagation.
        Assert.Equal(new[] { "first", "second" }, reported);
        Assert.True(markerOnRethrown);
    }

    [Fact]
    public void ReportCleanup_A_Second_Propagation_Does_Not_Displace_The_One_In_Flight()
    {
        var first = new InvalidOperationException("first");
        var second = new InvalidOperationException("second");
        RenderErrorHandler propagate = e => { e.Propagate(); return null; };
        WithUnhandledCallback(_ => false, () =>
        {
            var pendingFirst = RenderErrorDispatch.ReportCleanup(propagate, first, "Root", isHostLevel: true, logger: null);
            // e.g. the reconciler's child cleanups, disposed after the host's root cleanups.
            var pendingSecond = RenderErrorDispatch.ReportCleanup(propagate, second, "Child", isHostLevel: false, logger: null);

            Assert.Same(first, pendingFirst!.SourceException);
            Assert.Null(pendingSecond);
            Assert.True(RenderErrorDispatch.IsPropagating(first));
            Assert.False(RenderErrorDispatch.IsPropagating(second));
            Assert.False(RenderErrorDispatch.TryConsumeDeclined(second));
        });
    }

    [Fact]
    public void Propagation_Marker_Is_Scoped_Not_Permanent()
    {
        var ex = new InvalidOperationException("swallowed by the app");
        var previous = ReactorApplication.OnUnhandledException;
        ReactorApplication.OnUnhandledException = _ => false;
        try
        {
            using (RenderErrorDispatch.EnterPropagationScope())
            {
                Assert.Throws<InvalidOperationException>(() => RenderErrorDispatch.RaiseUnhandled(ex));
                Assert.True(RenderErrorDispatch.IsPropagating(ex));
            }

            // The next top-level dispatch starts clean: a later throw of the same instance is
            // an ordinary error again.
            using (RenderErrorDispatch.EnterPropagationScope())
            {
                Assert.False(RenderErrorDispatch.IsPropagating(ex));
                Assert.False(RenderErrorDispatch.TryConsumeDeclined(ex));
            }
        }
        finally
        {
            ReactorApplication.OnUnhandledException = previous;
        }
    }

    [Fact]
    public void Propagation_Scopes_Nest_So_An_Inner_Frame_Cannot_Clear_An_Outer_Marker()
    {
        var outer = new InvalidOperationException("outer");
        var inner = new InvalidOperationException("inner");
        RenderErrorHandler propagate = e => { e.Propagate(); return null; };
        WithUnhandledCallback(_ => false, () =>
        {
            // Outer frame: a dispose cleanup's propagation is in flight.
            Assert.NotNull(RenderErrorDispatch.ReportCleanup(propagate, outer, "Root", isHostLevel: true, logger: null));
            Assert.True(RenderErrorDispatch.IsPropagating(outer));

            // App cleanup code synchronously starts another frame (e.g. a new host's first
            // render), which propagates its own failure and ends.
            using (RenderErrorDispatch.EnterPropagationScope())
            {
                // A fresh frame: its own first propagation is not blocked by the outer one.
                Assert.NotNull(RenderErrorDispatch.ReportCleanup(propagate, inner, "Nested", isHostLevel: true, logger: null));
                Assert.True(RenderErrorDispatch.IsPropagating(inner));
            }

            // Back in the outer frame: its in-flight marker is intact, so a further outer
            // propagation is still not begun (one exception leaves disposal) ...
            Assert.Null(RenderErrorDispatch.ReportCleanup(propagate, new InvalidOperationException("third"),
                "Root", isHostLevel: true, logger: null));
            Assert.True(RenderErrorDispatch.IsPropagating(outer));
            // ... and the nested frame's declined exception, still unwinding through the outer
            // frame, is recognised so outer catch sites let it pass instead of handling it again.
            Assert.True(RenderErrorDispatch.IsPropagating(inner));
        });
    }

    [Fact]
    public void RunCleanups_A_Nested_Declined_Exception_Is_Not_Reported_Again_And_Still_Escapes()
    {
        var nested = new InvalidOperationException("declined in a nested frame");
        var log = new List<RenderError>();
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? pending = null;
        WithUnhandledCallback(_ => false, () =>
        {
            var ctx = ContextWithCleanups(() =>
            {
                // App cleanup code that synchronously runs another Reactor frame, whose
                // propagated render error the app declines.
                using (RenderErrorDispatch.EnterPropagationScope())
                    RenderErrorDispatch.RaiseUnhandled(nested);
            });
            RenderErrorHandler handler = e => { log.Add(e); return null; };
            RenderErrorDispatch.RunCleanups(ctx, () => handler, "Outer", isHostLevel: true, logger: null, ref pending);
        });

        Assert.Empty(log);
        Assert.Same(nested, pending?.SourceException);
    }

    [Fact]
    public void RunCleanups_A_Declined_Propagation_From_The_Cleanup_Handler_Is_Deferred_And_Draining_Continues()
    {
        var nested = new InvalidOperationException("declined in the cleanup handler's nested work");
        bool lastRan = false;
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? pending = null;
        WithUnhandledCallback(_ => false, () =>
        {
            var ctx = ContextWithCleanups(
                () => throw new InvalidOperationException("cleanup failure"),
                () => lastRan = true);
            RenderErrorHandler handler = _ =>
            {
                // The handler synchronously runs another Reactor frame whose render error
                // the app declines.
                using (RenderErrorDispatch.EnterPropagationScope())
                    RenderErrorDispatch.RaiseUnhandled(nested);
                return null;
            };
            RenderErrorDispatch.RunCleanups(ctx, () => handler, "Outer", isHostLevel: true, logger: null, ref pending);
        });

        Assert.True(lastRan);
        Assert.Same(nested, pending?.SourceException);
    }

    [Fact]
    public void RunCleanups_Resolves_The_Handler_For_Each_Failure()
    {
        var first = new List<string>();
        var second = new List<string>();
        RenderErrorHandler secondHandler = e => { second.Add(e.Exception.Message); return null; };
        RenderErrorHandler? current = null;
        RenderErrorHandler firstHandler = e => { first.Add(e.Exception.Message); current = secondHandler; return null; };
        current = firstHandler;
        var ctx = ContextWithCleanups(
            () => throw new InvalidOperationException("a"),
            () => throw new InvalidOperationException("b"));
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? pending = null;

        RenderErrorDispatch.RunCleanups(ctx, () => current, "Probe", isHostLevel: true, logger: null, ref pending);

        Assert.Equal(new[] { "a" }, first);
        Assert.Equal(new[] { "b" }, second);
        Assert.Null(pending);
    }

    [Fact]
    public void RunCleanups_A_Handler_Removed_Mid_Disposal_Lets_The_Next_Failure_Escape_Immediately()
    {
        bool lastRan = false;
        RenderErrorHandler? current = null;
        RenderErrorHandler clearing = _ => { current = null; return null; };
        current = clearing;
        var ctx = ContextWithCleanups(
            () => throw new InvalidOperationException("reported"),
            () => throw new InvalidOperationException("after removal"),
            () => lastRan = true);
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? pending = null;

        var escaped = Assert.Throws<InvalidOperationException>(() =>
            RenderErrorDispatch.RunCleanups(ctx, () => current, "Probe", isHostLevel: true, logger: null, ref pending));

        // No handler when it failed: the pre-#1291 outcome.
        Assert.Equal("after removal", escaped.Message);
        Assert.False(lastRan);
    }

    [Fact]
    public void RunCleanups_A_Handler_Installed_By_An_Earlier_Cleanup_Handles_A_Later_Failure()
    {
        var log = new List<string>();
        RenderErrorHandler? current = null;
        RenderErrorHandler installed = e => { log.Add(e.Exception.Message); return null; };
        bool lastRan = false;
        var ctx = ContextWithCleanups(
            () => current = installed,
            () => throw new InvalidOperationException("after install"),
            () => lastRan = true);
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? pending = null;

        RenderErrorDispatch.RunCleanups(ctx, () => current, "Probe", isHostLevel: true, logger: null, ref pending);

        Assert.Equal(new[] { "after install" }, log);
        Assert.True(lastRan);
        Assert.Null(pending);
    }

    [Fact]
    public void TrayDispatchGuarded_Swallows_Ordinary_Failures_But_Not_A_Declined_Propagation()
    {
        // Positive control: an ordinary tray-callback failure is still logged and swallowed.
        var ordinary = new global::Microsoft.UI.Reactor.Hosting.Shell.TrayCallbackEntry
        {
            OnClick = () => throw new InvalidOperationException("ordinary tray callback failure"),
        };
        global::Microsoft.UI.Reactor.Hosting.Shell.TrayNotificationRouter.DispatchGuarded(
            ordinary, global::Microsoft.UI.Reactor.Hosting.Shell.TrayCallbackKind.Click);

        var declined = new InvalidOperationException("declined in a flyout's first render");
        WithUnhandledCallback(_ => false, () =>
        {
            var entry = new global::Microsoft.UI.Reactor.Hosting.Shell.TrayCallbackEntry
            {
                // An OnClick that opens a flyout whose synchronous first render propagates
                // and the app declines.
                OnClick = () =>
                {
                    using (RenderErrorDispatch.EnterPropagationScope())
                        RenderErrorDispatch.RaiseUnhandled(declined);
                },
            };

            var escaped = Assert.Throws<InvalidOperationException>(() =>
                global::Microsoft.UI.Reactor.Hosting.Shell.TrayNotificationRouter.DispatchGuarded(
                    entry, global::Microsoft.UI.Reactor.Hosting.Shell.TrayCallbackKind.Click));
            Assert.Same(declined, escaped);
        });
    }

    [Fact]
    public void TryCreateLoadedRoot_Lets_A_Declined_Propagation_From_The_Factory_Escape()
    {
        var nested = new InvalidOperationException("declined in nested work the factory started");
        WithUnhandledCallback(_ => false, () =>
        {
            var escaped = Assert.Throws<InvalidOperationException>(() => global::Microsoft.UI.Reactor.Hosting.ReactorHostControl.TryCreateLoadedRoot(
                factory: () =>
                {
                    // The factory synchronously runs another Reactor frame (e.g. a host's
                    // inline first render) whose render error the app declines.
                    using (RenderErrorDispatch.EnterPropagationScope())
                        RenderErrorDispatch.RaiseUnhandled(nested);
                    return null!;
                },
                componentType: null, props: null, provider: null, out _));

            Assert.Same(nested, escaped);
        });

        // Positive control: an ordinary factory failure is still returned, not thrown.
        var ordinary = global::Microsoft.UI.Reactor.Hosting.ReactorHostControl.TryCreateLoadedRoot(
            factory: () => throw new InvalidOperationException("ordinary"),
            componentType: null, props: null, provider: null, out var error);
        Assert.Null(ordinary);
        Assert.Equal("ordinary", error?.Message);
    }

    [Fact]
    public void InvokeHandler_A_Declined_Propagation_From_Nested_Work_Escapes_Instead_Of_Failing_The_Handler()
    {
        var nested = new InvalidOperationException("declined in nested work");
        var error = NewError();
        WithUnhandledCallback(_ => false, () =>
        {
            var thrown = Assert.Throws<InvalidOperationException>(() => RenderErrorDispatch.InvokeHandler(e =>
            {
                // The handler synchronously runs another Reactor frame whose render error
                // the app declines.
                using (RenderErrorDispatch.EnterPropagationScope())
                    RenderErrorDispatch.RaiseUnhandled(nested);
                return null;
            }, error, logger: null, out _));

            Assert.Same(nested, thrown);
        });
    }

    [Fact]
    public void BuildHostFallback_A_Declined_Propagation_From_Install_Escapes()
    {
        var declined = new InvalidOperationException("declined during install");
        WithUnhandledCallback(_ => false, () =>
        {
            // Nested Reactor work run while installing the fallback (e.g. a cleanup of the
            // replaced tree) propagated an error the app declined.
            Assert.Throws<InvalidOperationException>(() => RenderErrorDispatch.RaiseUnhandled(declined));
            bool released = false;

            var escaped = Assert.Throws<InvalidOperationException>(() => RenderErrorDispatch.BuildHostFallback(
                _ => new ProbeElement("fallback"), NewError(), logger: null,
                install: _ => throw declined,
                releaseCurrent: () => released = true,
                currentIsAppFallback: false));

            Assert.Same(declined, escaped);
            Assert.False(released);
        });
    }

    [Fact]
    public void Declined_Mark_Survives_Cleanup_Nested_In_An_Outer_Frame()
    {
        var ex = new InvalidOperationException("declined during a failed open");
        var previous = ReactorApplication.OnUnhandledException;
        ReactorApplication.OnUnhandledException = _ => false;
        try
        {
            // OpenWindowCore: the open and its failed-open cleanup share one outer frame.
            using (RenderErrorDispatch.EnterPropagationScope())
            {
                // The synchronous first render (RenderLoop) propagates; the app declines.
                using (RenderErrorDispatch.EnterPropagationScope())
                    Assert.Throws<InvalidOperationException>(() => RenderErrorDispatch.RaiseUnhandled(ex));

                // Failed-open cleanup (window Close/Dispose) runs host Dispose: a nested frame.
                using (RenderErrorDispatch.EnterPropagationScope()) { }
            }

            // The rethrow reaches Application.UnhandledException: still recognised, once.
            Assert.True(RenderErrorDispatch.TryConsumeDeclined(ex));
            Assert.False(RenderErrorDispatch.TryConsumeDeclined(ex));
        }
        finally
        {
            ReactorApplication.OnUnhandledException = previous;
        }
    }

    [Fact]
    public void Declined_Mark_Is_Cleared_By_A_New_Top_Level_Dispatch()
    {
        // Positive control for the test above: without the outer frame, the cleanup's scope
        // is a new top-level dispatch and clears the mark.
        var ex = new InvalidOperationException("declined, then a new dispatch");
        var previous = ReactorApplication.OnUnhandledException;
        ReactorApplication.OnUnhandledException = _ => false;
        try
        {
            using (RenderErrorDispatch.EnterPropagationScope())
                Assert.Throws<InvalidOperationException>(() => RenderErrorDispatch.RaiseUnhandled(ex));
            using (RenderErrorDispatch.EnterPropagationScope()) { }

            Assert.False(RenderErrorDispatch.TryConsumeDeclined(ex));
        }
        finally
        {
            ReactorApplication.OnUnhandledException = previous;
        }
    }

    // ── Observer (docs screenshot guard) ─────────────────────────────────────

    [Fact]
    public void Observer_Sees_Errors_That_Replace_Content_But_Not_Report_Only_Cleanup()
    {
        var child = NewError();
        // A deferred root retirement that throws replaces the host's content, so it is seen
        // even though its source is Cleanup.
        var retirement = new RenderError(new InvalidOperationException("retire"), RenderErrorSource.Cleanup, "Root", isHostLevel: true);
        var disposal = new InvalidOperationException("dispose");
        Exception[] mine = [child.Exception, retirement.Exception, disposal];
        var seen = new List<Exception>();
        var previous = RenderErrorDispatch.Observer;
        RenderErrorDispatch.Observer = e =>
        {
            // The observer is process-wide; ignore errors from tests running in parallel.
            if (Array.IndexOf(mine, e.Exception) < 0) return;
            lock (seen) seen.Add(e.Exception);
            throw new InvalidOperationException("observer bug");
        };
        try
        {
            var inTree = RenderErrorDispatch.BuildInTreeFallback(_ => new ProbeElement("fallback"), child, logger: null);
            var host = RenderErrorDispatch.BuildHostFallback(_ => new ProbeElement("host fallback"), retirement, logger: null,
                install: _ => null, releaseCurrent: () => { }, currentIsAppFallback: false);
            RenderErrorDispatch.ReportCleanup(_ => null, disposal, "Root", isHostLevel: true, logger: null);

            // A throwing observer changes nothing about the outcome.
            Assert.True(RenderErrorDispatch.IsAppFallback(inTree));
            Assert.True(RenderErrorDispatch.IsAppFallback(host.Tree));
            Assert.Equal([child.Exception, retirement.Exception], seen);
        }
        finally
        {
            RenderErrorDispatch.Observer = previous;
        }
    }
    // ── WindowSpec ───────────────────────────────────────────────────────────

    [Fact]
    public void WindowSpec_RenderErrorHandler_Defaults_To_Null_And_Participates_In_Equality()
    {
        var spec = new WindowSpec();
        Assert.Null(spec.RenderErrorHandler);

        RenderErrorHandler handler = _ => null;
        var withHandler = spec with { RenderErrorHandler = handler };

        Assert.Same(handler, withHandler.RenderErrorHandler);
        Assert.NotEqual(spec, withHandler);
        Assert.Equal(spec, withHandler with { RenderErrorHandler = null });
    }
}
