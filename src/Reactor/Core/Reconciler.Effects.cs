using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace Microsoft.UI.Reactor.Core;

// Component effects (issue #1918). A render only queues its component; the queue runs once the
// output of every component in the pass is applied to WinUI, in the order they rendered, so an
// effect never reads a control that still shows the previous render. A host holds the queue until
// it has attached the new content and runs it just before the root's own effects. Any other
// outermost entry (a standalone Reconcile, a row realized during layout) runs it before returning.
//
// By then the traversal has unwound, so what a failing effect needs from it (the ErrorBoundary
// around the component, the context values and the theme it rendered under) is recorded when it
// is queued.
public sealed partial class Reconciler
{
    /// <summary>A component whose effects wait for the commit, and what surrounded it when it rendered.</summary>
    private readonly record struct QueuedEffect(
        ComponentNode Node, int Render, ErrorBoundaryNode? Boundary, ElementTheme Theme,
        int ContextStart, int ContextCount, long ContextGeneration);

    private readonly List<QueuedEffect> _queuedEffects = new();
    // The context values of the queued effects, one run per provider stack.
    private readonly List<(ContextBase Context, object? Value)> _queuedContexts = new();
    private long _queuedContextVersion;
    // The context values of the component whose effects run, for the built-in strings they read.
    private readonly ContextScope _effectScope = new();
    // Removed: the component was gone before any failure was delivered.
    private readonly List<(QueuedEffect Effect, ExceptionDispatchInfo Failure, bool Removed)> _failedEffects = new();
    // Above zero while something further up the stack will run the queue.
    private int _effectHold;
    private bool _hostHoldsEffects;
    // The innermost ErrorBoundary whose child is being mounted or updated. While a boundary mounts
    // its fallback this is the one outside it.
    private ErrorBoundaryNode? _currentBoundary;

    /// <summary>
    /// Called when <paramref name="node"/> starts to render. The effects an earlier render queued
    /// don't run any more: this one's do, unless it fails.
    /// </summary>
    private static int BeginNodeRender(ComponentNode node)
    {
        node.QueuedEffect = -1;
        return ++node.Renders;
    }

    /// <summary>
    /// Called when <paramref name="node"/> has rendered and its output is about to be reconciled.
    /// <paramref name="render"/> is what <see cref="BeginNodeRender"/> returned: a render effect can
    /// have rendered the component again, and then the effects belong to that render.
    /// </summary>
    private void QueueEffects(ComponentNode node, int render)
    {
        if (node.Renders != render || node.RenderContext is not { HasPendingEffects: true }) return;
        global::System.Diagnostics.Debug.Assert(_entryDepth > 0 || _effectHold > 0, "Nothing will run these effects.");
        int count = _contextScope.Count;
        int start = _queuedContexts.Count - count;
        // A component inside the last queued one, with no provider between them, shares its values.
        if (count > 0 && (start < 0 || _queuedContextVersion != _contextScope.Version))
        {
            start = _queuedContexts.Count;
            _contextScope.CopyTo(_queuedContexts);
            _queuedContextVersion = _contextScope.Version;
        }
        node.QueuedEffect = _queuedEffects.Count;
        _queuedEffects.Add(new(node, render, _currentBoundary, _ambientRequestedTheme, start, count, _contextScope.SnapshotGeneration));
    }

    // Also releases the values and boundaries it recorded.
    private void ClearQueuedEffects()
    {
        const int KeptCapacity = 1024;
        _queuedEffects.Clear();
        _queuedContexts.Clear();
        _effectScope.Clear();
        if (_queuedEffects.Capacity > KeptCapacity) _queuedEffects.Capacity = 0;
        if (_queuedContexts.Capacity > KeptCapacity) _queuedContexts.Capacity = 0;
    }

    /// <summary>
    /// Called by a host before it reconciles: component effects wait for
    /// <see cref="RunHeldEffects"/>. Pair with <see cref="DropHeldEffects"/> on failure.
    /// </summary>
    internal void HoldEffects()
    {
        if (_hostHoldsEffects) return;
        _hostHoldsEffects = true;
        _effectHold++;
        ClearQueuedEffects();
    }

    /// <summary>Called by a host once the new content is attached: runs the held effects.</summary>
    internal void RunHeldEffects()
    {
        if (!_hostHoldsEffects) return;
        _hostHoldsEffects = false;
        _effectHold--;
        RunQueuedEffects();
    }

