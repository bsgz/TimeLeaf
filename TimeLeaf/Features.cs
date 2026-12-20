using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace TimeLeaf;

public sealed class AppPreferences
{
    public bool NotifyEnabled { get; set; }
    public int NotifyIntervalMinutes { get; set; } = 60;
    public bool AutoBackupEnabled { get; set; }
    public int BackupIntervalMinutes { get; set; } = 360;
    public int BackupKeep { get; set; } = 7;
    public DateTime? LastAutoBackupUtc { get; set; }
    public void Normalize()
    {
        NotifyIntervalMinutes = Math.Clamp(NotifyIntervalMinutes, 1, 1440);
        BackupIntervalMinutes = Math.Clamp(BackupIntervalMinutes, 5, 43200);
        BackupKeep = Math.Clamp(BackupKeep, 1, 100);
    }
}

public partial class MainWindow
{
    readonly DispatcherTimer featureTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    internal AppPreferences prefs = new();
    bool featuresStarted, notifying, backingUp;
    long notifyBaseline;
    DateTime lastAutoAttempt = DateTime.MinValue;
    string? backupStatus;

    internal void LoadPreferences()
    {
        try
        {
            var path = storage.Latest("preferences.json");
            if (File.Exists(path)) prefs = JsonSerializer.Deserialize<AppPreferences>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception) { prefs = new AppPreferences(); }
        prefs.Normalize();
        notifyBaseline = Capture.Awake.Ticks;
        lastAutoAttempt = DateTime.MinValue;
        if (!featuresStarted)
        {
            featuresStarted = true;
            featureTimer.Tick += (_, _) => CheckFeatures();
            featureTimer.Start();
        }
    }

    internal void SavePreferences() =>
        storage.Replace("preferences.json", JsonSerializer.SerializeToUtf8Bytes(prefs));

    static string FormatInterval(int minutes)
    {
        if (minutes >= 1440 && minutes % 1440 == 0) return $"每 {minutes / 1440} 天";
        if (minutes >= 60 && minutes % 60 == 0) return $"每 {minutes / 60} 小时";
        return $"每 {minutes} 分钟";
    }

    internal static string BuildNotificationText(long awakeTicks, long todayTicks, int minutes)
    {
        return $"本次开机已使用 {Duration(awakeTicks)}（不含睡眠）\n今日已记录 {Duration(todayTicks)} · {FormatInterval(minutes)} 提醒一次";
    }

    void CheckFeatures()
    {
        if (closing) return;
        if (prefs.NotifyEnabled && !notifying)
        {
            long now = Capture.Awake.Ticks;
            if (now - notifyBaseline >= prefs.NotifyIntervalMinutes * TimeSpan.TicksPerMinute)
            {
                notifyBaseline = now;
                _ = SendUsageNotificationAsync();
            }
        }
        if (prefs.AutoBackupEnabled && !backingUp)
        {
            var now = DateTime.UtcNow;
            var last = prefs.LastAutoBackupUtc ?? DateTime.MinValue;
            var interval = TimeSpan.FromMinutes(prefs.BackupIntervalMinutes);
            if (now - last >= interval && now - lastAutoAttempt >= interval)
            {
                lastAutoAttempt = now;
                backingUp = true;
                _ = RunAutoBackupAsync();
            }
        }
    }

    async Task SendUsageNotificationAsync()
    {
        notifying = true;
        try
        {
            var day = DateTime.Today;
            long active = await Task.Run(() =>
            {
                var sum = new Totals();
                foreach (var root in storage.Roots)
                    sum.Merge(new Journal(root).Query(day, day.AddDays(1), [day, day.AddDays(1)], [new Totals()], false));
                return sum.Active;
            });
            if (closing) return;
            tray.ShowBalloonTip(6000, "时叶 · 使用时长", BuildNotificationText(Capture.Awake.Ticks, active, prefs.NotifyIntervalMinutes), Forms.ToolTipIcon.Info);
        }
        catch (Exception) { }
        finally { notifying = false; }
    }

