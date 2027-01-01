// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task PremiumProof(string root,string folder,Action<string> note)
    {
        static void Require(bool ok,string name){if(!ok)throw new IOException(name);}
        var store=new OdlFileStore();
        string output=Path.Combine(folder,"Profil","Relecture");
        Directory.CreateDirectory(output);
        var cases=Environment.GetEnvironmentVariable("ODL_026_CASES")??"HGM";
        note("Reprise B "+cases);
        if(cases.Contains('T'))
        {
            var loaded=await store.LoadAsync(Path.Combine(folder,"Zone.odl"));
            var d=loaded.Project.Document;
            using var master=VariantThumbnail(d,d.Livery!,null);
            using var pilot=VariantThumbnail(d,d.Livery!,d.Livery!.Variants.Single());
            Require(master.PixelSize==pilot.PixelSize&&master.PixelSize.Width==400,"Comparaison de variantes");
            note("Comparaison · maître et variante du témoin Zone.odl relus à la même échelle");
        }
        if(cases.Contains('I'))
        {
            foreach(var kind in new[]{GraphicKind.Warp,GraphicKind.Crop})
            {
                var dialog=LiveryDialog("Propriétés",out var panel);
                GraphicStack? draft=null;
                var editor=(Expander)GraphicProperties(new([new(kind,Amount:0)]),value=>draft=value);
                panel.Children.Add(editor);
                var showing=dialog.ShowDialog(this);
                try
                {
                    editor.IsExpanded=true;
                    await Task.Delay(300);
                    var details=editor.GetVisualDescendants().OfType<Expander>().First();
                    details.IsExpanded=true;
                    await Task.Delay(400);
                    var board=details.GetVisualDescendants().OfType<Canvas>().Single(c=>c.Name=="GraphicHandles");
                    board.BringIntoView();
                    await Task.Delay(400);
                    double start=kind==GraphicKind.Warp?120:10;
                    var position=board.PointToScreen(new(start,start));
                    await DragWindowPoint(position,19,14,target:dialog);
                    var apply=details.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Appliquer");
                    apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    var op=draft!.Items.Single();
                    Require(kind==GraphicKind.Warp?op.Grid![8]>0&&op.Grid[9]>0:op.Controls![0]>0&&op.Controls[1]>0,"Poignées "+kind);
                    note("Glisser Windows et validation · "+kind);
                }
                finally{dialog.Close();await showing;}
            }
        }
        if(cases.Contains('H'))
        foreach(var file in new[]{"odl-git-dependencies-003/preuves/windows-3d/CarConcept-47.odl","avalonia-checkpoint-001/resource-check/mot-fill/mot-fill.odl"})
        {
            var path=Path.Combine(root,file);
            var prior=await store.LoadAsync(path);
            var original=prior.Project.Document;
            var old=OdlGraphMapper.Capture(original);
            var id=Guid.NewGuid();
            var mask=UvProfileMask.From(PixelSelection.All(16,16));
            var finishes=original.Finishes;
            original.Finishes=new(new(){[id]=CarFinish.Presets[1]},[new(id,16,16,mask)]);
            var copy=SnapshotPath(output,Guid.NewGuid().ToString("N"));
            await store.SaveAsync(copy,TakeSnapshot(original),null);
            var read=(await store.LoadAsync(copy)).Project;
            Require(read.SchemaVersion==12&&read.Document.Finishes!.Areas!.Single().Id==id,"Conversion 12");
            read.Document.Finishes=finishes;
            var after=OdlGraphMapper.Capture(read.Document);
            Require(OdlArchive.Equivalent(JsonSerializer.SerializeToElement(old.Scene,OdlArchive.Json),
                JsonSerializer.SerializeToElement(after.Scene,OdlArchive.Json))&&old.Blobs.Count==after.Blobs.Count&&
                old.Blobs.All(x=>after.Blobs.TryGetValue(x.Key,out var bytes)&&bytes.AsSpan().SequenceEqual(x.Value)),"Graphe ou ressources modifiés");
            Require(await store.GetFingerprintAsync(path)==prior.Fingerprint,"Original modifié");
            note($"Historique {Path.GetFileName(file)} V{prior.Project.SchemaVersion} vers V12 · graphe, {old.Blobs.Count} ressources et empreinte source identiques");
            File.Delete(copy);
        }
        if(cases.Contains('G'))
        {
            var identity=new GraphicOperation(GraphicKind.Curve,Amount:0).EditControls();
            var channels=identity.ToArray();channels[9+4]=220;
            var tones=new int[9];tones[4]=40;
            using var tile=new SkiaSharp.SKBitmap(64,64,SkiaSharp.SKColorType.Rgba8888,SkiaSharp.SKAlphaType.Premul);
            tile.Erase(new SkiaSharp.SKColor(128,128,128));
            void Apply(GraphicOperation op)=>GraphicRendering.Apply(tile,new([op]),new(0,0,64,64),64,64,1);
            Apply(new(GraphicKind.Curve,Controls:channels));
            Require(tile.GetPixel(32,32) is {Red:220,Green:128,Blue:128},"Courbes RVB "+tile.GetPixel(32,32));
            Apply(new(GraphicKind.Balance,Controls:tones));
            Require(tile.GetPixel(32,32).Green>150,"Tons moyens");
            Apply(new(GraphicKind.Color,First:"#808080",Blend:RasterBlend.Multiply));
            Require(tile.GetPixel(32,32).Red is >=109 and <=111,"Fusion produit");
            Apply(new(GraphicKind.Crop,Controls:[2500,0,10000,7500]));
            Require(tile.GetPixel(10,32).Alpha==0&&tile.GetPixel(60,32).Alpha==255&&tile.GetPixel(60,58).Alpha==0,"Cadre");
            var grid=new int[18];grid[8]=8;
            Apply(new(GraphicKind.Warp,Grid:grid));
            Require(tile.GetPixel(17,32).Alpha==0,"Déplacement grille");
            note("Courbes, balance, fusion, recadrage et grille vérifiés par pixels");
            using var brush=PresetImage(new(Guid.NewGuid(),"Test","Outils",true,_rasterBrush,null));
            using var effect=PresetImage(new(Guid.NewGuid(),"Test","Styles",true,null,new([new(GraphicKind.Shadow)])));
            Require(brush.PixelSize.Width==200&&effect.PixelSize.Width==200,"Aperçus personnels");
            note("Aperçus de pinceau et style chargés");
        }
        if(cases.Contains('V'))
        {
            await CreateStudio007("ac-ks-audi-sport-quattro-rally");
            var design=_studio007!.Doc;
            var layer=new Layer("Lot");design.AddLayer(layer);design.ActiveLayerId=layer.Id;
            var area=design.PageBounds;
            var source=ImagePixels.FromRgba(2,2,Enumerable.Repeat(new byte[]{151,31,83,255},4).SelectMany(p=>p).ToArray());
            var images=new[]{.3,.7}.Select(x=>new ImageShape(source,new Core.Point(area.Width*x,area.Height*.45))).ToArray();
            var groups=images.Select(i=>new GroupShape([i])).ToArray();
            foreach(var image in images)image.Resize(area.Width*.2,area.Height*.2);
            foreach(var item in groups)layer.AddShape(item);
            SetObjectGraphics(design,design.Livery!,images,new([new(GraphicKind.Light,10)]),false);
            SetObjectGraphics(design,design.Livery!,images,new([new(GraphicKind.Negative)]),true);
            Require(images.All(i=>design.Livery!.ObjectGraphics![i.Id].Items.Length==2&&i.AvailablePixels==source),"Lot d’images");
            design.History.Undo();
            Require(images.All(i=>design.Livery!.ObjectGraphics![i.Id].Items.Length==1),"Annulation du lot");
            design.History.Redo();
            var paths=groups.Select(g=>Path.Combine(output,g.Id+".png")).ToArray();
            ExportPngBatch(paths,i=>ExportObjectPng(design,groups[i],128,128));
            Require(paths.All(f=>LiveryTextures.ReadPng(f).Width==128),"Lot PNG");
            bool refused=false;
            try{ExportPngBatch(paths,_=>throw new Exception("Écrasement"));}catch(IOException){refused=true;}
            Require(refused,"Lot existant");
            foreach(var path in paths)File.Delete(path);
            note("Lot · deux images, effets cumulés, annuler/rétablir, deux groupes PNG relus et réécriture refusée");
            var originalProject=design.Livery!;
            var pilot=new LiveryVariant("Essai","Pilote","68","FR","Sponsor","GT",VariantId:Guid.NewGuid(),
                Composition:VariantComposition.Capture(design,originalProject));
            design.Livery=originalProject with {Variants=[pilot]};
            byte[] Paint(Document d,LiveryVariant target)=>CaptureLiveryPaint(d,d.Livery!,null,128,128,target,preserveAlpha:true,applyUvPadding:false);
            var reference=Paint(design,pilot);
            groups[0].DocumentTransform=DocumentAffine.Translation(area.Width*.18,0);
            ChangeVariant(design,design.Livery,[pilot],0,"Dissocier");
            var detached=design.Livery!.Variants.Single();
            Require(detached.Detached&&reference.SequenceEqual(Paint(design,detached)),"Dissociation");
            ChangeVariant(design,design.Livery,[detached],0,"Dupliquer");
            var dest=SnapshotPath(output,Guid.NewGuid().ToString("N"));
            await store.SaveAsync(dest,TakeSnapshot(design),null);
            var result=(await store.LoadAsync(dest)).Project;
            Require(result.SchemaVersion==12&&result.Document.Livery!.Variants.Length==2&&
                result.Document.Livery.Variants.All(v=>reference.SequenceEqual(Paint(result.Document,v))),"Variantes relues");
            File.Delete(dest);
            note("Variantes dissociée et dupliquée · deux rendus identiques à la référence après relecture V12");
        }
        if(!cases.Contains('M')&&!cases.Contains('S'))return;
        var path3d=Path.Combine(root,"ODL-3D-001/CarConcept-source.glb");
        var model=await Task.Run(()=>PersonalModel.Import(path3d));
        var atlas=model.Atlas!;
        var slot=atlas.Slots.First(s=>s.Index!=atlas.Index&&s.Uv&&!s.Protected);
        var secondary=await Task.Run(()=>model.Space(slot.Index));
        await CreateStudio007(model.Key);
        var first=_studio007!;
        var doc=first.Doc;
        var a=first.Car.Islands!.All.First();
        first.SetIslands(first.Settings with {Selection=[a]});
        var page=NewWorkshopTab(skipHome:true);
        await page.CreateStudio007(secondary.Key,first);
        var other=page._studio007!;
        Require(other.Settings.Session==first.Settings.Session&&other.Settings.Selection is not {Length:>0},"Sélection héritée");
        var b=other.Car.Islands!.All.Last();
        other.SetIslands(other.Settings with {Selection=[b]});
        SelectTab(this);
        if(cases.Contains('S'))
        {
            var before=doc.Livery;
            var path=SnapshotPath(output,Guid.NewGuid().ToString("N"));
            await store.SaveAsync(path,TakeSnapshot(doc),null);
            Require(ReferenceEquals(before,doc.Livery),"Capture a modifié la session source");
            var frozen=(await store.LoadAsync(path)).Project.Document;
            var compare=new Document();
            RestoreSnapshotCopy(compare,frozen,"Copie");
            Require(compare.OdlId!=doc.OdlId&&compare.FilePath==null&&compare.IsModified&&
                compare.Livery!.Model!.Islands!.Session!=first.Settings.Session&&
                compare.Livery.Model.Islands.Materials!.ContainsKey(slot.Index),"Copie liée à la session source");
            File.Delete(path);
            other.Doc.History.MarkSavePoint();
            note("Instantané multimatériau · nouveau document modifié sans chemin, session indépendante et atelier secondaire conservé");
            return;
        }
        Require(CurrentIslandAtlas(doc,doc.Livery!)!=page.CurrentIslandAtlas(other.Doc,other.Doc.Livery!),"Atlas confondus");
        ApplyFinish(other.Doc,[Guid.Empty],CarFinish.Presets[2]);
        ApplyFinish(doc,[Guid.Empty],CarFinish.Presets[0]);
        var bounds=doc.PageBounds;
        var box=new RectangleShape(new Core.Point(bounds.Width*.5,bounds.Height*.5),bounds.Width*.6,bounds.Height*.6);
        box.VisualStyle.FillEnabled=true;box.VisualStyle.FillColor=VectorColor.Parse("#BB3300");
        var group=new GroupShape([new GroupShape([box])]);
        doc.ActiveLayer.AddShape(group);
        byte[] Render(Document d,LiveryVariant? v=null)=>CaptureLiveryPaint(d,d.Livery!,null,128,128,v,preserveAlpha:true,applyUvPadding:false);
        var plain=Render(doc);
        var style=new GraphicStack([new(GraphicKind.Color,First:"#00DDFF",Blend:RasterBlend.Screen),new(GraphicKind.Crop,Controls:[0,0,5000,10000])]);
        doc.Livery=doc.Livery! with {ObjectGraphics=new(){[box.Id]=style}};
        var styled=Render(doc);
        Require(!plain.SequenceEqual(styled),"Effet imbriqué absent");
        var variant=new LiveryVariant("Essai","Pilote","68","FR","Sponsor","GT",VariantId:Guid.NewGuid(),
            Composition:VariantComposition.Capture(doc,doc.Livery));
        doc.Livery=doc.Livery with {Variants=[variant]};
        var expected=Render(doc,variant);
        group.DocumentTransform=DocumentAffine.Translation(bounds.Width*.12,0)*DocumentAffine.Rotation(12);
        box.VisualStyle.FillColor=VectorColor.Parse("#00FF00");
        Require(!expected.SequenceEqual(Render(doc))&&expected.SequenceEqual(Render(doc,variant)),"Pose et couleur de variante");
        CaptureMaterials(first);
        var snapshot=SnapshotPath(output,"Comparaison-"+Guid.NewGuid().ToString("N"));
        await store.SaveAsync(snapshot,TakeSnapshot(doc),null);
        var opened=(await store.LoadAsync(snapshot)).Project;
        var restored=opened.Document;
        var saved=restored.Livery!.Model!.Islands!;
        using var buffer=new MemoryStream(saved.Materials![slot.Index]);
        var sibling=OdlArchive.Read(buffer).Document;
        first.Car.Validate(restored);other.Car.Validate(sibling);
        Require(opened.SchemaVersion==12&&saved.Selection!.SequenceEqual(new[]{a})&&sibling.Livery!.Model!.Islands!.Selection!.SequenceEqual(new[]{b})
            &&sibling.Finishes!.Values[Guid.Empty].Kind==FinishKind.Matte&&restored.Finishes!.Values[Guid.Empty].Kind==FinishKind.Gloss
            &&!sibling.Layers.SelectMany(l=>l.Shapes).Any(s=>s.Id==group.Id),"Isolation des matières");
        Require(expected.SequenceEqual(Render(restored,restored.Livery.Variants.Single())),"Relecture variante");
        note($"CarConcept · {atlas.Current.Name} et {slot.Name} · sélections, finitions, groupes, variante et instantané V12 relus");
        File.Delete(snapshot);
        other.Doc.History.MarkSavePoint();
    }
}
