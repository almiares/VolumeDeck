using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using VolumeDeck.Audio.Windows;
using VolumeDeck.Core;

namespace VolumeDeck.App;

internal sealed class OpenWindowsCatalog : IDisposable
{
    private const uint WindowCreated = 0x8000, WindowDestroyed = 0x8001, WindowHidden = 0x8003, WindowNameChanged = 0x800C;
    private const uint SkipOwnProcess = 0x0002;
    private readonly DispatcherTimer debounce = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer reconciliation = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
    private readonly Func<bool> isMixerVisible;
    private readonly WindowEvent callback;
    private readonly IntPtr visibilityHook;
    private readonly IntPtr nameHook;
    private HashSet<IntPtr> knownWindows = [];
    private bool disposed;
    private bool reading;
    private bool readAgain;

    public OpenWindowsCatalog(Func<bool> isMixerVisible)
    {
        this.isMixerVisible = isMixerVisible;
        callback = OnWindowEvent;
        visibilityHook = SetWinEventHook(WindowCreated, WindowHidden, IntPtr.Zero, callback, 0, 0, SkipOwnProcess);
        nameHook = SetWinEventHook(WindowNameChanged, WindowNameChanged, IntPtr.Zero, callback, 0, 0, SkipOwnProcess);
        debounce.Tick += (_, _) =>
        {
            debounce.Stop();
            _ = UpdateAsync();
        };
        // Process teardown can remove a window before its final notification reaches this desktop.
        reconciliation.Tick += (_, _) => Refresh();
        reconciliation.Start();
    }

    public event Action<IReadOnlyList<OpenApplication>>? Changed;

    public void Refresh()
    {
        if (!disposed && isMixerVisible() && !debounce.IsEnabled)
            debounce.Start();
    }

    private void OnWindowEvent(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time)
    {
        if (disposed || window == IntPtr.Zero || objectId != 0 || childId != 0)
            return;
        if (eventType == WindowNameChanged && knownWindows.Contains(window))
            return; // Tab changes and document titles do not alter the application list.
        if (knownWindows.Contains(window) || (eventType != WindowDestroyed && GetAncestor(window, 2) == window))
            Refresh();
    }

    private async Task UpdateAsync()
    {
        if (reading)
        {
            readAgain = true;
            return;
        }
        reading = true;
        try
        {
            var (windows, applications) = await Task.Run(Enumerate);
            if (!disposed)
            {
                knownWindows = windows;
                Changed?.Invoke(applications);
            }
        }
        catch (Exception error)
        { Trace.TraceWarning("Open window enumeration failed ({0:X8}).", error.HResult); }
        finally
        {
            reading = false;
            if (readAgain)
            {
                readAgain = false;
                Refresh();
            }
        }
    }

    public void Dispose()
    {
        disposed = true;
        debounce.Stop();
        reconciliation.Stop();
        if (visibilityHook != IntPtr.Zero)
            UnhookWinEvent(visibilityHook);
        if (nameHook != IntPtr.Zero)
            UnhookWinEvent(nameHook);
        GC.KeepAlive(callback);
    }

    private static (HashSet<IntPtr>, IReadOnlyList<OpenApplication>) Enumerate()
    {
        var windows = new HashSet<IntPtr>();
        var apps = new Dictionary<string, OpenApplication>();
        var processes = new Dictionary<uint, OpenApplication?>();
        EnumWindows((window, _) =>
        {
            const long toolWindow = 0x80, appWindow = 0x40000;
            if (!IsWindowVisible(window) || GetWindowTextLengthW(window) == 0 || window == GetShellWindow())
                return true;
            var style = GetWindowLongPtrW(window, -20).ToInt64();
            if ((style & toolWindow) != 0 || (GetWindow(window, 4) != IntPtr.Zero && (style & appWindow) == 0))
                return true;
            if (!IsIconic(window) && DwmGetWindowAttribute(window, 14, out var cloaked, sizeof(int)) >= 0 && cloaked != 0)
                return true;

            GetWindowThreadProcessId(window, out var processId);
            if (processId == (uint)Environment.ProcessId)
                return true;
            var app = Resolve(processId);
            if (app is not null && string.Equals(System.IO.Path.GetFileName(app.ExecutablePath), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                app = null;
                EnumChildWindows(window, (child, _) =>
                {
                    GetWindowThreadProcessId(child, out var childProcess);
                    if (childProcess != processId && IsWindowVisible(child))
                        app = Resolve(childProcess);
                    return app is null;
                }, IntPtr.Zero);
            }
            if (app is not null)
            {
                windows.Add(window);
                apps.TryAdd(app.Id, app);
            }
            return true;
        }, IntPtr.Zero);
        return (windows, apps.Values.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(app => app.Id).ToArray());

        OpenApplication? Resolve(uint processId)
        {
            if (!processes.TryGetValue(processId, out var app))
                processes[processId] = app = WindowsApplicationIdentity.Find(processId);
            return app;
        }
    }

    private delegate void WindowEvent(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time);
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool WindowEnumerator(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WindowEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowEnumerator callback, IntPtr parameter);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr parent, WindowEnumerator callback, IntPtr parameter);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowTextLengthW(IntPtr window);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetWindowLongPtrW(IntPtr window, int index);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
