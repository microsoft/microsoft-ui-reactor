namespace Microsoft.UI.Reactor.SourceMap.Tests.SetRivals;

/// <summary>Imported only by <see cref="WrapperGeneratedMemberTests"/>.</summary>
public static class SetRivalExtensions
{
    public static string Set(this object value, global::System.Action<FakeGauge> configure) => "rival";

    public static string Set(this object value, global::System.Action<FakeDial> configure) => "rival";

    // Applies to the record (records implement IEquatable<Self>) without applying to every
    // element, so the wrapper generator still emits its own BackgroundSizing modifier, which
    // outranks this one once it exists.
    internal static string BackgroundSizing(this global::System.IEquatable<WrappedBorderElement> value, global::Microsoft.UI.Xaml.Controls.BackgroundSizing sizing) => "rival";

    // A generated modifier whose name starts with "On" (FakeBeacon.Online), not an On{Event}
    // delegate: it outranks this rival once it exists.
    public static string Online(this global::System.IEquatable<FakeBeaconElement> value, bool online) => "rival";
}
