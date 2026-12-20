using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
namespace TimeLeaf;

// SetClipboardData transfers ownership immediately. Unlike WPF SetText, this
// does not require a second OLE flush after the clipboard has changed hands.
internal static class ClipboardWriter
{
    internal enum Result { Busy, Written, Failed, Cancelled }
    [DllImport("user32.dll")] static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern nint SetClipboardData(uint format,nint data);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("kernel32.dll")] static extern nint GlobalAlloc(uint flags,nuint size);
    [DllImport("kernel32.dll")] static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint handle);
    [DllImport("kernel32.dll")] static extern nint GlobalFree(nint handle);

    static Result Write(nint owner,string text)
    {
        if(owner==0)return Result.Failed;
        const uint GMEM_MOVEABLE=2, CF_UNICODETEXT=13;
        int bytes=checked(text.Length*2);
        nint block=GlobalAlloc(GMEM_MOVEABLE,(nuint)(bytes+2));
        if(block==0)return Result.Failed;
        try{
            var address=GlobalLock(block);
            if(address==0)return Result.Failed;
            try{Marshal.Copy(text.ToCharArray(),0,address,text.Length);Marshal.WriteInt16(address,bytes,0);}
            finally{GlobalUnlock(block);}
            if(!OpenClipboard(owner))return Result.Busy;
            try{
                if(!EmptyClipboard() || SetClipboardData(CF_UNICODETEXT,block)==0)return Result.Failed;
                block=0;
                return Result.Written;
            }finally{CloseClipboard();}
        }finally{if(block!=0)GlobalFree(block);}
    }
    internal static Task<Result> Copy(nint owner,string text,Func<bool> active){
        var initial=GetClipboardSequenceNumber();
        return Retry(()=>Write(owner,text),()=>active() && initial==GetClipboardSequenceNumber());
    }
    internal static async Task<Result> Retry(Func<Result> write,Func<bool> active){
        foreach(int wait in new[]{0,25,50,90,150,250}){
            if(wait>0)await Task.Delay(wait);
            if(!active())return Result.Cancelled;
            var result=write();if(result!=Result.Busy)return result;
        }
        return Result.Busy;
    }
}
public partial class MainWindow {
    int copyRequest;
    TextBlock? copyMessage;
    async void CopyValue(string value,string label){
        var popup=flyout;var list=items;
        if(popup==null||list==null)return;
        int id=++copyRequest;
        if(copyMessage==null||copyMessage.Parent!=list){
            copyMessage=new TextBlock{FontSize=13,Margin=new Thickness(12,6,12,8),TextWrapping=TextWrapping.Wrap};
            list.Children.Add(copyMessage);
        }
        var note=copyMessage;
        bool Current()=>!closing && id==copyRequest && flyout==popup && note.Parent==list && popup.IsVisible;
        note.Text="正在复制…"; note.Foreground=Muted;
        ClipboardWriter.Result result;
        try{result=await ClipboardWriter.Copy(new WindowInteropHelper(popup).Handle,value,Current);}
        catch(ExternalException){result=ClipboardWriter.Result.Failed;}
        if(!Current())return;
        note.Foreground=result==ClipboardWriter.Result.Written?Green:Muted;
        note.Text=result switch{
            ClipboardWriter.Result.Written=>label+"已复制，请只交给可信客户端。",
            ClipboardWriter.Result.Busy=>"剪贴板正被占用，请稍后再试。",
            ClipboardWriter.Result.Cancelled=>"剪贴板已更新，本次复制已取消。",
            _=>"未能写入剪贴板，请重新复制。"
        };
    }
}