    byte[] GetBackupKey(bool create)
    {
        var path = storage.Latest("backup.key");
        if (File.Exists(path))
        {
            try
            {
                var key = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                if (key.Length == 32) return key;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { }
            throw new InvalidDataException("本机备份密钥无法读取。请检查当前 Windows 账户；不要删除数据目录中的 backup.key。");
        }
        if (!create) throw new InvalidDataException("未找到当前 Windows 用户的备份密钥。备份只能在创建它的同一 Windows 账户和电脑上导入。");
        var created = RandomNumberGenerator.GetBytes(32);
        storage.Replace("backup.key", ProtectedData.Protect(created, null, DataProtectionScope.CurrentUser));
        return created;
    }

    string BackupDir => Path.Combine(folder, "Backups");

    async Task RunAutoBackupAsync()
    {
        try
        {
            var key = GetBackupKey(true);
            capture.Flush();
            var files = EncryptedBackup.CollectFiles(storage.Roots);
            var stamp = DateTime.UtcNow;
            var directory = BackupDir;
            var keep = prefs.BackupKeep;
            var path = await Task.Run(() => EncryptedBackup.WriteAutoBackup(directory, files, key, keep, stamp));
            prefs.LastAutoBackupUtc = stamp;
            SavePreferences();
            backupStatus = "上次自动备份：" + new FileInfo(path).LastWriteTime.ToString("yyyy-MM-dd HH:mm") + "（保留最近 " + keep + " 份）";
        }
        catch (Exception ex) { backupStatus = "自动备份失败：" + ex.Message; }
        finally { backingUp = false; }
    }

    async Task CreateManualBackupAsync(string path)
    {
        try
        {
            var key = GetBackupKey(true);
            capture.Flush();
            var files = EncryptedBackup.CollectFiles(storage.Roots);
            var encrypted = await Task.Run(() => EncryptedBackup.Protect(EncryptedBackup.CreateArchive(files), key));
            await File.WriteAllBytesAsync(path, encrypted);
            backupStatus = "加密备份已导出：" + Path.GetFileName(path);
            NotifyDone("时叶", "加密备份已保存。");
        }
        catch (Exception ex) { backupStatus = "备份失败：" + ex.Message; }
        if (flyout != null && items != null) BackupPage();
        else RefreshBackupStatusHint();
    }

    async Task CreateCrossDeviceBackupAsync(string path, string password)
    {
        try
        {
            capture.Flush();
            var files = EncryptedBackup.CollectFiles(storage.Roots);
            var encrypted = await Task.Run(() => EncryptedBackup.ProtectWithPassword(EncryptedBackup.CreateArchive(files), password));
            await File.WriteAllBytesAsync(path, encrypted);
            backupStatus = "跨设备加密备份已导出：" + Path.GetFileName(path);
            NotifyDone("时叶", "跨设备备份已保存，请在新设备导入时输入迁移密码。");
        }
        catch (Exception ex) { backupStatus = "跨设备备份失败：" + ex.Message; }
        if (flyout != null && items != null) BackupPage();
        else RefreshBackupStatusHint();
    }

    async Task ImportBackupAsync(string path)
    {
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            byte[]? key = null;
            string? legacyPassword = null;
            if (EncryptedBackup.IsPasswordProtected(bytes))
            {
                legacyPassword = PromptPassword("导入密码加密备份", "这是跨设备备份或旧版 3.3.0 密码备份，请输入导出时设置的密码。", false);
                if (legacyPassword == null) return;
            }
            else key = GetBackupKey(false);
            var restored = await Task.Run(() =>
            {
                var archive = legacyPassword != null ? EncryptedBackup.UnprotectWithPassword(bytes, legacyPassword) : EncryptedBackup.Unprotect(bytes, key!);
                return EncryptedBackup.ReadArchive(archive);
            });
            capture.Flush();
            EncryptedBackup.Restore(folder, restored);
            foreach (var log in logs.Values) log.ResetCache();
            saveError = null;
            historyError = null;
            LoadPreferences();
            LoadLook();
            RenderStatus();
            Refresh();
            backupStatus = $"已导入 {restored.Count} 个数据文件；连接令牌保持不变。";
            NotifyDone("时叶", "备份导入完成。");
        }
        catch (Exception ex) { backupStatus = "导入失败：" + ex.Message; }
        if (flyout != null && items != null) BackupPage();
        else RefreshBackupStatusHint();
    }

