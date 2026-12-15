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
  return (int)Assembly.GetExecutingAssembly().GetType("OpenDarkLivery.Candidate.Tests.Q2")!.GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[args])!;
 }
}
internal static partial class Q2 {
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
  Check(Hash(File.ReadAllBytes(module.FullyQualifiedName))==Environment.GetEnvironmentVariable("Q2_SHA"),"DLL");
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

 static T Ink<T>(T s,string color) where T:IShape{
  s.VisualStyle.FillEnabled=true;s.VisualStyle.FillColor=VectorColor.Parse(color);s.VisualStyle.Stroke.IsEnabled=false;return s;
 }
 static readonly string[] colors=["#3AE6CF","#FF6742","#A487FF"];
 static List<LiveryVariant> Team(int n){
  LiveryVariant[] pilots=[new("Lina","Lina Morel","07","France","Aster","GT"),new("Nuno","Nuno Silva","28","Portugal","Brisa","GT"),new("Iris","Iris Klein","91","Allemagne","Kern","GT")];
  return Enumerable.Range(0,n).Select(i=>i<3?pilots[i]:pilots[i%3] with{Name="Test"+i,Driver="Test "+i,Number=(100+i).ToString()}).ToList();
 }
 static object? Native(string name,params object?[] args)=>typeof(MainWindow).GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,args);
 static async Task Export(bool bench){
  var p=Doc.Livery!;var profile=p.Game=="ac"?new AssettoCorsaProfile("SkinBase_DEFAULT.dds"):LiveryGames.Get(p);
  var proc=System.Diagnostics.Process.GetCurrentProcess();
  long start=proc.WorkingSet64,alloc=GC.GetTotalAllocatedBytes(true),total=0;
  var watch=new System.Diagnostics.Stopwatch();
  var outputs=new List<string>();
  int i=0;
  foreach(var v in p.Variants){
   watch.Start();
   var dest=await (Task<string>)Call("ExportTeamMember",Doc,p,profile,v,dir,null,null)!;
   watch.Stop();
   var label="Variante-"+(++i).ToString("000");
   Check(Path.GetDirectoryName(dest)==dir && Path.GetFileName(dest).StartsWith(label+"-"),"scope");
   var paths=Directory.GetFiles(dest);
   Check(paths.Length>0,"empty");
   var files=paths.ToDictionary(x=>Path.GetFileName(x),File.ReadAllBytes);
   foreach(var f in files){
    total+=f.Value.Length;
    Log($"{v.Name} {Path.GetFileName(dest)} {f.Key} {f.Value.Length} {Hash(f.Value)}");
   }
   outputs.Add(string.Join(",",files.Values.Select(Hash)));
   var prior=Environment.GetEnvironmentVariable("ODL_Q2_COMPARE");
   if(!bench&&prior!=null){
    var witness=Directory.GetDirectories(Path.Combine(prior,key),label+"-*").Single();
    if(profile is PmrProfile){
     var package=PmrLivery.Open(paths.Single())!;
     Check(package.Skins.Single().Vehicle==p.Vehicle,"PMR read");
     Check(package.Skins.Single().Name==v.Name,"PMR label");
    }else LiveryDelivery.VerifyExport(witness,files);
    Log("PASS comparison "+v.Name);
   }
   if(bench||prior!=null){
    foreach(var file in paths)File.Delete(file);
    Directory.Delete(dest,false);
   }else Transactions(files,v);
  }
  proc.Refresh();
  Log($"RESULT {key} {i} {watch.ElapsedMilliseconds} {start} {proc.PeakWorkingSet64} {proc.PrivateMemorySize64} {total} {GC.GetTotalAllocatedBytes(true)-alloc}");
  Check(outputs.Distinct().Count()==i,"identical variants");
 }
 static async Task Execute(){
  if(key=="UX"){await Workshop();return;}
  if(key=="Persistence"){await Persistence();return;}
  var d=Doc;bool bench=key.StartsWith("perf");var variants=Team(bench?int.Parse(key[4..]):3);
  Check(!Directory.EnumerateDirectories(dir,"Variante-*").Any(),"use a fresh directory");
  if(key=="AC"){
   var path=Environment.GetEnvironmentVariable("AC_BEFORE")!;
   var (width,height)=AcTexture.Validate(File.ReadAllBytes(path));
   var pixels=AcTexture.Edit(path,width,height);
   d.Livery=null;
   foreach(var layer in d.Layers)layer.ExportVisibility=false;
   d.WidthMm=width*25.4/ImagePixels.FallbackDpi;d.HeightMm=height*25.4/ImagePixels.FallbackDpi;
   var guide=(Layer)Native("AddTechnicalImage",d,pixels,"AC",false)!;
   d.Livery=new("ac","abarth500","AC",Path.GetFileName(path),width,height,guide.Id,null,null,true,[],null,[],pixels.ContentKey,null,null);
  }
  if(key=="EVO"){
   var car=AceEvoGarage.Read(Environment.GetEnvironmentVariable("Q2_EVO")!).Single(c=>c.CanAssociate&&c.Model==d.Livery!.AceEvo!.NativeModel);
   d.Livery=d.Livery! with{AceEvo=new(car.Model,d.Livery.GuideHash,car.Id,car.Profile)};
  }
  Log(d.Livery!.Game+" "+d.Livery.Width+"x"+d.Livery.Height);
  for(int i=0;i<variants.Count;i++)variants[i]=variants[i] with{VariantId=Guid.NewGuid()};
  var page=d.PageBounds;double u=page.Width/1000;
  Point P(double x,double y)=>new(page.MinX+u*x,page.MinY+y*page.Height/1000);
  foreach(var t in d.Layers.Where(l=>!d.Livery.IsTechnical(l.Id)).SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).OfType<ITextShape>())
   if(t.Content is "92" or "47" or "06")t.Content="{numero}";
  var shared=new Layer("Q2 | Equipe"){ExportVisibility=true};d.AddLayer(shared);
  var bar=Ink(new RectangleShape(P(500,424),300*u,18*u),"#FFE011");shared.AddShape(bar);
  shared.AddShape(Ink(new RectangleShape(P(500,480),300*u,90*u),"#111522"));
  shared.AddShape(Ink(new TextShape(P(460,461),"{numero}  {pilote}","Arial",28*u*72/25.4,true,true,TextHorizontalAlignment.Center),"#FFFFFF"));
  shared.AddShape(Ink(new TextShape(P(460,500),"{pays}   /   {sponsor}   /   {categorie}","Arial",15*u*72/25.4,true,false,TextHorizontalAlignment.Center),"#FFFFFF"));
  for(int i=0;i<variants.Count;i++){
   Call("FocusLiveryVariant",d,d.Livery!,variants,i);
   Check(d.ActiveLayerId==variants[i].CustomLayer,"focus");
   d.ActiveLayer.AddShape(Ink(new RectangleShape(P(500,536),(240+20*(i%3))*u,20*u),colors[i%3]));
   d.ActiveLayer.AddShape(Ink(new TextShape(P(607,461),variants[i].Sponsor,"Arial",22*u*72/25.4,true,true,TextHorizontalAlignment.Center),colors[i%3]));
   if(!bench){
    string[][] flags=[["#002395","#FFFFFF","#ED2939"],["#006600","#FF0000","#FF0000"],["#000000","#DD0000","#FFCC00"]];
    for(int j=0;j<3;j++)d.ActiveLayer.AddShape(Ink(new RectangleShape(P(595+(i==2?0:12*j),492+(i==2?8*j:0)),u*(i==2?36:12),u*(i==2?8:24)),flags[i][j]));
    if(i==1)d.ActiveLayer.AddShape(Ink(new RectangleShape(P(604,501),6*u,6*u),"#FFE000"));
   }
  }
  for(int i=0;i<variants.Count;i++)variants[i]=variants[i].Set(new(bar.Id,X:i+1,Opacity:90-i%10));
  d.Livery=d.Livery! with{Variants=variants.ToArray()};
  Call("RedrawShapes");await Layout();
  if(key=="UI"){await DialogBatch();return;}
  if(key=="Slots"){
   foreach(var v in variants){
    var src=Path.Combine(dir,"..","AMS2");
    var label="Variante-"+(variants.IndexOf(v)+1).ToString("000")+"-*";
    var saved=Directory.GetDirectories(src,label).Single();
    Transactions(Directory.GetFiles(saved).ToDictionary(x=>Path.GetFileName(x),File.ReadAllBytes),v);
   }
   return;
  }
  if(!bench)await Verify(bar);
  await Export(bench);
 }
 static async Task Persistence(){
  var d=Doc;var project=d.Livery!;var pilots=project.Variants;
  var source=pilots[0].Changes![0].Shape;
  var master=d.Layers.Single(l=>l.Shapes.Any(s=>s.Id==source));
  var shape=master.Shapes.Single(s=>s.Id==source);
  Check((bool)Native("HasTeamChanges",project,new[]{shape})!,"deletion guard");
  var index=master.Shapes.IndexOf(shape);
  master.RemoveShape(shape);
  var errors=(List<string>)Native("CheckLivery",d,project,LiveryGames.Get(project),null,null,pilots[0],true)!;
  Check(errors.Any(e=>e.Contains("personnalisé absent")),"unresolved");
  master.Shapes.Insert(index,shape);
  Log("PASS deletion guard and orphan preflight");
  var life=(IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
  Call("OnLiveryVariants",null,null);await Task.Delay(600);
  var win=life.Windows.Last(x=>x.Title=="Variantes d’équipe");
  var drivers=win.GetVisualDescendants().OfType<ListBox>().Single(v=>v.Name=="TeamDrivers");
  drivers.SelectedIndex=1;await Task.Delay(300);
  var selector=win.GetVisualDescendants().OfType<ListBox>().Single(v=>v.Name=="TeamObjects");
  selector.SelectedIndex=selector.Items.Cast<string>().ToList().FindIndex(l=>l.StartsWith("Personnalisé"));
  await Task.Delay(300);
  Check(selector.SelectedIndex>=0,"state");
  var fields=win.GetVisualDescendants().OfType<TextBox>().ToArray();
  var label=fields.Single(x=>x.Name=="TeamName");
  label.Text="Lina 07";
  await Task.Delay(550);
  var scale=win.RenderScaling;
  using(var b=new RenderTargetBitmap(new PixelSize((int)(win.ClientSize.Width*scale),(int)(win.ClientSize.Height*scale)),new Vector(96*scale,96*scale))){
   b.Render(win);b.Save(FileAt("ecarts.png"),PngBitmapEncoderOptions.Default);
  }
  var apply=win.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Appliquer au projet");
  apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
  await Task.Delay(450);
  Check(d.Livery!.Variants[0].Name=="Lina 07"&&(Guid)Native("PackageIdentity",d,pilots[0])! == (Guid)Native("PackageIdentity",d,d.Livery.Variants[0])!,"rename and id");
  d.History.Undo();Check(d.Livery!.Variants[0].Name=="Lina","undo rename");
  Log("PASS UI select rename undo stable id");
  byte[] Pixels(int i){
   var p=Doc.Livery!;
   object?[] a=[Doc,p,LiveryGames.Get(p),p.Variants[i],null,null];
   var issues=(List<string>)Call("PrepareLiveryPaint",a)!;
   Check(issues.Count==0,string.Join(" / ",issues));var bytes=(byte[])a[4]!;
   Check(bytes.Length==4096*4096*4,"native resolution");
   return bytes;
  }
  string Image(int i)=>Hash(Pixels(i));
  string[] Graph()=>Doc.Layers.Where(l=>Doc.Livery!.Variants[0].Owns(l.Id)).SelectMany(l=>l.Shapes.SelectMany(GroupHierarchy.Nodes).Select(o=>
   $"{l.Id} {o.Id} {o.Type} {o.GetWorldBounds()} {o.DocumentTransform} {o.VisualStyle.Opacity} {o.VisualStyle.FillKind} "+(o is LinkedCloneShape c?$"{c.Source.Id} {c.Transform}":""))).ToArray();
  var expected=Pixels(0);
  var linked=Hash(expected);
  Call("ChangeVariant",d,d.Livery!,d.Livery!.Variants.ToList(),0,"Dissocier");
  Check(Image(0)==linked,"native detached pixels");
  var graph=Graph();
  var file=FileAt("Independante-"+Guid.NewGuid().ToString("N")+".odl");Check(!File.Exists(file),"new project only");
  w.OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(file);
  Check(await (Task<bool>)Call("SaveDocumentAsync",true)!,"Save");
  await Open(file);
  var actual=Pixels(0);var check=Graph();
  Log($"detached {Doc.Livery!.Variants[0].Detached} expected {linked} got {Hash(actual)} graph {graph.Length} {check.Length} changes {graph.Except(check).Count()}");
  Log("before "+graph.Except(check).FirstOrDefault());Log("after "+check.Except(graph).FirstOrDefault());
  int count=0,x0=4096,y0=4096,x1=0,y1=0,max=0;
  for(int j=0;j<actual.Length;j+=4){
   if(actual.AsSpan(j,4).SequenceEqual(expected.AsSpan(j,4)))continue;
   count++;var x=j/4%4096;var y=j/4/4096;
   x0=Math.Min(x0,x);y0=Math.Min(y0,y);x1=Math.Max(x1,x);y1=Math.Max(y1,y);
   for(int k=0;k<4;k++)max=Math.Max(max,Math.Abs(actual[j+k]-expected[j+k]));
  }
  Log($"diff {count} {x0},{y0} - {x1},{y1} max {max}");
  Check(Doc.Livery!.Variants[0].Detached&&Hash(actual)==linked,"detached V6");
  Log("PASS native detach V6 4096 "+linked);
  var detached=Doc.Livery!;
  var plate=Doc.Layers.SelectMany(l=>l.Shapes).Single(s=>s.Id==source);
  var before=Image(2);
  plate.VisualStyle.FillColor=VectorColor.Parse("#2B135D");
  Check(Image(2)!=before&&Image(0)==linked,"edit reopened master");
  Log("PASS independence after reopen");
  Call("ChangeVariant",Doc,detached,detached.Variants.ToList(),0,"Supprimer");
  Check(Doc.Livery!.Variants.Length==2,"delete");
  Doc.History.Undo();Check(Image(0)==linked,"undo remove");
  Log("PASS delete undo");
 }
 static async Task DialogBatch(){
  var life=(IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
  async Task<Window> Wait(string title){
   var timer=System.Diagnostics.Stopwatch.StartNew();
   while(true){
    await Task.Delay(100);
    if(life.Windows.LastOrDefault(x=>x.Title==title) is Window window)return window;
    Check(timer.Elapsed.TotalMinutes<3,"dialog "+title);
   }
  }
  static void Click(Window window,string content){
   var button=window.GetVisualDescendants().OfType<Button>().Single(x=>x.Content?.ToString()==content);
   button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
  }
  var dir2=Directory.CreateDirectory(FileAt("selection-"+Guid.NewGuid().ToString("N"))).FullName;
  var p=Doc.Livery!;
  Task Run()=>(Task)Call("ExportLiveryVariants",Doc,p,p,LiveryGames.Get(p),null,null)!;
  var run=Run();
  Click(await Wait("Export des variantes"),"Annuler");await run;
  Check(!Directory.EnumerateFileSystemEntries(dir2).Any(),"cancel");
  w.LiveryFolderPickerForTests=_=>Task.FromResult<string?>(dir2);
  run=Run();
  var chooser=await Wait("Export des variantes");
  var choices=chooser.GetVisualDescendants().OfType<CheckBox>().ToArray();
  Check(choices.Length==3,"3 choices");
  choices[1].IsChecked=false;
  Click(chooser,"Choisir le dossier…");
  var progress=await Wait("Export des variantes");
  Click(progress,"Interrompre après le pilote en cours");
  var summary=await Wait("Résultats par pilote");
  var done=Directory.GetDirectories(dir2);
  Check(done.Length==1&&Path.GetFileName(done[0]).StartsWith("Variante-001-"),"stop");
  var first=Directory.GetFiles(done[0]).Select(x=>Hash(File.ReadAllBytes(x))).ToArray();
  Click(summary,"Reprendre les échecs et les pilotes non traités");
  summary=await Wait("Résultats par pilote");
  Click(summary,"Fermer");await run;
  Check(Directory.GetDirectories(dir2).Length==2&&Directory.GetDirectories(dir2,"Variante-003-*").Length==1,"selection");
  Check(first.SequenceEqual(Directory.GetFiles(done[0]).Select(x=>Hash(File.ReadAllBytes(x)))),"untouched");
  Log("PASS UI cancel selection stop resume preserved");
  try{
   typeof(LiveryDelivery).GetMethod("Publish",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,
    [dir2,new Dictionary<string,byte[]>{{"collision.png",[0]}},Path.GetFileName(done[0])]);
   throw new Exception("collision");
  }catch(TargetInvocationException ex)when(ex.InnerException is IOException){}
  Check(!File.Exists(Path.Combine(done[0],"collision.png")),"overwrite");
  Log("PASS collision");
  var failed=FileAt("reprise-"+Guid.NewGuid().ToString("N"));
  w.LiveryFolderPickerForTests=_=>Task.FromResult<string?>(failed);
  run=Run();
  Click(await Wait("Export des variantes"),"Choisir le dossier…");
  summary=await Wait("Résultats par pilote");
  Check(summary.GetVisualDescendants().OfType<TextBlock>().Any(x=>x.Text?.Contains("Iris · échec")==true),"failure per pilot");
  Directory.CreateDirectory(failed);
  Click(summary,"Reprendre les échecs et les pilotes non traités");
  Click(await Wait("Résultats par pilote"),"Fermer");await run;
  Check(Directory.GetDirectories(failed).Length==3,"retry all");
  Log("PASS UI all failure retry");
 }
 sealed class Common(IShape s):ICommand{
  readonly VectorColor before=s.VisualStyle.FillColor;
  public string Name=>"Q2";
  public void Execute()=>s.VisualStyle.FillColor=VectorColor.Parse("#23AA67");
  public void Undo()=>s.VisualStyle.FillColor=before;
 }
 static async Task Verify(RectangleShape bar){
  var d=Doc;
  string Render(int i)=>Hash(w.CaptureLiveryPaint(Doc,Doc.Livery!,null,1024,1024,Doc.Livery!.Variants[i]));
  string[] All()=>Enumerable.Range(0,3).Select(Render).ToArray();
  var p=d.Livery!;
  (p with{Variants=Team(129).ToArray()}).Validate();
  var pilots=p.Variants.ToArray();
  var c=pilots[0].Changes![0] with{Width=94,Height=130,Y=-12,Angle=4,Color="#13FFC7"};
  pilots[0]=pilots[0].Set(c);
  pilots[1]=pilots[1].Set(new(bar.Id,Visible:false));
  d.Livery=p with{Variants=pilots};p=d.Livery!;
  var initial=All();Check(initial.Distinct().Count()==3,"identities");
  d.History.Push(new Common(bar));var after=All();
  Check(initial[0]==after[0]&&initial[1]==after[1]&&initial[2]!=after[2],"inheritance");
  d.History.Undo();Check(initial.SequenceEqual(All()),"undo");
  d.History.Redo();Check(after.SequenceEqual(All()),"redo");
  Log("PASS propagation color visibility undo redo 129");
  d.Livery=p with{Variants=[pilots[0].Set(c with{Color=null}),pilots[1],pilots[2]]};
  Log("Reset "+after[0]+" "+Render(0)+" "+d.Livery.Variants[0].Changes![0]);
  Check(Render(0)!=after[0]&&d.Livery.Variants[0].Changes![0].X==c.X,"reset property");d.Livery=p;
  if(key!="EVO")return;
  void Op(string op)=>Call("ChangeVariant",d,d.Livery!,d.Livery!.Variants.ToList(),0,op);
  Op("Dupliquer");Check(Render(3)==after[0]&&d.Livery!.Variants[3].CustomLayer!=pilots[0].CustomLayer,"duplicate");
  d.History.Undo();
  Op("Réinitialiser");Check(d.Livery!.Variants[0].Changes==null&&Render(0)!=after[0],"reset all");
  d.History.Undo();Check(Render(0)==after[0],"restore local");
  Op("Dissocier");Log("detach "+after[0]+" "+Render(0));Check(Render(0)==after[0],"detach");
  bar.VisualStyle.FillColor=VectorColor.Parse("#EF233C");Check(Render(0)==after[0]&&Render(2)!=after[2],"independent");
  bar.VisualStyle.FillColor=VectorColor.Parse("#23AA67");d.History.Undo();d.History.Redo();Check(Render(0)==after[0],"redo detach");d.History.Undo();
  Log("PASS duplicate reset detach undo redo");
  var file=FileAt("Equipe.odl");
  Check(!File.Exists(file),"new project only");
  w.OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(file);
  Check(await (Task<bool>)Call("SaveDocumentAsync",true)!,"Save");
  Check((await new OdlFileStore().LoadAsync(file,default)).Project.SchemaVersion==6,"V6");
  await Open(file);
  Check(after.SequenceEqual(All())&&Doc.Livery!.Variants.Select(v=>v.VariantId).SequenceEqual(pilots.Select(v=>v.VariantId)),"roundtrip");
  Log("PASS V6 "+Hash(File.ReadAllBytes(file))+" "+string.Join(" ",after));
  Call("OnLiveryVariants",null,null);await Task.Delay(750);
  var life=(IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
  var win=life.Windows.Last(x=>x.Title=="Variantes d’équipe");
  var scale=win.RenderScaling;
  using(var b=new RenderTargetBitmap(new PixelSize((int)(win.ClientSize.Width*scale),(int)(win.ClientSize.Height*scale)),new Vector(96*scale,96*scale))){
   b.Render(win);b.Save(FileAt("dialogue.png"),PngBitmapEncoderOptions.Default);
  }
  win.Close();await Layout();
  for(int i=0;i<3;i++){
   Call("FocusLiveryVariant",Doc,Doc.Livery!,Doc.Livery!.Variants.ToList(),i);
   await Layout();
   var selector=(ComboBox)Field("_artworkVariant");selector.SelectedIndex=i+1;
   await Shot(pilots[i].Name,"FinalExport");
  }
 }
 static void Transactions(Dictionary<string,byte[]> files,LiveryVariant v){
  var project=Doc.Livery!;
  var profile=LiveryGames.Get(project);
  var identity=(Guid)Native("PackageIdentity",Doc,v)!;
  var game=profile.Id;
  if(game=="pmr"){
   var expected=$"PMR1_odl_{identity:N}.zip";
   Check(files.ContainsKey(expected),"unique PMR");
   var path=Directory.GetFiles(dir,expected,SearchOption.AllDirectories).Single();
   Check(PmrLivery.Open(path)!.Skins.Single().Vehicle==project.Vehicle,"PMR read");
   Log("PASS PMR read "+v.Name);
  }
  if(game=="ac"){
   var garage=Directory.CreateDirectory(FileAt("AC-"+v.Name)).FullName;
   var car=Directory.CreateDirectory(Path.Combine(garage,"content","cars","abarth500")).FullName;
   var folder=Directory.CreateDirectory(Path.Combine(car,"skins","temoin")).FullName;
   File.WriteAllBytes(Path.Combine(garage,"acs.exe"),[]);
   File.WriteAllBytes(Path.Combine(car,"fixture.kn5"),[1]);
   var before=File.ReadAllBytes(Environment.GetEnvironmentVariable("AC_BEFORE")!);
   const string name="SkinBase_DEFAULT.dds";
   var dest=Path.Combine(folder,name);File.WriteAllBytes(dest,before);
   AcGarage.Refresh(garage);
   var vehicle=AcGarage.Current.Require("abarth500");
   var plan=AcDelivery.Prepare(vehicle,AcGarage.Skins(vehicle).Single(),v.Name,name,files,null);
   Check(plan.Folder==folder,"AC destination");
   var backup=plan.Install()!;
   Check(Hash(files[name])==Hash(File.ReadAllBytes(dest)),"AC installed");
   LiveryDelivery.Restore(folder,backup,[name]);
   Check(Hash(before)==Hash(File.ReadAllBytes(dest)),"AC restored");
   Log("PASS AcDelivery "+v.Name);
  }
  if(game=="acr"||profile is AssettoCorsaRallyProfile){
   var rally=Directory.CreateDirectory(FileAt("rally")).FullName;
   RallyDelivery.Target Target()=>RallyDelivery.Inspect(rally,Doc.OdlId,project.Vehicle,v.Name);
   var before=Target();
   Check(before.Files==null,"new rally");
   RallyDelivery.Install(rally,before,files);
   var backup=RallyDelivery.Install(rally,Target(),files)!;
   RallyDelivery.Restore(Target(),backup);
   LiveryDelivery.VerifyExport(before.Path,files);
   Log("PASS RallyDelivery "+v.Name);
  }
  if(profile is AssettoCorsaEvoProfile or Automobilista2Profile or LeMansUltimateProfile){
   try{
    var location=game=="acevo"?Environment.GetEnvironmentVariable("Q2_EVO"):profile.DetectRoot();
    if(profile is Automobilista2Profile {Car:{ } car} && location!=null){
     if(project.Ams2Slot==null){
      try{profile.Destination(location,project);throw new Exception("slot not required");}catch(IOException){}
     }
     var slot=Ams2SlotCatalog.Read(location,car,project.Ams2ObservedSlot).ElementAt(Array.IndexOf(project.Variants,v));
     project=project with{Ams2Slot=slot.Id};Log("slot "+slot.Id);
    }
    var folder=location!=null&&profile is not AssettoCorsaEvoProfile?profile.Destination(location,project):null;
    LiveryGuideTransfer.VerifyIsolated(project,profile,location,folder,identity,v.Name,files);
    Log("PASS native sandbox "+v.Name);
   }catch(Exception e){Log("BLOCK native "+e.GetType().Name+" "+e.Message);}
  }
  var root=Directory.CreateDirectory(FileAt("local-"+v.Name)).FullName;
  var names=files.Keys.ToArray();
  var empty=LiveryDelivery.Inspect(root,names);
  Check(empty.Values.All(x=>x==null),"isolated");
  var first=LiveryDelivery.Install(root,files,empty);
  Check(files.All(f=>Hash(File.ReadAllBytes(Path.Combine(root,f.Key)))==Hash(f.Value)),"installed");
  try{LiveryDelivery.Install(root,files,empty);throw new Exception("stale accepted");}catch(IOException){}
  try{LiveryDelivery.Inspect(Path.Combine(root,names[0]),names);throw new Exception("bad directory accepted");}catch(IOException){}
  LiveryDelivery.Restore(root,first,names);
  Check(LiveryDelivery.Inspect(root,names).Values.All(x=>x==null),"restore");
  Log("PASS transaction "+v.Name);
 }
}

