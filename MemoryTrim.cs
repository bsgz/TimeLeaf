using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace TimeLeaf;

public partial class MainWindow
{
    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(nint process);
    readonly DispatcherTimer trimTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    internal bool uiReleased;

    void InitMemoryOptimization()
    {
        trimTimer.Tick += (_, _) =>
        {
            trimTimer.Stop();
            if (!closing && (WindowState == WindowState.Minimized || !IsVisible)) ReleaseUiMemory();
        };
        StateChanged += (_, _) =>
        {
            if (closing) return;
            if (WindowState == WindowState.Minimized) ScheduleBackgroundTrim();
            else if (uiReleased && WindowState == WindowState.Normal) RestoreUi();
        };
    }

    void ScheduleBackgroundTrim()
    {
        trimTimer.Stop();
        trimTimer.Start();
    }

    internal void ReleaseUiMemory()
    {
        if (uiReleased || closing) return;
        uiReleased = true;
        Dismiss();
        Rows.Children.Clear();
        Chart.Children.Clear();
        Scroller.ScrollToTop();
        data = new Totals();
        edges = [];
        bars = [];
        blur = null;
        Scenery.Background = null;
        // Drop stale WPF layout and bitmap caches before returning pages to Windows.
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        try
        {
            using var process = Process.GetCurrentProcess();
            EmptyWorkingSet(process.Handle);
        }
        catch (Exception) { }
    }

    void RestoreUi()
    {
        if (!uiReleased) return;
        uiReleased = false;
        LoadLook();
        if (follow) SetPeriod(period, DateTime.Today);
        else Refresh();
    }
}
