using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace GameApp.Core;

/// <summary>Keeps the app to one open window. Opening it again brings that window forward.</summary>
public static partial class OneWindow
{
    private const int AnyProcess = -1, Restore = 9;

    private static EventWaitHandle? _opened;

    /// <summary>False when the app is already open; its window is then asked to come forward.</summary>
    public static bool TryClaim()
    {
        // Copies in other folders have their own data, so they count as other apps.
        var folder = Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToLowerInvariant());
        var name = @"Local\Onepad-" + Convert.ToHexString(SHA256.HashData(folder))[..16];
        _opened = new EventWaitHandle(false, EventResetMode.AutoReset, name, out var isFirst);
        if (isFirst) return true;

        AllowSetForegroundWindow(AnyProcess);
        _opened.Set();
        return false;
    }

    /// <summary>Calls back, on another thread, each time the app is opened again.</summary>
    public static void WhenOpenedAgain(Action show)
    {
        if (_opened is not null)
            ThreadPool.RegisterWaitForSingleObject(_opened, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public static void BringForward(nint window)
    {
        if (IsIconic(window) != 0) ShowWindow(window, Restore);
        SetForegroundWindow(window);
    }

    /// <summary>This very window is in front, not one of the app's small windows.</summary>
    public static bool IsForeground(nint window) => GetForegroundWindow() == window;

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int AllowSetForegroundWindow(int process);
    [DllImport("user32.dll")] private static extern int IsIconic(nint window);
    [DllImport("user32.dll")] private static extern int ShowWindow(nint window, int how);
    [DllImport("user32.dll")] private static extern int SetForegroundWindow(nint window);
}
