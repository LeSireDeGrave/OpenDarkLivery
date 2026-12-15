// SPDX-License-Identifier: GPL-3.0-or-later
// Native 2D qualification only. No project reference, no writes to the installation.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Runtime.Loader;
using System.Collections.Generic;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Pointer=Avalonia.Input.Pointer;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Point=OpenDarkLivery.Candidate.Core.Point;
using Path=System.IO.Path;
using System.Diagnostics;
using Process=System.Diagnostics.Process;
namespace OpenDarkLivery.Candidate.Tests;
internal static class Entry {
 [STAThread] static int Main(string[] args){
  string root=args[0];
  AssemblyLoadContext.Default.Resolving+=(ctx,n)=>File.Exists(Path.Combine(root,n.Name+".dll"))?ctx.LoadFromAssemblyPath(Path.Combine(root,n.Name+".dll")):null;
  return (int)Assembly.GetExecutingAssembly().GetType("OpenDarkLivery.Candidate.Tests.WorkshopChecks")!.GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[args])!;
 }
}
internal static class WorkshopChecks {
 
 const BindingFlags F=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
 static MainWindow w=null!;
 static string dir="", key="";
 static string FileAt(string name)=>Path.Combine(dir,name);
 static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
 static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
 static void Log(string msg)=>Console.WriteLine(msg);
 internal static int Run(string[] args){
  key=args[2];dir=Directory.CreateDirectory(Path.Combine(args[1],key)).FullName;
  var module=typeof(MainWindow).Module;
  Log(module.FullyQualifiedName+" "+module.ModuleVersionId.ToString("N"));
  Check(Hash(File.ReadAllBytes(module.FullyQualifiedName))==Environment.GetEnvironmentVariable("Q2_SHA"),"module");
  CandidatePaths.UseDataDirectory(FileAt("profile"));int code=1;
  Program.BuildAvaloniaApp().AfterSetup(_=>Dispatcher.UIThread.Post(async ()=>{
   var life=(IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
   try{
    w=(MainWindow)life.MainWindow!;Check(w.TryGetPlatformHandle()!.Handle!=IntPtr.Zero,"HWND");
    w.WindowState=WindowState.Normal;w.Width=1580;w.Height=1020;
    await Execute(args[3],args[4]);code=0;
   }catch(Exception e){Log(e.ToString());}
   finally{life.Shutdown();}
  },DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([],ShutdownMode.OnExplicitShutdown);
  return code;
 }


 static object Field(object o,string name)=>o.GetType().GetField(name,F)!.GetValue(o)!;
 static object Call(MainWindow p,string name,params object?[] args)=>typeof(MainWindow).GetMethod(name,F)!.Invoke(p,args)!;
 static MainWindow Active=>(MainWindow)Field(Field(w,"_workshops"),"Active");
 static Document Doc(MainWindow p)=>(Document)((MainWindowViewModel)Field(p,"_viewModel")).Document;
 static T Find<T>(string name) where T:Control=>Active.FindControl<T>(name)!;
 static void Click(Button b)=>b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
 static async Task Wait(){await Task.Delay(250);Active.UpdateLayout();}
 static void Capture(string name,double scale=1){
    var p=Active;
    using var bitmap=new RenderTargetBitmap(new PixelSize((int)(p.ClientSize.Width*scale),(int)(p.ClientSize.Height*scale)),new Vector(96*scale,96*scale));
    bitmap.Render(p);bitmap.Save(FileAt(name+".png"),PngBitmapEncoderOptions.Default);
 }
 static void Memory(string name){
    using var p=Process.GetCurrentProcess();
    Log($"{name} managed {GC.GetTotalMemory(false)/1048576} private {p.PrivateMemorySize64/1048576} WS {p.WorkingSet64/1048576} MiB");
 }
 static async Task Confirm(string choice){
    var p=Active;
    var operation=(Task)Call(p,"CloseCurrentDocumentAsync");
    await Wait();
    var dialog=p.OwnedWindows.Single(x=>x.Name=="SaveChangesDialog");
    var b=dialog.GetVisualDescendants().OfType<Button>().Single(x=>x.Name=="SaveChanges"+choice);
    Check(b.IsEnabled,choice);Click(b);
    await operation;await Wait();
 }
 static async Task Execute(string source,string unused){
    await Wait();
    string path=FileAt("Endurance.odl");
    File.Copy(source,path,true);
    w.OdlMessageForTests=(t,m)=>throw new Exception(t+" "+m);
    await (Task)Call(w,"OpenOdlProjectAsync",path);await Wait();
    var viewport=Find<CanvasViewportControl>("CanvasViewport");
    Check(Doc(w).Livery!=null,"UV");
    var uv=viewport.FindControl<Viewbox>("TemplateOrientationHost")!;
    var tabs=Find<Grid>("DocumentTabStrip");
    var scroll=Find<ScrollViewer>("WorkshopTabScroll");
    var row=Find<StackPanel>("WorkshopTabs");
    Check(row.Children.Count==1,"one");
    foreach(var (theme,width,scale) in new[]{(ThemeMode.Sport,1580,1.0),(ThemeMode.Light,640,1.25),(ThemeMode.System,3440,1.5)}){
       ((App)Application.Current!).ThemeService.SetMode(theme);
       w.Width=width;w.Height=width==640?700:980;await Wait();await Wait();
       var t=tabs.TranslatePoint(default,w)!.Value;var u=uv.TranslatePoint(default,w)!.Value;
       Log($"{theme} width {w.Bounds.Width} tabs {t} {tabs.Bounds} scroll {scroll.Viewport.Width} uv {u} {uv.Bounds} scaling {w.RenderScaling}");
       Capture(theme.ToString(),scale);
       Check(scroll.Viewport.Width>150 && Find<Button>("AddWorkshopTab").TranslatePoint(default,w)!.Value.X+32<u.X,"pinned");
       Check(uv.IsEffectivelyVisible && uv.GetVisualDescendants().OfType<Button>().Count(b=>b.Bounds.Width>=36)==4,"4 buttons");
       Check(Math.Abs(t.Y-u.Y)<6 && u.X+uv.Bounds.Width<=w.Bounds.Width+1,"compact");
    }
    w.Width=1440;await Wait();
    viewport.SetZoomPercentage(157);await Wait();
    var camera=viewport.ViewportState.CaptureCamera();
    var layer=new Layer("Trace locale");Doc(w).AddLayer(layer);
    var shape=new RectangleShape(new Point(42,42),10,10);
    layer.AddShape(shape);
    Doc(w).History.Record(new UndoableAction("Trace",()=>layer.RemoveShape(shape),()=>layer.AddShape(shape)));
    Call(w,"SelectHistoryShapes",(object)new IShape[]{shape});
    var history=Doc(w).History;
    Click(Find<Button>("WorkshopHomeTab"));await Wait();
    var home=Active;
    Check(home!=w && !w.IsVisible && !home.UiCommands.TryExecute("workshop.close"),"home protected");
    Check(home.UiCommands.TryExecute("workshop.next"),"next");await Wait();
    Check(Active==w && Doc(w).IsModified && Doc(w).Layers.Contains(layer) && history==Doc(w).History && camera.Equals(viewport.ViewportState.CaptureCamera()),"preserve camera/history");
    Memory("1");
    Check(Doc(w).History.CanUndo && ((IEnumerable<IShape>)Field(w,"_selectedShapes")).Contains(shape),"selection and undo");
    var refs=await Many(viewport,uv,scroll);
    await Wait();Check(Active==w,"return UV");
    await Closing(home,refs);
 }
 static async Task<WeakReference[]> Many(CanvasViewportControl viewport,Viewbox uv,ScrollViewer scroll){
    var pages=new List<MainWindow>{w};
    for(int i=2;i<=50;i++){
       var p=(MainWindow)Call(Active,"NewWorkshopTab",true);
       await (Task)Call(p,"NewProjectAsync");
       Doc(p).Title="Design libre "+i;
       Call(p,"UpdateWindowTitle");pages.Add(p);
       if(i is 2 or 5 or 10 or 20 or 50){
           await Wait();await Wait();Memory(i.ToString());
           var sv=Find<ScrollViewer>("WorkshopTabScroll");
           Log($"extent {sv.Extent.Width} offset {sv.Offset.X} width {sv.Viewport.Width}");
           Check(Find<StackPanel>("WorkshopTabs").Children.Count==i && sv.Offset.X+sv.Viewport.Width>=sv.Extent.Width-2,"reveal "+i);
           if(i==10){
               Check(p.UiCommands.TryExecute("workshop.next"),"cycle");await Wait();Check(Active==w,"wrap");
               w.Width=800;await Wait();await Wait();Capture("UV-10");
               Check(scroll.Viewport.Width>150 && Find<Button>("TabsForward").IsVisible,"narrow scroll");
               using var mouse=new Pointer(Pointer.GetNextFreeId(),PointerType.Mouse,true);
               scroll.RaiseEvent(new PointerWheelEventArgs(scroll,mouse,w,default,5,new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.Other),KeyModifiers.None,new Vector(0,-1)));
               await Wait();Check(scroll.Offset.X>0,"wheel");
               Click(Find<Button>("TabsBack"));await Wait();Check(scroll.Offset.X==0,"arrow");
               Log($"narrow {scroll.Viewport.Width} {uv.TranslatePoint(default,w)} {w.Bounds}");
               w.Width=1440;await Wait();
               Check(w.UiCommands.TryExecute("workshop.previous"),"back");await Wait();Check(Active==p,"reverse");
           }
       }
    }
    Capture("Design-50");
    var index=Find<Button>("WorkshopIndex");var menu=(Flyout)index.Flyout!;
    menu.ShowAt(index);await Wait();
    var container=(StackPanel)menu.Content!;
    var search=(TextBox)container.Children[0];
    var results=(StackPanel)((ScrollViewer)container.Children[1]).Content!;
    Check(results.Children.Count==50,"index");
    search.Text="libre 27";await Wait();
    using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(container.Bounds.Width),(int)Math.Ceiling(container.Bounds.Height)),new Vector(96,96))){
       bitmap.Render(container);bitmap.Save(FileAt("Recherche.png"),PngBitmapEncoderOptions.Default);
    }
    Click((Button)results.Children.Single());await Wait();
    Check(Active==pages[26],"filter");
    foreach(var page in pages.Skip(1).Reverse()){
        Call(Active,"SelectTab",page);
        await (Task)Call(page,"CloseCurrentDocumentAsync");
    }
    var refs=pages.Skip(1).Select(p=>new WeakReference(p)).ToArray();
    pages.Clear();
    return refs;
 }
 static async Task Closing(MainWindow home, WeakReference[] refs){
    await Confirm("Cancel");Check(Active==w && Doc(w).IsModified,"cancel");
    await Confirm("DontSave");Check(Active==home && !Doc(home).IsModified,"discard");
    Capture("Accueil");
    await (Task)Call(home,"NewProjectAsync");await Wait();
    Doc(home).AddLayer(new Layer("Ne pas perdre"));
    int failures=0;
    home.OdlMessageForTests=(t,m)=>{Log(t+" "+m);failures++;return Task.CompletedTask;};
    home.OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(FileAt("collision.odl"));
    Directory.CreateDirectory(FileAt("collision.odl"));
    await Confirm("Save");Check(failures>0 && Doc(home).IsModified && Active==home,"failed save");
    home.OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(FileAt("saved.odl"));
    await Confirm("Save");Check(File.Exists(FileAt("saved.odl")) && !Doc(home).IsModified,"save");
    for(int i=1;i<=20;i++){
        await (Task)Call(home,"OpenOdlProjectAsync",FileAt("saved.odl"));await Wait();
        Check(Doc(home).Layers.Any(l=>l.Name=="Ne pas perdre"),"reopen");
        if(i==2)Call(home,"OnCloseWorkshopProject",null,new Avalonia.Interactivity.RoutedEventArgs());
        else if(i==3)Check(home.UiCommands.TryExecute("file.closeDocument"),"status");
        else if(i==4)Click(Find<StackPanel>("WorkshopTabs").GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="×"));
        else {
            var binding=home.KeyBindings.Single(b=>b.Gesture is KeyGesture {Key:Key.W,KeyModifiers:KeyModifiers.Control});
            Check(binding.Command!.CanExecute(null),"ctrl+w");binding.Command.Execute(null);await home.OdlLastOperation;
        }
        await Wait();
        Check(home.IsVisible && !Doc(home).IsModified && Find<StackPanel>("WorkshopTabs").Children.Count==0,"empty");
        if(i==1||i%5==0){GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();Memory("cycle "+i);}
    }
    Log("retained "+refs.Count(r=>r.IsAlive));
    Check(refs.All(r=>!r.IsAlive),"released editors");
    Check(home.UiCommands.TryExecute("workshop.new"),"ctrl+t");await Wait();
    Check(Active!=home && Find<StackPanel>("WorkshopTabs").Children.Count==1,"creation");
    await (Task)Call(Active,"CloseCurrentDocumentAsync");await Wait();
    Check(Active==home && !Doc(home).IsModified,"cancel creation");
    await (Task)Call(home,"OpenOdlProjectAsync",FileAt("Endurance.odl"));await Wait();
    Check(Doc(home).Livery!=null,"reopen UV");
    await (Task)Call(home,"CloseCurrentDocumentAsync");await Wait();
    Check(Active==home && !Doc(home).IsModified && Doc(home).Livery==null && Find<StackPanel>("WorkshopTabs").Children.Count==0,"last UV");
    Capture("Retour");Log("PASS");
 }
}