    void RefreshBackupStatusHint()
    {
        if (tray.Visible && !string.IsNullOrEmpty(backupStatus)) tray.Text = "时叶 · " + (error ? "记录失败" : "正在记录");
    }

    void NotifyDone(string title, string message)
    {
        try { tray.ShowBalloonTip(3500, title, message, Forms.ToolTipIcon.Info); } catch (Exception) { }
    }

    void NotifyPage()
    {
        Header("使用时长通知", SettingsPage);
        Item("\uE7E7", "启用 Windows 通知", () =>
        {
            prefs.NotifyEnabled = !prefs.NotifyEnabled;
            notifyBaseline = Capture.Awake.Ticks;
            SavePreferences(); NotifyPage();
        }, true, check: prefs.NotifyEnabled);
        Item("\uE823", "通知间隔", () =>
        {
            var value = PromptNumber("通知间隔", "输入分钟数（1–1440），到达间隔后会通过 Windows 通知提醒。", prefs.NotifyIntervalMinutes, 1, 1440);
            if (value.HasValue) { prefs.NotifyIntervalMinutes = value.Value; notifyBaseline = Capture.Awake.Ticks; SavePreferences(); NotifyPage(); }
        }, true, FormatInterval(prefs.NotifyIntervalMinutes));
        Item("\uE8A3", "发送测试通知", () => { _ = SendUsageNotificationAsync(); }, true);
        Note("通知由 Windows 通知中心显示，包含本次开机清醒时长和今日已记录时长。睡眠期间不会计时，也不会重复通知。");
    }

    void BackupPage()
    {
        Header("备份与导出", SettingsPage);
        if (!string.IsNullOrEmpty(backupStatus)) Note(backupStatus);
        Note($"数据目录：{folder}\n自动备份保存在 Backups 子目录。");
        Item("", "立即创建加密备份…", () =>
        {
            var dialog = new SaveFileDialog
            {
                Title = "保存加密备份", Filter = "时叶加密备份 (*.tleaf)|*.tleaf", DefaultExt = ".tleaf",
                FileName = "时叶备份-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".tleaf"
            };
            if (dialog.ShowDialog(this) == true) _ = CreateManualBackupAsync(dialog.FileName);
        }, true);
        Item("", "导出跨设备备份…", () =>
        {
            var password = PromptPassword("导出跨设备备份", "设置至少 6 位的迁移密码。此备份不依赖当前 Windows 密钥，可在另一台电脑或另一 Windows 用户上导入；请在新设备输入此密码。", true);
            if (password == null) return;
            var dialog = new SaveFileDialog
            {
                Title = "保存跨设备备份", Filter = "时叶加密备份 (*.tleaf)|*.tleaf", DefaultExt = ".tleaf",
                FileName = "时叶跨设备备份-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".tleaf"
            };
            if (dialog.ShowDialog(this) == true) _ = CreateCrossDeviceBackupAsync(dialog.FileName, password);
        }, true);
        Item("", "导入加密备份…", () =>
        {
            var dialog = new OpenFileDialog { Title = "导入加密备份", Filter = "时叶加密备份 (*.tleaf)|*.tleaf|所有文件|*.*" };
            if (dialog.ShowDialog(this) != true) return;
            _ = ImportBackupAsync(dialog.FileName);
        }, true);
        Rule();
        Item("", "自动备份", () =>
        {
            prefs.AutoBackupEnabled = !prefs.AutoBackupEnabled;
            SavePreferences(); BackupPage();
        }, true, check: prefs.AutoBackupEnabled);
        Item("\uE823", "自动备份间隔", () =>
        {
            var value = PromptNumber("自动备份间隔", "输入分钟数（5–43200）。例如 360 表示每 6 小时。", prefs.BackupIntervalMinutes, 5, 43200);
            if (value.HasValue) { prefs.BackupIntervalMinutes = value.Value; lastAutoAttempt = DateTime.MinValue; SavePreferences(); BackupPage(); }
        }, true, FormatInterval(prefs.BackupIntervalMinutes));
        Item("\uE823", "保留备份数量", () =>
        {
            var value = PromptNumber("保留备份数量", "自动删除更早的自动备份，输入保留数量（1–100）。手动导出的备份不会自动删除。", prefs.BackupKeep, 1, 100);
            if (value.HasValue) { prefs.BackupKeep = value.Value; SavePreferences(); BackupPage(); }
        }, true, $"最近 {prefs.BackupKeep} 份");
        Item("\uE8B7", "打开备份目录", () =>
        {
            Directory.CreateDirectory(BackupDir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(BackupDir) { UseShellExecute = true });
        }, true);
        Note("日常手动与自动备份无需密码，密钥由 Windows 当前用户自动保护，只能在本机同一 Windows 用户下恢复。需要迁移到其他电脑或 Windows 用户时，请使用「导出跨设备备份」并设置迁移密码。请保留 backup.key；备份不包含 API 令牌、浏览器配对码和连接证书。");
        Rule();
        Item("\uE898", "导出明文统计…", OpenExportDialog, true, "JSON / CSV");
        Note("明文导出用于分享，会包含应用名称、使用时长和网站域名；请确认分享范围。");
    }

