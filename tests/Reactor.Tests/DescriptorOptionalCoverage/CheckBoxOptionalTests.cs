using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;
using Microsoft.UI.Xaml;
using Xunit;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.Tests.DescriptorOptionalCoverage;

public class CheckBoxOptionalTests
{
    [Fact]
    public void ControlledEntry_UsesOptionalGateTransitions() =>
        DescriptorOptionalHarness.AssertOptionalGate<bool?>(
            CheckBoxElement.Descriptor,
            new CheckBoxElement(),
            new CheckBoxElement((bool?)true),
            new CheckBoxElement((bool?)true),
            new CheckBoxElement());

    // The descriptor answers "is there a callback" separately from building one, so the two selectors
    // have to agree. If they don't, the control never subscribes or the callback is never called.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void HasCallback_AgreesWithTheCallback(bool isCheckedChanged, bool checkedStateChanged)
    {
        var log = new List<string>();
        var element = new CheckBoxElement(OnIsCheckedChanged: isCheckedChanged ? v => log.Add($"bool {v}") : null)
        {
            OnCheckedStateChanged = checkedStateChanged ? v => log.Add($"state {v?.ToString() ?? "null"}") : null,
        };
        var entry = Assert.Single(CheckBoxElement.Descriptor.Properties
            .OfType<ControlledPropEntry<CheckBoxElement, WinUI.CheckBox, bool?, RoutedEventArgs>>());

        var callback = entry.GetCallback(element);
        Assert.NotNull(entry.HasCallbackSelector);
        Assert.Equal(isCheckedChanged || checkedStateChanged, entry.HasCallbackSelector(element));
        Assert.Equal(isCheckedChanged || checkedStateChanged, callback is not null);

        callback?.Invoke(true);
        callback?.Invoke(null);
        string[] expected = checkedStateChanged ? ["state True", "state null"] : isCheckedChanged ? ["bool True"] : [];
        Assert.Equal(expected, log);
    }
}

