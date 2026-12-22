// Tests for the `mur check` mirrors of the render-purity analyzer (REACTOR_STATE_002 to _008, issue
// #1924). The diagnostics come from the real RenderPurityAnalyzer over the live Reactor assembly and
// reach the rules the way `mur check` reads them: printed as MSBuild output lines and parsed back with
// CheckCommand.ParseDiagnostics. So each rule is checked against the message it will actually parse.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.UI.Reactor.Analyzers;
using Microsoft.UI.Reactor.Cli.Check;
using Microsoft.UI.Reactor.Cli.Check.Rules;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.CheckCommandTests.Rules;

public class RenderPurityRulesTests
{
    private const string SharedStatic = """
        static class Store { public static readonly List<string> Cart = new(); }
        class Shop : Component { public override Element Render() => TextBlock($"{Store.Cart.Count}"); }
        class AddButton : Component
        {
            public override Element Render()
            {
                var (clicks, setClicks) = UseState(0);
                return Button("Add", () => { Store.Cart.Add("apple"); setClicks(clicks + 1); });
            }
        }
        """;

    public static TheoryData<string, string, string, string, string> Cases => new()
    {
        {
            "REACTOR_STATE_002", "PropsMutationRule",
            """
            record CartProps(List<string> Items);
            class AddButton : Component<CartProps>
            {
                public override Element Render() => Button("Add", () => Props.Items.Add("apple"));
            }
            """,
            "don't change 'Props.Items', ask the parent through a callback prop",
            "'Props.Items' belongs to the parent"
        },
        {
            "REACTOR_STATE_002", "PropsMutationRule",
            """
            record ItemsProps(List<string> Items);
            class Sorted : Component<ItemsProps>
            {
                public override Element Render()
                {
                    Props.Items.Sort();
                    return TextBlock(Props.Items[0]);
                }
            }
            """,
            "work on a copy of 'Props.Items' instead of changing it",
            "'Props.Items' belongs to the parent"
        },
        {
            "REACTOR_STATE_002", "PropsMutationRule",
            """
            record ItemsProps(List<string> Items);
            class Renamed : Component<ItemsProps>
            {
                public override Element Render()
                {
                    Props.Items[0] = "first";
                    return TextBlock(Props.Items[0]);
                }
            }
            """,
            "work on a copy of 'Props.Items' instead of changing it",
            "'Props.Items[0]' belongs to the parent"
        },
        {
            "REACTOR_STATE_003", "SharedMutationSetterRule", SharedStatic,
            "keep 'Store.Cart' in state or a context and pass a new value",
            "'setClicks' only re-renders its own component"
        },
        {
            "REACTOR_STATE_003", "SharedMutationSetterRule",
            """
            static class Contexts { public static readonly Context<List<string>> Cart = new(new List<string>()); }
            class AddButton : Component
            {
                public override Element Render()
                {
                    var cart = UseContext(Contexts.Cart);
                    var (clicks, setClicks) = UseState(0);
                    return Button("Add", () => { cart.Add("apple"); setClicks(clicks + 1); });
                }
            }
            """,
            "have the provider replace the whole context value instead of changing 'cart'",
            "'setClicks' only re-renders its own component"
        },
        {
            "REACTOR_STATE_004", "MutableStaticReadRule", SharedStatic,
            "move 'Cart' into state, a context or UseObservable",
            "'Cart' changes without a re-render"
        },
        {
            "REACTOR_STATE_005", "ComponentFieldStateRule",
            """
            class Counter : Component
            {
                int _count;
                public override Element Render() => Button($"{_count}", () => _count++);
            }
            """,
            "hold '_count' in UseState, or UseRef if it isn't rendered",
            "'_count' changes in a handler without a re-render"
        },
        {
            "REACTOR_STATE_006", "AlwaysShouldUpdateRule",
            """
            class Badge : Component
            {
                protected override bool ShouldUpdate() => true;
                public override Element Render() => TextBlock("b");
            }
            """,
            "move what 'Badge' reads into state, a context or an observable, then remove ShouldUpdate()",
            "'Badge' skips its update check"
        },
        {
            "REACTOR_STATE_007", "HandlerLocalWriteRule",
            """
            class Counter : Component
            {
                public override Element Render()
                {
                    int count = 0;
                    return Button($"{count}", () => count++);
                }
            }
            """,
            "hold 'count' in UseState, or UseRef if it isn't rendered",
            "the next render resets 'count'"
        },
        {
            "REACTOR_STATE_007", "HandlerLocalWriteRule",
            """
            class Counter : Component
            {
                public override Element Render()
                {
                    var (count, setCount) = UseState(0);
                    return Button($"{count}", () => count++);
                }
            }
            """,
            "call 'setCount' instead of assigning 'count'",
            "assigning 'count' doesn't update the state"
        },
        {
            "REACTOR_STATE_008", "PropsShouldUpdateRule",
            """
            record NameProps(string Name);
            class Named : Component<NameProps>
            {
                protected override bool ShouldUpdate() => false;
                public override Element Render() => TextBlock(Props.Name);
            }
            """,
            "override ShouldUpdate(NameProps? oldProps, NameProps? newProps) instead",
            "the parameterless ShouldUpdate() is never called"
        },
        {
            "REACTOR_STATE_008", "PropsShouldUpdateRule",
            """
            class Page : Component<int>
            {
                protected override bool ShouldUpdate() => true;
                public override Element Render() => TextBlock(Props.ToString());
            }
            """,
            "override ShouldUpdate(int oldProps, int newProps) instead",
            "the parameterless ShouldUpdate() is never called"
        },
        {
            "REACTOR_STATE_008", "PropsShouldUpdateRule",
            """
            class Pair : Component<(int oldProps, int newProps)>
            {
                protected override bool ShouldUpdate() => true;
                public override Element Render() => TextBlock(Props.oldProps.ToString());
            }
            """,
            "override ShouldUpdate((int oldProps, int newProps) oldProps, (int oldProps, int newProps) newProps) instead",
            "the parameterless ShouldUpdate() is never called"
        },
        {
            "REACTOR_STATE_008", "PropsShouldUpdateRule",
            """
            record NameProps(string Name);
            class Named : Component<NameProps>
            {
                protected override bool ShouldUpdate() => true;
                protected override bool ShouldUpdate(NameProps? oldProps, NameProps? newProps) => !Equals(oldProps, newProps);
                public override Element Render() => TextBlock(Props.Name);
            }
            """,
            "move this logic into the existing ShouldUpdate(NameProps? oldProps, NameProps? newProps)",
            "the parameterless ShouldUpdate() is never called"
        },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Rule_lifts_the_names_out_of_the_analyzer_message(string id, string ruleName, string source, string text, string evidence)
    {
        var (diags, c) = await AnalyzeAsync(source);
        var diag = Assert.Single(diags, d => d.Code == id);

        var s = RunRule(diag, c);
        Assert.NotNull(s);
        Assert.Equal(ruleName, s!.SuggesterName);
        Assert.True(s.IsRule);
        Assert.Equal(text, s.Text);
        Assert.Contains(evidence, s.Evidence, StringComparison.Ordinal);
        Assert.Contains($"analyzer:{id}", s.Evidence, StringComparison.Ordinal);

        Assert.Null(RunRule(diag with { Code = "REACTOR_MOD_001" }, c));
        Assert.Null(RunRule(diag with { Message = "something else entirely" }, c));
    }

    [Fact]
    public async Task Pure_render_produces_no_diagnostic_against_live_reactor()
    {
        var (diags, _) = await AnalyzeAsync("""
            record CartProps(List<string> Items, Action<string> OnAdd);
            class AddButton : Component<CartProps>
            {
                public override Element Render()
                {
                    var (count, setCount) = UseState(0);
                    return Button($"Add ({count})", () => { Props.OnAdd("apple"); setCount(count + 1); });
                }
            }
            """);
        Assert.Empty(diags);
    }

    private static Suggestion? RunRule(CheckCommand.Diag diag, CSharpCompilation c)
    {
        var registry = RuleRegistry.Of(new IRulePattern[]
        {
            new PropsMutationRule(), new SharedMutationSetterRule(), new MutableStaticReadRule(), new ComponentFieldStateRule(),
            new AlwaysShouldUpdateRule(), new HandlerLocalWriteRule(), new PropsShouldUpdateRule(),
        });
        return new SuggesterOrchestrator(rules: registry).SuggestAgainst(diag, c);
    }

    private static async Task<(CheckCommand.Diag[] Diags, CSharpCompilation Compilation)> AnalyzeAsync(string members)
    {
        var source = CSharpSyntaxTree.ParseText($"""
            using System;
            using System.Collections.Generic;
            using Microsoft.UI.Reactor;
            using Microsoft.UI.Reactor.Core;
            using static Microsoft.UI.Reactor.Factories;

            {members}
            """, path: "Probe.cs", cancellationToken: TestContext.Current.CancellationToken);

        var compilation = RuleTargetResolutionTests.BuildLiveReactorCompilation().AddSyntaxTrees(source);
        var errors = compilation.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree == source)
            .ToArray();
        Assert.True(errors.Length == 0, string.Join("\n", errors.Select(e => e.ToString())));

        var diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new RenderPurityAnalyzer()))
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        // The shape csc prints: `file(line,col): warning ID: message [project]`, one per line. Info
        // rules print like this only when a project raises them, which is when `mur check` sees them.
        var output = string.Join("\n", diagnostics.Select(d =>
        {
            var span = d.Location.GetLineSpan();
            return $"{span.Path}({span.StartLinePosition.Line + 1},{span.StartLinePosition.Character + 1}): warning {d.Id}: " +
                d.GetMessage(global::System.Globalization.CultureInfo.InvariantCulture) + " [C:\\app\\App.csproj]";
        }));
        var parsed = CheckCommand.ParseDiagnostics(output).ToArray();
        Assert.Equal(diagnostics.Length, parsed.Length);
        return (parsed, compilation);
    }
}
