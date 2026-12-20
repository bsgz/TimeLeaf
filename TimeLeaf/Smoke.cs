using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Linq;
namespace TimeLeaf;
public partial class MainWindow
{
    static class Smoke
    {
        static void Check(bool ok, string test) { if (!ok) throw new Exception(test); }
        public static void Run()
        {
            var root = Path.GetFullPath(AppContext.BaseDirectory);
            var folder = Directory.CreateDirectory(Path.Combine(root, "TimeLeafSmoke" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                int attempts=0;
                Check(ClipboardWriter.Retry(()=>++attempts<3?ClipboardWriter.Result.Busy:ClipboardWriter.Result.Written,()=>true).GetAwaiter().GetResult()==ClipboardWriter.Result.Written && attempts==3,"clipboard retry then stop");
                attempts=0;
                Check(ClipboardWriter.Retry(()=>{attempts++;return ClipboardWriter.Result.Busy;},()=>attempts==0).GetAwaiter().GetResult()==ClipboardWriter.Result.Cancelled && attempts==1,"cancel obsolete copy");
                Check(ClipboardWriter.Retry(()=>ClipboardWriter.Result.Busy,()=>true).GetAwaiter().GetResult()==ClipboardWriter.Result.Busy,"busy timeout");
                Check(ClipboardWriter.Retry(()=>ClipboardWriter.Result.Failed,()=>true).GetAwaiter().GetResult()==ClipboardWriter.Result.Failed,"genuine failure");
                string homePath, alternatePath;
                AppPaths.For(true, folder, "L", "P", out homePath, out alternatePath);
                Check(homePath == Path.Combine(folder, "Data") && alternatePath == Path.Combine(folder, "Data-Backup"), "portable data paths");
                AppPaths.For(false, folder, "L", "P", out homePath, out alternatePath);
                Check(homePath == Path.Combine("L", "TimeLeaf") && alternatePath == Path.Combine("P", "TimeLeafData"), "installed data paths");
                var backupSource = Directory.CreateDirectory(Path.Combine(folder, "backup-source")).FullName;
                File.WriteAllText(Path.Combine(backupSource, "2026-01-02.log"), "private-log-marker");
                File.WriteAllText(Path.Combine(backupSource, "appearance.txt"), "on\n190");
                File.WriteAllText(Path.Combine(backupSource, "connections.dat"), "never-backup-token");
                File.WriteAllText(Path.Combine(backupSource, "backup.secret"), "never-backup-key");
                Directory.CreateDirectory(Path.Combine(backupSource, "AppCatalog"));
                File.WriteAllText(Path.Combine(backupSource, "AppCatalog", "one.json"), "{\"Label\":\"测试\"}");
                Directory.CreateDirectory(Path.Combine(backupSource, "Backups"));
                File.WriteAllText(Path.Combine(backupSource, "Backups", "timeleaf-auto-old.tleaf"), "not-data");
                var selected = EncryptedBackup.CollectFiles([backupSource]);
                Check(selected.ContainsKey("2026-01-02.log") && selected.ContainsKey("appearance.txt") && selected.ContainsKey("AppCatalog/one.json") &&
                    !selected.Keys.Any(k => k.Contains("connections") || k.Contains("secret") || k.StartsWith("Backups", StringComparison.OrdinalIgnoreCase)), "backup selection");
                var archive = EncryptedBackup.CreateArchive(selected);
                var backupKey = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
                var sealedBytes = EncryptedBackup.Protect(archive, backupKey);
                Check(!System.Text.Encoding.UTF8.GetString(sealedBytes).Contains("private-log-marker"), "encrypted at rest");
                var opened = EncryptedBackup.ReadArchive(EncryptedBackup.Unprotect(sealedBytes, backupKey));
                Check(System.Text.Encoding.UTF8.GetString(opened["2026-01-02.log"]) == "private-log-marker", "automatic backup roundtrip");
                bool wrongKey = false, tampered = false;
                try { EncryptedBackup.Unprotect(sealedBytes, System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)); } catch (InvalidDataException) { wrongKey = true; }
                var corrupted = (byte[])sealedBytes.Clone(); corrupted[corrupted.Length / 2] ^= 1;
                try { EncryptedBackup.Unprotect(corrupted, backupKey); } catch (InvalidDataException) { tampered = true; }
                Check(wrongKey && tampered, "wrong key and tamper rejected");
                var legacyBytes = EncryptedBackup.ProtectWithPassword(archive, "legacy-password");
                bool legacyWrong = false;
                try { EncryptedBackup.UnprotectWithPassword(legacyBytes, "wrong"); } catch (InvalidDataException) { legacyWrong = true; }
                Check(EncryptedBackup.IsPasswordProtected(legacyBytes) && legacyWrong && System.Text.Encoding.UTF8.GetString(EncryptedBackup.UnprotectWithPassword(legacyBytes, "legacy-password")) == System.Text.Encoding.UTF8.GetString(archive), "legacy backup import");
                var restoreTarget = Path.Combine(folder, "restore-target"); Directory.CreateDirectory(restoreTarget);
                File.WriteAllText(Path.Combine(restoreTarget, "2026-01-01.log"), "old-log");
                File.WriteAllText(Path.Combine(restoreTarget, "connections.dat"), "keep-token");
                File.WriteAllBytes(Path.Combine(restoreTarget, "backup.key"), backupKey);
                EncryptedBackup.Restore(restoreTarget, opened);
                Check(File.Exists(Path.Combine(restoreTarget, "2026-01-02.log")) && !File.Exists(Path.Combine(restoreTarget, "2026-01-01.log")) &&
                    File.ReadAllText(Path.Combine(restoreTarget, "connections.dat")) == "keep-token" &&
                    File.ReadAllBytes(Path.Combine(restoreTarget, "backup.key")).SequenceEqual(backupKey), "restore preserves credentials and key");
                var retentionDir = Path.Combine(folder, "retention");
                for (int i = 0; i < 3; i++) EncryptedBackup.WriteAutoBackup(retentionDir, selected, backupKey, 2, new DateTime(2026, 1, 1, 0, 0, i, DateTimeKind.Utc));
                Check(Directory.EnumerateFiles(retentionDir, "timeleaf-auto-*.tleaf").Count() == 2, "backup retention");
                var denied = Path.Combine(folder, "blocked"); File.WriteAllText(denied, "not a directory");
                var alternate = Path.Combine(folder, "备用目录"); var storageTest = new Storage(denied, alternate);
                storageTest.Replace("wallpaper.jpg", [1, 2, 3]); Check(storageTest.Backup && File.ReadAllBytes(storageTest.Latest("wallpaper.jpg")).Length == 3, "fallback write");
                var j = new Journal(folder); var day = DateTime.Today.AddDays(-5); long m = TimeSpan.TicksPerMinute;
                long t = day.ToUniversalTime().Ticks;
                j.Save(t - m, t + m, "A", ["A", "B"]); j.Save(t + m, t + 2 * m, "", ["A", "B"]); j.Save(t + 3 * m, t + 4 * m, "B", ["B"]);
                var bins = new[] { new Totals(), new Totals() };
                var r = j.Query(day.AddSeconds(-30), day.AddMinutes(3.5), [day.AddSeconds(-30), day, day.AddMinutes(3.5)], bins);
                Check(r.Active == 3 * m && r.Desk == m && r.Focus["A"] == m * 1.5 && r.Run["B"] == 3 * m && bins[0].Active == m / 2, "clip");
                for (int i = 0; i < 2; i++) Check(j.Query(day, day.AddDays(1), [day, day.AddDays(1)], [new()]).Active == 3 * m, "cache");
#if MENUTEST
                System.Threading.Tasks.Task.Run(()=>TestConnections(folder)).GetAwaiter().GetResult();
#endif
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var legacy = System.Text.Json.JsonSerializer.Serialize(new { A = t + 5 * m, B = t + 6 * m, Focus = "A", Apps = new[] { "A", "service" } });
                File.AppendAllText(Path.Combine(folder, day.ToString("yyyy-MM-dd") + ".log"), legacy + "\n");
                var both = j.Query(day, day.AddDays(1), [day, day.AddDays(1)], [new()]);
                Check(!both.Run.ContainsKey("service") && both.Focus["A"] == 2 * m && both.WindowFocus["A"] == m && both.Legacy == m, "legacy");
                var self = Path.GetFileNameWithoutExtension(Environment.ProcessPath!);
                long counted = 0;
                using (var c = new Capture((a, b, _, apps) => { counted += b - a; Check(!apps.Contains(self, StringComparer.OrdinalIgnoreCase) || System.Diagnostics.Process.GetProcessesByName(self).Length > 1, "hidden tray window"); }))
                {
                    c.Start(); var message = typeof(Capture).GetMethod("OnMessage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                    void Power(int code) => message.Invoke(c, [(nint)0, 0x218, (nint)code, (nint)0, false]);
                    Power(4); var paused = counted; c.Flush(); Check(counted == paused, "suspend"); Power(18); c.Flush(); Check(counted > paused, "resume");
                }
                var w = new MainWindow(folder); w.Open();
                Check(w.prefs.NotifyIntervalMinutes == 60 && w.prefs.BackupIntervalMinutes == 360 && w.prefs.BackupKeep == 7, "default preferences");
                w.prefs.NotifyEnabled = true; w.prefs.NotifyIntervalMinutes = 15; w.prefs.BackupIntervalMinutes = 120; w.prefs.BackupKeep = 3;
                w.SavePreferences(); w.prefs = new AppPreferences(); w.LoadPreferences();
                Check(w.prefs.NotifyEnabled && w.prefs.NotifyIntervalMinutes == 15 && w.prefs.BackupIntervalMinutes == 120 && w.prefs.BackupKeep == 3, "preferences roundtrip");
                w.prefs.NotifyEnabled = false; w.SavePreferences();
                Check(MainWindow.FormatInterval(60) == "每 1 小时" && MainWindow.FormatInterval(90) == "每 90 分钟" && MainWindow.BuildNotificationText(TimeSpan.FromHours(1).Ticks, TimeSpan.FromMinutes(30).Ticks, 60).Contains("01:00:00"), "notification text");
                var firstKey = w.GetBackupKey(true); Check(firstKey.Length == 32 && w.GetBackupKey(false).SequenceEqual(firstKey), "automatic protected backup key");
                var exportTotals = new Totals(); exportTotals.Count(TimeSpan.FromMinutes(3).Ticks, "msedge", ["msedge"], true, "github.com");
                var exportJson = w.BuildExportJson(day, day.AddDays(1), exportTotals);
                var exportCsv = w.BuildExportCsv(day, day.AddDays(1), exportTotals);
                Check(exportJson.Contains("github.com") && exportJson.Contains("Microsoft Edge") && exportJson.Contains("focusSeconds") && exportCsv.Contains("网站") && exportCsv.Contains("github.com") && exportCsv.Contains("Microsoft Edge"), "plaintext export content");
                string[] OpenNames() => (string[])typeof(Capture).GetField("running", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(w.capture)!;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; int stage = 0;
                timer.Tick += (_, _) =>
                {
                    if (w.reading) return;
                    Check(!w.error, "UI or capture error");
                    switch (stage++)
                    {
                        case 0:
                            Check(w.blur != null && w.catalog.Label("notepad") == "记事本", "glass + names");
                            w.capture.Flush(); Check(w.journal.Query(DateTime.Today, DateTime.Today.AddDays(1), [DateTime.Today, DateTime.Today.AddDays(1)], [new()]).Run.ContainsKey(self), "visible window");
                            w.SetPeriod(0, day); break;
                        case 1:
                            Check(w.Chart.Children.Count == 24 && w.Rows.Children.Count == 2 && w.Body.ActualWidth > 700 && w.Rows.ActualWidth > 600, "overview layout");
                            w.Page(w.Detail, null!); break;
                        case 2: Check(w.Rows.Children.Count == 2, "detail");w.Search.Text="A";Check(w.Rows.Children.Count==1,"filter");((System.Windows.Controls.Button)w.Search.Template.FindName("ClearQuery",w.Search)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Check(w.Rows.Children.Count==2,"clear");w.Order.IsDropDownOpen=true;break;
                        case 3: Check(w.Order.Template.FindName("FrostedMenu",w.Order)!=null,"custom order");w.Order.SelectedIndex=2;w.Order.IsDropDownOpen=false;w.Page(w.Overview,null!);w.Choose(1); break;
                        case 4: Check(w.Chart.Children.Count == 7, "week"); w.Choose(2); break;
                        case 5: Check(w.Chart.Children.Count >= 28, "month"); w.Choose(3); break;
                        case 6: Check(w.Chart.Children.Count == 12, "year"); w.Choose(4); w.Apply(w, null!); break;
                        case 7:
                            Check(w.Chart.Children.Count == 12 && w.catalog.Icon(self) != null, "range + executable icon");
                            w.catalog.Rename("A", "测试应用"); Check(w.catalog.Label("A") == "测试应用", "rename");
                            using (var image = Application.GetResourceStream(new Uri("pack://application:,,,/Hills.jpg")).Stream)
                            using (var saved = File.Create(w.Wallpaper)) image.CopyTo(saved);
                            File.WriteAllLines(w.SettingsPath, ["on", "150"]); w.LoadLook(); Check(w.tint == 150 && w.blur != null, "custom wallpaper");
                            using (var held = File.Open(w.Wallpaper + ".tmp", FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            {
                                w.SaveWallpaper(Photo(w.Wallpaper)); w.LoadLook(); Check(Photo(w.Wallpaper).PixelWidth == 1920 && w.savedUntil > 0, "photo + recording");
                            }
                            w.WindowState = WindowState.Minimized; break;
                        case 8:
                            w.capture.Flush(); Check(OpenNames().Contains(self, StringComparer.OrdinalIgnoreCase), "minimized"); w.Hide(); break;
                        case 9:
                            w.capture.Flush(); Check(!OpenNames().Contains(self, StringComparer.OrdinalIgnoreCase) || System.Diagnostics.Process.GetProcessesByName(self).Length > 1, "tray");
                            w.ShowMenu(w.TrayPage); break;
                        case 10: Check(w.flyout?.IsVisible == true && w.items!.Children.Count >= 6, "custom tray"); w.SettingsPage(); break;
                        case 11: Check(w.previous != null, "tray settings"); w.AppearancePage(); break;
                        case 12: w.OpacityPage(); Check(w.items!.Children.Count == 6, "transparency menu"); w.Dismiss(); w.Open(); w.ShowMenu(w.SettingsPage, w.Overview); break;
                        case 13: Check(w.flyout?.IsVisible == true, "settings popup"); w.InfoPage();w.ConnectPage();w.Dismiss();w.expanded.Add("msedge");w.SetPeriod(0,DateTime.Today.AddDays(-7));break;
                        case 14:
                            Check(w.Rows.Children.Count==2 && w.data.Domains("msedge").Count==1,"expanded browser");
                            for(int i=0;i<80;i++)w.data.Domains("msedge")["test"+i+".example.org"]=1000;
                            w.ListRows();w.Rows.Children.Add(new System.Windows.Controls.Border{Height=2100});w.UpdateLayout();
                            var panel=(System.Windows.Controls.StackPanel)((System.Windows.Controls.Border)w.Rows.Children[1]).Child;
                            foreach(var scroll in new[]{w.Scroller,panel.Children.OfType<System.Windows.Controls.ScrollViewer>().Single()}){
                                var rail=(System.Windows.Controls.Primitives.ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar",scroll);
                                Check(rail.IsVisible && rail.Template.FindName("LeafRail",rail)!=null,"custom rail");
                                var track=(System.Windows.Controls.Primitives.Track)rail.Template.FindName("PART_Track",rail);
                                Check(track.Maximum>0 && track.Thumb.ActualHeight>0,"thumb");
                                scroll.PageDown();w.UpdateLayout();Check(scroll.VerticalOffset>0 && track.Value>0,"scroll sync");
                            }
                            w.ShowMenu(w.NotifyPage); break;
                        case 15:
                            Check(w.flyout?.IsVisible == true && w.items!.Children.Count >= 5, "notification page");
                            w.ShowMenu(w.BackupPage); break;
                        case 16:
                            Check(w.flyout?.IsVisible == true && w.items!.Children.Count >= 11, "backup and export page");
                            timer.Stop(); w.Stop(); app.Shutdown(); break;
                    }
                }; timer.Start(); app.Run();
            }
            catch (Exception ex) { File.WriteAllText("smoke-error.txt", ex.ToString()); Environment.ExitCode = 1; }
            finally { if (Path.GetFullPath(folder) == folder && Path.GetFileName(folder).StartsWith("TimeLeafSmoke") && Path.GetDirectoryName(folder) == Path.TrimEndingDirectorySeparator(root)) Directory.Delete(folder, true); }
        }
    }
}