using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
namespace TimeLeaf;
public partial class MainWindow
{
    [System.Runtime.InteropServices.DllImport("user32", ExactSpelling = true)] static extern int GetWindowLongW(nint h, int index);
    [System.Runtime.InteropServices.DllImport("user32", ExactSpelling = true)] static extern int SetWindowLongW(nint h, int index, int style);
    bool fromTray;
    Window? flyout;
    StackPanel? items;
    Action? previous;
    static readonly FontFamily Symbols = new("Segoe MDL2 Assets");
    static TextBlock Glyph(string code, Brush color) => new() { Text = code, FontFamily = Symbols, FontSize = 16, Foreground = color, VerticalAlignment = VerticalAlignment.Center };
    void Dismiss() { copyMessage=null; var w = flyout; flyout = null; items = null; previous = null; w?.Close(); }
    void Options(object sender, RoutedEventArgs e) => ShowMenu(SettingsPage, (FrameworkElement)sender);
    void ShowMenu(Action page, FrameworkElement? anchor = null)
    {
        Dismiss();
        var pop = new Window { Title = "时叶", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual, SizeToContent = SizeToContent.WidthAndHeight, FontFamily = FontFamily, FontSize = 14, Foreground = Ink };
        fromTray = page == TrayPage;
        flyout = pop; pop.Resources["Motion"] = Resources["Motion"];
        var panel = items = new StackPanel { Width = 278, Margin = new Thickness(8, 10, 8, 8) };
        var baseLayer = new Grid();
        if (frost && blur != null) baseLayer.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = new ImageBrush(blur) { Stretch = Stretch.UniformToFill }, Opacity = .22 });
        baseLayer.Children.Add(panel);
        var shell = new Border { Background = ColorOf("#FAF6FBF9"), BorderBrush = ColorOf("#E6FFFFFF"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Margin = new Thickness(14), Child = baseLayer, Effect = new DropShadowEffect { Color = Color.FromRgb(17, 62, 51), Opacity = .22, BlurRadius = 20, ShadowDepth = 3, Direction = 270 } };
        pop.Content = shell;
        var mouse = Forms.Cursor.Position;
        var at = anchor == null ? new Point(mouse.X, mouse.Y) : anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
        var screen = Forms.Screen.FromPoint(new System.Drawing.Point((int)at.X, (int)at.Y)).WorkingArea;
        var handle = new WindowInteropHelper(pop).EnsureHandle();
        var src = HwndSource.FromHwnd(handle)!;
        SetWindowLongW(handle, -20, GetWindowLongW(handle, -20) | 0x80);
        void Place()
        {
            if (flyout != pop) return;
            var convert = src.CompositionTarget.TransformFromDevice;
            var low = convert.Transform(new Point(screen.Left, screen.Top)); var high = convert.Transform(new Point(screen.Right, screen.Bottom)); var pt = convert.Transform(at);
            shell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); var size = shell.DesiredSize;
            pop.Left = Math.Clamp(pt.X - size.Width + 14, low.X - 6, Math.Max(low.X - 6, high.X - size.Width + 6));
            var y = anchor == null || pt.Y + size.Height > high.Y ? pt.Y - size.Height + 8 : pt.Y - 6;
            pop.Top = Math.Clamp(y, low.Y - 6, Math.Max(low.Y - 6, high.Y - size.Height + 6));
        }
        pop.SizeChanged += (_, _) => Place(); pop.DpiChanged += (_, _) => Place();
        pop.Deactivated += (_, _) => { if (flyout == pop) Dispatcher.BeginInvoke(() => { if (flyout == pop && !pop.IsActive) Dismiss(); }); };
        pop.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is System.Windows.Input.Key.Escape or System.Windows.Input.Key.Left) { e.Handled = true; if (previous != null) previous(); else Dismiss(); }
            if (e.Key is System.Windows.Input.Key.Up or System.Windows.Input.Key.Down) { e.Handled = true; pop.MoveFocus(new TraversalRequest(e.Key == System.Windows.Input.Key.Up ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next)); }
        };
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        page(); Place(); pop.Show(); pop.Activate(); Enter(shell, 8);
    }
    void Header(string title, Action? back = null)
    {
        previous = back; var list = items!; list.Children.Clear();
        var top = new DockPanel { Margin = new Thickness(8, 2, 8, 8) };
        if (back != null) { var btn = new Button { Content = Glyph("\uE72B", Green), Style = (Style)FindResource(typeof(Button)), Padding = new Thickness(8), ToolTip = "返回", Margin = new Thickness(0, 0, 6, 0) }; btn.Click += (_, _) => back(); top.Children.Add(btn); }
        else top.Children.Add(new Image { Source = Logo.Source, Width = 28, Height = 28, Margin = new Thickness(4, 0, 10, 0) });
        top.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.DemiBold, VerticalAlignment = VerticalAlignment.Center }); list.Children.Add(top); Rule(); Enter(list, back == null ? -8 : 12);
    }
    void Rule() => items!.Children.Add(new Border { Height = 1, Background = ColorOf("#29195144"), Margin = new Thickness(12, 4, 12, 4) });
    void Note(string text) => items!.Children.Add(new TextBlock { Text = text, FontSize = 13, LineHeight = 21, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 6, 12, 8), Foreground = Muted });
    void Item(string icon, string label, Action action, bool stay = false, string? hint = null, bool? check = null, bool danger = false)
    {
        var color = danger ? ColorOf("#A83833") : Ink;
        var row = new DockPanel { Width = 250 }; var mark = Glyph(icon, danger ? color : Green); mark.Margin = new Thickness(0, 0, 12, 0); row.Children.Add(mark);
        if (check is bool active) { var track = new Border { Width = 34, Height = 19, CornerRadius = new CornerRadius(10), Background = active ? Green : ColorOf("#98ACA6"), Child = new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(7), Background = Brushes.White, Margin = new Thickness(3), HorizontalAlignment = active ? HorizontalAlignment.Right : HorizontalAlignment.Left } }; DockPanel.SetDock(track, Dock.Right); row.Children.Add(track); }
        if (hint != null) { var arrow = Glyph("\uE76C", Muted); arrow.FontSize = 11; DockPanel.SetDock(arrow, Dock.Right); row.Children.Add(arrow); var subtitle = new TextBlock { Text = hint, Foreground = Muted, FontSize = 12, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(subtitle, Dock.Right); row.Children.Add(subtitle); }
        row.Children.Add(new TextBlock { Text = label, Foreground = color, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var b = new Button { Content = row, Style = (Style)FindResource(typeof(Button)), Height = 41, Padding = new Thickness(12, 6, 12, 6) }; System.Windows.Automation.AutomationProperties.SetName(b, label);
        b.Click += (_, _) => { if (!stay) Dismiss(); try { action(); } catch (Exception ex) { Problem(ex.Message); } }; items!.Children.Add(b);
    }
    void Problem(string errorText) { void ShowError() { Header("操作没有完成"); Note(errorText); Item("\uE73E", "知道了", () => { }); } if (items == null) ShowMenu(ShowError); else ShowError(); }
    void TrayPage()
    {
        Header("时叶"); Note(error ? "记录失败，请检查存储空间。" : "正在记录   ·   本次开机  " + Duration(Capture.Awake.Ticks));
        Item("\uE80F", "打开时叶", Open); Item("\uE713", "设置", SettingsPage, true, ""); Rule(); Item("\uE7E8", "退出并停止记录", () => { Stop(); Application.Current.Shutdown(); }, danger: true);
    }
    void SettingsPage()
    {
        Header("设置", fromTray ? TrayPage : null);
        Item("\uE790", "外观与背景", AppearancePage, true, frost ? "毛玻璃" : "纯色");
        Item("\uE774", "浏览器与接口", ConnectPage, true, "");
        Item("\uE7E7", "使用时长通知", NotifyPage, true, prefs.NotifyEnabled ? FormatInterval(prefs.NotifyIntervalMinutes) : "已关闭");
        Item("\uE8C8", "备份与导出", BackupPage, true, prefs.AutoBackupEnabled ? "自动备份已开启" : "加密备份 / 明文导出");
        if (!AppPaths.Portable)
        {
            var launcher = Path.Combine(AppContext.BaseDirectory, "TimeLeaf.Start.exe"); var command = $"\"{launcher}\"";
            using var key = Registry.CurrentUser.OpenSubKey(Key); var current = key?.GetValue("TimeLeaf") as string;
            bool enabled = string.Equals(current, command, StringComparison.OrdinalIgnoreCase);
            Item("\uE7E8", !enabled && current != null ? "切换到新版登录自启" : "登录后启动到托盘", () =>
            {
                if (!enabled && !File.Exists(launcher)) throw new IOException("请先安装完整版本再开启登录自启。");
                using var k = Registry.CurrentUser.CreateSubKey(Key); if (enabled) k.DeleteValue("TimeLeaf", false); else k.SetValue("TimeLeaf", command); SettingsPage();
            }, true, check: enabled);
            Note("启动时需要确认 Windows 管理员权限请求。");
        }
        else Note("便携版数据保存在程序目录的 Data 文件夹，不写入系统启动项。");
        Rule();
        Item("\uE8B7", "打开本地数据目录", () => { Directory.CreateDirectory(folder); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true }); });
        Item("\uE9F9", "存储状态", StoragePage, true, storage.Backup ? "备用目录" : "");
        Item("\uE946", "统计说明", InfoPage, true, "");
    }
    void InfoPage() { Header("统计说明", SettingsPage); Note("开机时长不含睡眠与休眠。统计从时叶运行时开始，锁屏和桌面归入无焦点。仍有焦点时，离开键盘不会暂停计时。"); Note("只统计打开的应用窗口，多个同名窗口合并。最小化或被遮挡算后台，仅剩托盘图标不计。旧版进程数据只用于概览。"); Note("默认仅在本机保存。启用接口后，授权客户端可查询应用和域名时长。关闭主窗口后继续统计，可从托盘完全退出。"); }
    void SaveLook() { Redraw(Scenery); storage.Replace("appearance.txt", System.Text.Encoding.UTF8.GetBytes((frost ? "on" : "off") + "\n" + tint)); RenderStatus(); }
    void AppearancePage()
    {
        Header("外观与背景", SettingsPage);
        Item("\uE91B", "选择背景图片…", () => { if (!IsVisible) Open(); ChoosePhoto(); });
        Item("\uE777", "恢复山景背景", () => { storage.Replace("wallpaper.jpg", []); RenderStatus(); DefaultPhoto(); Enter(Body, 0); }); Rule();
        Item("\uE81E", "毛玻璃效果", () => { frost = !frost; SaveLook(); AppearancePage(); }, true, check: frost);
        Item("\uE771", "面板透明度", OpacityPage, true, !frost ? "关闭" : tint == 150 ? "通透" : tint == 228 ? "清晰" : "均衡");
    }
    void OpacityPage()
    {
        Header("面板透明度", AppearancePage);
        foreach (var (name, value) in new (string, byte)[] { ("通透", 150), ("均衡", 190), ("清晰", 228) })
            Item(frost && tint == value ? "\uE73E" : "\uECCA", name, () => { tint = value; frost = true; SaveLook(); OpacityPage(); }, true);
        Note("选择后立即生效，同时开启毛玻璃。");
    }
}
