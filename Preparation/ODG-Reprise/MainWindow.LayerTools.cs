// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private OdlSnapshot TakeSnapshot(Document document)
    {
        var previous=document.Livery;
        try
        {
#if ODL_STUDIO_PRODUCT
            if(_studio007 is {} studio&&studio.Doc==document)CaptureMaterials(studio);
#endif
            return OdlGraphMapper.CaptureForSave(document);
        }
        finally{document.Livery=previous;}
    }

    private static void RestoreSnapshotCopy(Document destination,Document snapshot,string name)
    {
        destination.AdoptOdl(snapshot,null);
        destination.SetOdlMetadata(Guid.NewGuid(),snapshot.Created,snapshot.Modified);
        if(snapshot.Livery is {Model.Islands:{} state} p)
            destination.Livery=p with {Model=p.Model with {Islands=state with {Session=Guid.NewGuid()}}};
        destination.Title=name;
        destination.History.InvalidateSavePoint();
        destination.NotifyModified();
    }

    private static string SnapshotPath(string directory,string name)
    {
        name=name.Trim();
        if(name.Length is 0 or >100||name.EndsWith('.')||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            throw new IOException("Nom de fichier incorrect.");
        return Path.Combine(directory,name+".odl");
    }

    private async void ShowSnapshots()
    {
        if(_viewModel?.Document is not Document doc || _odlIoBusy)return;
        var directory=Path.Combine(PersonalLibrary.Root,"Instantanés",doc.OdlId.ToString("N"));
        var store=new OdlFileStore();
        var dialog=LiveryDialog("Instantanés du projet",out var panel);
        dialog.Width=540;dialog.Height=370;
        var list=new ListBox{Height=150};
        var name=new TextBox{PlaceholderText="Nom de l’instantané"};
        var status=WorkshopSecondary("Les instantanés ODL restent disponibles après fermeture. La comparaison ouvre une copie indépendante.");
        string[] entries=[];
        void Refresh()
        {
            entries=Directory.Exists(directory)?Directory.GetFiles(directory,"*.odl").OrderBy(p=>p).ToArray():[];
            list.ItemsSource=entries.Select(p=>Path.GetFileNameWithoutExtension(p)).ToArray();
        }
        bool busy=false;
        async void Store(int action)
        {
            if(busy)return;
            busy=true;
            try
            {
                var old=list.SelectedItem as string;
                if(action!=0&&old==null)return;
                string path=SnapshotPath(directory,action==2?old!:name.Text??"");
                Directory.CreateDirectory(directory);
                if(action==2)
                {
                    if(!await ConfirmVariantAction(dialog,"Supprimer l’instantané",old!))return;
                    File.Delete(path);
                }
                else if(action==1)File.Move(SnapshotPath(directory,old!),path);
                else
                {
                    if(entries.Length>=10)throw new IOException("Dix instantanés pour ce projet. Libérez un emplacement.");
                    status.Text="Enregistrement et contrôle de la copie…";
                    await store.SaveAsync(path,TakeSnapshot(doc),null);
                }
                Refresh();list.SelectedItem=Path.GetFileNameWithoutExtension(path);
                status.Text="Instantanés à jour.";
            }
            catch(Exception e){status.Text=e.Message;}
            finally{busy=false;}
        }
        dialog.Closing+=(_,e)=>{if(busy)e.Cancel=true;};
        list.SelectionChanged+=(_,_)=>{if(list.SelectedItem is string key)name.Text=key;};
        try{Refresh();}catch(Exception e){status.Text=e.Message;}
        panel.Children.Add(list);panel.Children.Add(name);panel.Children.Add(status);
        panel.Children.Add(LiveryRow(WorkshopButton("Créer",()=>Store(0)),WorkshopButton("Renommer",()=>Store(1)),
            WorkshopButton("Supprimer",()=>Store(2))));
        panel.Children.Add(WorkshopButton("Restaurer dans un autre onglet pour comparer",()=>{
            if(!busy&&list.SelectedItem is string key)dialog.Close(key);
        }));
        var selection=await dialog.ShowDialog<string?>(this);
        if(selection==null)return;
        try
        {
            var restored=(await store.LoadAsync(SnapshotPath(directory,selection))).Project.Document;
            if(restored.OdlId!=doc.OdlId)throw new IOException("Instantané d’un autre projet.");
#if ODL_STUDIO_PRODUCT
            StudioProfile? profile=null;
            if(restored.Livery is {Game:"studio3d"} project)
            {
                profile=await Task.Run(()=>new StudioProfile(project.Vehicle));
                profile.Validate(restored);
            }
#endif
            var tab=NewWorkshopTab(skipHome:true);
#if ODL_STUDIO_PRODUCT
            tab._prepared007=profile;
#endif
            var copy=(Document)tab._viewModel!.Document;
            RestoreSnapshotCopy(copy,restored,selection);
            tab.RefreshOpenedDocument();tab.RefreshDocumentBackground();
        }
        catch(Exception e){await OdlMessage("Instantané",e.Message);}
    }

    private ShapeVisualStyle? _copiedAppearance;
    private static void ExportPngBatch(string[] paths,Func<int,byte[]> render)
    {
        if(paths.Any(File.Exists)||paths.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=paths.Length)
            throw new IOException("Un nom de sortie est déjà utilisé. Choisissez un autre dossier.");
        var staging=new List<string>();
        int published=0;
        try
        {
            for(int i=0;i<paths.Length;i++)
            {
                var bytes=render(i);
                var path=Path.Combine(Path.GetDirectoryName(paths[i])!,Guid.NewGuid().ToString("N")+".tmp");
                using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write);
                staging.Add(path);
                file.Write(bytes);
            }
            for(;published<paths.Length;published++)File.Move(staging[published],paths[published],false);
        }
        catch(Exception error)
        {
            throw new IOException($"{published} sur {paths.Length} exportés. {error.Message}",error);
        }
        finally{foreach(var tmp in staging.Skip(published))File.Delete(tmp);}
    }

    private static void SetObjectGraphics(Document doc,LiveryProject project,IShape[] shapes,GraphicStack? stack,bool append)
    {
        var map=project.ObjectGraphics?.ToDictionary()??new Dictionary<Guid,GraphicStack>();
        foreach(var shape in shapes)
        {
            if(stack==null){map.Remove(shape.Id);continue;}
            var value=append&&map.TryGetValue(shape.Id,out var prior)
                ?prior with {Items=[..prior.Items,..stack.Items]}:stack;
            if(!value.Valid)throw new InvalidOperationException("Limite de 32 opérations par objet dépassée.");
            map[shape.Id]=value;
        }
        UpdateLiveryMetadata(doc,project with {ObjectGraphics=map.Count==0?null:map},"Effets d'objet");
    }
    private byte[] ExportObjectPng(Document doc,IShape shape,int width,int height)
    {
        var scene=RasterExportScene.Capture(doc,RasterExportScope.Selection,[shape],null,
            copy=>CreateShapeControl(copy),frameBounds:doc.PageBounds,respectLayerVisibility:false);
        return scene.EncodeTexture(width,height);
    }

    private async void EditObjectTools(IShape[] shapes,string action)
    {
        if(shapes.Length==0||_viewModel?.Document is not Document {Livery:{} p} doc||IsFinalArtworkPreview)return;
        try
        {
            var source=shapes[0];
            var stack=p.ObjectGraphics?.GetValueOrDefault(source.Id);
            if(action=="copy"){_copiedAppearance=source.VisualStyle.Clone();return;}
            if(action=="copyStyle"){_styleClipboard=stack;return;}
            if(action=="export")
            {
                var folders=await StorageProvider.OpenFolderPickerAsync(new(){Title="Dossier des objets et groupes"});
                if(folders.FirstOrDefault()?.TryGetLocalPath() is not {} folder)return;
                var paths=shapes.Select((s,i)=>Path.Combine(folder,$"Objet-{i+1:D2}-{s.Id:N}.png")).ToArray();
                if(paths.Any(File.Exists))throw new IOException("Un fichier existe déjà. Choisissez un autre dossier.");
                if(!await ConfirmAsync("Exporter les objets",$"Créer {paths.Length} PNG dans {folder} ?","Exporter",280)||doc.Livery!=p)return;
                var (w,h)=RasterSize(p);
                ExportPngBatch(paths,i=>ExportObjectPng(doc,shapes[i],w,h));
                return;
            }
            if(!ShapeEditPolicy.CanEdit(doc,shapes,ShapeEditingLocks.None))
                throw new InvalidOperationException("La sélection contient un verrou.");
            if(action=="extract"&&_objectBrowser is {} browser)
            {
                var layer=browser.CreateLayer();
                if(browser.MoveObjectsToLayerRefusal(shapes,layer) is {} reason)
                {doc.History.Undo();CreationHint(reason);return;}
                browser.MoveObjectsToLayer(shapes,layer);
                return;
            }
            if(action=="paste")
            {
                if(_copiedAppearance is not {} a||shapes.Any(s=>s is LinkedCloneShape))return;
                var before=ShapeStateCapture.CaptureMany(shapes);
                foreach(var shape in shapes)
                {
                    var style=shape.VisualStyle;
                    style.Opacity=a.Opacity;style.Shadow=a.Shadow;
                    if(shape is ImageShape or IGroupShape)continue;
                    style.Stroke=a.Stroke.Clone();style.FillEnabled=a.FillEnabled;
                    style.FillColor=a.FillColor;style.FillGradient=a.FillGradient;style.Pattern=a.Pattern;
                    style.StainedGlass=a.StainedGlass;
                }
                RecordShapeHistory("Coller les propriétés",before,ShapeStateCapture.CaptureMany(shapes),coalesce:false);
                doc.NotifyModified();RedrawShapes();return;
            }
            bool append=action=="appendStyle";
            if(action=="pasteStyle"||append)
            {
                if(_styleClipboard==null)return;
                if(shapes.Length>1&&!await ConfirmAsync("Effets",$"{(append?"Compléter":"Remplacer")} les effets de {shapes.Length} objets ?","Appliquer",260))return;
                stack=_styleClipboard with {Adjustment=false};
            }
            else
            {
                var dialog=LiveryDialog("Effets et réglages · "+(shapes.Length==1?source.Name:shapes.Length+" objets"),out var panel);
                var original=RasterExportScene.Capture(doc,RasterExportScope.Selection,[source],null,copy=>CreateShapeControl(copy),
                    frameBounds:doc.PageBounds,respectLayerVisibility:false,neutralLayerEffects:true);
                var bounds=source.GetWorldBounds();var page=doc.PageBounds;
                var scale=Math.Min(8192/Math.Max(page.Width,page.Height),
                    Math.Min(720/Math.Max(.01,bounds.Width),320/Math.Max(.01,bounds.Height)));
                int w=Math.Max(1,(int)Math.Round(page.Width*scale)),h=Math.Max(1,(int)Math.Round(page.Height*scale));
                int left=Math.Clamp((int)Math.Floor((bounds.MinX-page.MinX)*scale)-16,0,w-1);
                int top=Math.Clamp((int)Math.Floor((bounds.MinY-page.MinY)*scale)-16,0,h-1);
                int right=Math.Clamp((int)Math.Ceiling((bounds.MaxX-page.MinX)*scale)+16,left+1,w);
                int bottom=Math.Clamp((int)Math.Ceiling((bounds.MaxY-page.MinY)*scale)+16,top+1,h);
                var area=new Avalonia.PixelRect(left,top,right-left,bottom-top);
                var preview=new Image{Stretch=Avalonia.Media.Stretch.Uniform};
                var before=new CheckBox{Content="Afficher l’objet avant les effets"};
                var raw=original.ReadTextureBytes(w,h,area);
                void Preview(GraphicStack? value)
                {
                    stack=value;
                    using var bitmap=new SkiaSharp.SKBitmap(area.Width,area.Height,SkiaSharp.SKColorType.Rgba8888,SkiaSharp.SKAlphaType.Premul);
                    using var input=new SkiaSharp.SKBitmap(area.Width,area.Height,SkiaSharp.SKColorType.Rgba8888,SkiaSharp.SKAlphaType.Unpremul);
                    raw.AsSpan().CopyTo(input.GetPixelSpan());
                    using(var canvas=new SkiaSharp.SKCanvas(bitmap)){canvas.Clear();canvas.DrawBitmap(input,0,0);}
                    if(value!=null&&before.IsChecked!=true)GraphicRendering.Apply(bitmap,value,area,w,h,(double)w/p.Width);
                    using var backdrop=new SkiaSharp.SKBitmap(area.Width,area.Height);
                    using(var surface=new SkiaSharp.SKCanvas(backdrop))
                    using(var shade=new SkiaSharp.SKPaint{Color=new SkiaSharp.SKColor(193,193,193)})
                    {
                        surface.Clear(new SkiaSharp.SKColor(225,225,225));
                        for(int y=0;y<area.Height;y+=8)
                            for(int x=(y/8%2)*8;x<area.Width;x+=16)surface.DrawRect(x,y,8,8,shade);
                        surface.DrawBitmap(bitmap,0,0);
                    }
                    using var encoded=backdrop.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
                    using var stream=encoded.AsStream();
                    var prior=preview.Source as IDisposable;preview.Source=new Avalonia.Media.Imaging.Bitmap(stream);prior?.Dispose();
                }
                Preview(stack);
                var screen=Screens.ScreenFromWindow(this);
                var availableWidth=screen==null?Bounds.Width:screen.WorkingArea.Width/screen.Scaling;
                var availableHeight=screen==null?Bounds.Height:screen.WorkingArea.Height/screen.Scaling;
                dialog.Width=Math.Min(availableWidth*.92,Math.Clamp(availableWidth*.64,960,1580));
                dialog.Height=Math.Min(availableHeight*.92,Math.Clamp(availableHeight*.73,620,930));
                var layout=new Grid{ColumnDefinitions=new("*,*"),RowDefinitions=new("*,Auto"),Margin=new Avalonia.Thickness(16),ColumnSpacing=12};
                var previewPane=new Grid{RowDefinitions=new("*,Auto"),ClipToBounds=true};
                var frame=new Grid{ClipToBounds=true,Children={preview}};
                previewPane.Children.Add(frame);
                double zoom=1;
                void Zoom(double factor){zoom=Math.Clamp(factor,.25,8);preview.RenderTransform=new Avalonia.Media.ScaleTransform(zoom,zoom);}
                before.IsCheckedChanged+=(_,_)=>Preview(stack);
                var navigation=LiveryRow(before,WorkshopButton("−",()=>Zoom(zoom/1.25)),WorkshopButton("+",()=>Zoom(zoom*1.25)),WorkshopButton("Recentrer",()=>Zoom(1)));
                Grid.SetRow(navigation,1);previewPane.Children.Add(navigation);layout.Children.Add(previewPane);
                var options=GraphicProperties(stack,Preview,preview);
                Grid.SetColumn(options,1);layout.Children.Add(options);
                var actions=LiveryRow(WorkshopButton("Annuler",()=>dialog.Close(false)),WorkshopButton("Appliquer",()=>dialog.Close(true),true));
                actions.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Right;
                Grid.SetRow(actions,1);Grid.SetColumnSpan(actions,2);layout.Children.Add(actions);dialog.Content=layout;
                bool ok=await dialog.ShowDialog<bool>(this);
                (preview.Source as IDisposable)?.Dispose();
                if(!ok||doc.Livery!=p||!ShapeEditPolicy.CanEdit(doc,shapes,ShapeEditingLocks.None))return;
            }
            if(doc.Livery!=p||!ShapeEditPolicy.CanEdit(doc,shapes,ShapeEditingLocks.None))return;
            SetObjectGraphics(doc,p,shapes,stack,append);
        }
        catch(Exception error){await OdlMessage("Objets",error.Message);}
    }

    private async void BatchLayers(ILayer[] selected,string operation)
    {
        if(_viewModel?.Document is not Document {Livery:{} p} doc||IsFinalArtworkPreview)return;
        var layers=selected.Where(l=>doc.Layers.Contains(l)&&ArtworkLayerRoles.IsCreationLayer(doc,l)).Distinct().ToArray();
        if(layers.Length==0)return;
        try
        {
            if(operation=="export")
            {
                var folders=await StorageProvider.OpenFolderPickerAsync(new(){Title="Sorties PNG · calques sélectionnés"});
                if(folders.FirstOrDefault()?.TryGetLocalPath() is not {} folder)return;
                var paths=layers.Select((layer,i)=>Path.Combine(folder,$"{i+1:D2}-"+string.Concat(layer.Name.Select(c=>
                    Path.GetInvalidFileNameChars().Contains(c)?'_':c))+".png")).ToArray();
                if(paths.Any(File.Exists))throw new IOException("Un fichier existe déjà. Choisissez un autre dossier.");
                if(!await ConfirmAsync("Exporter les calques",$"Créer {paths.Length} PNG dans {folder} ?","Exporter",280)||doc.Livery!=p)return;
                var (w,h)=RasterSize(p);
                ExportPngBatch(paths,i=>
                {
                    var scene=RasterExportScene.Capture(doc,RasterExportScope.Layer,[],layers[i].Id,
                        copy=>CreateShapeControl(copy),frameBounds:doc.PageBounds,respectLayerVisibility:false);
                    return scene.EncodeTexture(w,h);
                });
                CreationHint("Export PNG terminé.");return;
            }
            if(layers.Any(l=>l.IsLocked))throw new InvalidOperationException("La sélection contient un calque verrouillé.");
            if(operation=="empty")
            {
                var empty=layers.Where(l=>l.Shapes.Count==0&&l is not Layer {Fill:not null}&&!p.IsPaintLayer(l.Id)
                    &&!p.IsVariantLayer(l.Id)&&p.Settings(l).Composition==null&&!p.IsRasterLayer(l.Id)
                    &&!doc.TransformationLinks.Layers.Contains(l.Id)&&doc.Finishes?.Values.ContainsKey(l.Id)!=true
                    &&!(p.LayerSettings??[]).Any(s=>s.Composition?.ClipLayer==l.Id)).ToArray();
                if(empty.Length==0||!doc.Layers.Except(empty).Any(l=>ActiveLayerNavigation.IsValidCreationDestination(doc,l)))
                {CreationHint("Aucun calque vide à retirer en conservant une destination modifiable.");return;}
                if(!await ConfirmAsync("Calques vides",$"Supprimer {empty.Length} calques vides sélectionnés ?","Supprimer",270)||doc.Livery!=p)return;
                foreach(var layer in empty)if(!layer.IsLocked&&layer.Shapes.Count==0)_objectBrowser?.RemoveLayer(layer);
                return;
            }
            if(operation=="style"&&_styleClipboard is {} style)
            {
                if(!await ConfirmAsync("Effets",$"Remplacer les effets de {layers.Length} calques ?","Appliquer",260)
                    ||doc.Livery!=p||layers.Any(l=>l.IsLocked||!doc.Layers.Contains(l)))return;
                var after=p;
                foreach(var layer in layers)
                {
                    var s=p.Settings(layer);var effect=s.Composition??new();
                    after=WithRasterSettings(after,s with {Composition=effect with {
                        Graphics=style with {Adjustment=effect.Graphics?.Adjustment==true}}});
                }
                UpdateLiveryMetadata(doc,after,"Coller les effets");return;
            }
            if(operation=="rename")
            {
                var dialog=LiveryDialog("Renommer les calques",out var panel);
                var prefix=new TextBox{PlaceholderText="Préfixe suivi de 01, 02…"};
                panel.Children.Add(prefix);
                panel.Children.Add(WorkshopButton("Renommer",()=>dialog.Close(true)));
                if(!await dialog.ShowDialog<bool>(this)||prefix.Text?.Trim() is not {Length:>0} text||
                    doc.Livery!=p||layers.Any(l=>l.IsLocked||!doc.Layers.Contains(l)))return;
                var old=layers.Select(l=>l.Name).ToArray();
                void Set(bool forward)
                {
                    using var scope=_objectBrowser?.DeferRefresh();
                    for(int i=0;i<layers.Length;i++)layers[i].Name=forward?$"{text} {i+1:D2}":old[i];
                }
                doc.History.Push(new LiveryEdit("Renommer les calques",()=>Set(true),()=>Set(false)));
            }
        }
        catch(Exception error){await OdlMessage("Calques",error.Message);}
    }
}
