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
  return (int)Assembly.GetExecutingAssembly().GetType("OpenDarkLivery.Candidate.Tests.Q1")!.GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[args])!;
 }
}
internal static partial class Q1 {
 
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

 static string Render(Document doc){
   var p=doc.Livery!;
   int size=key=="Raster8K"?8192:p.Width;return Hash(w.CaptureLiveryPaint(doc,p,null,size,key=="Raster8K"?8192:p.Height));
 }
 static readonly OdlFileStore store=new();
 static async Task VerifyPrevious(string file){
   var prior=await store.LoadAsync(file);
   Check(prior.Project.SchemaVersion==6,"previous V6");
   Log("prior recovery "+prior.Project.Document.Title+" "+Render(prior.Project.Document));
 }
 static async Task Execute(string source,string other){
   if(key=="Tabs"){await Tabs(source,other);return;}
   if(key=="Guards"){await Guards(source);return;}
   if(key=="Retry"){await Retry(source);return;}
   if(key=="Caches"){await ProbeCaches(source,other);return;}
   if(key=="Raster8K"&&File.Exists(FileAt("previous.txt"))){
     await VerifyPrevious(File.ReadAllText(FileAt("previous.txt")).Trim());
   }
   var info=GC.GetGCMemoryInfo();
   Log($"GC capacity={info.TotalAvailableMemoryBytes} high={info.HighMemoryLoadThresholdBytes} server={System.Runtime.GCSettings.IsServerGC} initialBudget={RasterMemoryBudget.CurrentBudget()}");
   var file=FileAt("cycle.odl");
   Check(!File.Exists(file),"destination");
   File.Copy(source,file);
   Document? kept=null;
   if(key=="Multi"){
     kept=(await store.LoadAsync(other)).Project.Document;
     Log("Concurrent "+kept.Title);
   }
   Log("cycle;saveMs;managed;gcCommitted;private;working;allocatedSave;availableBudget;sha256");
   for(int i=1;i<=20;i++){
     var weak=await Cycle(file,i);
     await Task.Delay(20);
     if(i%5==0){
       await Task.Run(()=>{GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();});
       Log($"retention;{i};{weak.IsAlive};{GC.GetTotalMemory(false)};{Process.GetCurrentProcess().PrivateMemorySize64}");
     }
   }
   GC.KeepAlive(kept);
   Log("PASS "+key);
 }
 static async Task<WeakReference> Cycle(string file,int i){
   var input=await store.LoadAsync(file);
   var d=input.Project.Document;
   var session=new OdlProjectSession(d);
   var id=d.OdlId;
   var p=d.Livery!;
   if(i==1){
     var layer=new Layer("Témoin mémoire"){ExportVisibility=true};d.AddLayer(layer);
     var page=d.PageBounds;
     var source=new RectangleShape(new Point(page.CenterX,page.CenterY),4,4);
     source.VisualStyle.FillEnabled=true;source.VisualStyle.FillColor=VectorColor.Parse("#D32023");
     if(key!="Raster8K")layer.AddShape(source);
     if(key.StartsWith("Clones")){
       int count=int.Parse(key[6..]);
       for(int n=0;n<count;n++)layer.AddShape(new LinkedCloneShape(source.Id,g=>g==source.Id?source:null,
         new CloneTransform(page.CenterX+7*(n%16-8),page.CenterY+7*(n/16-8),n)));
     }
     if(key=="Raster8K"){
       int e=8192;
       var a=new byte[e*e*4];
       for(int j=0;j<a.Length;j+=4){a[j]=(byte)(j>>8);a[j+1]=(byte)(j>>16);a[j+3]=255;}
       var pixels=ImagePixels.TakeRgba(e,e,a,96,96,ImageDpiOrigin.Source,ImageDpiOrigin.Source,ImageOrientation.Normal);
       var image=new ImageShape(pixels,new Point(page.CenterX,page.CenterY));image.Resize(210,210);layer.AddShape(image);
       layer.AddShape(source);
     }
   }
   var target=d.Layers.Single(l=>l.Name=="Témoin mémoire");
   target.Shapes.OfType<RectangleShape>().First().Translate(1,1);
   d.Title=key+" "+i;
   var before=Render(d);
   var start=GC.GetTotalAllocatedBytes();
   var sw=Stopwatch.StartNew();
   using(key=="Peugeot"?RasterMemoryBudget.UseBudget(()=>(long)(269.6*1048576)):null)
      await session.SaveAsync(file,input.Fingerprint);
   sw.Stop();
   var allocation=GC.GetTotalAllocatedBytes()-start;
   var weak=new WeakReference(d);
   int layerCount=d.Layers.Count;session=null!;d=null!;input=null!;target=null!;
   var reopened=await store.LoadAsync(file);
   var after=reopened.Project.Document;
   Check(after.Title==key+" "+i&&after.OdlId==id&&reopened.Project.SchemaVersion==6,"V6");
   Check(after.Layers.Count==layerCount&&after.Livery!.GuideHash==p.GuideHash,"guide");
   Check(Render(after)==before,"render "+i);
   if(key=="Raster8K")Check(after.Layers.Single(l=>l.Name=="Témoin mémoire").Shapes.OfType<ImageShape>().Single().Pixels.Width==8192,"8K");
   if(key.StartsWith("Clones"))Check(after.Layers.Single(l=>l.Name=="Témoin mémoire").Shapes.OfType<LinkedCloneShape>().Count()==int.Parse(key[6..]),"clones");
   using var proc=Process.GetCurrentProcess();
   Log($"{i};{sw.ElapsedMilliseconds};{GC.GetTotalMemory(false)};{GC.GetGCMemoryInfo().TotalCommittedBytes};{proc.PrivateMemorySize64};{proc.WorkingSet64};{allocation};{RasterMemoryBudget.CurrentBudget()};{before}");
   return weak;
 }
}
