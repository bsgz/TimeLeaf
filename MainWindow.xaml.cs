using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using Forms = System.Windows.Forms;
using Microsoft.Win32;

namespace TimeLeaf;
public partial class MainWindow : Window
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string HomeDir = AppPaths.HomeDir;
    static readonly Brush Green = ColorOf("#116657"), Mint = ColorOf("#DCF1E9"), Ink = ColorOf("#18352F"), Muted = ColorOf("#566F69"), Teal = ColorOf("#1C9879"), Gold = ColorOf("#F1B758"), Track = ColorOf("#E6EEEC");
    static Brush ColorOf(string hex) { var brush = (SolidColorBrush)new BrushConverter().ConvertFrom(hex)!; brush.Freeze(); return brush; }
    static readonly System.Globalization.CultureInfo CN = new("zh-CN");
    Journal journal => logs[folder];
    readonly AppCatalog catalog;
    public MainWindow() : this(HomeDir) { }
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Forms.NotifyIcon tray = new();
    readonly Capture capture;
    bool closing, detail, follow = true, reading, dirty, error;
    DateTime start = DateTime.Today, end = DateTime.Today.AddDays(1), today = DateTime.Today;
    int period, seconds;
    Totals data = new();
    DateTime[] edges = []; Totals[] bars = [];
    [STAThread]
    public static void Main(string[] args)
    {
        System.Globalization.CultureInfo.CurrentCulture = CN;
#if MENUTEST
        if (args.Contains("--test")) { Smoke.Run(); return; }
#endif
        using var singleton = new Mutex(true, AppPaths.Portable ? @"Local\TimeLeafPortable_v1" : @"Local\TimeLeafDesktop_v1", out bool first);
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, AppPaths.Portable ? @"Local\TimeLeafPortableShow_v1" : @"Local\TimeLeafShow_v1");
        if (!first)
        {
            signal.Set();
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            foreach (var other in System.Diagnostics.Process.GetProcessesByName(me.ProcessName)) using (other)
                {
                    if (other.Id == me.Id) continue;
                    try
                    {
                        if (other.SessionId == me.SessionId && !string.Equals(other.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                        {
                            MessageBox.Show("检测到另一个目录的时叶正在运行。请右键托盘图标，选择「退出并停止记录」，再从开始菜单启动安装版。", "时叶 · 版本冲突"); break;
                        }
                    }
                    catch (Exception) { }
                }
            return;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new MainWindow(); app.MainWindow = window;
        var wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => window.Dispatcher.BeginInvoke(window.Open), null, -1, false);
        app.SessionEnding += (_, _) => window.Stop(); app.Exit += (_, _) => window.Stop();
        if (!args.Contains("--tray")) window.Open(); app.Run(); wait.Unregister(null);
    }
    MainWindow(string folder)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        storage = new Storage(folder, folder == HomeDir ? AppPaths.AlternateDir : null);
        foreach (var root in storage.Roots) logs[root] = new Journal(root);
        catalog = new AppCatalog(storage.Current);
        InitializeComponent(); Resources["Motion"] = SystemParameters.ClientAreaAnimation ? "motion" : "still";
        InitMemoryOptimization();
        Loaded += (_, _) => LoadLook(); Scenery.SizeChanged += (_, _) => Redraw(Scenery); Language = System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN");
        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        if (tray.Icon != null) Logo.Source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(tray.Icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        tray.Text = "时叶 · 正在记录应用时长";
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) { Dismiss(); Open(); }
            else if (e.Button == Forms.MouseButtons.Right) ShowMenu(TrayPage);
        }; tray.Visible = true;
        Closing += (_, e) => { if (!closing) { e.Cancel = true; Hide(); timer.Stop(); capture?.Flush(); ScheduleBackgroundTrim(); } };
        capture = new Capture(Record);
        Status.Cursor = System.Windows.Input.Cursors.Hand; Status.MouseLeftButtonUp += (_, _) => ShowMenu(StoragePage, Status);
        capture.AppFound += catalog.Found; catalog.Changed += () => { if (IsVisible && !closing) ListRows(); };
        capture.Start();
        LoadPreferences();
        if(folder==HomeDir)LoadConnections();
        foreach (Button button in Periods.Children) button.Click += (_, _) => Choose(Periods.Children.IndexOf(button));
        Search.TextChanged += (_, _) => ListRows(); Order.SelectionChanged += (_, _) => ListRows();
        timer.Tick += (_, _) =>
        {
            Boot.Text = Duration(Capture.Awake.Ticks);
            if (today != DateTime.Today) { today = DateTime.Today; if (follow) SetPeriod(period, today); }
            if (++seconds % 10 == 0 && end >= DateTime.Now) Refresh(false);
        };
        LayoutPage();
    }
    void Stop() { if (closing) return; closing = true; trimTimer.Stop(); Dismiss(); timer.Stop(); featureTimer.Stop(); capture.Flush(); capture.Dispose(); host?.Dispose(); tray.Visible = false; tray.Dispose(); }
    void Open()
    {
        if (closing) return;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate(); timer.Start(); Boot.Text = Duration(Capture.Awake.Ticks);
        if (uiReleased) RestoreUi();
        else if (follow) SetPeriod(period, DateTime.Today);
        else Refresh();
    }
    static string Duration(long ticks) { var t = TimeSpan.FromTicks(ticks); return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}"; }
    void Choose(int p)
    {
        if (p != 4) { SetPeriod(p, DateTime.Today); return; }
        D1.SelectedDate = start.Date; D2.SelectedDate = end.Date; T1.Text = start.ToString("HH:mm"); T2.Text = end.ToString("HH:mm"); Editor.Visibility = Visibility.Visible; Enter(Editor, 12);
    }
    void Cancel(object sender, RoutedEventArgs e) => Editor.Visibility = Visibility.Collapsed;
    void Apply(object sender, RoutedEventArgs e)
    {
        if (D1.SelectedDate is DateTime a && D2.SelectedDate is DateTime b && TimeSpan.TryParseExact(T1.Text.Trim(), @"hh\:mm", null, out var t1) && TimeSpan.TryParseExact(T2.Text.Trim(), @"hh\:mm", null, out var t2) && b + t2 > a + t1)
        {
            start = a + t1; end = b + t2; period = 4; follow = false; Cancel(sender, e); Refresh();
        }
        else MessageBox.Show(this, "请按 09:05 的格式填写时间，结束时间要晚于开始时间。", "检查时间范围");
    }
    void Back(object sender, RoutedEventArgs e) => Move(-1);
    void Forward(object sender, RoutedEventArgs e) => Move(1);
    void Today(object sender, RoutedEventArgs e) => Choose(0);
    void Move(int d)
    {
        try
        {
            if (period == 4) { var span = (end - start) * d; var next = end + span; start += span; end = next; Editor.Visibility = Visibility.Collapsed; Refresh(); }
            else SetPeriod(period, period switch { 0 => start.AddDays(d), 1 => start.AddDays(d * 7), 2 => start.AddMonths(d), _ => start.AddYears(d) });
        }
        catch (ArgumentOutOfRangeException) { MessageBox.Show("已超出可选日期范围。"); }
    }
    void SetPeriod(int p, DateTime day)
    {
        Editor.Visibility = Visibility.Collapsed; period = p;
        start = p switch { 0 => day, 1 => day.AddDays(-((int)day.DayOfWeek + 6) % 7), 2 => new(day.Year, day.Month, 1), _ => new(day.Year, 1, 1) };
        end = p switch { 0 => start.AddDays(1), 1 => start.AddDays(7), 2 => start.AddMonths(1), _ => start.AddYears(1) };
        follow = start <= DateTime.Today && DateTime.Today < end; Refresh();
    }
    static void Selected(Button b, bool on) { b.Background = on ? Mint : Brushes.Transparent; b.Foreground = on ? Green : Muted; b.FontWeight = on ? FontWeights.DemiBold : FontWeights.Normal; }
    void Page(object sender, RoutedEventArgs e) { bool next = sender != Overview; if (next == detail) return; detail = next; LayoutPage(); ListRows(); if (!detail && bars.Length > 0 && !reading) DrawChart(); Scroller.ScrollToTop(); Enter(Body, detail ? 28 : -28); Refresh(false); }
    void LayoutPage()
    {
        Selected(Overview, !detail); Selected(Detail, detail); Summary.Visibility = Trend.Visibility = More.Visibility = detail ? Visibility.Collapsed : Visibility.Visible;
        Filters.Visibility = detail ? Visibility.Visible : Visibility.Collapsed;
        Foot.Text = detail ? "后台 = 窗口已打开但未获焦点，含最小化。右键应用可修改显示名称。" : "时长格式  时 : 分 : 秒     ·     历史从首次运行起记录     ·     关闭窗口后在托盘继续统计";
        Columns.Children.Clear(); Columns.ColumnDefinitions.Clear(); SetColumns(Columns);
        var labels = detail ? new[] { "应用", "打开时长", "焦点时长", "后台时长", "焦点 / 后台占比" } : new[] { "应用", "焦点时长", "占全部焦点时间" };
        for (int i = 0; i < labels.Length; i++) Cell(Columns, i, labels[i], Muted, 12);
    }
    async void Refresh(bool animate = true)
    {
        if (reading) { dirty = true; return; }
        reading = true; dirty = false;
        try
        {
            capture.Flush();
            foreach (Button b in Periods.Children) Selected(b, Periods.Children.IndexOf(b) == period);
            Range.Text = period switch { 0 => start.ToString("yyyy 年 M 月 d 日  ddd"), 1 => $"{start:yyyy.MM.dd} – {end.AddDays(-1):MM.dd}", 2 => start.ToString("yyyy 年 M 月"), 3 => start.ToString("yyyy 年"), _ => $"{start:yy.MM.dd HH:mm} – {end:yy.MM.dd HH:mm}" };
            Range.FontSize = period == 4 ? 14 : 17;
            var a = start; var z = end; int n = period switch { 0 => 24, 1 => 7, 2 => (z - a).Days, 3 => 12, _ => Math.Clamp((int)(z - a).TotalMinutes, 1, 12) };
            edges = Enumerable.Range(0, n + 1).Select(i => period == 3 ? a.AddMonths(i) : a.AddTicks((z - a).Ticks / n * i)).ToArray(); edges[n] = z;
            bars = Enumerable.Range(0, n).Select(_ => new Totals()).ToArray();
            string? issue = null;
            data = await Task.Run(() =>
            {
                var sum = new Totals();
                foreach (var source in logs.Values)
                {
                    try { sum.Merge(source.Query(a, z, edges, bars)); }
                    catch (Exception e) when (Storage.Disk(e)) { issue = e.Message; }
                }
                return sum;
            }); historyError = issue; RenderStatus();
            if (dirty || closing || uiReleased) return;
            Total.Text = Duration(data.Active); FocusTime.Text = Duration(data.Active - data.Desk); Idle.Text = Duration(data.Desk);
            if (!detail) DrawChart(); ListRows(); if (animate) { Scroller.ScrollToTop(); Enter(Body, 16); }
        }
        catch (Exception ex) { historyError = ex.Message; RenderStatus(); }
        finally { reading = false; if (dirty && !closing) Refresh(); }
    }
    void DrawChart()
    {
        Chart.Children.Clear(); double max = Math.Max(1, bars.Max(b => b.Active));
        for (int i = 0; i < bars.Length; i++)
        {
            var b = bars[i]; var d = edges[i]; var label = period switch { 0 => d.ToString("HH"), 1 => d.ToString("ddd"), 2 => d.Day.ToString(), 3 => d.ToString("M月"), _ => (end - start).TotalHours <= 24 ? d.ToString("HH:mm") : d.ToString("MM/dd") };
            var box = new StackPanel { Background = Brushes.Transparent, ToolTip = $"{d:yyyy-MM-dd HH:mm} 至 {edges[i + 1]:MM-dd HH:mm}\n焦点  {Duration(b.Active - b.Desk)}\n桌面  {Duration(b.Desk)}" };
            var plot = new Grid { Height = 108, MaxWidth = 44, Margin = new Thickness(4, 0, 4, 4) };
            plot.Children.Add(new Border { Background = Track, Height = 2, VerticalAlignment = VerticalAlignment.Bottom });
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            stack.Children.Add(new Border { Background = Gold, Height = 106 * b.Desk / max, CornerRadius = new CornerRadius(4, 4, 0, 0) });
            stack.Children.Add(new Border { Background = Teal, Height = 106 * (b.Active - b.Desk) / max, CornerRadius = b.Desk > 0 ? new CornerRadius(0) : new CornerRadius(4, 4, 0, 0) });
            plot.Children.Add(stack); box.Children.Add(plot); box.Children.Add(new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Muted, FontSize = 12 }); Chart.Children.Add(box);
        }
    }
    void SetColumns(Grid row) { foreach (int w in detail ? new[] { 30, 15, 15, 15, 25 } : new[] { 36, 20, 44 }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) }); }
    static void Cell(Grid row, int col, string text, Brush color, int size = 14) { var t = new TextBlock { Text = text, Foreground = color, FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) }; Grid.SetColumn(t, col); row.Children.Add(t); }
    void ListRows()
    {
        Rows.Children.Clear(); var focused = data.Active - data.Desk;
        if (detail) Foot.Text = "后台含最小化和被遮挡的窗口，不含纯托盘应用。右键可改名。" + (data.Legacy > 0 ? "  ·  明细仅含升级后的记录。" : "");
        var entries = (detail ? data.Run : data.Focus).Where(p => !detail || p.Key.Contains(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase) || catalog.Label(p.Key).Contains(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).Select(p => (name: p.Key, r: p.Value, f: (detail ? data.WindowFocus : data.Focus).GetValueOrDefault(p.Key))).OrderByDescending(x => !detail ? x.f : Order.SelectedIndex switch { 1 => x.f, 2 => x.r - x.f, 3 => (double)x.f / x.r, _ => x.r }).ThenBy(x => x.name).ToArray();
        Heading.Text = (detail ? "运行应用" : "焦点排行") + $"   {entries.Length}";
        Empty.Text = entries.Length > 0 ? "" : detail && Search.Text.Length > 0 ? "没有匹配的应用，请更换关键词。" : "这个时段还没有记录，切换时间范围或使用应用后再看。";
        foreach (var x in entries)
        {
            var row = new Grid { Height = 46, ToolTip = $"{catalog.Label(x.name)} · {x.name}.exe\n右键修改显示名称", Background = Brushes.Transparent }; SetColumns(row); AppCell(row, x.name); Cell(row, 1, Duration(x.r), Ink);
            if (detail) { Cell(row, 2, Duration(x.f), Green); Cell(row, 3, Duration(x.r - x.f), Ink); }
            double ratio = Math.Clamp((double)x.f / Math.Max(1, detail ? x.r : focused), 0, 1);
            var bar = new DockPanel { VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(bar, detail ? 4 : 2);
            var text = new TextBlock { Width = detail ? 124 : 68, TextAlignment = TextAlignment.Right, Text = detail ? $"{ratio:0.#%} / {1 - ratio:0.#%}" : $"{ratio:0.#%}", FontSize = 13, Foreground = Muted }; DockPanel.SetDock(text, Dock.Right); bar.Children.Add(text);
            var meter = new Grid { Height = 7, VerticalAlignment = VerticalAlignment.Center }; meter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) }); meter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - ratio, GridUnitType.Star) });
            var bg = new Border { Background = detail ? Gold : Track, CornerRadius = new CornerRadius(4) }; Grid.SetColumnSpan(bg, 2); meter.Children.Add(bg); meter.Children.Add(new Border { Background = Teal, CornerRadius = new CornerRadius(4) }); bar.Children.Add(meter); row.Children.Add(bar); Rows.Children.Add(row);
            if(SiteState.IsBrowser(x.name))BrowserRow(row,x.name,x.f);
        }
    }
}