    /// <summary>
    /// Drops the held effects of a host pass that failed: its tree is about to be replaced. No-op
    /// once <see cref="RunHeldEffects"/> has run.
    /// </summary>
    internal void DropHeldEffects()
    {
        if (!_hostHoldsEffects) return;
        _hostHoldsEffects = false;
        _effectHold--;
        ClearQueuedEffects();
    }

    private void RunQueuedEffects()
    {
        if (_queuedEffects.Count == 0) return;
        // Its own frame for RenderError.Propagate (issue #1291): the entry's has closed.
        using var propagationScope = RenderErrorDispatch.EnterPropagationScope();
        ExceptionDispatchInfo? propagated = null;
        // Effects can mount more components (one forces a layout that realizes a row, a failure
        // mounts a fallback): those join the queue this loop is reading.
        _effectHold++;
        try
        {
            // Effects queued by effects, by the generation before them.
            int generation = 0, inARow = 0, generationEnd = _queuedEffects.Count;
            for (int next = 0; next < _queuedEffects.Count;)
            {
                for (; next < _queuedEffects.Count; next++)
                {
                    if (next == generationEnd)
                    {
                        generationEnd = _queuedEffects.Count;
                        // SECURITY (TASK-059): with a rerender callback that reconciles before it
                        // returns, an effect that always sets state would keep this loop going. It
                        // fails like any other effect, and if even the fallbacks do it, so does this.
                        inARow++;
                        if (++generation >= 4 * MaxRerenderReentrancy)
                            throw EffectLoopDetected();
                    }
                    if (_queuedEffects[next].Node.QueuedEffect == next)
                        RunEffects(_queuedEffects[next], inARow >= MaxRerenderReentrancy, ref propagated);
                }
                // An effect of the batch can have removed the component, its own included.
                for (int i = 0; i < _failedEffects.Count; i++)
                    if (_failedEffects[i].Effect.Node.Wrapper is null)
                        _failedEffects[i] = _failedEffects[i] with { Removed = true };
                // After every effect of the batch, so a failure doesn't cancel its siblings' effects.
                for (int i = 0; i < _failedEffects.Count; i++)
                {
                    try
                    {
                        DeliverEffectFailure(_failedEffects[i].Effect, _failedEffects[i].Failure, _failedEffects[i].Removed);
                    }
                    // The first exception the app declined is the one that leaves.
                    catch (Exception ex) when (propagated is not null || RenderErrorDispatch.IsPropagating(ex))
                    {
                        if (propagated is null)
                            propagated = ExceptionDispatchInfo.Capture(ex);
                        else
                            _logger?.LogError(ex, "Delivering a component's effect failure threw");
                    }
                }
                // What the fallbacks queued is not part of the loop that failed.
                if (_failedEffects.Count > 0) inARow = 0;
                _failedEffects.Clear();
            }
        }
        finally
        {
            ClearQueuedEffects();
            _failedEffects.Clear();
            _effectHold--;
        }
        propagated?.Throw();
    }

    private static InvalidOperationException EffectLoopDetected() => new(
        $"Render loop detected: effects caused {MaxRerenderReentrancy} renders in a row. Likely cause: an effect that " +
        "sets state every time it runs.");

    private void RunEffects(in QueuedEffect queued, bool looping, ref ExceptionDispatchInfo? propagated)
    {
        var node = queued.Node;
        // Unmounted since it rendered: its cleanups already dropped the pending effects.
        if (node.RenderContext is not { HasPendingEffects: true } context) return;
        try
        {
            using var span = Diagnostics.ReactorPerfTrace.PassEnabled
                ? Diagnostics.ReactorPerfTrace.EffectsSpan.Begin(node.EnsureDiagnosticId())
                : default;
            if (looping) throw EffectLoopDetected();
            _effectScope.Load(_queuedContexts, queued.ContextStart, queued.ContextCount);
            var strings = Localization.ReactorStrings.SwapRenderScope(_effectScope);
            try { FlushEffectsTraced(context, node); }
            finally { Localization.ReactorStrings.SwapRenderScope(strings); }
        }
        // An exception the app declined via RenderError.Propagate() (issue #1291) leaves once the
        // other components' effects have run.
        catch (Exception ex) when (RenderErrorDispatch.IsPropagating(ex))
        {
            propagated ??= ExceptionDispatchInfo.Capture(ex);
        }
        catch (Exception ex)
        {
            var name = Diagnostics.ComponentNames.For(node.Component, node.Element);
            _logger?.LogError(ex, "Component effect threw: {ComponentName}", name);
            EmitRenderError(name, ex);
            _failedEffects.Add((queued, ExceptionDispatchInfo.Capture(ex), Removed: false));
        }
    }

