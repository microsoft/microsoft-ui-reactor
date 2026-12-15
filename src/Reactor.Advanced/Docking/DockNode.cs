using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.Docking;

/// <summary>
/// Sealed algebra of nodes that make up a docking layout. Implementations:
/// <see cref="DockSplit"/>, <see cref="DockTabGroup"/>,
/// <see cref="DockableContent"/> (the abstract pane base; panes are
/// <see cref="Document"/>s or <see cref="ToolWindow"/>s).
/// </summary>
/// <remarks>
/// Spec 045 §4.3. Sealed via the abstract base + sealed concrete records;
/// new node kinds in P3 (<c>DockableWindowRef</c>) extend the algebra
/// additively per §6.4.
/// </remarks>
public abstract record DockNode;

/// <summary>
/// A split container with N children along a single orientation. Children
/// resize via splitters between them; widths/heights drive initial layout
/// and are persisted across re-mounts.
/// </summary>
/// <remarks>Spec 045 §4.3.</remarks>
public sealed record DockSplit(
    Orientation Orientation,
    IReadOnlyList<DockNode> Children,
    double? Width = null,
    double? Height = null,
    double? MinWidth = null,
    double? MinHeight = null,
    double? MaxWidth = null,
    double? MaxHeight = null) : DockNode;

/// <summary>
/// A group of panes presented as tabs. Panes are reordered by drag inside
/// the group; the active tab is reported via <see cref="SelectedIndex"/>.
/// </summary>
/// <remarks>
/// Spec 045 §4.3. The tab strip uses WinUI <c>TabView</c>; spec §11 keeps
/// that decision through P2 for accessibility shape.
///
/// <para>
/// Spec 046 §6.1 adds the trailing <see cref="Role"/> positional parameter.
/// It defaults to <see cref="DockGroupRole.General"/> so existing layouts
/// keep their pre-046 routing and cull behavior. Set to
/// <see cref="DockGroupRole.DocumentArea"/> to mark a group as the
/// document well (preferred target for <c>Dock(Center)</c> + reserved
/// empty) or <see cref="DockGroupRole.ToolWindowStrip"/> for an edge
/// strip of tool windows.
/// </para>
///
/// <para>
/// <see cref="CompactTabs"/> asks for dense tool-pane tabs; a group whose
/// panes are all <see cref="ToolWindow"/>s gets them by default. Each tab is
/// sized to its title instead of stretched to an equal share of the strip,
/// and unselected tabs keep showing their titles.
/// </para>
/// </remarks>
public sealed record DockTabGroup(
    IReadOnlyList<DockableContent> Documents,
    TabPosition TabPosition = TabPosition.Top,
    bool CompactTabs = false,
    bool ShowWhenEmpty = false,
    int SelectedIndex = -1,
    double? Width = null,
    double? Height = null,
    TabChrome TabChrome = TabChrome.Win11,
    DockGroupRole Role = DockGroupRole.General) : DockNode;

/// <summary>
/// A single dockable pane — the leaf of the dock tree. Carries
/// <see cref="Content"/> (a Reactor element subtree), a stable
/// <see cref="Key"/> for keyed reconciliation across reorderings,
/// and per-pane permission flags.
/// </summary>
/// <remarks>
/// Spec 045 §4.3 / §5.3.1. This is the abstract base of the two pane roles:
/// create panes as <see cref="Document"/> (closable, routes to the document
/// area) or <see cref="ToolWindow"/> (hideable, pinnable to a side strip).
///
/// <para>
/// <see cref="Key"/> identity rules per spec 042 (keyed reconciliation):
/// a stable, equatable value (string, GUID, enum, app domain id) is
/// required for the reconciler to preserve pane state across reorderings
/// and across drag-out / drop-back. <see cref="Key"/> replaces upstream
/// WinUI.Dock's <c>Title</c>-as-key convention (with the <c>##</c>
/// namespace hack) — there is no fallback to title-keying.
/// </para>
/// </remarks>
public abstract record DockableContent : DockNode
{
    /// <summary>The pane's display title (tab caption / floating-window title).</summary>
    public string Title { get; init; }

    /// <summary>The Reactor element subtree mounted as the pane's body.</summary>
    public Element? Content { get; init; }

    /// <summary>
    /// Stable key for reconciler-grade pane identity. Required for state
    /// preservation across reorderings; replaces upstream's title-as-key
    /// convention with no fallback (spec 045 §4.4, §1.4).
    /// </summary>
    public object? Key { get; init; }

    /// <summary>Whether the close button (X) is enabled on this pane.</summary>
    public bool CanClose { get; init; }

    /// <summary>Whether the pin-to-side affordance is enabled on this pane.</summary>
    public bool CanPin { get; init; }

    /// <summary>
    /// Whether the pane can be torn out into a floating window. Default true
    /// (Phase 2 addition; see spec 045 §5.3.8).
    /// </summary>
    public bool CanFloat { get; init; } = true;

    /// <summary>
    /// Whether the pane can be moved (drag-reorder, drag-to-other-group).
    /// Default true (Phase 2 addition; see spec 045 §5.3.8).
    /// </summary>
    public bool CanMove { get; init; } = true;

    /// <summary>Optional fixed width hint (DIPs).</summary>
    public double? Width { get; init; }

    /// <summary>Optional fixed height hint (DIPs).</summary>
    public double? Height { get; init; }

    /// <summary>
    /// Opaque per-pane state string persisted alongside the layout JSON.
    /// Use <see cref="Document{TState}"/> for typed state on a document;
    /// this string is the untyped option and the only one for a
    /// <see cref="ToolWindow"/> (spec 045 §5.3.2).
    /// </summary>
    public string? PersistenceState { get; init; }

    /// <summary>
    /// Base initializer for the <see cref="Document"/> and
    /// <see cref="ToolWindow"/> roles (spec 045 §5.3.1).
    /// </summary>
    private protected DockableContent() { Title = string.Empty; }

    /// <summary>
    /// The pane's routing category (spec 046 §6.3). Only <see cref="Document"/>
    /// and <see cref="ToolWindow"/> implement it, and an abstract internal
    /// member can't be overridden from another assembly, so every pane has
    /// one of the two roles.
    /// </summary>
    internal abstract Native.DockContentCategory Category { get; }
}
