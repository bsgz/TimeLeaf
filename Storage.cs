using System;
using System.IO;
using System.Linq;
using System.Text;
namespace TimeLeaf;
internal sealed class Storage
{
    internal readonly string[] Roots;
    int index;
    internal string Current => Roots[index];
    internal bool Backup => index != 0;
    internal string? Reason { get; private set; }
    internal static bool Disk(Exception ex) => ex is IOException or UnauthorizedAccessException;
    internal Storage(string primary, string? alternate)
    {
        Roots = alternate == null ? [primary] : [primary, alternate];
        try
        {
            Write(root =>
            {
                var probe = Path.Combine(root, Guid.NewGuid().ToString("N") + ".probe");
                using var s = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose); s.WriteByte(1); s.Flush();
            });
        }
        catch (Exception e) when (Disk(e)) { Reason = e.Message; }
    }
    internal void Write(Action<string> action)
    {
        for (int attempt = 0; attempt < Roots.Length; attempt++)
        {
            int i = (index + attempt) % Roots.Length;
            try { Directory.CreateDirectory(Roots[i]); action(Roots[i]); index = i; return; }
            catch (Exception ex) when (Disk(ex)) { Reason = ex.Message; if (attempt + 1 == Roots.Length) throw; }
        }
    }
    internal string Latest(string file) => Roots.Select(r => Path.Combine(r, file)).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() ?? Path.Combine(Current, file);
    internal void Replace(string file, byte[] bytes)
    {
        Write(dir =>
        {
            var target = Path.Combine(dir, file);
            var tmp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".new");
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(bytes);
            try { File.Move(tmp, target, true); }
            catch { try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { } throw; }
        });
    }
}
public partial class MainWindow
{
    readonly Storage storage;
    string folder => storage.Current;
    readonly System.Collections.Generic.Dictionary<string, Journal> logs = new();
    readonly System.Collections.Generic.Queue<Segment> pending = new();
    string? historyError, saveError;
    long savedUntil;
    void Record(long a, long b, string focus, string[] apps)
    {
        // Keep each retry to a single daily file so a midnight split cannot be replayed twice.
        long midnight = new DateTime(a, DateTimeKind.Utc).ToLocalTime().Date.AddDays(1).ToUniversalTime().Ticks;
        if (a < midnight && midnight < b) { Record(a, midnight, focus, apps); a = midnight; }
        var site=sites.At(focus,a);
        if(site!=null && site.Until<b){Record(a,site.Until,focus,apps);a=site.Until;site=null;}
        if (pending.Count >= 4096) pending.Dequeue();
        pending.Enqueue(new Segment(a, b, focus, apps, true,site?.Host));
        try
        {
            while (pending.TryPeek(out var part))
            {
                storage.Write(dir => logs[dir].Save(part.A, part.B, part.Focus, part.Apps!,part.Host));
                pending.Dequeue(); savedUntil = part.B;
            }
            saveError = null;
        }
        catch (Exception e) when (Storage.Disk(e)) { saveError = e.Message; }
        RenderStatus();
    }
    void RenderStatus()
    {
        error = saveError != null;
        var message = error ? "记录失败" : historyError != null ? "记录中 · 历史读取异常" : storage.Backup ? "正在记录 · 备用目录" : "正在记录";
        Status.Text = "●  " + message; Status.Foreground = error ? System.Windows.Media.Brushes.Firebrick : Green;
        Status.ToolTip = $"{saveError ?? historyError ?? storage.Reason}\n保存位置：{folder}\n点击查看详情".Trim(); tray.Text = "时叶 · " + message;
    }
    void StoragePage()
    {
        Header("存储状态 · 3.3.3", SettingsPage);
        Note(savedUntil == 0 ? "尚未成功写入记录" : $"最近保存：{new DateTime(savedUntil, DateTimeKind.Utc).ToLocalTime():yyyy-MM-dd HH:mm:ss}");
        Note($"当前目录：{folder}"); if (saveError != null) Note("保存错误：" + saveError); else if (storage.Backup) Note("原目录不可写，已切换到备用目录。旧记录仍会合并显示。");
        if (historyError != null) Note("部分历史不可读：" + historyError);
        Item("\uE72C", "重新测试写入", () => { capture.Flush(); StoragePage(); }, true);
    }
    void SaveWallpaper(System.Windows.Media.Imaging.BitmapSource img)
    {
        var enc = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 92 }; enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
        using var bytes = new MemoryStream(); enc.Save(bytes); storage.Replace("wallpaper.jpg", bytes.ToArray());
    }
}