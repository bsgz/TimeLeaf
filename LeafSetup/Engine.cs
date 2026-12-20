using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;
using Microsoft.Win32;
[assembly: AssemblyVersion("3.3.2.0")]
[assembly: AssemblyProduct("时叶 TimeLeaf")]
static class Engine {
    const string uninstall=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";
    const string key=uninstall+"TimeLeaf.Desktop";
    const string legacy="{CF662708-F08A-4AAA-AC0F-9F4F7B99B9EC}";
    const string startup=@"Software\Microsoft\Windows\CurrentVersion\Run";
    public static string DefaultDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"TimeLeaf");
    public static string Installed {get {return (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+key,"InstallLocation",null);}}
    public static bool Legacy {get {return (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+uninstall+legacy,"DisplayName",null)=="时叶 TimeLeaf";}}
    public static Stream Resource(string name){return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);}
    static string App(string dir){return Path.Combine(dir,"TimeLeaf.exe");}
    static string Start(string dir){return Path.Combine(dir,"TimeLeaf.Start.exe");}
    static string Uninstaller(string dir){return Path.Combine(dir,"Uninstall.exe");}
    static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    public static string Destination(string path){
        path=path.Trim().Trim('"');
        if(path.Length<3 || path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0 || path.Contains("..") || path.Length>165)throw new IOException("请选择本地磁盘上的完整安装路径，长度不超过 165 个字符。");
        path=Path.GetFullPath(path).TrimEnd('\\');
        if(!Same(Path.GetFileName(path),"TimeLeaf"))path=Path.Combine(path+"\\","TimeLeaf");
        var drive=new DriveInfo(Path.GetPathRoot(path));
        if(drive.DriveType!=DriveType.Fixed || drive.DriveFormat!="NTFS")throw new IOException("请选择本地 NTFS 磁盘，以保护管理员程序目录。");
        for(var cur=new DirectoryInfo(path);cur!=null;cur=cur.Parent)if(cur.Exists && (cur.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("安装路径不能包含链接或目录联接。");
        return path;
    }
    static void EnsureClosed(){
        if(Process.GetProcessesByName("TimeLeaf").Length!=0)throw new IOException("时叶仍在运行。请右键托盘图标，选择「退出并停止记录」，再重试。关闭主窗口不会退出。");
    }
    public static void RemoveLegacy(){
        EnsureClosed();
        if(!Legacy)return;
        using(var p=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),"/x "+legacy+" /qn /norestart"){UseShellExecute=false})){
            p.WaitForExit();if(p.ExitCode!=0 && p.ExitCode!=1605 && p.ExitCode!=3010)throw new IOException("旧版卸载失败（"+p.ExitCode+"），请先在系统中卸载时叶 3.0.1。");
        }
        if(Legacy)throw new IOException("旧版卸载尚未完成，请重启后重试。");
    }
    static void SecureFolder(string dest){
        var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);
        foreach(var id in new[]{WellKnownSidType.LocalSystemSid,WellKnownSidType.BuiltinAdministratorsSid,WellKnownSidType.BuiltinUsersSid}){
            var who=new SecurityIdentifier(id,null);
            acl.AddAccessRule(new FileSystemAccessRule(who,id==WellKnownSidType.BuiltinUsersSid?FileSystemRights.ReadAndExecute:FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        }
        Directory.CreateDirectory(dest,acl);
    }
    static string Safe(string dir,string relative){
        var path=Path.GetFullPath(Path.Combine(dir,relative));
        if(!path.StartsWith(dir+"\\",StringComparison.OrdinalIgnoreCase)||relative.Contains(":")||relative.Contains(".."))throw new IOException("程序包路径无效。");
        return path;
    }
    public static void Extract(string stage,Action<int,string> report){
        using(var zip=new ZipArchive(Resource("Bundle"),ZipArchiveMode.Read)){
            int n=0;
            foreach(var entry in zip.Entries){
                var path=Safe(stage,entry.FullName);Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(var input=entry.Open())using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))input.CopyTo(output);
                if(++n%6==0)report(5+70*n/zip.Entries.Count,"正在解压应用程序");
            }
        }
        foreach(var name in new[]{"TimeLeaf.exe","TimeLeaf.Start.exe","TimeLeaf.dll","TimeLeaf.runtimeconfig.json","Uninstall.exe"})if(!File.Exists(Path.Combine(stage,name)))throw new IOException("安装包不完整，请重新下载。");
    }
    static string LinkPath(Environment.SpecialFolder folder){return Path.Combine(Environment.GetFolderPath(folder),"时叶 TimeLeaf.lnk");}
    static void Link(string dir,Environment.SpecialFolder folder,bool remove){
        string path=LinkPath(folder); if(remove&&!File.Exists(path))return;
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));dynamic link=shell.CreateShortcut(path);
        if(remove){if(Same(link.TargetPath,App(dir)))File.Delete(path);return;}
        link.TargetPath=App(dir);link.WorkingDirectory=dir;link.IconLocation=App(dir)+",0";link.Save();
    }
    static void Startup(string dir,bool remove){
        using(var k=Registry.CurrentUser.OpenSubKey(startup,true)){
            if(k==null)return;var before=(k.GetValue("TimeLeaf") as string??"").Trim('"');
            if(Same(before,Start(dir))||Same(before,Start(DefaultDir))){if(remove)k.DeleteValue("TimeLeaf",false);else k.SetValue("TimeLeaf","\""+Start(dir)+"\"");}
        }
    }
    static void Register(string dir){
        using(var k=Registry.LocalMachine.CreateSubKey(key)){
            k.SetValue("DisplayName","时叶 TimeLeaf");k.SetValue("Publisher","TimeLeaf");k.SetValue("DisplayVersion","3.3.2");k.SetValue("InstallLocation",dir);k.SetValue("DisplayIcon",App(dir));k.SetValue("UninstallString","\""+Uninstaller(dir)+"\"");k.SetValue("NoModify",1);k.SetValue("NoRepair",1);
        }
        Link(dir,Environment.SpecialFolder.CommonPrograms,false);Link(dir,Environment.SpecialFolder.CommonDesktopDirectory,false);Startup(dir,false);
    }
    static void VerifyInstalled(string dir,string resource){
        var expected=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase){Uninstaller(dir)};
        using(var r=new StreamReader(Resource(resource))){string line;while((line=r.ReadLine())!=null)expected.Add(Safe(dir,line));}
        var todo=new System.Collections.Generic.Stack<string>();todo.Push(dir);
        while(todo.Count>0)foreach(var file in Directory.EnumerateFileSystemEntries(todo.Pop())){
            var attr=File.GetAttributes(file);
            if((attr&FileAttributes.ReparsePoint)!=0)throw new IOException("程序目录中含链接，请先移出再升级。");
            if((attr&FileAttributes.Directory)!=0)todo.Push(file);
            else if(!expected.Contains(file)&&!(Path.GetFileName(file).Equals("Portable.txt",StringComparison.OrdinalIgnoreCase)&&Path.GetDirectoryName(file).Equals(dir,StringComparison.OrdinalIgnoreCase)))throw new IOException("发现非程序文件，请先移出安装目录："+Path.GetFileName(file));
        }
    }
