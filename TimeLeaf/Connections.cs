using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text.Json;
using System.Security.Cryptography;
using System.Threading.Tasks;
namespace TimeLeaf;
public partial class MainWindow {
    const string ConfigFile="connections.dat";
    static string Token()=>Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+','-').Replace('/','_');
    sealed record OptionsState(bool Browser,bool Api,string ReadKey,string WriteKey,string Ip="",string Pfx="",string Password="");
    OptionsState connections=new(false,false,Token(),Token());
    IntegrationHost? host;
    bool changing;
    string? connectionError;
    void LoadConnections(){
        capture.ResetSites+=sites.Clear;
        try{
            string path=storage.Latest(ConfigFile);if(!File.Exists(path))return;
            var raw=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
            var saved=JsonSerializer.Deserialize<OptionsState>(raw);if(saved!=null)ApplyConnections(saved,false);
        }catch(Exception){connectionError="连接配置无法读取，请重新开启并配对。";}
    }
    async void ApplyConnections(OptionsState next,bool user=true){
        if(changing)return;changing=true;connectionError=null;
        capture.Flush();sites.Clear();lastSync=null;
        var old=host;host=null;
        try{
            if(old!=null)await Task.Run(old.Dispose);
            if(closing)return;
            connections=next;
            if(user)storage.Replace(ConfigFile,ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(next),null,DataProtectionScope.CurrentUser));
            if(next.Api||next.Browser){
                IntegrationHost? candidate=null;
                candidate=new(UsageReport.Read,(b,d,c,s)=>Dispatcher.BeginInvoke(()=>{if(host==candidate)ReceiveSite(b,d,c,s);}));
                host=candidate;
                await Task.Run(()=>candidate.StartAsync(next.Api,next.Browser,next.ReadKey,next.WriteKey,next.Ip,next.Pfx,next.Password));
            }
        }catch(Exception ex){host?.Dispose();host=null;connectionError="未启动："+ex.GetBaseException().Message;}
        finally{changing=false;if(user && items!=null && !closing)ConnectPage();}
    }
    void ConnectPage(){
        Header("浏览器与接口",SettingsPage);
        if(changing){Note("正在更新本机连接…");return;}
        if(connectionError!=null){Note(connectionError);Item("\uE72C","重试连接",()=>ApplyConnections(connections),true);}
        Item("\uE774","浏览器同步",()=>ApplyConnections(connections with{Browser=!connections.Browser}),true,check:connections.Browser);
        if(connections.Browser){Item("\uE8C8","复制扩展配对码",()=>CopyValue(connections.WriteKey,"配对码"),true);Note(lastSync==null?"等待扩展连接。仅记录前台网页域名。":$"上次同步  {lastSync:HH:mm:ss}");}
        Rule();Item("\uE943","只读 API",()=>ApplyConnections(connections with{Api=!connections.Api,Ip="",Pfx="",Password=""}),true,check:connections.Api);
        if(connections.Api){Item("\uE8C8","复制只读令牌",()=>CopyValue(connections.ReadKey,"令牌"),true);Item("\uE839","远程 HTTPS",RemotePanel,false,connections.Ip==""?"未启用":connections.Ip);}
        Item("\uE943","复制 MCP 配置",()=>CopyValue(JsonSerializer.Serialize(new {mcpServers=new {timeleaf=new {command=Path.Combine(AppContext.BaseDirectory,"TimeLeaf.Mcp.exe"),args=Array.Empty<string>()}}}),"MCP 配置"),true);
        if(connections.Api||connections.Browser)Item("\uE72C","重置配对码和令牌",()=>{Header("重置授权？",ConnectPage);Note("所有已配对的浏览器及 API 客户端都需要重新连接。历史不受影响。");Item("\uE72C","重置授权",()=>ApplyConnections(connections with{ReadKey=Token(),WriteKey=Token()}),true);},true);
    }
    void RemotePanel(){
        if(!IsVisible)Open();
        var layout=new StackPanel{Margin=new Thickness(24)};
        var dialog=new Window{Title="时叶 · 远程只读查询",Owner=this,Width=510,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,Background=ColorOf("#F4FAF7"),FontFamily=FontFamily,FontSize=14,Content=layout,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        dialog.Resources["Motion"]=Resources["Motion"];dialog.Resources[typeof(Button)]=FindResource(typeof(Button));
        void Label(string s)=>layout.Children.Add(new TextBlock{Text=s,Foreground=Muted,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,6)});
        Label("仅向可信局域网开放 HTTPS 47832。客户端可查询应用和网站记录。请使用包含本机 IP 的可信服务器证书，时叶不会自动修改防火墙。");
        Label("本机局域网 IPv4 地址");var ip=new TextBox{Text=connections.Ip,Padding=new Thickness(8)};layout.Children.Add(ip);
        Label("服务器证书（PFX）");var line=new DockPanel();var browse=new Button{Content="浏览"};DockPanel.SetDock(browse,Dock.Right);line.Children.Add(browse);var pfx=new TextBox{Text=connections.Pfx,Padding=new Thickness(8)};line.Children.Add(pfx);layout.Children.Add(line);
        browse.Click+=(_,_)=>{var picker=new Microsoft.Win32.OpenFileDialog{Filter="服务器证书|*.pfx;*.p12"};if(picker.ShowDialog(dialog)==true)pfx.Text=picker.FileName;};
        Label("证书密码 · 配置由 Windows 当前用户加密保存");var password=new PasswordBox{Padding=new Thickness(8)};layout.Children.Add(password);
        var actions=new DockPanel{Margin=new Thickness(0,24,0,0)};var save=new Button{Content="启用 HTTPS",Background=Green,Foreground=Brushes.White};var off=new Button{Content="关闭远程访问"};DockPanel.SetDock(save,Dock.Right);actions.Children.Add(save);actions.Children.Add(off);layout.Children.Add(actions);
        OptionsState? next=null;off.Click+=(_,_)=>{next=connections with{Ip="",Pfx="",Password=""};dialog.Close();};
        save.Click+=(_,_)=>{if(string.IsNullOrWhiteSpace(ip.Text)||string.IsNullOrWhiteSpace(pfx.Text)){MessageBox.Show(dialog,"请填写本机地址并选择证书。");return;}next=connections with{Ip=ip.Text.Trim(),Pfx=pfx.Text.Trim(),Password=password.Password};dialog.Close();};
        dialog.ShowDialog();if(next!=null){ShowMenu(ConnectPage,Status);ApplyConnections(next);}
    }
}