    void OpenExportDialog()
    {
        var fromDefault = start;
        var toDefault = end;
        var dialog = new Window
        {
            Title = "时叶 · 导出明文统计", Owner = this, Width = 460, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, Background = ColorOf("#F4FAF7"), FontFamily = FontFamily, FontSize = 14,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        StyleDialog(dialog);
        var panel = new StackPanel { Margin = new Thickness(24) };
        void Label(string text) => panel.Children.Add(new TextBlock { Text = text, Foreground = Muted, Margin = new Thickness(0, 10, 0, 6), TextWrapping = TextWrapping.Wrap });
        Label("导出范围（本地时间，结束时间不包含在范围内）");
        var fromBox = new TextBox { Text = fromDefault.ToString("yyyy-MM-dd HH:mm"), Padding = new Thickness(8) };
        var toBox = new TextBox { Text = toDefault.ToString("yyyy-MM-dd HH:mm"), Padding = new Thickness(8) };
        panel.Children.Add(fromBox); Label("结束时间"); panel.Children.Add(toBox);
        Label("格式"); var format = "json";
        var formatRow = new StackPanel { Orientation = Orientation.Horizontal };
        var jsonButton = new Button { Content = "JSON（结构化）", Margin = new Thickness(0, 0, 8, 0) };
        var csvButton = new Button { Content = "CSV（表格）", Margin = new Thickness(0, 0, 8, 0) };
        void SyncFormat()
        {
            jsonButton.Background = format == "json" ? Mint : Brushes.Transparent; jsonButton.Foreground = format == "json" ? Green : Muted;
            csvButton.Background = format == "csv" ? Mint : Brushes.Transparent; csvButton.Foreground = format == "csv" ? Green : Muted;
        }
        jsonButton.Click += (_, _) => { format = "json"; SyncFormat(); };
        csvButton.Click += (_, _) => { format = "csv"; SyncFormat(); };
        formatRow.Children.Add(jsonButton); formatRow.Children.Add(csvButton); panel.Children.Add(formatRow); SyncFormat();
        var error = new TextBlock { Foreground = ColorOf("#A83833"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
        panel.Children.Add(error);
        var note = new TextBlock { Text = "明文文件不含连接令牌，但包含应用、网站和使用时长，分享前请检查。", Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), FontSize = 12 };
        panel.Children.Add(note);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = "取消", Margin = new Thickness(0, 0, 8, 0) };
        var confirm = new Button { Content = "导出", Background = Green, Foreground = Brushes.White, IsDefault = true };
        actions.Children.Add(cancel); actions.Children.Add(confirm); panel.Children.Add(actions);
        dialog.Content = panel;
        cancel.Click += (_, _) => dialog.Close();
        confirm.Click += (_, _) =>
        {
            if (!TryParseMinute(fromBox.Text, out var from) || !TryParseMinute(toBox.Text, out var to) || to <= from)
            { error.Text = "请填写正确的日期时间，结束时间必须晚于开始时间（格式：yyyy-MM-dd HH:mm）。"; return; }
            if (to - from > TimeSpan.FromDays(3660)) { error.Text = "导出范围过长，请控制在 10 年以内。"; return; }
            var save = new SaveFileDialog
            {
                Title = "保存明文统计", Filter = format == "json" ? "JSON 文件 (*.json)|*.json" : "CSV 表格 (*.csv)|*.csv",
                DefaultExt = "." + format, FileName = $"时叶明文统计-{from:yyyyMMdd-HHmm}-{to:yyyyMMdd-HHmm}.{format}"
            };
            if (save.ShowDialog(dialog) != true) return;
            dialog.Close();
            _ = ExportStatsAsync(from, to, format, save.FileName);
        };
        dialog.ShowDialog();
    }

    static bool TryParseMinute(string text, out DateTime value) =>
        DateTime.TryParseExact(text.Trim(), ["yyyy-MM-dd HH:mm", "yyyy-M-d H:mm", "yyyy/MM/dd HH:mm", "yyyy-MM-dd HH:mm:ss"],
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out value);

    internal async Task ExportStatsAsync(DateTime from, DateTime to, string format, string path)
    {
        try
        {
            var sum = await Task.Run(() =>
            {
                var result = new Totals();
                foreach (var root in storage.Roots)
                    result.Merge(new Journal(root).Query(from, to, [from, to], [new Totals()], false));
                return result;
            });
            string content = format == "csv" ? BuildExportCsv(from, to, sum) : BuildExportJson(from, to, sum);
            await File.WriteAllTextAsync(path, content, format == "csv" ? new UTF8Encoding(true) : new UTF8Encoding(false));
            backupStatus = "明文统计已导出：" + Path.GetFileName(path);
            NotifyDone("时叶", "明文统计已导出。");
        }
        catch (Exception ex) { backupStatus = "导出失败：" + ex.Message; }
    }

    internal string BuildExportJson(DateTime from, DateTime to, Totals sum)
    {
        static double Seconds(long ticks) => Math.Round(TimeSpan.FromTicks(ticks).TotalSeconds, 3);
        var apps = sum.Run.Keys.Union(sum.Focus.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(id => sum.Focus.GetValueOrDefault(id)).Select(id =>
            {
                long opened = sum.Run.GetValueOrDefault(id), windowFocused = sum.WindowFocus.GetValueOrDefault(id);
                return new
                {
                    name = catalog.Label(id), process = id, openSeconds = Seconds(opened),
                    focusSeconds = Seconds(sum.Focus.GetValueOrDefault(id)), windowFocusSeconds = Seconds(windowFocused),
                    backgroundSeconds = Seconds(Math.Max(0, opened - windowFocused)),
                    focusRatio = opened == 0 ? (double?)null : Math.Round((double)windowFocused / opened, 6),
                    sites = sum.Domains(id).Where(p => p.Value > 0).OrderByDescending(p => p.Value)
                        .Select(p => new { host = p.Key, seconds = Seconds(p.Value) }).ToArray()
                };
            }).ToArray();
        var report = new
        {
            generatedAt = DateTime.Now, from, to, timeZone = TimeZoneInfo.Local.Id,
            summary = new
            {
                recordedSeconds = Seconds(sum.Active), desktopSeconds = Seconds(sum.Desk),
                focusSeconds = Seconds(sum.Active - sum.Desk), legacySeconds = Seconds(sum.Legacy)
            },
            apps
        };
        return JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    internal string BuildExportCsv(DateTime from, DateTime to, Totals sum)
    {
        static double Seconds(long ticks) => Math.Round(TimeSpan.FromTicks(ticks).TotalSeconds, 3);
        static string Q(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
        var csv = new StringBuilder();
        void Row(params string[] fields) => csv.AppendLine(string.Join(",", fields));
        Row("类型", "应用名称", "进程标识", "网站", "记录时长_秒", "桌面无焦点_秒", "总焦点_秒", "打开时长_秒", "窗口焦点_秒", "后台时长_秒", "焦点占比", "网站时长_秒");
        Row("汇总", "", "", "", Seconds(sum.Active).ToString(), Seconds(sum.Desk).ToString(), Seconds(sum.Active - sum.Desk).ToString(), "", "", "", "", "");
        foreach (var id in sum.Run.Keys.Union(sum.Focus.Keys, StringComparer.OrdinalIgnoreCase).OrderByDescending(id => sum.Focus.GetValueOrDefault(id)))
        {
            long opened = sum.Run.GetValueOrDefault(id), windowFocused = sum.WindowFocus.GetValueOrDefault(id);
            double ratio = opened == 0 ? 0 : (double)windowFocused / opened;
            Row("应用", Q(catalog.Label(id)), Q(id), "", "", "", "", opened == 0 ? "" : Seconds(opened).ToString(),
                Seconds(windowFocused).ToString(), opened == 0 ? "" : Seconds(Math.Max(0, opened - windowFocused)).ToString(),
                opened == 0 ? "" : ratio.ToString("0.######"), "");
            foreach (var site in sum.Domains(id).Where(p => p.Value > 0).OrderByDescending(p => p.Value))
                Row("网站", Q(catalog.Label(id)), Q(id), Q(site.Key), "", "", "", "", "", "", "", Seconds(site.Value).ToString());
        }
        return csv.ToString();
    }

    void StyleDialog(Window dialog)
    {
        dialog.Resources["Motion"] = Resources["Motion"];
        dialog.Resources[typeof(Button)] = FindResource(typeof(Button));
    }

    string? PromptPassword(string title, string hint, bool confirm)
    {
        var dialog = new Window
        {
            Title = "时叶 · " + title, Owner = this, Width = 430, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, Background = ColorOf("#F4FAF7"), FontFamily = FontFamily, FontSize = 14,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        StyleDialog(dialog);
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = hint, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var first = new PasswordBox { Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, confirm ? 8 : 0) };
        panel.Children.Add(first);
        PasswordBox? second = null;
        if (confirm) { second = new PasswordBox { Padding = new Thickness(8) }; panel.Children.Add(second); }
        var error = new TextBlock { Foreground = ColorOf("#A83833"), Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(error);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = new Button { Content = "取消", Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Content = "确定", Background = Green, Foreground = Brushes.White, IsDefault = true };
        actions.Children.Add(cancel); actions.Children.Add(save); panel.Children.Add(actions);
        dialog.Content = panel;
        string? result = null;
        cancel.Click += (_, _) => dialog.Close();
        save.Click += (_, _) =>
        {
            var password = first.Password;
            if (password.Length < 6) { error.Text = "密码至少需要 6 位。"; return; }
            if (second != null && password != second.Password) { error.Text = "两次输入的密码不一致。"; return; }
            result = password; dialog.Close();
        };
        dialog.ShowDialog();
        return result;
    }

    int? PromptNumber(string title, string hint, int current, int min, int max)
    {
        var dialog = new Window
        {
            Title = "时叶 · " + title, Owner = this, Width = 430, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, Background = ColorOf("#F4FAF7"), FontFamily = FontFamily, FontSize = 14,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        StyleDialog(dialog);
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = hint, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var box = new TextBox { Text = current.ToString(), Padding = new Thickness(8) };
        panel.Children.Add(box);
        var error = new TextBlock { Foreground = ColorOf("#A83833"), Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(error);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = new Button { Content = "取消", Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Content = "保存", Background = Green, Foreground = Brushes.White, IsDefault = true };
        actions.Children.Add(cancel); actions.Children.Add(save); panel.Children.Add(actions);
        dialog.Content = panel;
        int? result = null;
        cancel.Click += (_, _) => dialog.Close();
        save.Click += (_, _) =>
        {
            if (!int.TryParse(box.Text.Trim(), out var value) || value < min || value > max)
            { error.Text = $"请输入 {min} 到 {max} 之间的整数。"; return; }
            result = value; dialog.Close();
        };
        dialog.ShowDialog();
        return result;
    }
}
