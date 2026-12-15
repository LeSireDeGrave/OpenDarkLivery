using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Services;
namespace OpenDarkLivery.Candidate.Tests;
class DpiProbe{
[DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr hwnd);
[STAThread]static int Main(string[] args){
 CandidatePaths.UseDataDirectory(args[0]);int count=0;
 Program.BuildAvaloniaApp().AfterSetup(_=>Dispatcher.UIThread.Post(async()=>{
 var life=(IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
 try{var w=(MainWindow)life.MainWindow!;w.WindowState=WindowState.Normal;w.Width=1100;w.Height=730;
var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
await (System.Threading.Tasks.Task)typeof(MainWindow).GetMethod("OpenOdlProjectAsync",flags)!.Invoke(w,new object[]{args[1]})!;

 var unique=new System.Collections.Generic.HashSet<uint>();
 foreach(var screen in w.Screens.All){w.Position=new PixelPoint(screen.WorkingArea.X+16,screen.WorkingArea.Y+16);await System.Threading.Tasks.Task.Delay(700);var dpi=GetDpiForWindow(w.TryGetPlatformHandle()!.Handle);Console.WriteLine($"{screen.DisplayName} {screen.Bounds} hwnd DPI {dpi} Avalonia {w.RenderScaling}");unique.Add(dpi);
var strip=w.FindControl<Grid>("DocumentTabStrip")!;
var scroll=w.FindControl<ScrollViewer>("WorkshopTabScroll")!;
var host=w.FindControl<OpenDarkLivery.Candidate.Views.CanvasViewportControl>("CanvasViewport")!.FindControl<Viewbox>("TemplateOrientationHost")!;
if(!host.IsEffectivelyVisible || scroll.Viewport.Width<40 || !strip.IsEffectivelyVisible)throw new Exception("barre");
using var shot=new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize((int)(w.ClientSize.Width*w.RenderScaling),(int)(w.ClientSize.Height*w.RenderScaling)),new Avalonia.Vector(96*w.RenderScaling,96*w.RenderScaling));shot.Render(w);shot.Save(System.IO.Path.Combine(args[0],"UV-"+dpi+".png"),Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);}count=unique.Count;
 }finally{life.Shutdown();}
 },DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([],ShutdownMode.OnExplicitShutdown);return count>=2?0:2;
}}