#if NO_RUNTIME
    static void RequireRuntimes(){
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"dotnet","shared");
        string[] ids={"Microsoft.NETCore.App","Microsoft.WindowsDesktop.App","Microsoft.AspNetCore.App"};
        string[] names={".NET 9 运行时",".NET 9 Desktop Runtime","ASP.NET Core Runtime 9"};
        var missing=new System.Collections.Generic.List<string>();
        for(int i=0;i<ids.Length;i++){
            var path=Path.Combine(root,ids[i]);bool found=false;
            if(Directory.Exists(path))foreach(var version in Directory.EnumerateDirectories(path)){
                var name=Path.GetFileName(version);if(name=="9"||name.StartsWith("9.")){found=true;break;}
            }
            if(!found)missing.Add(names[i]);
        }
        if(missing.Count>0)throw new IOException("此精简安装包不包含运行环境。请先安装以下组件（x64）后重试："+string.Join("、",missing.ToArray())+"。");
    }
#endif
    public static void Install(string dir,Action<int,string> report){
        EnsureClosed();dir=Destination(dir);
#if NO_RUNTIME
        RequireRuntimes();
#endif
        bool upgrade=Installed!=null;
        if(upgrade&&!Same(Installed,dir))throw new IOException("覆盖升级请保留原安装位置。如需迁移，请先卸载程序，记录会保留。");
#if NO_RUNTIME
        if(upgrade&&File.Exists(Path.Combine(dir,"coreclr.dll")))throw new IOException("检测到已安装内置运行环境版本。请先卸载当前时叶，再安装此精简版；统计记录和自定义设置会保留。");
#endif
        if(upgrade){
            string version=(string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+key,"DisplayVersion",null);
            if(version!="3.1.0"&&version!="3.2.0"&&version!="3.2.1"&&version!="3.2.2"&&version!="3.3.0"&&version!="3.3.1"&&version!="3.3.2")throw new IOException("无法覆盖未知版本，请先卸载后安装。");
            VerifyInstalled(dir,version=="3.1.0"?"OldFiles":"Inventory");
        }
        if(!upgrade&&Directory.Exists(dir)&&Directory.EnumerateFileSystemEntries(dir).Any() && !(Legacy&&Same(dir,DefaultDir)))throw new IOException("目录不是空的。请另选位置，安装器不会覆盖已有文件。");
#if NO_RUNTIME
        if(new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace<120L*1024*1024)throw new IOException("可用空间不足，请至少预留 120 MB。");
#else
        if(new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace<350L*1024*1024)throw new IOException("可用空间不足，请至少预留 350 MB。");
#endif
        var parent=Path.GetDirectoryName(dir);Directory.CreateDirectory(parent);
        string stage=Path.Combine(parent,".TimeLeaf-"+Guid.NewGuid().ToString("N"));SecureFolder(stage);
        try{
            Extract(stage,report);EnsureClosed();if(Legacy){report(78,"正在移除旧版 3.0.1，保留个人记录");RemoveLegacy();}
            report(88,"正在创建快捷方式与卸载入口");
            if(upgrade){
                var backup=Path.Combine(parent,".TimeLeaf-backup-"+Guid.NewGuid().ToString("N"));
                string previous=(string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+key,"DisplayVersion",null);
                Directory.Move(dir,backup);
                try{Directory.Move(stage,dir);Register(dir);}
                catch{if(Directory.Exists(dir))Directory.Move(dir,stage);Directory.Move(backup,dir);Registry.SetValue(@"HKEY_LOCAL_MACHINE\"+key,"DisplayVersion",previous);throw;}
                try{VerifyInstalled(backup,previous=="3.1.0"?"OldFiles":"Inventory");if(Path.GetDirectoryName(backup)==parent && Path.GetFileName(backup).StartsWith(".TimeLeaf-backup-"))Directory.Delete(backup,true);}catch(IOException){}catch(UnauthorizedAccessException){}
                report(100,"升级完成");return;
            }
            if(Directory.Exists(dir)){
                if(!Same(Destination(dir),dir)||Directory.EnumerateFileSystemEntries(dir).Any())throw new IOException("目标目录仍有文件，请选择新的位置。");
                Directory.Delete(dir,false);
            }
            Directory.Move(stage,dir);
            try{Register(dir);}catch{try{Link(dir,Environment.SpecialFolder.CommonPrograms,true);Link(dir,Environment.SpecialFolder.CommonDesktopDirectory,true);Registry.LocalMachine.DeleteSubKey(key,false);Directory.Move(dir,stage);}catch{}throw;}
        }finally{if(Directory.Exists(stage)&&Path.GetDirectoryName(stage)==parent&&Path.GetFileName(stage).StartsWith(".TimeLeaf-"))Directory.Delete(stage,true);}
        report(100,"安装完成");
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool MoveFileEx(string oldPath,string newPath,int flags);
    public static void RemoveFiles(string dir){
        using(var reader=new StreamReader(Resource("Inventory"))){string relative;
            while((relative=reader.ReadLine())!=null){var file=Safe(dir,relative);if(Same(file,Uninstaller(dir)))continue;
                var parent=new DirectoryInfo(Path.GetDirectoryName(file));
                for(var cur=parent;cur!=null;cur=cur.Parent){if(cur.Exists && (cur.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("检测到目录链接，已停止移除。");if(Same(cur.FullName,dir))break;}
                if(File.Exists(file))File.Delete(file);
                if(!Same(parent.FullName,dir)&&parent.Exists&&!parent.EnumerateFileSystemInfos().Any())parent.Delete();
            }
        }
    }
    public static void Uninstall(string dir,Action<int,string> report){
        EnsureClosed();if(!Same(dir,Installed)||!Same(Destination(dir),dir)||!Same(Uninstaller(dir),Assembly.GetExecutingAssembly().Location))throw new IOException("安装路径与登记信息不一致，未删除任何文件。");
        report(20,"正在移除时叶，保留个人记录");RemoveFiles(dir);
        Link(dir,Environment.SpecialFolder.CommonPrograms,true);Link(dir,Environment.SpecialFolder.CommonDesktopDirectory,true);Startup(dir,true);
        Registry.LocalMachine.DeleteSubKey(key,false);
        MoveFileEx(Uninstaller(dir),null,4);MoveFileEx(dir,null,4);report(100,"已卸载");
    }
}
