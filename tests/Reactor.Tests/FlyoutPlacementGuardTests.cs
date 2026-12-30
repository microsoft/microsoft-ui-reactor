using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.UI.Reactor.Cli.Pack;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml.Controls.Primitives;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Regression cover for the <c>Flyout(...)</c>-with-default-placement process kill.
///
/// WinUI's <c>FlyoutBase::ShowAtCore</c> validates the effective placement through
/// <c>FlyoutBase::ValidateAndSetParameters</c>, whose switch only accepts <c>0..12</c>
/// and fails everything else with <c>E_INVALIDARG</c>. <c>FlyoutPlacementMode.Auto</c>
/// is <c>13</c>, so a flyout left at <c>Auto</c> fail-fasts the process the moment it is
/// shown. Reactor's element records default to <c>Auto</c>, so the value must never reach
/// the WinUI DP.
///
/// These are headless tests: <see cref="FlyoutPlacementMode"/> is a WinRT enum (a value
/// type) so it is safe to touch, and the positive routing test only parses source text — no
/// <c>Microsoft.UI.Xaml</c> object is constructed.
/// </summary>
public class FlyoutPlacementGuardTests
{
    // ════════════════════════════════════════════════════════════════
    //  Decision function — the guard itself
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// The 13 placement values WinUI's validator switch accepts (0..12). Spelled out
    /// rather than derived from the enum so that a future WinUI enum addition shows up
    /// as a deliberate failure in <see cref="Accepted_Values_Cover_The_Whole_Enum_Except_Auto"/>
    /// instead of silently widening the guard.
    /// </summary>
    private static readonly FlyoutPlacementMode[] s_validatorAcceptedModes =
    [
        FlyoutPlacementMode.Top,
        FlyoutPlacementMode.Bottom,
        FlyoutPlacementMode.Left,
        FlyoutPlacementMode.Right,
        FlyoutPlacementMode.Full,
        FlyoutPlacementMode.TopEdgeAlignedLeft,
        FlyoutPlacementMode.TopEdgeAlignedRight,
        FlyoutPlacementMode.BottomEdgeAlignedLeft,
        FlyoutPlacementMode.BottomEdgeAlignedRight,
        FlyoutPlacementMode.LeftEdgeAlignedTop,
        FlyoutPlacementMode.LeftEdgeAlignedBottom,
        FlyoutPlacementMode.RightEdgeAlignedTop,
        FlyoutPlacementMode.RightEdgeAlignedBottom,
    ];

    public static TheoryData<FlyoutPlacementMode> ValidatorAcceptedModes()
        => new(s_validatorAcceptedModes);

    [Theory]
    [MemberData(nameof(ValidatorAcceptedModes))]
    public void ShouldApply_Is_True_For_Every_Placement_WinUI_Accepts(FlyoutPlacementMode mode)
    {
        Assert.True(
            FlyoutPlacement.ShouldApply(mode),
            $"{mode} is inside WinUI's accepted 0..12 range and must be written to FlyoutBase.Placement.");
    }

    [Fact]
    public void ShouldApply_Is_False_For_Auto()
    {
        // Auto == 13 falls off the end of ValidateAndSetParameters' switch → E_INVALIDARG
        // → stowed ArgumentException → process termination when the flyout is shown.
        Assert.False(FlyoutPlacement.ShouldApply(FlyoutPlacementMode.Auto));
    }

    [Fact]
    public void Auto_Is_The_Only_Value_Outside_The_Validator_Range()
    {
        // Pins the premise the guard rests on: Auto is 13, everything else is 0..12.
        Assert.Equal(13, (int)FlyoutPlacementMode.Auto);

        var outsideRange = Enum.GetValues<FlyoutPlacementMode>()
            .Where(mode => (int)mode is < 0 or > 12)
            .ToList();

        Assert.Equal([FlyoutPlacementMode.Auto], outsideRange);
    }

    [Fact]
    public void Accepted_Values_Cover_The_Whole_Enum_Except_Auto()
    {
        var accepted = s_validatorAcceptedModes.ToHashSet();

        var expected = Enum.GetValues<FlyoutPlacementMode>()
            .Where(mode => mode != FlyoutPlacementMode.Auto)
            .ToHashSet();

        Assert.Equal(expected, accepted);
    }


