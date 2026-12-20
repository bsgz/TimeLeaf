#if MENUTEST
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using System.Net.Http.Headers;
using System.IO;
using System.Windows;
namespace TimeLeaf;
public partial class MainWindow {
    static async Task TestConnections(string folder){
        static void Assert(bool value,string msg){if(!value)throw new Exception(msg);}
        var day=DateTime.Today.AddDays(-7);var t=day.ToUniversalTime().Ticks;
        var j=new Journal(folder);var sites=new SiteState();var read=Token();var write=Token();
        using var api=new IntegrationHost((a,b)=>UsageReport.From([folder],a,b),(b,d,c,s)=>sites.Update(b,d,c,s,()=>{},()=>t));
        await api.StartAsync(true,true,read,write,"","","");
        using var http=new HttpClient(new HttpClientHandler{UseProxy=false}){BaseAddress=new Uri($"http://127.0.0.1:{IntegrationHost.LocalPort}/")};
        var url=$"v1/usage?from={day:yyyy-MM-dd}&to={day.AddDays(1):yyyy-MM-dd}";
        Assert((int)(await http.GetAsync(url)).StatusCode==401,"require query token");
        http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",write);
        Assert((int)(await http.GetAsync(url)).StatusCode==401,"split keys");
        async Task<int> Send(string domain,long seq,string client="test")=> (int)(await http.PostAsJsonAsync("v1/browser",new{host=domain,client,seq,browser="msedge"})).StatusCode;
        Assert(await Send("example.org",1)==200,"extension");Assert(await Send("example.com",1)==409,"duplicate");Assert(await Send("https://example.org/path",2)==400,"no URLs");
        Assert(await Send("",1,"other")==200 && sites.At("msedge",t)?.Host=="example.org","profile isolation");
        Assert(sites.At("chrome",t)==null && sites.At("msedge",t+TimeSpan.FromSeconds(49).Ticks)==null,"expire");
        j.Save(t,t+TimeSpan.FromSeconds(20).Ticks,"msedge",["msedge"],sites.At("msedge",t)!.Host);
        var sum=j.Query(day.AddSeconds(8),day.AddDays(1),[day,day.AddDays(1)],[new()]);Assert(sum.Domains("msedge")["example.org"]==TimeSpan.FromSeconds(12).Ticks,"site clipping");
        http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",read);
        var content=await http.GetStringAsync(url);Assert(content.Contains("example.org")&&content.Contains("\"seconds\":20"),"usage JSON");
        Assert(await Send("example.org",3)==401,"read only");
    }
}
#endif