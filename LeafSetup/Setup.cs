using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Diagnostics;
using System.Reflection;
class Setup{
    Window win;string dir;bool busy,done;
#if REMOVE
    static readonly bool removing=true;
#else
    static readonly bool removing=false;
#endif
    T Get<T>(string id) where T:FrameworkElement{return (T)win.FindName(id);}
    void Text(string id,string val){Get<TextBlock>(id).Text=val;}
    void Visible(string id,bool yes){Get<FrameworkElement>(id).Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
    void Animate(){if(SystemParameters.ClientAreaAnimation)Get<StackPanel>("Page").BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.2,1,TimeSpan.FromMilliseconds(260)));}
    void Picture(string name){var img=new BitmapImage();img.BeginInit();img.StreamSource=Engine.Resource(name);img.CacheOption=BitmapCacheOption.OnLoad;img.EndInit();Get<Image>(name).Source=img;}
    void Progress(int percent,string text){win.Dispatcher.Invoke(new Action(()=>{Text("Step",text);Get<Border>("Fill").BeginAnimation(FrameworkElement.WidthProperty,new DoubleAnimation(432*percent/100d,TimeSpan.FromMilliseconds(160)));}));}
    void Browse(){
        using(var picker=new System.Windows.Forms.FolderBrowserDialog()){
            picker.Description="选择安装位置，将自动创建 TimeLeaf 子目录";picker.ShowNewFolderButton=true;
            var box=Get<TextBox>("PathBox");if(Directory.Exists(box.Text))picker.SelectedPath=box.Text;
            if(picker.ShowDialog()==System.Windows.Forms.DialogResult.OK)try{box.Text=Engine.Destination(picker.SelectedPath);Text("Feedback","");}catch(Exception e){Text("Feedback",e.Message);}
        }
    }
    async void Next(){
        if(busy)return;
        if(done){
            try{if(!removing && Get<CheckBox>("Launch").IsChecked==true)Process.Start(new ProcessStartInfo(Path.Combine(dir,"TimeLeaf.exe")){WorkingDirectory=dir,UseShellExecute=true});win.Close();}
            catch(Exception ex){Text("Feedback",ex.Message);}return;
        }
        try{
            Visible("LegacyOnly",false);if(!removing){dir=Engine.Destination(Get<TextBox>("PathBox").Text);Get<TextBox>("PathBox").Text=dir;}
            busy=true;Text("Feedback","");Visible("Location",false);Visible("Progress",true);Get<Button>("Next").IsEnabled=false;Visible("Cancel",false);Visible("CloseBtn",false);Animate();
            await Task.Run(()=>{if(removing)Engine.Uninstall(dir,Progress);else Engine.Install(dir,Progress);});
            done=true;Visible("Progress",false);Visible("Launch",!removing);Text("Heading",removing?"已卸载时叶":"安装完成");
            Text("Lead",removing?"统计记录与背景已保留。卸载器将在下次重启后清理。":"时叶已安装到 "+dir+"。可从桌面或开始菜单打开。");
            Get<Button>("Next").Content="完成";Animate();
        }catch(Exception ex){Visible("LegacyOnly",!removing&&Engine.Legacy);Visible("Location",!removing);Visible("Progress",false);Visible("Cancel",true);Text("Feedback",ex.Message);Get<Button>("Next").Content="重试";}
        finally{busy=false;Get<Button>("Next").IsEnabled=true;Visible("CloseBtn",true);}
    }
    async void LegacyOnly(){
        if(busy)return;busy=true;Visible("LegacyOnly",false);Visible("Location",false);Visible("Cancel",false);Visible("Progress",true);Visible("CloseBtn",false);Get<Button>("Next").IsEnabled=false;
        try{
            Text("Feedback","");Progress(30,"正在卸载时叶 3.0.1");await Task.Run(()=>Engine.RemoveLegacy());
            Text("Lead","旧版已卸载，个人记录已保留。你可以关闭此窗口，或继续安装新版。");Get<Button>("Cancel").Content="关闭";
        }catch(Exception ex){Text("Feedback",ex.Message);Visible("LegacyOnly",Engine.Legacy);}
        finally{busy=false;Visible("Location",true);Visible("Cancel",true);Visible("Progress",false);Visible("CloseBtn",true);Get<Button>("Next").IsEnabled=true;}
    }
    void Init(){
        using(var stream=Engine.Resource("Layout"))win=(Window)XamlReader.Load(stream);
        Picture("Scape");Picture("Mark");
        dir=removing?Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location):Engine.DefaultDir;
        Get<TextBox>("PathBox").Text=dir;
        if(removing){win.Title="时叶 · 卸载";Text("Heading","卸载时叶？");Text("Lead","将移除程序和快捷方式，保留统计数据、应用名称和自定义背景。请先从托盘退出时叶。\n\n"+dir);Visible("Location",false);Get<Button>("Next").Content="确认卸载";}
        else if(Engine.Installed!=null){dir=Engine.Installed;Get<TextBox>("PathBox").Text=dir;Get<TextBox>("PathBox").IsReadOnly=true;Visible("Browse",false);Text("Heading","升级时叶");Text("Lead","请先从托盘退出时叶。原有统计、个性化设置和背景均会保留。");Text("Tip","新增使用时长通知、自动加密备份、跨设备备份、明文统计导出与便携版。");Get<Button>("Next").Content="开始升级   →";}
        else if(Engine.Legacy){Text("Lead","安装时将卸载 3.0.1，保留统计与背景。请先从托盘退出旧版。");Visible("LegacyOnly",true);Get<Button>("LegacyOnly").Click+=(_,e)=>LegacyOnly();}
        Get<Button>("Cancel").Click+=(_,e)=>win.Close();Get<Button>("CloseBtn").Click+=(_,e)=>win.Close();Get<Button>("Browse").Click+=(_,e)=>Browse();Get<Button>("Next").Click+=(_,e)=>Next();
        win.MouseLeftButtonDown+=(_,e)=>{if(e.GetPosition(win).Y<66 && e.LeftButton==System.Windows.Input.MouseButtonState.Pressed)win.DragMove();};
        win.Closing+=(_,e)=>{if(busy)e.Cancel=true;};win.Loaded+=(_,e)=>Animate();
    }
    [STAThread]static int Main(){
        try{
            var app=new Application();var wizard=new Setup();wizard.Init();
#if PROBE
            var stage=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"probe-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stage);
            if(Engine.Destination(@"C:\Program Files")!=@"C:\Program Files\TimeLeaf")throw new Exception("invalid destination");
            wizard.win.Show();wizard.win.UpdateLayout();
            if(!removing){Engine.Extract(stage,wizard.Progress);var keep=Path.Combine(stage,"keep.txt");File.WriteAllText(keep,"keep");Engine.RemoveFiles(stage);if(!File.Exists(keep)||File.Exists(Path.Combine(stage,"TimeLeaf.exe")))throw new Exception("inventory failure");}
            wizard.win.Close();if(Path.GetDirectoryName(stage)==AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')&&Path.GetFileName(stage).StartsWith("probe-"))Directory.Delete(stage,true);return 0;
#else
            return app.Run(wizard.win);
#endif
        }catch(Exception ex){
#if PROBE
            File.WriteAllText("probe-error.txt",ex.ToString());
#else
            MessageBox.Show(ex.Message,"时叶");
#endif
            return 1;}
    }
}