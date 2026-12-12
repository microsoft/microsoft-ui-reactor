using Microsoft.UI.Reactor.Core;

namespace Microsoft.UI.Reactor.Localization;

/// <summary>
/// Context-based locale context. The LocaleProvider component provides an IntlAccessor
/// to its subtree via this context. Components consume it via UseIntl() or UseContext(IntlContexts.Locale).
/// </summary>
public static class IntlContexts
{
    /// <summary>
    /// The Context for locale/intl. Default is null — UseIntl() falls back to OS locale.
    /// </summary>
    public static readonly Context<IntlAccessor?> Locale = new(defaultValue: null);
}
