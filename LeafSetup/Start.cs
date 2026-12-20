using System;
using System.Diagnostics;
using System.IO;
class StartTimeLeaf {
    [STAThread] static void Main(){
        string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"TimeLeaf.exe");
        if(!File.Exists(path))return;
        try{Process.Start(new ProcessStartInfo(path,"--tray"){UseShellExecute=true,Verb="runas",WorkingDirectory=Path.GetDirectoryName(path)});}
        catch(System.ComponentModel.Win32Exception){/* User declined UAC or Windows blocked launch. */}
    }
}