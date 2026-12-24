---
title: "WPF Interop"
description: "Host Reactor components inside a WPF app with a XAML island, until a first-class WPF host control ships."
sidebar:
  label: "WPF interop"
---

**Status: coming soon.** A first-class Microsoft.UI.Reactor (Reactor) WPF host control
(`Reactor.Interop.Wpf`) is on the roadmap but not yet shipped. The only
host wrapper in the box today is `Reactor.Interop.WinForms`.

## Workaround for today [#workaround-for-today]

Host a Reactor component tree from WPF by embedding
[`DesktopWindowXamlSource`](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.hosting.desktopwindowxamlsource)
directly — the same WinAppSDK primitive that
[WinForms Interop](/microsoft-ui-reactor/0.1.0-preview.19/guides/winforms-interop) wraps in `XamlIslandControl`.
WPF adopts a foreign HWND through `HwndHost`, so the island lives inside
an `HwndHost` subclass:

```csharp
// WPF hosts foreign HWNDs through HwndHost. DesktopWindowXamlSource owns the
// island HWND; ReactorHostControl is the WinUI element mounted inside it.
//
// There is no XAML here to declare it in, so construct it in code and hand it
// a ComponentFactory or call Mount(...). (ComponentType is the markup form, for
// a ReactorHostControl declared in a WinUI XAML page.)
sealed class ReactorWpfIsland : HwndHost
{
    private DesktopWindowXamlSource? _source;
    private ReactorHostControl? _host;

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _source = new DesktopWindowXamlSource();
        _source.Initialize(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwndParent.Handle));
        _source.ShouldConstrainPopupsToWorkArea = true;

        _host = new ReactorHostControl { ComponentFactory = () => new WpfHostedDashboard() };
        _source.Content = _host;

        var bridgeHwnd = Microsoft.UI.Win32Interop.GetWindowFromWindowId(_source.SiteBridge.WindowId);
        return new HandleRef(this, bridgeHwnd);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        // ActualWidth/Height are WPF DIPs; MoveAndResize sizes the child HWND
        // in physical pixels. Scale by the current DPI or the island is too
        // small at anything above 100%, and wrong after a monitor DPI change.
        var scale = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        _source?.SiteBridge.MoveAndResize(new RectInt32(
            0, 0,
            (int)(ActualWidth * scale.DpiScaleX),
            (int)(ActualHeight * scale.DpiScaleY)));
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        // The source's Dispose does not dispose its content — release the
        // Reactor host explicitly or the reconciler and its effects leak.
        _host?.Dispose();
        _host = null;
        _source?.Dispose();
        _source = null;
    }
}
```

Inside the island, the WinUI element you mount is a `ReactorHostControl`.

> **Set the root from code here.** The island's content is built in C#, so give the
> `ReactorHostControl` a `ComponentFactory` (parameterless components) or call
> `Mount(component)` / `Mount(renderFunc)`. Its `ComponentType` property is the
> markup form, for a host declared in a WinUI XAML page; the WinForms
> `XamlIslandControl` wrapper has its own, separate `ComponentType`.

```csharp
// Mount(...) is the alternative when the component needs constructor
// arguments — ComponentFactory covers the parameterless case.
static class DirectMount
{
    public static ReactorHostControl Create(string title)
    {
        var host = new ReactorHostControl();
        host.Mount(new TitledDashboard(title));
        return host;
    }
}

class TitledDashboard(string title) : Component
{
    public override Element Render() => Heading(title);
}
```

The Reactor side of the boundary is identical to any other host:
components, hooks, modifiers, and [`UseObservable<T>`](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks) for
bridging an `INotifyPropertyChanged` view-model all work unchanged.

```csharp
class WpfHostedDashboard : Component
{
    public override Element Render()
    {
        var (count, setCount) = UseState(0);

        return VStack(12,
            Heading("Reactor inside WPF"),
            TextBlock($"Count: {count}"),
            Button("+1", () => setCount(count + 1))
        ).Padding(24);
    }
}
```

Two lifetime rules the WinForms wrapper handles for you and an
`HwndHost` does not:

- `DesktopWindowXamlSource.Dispose()` does **not** dispose its content.
  Dispose the `ReactorHostControl` yourself in `DestroyWindowCore`, or the
  reconciler and every live effect leak for the process lifetime.
- Re-create the source if WPF recreates the host window; reusing a
  disposed source throws.

The WPF `Dispatcher` and WinUI `DispatcherQueue` are distinct objects
on the same UI thread, so plain property writes from WPF event handlers
into Reactor setters work without marshalling — see
[Threading and Dispatch](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/threading-and-dispatch) for the invariants
the WinUI side enforces.

Keyboard input, theming, and popup constraint are the parts
`XamlIslandControl` invests in that this recipe does not: WinUI needs a
`DispatcherQueue` and an `Application` instance on the UI thread before
the first island is created, and `ContentPreTranslateMessage` must be
pumped for keys to reach XAML. Read
[`XamlIslandBootstrap`](/microsoft-ui-reactor/0.1.0-preview.19/guides/winforms-interop) as the reference for that
setup — a WPF host has to reproduce it.

## Next Steps [#next-steps]

- **[WinForms Interop](/microsoft-ui-reactor/0.1.0-preview.19/guides/winforms-interop)** — The shipping parallel
  host. Read this first; the WPF surface will mirror it.
- **[Hooks](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks)** — `UseObservable`, `UseObservableTree`, and
  `UseObservableProperty` for bridging `INotifyPropertyChanged`
  view-models from WPF.
- **[Threading and Dispatch](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/threading-and-dispatch)** — How Reactor's
  hook setters auto-marshal across dispatchers.
- **[Coming from XAML](/microsoft-ui-reactor/0.1.0-preview.19/get-started/xaml-developers)** — Migration guide for
  WPF/XAML pages moving to Reactor's declarative shell.
