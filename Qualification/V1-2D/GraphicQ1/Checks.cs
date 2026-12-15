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
internal static partial class Q1 {
 sealed class CountAction(int[] state):ICommand{public string Name=>"Q1";public void Execute()=>state[0]++;public void Undo()=>state[0]--;}
 static async Task Tests(){
  int errors=0;
  void Test(string name,Func<string> run){
   try{Log("PASS "+name+" "+run());}
   catch(Exception e){Log("FAIL "+name+" "+e.GetBaseException().Message);errors++;}
  }
  static RectangleShape Box(double x,double y,double w=20,double h=20)=>Ink(new RectangleShape(new(x,y),w,h),"#246AB2");
  var geo=new GeometryService();var sheet=new Layer("Q1 · Opérations");Doc.AddLayer(sheet);Doc.ActiveLayerId=sheet.Id;
  foreach(var op in Enum.GetValues<BooleanOperation>())Test("02."+op,()=>{
   var result=geo.BooleanOperation(Box(20,20),Box(30,20),op);
   using var path=BooleanGeometry.BuildPath(result is CompoundPathShape compound?compound.Contours:[(ITypedPathShape)result],new(0,0));int n=0;
   for(int y=0;y<40;y++)for(int x=0;x<50;x++){
    bool a=x>=10&&x<30&&y>=10&&y<30,b=x>=20&&x<40&&y>=10&&y<30;
    bool expected=op switch{BooleanOperation.Union=>a||b,BooleanOperation.Intersection=>a&&b,BooleanOperation.Difference=>a&&!b,_=>a^b};
    Check(path.Contains(x+.5f,y+.5f)==expected,$"{x},{y}");if(expected)n++;
   }
   return $"2000 points, aire {n}";
  });
  Test("02.trou",()=>{
   var hole=(ITypedPathShape)geo.BooleanOperation(Box(20,20),Box(20,20,10,10),BooleanOperation.Difference);
   using var path=BooleanGeometry.BuildPath(((CompoundPathShape)hole).Contours,new(0,0));
   Check(!path.Contains(20,20)&&path.Contains(11,11),"trou");return "centre vide, bord plein";
  });
  Test("03.offset",()=>{
   foreach(var type in new[]{OffsetType.Inside,OffsetType.Outside}){
    var r=geo.Offset(Box(20,20),2,type);Check(Math.Abs(r.GetWorldBounds().Width-(type==OffsetType.Inside?16:24))<.001,"largeur");}
   return "20 mm -> 16 / 24 mm";
  });
  Test("03.cut",()=>{
   var doc=new Document();var a=Box(20,20);var b=Box(30,25);
   doc.ActiveLayer.AddShape(a);doc.ActiveLayer.AddShape(b);
   var cut=new SmartCutSession(doc,[a,b]);var plan=cut.Calculate(SmartCutMode.Shape);
   Check(plan.Pieces.Length>0,"pièces");cut.Apply(plan,_=>{},SmartCutMode.Shape);doc.History.Undo();
   Check(doc.ActiveLayer.Shapes.SequenceEqual(new IShape[]{a,b}),"undo");return plan.Pieces.Length+" pièces, annulation exacte";
  });
  Test("04.05",()=>{
   var a=new PathNode(new(0,0));var b=new PathNode(new(10,0));
   var edge=new PathCubicBezierSegment(Guid.NewGuid(),a.Id,b.Id,new(0,10),new(10,10));
   var curve=new PathShape([a,b],[edge],false,new StrokeStyle());
   var n=curve.InsertNode(edge.Id,.5);Check(n.Position.DistanceTo(new(5,7.5))<1e-8,"milieu");
   curve.MoveNodes([n.Id],0,1);Check(n.Position.DistanceTo(new(5,8.5))<1e-8,"déplacement");
   var line=new PathShape([new(0,0),new(5,0),new(10,0)]);
   var plan=PathNodeDeletionPlan.Prepare(line,[line.Nodes[1].Id]);plan.Apply!();
   Check(line.Nodes.Count==2&&line.Nodes[1].Position.X==10,"suppression");return "Bézier t=0,5 en (5 / 7,5), déplacement +1, ligne 3 -> 2";
  });
  Test("06.simplifier",()=>{
   var line=new PathShape([new(0,0),new(5,0),new(10,0),new(10,10)]);
   var r=PathSimplification.Calculate(line,new(),DocumentAffine.Identity);
   Check(r.AfterNodes==3&&r.MaximumErrorMm==0,r.Message);return "4 -> 3, erreur 0 mm";
  });
  Test("06.scinder",()=>{
   var doc=new Document();var a=new PathShape([new(0,0),new(10,10)]);var b=new PathShape([new(0,10),new(10,0)]);
   doc.ActiveLayer.AddShape(a);doc.ActiveLayer.AddShape(b);
   var plan=PathSplitEditing.Calculate(PathSplitEditing.Capture(doc,[a,b],PathSplitOperation.All));
   var pieces=PathSplitEditing.Apply(plan,_=>{});Check(pieces.Count==4,"pieces "+pieces.Count);doc.History.Undo();Check(doc.ActiveLayer.Shapes.Count==2,"undo");return "deux diagonales -> quatre segments -> deux";
  });
  byte[] pixels=new byte[64*64*4];for(int y=8;y<56;y++)for(int x=8;x<56;x++)if(x<20||y<20||x>=44||y>=44)pixels[(y*64+x)*4+3]=255;
  var im=new ImageShape(LiveryTextures.ReadPng(LiveryTextures.EncodePng(64,64,pixels)),new(25,25));
  Test("13",()=>{
   var v=ImageVectorization.Calculate(im,DocumentAffine.Identity,DocumentAffine.Identity,new(),default);
   Check(v.Shape!=null&&v.Contours==2,"contours "+v.Contours);return $"anneau 64 px -> {v.Contours} contours {v.Nodes} nœuds";
  });
  Test("16",()=>{
   using var bmp=new SkiaSharp.SKBitmap(1,1);using var canvas=new SkiaSharp.SKCanvas(bmp);
   var values=new List<byte>();foreach(var mode in Enum.GetValues<RasterBlend>()){
    canvas.Clear(new SkiaSharp.SKColor(64,64,64));using var brush=new SkiaSharp.SKPaint{Color=new(192,192,192),BlendMode=RasterPaintLayers.SkiaBlend(mode)};
    canvas.DrawRect(0,0,1,1,brush);values.Add(bmp.GetPixel(0,0).Red);
   }
   var result=string.Join("/",values);Check(values.Zip(new[]{192,48,208,96,64,192}).All(z=>Math.Abs(z.First-z.Second)<=1),result);return result;
  });
  Test("03.ambigue",()=>{
   var doc=new Document();var a=Box(20,20);var b=Box(30,20);doc.ActiveLayer.AddShape(a);doc.ActiveLayer.AddShape(b);
   try{new SmartCutSession(doc,[a,b]).Calculate(SmartCutMode.Shape);throw new Exception("découpe ambiguë acceptée");}
   catch(SmartCutRefusal ex)when(ex.Message=="SmartCut.Ambiguous"){Check(doc.ActiveLayer.Shapes.Count==2,"mutation");return "bords confondus refusés sans perte";}
  });
  Test("08",()=>{
   int Width(double pressure){
    var s=new RasterPaintStroke(200,100,new Dictionary<PaintTile,ImageShape>(),null,RasterTool.Brush,new(40,1,1,1,.1,1,36,true),VectorColor.Parse("#FF8040"));
    s.Move(new(20,50),pressure);s.FinishPath(new(180,50),pressure);
    return Enumerable.Range(0,100).Count(y=>s.Sample(90,y).A>0);
   }
   int x=Width(.25),y=Width(1);Check(x>0&&y>x,$"{x}/{y}");return $"pression simulée 25/100 %, largeur {x}/{y}";
  });
  Test("15",()=>{
   var a=PaintMask.Combine(null,[0,100,255,255],false);
   var b=PaintMask.Combine(a,[50,50,125,0],false);
   var c=PaintMask.Combine(b,[0,255,128,0],true);
   var image=LiveryTextures.ReadPng(LiveryTextures.EncodePng(2,2,new byte[]{0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,1}));
   var final=BasePaint.ExcludeProtection(c,image);
   Check(final.Coverage.SequenceEqual(new byte[]{50,0,127,0})&&a.Coverage[0]==0&&c.Coverage[3]==255,"masque");
   return "ajout, soustraction partielle, protection alpha 1 -> 50/0/127/0, original préservé";
  });
  Test("18",()=>{
   VectorColor? Sample(IShape shape,Point p)=>(VectorColor?)typeof(MainWindow).GetMethod("SamplePaintColor",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[shape,p]);
   var box=Box(35,35);Check(Sample(box,new(35,35))==VectorColor.Parse("#246AB2"),"aplat");
   Check(Sample(im,new(25,25))==null&&Sample(im,new(200,200))==null,"alpha");
   return "pipette #246AB2, trou et extérieur ignorés";
  });
  Test("19",()=>{
   foreach(var kind in new[]{FillKind.LinearGradient,FillKind.RadialGradient}){
    var g=new GradientFill(kind,new(4,4),new(14,4),new(4,24),[new(0,new(0,0,0,0)),new(.5,new(100,50,20,128)),new(1,new(200,100,40,255))]);
    var mirror=g.Transform(t=>new(20-t.X,t.Y));
    Check(g.Sample(new(6.5,4))==new VectorColor(50,25,10,64)&&mirror.Sample(new(13.5,4))==g.Sample(new(6.5,4)),"couleur");
    Check(g.Parameter(new(4,14))==(kind==FillKind.LinearGradient?0:.5),"axe Y");
   }
   return "3 arrêts, RGBA 50/25/10/64 au quart, repère miroir et rayon elliptique exacts";
  });
  Test("55.lightburn",()=>{
   var path=FileAt("essai.lbrn2");File.WriteAllText(path,"""<LightBurnProject FormatVersion="1" MirrorX="False" MirrorY="False"><CutSetting type="Cut"><index Value="0"/></CutSetting><Shape Type="Rect" CutIndex="0" W="32" H="14"><XForm>1 0 0 1 36 22</XForm></Shape></LightBurnProject>""");
   var rect=new LightBurnImporter().Import(path).Layers.SelectMany(l=>l.Shapes).Single();
   Check(Math.Abs(rect.Width-32)<.001&&Math.Abs(rect.Height-14)<.001,"dimensions");return "rectangle 32×14";
  });
  Test("24.50",()=>{
   var d=Doc;var project=d.Livery!;var list=new List<LiveryVariant>{new("Q1","Noé","07","FR","Q1","GTE")};
   Call("FocusLiveryVariant",d,project,list,0);Check(d.ActiveLayerId==list[0].CustomLayer,"calque");
   var layer=d.ActiveLayer;var text=Ink(new TextShape(new(800,730),"{numero}",fontSize:110), "#FF00FF");layer.AddShape(text);
   byte[] Render(string label){text.Content=label;return w.CaptureLiveryPaint(d,d.Livery!,null,1024,1024,list[0]);}
   var token=Render("{numero}");var literal=Render("07");var other=Render("70");
   Check(Diff(token,literal)==0&&Diff(token,other)>0,"substitution");
   layer.RemoveShape(text);d.History.Undo();Check(!d.Layers.Contains(layer),"calque restant");
   return "champ {numero} identique à 07 et distinct de 70, calque annulé";
  });
  Test("40",()=>{
   var original=im.CaptureParameters();var clone=new LinkedCloneShape(im.Id,_=>im,new(150,150));
   var prior=im.Pixels.ContentKey;var bounds=clone.GetWorldBounds();var data=(byte[])pixels.Clone();data[3]=255;
   var replacement=LiveryTextures.ReadPng(LiveryTextures.EncodePng(64,64,data));
   im.SetEmbedded(replacement,"test.png",DocumentFormat.Png);
   Check(((ImageShape)clone.Source).Pixels.ContentKey!=prior&&clone.GetWorldBounds()==bounds,"mise à jour");
   im.RestoreParameters(original);Check(((ImageShape)clone.Source).Pixels.ContentKey==prior,"retour");
   return "remplacement PNG sur maître, clone lié, limites et restauration conformes";
  });
  Test("56",()=>{
   var path=FileAt("enveloppe.cdr");File.WriteAllBytes(path,[82,73,70,70,4,0,0,0,67,68,82,88]);
   var exe=Path.Combine(Path.GetDirectoryName(typeof(MainWindow).Assembly.Location)!,"runtimes","win-x64","native","cdr","cdr2xhtml.exe");
   Check(!File.Exists(exe),"convertisseur présent");
   try{new CdrImporter(exe,dir,TimeSpan.FromSeconds(30)).Import(path);throw new Exception("inattendu");}
   catch(CdrImportException ex)when(ex.Message.Contains("indisponible")){return "dépendance absente sur enveloppe RIFF-CDR reconnue";}
  });
  Test("57.bmp",()=>{
   var path=FileAt("alpha.bmp");
   using(var writer=new BinaryWriter(File.Create(path))){
    writer.Write((ushort)0x4D42);writer.Write(54+64*64*3);writer.Write(0);writer.Write(54);writer.Write(40);writer.Write(64);writer.Write(64);writer.Write((short)1);writer.Write((short)24);
    writer.Write(new byte[24]);for(int i=0;i<4096;i++){writer.Write((byte)30);writer.Write((byte)60);writer.Write((byte)90);}
   }
   var imported=new RasterImporter().Import(path).Layers.SelectMany(l=>l.Shapes).OfType<ImageShape>().Single();
   Check(imported.Pixels.CopyRgba().Take(4).SequenceEqual(new byte[]{90,60,30,255}),"BGR");return "64×64 BGR -> RGBA 90/60/30/255";
  });
  Test("37.aplatir",()=>{
   var doc=new Document();var box=Box(30,40);doc.ActiveLayer.AddShape(box);
   doc.History.Push(FlattenService.Prepare(doc,[box],false));
   var r=doc.ActiveLayer.Shapes.Single();Check(r.IsFlattened,"état aplati");doc.History.Undo();
   Check(doc.ActiveLayer.Shapes.Single()==box&&!box.IsFlattened,"undo");return "aplatir puis restaurer la source";
  });
  Test("53.trou",()=>{
   var doc=new Document();var ring=Ink(geo.BooleanOperation(Box(20,20),Box(20,20,10,10),BooleanOperation.Difference),"#13A88C");
   doc.ActiveLayer.AddShape(ring);var path=FileAt("anneau.svg");new SvgExporter().Export(doc,path);
   var imported=new SvgImporter(geo).Import(path);
   var roots=imported.Layers.SelectMany(l=>l.Shapes).ToArray();
   Log($"SVG racines {roots.Length} "+string.Join(" ",roots.Select(x=>x.GetType().Name)));
   var r=roots.OfType<CompoundPathShape>().Single();
   using var sk=BooleanGeometry.BuildPath(r.Contours,new(0,0));Check(sk.Contains(11,11)&&!sk.Contains(20,20),"remplissage");
   return "anneau réimporté avec contreforme intacte";
  });
  Test("59.portees",()=>{
   var doc=new Document();doc.PageBounds=new(0,0,254,127);var rect=Box(40,40,25.4,12.7);
   doc.ActiveLayer.AddShape(rect);doc.ActiveLayer.AddShape(Box(100,50));
   var visual=(Func<IShape,Control?>)typeof(MainWindow).GetMethod("CreateShapeControl",F,null,[typeof(IShape)],null)!.CreateDelegate(typeof(Func<IShape,Control?>),w);
   var info="";
   foreach(var scope in Enum.GetValues<RasterExportScope>()){
    var scene=RasterExportScene.Capture(doc,scope,[rect],doc.ActiveLayer.Id,visual);
    var png=scene.Encode(new RasterExportOptions{Dpi=100});
    var image=LiveryTextures.ReadPng(png);
    info+=$"{scope} {image.Width}×{image.Height} / {scene.ObjectCount} objets. ";
    Check(scene.ObjectCount==(scope==RasterExportScope.Selection?1:2),info);
    if(scope==RasterExportScope.Document)Check(image.Width==1000&&image.Height==500,info);
    if(scope==RasterExportScope.Selection)Check(Math.Abs(image.Width-100)<=1&&Math.Abs(image.Height-50)<=1,info);
   }
   return info;
  });
  Test("26",()=>{
   var t=AffineShear.ToAngle(DocumentAffine.Identity,true,45,new(9,8));Check(t.Apply(new(9,18)).DistanceTo(new(19,18))<1e-8,"inclinaison");return "pivot 9/8, 45°, 9/18 -> 19/18";
  });
  Test("28",()=>{
   var a=new DynamicArrayShape(Box(50,50),new(3,2,2,3));Check(a.TotalX==64&&a.TotalY==43,"étendue");a.SetParameters(new(4,3,1,2));Check(a.TotalX==83&&a.TotalY==64,"étendue 2");return "3×2 -> 4×3, dimensions 64×43 -> 83×64 mm";
  });
  Test("30",()=>{
   foreach(var op in Enum.GetValues<ShapeArrangementOperation>()){
    IShape[] shapes=[Box(10,10,8,12),Box(30,40,9,10),Box(90,95,16,24)];
    new ShapeAlignmentService().Apply(shapes,op);var b=shapes.Select(x=>x.GetWorldBounds()).ToArray();
    double Measure(ShapeBounds x)=>op switch{
     ShapeArrangementOperation.AlignLeft=>x.MinX,ShapeArrangementOperation.AlignRight=>x.MaxX,ShapeArrangementOperation.AlignTop=>x.MinY,
     ShapeArrangementOperation.AlignBottom=>x.MaxY,ShapeArrangementOperation.AlignHorizontalCenter or ShapeArrangementOperation.DistributeHorizontalCenters=>x.CenterX,_=>x.CenterY};
    double delta=op switch{
     ShapeArrangementOperation.DistributeHorizontalSpacing=>b[1].MinX-b[0].MaxX-b[2].MinX+b[1].MaxX,
     ShapeArrangementOperation.DistributeVerticalSpacing=>b[1].MinY-b[0].MaxY-b[2].MinY+b[1].MaxY,
     _ when ShapeAlignmentService.IsDistribution(op)=>Measure(b[0])+Measure(b[2])-2*Measure(b[1]),
     _=>b.Max(Measure)-b.Min(Measure)};
    Check(Math.Abs(delta)<1e-8,op+" "+delta);
   }return "6 alignements + 4 distributions, résidu < 1e-8 mm";
  });
  Test("32",()=>{
   foreach(double zoom in new[]{.5,1.0,4.0,13.3})foreach(bool reverse in new[]{true,false}){
    var ticks=Viewport.RulerScaleCalculator.Calculate(1000,zoom,350,reverse).Ticks;
    Check(ticks.Count>2&&ticks.All(t=>Math.Abs(t.ScreenPosition-(350+t.WorldValue*zoom*(reverse?-1:1)))<1e-6),"règle "+zoom);}
   return "4 échelles × deux sens, origine 350 px";
  });
  Test("37",()=>{
   var doc=new Document();var a=doc.ActiveLayer;var b=new Layer("B");doc.AddLayer(b);var x=Box(10,10);var y=Box(20,20);a.AddShape(x);b.AddShape(y);
   doc.History.Push(LayerMergeService.Prepare(doc,[a.Id,b.Id]));Check(doc.Layers.Count==1&&doc.Layers[0].Shapes.SequenceEqual(new IShape[]{x,y}),"Z");
   doc.History.Undo();Check(doc.Layers.Count==2&&b.Shapes.Single()==y,"undo");return "2 -> 1 -> 2, identités et ordre Z conservés";
  });
  Test("39",()=>{
   var doc=new Document();var group=new GroupShape([im,Box(12,12)]);doc.ActiveLayer.AddShape(group);
   var detached=PersonalLibraryContent.Capture(doc,[group]);var content=PersonalLibraryContent.Decode(ClipboardContent.Encode(detached));
   var target=new Document();var items=PersonalLibraryContent.Insert(target,content,new(75,75),[],_=>{});
   Check(items.Single().Id!=group.Id&&GroupHierarchy.Nodes(items.Single()).OfType<ImageShape>().Single().Pixels.ContentKey==im.Pixels.ContentKey,"identité");
   target.History.Undo();Check(target.ActiveLayer.Shapes.Count==0,"undo");return "groupe image + rectangle, autre document, nouveau GUID, pixels identiques, annulation";
  });
  Test("47",()=>{
   int[] state=[0];var h=new History();for(int i=0;i<110;i++)h.Push(new CountAction(state));
   var end=h.Steps.Last().StateId;Check(h.UndoCount==100&&h.NavigateTo(h.Steps.First().StateId)&&state[0]==10,"limite");
   h.Push(new CountAction(state));Check(!h.NavigateTo(end)&&state[0]==11,"branche");return "110 actions, retour à 10, branche abandonnée inaccessible";
  });
  foreach(var ext in new[]{"svg","dxf","pdf"})Test("53-55."+ext,()=>{
   var doc=new Document();var path=FileAt("logo."+ext);var r=Box(40,40,30,20);r.VisualStyle.Stroke.IsEnabled=true;
   doc.ActiveLayer.AddShape(r);
   if(ext=="svg")new SvgExporter().Export(doc,path);
   if(ext=="dxf")new DxfExporter().Prepare(doc).Write(path,true);
   if(ext=="pdf")new PdfExporter().Export(doc,path);
   var imported=ext switch{"svg"=>new SvgImporter(geo).Import(path),"dxf"=>new DxfImporter().Import(path),_=>new PdfImporter().Import(path)};
   var objects=imported.Layers.SelectMany(l=>l.Shapes).ToArray();Check(objects.Length>0,"vide");return $"{objects.Length} racines, {objects[0].GetWorldBounds()}";
  });
  for(int i=0;i<4;i++){var r=geo.BooleanOperation(Box(163+211*i,540,160,182),Box(218+211*i,595,147,139),(BooleanOperation)i);
   sheet.AddShape(Ink(r,new[]{"#FF7246","#59F4DB","#FFDA78","#AB8CFF"}[i]));}
  Call("RedrawShapes");await Shot("booleens","Creation");
  Test("06.fermer",()=>{
   var p=new PathShape([new(0,0),new(10,0),new(10,10)]);p.ClosePath();
   Check(p.IsClosed&&p.Segments.Count==3&&p.Segments.Last().EndNodeId==p.Nodes[0].Id,"fermeture");
   p.OpenPath();Check(!p.IsClosed&&p.Segments.Count==2,"ouverture");return "triangle fermé et rouvert";
  });
  Test("18.favoris",()=>{
   Call("OpenPaintProperties");var picker=Field("_paintColor");picker.GetType().GetProperty("ColorHex")!.SetValue(picker,"#246AB2");
   string[] Favorites()=>((IEnumerable<string>)typeof(MainWindow).GetMethod("ReadPaintFavorites",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,null)!).ToArray();
   Call("TogglePaintFavorite");Check(Favorites().Contains("#246AB2"),"ajout");Call("TogglePaintFavorite");Check(!Favorites().Contains("#246AB2"),"retrait");return "épingler, relire et retirer #246AB2";
  });
  Test("54.ai",()=>{
   var path=FileAt("compatible.ai");File.Copy(FileAt("logo.pdf"),path);
   var imported=new PdfImporter().Import(path);
   Check(DocumentFormatDetector.Detect(path).Format==DocumentFormat.AiPdf&&imported.Layers.SelectMany(l=>l.Shapes).Any(),"AI-PDF");
   return "flux PDF sous extension AI, voie compatible uniquement";
  });
  Test("53.logo",()=>{
   var path=FileAt("logo-source.svg");
   File.WriteAllText(path,"""<svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="60mm" viewBox="0 0 100 60"><g transform="translate(5 5)"><g fill="#10ac97"><path fill-rule="evenodd" d="M0 25 C0 -8 50 -8 50 25 C50 58 0 58 0 25Z M10 25 C10 45 40 45 40 25 C40 5 10 5 10 25Z"/><path d="M16 28 L54 2 L65 2 L28 28Z"/></g><path fill="#fa6642" d="M45 40 L82 8 L90 8 L65 40Z"/></g></svg>""");
   var first=new SvgImporter(geo).Import(path);
   var output=FileAt("logo-retour.svg");new SvgExporter().Export(first,output);
   var next=new SvgImporter(geo).Import(output);
   IShape[] Leaves(IDocument doc)=>doc.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).Where(s=>s is not IGroupShape).ToArray();
   var a=Leaves(first);var b=Leaves(next);Check(a.Length==3&&b.Length==3,$"formes {a.Length} -> {b.Length}");
   double max=a.Zip(b).Max(pair=>{var p=pair.First.GetWorldBounds();var q=pair.Second.GetWorldBounds();
    return new[]{Math.Abs(p.MinX-q.MinX),Math.Abs(p.MinY-q.MinY),Math.Abs(p.MaxX-q.MaxX),Math.Abs(p.MaxY-q.MaxY)}.Max();});
   Check(max<.01,"écart "+max);return $"3 tracés SVG imbriqués, écart limites {max} mm";
  });
  foreach(var fmt in Enum.GetValues<RasterExportFormat>())Test("57-59."+fmt,()=>{
   var o=new RasterExportOptions{Format=fmt,Dpi=30,Background=fmt==RasterExportFormat.Jpeg?RasterExportBackground.White:RasterExportBackground.Transparent};
   var path=FileAt("export"+o.Extension);var scene=w.CaptureRasterExport(RasterExportScope.Layer,sheet.Id);
   scene.Write(path,o);var imported=new RasterImporter().Import(path);var output=imported.Layers.SelectMany(l=>l.Shapes).OfType<ImageShape>().Single();
   Check(output.Pixels.Width>0&&output.Pixels.Height>0,"taille");return $"{output.Pixels.Width}×{output.Pixels.Height} px";
  });
  Log("ECHECS "+errors);Check(errors==0,"contrôles");
 }
}