    /// <summary>
    /// Shows the outcome of an effect that threw, as if <see cref="ReconcileComponent"/> had thrown
    /// it: the enclosing <c>ErrorBoundary</c> switches to its fallback, or the component's output is
    /// replaced with the error fallback. A boundary whose fallback fails to mount passes that
    /// failure outward, and past the outermost one it goes to the host. For a component that is gone
    /// or has rendered again since, nothing is shown, but the app's handler still hears about it.
    /// </summary>
    private void DeliverEffectFailure(in QueuedEffect queued, ExceptionDispatchInfo failure, bool removed)
    {
        var node = queued.Node;
        bool live = node.Wrapper is { } mounted && _componentNodes.TryGetValue(mounted, out var current) && ReferenceEquals(current, node);
        // A disposed host shows nothing, and its captures are gone.
        removed |= _disposedForDiagnostics;
        if (removed || !live || node.Renders != queued.Render)
        {
            // Unless its boundary shows an earlier failure of the batch, which stands for this one
            // too. The app's own fallback must not reach the handler that built it.
            if ((live || removed || queued.Boundary is null) && !IsInsideAppFallback(queued.Boundary))
            {
                if (failure.SourceException is OutOfMemoryException) failure.Throw();
                _ = BuildInTreeFallback(failure.SourceException, inEffects: true, node.Component?.GetType().Name);
            }
            return;
        }
        var wrapper = node.Wrapper!;
        var context = ContextCapture.Of(
            queued.ContextCount == 0 ? [] : [.. _queuedContexts.GetRange(queued.ContextStart, queued.ContextCount)],
            queued.ContextGeneration);
        // The teardown of what is replaced must finish, whatever its cleanups do.
        var teardown = new RenderErrorDispatch.TeardownErrors(_logger);
        using (IsolateUnmountCleanupFailures(teardown.Add))
        {
            if (queued.Boundary is { } boundary)
                ShowBoundaryFallback(boundary, context, failure);
            // Out of memory skips the fallback and goes to the host, as for a failing Render().
            else if (failure.SourceException is OutOfMemoryException)
                failure.Throw();
            else
                using (new RealizationFrame(this, context, queued.Theme))
                    ReplaceWithEffectFallback(node, wrapper, failure.SourceException);
        }
        teardown.RethrowPropagated();
    }

    private static bool IsInsideAppFallback(ErrorBoundaryNode? boundary)
    {
        for (; boundary is not null; boundary = boundary.Outer)
            if (RenderErrorDispatch.IsAppFallback(boundary.Element)) return true;
        return false;
    }

    private void ShowBoundaryFallback(ErrorBoundaryNode innermost, ContextCapture context, ExceptionDispatchInfo failure)
    {
        for (var boundary = innermost; boundary is not null; boundary = boundary.Outer)
        {
            using (new RealizationFrame(this, context.Prefix(boundary.ContextDepth), boundary.Theme))
            {
                _currentBoundary = boundary.Outer;
                // A fallback that fails part-way leaves components nothing else would tear down.
                var record = BeginBoundaryMount();
                bool shown = false;
                try
                {
                    UpdateErrorBoundary(boundary.Element, boundary.Element, boundary.Wrapper, boundary.RequestRerender, failure);
                    shown = true;
                    return;
                }
                catch (Exception ex) when (!RenderErrorDispatch.IsPropagating(ex))
                {
                    failure = ExceptionDispatchInfo.Capture(ex);
                }
                finally
                {
                    if (!shown) RollBackDiscardedBoundaryMount(record, attachedChild: null);
                    EndBoundaryMount(record);
                }
            }
        }
        failure.Throw();
    }

    private void ReplaceWithEffectFallback(ComponentNode node, Microsoft.UI.Xaml.Controls.Border wrapper, Exception ex)
    {
        var fallback = BuildInTreeFallback(ex, inEffects: true, node.Component?.GetType().Name);
        if (wrapper.Child is { } output)
        {
            Unmount(output);
            wrapper.Child = null;
        }
        // Its request, if it set state too, is still pending, and that pass renders it again.
        var componentRerender = CreateComponentRerender(node, node.Rerender!.Parent);
        wrapper.Child = global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported && Diagnostics.ReactorSourcePublisher.IsEnabled
            ? MountUnderOwner(fallback, componentRerender, Diagnostics.ReactorSourceFormat.ComponentName(node.Component, node.Element))
            : Mount(fallback, componentRerender);
        node.RenderedElement = fallback;
    }
}
