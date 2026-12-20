using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TimeLeaf;

/// <summary>UI-thread catalog. Only metadata, never a window's title, supplies a display name.</summary>
internal sealed class AppCatalog
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TimeLeaf"] = "时叶",
        ["explorer"] = "文件资源管理器",
        ["notepad"] = "记事本",
        ["mspaint"] = "画图",
        ["Taskmgr"] = "任务管理器",
        ["SystemSettings"] = "Windows 设置",
        ["CalculatorApp"] = "计算器",
        ["Calculator"] = "计算器",
        ["calc"] = "计算器",
        ["SnippingTool"] = "截图工具",
        ["ScreenClippingHost"] = "屏幕截图",
        ["Microsoft.Photos"] = "Microsoft 照片",
        ["Photos"] = "Microsoft 照片",
        ["WindowsCamera"] = "相机",
        ["SoundRecorder"] = "录音机",
        ["WinStore.App"] = "Microsoft 应用商店",
        ["WindowsTerminal"] = "Windows 终端",
        ["cmd"] = "命令提示符",
        ["powershell"] = "Windows PowerShell",
        ["pwsh"] = "PowerShell",
        ["regedit"] = "注册表编辑器",
        ["mstsc"] = "远程桌面连接",
        ["control"] = "控制面板",
        ["wmplayer"] = "Windows Media Player",
        ["Microsoft.Media.Player"] = "媒体播放器",
        ["chrome"] = "谷歌浏览器",
        ["msedge"] = "Microsoft Edge",
        ["firefox"] = "火狐浏览器",
        ["360se"] = "360 安全浏览器",
        ["360chrome"] = "360 极速浏览器",
        ["QQBrowser"] = "QQ 浏览器",
        ["WeChat"] = "微信",
        ["Weixin"] = "微信",
        ["WXWork"] = "企业微信",
        ["QQ"] = "腾讯 QQ",
        ["DingTalk"] = "钉钉",
        ["Feishu"] = "飞书",
        ["wemeetapp"] = "腾讯会议",
        ["cloudmusic"] = "网易云音乐",
        ["QQMusic"] = "QQ 音乐",
        ["KuGou"] = "酷狗音乐",
        ["QQLive"] = "腾讯视频",
        ["iQIYI"] = "爱奇艺",
        ["bilibili"] = "哔哩哔哩",
        ["douyin"] = "抖音",
        ["JianyingPro"] = "剪映专业版",
        ["BaiduNetdisk"] = "百度网盘",
        ["QuarkCloudDrive"] = "夸克网盘",
        ["AliyunDrive"] = "阿里云盘",
        ["Thunder"] = "迅雷",
        ["WINWORD"] = "Microsoft Word",
        ["EXCEL"] = "Microsoft Excel",
        ["POWERPNT"] = "Microsoft PowerPoint",
        ["OUTLOOK"] = "Microsoft Outlook",
        ["wps"] = "WPS 文字",
        ["et"] = "WPS 表格",
        ["wpp"] = "WPS 演示",
        ["Code"] = "Visual Studio Code",
        ["devenv"] = "Visual Studio",
        ["obs64"] = "OBS Studio",
        ["steam"] = "Steam",
        ["steamwebhelper"] = "Steam 网页助手",
        ["League of Legends"] = "英雄联盟"
    };

    private sealed class Entry
    {
        public string? Default, Alias, Path;
        public ImageSource? Image;
        public bool Edited, Loading;
        public long RetryAt;
    }

    private sealed record Metadata(string Name, string? Label, string? Alias, string? Path, long Stamp);
    private readonly string root;
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private readonly Dictionary<string, Entry> entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer notify;
    private Task queue = Task.CompletedTask;
    public event Action? Changed;

    public AppCatalog(string folder)
    {
        root = Path.Combine(folder, "AppCatalog");
        notify = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(100) };
        notify.Tick += (_, _) => { notify.Stop(); Changed?.Invoke(); };
    }

    // Preserve ordering between delayed reads, discovery and manual edits. No worker remains idle.
    private void Enqueue(Action action)
    {
        queue = queue.ContinueWith(_ =>
        {
            try { action(); }
            catch (Exception ex) { Trace.WriteLine($"AppCatalog: {ex.Message}"); }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private void Dispatch(Action action)
    {
        if (!ui.HasShutdownStarted) ui.BeginInvoke(DispatcherPriority.Background, action);
    }

    private string CacheKey(string name) => Path.Combine(root,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name.ToUpperInvariant()))));

    private Entry Get(string name)
    {
        if (entries.TryGetValue(name, out var existing)) return existing;
        var item = entries[name] = new Entry();
        Enqueue(() =>
        {
            var key = CacheKey(name);
            Metadata? cached = Read(key);
            if (cached == null) return;
            var icon = LoadIcon(key);
            Dispatch(() =>
            {
                if (!item.Edited) item.Alias = cached.Alias;
                item.Default = cached.Label;
                item.Image = icon;
                if (cached.Alias != null || cached.Label != null || icon != null) notify.Start();
            });
        });
        return item;
    }

    public string Label(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "桌面 / 无焦点";
        var item = Get(name);
        return item.Alias ?? Known.GetValueOrDefault(name) ?? item.Default ?? name;
    }

    public ImageSource? Icon(string name) => string.IsNullOrWhiteSpace(name) ? null : Get(name).Image;

    public void Rename(string name, string label)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var item = Get(name);
        string? alias = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        item.Edited = true;
        item.Alias = alias;
        Enqueue(() =>
        {
            var key = CacheKey(name);
            var old = Read(key) ?? new Metadata(name, null, null, null, 0);
            Save(key, old with { Alias = alias });
        });
        Changed?.Invoke();
    }

    public void Found(string name, string path, nint hwnd)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var item = Get(name);
        if (string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase) &&
            (item.Loading || item.RetryAt > Environment.TickCount64)) return;
        item.Path = path;
        item.Loading = true;
        Enqueue(() =>
        {
            var key = CacheKey(name);
            var old = Read(key);
            var label = old?.Label;
            ImageSource? icon = null;
            bool replaced = false;
            try
            {
                long stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0;
                bool fresh = stamp != 0 && old?.Stamp == stamp && string.Equals(old.Path, path, StringComparison.OrdinalIgnoreCase);
                if (fresh && File.Exists(key + ".png")) icon = LoadIcon(key);
                if (!fresh || label == null) label = Describe(name, path) ?? label;
                if (icon == null)
                {
                    icon = Extract(path, hwnd);
                    if (icon is BitmapSource source)
                    {
                        replaced = true;
                        try { SaveIcon(key, source); } catch (Exception) { /* In-memory fallback. */ }
                    }
                }
                var data = new Metadata(name, label, old?.Alias, path, stamp);
                if (old != data) Save(key, data);
            }
            finally
            {
                Dispatch(() =>
                {
                    if (!string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase)) return;
                    item.Loading = false;
                    item.RetryAt = icon == null ? Environment.TickCount64 + 30000 : long.MaxValue;
                    bool changed = replaced || item.Default != label || (icon != null && item.Image == null);
                    item.Default = label;
                    item.Image = icon ?? item.Image;
                    if (changed) notify.Start();
                });
            }
        });
    }

    private static string? Describe(string name, string path)
    {
        if (Known.TryGetValue(name, out var known)) return known;
        try
        {
            // FileVersionInfo asks Windows for the localized version resources (including MUI).
            var v = FileVersionInfo.GetVersionInfo(path);
            string? fallback = null;
            foreach (var field in new[] { v.FileDescription, v.ProductName })
            {
                string? value = field?.Trim();
                if (string.IsNullOrWhiteSpace(value) || value.Length > 100 || value.Contains('\n') ||
                    value.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) || value.StartsWith('@') ||
                    value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    value.Contains("Windows Operating System", StringComparison.OrdinalIgnoreCase) ||
                    value.Contains("Windows 操作系统")) continue;
                foreach (char c in value) if (c is >= '\u3400' and <= '\u9fff') return value;
                fallback ??= value;
            }
            return fallback;
        }
        catch (Exception) { return null; }
    }

    private static Metadata? Read(string key)
    {
        try
        {
            if (File.Exists(key + ".json")) return JsonSerializer.Deserialize<Metadata>(File.ReadAllBytes(key + ".json"));
        }
        catch (Exception) { }
        return null;
    }

    private void Save(string key, Metadata data)
    {
        Directory.CreateDirectory(root);
        File.WriteAllBytes(key + ".json.tmp", JsonSerializer.SerializeToUtf8Bytes(data));
        File.Move(key + ".json.tmp", key + ".json", true);
    }

    private void SaveIcon(string key, BitmapSource image)
    {
        Directory.CreateDirectory(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using (var stream = File.Create(key + ".png.tmp")) png.Save(stream);
        File.Move(key + ".png.tmp", key + ".png", true);
    }

    private static BitmapSource? LoadIcon(string key)
    {
        try
        {
            if (!File.Exists(key + ".png")) return null;
            using var stream = File.OpenRead(key + ".png");
            var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            image.Freeze();
            return image;
        }
        catch (Exception) { return null; }
    }

    private static BitmapSource? Extract(string path, nint hwnd)
    {
        // Prefer the executable's stable icon; a window may have a transient status badge.
        nint large = 0;
        try
        {
            if (File.Exists(path) && ExtractIconExW(path, 0, out large, 0, 1) == 1 && large != 0)
                return Bitmap(large);
        }
        catch (Exception) { }
        finally { if (large != 0) DestroyIcon(large); }
        if (hwnd == 0) return null;
        foreach (int size in new[] { 1, 2, 0 })
        {
            try
            {
                if (SendMessageTimeoutW(hwnd, 0x007F, size, 0, 0x0002, 80, out var borrowed) != 0 && borrowed != 0)
                    return Bitmap(borrowed);
            }
            catch (Exception) { }
        }
        return null;
    }

    private static BitmapSource Bitmap(nint icon)
    {
        var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        bitmap.Freeze();
        return bitmap;
    }

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string path, int index, out nint large, nint small, uint count);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageTimeoutW(nint hwnd, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
}
