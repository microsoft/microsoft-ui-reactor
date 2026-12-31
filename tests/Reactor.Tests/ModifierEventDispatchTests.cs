using System.Reflection;
using System.Reflection.Emit;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Tests.Architecture;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Each routed event has its own subscribe helper, trampoline and handler slot, matched only by name.
/// Raising most of them needs real input, so these check the wiring itself: the helper binds that
/// event's trampoline, and the trampoline calls that event's handler and no other.
/// </summary>
public class ModifierEventDispatchTests
{
    private const BindingFlags Members =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly FieldInfo[] Slots = typeof(ModifierEventHandlerState).GetFields(Members)
        .Where(field => field.Name.StartsWith("Current", StringComparison.Ordinal)).ToArray();

    public static TheoryData<string> Events => new(Slots.Select(slot => slot.Name["Current".Length..]));

    [Theory]
    [MemberData(nameof(Events))]
    public void Trampoline_CallsOnlyItsOwnHandler(string eventName)
    {
        var log = new List<string>();
        var state = new ModifierEventHandlerState();
        var record = typeof(Recorder).GetMethod(nameof(Recorder.Record))!;
        foreach (var slot in Slots)
            slot.SetValue(state, record.CreateDelegate(slot.FieldType, new Recorder(slot.Name, log)));

        var dispatch = typeof(ModifierEventHandlerState).GetMethod("Dispatch" + eventName, Members);
        Assert.NotNull(dispatch);
        dispatch.Invoke(state, [null, null]);

        Assert.Equal(["Current" + eventName], log);
    }

    [Theory]
    [MemberData(nameof(Events))]
    public void SubscribeHelper_BindsItsOwnTrampoline(string eventName)
    {
        var subscribe = typeof(ModifierEvents).GetMethod($"Ensure{eventName}Subscribed", Members);
        Assert.NotNull(subscribe);

        var bound = HotPathClosureTests.MethodReferences(subscribe)
            .Where(reference => reference.OpCode == OpCodes.Ldftn && reference.Target.DeclaringType == typeof(ModifierEventHandlerState))
            .Select(reference => reference.Target.Name);
        Assert.Equal(["Dispatch" + eventName], bound);
    }

    private sealed class Recorder(string name, List<string> log)
    {
        // Every slot is an Action of two reference types, so one method fits them all.
        public void Record(object? sender, object? args) => log.Add(name);
    }
}
