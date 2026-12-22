using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    [DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]private static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")]private static extern bool GetCursorPos(out PixelPoint p);
    [DllImport("user32.dll")]private static extern void mouse_event(uint flags,uint x,uint y,uint data,nuint extra);
    [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]private static extern nint WindowFromPoint(PixelPoint p);
    [DllImport("user32.dll")]private static extern nint GetAncestor(nint h,uint flag);
    [DllImport("user32.dll")]private static extern bool SetForegroundWindow(nint hwnd);
    private async Task DragProof(StudioPane p,int dx,int dy){
        var pt=p.Host.PointToScreen(new Avalonia.Point(p.Location.GetProperty("x").GetDouble()*p.Host.Bounds.Width,p.Location.GetProperty("y").GetDouble()*p.Host.Bounds.Height));
        await DragWindowPoint(pt,dx,dy);
    }
    private async Task DragWindowPoint(PixelPoint pt,int dx,int dy,bool corner=false,Window? target=null){
        var host=target??DesktopFrame;
        var hwnd=host.TryGetPlatformHandle()!.Handle;
        if(!GetCursorPos(out var saved)||GetAsyncKeyState(1)<0)throw new InvalidOperationException("Souris occupée");
        var wasTopmost=host.Topmost;
        host.Topmost=true;
        try{
            host.Activate();SetForegroundWindow(hwnd);await Task.Delay(350);
            if(GetAncestor(WindowFromPoint(pt),2)!=hwnd || !SetCursorPos(pt.X,pt.Y))throw new InvalidOperationException("Fenêtre inactive");
            await Task.Delay(90);
            if(GetAncestor(WindowFromPoint(pt),2)!=hwnd)throw new InvalidOperationException("Fenêtre masquée");
            await Task.Run(async () => {
            mouse_event(2,0,0,0,0);
            try{
                for(int n=1;n<=20;n++){
                    await Task.Delay(20);
                    if(GetForegroundWindow()!=hwnd)throw new InvalidOperationException("Fenêtre inactive");
                    SetCursorPos(pt.X+dx*(corner?Math.Min(20,n*2):n)/20,pt.Y+dy*(corner?Math.Max(0,n*2-20):n)/20);
                }
                await Task.Delay(60);
            }finally{mouse_event(4,0,0,0,0);}
            });
            await Task.Delay(180);
        }finally{SetCursorPos(saved.X,saved.Y);host.Topmost=wasTopmost;}
    }
}
