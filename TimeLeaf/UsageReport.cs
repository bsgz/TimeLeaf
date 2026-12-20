using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
namespace TimeLeaf;
internal static class UsageReport {
    public static object Read(DateTime from,DateTime to)=>From(AppPaths.UsageRoots,from,to);
    public static object From(IEnumerable<string> roots,DateTime from,DateTime to){
        var sum=new Totals();
        foreach(var root in roots)sum.Merge(new Journal(root).Query(from,to,[from,to],[new Totals()],false));
        static double Seconds(long ticks)=>Math.Round(TimeSpan.FromTicks(ticks).TotalSeconds,3);
        return new {from,to,timeZone=TimeZoneInfo.Local.Id,recordedSeconds=Seconds(sum.Active),desktopSeconds=Seconds(sum.Desk),focusSeconds=Seconds(sum.Active-sum.Desk),legacySeconds=Seconds(sum.Legacy),
            apps=sum.Run.Keys.Union(sum.Focus.Keys,StringComparer.OrdinalIgnoreCase).OrderByDescending(id=>sum.Focus.GetValueOrDefault(id)).Select(id=>{
                long opened=sum.Run.GetValueOrDefault(id),focused=sum.WindowFocus.GetValueOrDefault(id);
                return new {id,focusSeconds=Seconds(sum.Focus.GetValueOrDefault(id)),openSeconds=Seconds(opened),windowFocusSeconds=Seconds(focused),backgroundSeconds=Seconds(opened-focused),focusRatio=opened==0?(double?)null:Math.Round((double)focused/opened,6),sites=sum.Domains(id).OrderByDescending(x=>x.Value).Select(x=>new{host=x.Key,seconds=Seconds(x.Value)}).ToArray()};
            }).ToArray()};
    }
}