using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
namespace TimeLeaf;
internal sealed class SiteState {
    internal record Visit(string Client,string Host,long Start,long Until);
    readonly Dictionary<string,Visit> current=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string,string),long> sequences=new();
    public static bool IsBrowser(string name)=>name.ToLowerInvariant() is "msedge" or "chrome" or "brave" or "vivaldi" or "opera";
    internal Visit? At(string app,long time)=>current.TryGetValue(app,out var v)&&v.Start<=time&&time<v.Until?v:null;
    public void Clear(){current.Clear();sequences.Clear();}
    public void Update(string browser,string domain,string client,long seq,Action flush,Func<long> clock){
        if(!IsBrowser(browser))return;
        var key=(browser,client);if(sequences.TryGetValue(key,out var prev)&&seq<=prev)return;
        if(sequences.Count>=256&&!sequences.ContainsKey(key))sequences.Clear();sequences[key]=seq;
        var old=current.GetValueOrDefault(browser);
        if(domain=="" && old?.Client!=client)return;
        flush();var t=clock();
        if(domain=="")current.Remove(browser);
        else current[browser]=new Visit(client,domain,t,t+TimeSpan.FromSeconds(48).Ticks);
    }
}
public partial class MainWindow {
    readonly SiteState sites=new();
    readonly HashSet<string> expanded=new(StringComparer.OrdinalIgnoreCase);
    DateTime? lastSync;
    void ReceiveSite(string browser,string domain,string client,long seq){
        if(closing || !connections.Browser)return;
        sites.Update(browser,domain,client,seq,capture.Flush,()=>capture.Boundary);
        lastSync=DateTime.Now;
    }
    void BrowserRow(Grid row,string browser,long focused){
        bool open=expanded.Contains(browser);
        var app=(DockPanel)row.Children[0];
        var button=new Button{Content=open?"▾":"▸",FontSize=17,Foreground=Green,Padding=new Thickness(3,0,6,0),ToolTip=open?"折叠网站时长":"展开网站时长"};
        System.Windows.Automation.AutomationProperties.SetName(button,button.ToolTip.ToString());
        app.Children.Insert(0,button);row.Cursor=System.Windows.Input.Cursors.Hand;row.ToolTip="点击查看网站时长 · 右键修改名称";
        void Toggle(){if(!expanded.Remove(browser))expanded.Add(browser);ListRows();}
        button.Click+=(_,_)=>Toggle();row.MouseLeftButtonUp+=(_,e)=>{if(!button.IsMouseOver)Toggle();};
        if(!open)return;
        var box=new StackPanel();var shell=new Border{Background=ColorOf("#7211A381"),CornerRadius=new CornerRadius(12),Margin=new Thickness(4,0,4,8),Padding=new Thickness(16,10,16,10),Child=box};
        shell.Background=ColorOf("#65E0F2EA");Rows.Children.Add(shell);
        var domains=data.Domains(browser);var covered=domains.Values.Sum();
        var header=new DockPanel();var config=new Button{Content="连接扩展  →",Padding=new Thickness(8,4,8,4),Foreground=Green,FontSize=12};config.Click+=(_,_)=>ShowMenu(ConnectPage,config);DockPanel.SetDock(config,Dock.Right);header.Children.Add(config);
        header.Children.Add(new TextBlock{Text=$"网站焦点时长   ·   {domains.Count} 个域名   /   已归属 {Duration(covered)}",Foreground=Green,VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.DemiBold});box.Children.Add(header);
        if(domains.Count==0)box.Children.Add(new TextBlock{Text="此时段没有网站记录。请配对扩展后，在前台浏览普通网页。",Foreground=Muted,Margin=new Thickness(0,8,0,4)});
        var list=new StackPanel();box.Children.Add(new ScrollViewer{MaxHeight=240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=list});
        foreach(var p in domains.OrderByDescending(p=>p.Value).Append(new KeyValuePair<string,long>("其他 / 未同步",Math.Max(0,focused-covered)))){
            if(p.Value<=0 || domains.Count==0)continue;
            double fraction=(double)p.Value/Math.Max(1,focused);
            var line=new Grid{Height=34,ToolTip=p.Key};foreach(var weight in new[]{42,18,28,12})line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(weight,GridUnitType.Star)});
            Cell(line,0,p.Key,Ink,13);Cell(line,1,Duration(p.Value),Green,13);Cell(line,3,$"{fraction:0.#%}",Muted,13);
            var chart=new Grid{Margin=new Thickness(0,0,18,0),Height=6};chart.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(fraction,GridUnitType.Star)});chart.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Max(0,1-fraction),GridUnitType.Star)});
            chart.Children.Add(new Border{CornerRadius=new CornerRadius(3),Background=p.Key=="其他 / 未同步"?Gold:Teal});Grid.SetColumn(chart,2);line.Children.Add(chart);list.Children.Add(line);
        }
    }
}