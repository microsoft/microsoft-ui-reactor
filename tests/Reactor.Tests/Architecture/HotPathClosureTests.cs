using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Microsoft.UI.Reactor.Controls;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;
using Microsoft.UI.Reactor.Core.V1Protocol.Handlers;
using Microsoft.UI.Reactor.Hooks;
using Xunit;
using DataGridState = Microsoft.UI.Reactor.Controls.DataGridState<object>;

namespace Microsoft.UI.Reactor.Tests.Architecture;

/// <summary>
/// Methods that run on every render or update must not create a closure object.
/// </summary>
/// <remarks>
/// C# creates a closure where the captured variable's scope begins, not where the lambda is. A lambda
/// that captures a parameter therefore allocates on entry to the method, even on the path that
/// returns early, and nothing in the source shows it. Most of these methods need a live WinUI control,
/// so this reads their IL instead of measuring allocations.
/// If one of them has to keep a callback, create it in a separate method that only the path that needs
/// it calls. If the callback runs at once, pass its state as an argument to a <c>static</c> lambda.
/// </remarks>
public class HotPathClosureTests
{
    private const BindingFlags AllMembers =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly (Type Type, string[] Methods)[] HotMethods =
    [
        (typeof(HandCodedControlledPropEntry<,,,,>), ["Update"]),
        (typeof(CoercingOneWayPropEntry<,,>), ["Update"]),
        (typeof(ExpanderHandler), ["Update"]),
        (typeof(ListViewHandler), ["Update"]),
        (typeof(GridViewHandler), ["Update"]),
        (typeof(Reconciler),
        [
            "UpdateInlineTextProperties", "UpdateParagraphProperties", "UpdateParagraphTextProperties",
            "UpdateHyperlinkProperties", "ReconcileChild", "SchedulePostLayoutSweep",
            "BindListViewBaseKeyedItems", "BindListViewBaseErasedKeyedItems", "UnmountAndCollectCore",
        ]),
        (typeof(ModifierEvents),
        [
            "EnsureSizeChangedSubscribed", "EnsurePointerPressedSubscribed", "EnsurePointerMovedSubscribed",
            "EnsurePointerReleasedSubscribed", "EnsurePointerEnteredSubscribed", "EnsurePointerExitedSubscribed",
            "EnsurePointerCanceledSubscribed", "EnsurePointerCaptureLostSubscribed",
            "EnsurePointerWheelChangedSubscribed", "EnsureTappedSubscribed", "EnsureDoubleTappedSubscribed",
            "EnsureRightTappedSubscribed", "EnsureHoldingSubscribed", "EnsureKeyDownSubscribed",
            "EnsureKeyUpSubscribed", "EnsurePreviewKeyDownSubscribed", "EnsurePreviewKeyUpSubscribed",
            "EnsureCharacterReceivedSubscribed", "EnsureGotFocusSubscribed", "EnsureLostFocusSubscribed",
            "EnsureAccessKeyDisplayRequestedSubscribed",
        ]),
        (typeof(AccessibilityApplier), ["ApplyAccessibilityModifiers"]),
        (typeof(GestureDispatch), ["ApplyGestureHandlersCore"]),
        (typeof(DragDropDispatch), ["ApplyDragDropHandlersCore"]),
        (typeof(ReferenceEdgeWiring), ["WireReferenceEdge", "WireReferenceListEdge"]),
        (typeof(RenderContext),
        [
            "UseEffectWith", "UseRenderEffectWith", "UseMemoWith", "UseMemoWithDeps",
            "UseObservable", "UseObservableTree", "UseObservableProperty", "UseCollection", "UseExternalStore",
            "UseHighContrastState", "UseReducedMotionState", "UseWindowSize", "UseWindowState", "UseDpi", "UseIsActive",
        ]),
        (typeof(PendingComponent), ["Render"]),
        (typeof(DataGridState), ["GetRowPointerHandler", "GetExpandHandler", "GetCellEditHandler"]),
        (typeof(DataGridComponent<>), ["RenderRow"]),
    ];

    [Fact]
    public void RenderAndUpdateMethods_CreateNoClosure()
    {
        var offenders = new List<string>();
        foreach (var (type, names) in HotMethods)
        {
            foreach (var name in names)
            {
                var methods = Named(type, name);
                Assert.True(methods.Count > 0,
                    $"{type.Name} has no method named {name}. If it was renamed or split, update HotMethods.");
                if (methods.Any(CreatesClosure)) offenders.Add($"{type.Name}.{name}");
            }
        }

        Assert.True(offenders.Count == 0,
            "These run on every render or update and now create a closure each time, whether or not its " +
            "callback is used. Pass the state as an argument, or create the callback in a helper that only " +
            "the path that needs it calls: " + string.Join(", ", offenders));
    }

    // Both keep a callback that needs its closure, one in a plain and one in a generic method, so an
    // empty result above means there is nothing to find rather than that the reader finds nothing.
    [Fact]
    public void Reader_Finds_A_Closure_That_Is_There()
    {
        Assert.Contains(Named(typeof(AccessibilityApplier), "DeferLabeledBy"), CreatesClosure);
        Assert.Contains(Named(typeof(DataGridState), "CreateExpandHandler"), CreatesClosure);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Test-only: reads the IL of untrimmed assemblies on disk.")]
    private static List<MethodInfo> Named(Type type, string name) =>
        type.GetMethods(AllMembers).Where(method => method.Name == name).ToList();

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Test-only: reads the IL of untrimmed assemblies on disk.")]
    private static bool CreatesClosure(MethodInfo method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null) return false;

        var typeArguments = method.DeclaringType!.GetGenericArguments();
        var methodArguments = method.GetGenericArguments();
        for (int offset = 0; offset < il.Length;)
        {
            var opCode = OpCodesByValue[il[offset] == 0xFE ? (short)(0xFE00 | il[offset + 1]) : il[offset]];
            offset += opCode.Size;
            if (opCode == OpCodes.Newobj)
            {
                var constructor = method.Module.ResolveMethod(BitConverter.ToInt32(il, offset), typeArguments, methodArguments);
                if (constructor!.DeclaringType!.Name.Contains("DisplayClass", StringComparison.Ordinal)) return true;
            }
            offset += OperandSize(opCode, il, offset);
        }
        return false;
    }

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    private static int OperandSize(OpCode opCode, byte[] il, int offset) => opCode.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, offset),
        _ => 4,
    };
}
