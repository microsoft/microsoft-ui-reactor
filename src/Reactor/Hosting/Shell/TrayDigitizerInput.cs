using System.Runtime.InteropServices;

namespace Microsoft.UI.Reactor.Hosting.Shell;

/// <summary>
/// Tells <see cref="TrayHiddenWindow"/> when the user last touched the screen, anywhere on it.
/// The shell's tray callback does not say which device a click came from, and the cursor only turns
/// into the touch one some time after the first contact, later than the callback over Remote Desktop.
/// (spec 036 §11.4)
/// </summary>
/// <remarks>
/// Only the time of a <c>WM_INPUT</c> message is used. Its data, such as where the contact was, is never
/// read. The mouse is not registered, because every move of it would wake the app. Neither is the pen,
/// which also reports while it hovers: only the cursor's state tells that it was used.
/// </remarks>
internal static unsafe class TrayDigitizerInput
{
    public const uint WM_INPUT = 0x00FF;

    /// <summary>
    /// How long before a tray callback, in milliseconds, a contact still counts as its cause. The shell
    /// reports a tap as the finger is lifted, and takes well under 100 ms over Remote Desktop.
    /// </summary>
    internal const int MaxDelay = 500;

    private const uint WM_QUIT = 0x0012;
    private const ushort DigitizerPage = 0x0D;
    private const ushort TouchScreen = 0x04;
    private const ushort WholePage = 0x00; // with RIDEV_PAGEONLY
    private const uint RIDEV_REMOVE = 0x00000001;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint PM_REMOVE = 0x0001;

    /// <summary>Whether a tray callback at <paramref name="callback"/> came from touch. Both are message times.</summary>
    internal static bool Caused(int? lastContact, int callback) =>
        // Message times wrap around. A contact can also be a moment newer than the callback.
        lastContact is { } last && Math.Abs((long)unchecked(callback - last)) <= MaxDelay;

    /// <summary>
    /// Sends <c>WM_INPUT</c> for touch to <paramref name="hwnd"/>. A process has one target per kind of
    /// device, so one the app has registered itself, or might have, is left alone.
    /// </summary>
    internal static void Register(nint hwnd)
    {
        if (TryGetTargets(out var touch, out var wholePage) && touch is null && wholePage is null)
            Set(RIDEV_INPUTSINK, hwnd);
    }

    internal static void Unregister(nint hwnd)
    {
        if (TryGetTargets(out var touch, out _) && touch == hwnd) Set(RIDEV_REMOVE, 0);
    }

    /// <summary>
    /// Finds the windows this process has registered for touch screens and for all digitizers, null
    /// without one. Returns false when Windows can't tell, such as when another thread is registering a device.
    /// </summary>
    internal static bool TryGetTargets(out nint? touch, out nint? wholePage)
    {
        touch = wholePage = null;
        uint size = (uint)sizeof(RAWINPUTDEVICE), count = 0;
        if (GetRegisteredRawInputDevices(null, ref count, size) == uint.MaxValue) return false;
        if (count == 0) return true;
        var devices = new RAWINPUTDEVICE[count];
        fixed (RAWINPUTDEVICE* first = devices)
            if (GetRegisteredRawInputDevices(first, ref count, size) == uint.MaxValue) return false;
        foreach (var device in devices)
        {
            if (device.UsagePage != DigitizerPage) continue;
            if (device.Usage == TouchScreen) touch = device.Target;
            else if (device.Usage == WholePage) wholePage = device.Target;
        }
        return true;
    }

    /// <summary>
    /// The time of the newest <c>WM_INPUT</c> still waiting for <paramref name="hwnd"/>, or null without
    /// one. Windows hands out a posted message such as the tray callback before input that is older.
    /// </summary>
    internal static int? TakeWaiting(nint hwnd)
    {
        int? time = null;
        while (PeekMessageW(out var message, hwnd, WM_INPUT, WM_INPUT, PM_REMOVE))
        {
            if (message.Id == WM_QUIT) // comes through any filter, and belongs to the app's message loop
            {
                PostQuitMessage((int)message.WParam);
                break;
            }
            time = message.Time;
            _ = DefWindowProcW(hwnd, message.Id, message.WParam, message.LParam); // frees the input
        }
        return time;
    }

    private static void Set(uint flags, nint target)
    {
        var device = new RAWINPUTDEVICE { UsagePage = DigitizerPage, Usage = TouchScreen, Flags = flags, Target = target };
        if (!RegisterRawInputDevices(&device, 1, (uint)sizeof(RAWINPUTDEVICE)))
            global::System.Diagnostics.Debug.WriteLine($"[Reactor] RegisterRawInputDevices failed: 0x{Marshal.GetLastWin32Error():X8}");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE { public ushort UsagePage; public ushort Usage; public uint Flags; public nint Target; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint Hwnd;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public int Time;
        public TrayIconComInterop.POINT Point;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE* devices, uint count, uint size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRegisteredRawInputDevices(RAWINPUTDEVICE* devices, ref uint count, uint size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessageW(out MSG message, nint hwnd, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint hwnd, uint message, nuint wParam, nint lParam);
}
