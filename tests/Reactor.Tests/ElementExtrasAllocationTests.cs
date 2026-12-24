using System.Runtime.CompilerServices;
using Microsoft.UI.Reactor.Core;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Spec 010 — pins the allocation cost of bucketing <c>CallSite</c> into
/// <see cref="ElementExtras"/>.
///
/// <para><b>Why this exists.</b> The M12 control-model benchmark shows flag-off as
/// byte-identical to baseline, and that measurement is real but narrow: M12's leaves are
/// extras-free, so their bucket is <c>null</c> and the new field costs nothing. An
/// element carrying theme bindings, animations, resource overrides or context values
/// allocates the full bucket. An attached-only element defers it until explicitly read.</para>
///
/// <para>That cost is accepted rather than hidden: it is bounded (one field on an object
/// that already exists), proportional to elements carrying extras rather than to all
/// elements, and it buys not widening EVERY element by 24 bytes, which measured at
/// +24.0 B/op on M12 when <c>CallSite</c> was declared inline on the record. These tests
/// make the tax visible so it cannot grow unnoticed.</para>
/// </summary>
public class ElementExtrasAllocationTests
{
    /// <summary>
    /// The inline width a nullable <see cref="SourceLocation"/> contributes: an
    /// 8-byte string reference, a 4-byte line, and the nullable flag, padded to 24 on
    /// x64. This is the exact tax added to every extras bucket.
    /// </summary>
    [Fact]
    public void CallSiteContributesTwentyFourBytesToTheBucket()
    {
        Assert.Equal(24, Unsafe.SizeOf<SourceLocation?>());
    }

    /// <summary>
    /// Regression guard starting from a NON-NULL behavioral bucket, which is the case
    /// the M12 benchmark cannot reach. If someone adds another bucketed field, this
    /// fails and forces a deliberate decision rather than silent growth.
    /// </summary>
    [Fact]
    public void BehavioralExtrasBucketStaysAtItsMeasuredSize()
    {
        const int N = 50_000;
        const double ExpectedBytes = 80.0;

        // Warm up so the first-touch allocations of the type handle are not counted.
        for (int i = 0; i < 1_000; i++)
        {
            var warm = new ElementExtras();
            GC.KeepAlive(warm);
        }

        var sink = new ElementExtras[N];
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < N; i++)
        {
            sink[i] = new ElementExtras();
        }
        var after = GC.GetAllocatedBytesForCurrentThread();
        GC.KeepAlive(sink);

        var perInstance = (after - before) / (double)N;

