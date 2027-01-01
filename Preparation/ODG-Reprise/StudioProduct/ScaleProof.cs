// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using System;
using System.Linq;
using Avalonia.Styling;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]
    private struct TestRect {internal int X,Y,Right,Bottom;}
    [DllImport("user32.dll",EntryPoint="SendMessageW")]private static extern nint NotifyDpi(nint handle,uint message,nint dpi,ref TestRect rect);
    private async Task ScaleProof(Func<string,Task> shot,Action<string,object> save){
        DesktopFrame.WindowState=WindowState.Normal;await Task.Delay(500);
        var hwnd=DesktopFrame.TryGetPlatformHandle()!.Handle;
        int original=(int)Math.Round(RenderScaling*96);
        void Change(int width,int height,int dpi){
            var bounds=new TestRect{X=0,Y=0,Right=width,Bottom=height};
            NotifyDpi(hwnd,0x02E0,(nint)(dpi+(dpi<<16)),ref bounds);
        }
        try{
            if(Environment.GetEnvironmentVariable("ODL_SCREEN_PROBE")=="1"){
                foreach(var (w,h,dpi) in new[]{(1920,1080,96),(2560,1600,144),(3440,1440,96)}){
                    var screen=Screens.All.OrderBy(s=>Math.Abs(s.Bounds.Width-w)+Math.Abs(s.Bounds.Height-h))
                        .FirstOrDefault(s=>s.Bounds.Width>=w && s.Bounds.Height>=h);
                    bool virtualSize=screen==null;
                    screen??=Screens.Primary!;
                    var b=screen.Bounds;
                    DesktopFrame.Position=b.Position;
                    await Task.Delay(350);
                    var bounds=new TestRect{X=b.X,Y=b.Y,Right=b.X+w,Bottom=b.Y+h};
                    NotifyDpi(hwnd,0x02E0,(nint)(dpi+(dpi<<16)),ref bounds);
                    await Task.Delay(350);
                    _studio007!.Host.Resize();
                    if(Math.Abs(RenderScaling*96-dpi)>.01 || CanvasViewport.Bounds.Width<=0 || _studio007.Host.Bounds.Width<=0)
                        throw new InvalidOperationException($"Disposition {w} × {h}, échelle obtenue {RenderScaling}");
                    foreach(var theme in new[]{ThemeVariant.Light,ThemeVariant.Dark,App.SportTheme}){
                        RequestedThemeVariant=theme;
                        var name="audi-"+w+"-"+theme.Key;
                        if(virtualSize)await Task.Delay(350);
                        else await shot(name);
                        save(name,new{virtualSize,Bounds.Width,Bounds.Height,RenderScaling,monitor=screen.Bounds.ToString(),screen.Scaling,
                            view=_studio007.Host.Bounds.Width,uv=CanvasViewport.Bounds.Width});
                    }
                }
                return;
            }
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
