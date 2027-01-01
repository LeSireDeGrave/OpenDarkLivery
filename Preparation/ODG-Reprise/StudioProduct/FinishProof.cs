// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private async Task FinishProof(string mode,Func<string,Task> shot,Action<string> note,Action<string,object> save)
    {
        var folder=Studio007Start.Proof!;
        string PathOf(string name)=>Path.Combine(folder,name);
        static void Check(bool success,string detail){if(!success)throw new IOException(detail);}
        static RectangleShape Box(Document doc,string name,string color,double x,double y,double w,double h)
        {
            var p=doc.PageBounds;
            var shape=new RectangleShape(new Core.Point(x*p.Width,y*p.Height),p.Width*w,p.Height*h,name:name);
            shape.VisualStyle.Stroke.IsEnabled=false;
            shape.VisualStyle.FillEnabled=true;
            shape.VisualStyle.FillColor=VectorColor.Parse(color);
            doc.ActiveLayer.AddShape(shape);
            return shape;
        }
        OdlMessageForTests=(_,text)=>throw new IOException(text);
        OdlConfirmForTests=(_,_)=>Task.FromResult(true);
        var clock=Stopwatch.StartNew();
        async Task Panel()
        {
            OpenFinishes();await Task.Delay(450);
            Check(_finishButtons.Count==8,"Panneau absent");
            _selectionService.ReplaceSelection([]);
        }
        async Task Click(int index)
        {
            var button=_finishButtons[index];button.BringIntoView();await Task.Delay(220);
            Check(button.IsEffectivelyVisible,"Bouton masqué");
            var point=button.PointToScreen(new Avalonia.Point(button.Bounds.Width/2,button.Bounds.Height/2));
            clock.Restart();
            await DragWindowPoint(point,0,0);
            await Task.Delay(100);
        }
        async Task SaveReopen(string name)
        {
            var path=PathOf(name+".odl");
            OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(path);
            Check(await SaveDocumentAsync(true),"Sauvegarde "+name);
            await CloseCurrentDocumentAsync();await OpenOdlProjectAsync(path);
            Check(((Document)_viewModel!.Document).Finishes!=null,"Finitions absentes "+name);
            note("Relu "+name);
        }
        if(mode=="fin-026-B"&&Environment.GetEnvironmentVariable("ODL_026_REPRISE") is {} root)
        {
            await PremiumProof(root,folder,note);
            return;
        }
        if(mode is "fin-026-A" or "fin-026-B" or "fin-026-C")
        {
            await CreateStudio007("ac-ks-audi-sport-quattro-rally");
            var pane=_studio007??throw new IOException("Atelier absent");
            var doc=pane.Doc;
            var project=doc.Livery!;
            var size=RasterSize(project);
            async Task WaitFor(Func<bool> ready)
            {
                for(int n=0;n<400&&!ready();n++){if(pane.Error!=null)throw new IOException(pane.Error);await Task.Delay(60);}
                Check(ready(),pane.Status());
            }
            await WaitFor(()=>pane.Received>0);
            var layer=new Layer("Témoin");
            doc.AddLayer(layer);doc.ActiveLayerId=layer.Id;
            var box=Box(doc,"Rouge","#BF122A",.45,.45,.18,.18);
            Box(doc,"Autre rouge","#BF122A",.72,.45,.08,.08);
            doc.NotifyModified();RedrawShapes();
            await Task.Delay(700);
            note(mode+" "+size);
            var zone=PixelSelection.Shape(size.Width,size.Height,RasterTool.Rectangle,
                [new(size.Width*.35f,size.Height*.35f),new(size.Width*.55f,size.Height*.55f)]);
            bool engine=Environment.GetEnvironmentVariable("ODL_026_ENGINE")=="1";
            if(engine&&mode=="fin-026-A")
            {
                var coverage=GetUvCoverage(doc,project,size);
                Check(coverage is {UsesMesh:true,HasPixels:true},"Grille UV vide "+_catalogUvError);
                for(int y=16;y<size.Height;y+=32)
                for(int x=16;x<size.Width;x+=32)
                {
                    if(!pane.Car.Allowed((x+.5)/size.Width,(y+.5)/size.Height))continue;
                    var result=FindUvIslands(doc,project,size,x,y);
                    if(result.Blocked||result.Candidates.Length!=1)continue;
                    PickUvIsland(doc,project,size,x,y,0);
                    Check(_chosenUvIslands.Length==1&&_pixelSelection?.Coverage[y*size.Width+x]>0,"Îlot incohérent");
                    note($"Moteur UV · îlot {x} {y}");goto found;
                }
                throw new IOException("Aucune face UV isolable.");
                found:
                var picked=_pixelSelection;
                SetPixelSelection(zone);
                Check(ReferenceEquals(_lastPixels,picked)&&_lastPixelAtlas==CurrentIslandAtlas(doc,project),"Atlas précédent");
                var countBefore=doc.Layers.Count;
                CopyPixelArea(true);
                Check(doc.Layers.Count==countBefore+1&&_rasterTarget?.Shapes.Count>0,"Copie vers calque");
                var copied=_rasterTarget!;
                var beforeMask=doc.Livery!;
                doc.Livery=WithRasterSettings(beforeMask,beforeMask.Settings(copied) with {Composition=new(MaskDensity:.8)});
                ApplyRasterLayerMask(doc,copied,false);
                var originalMask=RasterPaintLayers.Mask(copied)!.Id;
                Check(doc.Livery.Settings(copied).Composition?.Mask==originalMask,"Masque de départ");
                DuplicateRasterLayer(doc,doc.Livery,copied);
                var duplicatedMask=RasterPaintLayers.Mask(_rasterTarget!)!.Id;
                Check(duplicatedMask!=originalMask&&doc.Livery!.Settings(_rasterTarget!).Composition?.Mask==duplicatedMask,"Masque de copie");
                doc.History.Undo();
                doc.History.Undo();
                doc.History.Undo();
                Check(doc.Layers.Count==countBefore,"Annuler la copie");
                RefreshAfterHistory();
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(()=>{},Avalonia.Threading.DispatcherPriority.ApplicationIdle);
                note($"État après annulation · E/S {_odlIoBusy}, actif {IsEnabled}, dialogues "+string.Join(", ",OwnedWindows.Where(w=>w.IsDialog).Select(w=>w.Title)));
                Check(!_odlIoBusy&&IsEnabled&&!OwnedWindows.Any(w=>w.IsDialog),"Éditeur indisponible après annulation");
                note("Copie, masque indépendant et annulations terminées");
                var stroke=new RasterPaintStroke(64,64,new System.Collections.Generic.Dictionary<PaintTile,ImageShape>(),PixelSelection.Shape(64,64,RasterTool.Rectangle,
                    [new(0,0),new(32,64)]).Coverage,RasterTool.Brush,_rasterBrush,VectorColor.Parse("#FF0000"));
                stroke.StampSource=(x,y)=>new((byte)x,(byte)y,211,255);
                stroke.Move(new(32,32),1);
                var tile=stroke.Finish(new(0,0))!.CopyRgba();
                Check(tile[4*(32*64+25)+2]==211&&tile[4*(32*64+34)+3]==0,"Tampon et sélection");
                foreach(var kind in Enum.GetValues<GraphicKind>())
                {
                    using var bitmap=new SkiaSharp.SKBitmap(64,64,SkiaSharp.SKColorType.Rgba8888,SkiaSharp.SKAlphaType.Premul);
                    bitmap.Erase(SkiaSharp.SKColors.Red);
                    GraphicRendering.Apply(bitmap,new([new(kind,Grid:new int[18])]),new PixelRect(0,0,64,64),64,64,1);
                }
                note("Tampon, limite et exécution des opérations graphiques sur tuile");return;
            }
            if(mode=="fin-026-A")
            {
                PixelPoint PointAt(double u,double v)=>CanvasViewport.InteractionSurface.PointToScreen(
                    RasterScreen(new((float)(u*size.Width),(float)(v*size.Height)),doc,size));
                async Task Gesture(RasterTool tool,double u,double v,double x,double y)
                {
                    if(_rasterTool!=tool){SetRasterTool(tool);await Task.Delay(400);}
                    var a=PointAt(u,v);var b=PointAt(x,y);
                    await DragWindowPoint(a,b.X-a.X,b.Y-a.Y,tool==RasterTool.Lasso);
                    await Task.Delay(120);
                }
                bool Has(double u,double v)=>_pixelSelection?.Coverage[(int)(size.Height*v)*size.Width+(int)(size.Width*u)]>0;
                if(Environment.GetEnvironmentVariable("ODL_026_UV_ONLY")!="1")
                {
                await Gesture(RasterTool.Rectangle,.3,.3,.5,.5);
                Check(Has(.4,.4)&&!Has(.56,.4),"Rectangle");note("Rectangle");
                _pixelSelectionOperation=PixelSelectionOperation.Add;
                await Gesture(RasterTool.Ellipse,.45,.3,.65,.5);
                Check(Has(.4,.4)&&Has(.56,.4),"Ellipse +");
                _pixelSelectionOperation=PixelSelectionOperation.Subtract;
                await Gesture(RasterTool.Rectangle,.36,.36,.44,.44);
                Check(!Has(.4,.4)&&Has(.56,.4),"Soustraction");
                _pixelSelectionOperation=PixelSelectionOperation.Intersect;
                await Gesture(RasterTool.Rectangle,.5,.34,.6,.46);
                Check(!Has(.33,.4)&&Has(.56,.4),"Intersection");note("Ellipse et combinaisons");
                _pixelSelectionOperation=PixelSelectionOperation.Replace;
                foreach(var tool in new[]{RasterTool.Polygon,RasterTool.UvAssist})
                {
                    SetPixelSelection(null);
                    foreach(var (u,v) in new[]{(.3,.3),(.6,.3),(.45,.6),(.3,.3)})
                    {
                        await Gesture(tool,u,v,u,v);
                        note(tool+" "+string.Join(" ",_rasterPoints)+" "+_rasterStatus?.Text);
                    }
                    Check(Has(.45,.4),tool.ToString());note(tool.ToString());
                }
                SetPixelSelection(null);
                await Gesture(RasterTool.Lasso,.3,.3,.6,.6);
                Check(Has(.5,.4)&&!Has(.4,.5),"Lasso");note("Lasso");
                await Gesture(RasterTool.Wand,.45,.45,.45,.45);
                Check(Has(.45,.45)&&!Has(.72,.45),"Baguette");note("Baguette");
                await Gesture(RasterTool.Color,.45,.45,.45,.45);
                Check(Has(.45,.45)&&Has(.72,.45),"Couleur");note("Couleur");
                ChangePixelSelection(p=>p.Smooth(2).Filter(2,SelectionFilter.Feather));
                AddRasterLayer();
                var paint=_rasterTarget!;
                ApplyRasterLayerMask(doc,paint,false);
                Check(RasterPaintLayers.Mask(paint)!=null,"Masque");
                await Gesture(RasterTool.Brush,.43,.45,.47,.45);
                Check(RasterPaintLayers.Read(doc,paint.Shapes,size.Width,size.Height).Count>0,"Pinceau");
                note("Masque et pinceau");
                CopyPixelArea(true);
                Check(_rasterTarget!=paint&&_rasterTarget?.Shapes.Count>0,"Calque depuis sélection");
                var tiles=_rasterTarget!.Shapes.ToArray();
                var p=doc.Livery!;
                byte[] Render()=>CaptureLiveryPaint(doc,doc.Livery!,null,256,256,preserveAlpha:true,applyUvPadding:false);
                var before=Render();
                var grid=new int[18];grid[8]=48;
                var effects=new GraphicStack([new(GraphicKind.Warp,Grid:grid),new(GraphicKind.Shadow),
                    new(GraphicKind.Blur),new(GraphicKind.Negative)]);
                var settings=p.Settings(_rasterTarget);
                doc.Livery=WithRasterSettings(p,settings with {Composition=new(Graphics:effects)});
                Check(!Render().SequenceEqual(before),"Pile graphique");
                doc.Livery=p;
                Check(Render().SequenceEqual(before)&&tiles.SequenceEqual(_rasterTarget.Shapes),"Source intacte");
                AddAdjustmentLayer(GraphicKind.Negative);
                Check(!Render().SequenceEqual(before),"Calque de réglage");
                doc.History.Undo();
                Check(Render().SequenceEqual(before),"Annulation du réglage");
                note("Calque, réglage, déformation, effet, filtre et sources");
                }
                SetPixelSelection(null);
                for(int i=2;i<19&&_chosenUvIslands.Length==0;i++)
                for(int j=2;j<19&&_chosenUvIslands.Length==0;j++)
                {
                    var hit=FindUvIslands(doc,doc.Livery!,size,size.Width*i/20,size.Height*j/20);
                    if(!hit.Blocked&&hit.Candidates.Length==1)
                    {
                        await Gesture(RasterTool.Island,i/20d,j/20d,i/20d,j/20d);
                        if(_chosenUvIslands.Length==1)
                        {
                            Check(_chosenUvIslands[0].Id==hit.Candidates[0].Id&&Has(i/20d,j/20d),"Cible UV du clic");
                            note($"Clic Windows UV {i}/20, {j}/20");
                            doc.History.Undo();
                            Check(_chosenUvIslands.Length==0&&_pixelSelection==null,"Annulation îlot");
                            doc.History.Redo();
                            Check(Has(i/20d,j/20d),"Rétablissement îlot");
                        }
                    }
                }
                Check(_chosenUvIslands.Length==1,"Îlot géométrique absent "+_catalogUvError+" "+_uvPaintCache?.Model+" "+_uvPaintCache?.Result?.UsesMesh+" "+_rasterStatus?.Text);note("Îlot");
                return;
            }
            if(mode=="fin-026-B")
            {
                ApplyFinish(doc,[layer.Id],CarFinish.Presets[1]);
                Check(doc.Finishes!.Resolve(doc,layer,box)==CarFinish.Presets[1],"Parent");
                ApplyFinish(doc,[box.Id],CarFinish.Presets[2]);
                ApplyFinish(doc,[layer.Id],CarFinish.Presets[0]);
                Check(doc.Finishes!.Resolve(doc,layer,box)==CarFinish.Presets[2],"Local");
                ApplyFinish(doc,[box.Id],null);
                Check(doc.Finishes!.Resolve(doc,layer,box)==CarFinish.Presets[0],"Retour parent");
                note("Héritage");
                var referenceBefore=doc.Finishes;
                SetPixelSelection(zone);await Panel();
                foreach(var index in new[]{0,2,6})
                {
                    var rev=pane.FinishRevision;
                    if(engine)_finishButtons[index].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    else await Click(index);
                    Check(doc.Finishes?.Areas?.Length==1,"Destination locale "+index);
                    await WaitFor(()=>pane.FinishRevision>rev);
                    var maps=await GenerateFinishes(doc,256,256);
                    int allowed=0,blocked=0;
                    for(int y=91;y<140;y++)
                    for(int x=91;x<140;x++)
                    {
                        bool editable=pane.Car.Allowed((x+.5)/256,(y+.5)/256);
                        if(editable)allowed++;else blocked++;
                        Check(maps.Surface[4*(y*256+x)]==FinishMaps.Unit(editable?CarFinish.Presets[index].Rough:22),
                            $"Isolation {index} en {x},{y}, autorisé {editable}, valeur {maps.Surface[4*(y*256+x)]}");
                    }
                    Check(allowed>0&&maps.Surface[4*(110*256+180)]==FinishMaps.Unit(22),"Voisin "+index);
                    note($"Pixels autorisés {allowed}, protégés {blocked}");
                    note("Studio "+index);
                }
                var id=doc.Finishes!.Areas!.Single().Id;
                var pose=pane.Pose.ToString();
                var currentFinish=doc.Finishes;
                var oldRevision=pane.FinishRevision;
                pane.CompareSurface(true,referenceBefore);
                await WaitFor(()=>pane.FinishRevision>oldRevision);
                oldRevision=pane.FinishRevision;
                pane.CompareSurface(false,null);
                await WaitFor(()=>pane.FinishRevision>oldRevision);
                Check(ReferenceEquals(currentFinish,doc.Finishes),"Comparaison sans modification");
                Check(pose==pane.Pose.ToString(),"Cadrage");
                doc.History.Undo();Check(doc.Finishes!.Values[id].Kind==FinishKind.Matte,"Annuler");
                doc.History.Redo();Check(doc.Finishes!.Values[id].Kind==FinishKind.Carbon,"Rétablir");
                var top=new Layer("Écrêté");doc.AddLayer(top);doc.ActiveLayerId=top.Id;
                Box(doc,"Bleu","#1144CC",.5,.5,1,1);
                doc.Livery=WithRasterSettings(project,project.Settings(top) with {Composition=new(ClipLayer:layer.Id)});
                doc.NotifyModified();RedrawShapes();
                byte[] Capture(Document d)=>CaptureLiveryPaint(d,d.Livery!,null,256,256,preserveAlpha:true,applyUvPadding:false);
                var rgb=Capture(doc);
                Check(rgb[4*(110*256+110)+2]==204&&rgb[4*(110*256+160)+2]!=204,"Écrêtage");
                note("Écrêtage et historique");
                var master=Box(doc,"Maître","#F1F1F1",.15,.2,.05,.05);
                var instance=new LinkedCloneShape(master.Id,id=>id==master.Id?master:null,new CloneTransform(16,12,25));
                top.AddShape(instance);
                var placement=instance.Transform;
                master.VisualStyle.FillColor=VectorColor.Parse("#00FF00");
                Check(instance.Materialize().VisualStyle.FillColor.G==255&&instance.Transform==placement,"Instance");
                var style=new GraphicStack([new(GraphicKind.Light,12),new(GraphicKind.Sharpen)]);
                var styled=doc.Livery!.Settings(top);
                doc.Livery=WithRasterSettings(doc.Livery,styled with {Composition=styled.Composition! with {Graphics=style}});
                var duplicate=_objectBrowser!.DuplicateLayer(top);
                Check(doc.Livery.Settings(duplicate).Composition==doc.Livery.Settings(top).Composition,"Copie du style");
                doc.History.Undo();
                Check(!doc.Layers.Contains(duplicate)&&doc.Livery.Settings(duplicate).Composition==null,"Annuler la copie du style");
                var variant=new LiveryVariant("Endurance","Pilote","68","FR","Sponsor","GT",VariantId:Guid.NewGuid(),
                    Composition:VariantComposition.Capture(doc,doc.Livery));
                doc.Livery=doc.Livery with {Variants=[variant]};
                doc.NotifyModified();
                var snapshot=TakeSnapshot(doc);
                var restored=OdlGraphMapper.Restore(snapshot);
                Check(restored.Livery?.Variants.Single().Composition?.Finishes?.Areas?.Length==1,"Instantané");
                rgb=Capture(doc);
                var preset=new ToolPreset(Guid.NewGuid(),"Essai","Styles",true,null,style);
                var reread=System.Text.Json.JsonSerializer.Deserialize<ToolPreset>(System.Text.Json.JsonSerializer.Serialize(preset));
                Check(reread?.Style?.Items.Length==2,"Préréglage");
                note("Maître, instance, variante, instantané et sérialisation du style");
                await SaveReopen("Zone");
                var reopened=(Document)_viewModel!.Document;
                Check(reopened.Finishes!.Areas!.Single().Id==id&&Capture(reopened).SequenceEqual(rgb),"Relecture");
                return;
            }
            foreach(var game in new[]{"ac","ams2","pmr","acevo","acr","lmu"})
                Check(FinishNotice(game).StartsWith(game is "acr" or "lmu" or "acevo"?"Converti":"Finitions Studio"),game);
            byte[] Texture()=>CaptureLiveryPaint(doc,project,null,size.Width,size.Height,preserveAlpha:true,applyUvPadding:false);
            var clean=Texture();SetPixelSelection(zone);
            Check(clean.SequenceEqual(Texture()),"Repères");
            var group=new GroupShape([box.Clone(),layer.Shapes.Last().Clone()],name:"Lot");
            layer.AddShape(group);
            var original=ExportObjectPng(doc,group,size.Width,size.Height);
            var changed=project with {ObjectGraphics=new(){[group.Id]=new([new(GraphicKind.Negative)])}};
            doc.Livery=changed;
            var saved=VariantComposition.Capture(doc,changed);
            var variantC=new LiveryVariant("Essai","Pilote","1","FR","","GT",Composition:saved);
            var png=ExportObjectPng(doc,group,size.Width,size.Height);
            Check(!original.SequenceEqual(png),"Effet de groupe absent");
            await File.WriteAllBytesAsync(PathOf("Groupe.png"),png);
            var groupImage=LiveryTextures.ReadRenderedPng(await File.ReadAllBytesAsync(PathOf("Groupe.png")));
            Check((groupImage.Width,groupImage.Height)==size,"Dimensions du groupe");
            doc.Livery=project;
            var export=CaptureLiveryPaint(doc,project,null,size.Width,size.Height,variantC,preserveAlpha:true,applyUvPadding:false);
            Check(!export.SequenceEqual(Texture()),"Effets de variante");
            var bytesVariant=LiveryTextures.EncodePng(size.Width,size.Height,export);
            await File.WriteAllBytesAsync(PathOf("Variante.png"),bytesVariant);
            var resultVariant=LiveryTextures.ReadRenderedPng(await File.ReadAllBytesAsync(PathOf("Variante.png")));
            Check((resultVariant.Width,resultVariant.Height)==size,"Dimensions de variante");
            note("PNG de groupe et variante, effets et dimensions relus");
            ApplyFinish(doc,[Guid.Empty],CarFinish.Presets[2]);
            var output=(await GenerateFinishes(doc,size.Width,size.Height)).Evo(null);
            Check(output.Count==4,"Cartes EVO");
            foreach(var (file,bytes) in output)
            {
                await File.WriteAllBytesAsync(PathOf(file),bytes);
                var image=LiveryTextures.ReadRenderedPng(await File.ReadAllBytesAsync(PathOf(file)));
                Check((image.Width,image.Height)==size,"Résolution "+file);
            }
            note("Six profils, repères et quatre cartes EVO relues "+size);
            return;
        }
        if(mode=="fin-studio")
        {
            await CreateStudio007("ac-ks-audi-sport-quattro-rally");
            var pane=_studio007!;var doc=pane.Doc;
            async Task Wait(Func<bool> done)
            {
                for(int n=0;n<290&&!done();n++){if(pane.Error!=null)throw new IOException(pane.Error);await Task.Delay(60);}
                Check(done(),"Synchronisation matière "+pane.Status());
            }
            await Wait(()=>pane.Received>0);
            await Panel();
            var initial=pane.Received;
            Box(doc,"Base témoin rouge","#A50719",.5,.5,1,1);
            doc.NotifyModified();RedrawShapes();await Wait(()=>pane.Received>initial);
            pane.View("avant");await Task.Delay(500);var pose=pane.Pose.ToString();
            var hash=pane.Hash;
            await shot("panneau");
            foreach(var index in new[]{0,2,1,4,6,3})
            {
                var old=pane.FinishRevision;
                await Click(index);
                Check(doc.Finishes?.Values[Guid.Empty].Kind==(FinishKind)index,"Sélection finition "+index);
                await Wait(()=>pane.FinishRevision>old);
                Check(pane.Error==null,pane.Error??"Rendu WebGL");
                save("clic-"+index,new{avecGeste=clock.ElapsedMilliseconds,rendu=pane.FinishMs});
                Check(hash==pane.Hash&&pose==pane.Pose.ToString(),"Couleur ou caméra");
                await shot("matiere-"+index);
                note("Finition "+index);
            }
            var rev=pane.FinishRevision;
            var red=CarFinish.Presets[3] with{Rough=17,Strength=91,Tint="#FFB1A1"};
            ApplyFinish(doc,[Guid.Empty],red);
            await Wait(()=>pane.FinishRevision>rev);
            doc.History.Undo();Check(doc.Finishes!.Values[Guid.Empty].Rough==26,"Annuler");
            doc.History.Redo();Check(doc.Finishes!.Values[Guid.Empty]==red,"Rétablir");
            var carbon=Box(doc,"Capot carbone","#232328",.278,.373,.27,.273);
            var logo=Box(doc,"Emblème","#F4F4F4",.3,.36,.076,.065);
            var stripe=new TextShape(new Core.Point(doc.WidthMm*.515,doc.HeightMm*.62),"S1","Arial",95,true,true);
            stripe.VisualStyle.FillEnabled=true;stripe.VisualStyle.FillColor=VectorColor.Parse("#FAF6F1");doc.ActiveLayer.AddShape(stripe);
            ApplyFinish(doc,[carbon.Id],CarFinish.Presets[6]);
            ApplyFinish(doc,[logo.Id,stripe.Id],CarFinish.Presets[5]);
            doc.NotifyModified();RedrawShapes();rev=pane.FinishRevision;
            await Wait(()=>pane.FinishRevision>rev&&pane.Sent==pane.Received);
            var before=await GenerateFinishes(doc,2048,2048);
            int Get(FinishMaps map,double u)=>map.Surface[4*((int)(.36*2048)*2048+(int)(u*2048))+1];
            note("Métal "+Get(before,.3));
            Check(Get(before,.3)==FinishMaps.Unit(97),"Chrome");
            rev=pane.FinishRevision;
            logo.Translate(-.09*doc.WidthMm,0);doc.NotifyModified();RedrawShapes();
            await Wait(()=>pane.FinishRevision>rev&&pane.Sent==pane.Received);
            var after=await GenerateFinishes(doc,2048,2048);
            Check(Get(after,.3)==FinishMaps.Unit(16)&&Get(after,.21)==FinishMaps.Unit(97),"Suivi masque");
            save("masque",new{avant=Get(before,.3),ancien=Get(after,.3),nouveau=Get(after,.21),transferts=pane.Sent});
            await shot("plusieurs");
            pane.Compare(true);await shot("avant");pane.Compare(false);await shot("apres");
            FinishLibrary.Save([new(Guid.NewGuid(),"Grenat 17","Peintures",true,red)]);
            _materialShelf!.IsExpanded=true;await Task.Delay(400);_materialShelf.BringIntoView();await shot("bibliotheque");
            _materialShelf.IsExpanded=false;
            await SaveReopen("Audi-S1");
            Check(((Document)_viewModel!.Document).Finishes!.Values.Count==4,"Objets relus");
            return;
        }
        if(mode=="fin-rally")
        {
            var path=Environment.GetEnvironmentVariable("ODL_DDS_RALLY")!;
            await OpenProjectAsync(suppliedPath:path);
            var doc=(Document)_viewModel!.Document;
            save("ouverture4K",clock.ElapsedMilliseconds);
            await Panel();FitWorkshopPage(doc);await Click(0);await shot("rally-brillant");
            await Click(2);Check(doc.Finishes?.Values[Guid.Empty].Kind==FinishKind.Matte,"Rally mat");
            var logo=new TextShape(new Core.Point(doc.WidthMm*.5,doc.HeightMm*.4),"RALLY   84","Arial",95,true,true);
            logo.VisualStyle.FillEnabled=true;logo.VisualStyle.FillColor=VectorColor.Parse("#FFF2D6");
            doc.ActiveLayer.AddShape(logo);
            ApplyFinish(doc,[logo.Id],CarFinish.Presets[0]);
            doc.NotifyModified();RedrawShapes();await shot("rally-mat");
            clock.Restart();var map=await GenerateFinishes(doc,4096,4096);
            save("cartes4K",clock.ElapsedMilliseconds);
            var rough=map.Channel(0);
            Check(rough.Any(v=>v==FinishMaps.Unit(22))&&rough.Any(v=>v==FinishMaps.Unit(88)),"Contraste mat brillant");
            await File.WriteAllBytesAsync(PathOf("rugosite.png"),LiveryTextures.EncodePng(4096,4096,rough));
            clock.Restart();
            var files=await Task.Run(()=>map.Rally(null));
            foreach(var (file,bytes) in files)await File.WriteAllBytesAsync(PathOf(file),bytes);
            save("rallyDDS",new{ms=clock.ElapsedMilliseconds,cartes=files.Keys});
            var origin=Path.GetDirectoryName(path)!;
            var package=files.ToDictionary();
            foreach(var file in new[]{"body_livery_albedo.dds","icon.png","livery.json"})
                package.Add(file,await File.ReadAllBytesAsync(Path.Combine(origin,file)));
            await Task.Run(()=>LiveryGuideTransfer.VerifyRally(doc.OdlId,"AudiQuattroGr4",package));
            save("installationIsolee",true);
            await SaveReopen("Audi-Rally-4K");
            return;
        }
        if(mode=="fin-lmu")
        {
            await OpenOdlProjectAsync(Environment.GetEnvironmentVariable("ODL_LMU")!);
            var doc=(Document)_viewModel!.Document;
            var project=doc.Livery!;var profile=LiveryGames.Get(project);
            note(project.Vehicle+" "+project.Width);
            var shelf=FinishLibrary.Load();
            Check(shelf.Any(x=>x.Name=="Grenat 17"&&x.Material.Rough==17),"Réouverture bibliothèque");
            ApplyFinish(doc,[Guid.Empty],shelf.First(x=>x.Name=="Grenat 17").Material);
            Check(doc.Finishes!.Values[Guid.Empty].Rough==17,"Réemploi");
            await Panel();await Click(0);
            Check(doc.Finishes!.Values[Guid.Empty].Kind==FinishKind.Gloss,"Base brillante");
            var layer=new Layer("Témoin de finition");doc.AddLayer(layer);doc.ActiveLayerId=layer.Id;
            var area=Box(doc,"Décor mat","#BA1935",.5,.5,.75,.084);
            ApplyFinish(doc,[area.Id],CarFinish.Presets[2]);doc.NotifyModified();RedrawShapes();
            await shot("corvette");
            var errors=PrepareLiveryPaint(doc,project,profile,null,out var paint,out var regions);
            Check(errors.Count==0,string.Join(", ",errors));
            clock.Restart();
            var (modified,_)=await FinishOutput(doc,project,null,regions,null);
            Check(LiveryTextures.FirstInvalidLmuRegionPixel(modified!)<0,"Palette LMU");
            var original=regions!.CopyRgba();var updated=modified!.CopyRgba();
            var overlay=LiveryTextures.TechnicalImage(doc,project.ProtectedLayer,project.ProtectedHash)!.CopyRgba();
            int changed=0,protectedPixels=0;
            for(int i=0;i<updated.Length;i+=4)
            {
                if(overlay[i+3]>0)protectedPixels++;
                if(original.AsSpan(i,4).SequenceEqual(updated.AsSpan(i,4)))continue;
                Check(overlay[i+3]==0&&updated[i+1]==255&&original[i]==0&&original[i+1]==0&&original[i+2]==0,"Protection LMU");
                changed++;
            }
            Check(changed>0,"Aucune région modifiée");
            var output=profile.Encode(project,paint!,modified);
            foreach(var (file,bytes) in output)await File.WriteAllBytesAsync(PathOf(file),bytes);
            await File.WriteAllBytesAsync(PathOf("regions.png"),LiveryTextures.EncodePng(project.Width,project.Height,updated));
            save("LMU",new{project.Vehicle,project.Width,changed,protectedPixels,ms=clock.ElapsedMilliseconds,fichiers=output.Keys});
            await Task.Run(()=>LiveryGuideTransfer.VerifyPair(folder,output));
            save("installationIsolee",true);
            await SaveReopen("Corvette-LMU");return;
        }
        if(mode=="fin-compat")
        {
            foreach(var version in new[]{6,7})
            {
                var path=Environment.GetEnvironmentVariable("ODL_V"+version)!;
                clock.Restart();await OpenOdlProjectAsync(path);var ms=clock.ElapsedMilliseconds;
                var doc=(Document)_viewModel!.Document;
                Check(doc.Finishes==null,"Finition automatique");
                var pixels=CaptureRasterExport(RasterExportScope.Document).ReadTextureBytes(768,768,new PixelRect(0,0,768,768));
                var original=doc.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).OfType<ImageShape>().FirstOrDefault(i=>i.DdsOriginal!=null)?.DdsOriginal;
                Check(version!=7||original!=null,"Source V7");
                var count=doc.Layers.Count;
                ApplyFinish(doc,[Guid.Empty],CarFinish.Presets[1]);await SaveReopen("compat-"+version);
                doc=(Document)_viewModel!.Document;
                var check=CaptureRasterExport(RasterExportScope.Document).ReadTextureBytes(768,768,new PixelRect(0,0,768,768));
                Check(pixels.SequenceEqual(check)&&doc.Layers.Count==count,"Couleur V"+version);
                if(original!=null)Check(doc.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).OfType<ImageShape>()
                    .Any(i=>i.DdsOriginal!=null&&i.DdsOriginal.Bytes.SequenceEqual(original.Bytes)),"DDS relu");
                save("V"+version,new{ms,count,rgbaIdentique=true});
                await CloseCurrentDocumentAsync();
            }
            return;
        }
        if(mode=="fin-alpha")
        {
            await NewProjectAsync();
            var doc=(Document)_viewModel!.Document;
            var raw=new byte[512*512*4];
            for(int y=0;y<512;y++)for(int x=0;x<512;x++)
            {
                int i=4*(512*y+x);
                raw[i]=241;raw[i+1]=211;raw[i+2]=92;
                raw[i+3]=x<170?(byte)0:x<340?(byte)128:(byte)255;
            }
            var png=LiveryTextures.EncodePng(512,512,raw);
            var path=PathOf("alpha.png");File.WriteAllBytes(path,png);
            var picture=(ImageShape)new RasterImporter().Import(path).ActiveLayer.Shapes.Single();
            doc.PageBounds=new(0,0,picture.Pixels.WidthMm,picture.Pixels.HeightMm);
            var bounds=picture.GetWorldBounds();
            picture.Translate(doc.PageBounds.CenterX-bounds.CenterX,doc.PageBounds.CenterY-bounds.CenterY);
            var group=new GroupShape([picture],name:"Groupe alpha");
            doc.ActiveLayer.AddShape(group);doc.NotifyModified();RedrawShapes();
            await Panel();
            ApplyFinish(doc,[Guid.Empty],CarFinish.Presets[2]);
            ApplyFinish(doc,[doc.ActiveLayer.Id],CarFinish.Presets[1]);
            ApplyFinish(doc,[group.Id],CarFinish.Presets[0]);
            ApplyFinish(doc,[picture.Id],CarFinish.Presets[5]);
            var map=await GenerateFinishes(doc,512,512);
            byte Rough(FinishMaps m,int x)=>m.Surface[4*(512*256+x)];
            var values=new[]{(int)Rough(map,64),Rough(map,256),Rough(map,444)};
            note("Alpha "+string.Join(",",values));
            Check(values[0]==224&&values[1] is >=122 and <=125&&values[2]==23,"Canal alpha");
            var files=await Task.Run(()=>map.Evo(null));
            var imported=files["EXT_Skin_M.png"];
            Check(ReferenceEquals(map.Evo(files)["EXT_Skin_M.png"],imported),"Carte importée");
            foreach(var pair in files)await File.WriteAllBytesAsync(PathOf(pair.Key),pair.Value);
            ApplyFinish(doc,[picture.Id],null);
            Check(Rough(await GenerateFinishes(doc,512,512),444)==56,"Héritage groupe");
            ApplyFinish(doc,[group.Id],null);
            Check(Rough(await GenerateFinishes(doc,512,512),444)==112,"Héritage calque");
            group.IsVisible=false;
            Check(Rough(await GenerateFinishes(doc,512,512),444)==224,"Objet caché");
            group.IsVisible=true;
            ApplyFinish(doc,[group.Id],CarFinish.Presets[0]);
            FitWorkshopPage(doc);
            _mapShelf!.IsExpanded=true;await Task.Delay(350);
            _mapShelf.BringIntoView();
            var button=_mapShelf.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()=="Aperçu");
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(450);await shot("cartes");
            save("alpha",new{values,files=files.Keys,masque=true,heritage=true});
            await SaveReopen("Sans-modele");
            return;
        }
        throw new InvalidDataException(mode);
    }
}