        Assert.True(
            Math.Abs(perInstance - ExpectedBytes) < 0.5,
            $"ElementExtras is {perInstance:F2} B/instance, expected {ExpectedBytes:F2}. " +
            "Spec 010 bucketed CallSite here, which costs 24 of those bytes even when source mapping is off. " +
            "If this grew, another bucketed field was added: measure the new tax and update " +
            "both this number and the cost note in docs/guide/source-mapping.md, rather than " +
            "just relaxing the assertion.");
    }

    /// <summary>
    /// The other half of the trade-off, and the reason the bucket was chosen: an element
    /// with no extras must still allocate NO bucket, so the common leaf pays nothing.
    /// Without this, "we bucketed it to keep leaves free" would be an unverified claim.
    /// </summary>
    [Fact]
    public void AnUnstampedLeafAllocatesNoBucketAtAll()
    {
        var bare = new TextBlockElement("hi");

        Assert.Null(bare.Extensions);
        Assert.Null(bare.CallSite);
    }

    /// <summary>
    /// And a stamped one does allocate the bucket — so the test above is pinning a real
    /// distinction rather than a type that never carries extras in the first place.
    /// </summary>
    [Fact]
    public void AStampedLeafDoesAllocateTheBucket()
    {
        var stamped = new TextBlockElement("hi") with { CallSite = new SourceLocation("F.cs", 1, 0) };

        Assert.NotNull(stamped.Extensions);
        Assert.Equal(1, stamped.CallSite!.Value.LineNumber);
    }

    /// <summary>
    /// Stamping gives every element from a call site the SAME bucket when the call site is
    /// its only extra: the bucket is immutable, and a per-element bucket was the
    /// largest retained cost of source mapping / diagnostics mode (K perf investigation).
    /// A bucket that also carries behavior is still per element, and still keeps the site.
    /// </summary>
    [Fact]
    public void StampedLeavesFromOneCallSiteShareTheBucket()
    {
        var site = new SourceLocation("Shared.cs", 7, 3);
        var a = new TextBlockElement("a") with { CallSite = site };
        var b = new TextBlockElement("b") with { CallSite = new SourceLocation("Shared.cs", 7, 3) };
        var other = new TextBlockElement("c") with { CallSite = new SourceLocation("Shared.cs", 8, 0) };

        Assert.Same(a.Extensions, b.Extensions);
        Assert.NotSame(a.Extensions, other.Extensions);
        Assert.Equal(site, b.CallSite);

        var withBehavior = new TextBlockElement("d") { Attached = new Dictionary<Type, object> { [typeof(int)] = 1 } } with { CallSite = site };
        Assert.NotSame(a.Extensions, withBehavior.Extensions);
        Assert.Equal(site, withBehavior.CallSite);
        Assert.NotNull(withBehavior.Attached);
        Assert.Null(a.Attached);

        // Adding behavior to a stamped element copies the shared bucket; the shared one and
        // its other users are untouched.
        var derived = a with { Attached = new Dictionary<Type, object> { [typeof(int)] = 2 } };
        Assert.NotSame(a.Extensions, derived.Extensions);
        Assert.Equal(site, derived.CallSite);
        Assert.Null(a.Attached);
        Assert.Null(b.Attached);
        Assert.Same(a.Extensions, b.Extensions);
    }

    [Fact]
    public void GridOnly_DiffEqualityHashAndTagChecks_DoNotMaterializeFullExtras()
    {
        var attached = new Dictionary<Type, object> { [typeof(GridAttached)] = new GridAttached(2, 3) };
        var stamped = new TextBlockElement("cell") { Attached = attached, CallSite = new SourceLocation("Grid.cs", 7, 1) };
        var previous = new TextBlockElement[1024];
        var current = new TextBlockElement[previous.Length];
        long Measure()
        {
            // A projection is cached per holder. Neither side may reuse a warmed holder.
            for (int i = 0; i < previous.Length; i++)
                previous[i] = new TextBlockElement("cell") { Attached = attached };

            int skipped = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < current.Length; i++)
            {
                var cell = current[i] = new TextBlockElement("cell") { Attached = attached };
                if (Reconciler.NeedsTag(cell) && Element.HasBehavioralExtras(cell)
                    && Element.CanSkipUpdate(previous[i], cell) && Element.ExtrasEqual(previous[i], cell)
                    && cell.GetAttached<GridAttached>()?.Column == 3
                    && cell == stamped && stamped == cell && cell.GetHashCode() == stamped.GetHashCode())
                    skipped++;
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(current.Length, skipped);
            return bytes;
        }

        Measure();
        long minimum = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
            minimum = Math.Min(minimum, Measure());
        GC.KeepAlive(current);
        Assert.InRange(minimum, 1, 161L * current.Length);
    }

    [Fact]
    public void AttachedOnlyLeavesShareEmptyAnimationsAcrossClones()
    {
        var a = new TextBlockElement("a") { Attached = new Dictionary<Type, object> { [typeof(int)] = 1 } };
        var b = new TextBlockElement("b") { Attached = new Dictionary<Type, object> { [typeof(int)] = 2 } };
        var animated = a with { ConnectedAnimationKey = "hero" };

        Assert.Same(a.Extensions!.Animations, b.Extensions!.Animations);
        Assert.Null(a.ConnectedAnimationKey);
        Assert.Equal("hero", animated.ConnectedAnimationKey);
        var cleared = animated with { ConnectedAnimationKey = null };
        Assert.Equal(a, cleared);
        Assert.Equal(a.GetHashCode(), cleared.GetHashCode());
    }
}
