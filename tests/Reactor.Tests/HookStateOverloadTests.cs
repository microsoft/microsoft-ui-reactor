using Microsoft.UI.Reactor.Core;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// The internal <c>UseEffectWith</c> / <c>UseMemoWith</c> overloads take the callback's state as an
/// argument. Each test runs them beside the public overload that captures it and expects the same log.
/// </summary>
[Collection(Diagnostics.ReactorPerfTraceCollection.Name)]
public class HookStateOverloadTests
{
    private delegate void EffectForm(RenderContext ctx, List<string> log, int render, int dep1, string? dep2);

    private static readonly Dictionary<string, (EffectForm Capturing, EffectForm Stateful)> Effects = new()
    {
        ["mount-once"] = (
            (ctx, log, render, _, _) => ctx.UseEffect(() => { log.Add($"run {render}"); return () => log.Add($"clean {render}"); }),
            (ctx, log, render, _, _) => ctx.UseEffectWith((log, render), static s => { s.log.Add($"run {s.render}"); return () => s.log.Add($"clean {s.render}"); })),
        ["cleanup, one dep"] = (
            (ctx, log, render, d1, _) => ctx.UseEffect(() => { log.Add($"run {render}"); return () => log.Add($"clean {render}"); }, d1),
            (ctx, log, render, d1, _) => ctx.UseEffectWith((log, render), static s => { s.log.Add($"run {s.render}"); return () => s.log.Add($"clean {s.render}"); }, d1)),
        ["cleanup, two deps"] = (
            (ctx, log, render, d1, d2) => ctx.UseEffect(() => { log.Add($"run {render}"); return () => log.Add($"clean {render}"); }, d1, d2!),
            (ctx, log, render, d1, d2) => ctx.UseEffectWith((log, render), static s => { s.log.Add($"run {s.render}"); return () => s.log.Add($"clean {s.render}"); }, d1, d2)),
        ["action, one dep"] = (
            (ctx, log, render, d1, _) => ctx.UseEffect(() => log.Add($"run {render}"), d1),
            (ctx, log, render, d1, _) => ctx.UseEffectWith((log, render), static s => s.log.Add($"run {s.render}"), d1)),
        ["action, two deps"] = (
            (ctx, log, render, d1, d2) => ctx.UseEffect(() => log.Add($"run {render}"), d1, d2!),
            (ctx, log, render, d1, d2) => ctx.UseEffectWith((log, render), static s => s.log.Add($"run {s.render}"), d1, d2)),
    };

    [Theory]
    [InlineData("mount-once", "run 0, clean 0")]
    [InlineData("cleanup, one dep", "run 0, clean 0, run 2, clean 2")]
    [InlineData("cleanup, two deps", "run 0, clean 0, run 2, clean 2, run 3, clean 3, run 4, clean 4")]
    [InlineData("action, one dep", "run 0, run 2")]
    [InlineData("action, two deps", "run 0, run 2, run 3, run 4")]
    public void StatefulEffect_RunsAndCleansUpLikeTheCapturingOne(string form, string expected)
    {
        var (capturing, stateful) = Effects[form];

        Assert.Equal(expected, Log(capturing));
        Assert.Equal(expected, Log(stateful));

        static string Log(EffectForm use)
        {
            var log = new List<string>();
            var ctx = new RenderContext();
            (int, string?)[] deps = [(1, "a"), (1, "a"), (2, "a"), (2, null), (2, "b"), (2, "b")];
            for (int render = 0; render < deps.Length; render++)
            {
                ctx.BeginRender(static () => { });
                use(ctx, log, render, deps[render].Item1, deps[render].Item2);
                ctx.FlushEffects();
            }
            ctx.RunCleanups();
            return string.Join(", ", log);
        }
    }

    [Fact]
    public void StatefulMemo_RecomputesOnlyWhenADependencyChanges()
    {
        var ctx = new RenderContext();
        var seen = new List<string>();
        (int A, int B)[] deps = [(1, 1), (1, 1), (1, 2), (2, 2)];
        for (int render = 0; render < deps.Length; render++)
        {
            ctx.BeginRender(static () => { });
            var (a, b) = deps[render];
            int one = ctx.UseMemoWith(render, static r => r, a);
            int three = ctx.UseMemoWith(render, static r => r, a, b, "c");
            int array = ctx.UseMemoWithDeps(render, static r => r, [a, b]);
            seen.Add($"{one} {three} {array}");
        }

        Assert.Equal(["0 0 0", "0 0 0", "0 2 2", "3 3 3"], seen);
    }

    // Would be a closure plus a delegate, 88 bytes or more, for each hook on each render.
    [Fact]
    public void RerenderWithUnchangedDependencies_AllocatesNothing()
    {
        const int warmup = 512, iterations = 4096;
        var ctx = new RenderContext();
        object target = new();
        Render(ctx, target);
        ctx.FlushEffects();

        for (int i = 0; i < warmup; i++) Render(ctx, target);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++) Render(ctx, target);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // One byte per render of runtime noise.
        Assert.InRange(allocated, 0, iterations);

        static void Render(RenderContext ctx, object target)
        {
            ctx.BeginRender(static () => { });
            ctx.UseEffectWith(target, static _ => static () => { });
            ctx.UseEffectWith(target, static _ => static () => { }, target);
            ctx.UseEffectWith(target, static _ => { }, target, 1);
            ctx.UseRenderEffectWith(target, static _ => static () => { }, target);
            ctx.UseMemoWith(target, static t => t, target);
        }
    }
}