    // Native write detection and its shape tests now live in
    // FlyoutPlacementWriteAnalyzerTests (REACTOR_FLYOUT_001). Keep the independent
    // positive inventory: removing a write is not an analyzer diagnostic.
    private static readonly string[] PlacementApplyingMethods =
    [
        "CreateFlyoutFromElement",
        "CreateMenuSession",
        "MountCommandBarFlyout",
        "MountFlyout",
        "UpdateCommandBarFlyout",
        "UpdateFlyoutElement",
        "UpdateFlyoutInPlace",
    ];

    [Fact]
    public void Every_Flyout_Site_Routes_Through_The_Choke_Point()
    {
        // The half the write analyzer cannot see: a site that stopped applying placement
        // altogether writes nothing, so it would pass "no direct write" vacuously. Assert the
        // positive — each of these methods still calls FlyoutPlacement.Apply. Dropping all
        // calls in a method fails here; a replacement helper's native writes fail the analyzer.
        //
        // Scope: method granularity, deliberately. A syntactic scan cannot tell which branch
        // of a multi-branch method a call sits in — deleting one of UpdateCommandBarFlyout's
        // two calls still leaves the method "routed" here. Per-branch coverage is therefore
        // the selftests' job, and each branch has an assertion that fails without its call:
        // CbfReset_AutoRestoresDefaultPlacement (reuse-existing arm),
        // CmdBarFlyout_FreshPlacementBottom (fresh-flyout arm), and
        // CbfReset_ExplicitPlacementApplied (mount) — that last one mounts an explicit
        // Bottom, so dropping the mount call strands WinUI's own default and fails it.
        // CbfAuto_OpenedWithoutFailFast is *not* the mount oracle: an Auto mount clears the
        // DP to that same default, which is exactly what deleting the call also produces.
        var routed = ScanCoreForChokePointCalls()
            .Select(c => c.Method)
            .ToHashSet(StringComparer.Ordinal);

        var missing = PlacementApplyingMethods.Where(m => !routed.Contains(m)).ToList();
        Assert.True(
            missing.Count == 0,
            $"[{string.Join(", ", missing)}] no longer call FlyoutPlacement.Apply. Either they " +
            "stopped applying placement — which the write analyzer cannot detect, because a " +
            "missing write is not a bypass — or they were renamed, in which case update " +
            $"{nameof(PlacementApplyingMethods)}.");

        // Set equality, not containment: an unlisted site would otherwise be silently
        // unguarded, which is the failure mode this whole class exists to prevent.
        var unlisted = routed
            .Where(m => !PlacementApplyingMethods.Contains(m, StringComparer.Ordinal))
            .OrderBy(m => m, StringComparer.Ordinal)
            .ToList();
        Assert.True(
            unlisted.Count == 0,
            $"[{string.Join(", ", unlisted)}] call FlyoutPlacement.Apply but are not listed in " +
            $"{nameof(PlacementApplyingMethods)}. Add them — and if a new site has more than one " +
            "branch, add a selftest per branch, because this test is method-granular and cannot " +
            "tell them apart.");
    }

    [Fact]
    public void Scanner_Reads_The_Whole_Core_Library()
    {
        // Guard the source walk used by the positive routing inventory:
        // a narrowed scan could miss unlisted FlyoutPlacement.Apply call sites.
        Assert.True(
            CoreSourceFiles().Count > 100,
            "Expected to scan the whole src/Reactor tree; the source walk found too few files.");
    }

    [Fact]
    public void Scanner_Attributes_Each_Call_To_Its_Enclosing_Method()
    {
        const string source = """
            class Sample
            {
                void MountCommandBarFlyout() { FlyoutPlacement.Apply(flyout, placement); }
                void MountFlyout() { Core.FlyoutPlacement.Apply(flyout, placement); }
            }
            """;
        var calls = FindChokePointCalls("synthetic.cs", source).ToList();
        Assert.Equal(2, calls.Count);
        Assert.Equal(["MountCommandBarFlyout", "MountFlyout"], calls.Select(c => c.Method).OrderBy(m => m, StringComparer.Ordinal));
    }

