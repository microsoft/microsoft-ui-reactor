using Microsoft.UI.Reactor.Core;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Core;

/// <summary>
/// The two effect phases of a component below the root (issue #1918): <c>UseRenderEffect</c>
/// hooks flush right after the render, <c>UseEffect</c> hooks after the commit.
/// </summary>
public class RenderEffectPhaseTests
{
    private readonly RenderContext _ctx = new();
    private readonly List<string> _log = [];

    private void Render(int dep)
    {
        _ctx.BeginRender(static () => { });
        _ctx.UseEffect(() => { _log.Add($"effect {dep}"); return () => _log.Add($"effect cleanup {dep}"); }, dep);
        _ctx.UseRenderEffect(() => { _log.Add($"early {dep}"); return () => _log.Add($"early cleanup {dep}"); }, dep);
    }

    private string Take()
    {
        var joined = string.Join(" | ", _log);
        _log.Clear();
        return joined;
    }

    [Fact]
    public void Each_Phase_Runs_Its_Own_Cleanup_And_Body_Once()
    {
        for (int dep = 1; dep <= 2; dep++)
        {
            Render(dep);
            _ctx.FlushRenderEffects();
            Assert.Equal(dep == 1 ? "early 1" : "early cleanup 1 | early 2", Take());
            Assert.True(_ctx.HasPendingEffects);

            _ctx.FlushEffects();
            Assert.Equal(dep == 1 ? "effect 1" : "effect cleanup 1 | effect 2", Take());
            Assert.False(_ctx.HasPendingEffects);
        }

        // Unchanged dependencies schedule nothing.
        Render(2);
        Assert.False(_ctx.HasPendingEffects);
        _ctx.FlushRenderEffects();
        _ctx.FlushEffects();
        Assert.Equal("", Take());
    }

    // The forms that take their state as an argument have to stay in the early phase too.
    [Theory]
    [InlineData("mount-once")]
    [InlineData("one dep")]
    [InlineData("two deps")]
    [InlineData("dep array")]
    public void Stateful_Render_Effect_Runs_In_The_Render_Phase(string form)
    {
        for (int dep = 1; dep <= 2; dep++)
        {
            _ctx.BeginRender(static () => { });
            _ctx.UseEffect(() => _log.Add("effect"), dep);
            Func<(List<string> Log, int Dep), Action> body = static s =>
            {
                s.Log.Add($"early {s.Dep}");
                return () => s.Log.Add($"early cleanup {s.Dep}");
            };
            switch (form)
            {
                case "mount-once": _ctx.UseRenderEffectWith((_log, dep), body); break;
                case "one dep": _ctx.UseRenderEffectWith((_log, dep), body, dep); break;
                case "two deps": _ctx.UseRenderEffectWith((_log, dep), body, "same", dep); break;
                case "dep array": _ctx.UseRenderEffectWithDeps((_log, dep), body, ["same", dep]); break;
            }

            _ctx.FlushRenderEffects();
            Assert.Equal(dep == 1 ? "early 1" : form == "mount-once" ? "" : "early cleanup 1 | early 2", Take());
            _ctx.FlushEffects();
            Assert.Equal("effect", Take());
        }
    }

    [Fact]
    public void Unmount_Before_The_Commit_Drops_The_Effect_And_Releases_What_The_Render_Acquired()
    {
        Render(1);
        _ctx.FlushRenderEffects();
        _ctx.RunCleanups();
        Assert.False(_ctx.HasPendingEffects);
        _ctx.FlushEffects();
        Assert.Equal("early 1 | early cleanup 1", Take());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Second_Render_Before_The_Flush_Keeps_The_Staged_Cleanup(bool unmount)
    {
        Render(1);
        _ctx.FlushEffects();
        Take();

        Render(2);
        Render(3);
        if (unmount) _ctx.RunCleanups();
        else _ctx.FlushEffects();
        Assert.Equal(
            unmount
                ? "effect cleanup 1 | early cleanup 1"
                : "effect cleanup 1 | early cleanup 1 | effect 3 | early 3",
            Take());
    }

    [Fact]
    public void An_Effect_That_Renders_Again_Before_It_Returns_Keeps_The_Next_Effects()
    {
        void RenderTwoHooks(int first, int second)
        {
            _ctx.BeginRender(static () => { });
            _ctx.UseEffect(() =>
            {
                _log.Add($"a{first}");
                // What setState does when the rerender callback is synchronous.
                if (first == 1) RenderTwoHooks(2, 2);
                return () => _log.Add($"a{first} cleanup");
            }, first);
            _ctx.UseEffect(() => { _log.Add($"b{second}"); return () => _log.Add($"b{second} cleanup"); }, second);
        }
        RenderTwoHooks(0, 0);
        _ctx.FlushEffects();
        Take();

        RenderTwoHooks(1, 0);
        _ctx.FlushEffects();
        Assert.Equal("a0 cleanup | a1", Take());
        Assert.True(_ctx.HasPendingEffects);
        _ctx.FlushEffects();
        Assert.Equal("a1 cleanup | b0 cleanup | a2 | b2", Take());
        Assert.False(_ctx.HasPendingEffects);
        _ctx.RunCleanups();
        Assert.Equal("a2 cleanup | b2 cleanup", Take());
    }

    [Fact]
    public void A_Cleanup_That_Renders_Again_Leaves_The_Next_Cleanups_To_That_Render()
    {
        void RenderTwoHooks(int first, int second)
        {
            _ctx.BeginRender(static () => { });
            _ctx.UseEffect(() =>
            {
                _log.Add($"a{first}");
                return () =>
                {
                    _log.Add($"a{first} cleanup");
                    if (first == 0) RenderTwoHooks(1, 1);
                };
            }, first);
            _ctx.UseEffect(() => { _log.Add($"b{second}"); return () => _log.Add($"b{second} cleanup"); }, second);
        }
        RenderTwoHooks(0, 0);
        _ctx.FlushEffects();
        Take();

        RenderTwoHooks(1, 0);
        _ctx.FlushEffects();
        Assert.Equal("a0 cleanup | a1", Take());
        Assert.True(_ctx.HasPendingEffects);
        _ctx.FlushEffects();
        Assert.Equal("b0 cleanup | b1", Take());
        Assert.False(_ctx.HasPendingEffects);
    }

    [Fact]
    public void A_Throwing_Cleanup_Runs_Once()
    {
        int runs = 0;
        void RenderThrowing(int dep)
        {
            _ctx.BeginRender(static () => { });
            _ctx.UseEffect(() => () => { runs++; throw new InvalidOperationException("boom"); }, dep);
        }
        RenderThrowing(1);
        _ctx.FlushEffects();
        RenderThrowing(2);
        Assert.Throws<InvalidOperationException>(_ctx.FlushEffects);
        _ctx.FlushEffects();
        Assert.Equal(1, runs);
    }

    [Fact]
    public void Effects_After_A_Throwing_One_Stay_Pending()
    {
        _ctx.BeginRender(static () => { });
        _ctx.UseEffect(() => throw new InvalidOperationException("boom"), 1);
        _ctx.UseEffect(() => _log.Add("later"), 1);
        Assert.Throws<InvalidOperationException>(_ctx.FlushEffects);
        Assert.True(_ctx.HasPendingEffects);
        _ctx.FlushEffects();
        Assert.Equal("later", Take());
        Assert.False(_ctx.HasPendingEffects);
    }
}