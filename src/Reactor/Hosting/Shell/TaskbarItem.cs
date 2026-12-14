using System.Diagnostics;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Reactor.Hosting.Shell;

namespace Microsoft.UI.Reactor;

/// <summary>
/// The taskbar features of a <see cref="ReactorWindow"/>: progress, overlay badge,
/// thumbnail tooltip and thumbnail toolbar. Reached through
/// <see cref="ReactorWindow.TaskbarItem"/>. (spec 036 §11, spec 054 Phase 6)
/// </summary>
/// <remarks>
/// Everything here is allocated lazily, so a window that never touches the taskbar
/// pays no shell-COM init cost. The jump list is per-process rather than per-window,
/// so it lives on <see cref="JumpList"/> instead.
/// </remarks>
public sealed class TaskbarItem
{
    private readonly nint _hwnd;
    private readonly Func<bool> _isDisposed;
    private readonly Lock _lock = new();
    private TaskbarProgress? _progress;
    private TaskbarOverlay? _overlay;
    private ThumbnailToolbarState? _thumbnailToolbar;
    private string? _description;

    internal TaskbarItem(nint hwnd, Func<bool> isDisposed)
    {
        _hwnd = hwnd;
        _isDisposed = isDisposed;
    }

    /// <summary>
    /// Taskbar progress indicator for the owning window. Lazily allocated on first
    /// read. (spec 036 §11.1)
    /// </summary>
    public TaskbarProgress Progress
    {
        get
        {
            var existing = Volatile.Read(ref _progress);
            if (existing is not null) return existing;
            lock (_lock)
            {
                if (_progress is not null) return _progress;
                var created = new TaskbarProgress(_hwnd, _isDisposed);
                Volatile.Write(ref _progress, created);
                return created;
            }
        }
    }

    /// <summary>
    /// Taskbar overlay icon ("badge") for the owning window. Lazily allocated on
    /// first read. (spec 036 §11.2)
    /// </summary>
    public TaskbarOverlay Overlay
    {
        get
        {
            var existing = Volatile.Read(ref _overlay);
            if (existing is not null) return existing;
            lock (_lock)
            {
                if (_overlay is not null) return _overlay;
                var created = new TaskbarOverlay(_hwnd, _isDisposed);
                Volatile.Write(ref _overlay, created);
                return created;
            }
        }
    }

    /// <summary>
    /// Shell thumbnail tooltip / description for the taskbar button. The property
    /// keeps the last value assigned; native application is best-effort.
    /// </summary>
    [UIThreadOnly]
    public string? Description
    {
        get => _description;
        set
        {
            ThreadAffinity.ThrowIfNotOnUIThread(nameof(Description));
            _description = value;
            var taskbar = TaskbarComSingleton.TryGet();
            if (taskbar is null) return;
            try { _ = taskbar.SetThumbnailTooltip(_hwnd, value); }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Reactor] TaskbarItem.SetThumbnailTooltip failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Replace the thumbnail-toolbar buttons for the owning window. Up to seven
    /// buttons; duplicate ids throw. The first call adds the button set, later calls
    /// diff and update only the changed slots. Clicks are routed through the owning
    /// window's message pump and invoke <see cref="ThumbnailToolbarButton.OnClick"/>
    /// on the UI thread. (spec 036 §11.5)
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when more than seven buttons are supplied or when ids are
    /// duplicated.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The owning window has been disposed.</exception>
    [UIThreadOnly]
    public void SetThumbnailToolbar(IReadOnlyList<ThumbnailToolbarButton> buttons)
    {
        ThreadAffinity.ThrowIfNotOnUIThread(nameof(SetThumbnailToolbar));
        if (_isDisposed()) throw new ObjectDisposedException(nameof(ReactorWindow));
        ArgumentNullException.ThrowIfNull(buttons);

        ThumbnailToolbarState state;
        lock (_lock)
        {
            state = _thumbnailToolbar ??= new ThumbnailToolbarState(_hwnd);
        }
        state.Replace(buttons);
    }

    /// <summary>
    /// Hide all thumbnail-toolbar buttons for the owning window. Idempotent; safe to
    /// call before <see cref="SetThumbnailToolbar"/> has been called, and a no-op once
    /// the window has been disposed. (spec 036 §11.5)
    /// </summary>
    [UIThreadOnly]
    public void ClearThumbnailToolbar()
    {
        ThreadAffinity.ThrowIfNotOnUIThread(nameof(ClearThumbnailToolbar));
        if (_isDisposed()) return;
        var state = Volatile.Read(ref _thumbnailToolbar);
        state?.Replace(global::System.Array.Empty<ThumbnailToolbarButton>());
    }

    /// <summary>
    /// Routes a <c>WM_COMMAND</c> from the owning window's message pump to the
    /// matching thumbnail-toolbar button. Returns true when the id matched a slot.
    /// </summary>
    internal bool TryDispatchThumbnailClick(uint slot)
        => Volatile.Read(ref _thumbnailToolbar)?.TryDispatchClick(slot) ?? false;

    /// <summary>
    /// Releases the thumbnail-toolbar HICONs and clears the click map so a late
    /// <c>WM_COMMAND</c> can't reach freed handlers. Called from the owning window's
    /// dispose chain.
    /// </summary>
    internal void ReleaseThumbnailToolbar()
        => Volatile.Read(ref _thumbnailToolbar)?.Dispose();

    // Test-only accessors (InternalsVisibleTo Reactor.AppTests.Host): read the lazy
    // fields without allocating them.
    internal TaskbarProgress? ProgressIfCreated => Volatile.Read(ref _progress);
    internal TaskbarOverlay? OverlayIfCreated => Volatile.Read(ref _overlay);
    internal ThumbnailToolbarState? ThumbnailToolbarIfCreated => Volatile.Read(ref _thumbnailToolbar);
}