    [Fact]
    public void Scanner_Finds_Choke_Point_Calls_Regardless_Of_Qualification()
    {
        // Anti-vacuity for the positive-routing test: a call matcher that missed the shape
        // actually used in src/Reactor would turn that test into a permanent failure rather
        // than a silent pass, but a matcher that is too loose is the real risk — prove it
        // ignores same-named Apply calls on other owners.
        const string source = """
            class Sample
            {
                void MountFlyout()
                {
                    FlyoutPlacement.Apply(flyout, flyEl.Placement);
                    Core.FlyoutPlacement.Apply(flyout, flyEl.Placement);
                    SomethingElse.Apply(flyout, flyEl.Placement);
                    FlyoutPlacement.ShouldApply(flyEl.Placement);
                }
            }
            """;

        var calls = FindChokePointCalls("synthetic.cs", source).ToList();

        Assert.True(
            calls.Count == 2,
            "The choke-point matcher must accept both qualification forms and reject " +
            $"same-named Apply calls on other owners, or {nameof(Every_Flyout_Site_Routes_Through_The_Choke_Point)} " +
            $"passes vacuously. Got: [{string.Join(", ", calls.Select(c => c.Method))}].");
        Assert.All(calls, c => Assert.Equal("MountFlyout", c.Method));
    }

    private readonly record struct ChokePointCall(string File, int Line, string Method);
    private static readonly Lazy<List<string>> s_coreSourceFiles = new(FindCoreSourceFiles);
    private static readonly Lazy<List<ChokePointCall>> s_chokePointCalls = new(ScanCoreForCalls);
    private static List<string> CoreSourceFiles() => s_coreSourceFiles.Value;
    private static List<ChokePointCall> ScanCoreForChokePointCalls() => s_chokePointCalls.Value;

    private static List<string> FindCoreSourceFiles()
    {
        var root = RepoRootFinder.FindRepoRoot();
        Assert.NotNull(root);
        var coreDir = Path.Join(root!, "src", "Reactor");
        Assert.True(Directory.Exists(coreDir), $"src/Reactor not found at {coreDir}");
        return Directory.EnumerateFiles(coreDir, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                     && !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
    }

    private static List<ChokePointCall> ScanCoreForCalls()
    {
        var calls = new List<ChokePointCall>();
        foreach (var file in CoreSourceFiles()) calls.AddRange(FindChokePointCalls(file, File.ReadAllText(file)));
        return calls;
    }

    private static IEnumerable<ChokePointCall> FindChokePointCalls(string file, string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot().DescendantNodes()
            .OfType<InvocationExpressionSyntax>().Where(IsChokePointCall)
            .Select(invocation => new ChokePointCall(file,
                invocation.GetLocation().GetLineSpan().StartLinePosition.Line + 1, EnclosingMethodName(invocation)));

    // This positive inventory retains its existing method-granular scope and call
    // spelling convention. A type alias (FP.Apply) is not matched; an existing
    // listed site then fails as missing. Native write identity is the analyzer's
    // job; per-branch absence remains the live fixtures' job.
    private static bool IsChokePointCall(InvocationExpressionSyntax invocation)
        => invocation.Expression is MemberAccessExpressionSyntax
           { Name.Identifier.Text: "Apply", Expression: var owner }
            && LeafName(owner) == nameof(FlyoutPlacement);

    private static string LeafName(ExpressionSyntax expression) => expression switch
    {
        MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
        SimpleNameSyntax simple => simple.Identifier.Text,
        _ => expression.ToString(),
    };

    private static string EnclosingMethodName(SyntaxNode node)
    {
        for (var n = node.Parent; n is not null; n = n.Parent)
        {
            switch (n)
            {
                case MethodDeclarationSyntax m: return m.Identifier.Text;
                case LocalFunctionStatementSyntax lf: return lf.Identifier.Text;
                case ConstructorDeclarationSyntax c: return c.Identifier.Text;
                case AccessorDeclarationSyntax a when a.Parent?.Parent is PropertyDeclarationSyntax p: return p.Identifier.Text;
                case PropertyDeclarationSyntax p2: return p2.Identifier.Text;
            }
        }
        return "<none>";
    }
}
