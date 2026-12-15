using Microsoft.UI.Reactor.Core;

namespace Microsoft.UI.Reactor.Markdown;

/// <summary>
/// A GitHub-style alert (<c>&gt; [!NOTE]</c>, <c>[!TIP]</c>, <c>[!IMPORTANT]</c>,
/// <c>[!WARNING]</c>, <c>[!CAUTION]</c>) passed to <see cref="MarkdownOptions.Admonition"/>.
/// </summary>
public sealed record MarkdownAdmonition
{
    /// <summary>Which alert marker opened the block.</summary>
    public required MarkdownAdmonitionType Type { get; init; }

    /// <summary>
    /// The title shown in the header, resolved through
    /// <see cref="Microsoft.UI.Reactor.Localization.ReactorStrings"/> from the
    /// <c>Markdown.Alert.*</c> keys, so it follows the app's translations
    /// (English default, for example <c>"Warning"</c>).
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// The rendered body blocks (paragraphs, lists, code, nested quotes) without the
    /// header or border. Wrap it in custom chrome to restyle the alert.
    /// </summary>
    public required Element Content { get; init; }

    /// <summary>The element Reactor renders when no override is supplied.</summary>
    public required Element DefaultElement { get; init; }
}
