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
using Avalonia.Input;
using Pointer= Avalonia.Input.Pointer;
using Avalonia.Input.Raw;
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
internal static partial class Q2 {
 static async Task Workshop(){
  var life=(IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
  Call("OnLiveryVariants",null,null);await Task.Delay(600);
  var win=life.Windows.Last(x=>x.Title=="Variantes d’équipe");
  T Get<T>(string name) where T:Control=>win.GetVisualDescendants().OfType<T>().Single(x=>x.Name==name);
  void Click(string caption)=>win.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()==caption).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
  var drivers=Get<ListBox>("TeamDrivers");
  Check(drivers.ItemCount==4&&drivers.Items[0]?.ToString()=="Livrée maître","rail");
  drivers.SelectedIndex=1;await Task.Delay(350);
  var filter=Get<ComboBox>("TeamFilter");
  for(int i=1;i<=3;i++){
   filter.SelectedIndex=i;await Layout();
   var items=Get<ListBox>("TeamObjects");
   Check(items.ItemCount>0&&items.Items.Cast<string>().All(x=>x.StartsWith((string)filter.SelectedItem!)),"filter "+i);
  }
  filter.SelectedIndex=0;
  var search=Get<TextBox>("TeamSearch");
  search.Text="XXX_INEXISTANT";await Task.Delay(200);
  Check(Get<ListBox>("TeamObjects").ItemCount==0,"search");
  search.Text="";await Task.Delay(200);
  var objects=Get<ListBox>("TeamObjects");
  objects.SelectedIndex=objects.Items.Cast<string>().ToList().FindIndex(l=>l.StartsWith("Personnalisé"));
  foreach(var theme in new[]{ThemeMode.Light,ThemeMode.System,ThemeMode.Sport}){
   ((App)Application.Current!).ThemeService.SetMode(theme);
   win.Width=theme==ThemeMode.System?540:1080;win.Height=theme==ThemeMode.System?590:730;
   await Task.Delay(520);
   var scale=win.RenderScaling;
   using var b=new RenderTargetBitmap(new PixelSize((int)(win.ClientSize.Width*scale),(int)(win.ClientSize.Height*scale)),new Vector(96*scale,96*scale));
   b.Render(win);b.Save(FileAt(theme+".png"),PngBitmapEncoderOptions.Default);
   Log(theme+" "+win.ClientSize+" "+drivers.Bounds+" "+objects.Bounds);
   Check(drivers.IsEffectivelyVisible&&drivers.Bounds.Height>60&&objects.Bounds.Width>100,"layout");
  }
  var angle=Get<TextBox>("DeltaAngle").Text;
  Click("↶");Click("Enregistrer les écarts");await Layout();
  Check(string.IsNullOrEmpty(Get<TextBox>("DeltaX").Text)&&Get<TextBox>("DeltaAngle").Text==angle,"reset X");
  Click("Éditer dans l’atelier UV");await Task.Delay(1200);
  Check(Field("_artworkView").ToString()=="Variant","mode");
  await Shot("Atelier","Variant");
  var d=Doc;
  LiveryVariant Pilot()=>d.Livery!.Variants[0];
  Check(((Button)Field("_teamContext")).Content!.ToString()!.Contains("Lina")&&d.ActiveLayerId==Pilot().CustomLayer,"pilot");
  var change=Pilot().Changes![0];
  Check(change.X==null&&change.Angle!=null,"property persisted");
  var bar=d.Layers.SelectMany(l=>l.Shapes).Single(x=>x.Id==change.Shape);
  var bounds=bar.GetWorldBounds();
  var at=new Point(bounds.CenterX,bounds.CenterY+change.Y!.Value);
  Check(Native("PilotHit",d,Pilot(),at)==bar,"hit");
  string Render(int i)=>Hash(w.CaptureLiveryPaint(d,d.Livery!,null,1024,1024,i<0?null:d.Livery!.Variants[i]));
  var master=Render(-1);var others=new[]{Render(1),Render(2)};var before=Render(0);
  var surface=w.GetVisualDescendants().OfType<Canvas>().Single(x=>x.Name=="PilotCanvas");
  using var mouse=new Pointer(Pointer.GetNextFreeId(),PointerType.Mouse,true);
  Avalonia.Point Pos(double x,double y)=>surface.TranslatePoint(new(at.X-d.PageBounds.MinX+x,at.Y-d.PageBounds.MinY+y),w)!.Value;
  surface.RaiseEvent(new PointerPressedEventArgs(surface,mouse,w,Pos(0,0),1,
   new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));
  surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,surface,mouse,w,Pos(11,14),2,
   new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));
  surface.RaiseEvent(new PointerReleasedEventArgs(surface,mouse,w,Pos(11,14),3,
   new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
  Check(Math.Abs(Pilot().Changes![0].X!.Value-11)<.001,"canvas drag");
  var after=Render(0);
  Check(before!=after&&master==Render(-1)&&others.SequenceEqual(new[]{Render(1),Render(2)}),"isolation");
  Call("PilotHistory",false);Check(Render(0)==before,"undo");
  Call("PilotHistory",true);Check(Render(0)==after,"redo");
  Log("PASS UX themes filters pilot hit transform isolation history");
  Native("TransformPilotObject",d,Pilot(),bar,new VariantChange(bar.Id,Width:120,Angle:7));
  var own=d.ActiveLayer.Shapes.First();
  Native("TransformPilotObject",d,Pilot(),own,new VariantChange(own.Id,X:17));
  Check(Render(0)!=after&&master==Render(-1)&&others.SequenceEqual(new[]{Render(1),Render(2)}),"local and inherited");
  var p=d.Livery!;
  var guide=d.Layers.Single(l=>l.Id==p.GuideLayer).Shapes.First();
  try{
   Native("TransformPilotObject",d,Pilot(),guide,new VariantChange(guide.Id,X:1));
   throw new Exception("UV moved");
  }catch(TargetInvocationException ex) when(ex.InnerException is InvalidOperationException){}
  Check(LiveryTextures.ArtworkGuide(d,p)!=null,"UV integrity");
  var page=d.PageBounds;double u=page.Width/1000;
  Point P(double x,double y)=>new(page.MinX+u*x,page.MinY+y*page.Height/1000);
  var hidden=new Layer("Q2B invisible"){IsVisible=false,ExportVisibility=false};
  var prior=Render(0);
  hidden.AddShape(Ink(new RectangleShape(P(500,500),900*u,900*u),"#ABE211"));
  d.AddLayer(hidden);Check(Render(0)==prior,"hidden");
  var shared=new Layer("Q2B"){ExportVisibility=true};d.AddLayer(shared);
  var vector=Ink(new RectangleShape(P(235,410),90*u,31*u),"#11BBDD");
  var second=Ink(new RectangleShape(P(235,410),27*u,80*u),"#FFBB33");
  var logo=new GroupShape([vector,second]);
  var raster=new ImageShape(ImagePixels.FromRgba(2,2,new byte[]{255,0,0,200,0,255,255,90,255,128,20,255,0,0,0,0},2,2),P(250,420));
  var nested=new GroupShape([logo,raster]);
  shared.AddShape(nested);
  var source=Ink(new RectangleShape(P(200,340),90*u,16*u),"#EABBCC");
  shared.AddShape(source);
  var mirror=new LinkedCloneShape(source.Id,id=>id==source.Id?source:null,new CloneTransform(100*u,33*u,FlipY:true));
  shared.AddShape(mirror);
  d.ActiveLayerId=Pilot().CustomLayer!.Value;
  Native("TransformPilotObject",d,Pilot(),nested,new VariantChange(nested.Id,X:10,Angle:15));
  Native("TransformPilotObject",d,Pilot(),mirror,new VariantChange(mirror.Id,Y:8,Width:112));
  var team=d.Livery!.Variants.ToArray();
  team[0]=Pilot().Set(new(raster.Id,Opacity:65)).Set(new(vector.Id,Color:"#FFFF00"));
  d.Livery=d.Livery with{Variants=team};
  Call("RedrawShapes");await Layout();
  Check(Render(0)!=prior,"assembly");
  string Exact(){
   var doc=Doc;var project=doc.Livery!;
   var protection=LiveryTextures.TechnicalImage(doc,project.ProtectedLayer,project.ProtectedHash);
   return Hash(w.CaptureLiveryPaint(doc,project,protection,4096,4096,project.Variants[0]));
  }
  var reference=Exact();Log("RGBA before "+reference);
  var file=FileAt("Groupes.odl");
  Check(!File.Exists(file),"new file");
  w.OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(file);
  Check(await (Task<bool>)Call("SaveDocumentAsync",true)!,"save groups");
  await Open(file);
  var actual=Exact();Log("RGBA reopened "+actual);
  Check(reference==actual&&Doc.Livery!.GuideHash==p.GuideHash&&Doc.Livery.ProtectedHash==p.ProtectedHash,"V6 exact");
  Check(Doc.Layers.SelectMany(l=>l.Shapes).OfType<LinkedCloneShape>().Any(c=>c.Id==mirror.Id&&c.SourceId==source.Id&&c.Transform.FlipY),"mirror link");
  Log("PASS nested groups raster vector mirrored clone hidden UV exact 4096");
  void Manage(string action)=>Call("ChangeVariant",Doc,Doc.Livery!,Doc.Livery!.Variants.ToList(),0,action);
  Manage("Dissocier");var frozen=Exact();Log("RGBA detached "+frozen);
  Check(frozen==reference,"detached");
  Doc.History.Undo();Check(Exact()==reference,"undo detach");
  Manage("Réinitialiser");Check(Exact()!=reference,"reset");
  Doc.History.Undo();Check(Exact()==reference,"undo reset");
  Log("PASS complex detach reset restore");
 }
}
