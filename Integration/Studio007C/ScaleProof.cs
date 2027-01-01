// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]
    private struct TestRect {internal int X,Y,Right,Bottom;}
    [DllImport("user32.dll",EntryPoint="SendMessageW")]private static extern nint NotifyDpi(nint handle,uint message,nint dpi,ref TestRect rect);
    private async Task ScaleProof(Func<string,Task> shot,Action<string,object> save){
        WindowState=WindowState.Normal;await Task.Delay(500);
        var hwnd=this.TryGetPlatformHandle()!.Handle;
        int original=(int)Math.Round(RenderScaling*96);
        void Change(int width,int height,int dpi){
            var bounds=new TestRect{X=0,Y=0,Right=width,Bottom=height};
            NotifyDpi(hwnd,0x02E0,(nint)(dpi+(dpi<<16)),ref bounds);
        }
        try{
            foreach(var size in new[]{(1920,1080),(2560,1440),(3440,1440)}){
                foreach(int dpi in new[]{96,120,144}){
                    var name="ecran-"+size.Item1+"-"+dpi;
                    Change(size.Item1,size.Item2,dpi);
                    await Task.Delay(420);
                    _studio007!.Host.Resize();
                    await shot(name);
                    save(name,new{Bounds.Width,Bounds.Height,RenderScaling,physicalWidth=Bounds.Width*RenderScaling,physicalHeight=Bounds.Height*RenderScaling,view=_studio007.Host.Bounds.Width,uv=CanvasViewport.Bounds.Width});
                }
            }
        }finally{Change(1920,1080,original);}
    }
}
