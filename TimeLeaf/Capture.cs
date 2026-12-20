using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;

namespace TimeLeaf;

public sealed class Capture : IDisposable
{
    private const long Second = TimeSpan.TicksPerSecond;
    private const uint Foreground = 3, DesktopSwitch = 0x20;
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> SystemProcesses = new(Names)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services",
        "lsass", "svchost", "fontdrvhost", "dwm", "sihost", "taskhostw", "RuntimeBroker",
        "dllhost", "conhost", "ctfmon", "SearchHost", "SearchApp", "StartMenuExperienceHost",
        "ShellExperienceHost", "TextInputHost", "LockApp", "LogonUI", "ApplicationFrameHost"
    };

    private readonly Action<long, long, string, string[]> sink;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Normal);
    private readonly WinEvent callback;
    private readonly int session;
    private const uint Destroy = 0x8001, Show = 0x8002, Hide = 0x8003;
    private readonly Dictionary<nint, string> windows = new();
    private readonly Dictionary<int, (string Name, string Path)> images = new();
    private readonly HashSet<string> announced = new(Names);
    private readonly List<(string Name, string Path, nint Handle)> discoveries = new();
    public event Action<string, string, nint>? AppFound;
    private HwndSource? window;
    private nint foregroundHook, desktopHook, lifetimeHook;
    private bool disposed, suspended, locked, disconnected;
    private long start, last, lastAwake, bias, nextSnapshot;
    private string focus = "";
    private string[] background = [], running = [];

    public Capture(Action<long, long, string, string[]> sink)
    {
        this.sink = sink ?? throw new ArgumentNullException(nameof(sink));
        using var self = Process.GetCurrentProcess();
        session = self.SessionId;
        callback = OnEvent;
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.Tick += Tick;
    }

    public static TimeSpan Awake
    {
        get
        {
            if (!QueryUnbiasedInterruptTime(out long ticks)) throw new Win32Exception();
            return TimeSpan.FromTicks(ticks);
        }
    }

    public void Start()
    {
        timer.Dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        if (window != null) return;
        // A message-only HWND would not receive broadcast power notifications.
        window = new HwndSource(new HwndSourceParameters("TimeLeaf.Capture")
        {
            WindowStyle = unchecked((int)0x80000000),
            Width = 0,
            Height = 0
        });
        try
        {
            window.AddHook(OnMessage);
            WTSRegisterSessionNotification(window.Handle, 0);
            foregroundHook = Hook(Foreground);
            desktopHook = Hook(DesktopSwitch);
            lifetimeHook = SetWinEventHook(Destroy, Hide, 0, callback, 0, 0, 0);
            RefreshSession();
            Sample(refresh: true);
            timer.Start();
        }
        catch { Dispose(); throw; }
    }

    private nint Hook(uint id)
    {
        var hook = SetWinEventHook(id, id, 0, callback, 0, 0, 0); // OUTOFCONTEXT: installing thread
        if (hook == 0) throw new Win32Exception();
        return hook;
    }

    internal long Boundary => start==0 ? DateTime.UtcNow.Ticks : start;
    internal event Action? ResetSites;
    public void Flush()
    {
        timer.Dispatcher.VerifyAccess();
        if (timer.IsEnabled && !suspended) Sample(force: true);
    }

    public void Dispose()
    {
        timer.Dispatcher.VerifyAccess();
        if (disposed) return;
        disposed = true;
        timer.Stop();
        timer.Tick -= Tick;
        if (foregroundHook != 0) UnhookWinEvent(foregroundHook);
        if (desktopHook != 0) UnhookWinEvent(desktopHook);
        if (lifetimeHook != 0) UnhookWinEvent(lifetimeHook);
        if (window != null)
        {
            WTSUnRegisterSessionNotification(window.Handle);
            window.RemoveHook(OnMessage);
            window.Dispose();
            window = null;
        }
        if (start != 0 && !suspended) Sample(force: true);
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (!suspended) Sample();
    }

    private void OnEvent(nint hook, uint id, nint hwnd, int obj, int child, uint thread, uint time)
    {
        if (!timer.IsEnabled || suspended) return;
        if (id is Destroy or Show or Hide)
        {
            if (obj != 0 || child != 0 || hwnd == 0) return;
            if (id == Show)
            {
                if (windows.ContainsKey(hwnd) || !Candidate(hwnd)) return;
            }
            else if (!windows.ContainsKey(hwnd)) return;
            Sample(refresh: true);
            return;
        }
        if (id == DesktopSwitch) RefreshSession();
        Sample(refresh: id == DesktopSwitch || !windows.ContainsKey(hwnd),
            eventWindow: id == Foreground ? hwnd : null);
    }

    private nint OnMessage(nint hwnd, int msg, nint code, nint data, ref bool handled)
    {
        if (!timer.IsEnabled) return 0;
        if (msg == 0x218) // WM_POWERBROADCAST
        {
            if (code == 4 && !suspended) // PBT_APMSUSPEND
            {
                suspended = true;
                Sample(force: true);
                start = 0;
            }
            else if (code is 6 or 7 or 18) // critical, user or automatic resume
            {
                suspended = false;
                RefreshSession();
                Sample(refresh: true);
            }
        }
        else if (msg == 0x2B1 && data == session) // WM_WTSSESSION_CHANGE
        {
            switch ((int)code)
            {
                case 1: case 3: disconnected = false; RefreshSession(); break;
                case 2: case 4: disconnected = true; break;
                case 7: locked = true; break;
                case 8: locked = false; break;
                default: return 0;
            }
            if (!suspended) Sample(force: true, refresh: true);
        }
        return 0;
    }

    private void RefreshSession()
    {
        // WTSINFOEXW.Level=1: union aligned to 8, then SessionId, SessionState, SessionFlags.
        if (!WTSQuerySessionInformationW(0, session, 25, out var buf, out int size)) return;
        try
        {
            if (size < 20 || Marshal.ReadInt32(buf) != 1) return;
            disconnected = Marshal.ReadInt32(buf, 12) != 0;
            locked = Marshal.ReadInt32(buf, 16) == 0;
        }
        finally { WTSFreeMemory(buf); }
    }

    private void Sample(bool force = false, bool refresh = false, nint? eventWindow = null)
    {
        // Both kernel clocks use the same tick; only the biased clock advances in sleep.
        // Bracket the read so a normal timer tick cannot look like a suspend.
        long awake, before, after;
        do
        {
            QueryInterruptTime(out before);
            awake = Awake.Ticks;
            QueryInterruptTime(out after);
        } while (before != after);
        long now = DateTime.UtcNow.Ticks;
        bool gap = start != 0 && (after - awake != bias || now < last ||
            Math.Abs((now - last) - (awake - lastAwake)) > Second);
        lastAwake = awake;
        bias = after - awake;
        if (refresh || gap || awake >= nextSnapshot || start == 0)
        {
            if (gap || (!refresh && start != 0)) RefreshSession();
            Snapshot();
            nextSnapshot = awake + (lifetimeHook == 0 ? 1 : 3) * Second;
        }
        var current = locked || disconnected ? "" : FocusName(eventWindow ?? GetForegroundWindow());
        var apps = background;

        // If Windows omitted suspend notification, don't guess which part of the
        // last heartbeat was awake. End at the last known-good observation.
        long from = start, to = gap ? last : now;
        var oldFocus = focus;
        var oldApps = running;
        if (start == 0 || gap || force || now - start >= 30 * Second ||
            !Names.Equals(current, focus) || !apps.SequenceEqual(running, Names))
        {
            start = last = now;
            focus = current;
            running = apps;
            if (from != 0)
                while (from < to)
                {
                    long end = Math.Min(to, from + 30 * Second);
                    sink(from, end, oldFocus, (string[])oldApps.Clone());
                    from = end;
                }
        }
        else last = now;
        if(gap || suspended) ResetSites?.Invoke();
        // Notify after committing the sample, outside native enumeration callbacks.
        if (discoveries.Count > 0 && !disposed)
        {
            var found = discoveries.ToArray();
            discoveries.Clear();
            foreach (var item in found) AppFound?.Invoke(item.Name, item.Path, item.Handle);
        }
    }

    private static bool Candidate(nint hwnd)
    {
        // IsWindowVisible tests WS_VISIBLE, not whether any pixels are unobscured.
        if (!IsWindowVisible(hwnd) || hwnd == GetShellWindow() || hwnd == GetDesktopWindow()) return false;
        const uint Child = 0x40000000, Tool = 0x80, NoActivate = 0x08000000, App = 0x40000;
        uint ex = GetWindowLongW(hwnd, -20);
        if ((ex & (Tool | NoActivate)) != 0 || (GetWindowLongW(hwnd, -16) & Child) != 0) return false;
        if ((ex & App) == 0 && GetWindow(hwnd, 4) != 0) return false; // GW_OWNER
        if (!IsIconic(hwnd) && (!GetWindowRect(hwnd, out var r) || r.Right <= r.Left || r.Bottom <= r.Top)) return false;
        var cls = new StringBuilder(128);
        GetClassNameW(hwnd, cls, cls.Capacity);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "NotifyIconOverflowWindow" or "#32768" or "tooltips_class32" or "TaskListThumbnailWnd") return false;
        return DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    private (string Name, string Path) Image(int pid)
    {
        if (images.TryGetValue(pid, out var cached)) return cached;
        using var handle = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (handle.IsInvalid) return ("", "");
        var buf = new StringBuilder(1024);
        int length = buf.Capacity;
        if (!QueryFullProcessImageNameW(handle, 0, buf, ref length)) return ("", "");
        string path = buf.ToString();
        return images[pid] = (System.IO.Path.GetFileNameWithoutExtension(path), path);
    }

    private void Snapshot()
    {
        var next = new Dictionary<nint, string>();
        var live = new HashSet<int>();
        if (!EnumWindows((hwnd, _) =>
        {
            if (!Candidate(hwnd) || GetWindowThreadProcessId(hwnd, out int pid) == 0) return true;
            live.Add(pid);
            var app = Image(pid);
            if (Names.Equals(app.Name, "ApplicationFrameHost"))
            {
                // Older packaged apps share a shell frame. Use its hosted app process.
                EnumChildWindows(hwnd, (child, unused) =>
                {
                    if (GetWindowThreadProcessId(child, out int host) == 0 || host == pid) return true;
                    live.Add(host);
                    var hosted = Image(host);
                    if (hosted.Name.Length == 0 || SystemProcesses.Contains(hosted.Name)) return true;
                    app = hosted;
                    return false;
                }, 0);
            }
            if (app.Name.Length == 0 || SystemProcesses.Contains(app.Name)) return true;
            if (Names.Equals(app.Name, "explorer"))
            {
                var cls = new StringBuilder(128);
                GetClassNameW(hwnd, cls, cls.Capacity);
                if (cls.ToString() is not ("CabinetWClass" or "ExploreWClass")) return true;
            }
            next[hwnd] = app.Name;
            if (AppFound != null && announced.Add(app.Path)) discoveries.Add((app.Name, app.Path, hwnd));
            return true;
        }, 0)) return;
        foreach (int pid in images.Keys.Where(id => !live.Contains(id)).ToArray()) images.Remove(pid);
        windows.Clear();
        foreach (var pair in next) windows.Add(pair.Key, pair.Value);
        background = windows.Values.Distinct(Names).OrderBy(x => x, Names).ToArray();
    }

    private string FocusName(nint hwnd)
    {
        // An owned modal dialog belongs to the open application, not a separate app.
        for (int i = 0; hwnd != 0 && i < 16; i++, hwnd = GetWindow(hwnd, 4))
            if (windows.TryGetValue(hwnd, out var name)) return name;
        return "";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    private delegate bool EnumProc(nint hwnd, nint data);
    [DllImport("user32")] private static extern bool EnumWindows(EnumProc callback, nint data);
    [DllImport("user32")] private static extern bool EnumChildWindows(nint parent, EnumProc callback, nint data);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern nint GetWindow(nint hwnd, uint cmd);
    [DllImport("user32", ExactSpelling = true)] private static extern uint GetWindowLongW(nint hwnd, int index);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(nint hwnd, int attr, out int value, int size);
    [DllImport("kernel32")] private static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool QueryFullProcessImageNameW(Microsoft.Win32.SafeHandles.SafeProcessHandle process, int flags, StringBuilder path, ref int length);
    private delegate void WinEvent(nint hook, uint id, nint hwnd, int obj, int child, uint thread, uint time);
    [DllImport("api-ms-win-core-realtime-l1-1-1.dll")] private static extern void QueryInterruptTime(out long ticks);
    [DllImport("kernel32", SetLastError = true)] private static extern bool QueryUnbiasedInterruptTime(out long ticks);
    [DllImport("user32", SetLastError = true)] private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEvent callback, uint pid, uint tid, uint flags);
    [DllImport("user32")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern nint GetDesktopWindow();
    [DllImport("user32")] private static extern nint GetShellWindow();
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint hwnd, StringBuilder text, int size);
    [DllImport("wtsapi32")] private static extern bool WTSRegisterSessionNotification(nint hwnd, int flags);
    [DllImport("wtsapi32")] private static extern bool WTSUnRegisterSessionNotification(nint hwnd);
    [DllImport("wtsapi32", ExactSpelling = true)] private static extern bool WTSQuerySessionInformationW(nint server, int session, int infoClass, out nint buffer, out int size);
    [DllImport("wtsapi32")] private static extern void WTSFreeMemory(nint buffer);
}
