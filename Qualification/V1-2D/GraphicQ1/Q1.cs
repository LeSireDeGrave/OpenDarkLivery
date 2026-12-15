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
 static object? Call(string name,params object?[] args)=>typeof(MainWindow).GetMethod(name,F)!.Invoke(w,args);
 static object Field(string name)=>typeof(MainWindow).GetField(name,F)!.GetValue(w)!;
 static Document Doc=> (Document)((MainWindowViewModel)Field("_viewModel")).Document;
 static Task Layout()=>Dispatcher.UIThread.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle).GetTask();
 static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
 static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
 static void Log(string msg)=>Console.WriteLine(msg);
 internal static int Run(string[] args){
  key=args[2];dir=Directory.CreateDirectory(Path.Combine(args[1],key)).FullName;
  var module=typeof(MainWindow).Module;
  Log(module.FullyQualifiedName+" "+module.ModuleVersionId.ToString("N"));
  if(Environment.GetEnvironmentVariable("Q2_SHA") is { Length: 64 } expected)
    Check(Hash(File.ReadAllBytes(module.FullyQualifiedName))==expected,"SHA-256");
  else Check(module.ModuleVersionId.ToString("N")=="23fa0fc1ff304bc581beb801b41022cb","MVID");
  CandidatePaths.UseDataDirectory(FileAt("profile"));int code=1;
  Program.BuildAvaloniaApp().AfterSetup(_=>Dispatcher.UIThread.Post(async ()=>{
   var life=(IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
   try{
    w=(MainWindow)life.MainWindow!;Check(w.TryGetPlatformHandle()!.Handle!=IntPtr.Zero,"HWND");
    w.WindowState=WindowState.Normal;w.Width=1580;w.Height=1020;
    await Open(args[3]);await Execute();code=0;
   }catch(Exception e){Log(e.ToString());}
   finally{life.Shutdown();}
  },DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([],ShutdownMode.OnExplicitShutdown);
  return code;
 }
 static async Task Open(string path){
  w.OdlMessageForTests=(t,m)=>throw new Exception(t+" "+m);
  await (Task)Call("OpenOdlProjectAsync",path)!;
  var group=Field("_workshops");w=(MainWindow)group.GetType().GetField("Active",F)!.GetValue(group)!;
  w.OdlMessageForTests=(t,m)=>throw new Exception(t+" "+m);
  await Layout();
 }
 static async Task Shot(string name,string view){
  var type=typeof(MainWindow).GetNestedType("ArtworkView",BindingFlags.NonPublic)!;
  Call("SetArtworkView",Enum.Parse(type,view));await Layout();await Task.Delay(550);await Layout();
  double s=w.RenderScaling;
  using var b=new RenderTargetBitmap(new PixelSize((int)(w.ClientSize.Width*s),(int)(w.ClientSize.Height*s)),new Vector(96*s,96*s));
  b.Render(w);b.Save(FileAt(name+".png"),PngBitmapEncoderOptions.Default);
 }
 static (byte[],ImagePixels?) Prepare(){
  object?[] a=[Doc,Doc.Livery,LiveryGames.Get(Doc.Livery!.Game),null,null,null];
  var errors=(List<string>)Call("PrepareLiveryPaint",a)!;
  Check(errors.Count==0,string.Join(" / ",errors));return ((byte[])a[4]!,a[5] as ImagePixels);
 }
 static string Graph(){
  var d=Doc;
  return string.Join("\n",d.Layers.SelectMany(l=>l.Shapes.SelectMany(GroupHierarchy.Nodes).Select(o=>
   $"{l.Id} {o.Id} {o.Type} {o.GetWorldBounds()} {o.DocumentTransform} {o.VisualStyle.Opacity} {o.VisualStyle.FillKind} "+(o is LinkedCloneShape c?$"{c.Source.Id} {c.Transform}":""))));
 }
 static async Task Execute(){
  var d=Doc;var p=d.Livery!; Log($"{p.Game} {p.Vehicle} {p.Template} {p.Width}x{p.Height} {p.GuideHash} {p.ProtectedHash}");
  foreach(var l in d.Layers)Log($"{l.Name} tech={p.IsTechnical(l.Id)} paint={p.IsPaintLayer(l.Id)} shapes={l.Shapes.Count} visible={l.IsVisible}");
  if(key.StartsWith("probe")){await Shot("guide","TemplateUv");return;}
  if(key=="tests"){await Tests();return;}
  foreach(var l in d.Layers.Where(l=>!p.IsTechnical(l.Id)&&!p.IsPaintLayer(l.Id))){l.ClearShapes();l.IsLocked=false;}
  d.Title="Q1 "+key;
  var art=new Layer("Q1 · "+key){ExportVisibility=true}; d.AddLayer(art);d.ActiveLayerId=art.Id;
  Design(d,art);
  Call("RedrawShapes");await Layout();await Shot("atelier","Creation");
  var before=Graph();var (a,_)=Prepare();Log("Avant "+Hash(a)+" / "+a.Length+" octets");
  var file=FileAt(key+".odl");
  w.OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(file);
  Check(await (Task<bool>)Call("SaveDocumentAsync",true)!,"Save");
  var v=(await new OdlFileStore().LoadAsync(file,default)).Project.SchemaVersion;Log("Schema "+v);Check(v==6,"V6");
  await Open(file);var after=Graph();var (b,regions)=Prepare();
  Log($"Apres {Hash(b)} pixels differents {Diff(a,b)} graph {before==after} objets {after.Split('\n').Length} clones {Doc.Layers.SelectMany(l=>l.Shapes).OfType<LinkedCloneShape>().Count()}");
  if(before!=after){Log("avant "+before.Split('\n').Except(after.Split('\n')).FirstOrDefault());Log("apres "+after.Split('\n').Except(before.Split('\n')).FirstOrDefault());}
  var current=Doc.Livery!;
  foreach(var id in new Guid?[]{p.GuideLayer,p.RegionLayer,p.ProtectedLayer,p.UvCoverage?.Layer})if(id!=null){
   var im=Doc.Layers.Single(l=>l.Id==id).Shapes.OfType<ImageShape>().First();
   var old=d.Layers.Single(l=>l.Id==id).Shapes.OfType<ImageShape>().First();
   Check(im.Pixels.ContentKey==old.Pixels.ContentKey,"UV");Log("Conserve "+im.Pixels.ContentKey);
  }
  await Shot("texture","FinalExport");
  var profile=LiveryGames.Get(current.Game);var pack=profile.Encode(current,b,regions);
  var dest=LiveryDelivery.Export(dir,pack,key+"-sortie");LiveryDelivery.VerifyExport(dest,pack);
  foreach(var pair in pack) Log($"{pair.Key} {pair.Value.Length} {Hash(pair.Value)}");
  Compare(pack,b);
  Check(a.AsSpan().SequenceEqual(b)&&before==after,"fidélité");
 }
 static int Diff(byte[] a,byte[] b){int n=0;for(int i=0;i<a.Length;i+=4)if(!a.AsSpan(i,4).SequenceEqual(b.AsSpan(i,4)))n++;return n;}
 static partial void Design(Document d,Layer layer);
 static partial void Compare(IReadOnlyDictionary<string,byte[]> package,byte[] pixels);

}
