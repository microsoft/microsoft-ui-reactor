using Microsoft.UI.Reactor.Core;

namespace Microsoft.UI.Reactor.Hosting.Shell;

/// <summary>
/// Rewrites a tray menu's item records so their callbacks are handed to a deferral instead of
/// running inside the WinUI <c>Click</c> event. (issue #1978)
/// </summary>
/// <remarks>
/// <c>MenuFlyoutItem::Invoke</c> raises <c>Click</c> before it closes the menu. Issue #1978 reports a
/// crash when a tray menu item ends the app from there with a window open. It did not reproduce
/// with Reactor's own menu host, but no callback here depends on running with the menu open, so
/// none runs with <c>Invoke</c> still on the stack.
/// </remarks>
internal static class TrayMenuItems
{
    /// <summary>
    /// Copies <paramref name="items"/>, submenus included, with every callback replaced by one that
    /// passes the original to <paramref name="defer"/>. Everything else on the items is preserved.
    /// </summary>
    internal static MenuFlyoutItemBase[] DeferCallbacks(MenuFlyoutItemBase[] items, Action<Action> defer)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(defer);
        return Array.ConvertAll(items, item => DeferCallbacks(item, defer));
    }

    private static MenuFlyoutItemBase DeferCallbacks(MenuFlyoutItemBase item, Action<Action> defer) => item switch
    {
        MenuFlyoutItemData { OnClick: { } onClick } click =>
            click with { OnClick = () => defer(onClick) },
        ToggleMenuFlyoutItemData { OnIsCheckedChanged: { } onChanged } toggle =>
            toggle with { OnIsCheckedChanged = isChecked => defer(() => onChanged(isChecked)) },
        RadioMenuFlyoutItemData { OnClick: { } onClick } radio =>
            radio with { OnClick = () => defer(onClick) },
        MenuFlyoutSubItemData sub =>
            sub with { Items = DeferCallbacks(sub.Items, defer) },
        _ => item,
    };
}
