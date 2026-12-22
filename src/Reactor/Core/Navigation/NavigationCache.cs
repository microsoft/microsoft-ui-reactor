using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;

namespace Microsoft.UI.Reactor.Navigation;

/// <summary>
/// A cached page entry: the mounted control, element snapshot, and access time.
/// </summary>
internal struct CachedPage
{
    public UIElement MountedControl;
    public Element? LastElement;
    public DateTime LastAccessed;
    public NavigationCacheMode CacheMode;
    /// <summary>The reconciler's <c>ContextStamp</c> when the page was last reconciled.</summary>
    public (long Provider, long Theme) ContextStamp;
    /// <summary>Hosts in the page whose rows were pending a refresh when it was cached.</summary>
    public List<ContextCapture>? SuspendedRowRefreshes;
}

/// <summary>
/// LRU page cache for NavigationHost. Stores mounted controls keyed by route
/// (using structural equality) so navigating back restores the exact visual state.
/// </summary>
internal sealed class NavigationCache
{
    private readonly Dictionary<object, CachedPage> _cache = new();
    private readonly Action<UIElement>? _onEvict;
    private readonly Lock _lock = new();

    public int MaxSize { get; set; }

    /// <summary>Every cached page's mounted control (a snapshot; for diagnostics walks).</summary>
    internal List<UIElement> SnapshotControls()
    {
        lock (_lock)
        {
            var controls = new List<UIElement>(_cache.Count);
            foreach (var page in global::System.Linq.Enumerable.Where(_cache.Values, static p => p.MountedControl is not null))
                controls.Add(page.MountedControl!);
            return controls;
        }
    }

    /// <param name="maxSize">Maximum number of entries before LRU eviction.</param>
    /// <param name="onEvict">Called when an entry is evicted so the reconciler can unmount it.</param>
    public NavigationCache(int maxSize, Action<UIElement>? onEvict = null)
    {
        MaxSize = maxSize;
        _onEvict = onEvict;
    }

    /// <summary>
    /// Tries to retrieve a cached page for the given route.
    /// Updates <see cref="CachedPage.LastAccessed"/> on hit.
    /// </summary>
    public bool TryGet(object route, out CachedPage page)
    {
        lock (_lock)
        {
            if (_cache.TryGetValue(route, out page))
            {
                page.LastAccessed = DateTime.UtcNow;
                _cache[route] = page;
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Adds a page to the cache. Evicts the LRU entry if the cache is full.
    /// </summary>
    public void Add(object route, CachedPage page)
    {
        lock (_lock)
        {
            page.LastAccessed = DateTime.UtcNow;
            _cache[route] = page;

            while (_cache.Count > MaxSize)
            {
                if (!EvictLocked())
                    break;
            }
        }
    }

    /// <summary>
    /// Removes the least recently accessed entry that is not <see cref="NavigationCacheMode.Required"/>.
    /// Returns false if all entries are Required and nothing was evicted.
    /// </summary>
    public bool Evict()
    {
        lock (_lock) { return EvictLocked(); }
    }

    private bool EvictLocked()
    {
        object? lruKey = null;
        var lruTime = DateTime.MaxValue;

        foreach (var (key, entry) in _cache)
        {
            if (entry.CacheMode == NavigationCacheMode.Required)
                continue;
            if (entry.LastAccessed < lruTime)
            {
                lruTime = entry.LastAccessed;
                lruKey = key;
            }
        }

        if (lruKey is not null)
        {
            var evicted = _cache[lruKey];
            _cache.Remove(lruKey);
            _onEvict?.Invoke(evicted.MountedControl);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Removes a specific route from the cache without invoking the eviction callback.
    /// Used when a cached page is restored to the grid.
    /// </summary>
    public bool Remove(object route)
    {
        lock (_lock) { return _cache.Remove(route); }
    }

    /// <summary>
    /// Evicts all entries, invoking the eviction callback for each.
    /// </summary>
    public void Clear()
    {
        lock (_lock)
        {
            foreach (var entry in _cache.Values)
                _onEvict?.Invoke(entry.MountedControl);
            _cache.Clear();
        }
    }

    public int Count { get { lock (_lock) { return _cache.Count; } } }
}
