using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace TimeLeaf;
public record Segment(long A, long B, string Focus, string[]? Apps, bool Windows = false, string? Host = null);
public class Totals
{
    public long Active { get; set; }
    public long Desk { get; set; }
    public Dictionary<string, long> Focus { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public long Legacy { get; set; }
    public Dictionary<string, long> WindowFocus { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> Run { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,Dictionary<string,long>> Sites {get; set;}=new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,long> Domains(string browser){
        if(!Sites.TryGetValue(browser,out var hosts)) Sites[browser]=hosts=new(StringComparer.OrdinalIgnoreCase);
        return hosts;
    }
    static void Add(Dictionary<string, long> d, string key, long ticks) => d[key] = d.GetValueOrDefault(key) + ticks;
    public void Merge(Totals other)
    {
        foreach(var pair in other.Sites)foreach(var site in pair.Value)Add(Domains(pair.Key),site.Key,site.Value);
        Active += other.Active; Desk += other.Desk; Legacy += other.Legacy;
        foreach (var p in other.WindowFocus) Add(WindowFocus, p.Key, p.Value);
        foreach (var p in other.Focus) Add(Focus, p.Key, p.Value);
        foreach (var p in other.Run) Add(Run, p.Key, p.Value);
    }
    public void Count(long t, string focus, string[] apps, bool windows, string? host)
    {
        Active += t;
        if (focus.Length == 0) Desk += t; else Add(Focus, focus, t);
        if(!string.IsNullOrEmpty(host) && focus.Length>0) Add(Domains(focus),host,t);
        if (!windows) { Legacy += t; return; }
        if (focus.Length > 0) Add(WindowFocus, focus, t);
        foreach (var name in apps) Add(Run, name, t);
    }
}
public class Journal(string folder)
{
    string? lastFile; string[]? previous;
    public void ResetCache() { lastFile = null; previous = null; }
    static DateTime Local(long ticks) => new DateTime(ticks, DateTimeKind.Utc).ToLocalTime();
    string PathFor(DateTime date) => Path.Combine(folder, date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".log");
    public void Save(long a, long b, string focus, string[] apps,string? host=null)
    {
        Directory.CreateDirectory(folder);
        while (a < b)
        {
            var day = Local(a).Date; var file = PathFor(day);
            var end = Math.Min(b, day.AddDays(1).ToUniversalTime().Ticks);
            if (end <= a) end = b;
            bool repeat = lastFile == file && previous != null && previous.SequenceEqual(apps) && File.Exists(file);
            var row = JsonSerializer.Serialize(new Segment(a, end, focus, repeat ? null : apps, true, host));
            File.AppendAllText(file, (lastFile == file ? "" : "\n") + row + "\n", Encoding.UTF8);
            lastFile = file; previous = apps.ToArray(); a = end;
        }
    }
    public Totals Query(DateTime from, DateTime to, DateTime[] edges, Totals[] bins,bool writeCache=true)
    {
        long start = from.ToUniversalTime().Ticks, stop = to.ToUniversalTime().Ticks;
        var limits = edges.Select(d => d.ToUniversalTime().Ticks).ToArray();
        var sum = new Totals();
        for (var day = from.Date; day < to && day <= DateTime.Today; day = day.AddDays(1))
        {
            var file = PathFor(day); if (!File.Exists(file)) continue;
            var next = day.AddDays(1); var bin = Array.FindLastIndex(edges, x => x <= day);
            bool whole = day >= from && next <= to && bin >= 0 && bin < bins.Length && next <= edges[bin + 1] && day < DateTime.Today;
            var cache = file + ".sites.summary"; var daily = new Totals();
            if (whole && File.Exists(cache) && File.GetLastWriteTimeUtc(cache) > File.GetLastWriteTimeUtc(file))
            {
                try
                {
                    var saved = JsonSerializer.Deserialize<Totals>(File.ReadAllText(cache));
                    if (saved != null) { sum.Merge(saved); bins[bin].Merge(saved); continue; }
                }
                catch (JsonException) { }
            }
            string[]? apps = null;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is string line)
            {
                if (line.Length == 0) continue;
                Segment? s; try { s = JsonSerializer.Deserialize<Segment>(line); } catch (JsonException) { continue; }
                if (s == null) continue;
                apps = s.Apps ?? apps; if (apps == null) continue;
                long a = Math.Max(start, s.A), b = Math.Min(stop, s.B); if (b <= a) continue;
                daily.Count(b - a, s.Focus, apps, s.Windows,s.Host);
                if (!whole)
                {
                    for (int i = 0; i < bins.Length; i++)
                    {
                        long dt = Math.Min(b, limits[i + 1]) - Math.Max(a, limits[i]);
                        if (dt > 0) { bins[i].Active += dt; if (s.Focus.Length == 0) bins[i].Desk += dt; }
                    }
                }
            }
            sum.Merge(daily);
            if (whole) { bins[bin].Merge(daily); try { if(writeCache)File.WriteAllText(cache, JsonSerializer.Serialize(daily)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
        }
        return sum;
    }
}