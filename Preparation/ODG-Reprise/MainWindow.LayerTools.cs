// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Input;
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

    private sealed class EffectChecker : Control
    {
        public EffectChecker()
        {
            Opacity=.20;
            IsHitTestVisible=false;
        }
        public override void Render(Avalonia.Media.DrawingContext context)
        {
            if(!this.TryFindResource("PrimaryTextBrush",ActualThemeVariant,out var resource)
                ||resource is not Avalonia.Media.IBrush brush)return;
            using(context.PushOpacity(.7))context.DrawRectangle(brush,null,new Avalonia.Rect(Bounds.Size));
            for(int y=0;y<Bounds.Height;y+=12)
                for(int x=y/12%2*12;x<Bounds.Width;x+=24)
                    context.DrawRectangle(brush,null,new Avalonia.Rect(x,y,12,12));
        }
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
                var dialog=LiveryDialog("Effets et réglages · "+(shapes.Length==1?source.Name:shapes.Length+" objets"),out _);
                var original=RasterExportScene.Capture(doc,RasterExportScope.Selection,[source],null,copy=>CreateShapeControl(copy),
                    frameBounds:doc.PageBounds,respectLayerVisibility:false,neutralLayerEffects:true);
                var bounds=source.GetWorldBounds();var page=doc.PageBounds;
                // Only the tile is allocated. A cap on the whole atlas undersampled small lettering.
                double native=p.Width/page.Width;
                double scale=Math.Min(native*12,960/Math.Max(.01,Math.Max(bounds.Width,bounds.Height)));
                int w=Math.Max(1,(int)Math.Round(page.Width*scale)),h=Math.Max(1,(int)Math.Round(page.Height*scale));
                int pad=64;
                int left=Math.Clamp((int)Math.Floor((bounds.MinX-page.MinX)*scale)-pad,0,w-1);
                int top=Math.Clamp((int)Math.Floor((bounds.MinY-page.MinY)*scale)-pad,0,h-1);
                int right=Math.Clamp((int)Math.Ceiling((bounds.MaxX-page.MinX)*scale)+pad,left+1,w);
                int bottom=Math.Clamp((int)Math.Ceiling((bounds.MaxY-page.MinY)*scale)+pad,top+1,h);
                var area=new Avalonia.PixelRect(left,top,right-left,bottom-top);
                var preview=new Image{Stretch=Avalonia.Media.Stretch.Uniform};
                bool compare=false;
                var raw=original.ReadTextureBytes(w,h,area);
                var warning=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap,IsVisible=false};
                var before=new Button{Content="Avant"};
                var after=new Button{Content="Après"};
                int revision=0;
                bool rendering=false,closed=false;
                var commit=new Button{Content="Appliquer",Classes={"workshop-command","accent"}};
                var finish=new Button{Content="Appliquer et fermer",Classes={"workshop-command"}};
                commit.Click+=(_,_)=>Apply(false);
                finish.Click+=(_,_)=>Apply(true);
                void Apply(bool close)
                {
                    if(doc!=_viewModel?.Document || doc.Livery!=p || !ShapeEditPolicy.CanEdit(doc,shapes,ShapeEditingLocks.None))
                    {
                        warning.Text="La sélection ou le projet a changé. Rouvrez les effets pour poursuivre.";
                        warning.IsVisible=true;
                        return;
                    }
                    try
                    {
                        if(shapes.Any(shape=>p.ObjectGraphics?.GetValueOrDefault(shape.Id)!=stack))
                        {
                            SetObjectGraphics(doc,p,shapes,stack,false);
                            p=doc.Livery ?? throw new InvalidOperationException("Projet de livrée indisponible.");
                            RedrawShapes();
                        }
                        if(close)dialog.Close(true);
                        else Compare(false);
                    }
                    catch(Exception error)
                    {
                        warning.Text=error.Message;
                        warning.IsVisible=true;
                    }
                }
                byte[] RenderPreview(GraphicStack? value)
                {
                    using var bitmap=new SkiaSharp.SKBitmap(area.Width,area.Height,SkiaSharp.SKColorType.Rgba8888,SkiaSharp.SKAlphaType.Premul);
                    using var input=new SkiaSharp.SKBitmap(area.Width,area.Height,SkiaSharp.SKColorType.Rgba8888,SkiaSharp.SKAlphaType.Unpremul);
                    raw.AsSpan().CopyTo(input.GetPixelSpan());
                    using(var canvas=new SkiaSharp.SKCanvas(bitmap)){canvas.Clear();canvas.DrawBitmap(input,0,0);}
                    if(value!=null)GraphicRendering.Apply(bitmap,value,area,w,h,(double)w/p.Width,GraphicRendering.PixelFrame(bounds,page,w,h));
                    using var encoded=bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
                    return encoded.ToArray();
                }
                // Coalesce slider changes. Only the newest request can publish its preview.
                async void Preview(GraphicStack? value)
                {
                    stack=value;
                    revision++;
                    if(rendering||closed)return;
                    rendering=true;
                    try
                    {
                        while(!closed)
                        {
                            int request=revision;
                            var snapshot=compare?null:stack;
                            try
                            {
                                var bytes=await Task.Run(()=>RenderPreview(snapshot));
                                if(closed)return;
                                if(request!=revision)continue;
                                using var stream=new MemoryStream(bytes);
                                var prior=preview.Source as IDisposable;
                                preview.Source=new Avalonia.Media.Imaging.Bitmap(stream);
                                prior?.Dispose();
                                if(!compare){commit.IsEnabled=finish.IsEnabled=true;warning.IsVisible=false;}
                            }
                            catch(Exception error)
                            {
                                if(closed)return;
                                if(request!=revision)continue;
                                warning.Text=error.Message;
                                warning.IsVisible=true;
                                commit.IsEnabled=finish.IsEnabled=false;
                            }
                            break;
                        }
                    }
                    finally {rendering=false;}
                }
                var screen=Screens.ScreenFromWindow(this);
                var availableWidth=screen==null?Bounds.Width:screen.WorkingArea.Width/screen.Scaling;
                var availableHeight=screen==null?Bounds.Height:screen.WorkingArea.Height/screen.Scaling;
                dialog.Width=Math.Min(availableWidth*.95,1120);
                dialog.Height=Math.Min(availableHeight*.93,820);
                dialog.MinWidth=Math.Min(820,dialog.Width);
                dialog.MinHeight=Math.Min(540,dialog.Height);
                dialog.FontSize=12;
                dialog.KeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;dialog.Close(false);}};
                var layout=new Grid{ColumnDefinitions=new("45*,55*"),RowDefinitions=new("Auto,*"),Margin=new Avalonia.Thickness(14),ColumnSpacing=14,RowSpacing=12};
                var header=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=12};
                var title=new TextBlock{Text=shapes.Length==1?source.Name:shapes.Length+" objets",FontSize=14,
                    FontWeight=Avalonia.Media.FontWeight.SemiBold,TextTrimming=Avalonia.Media.TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
                ToolTip.SetTip(title,title.Text);
                var styles=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
                var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={WorkshopButton("Annuler",()=>dialog.Close(false)),commit,finish}};
                Grid.SetColumn(styles,1);Grid.SetColumn(actions,2);
                header.Children.Add(title);header.Children.Add(styles);header.Children.Add(actions);
                Grid.SetColumnSpan(header,2);layout.Children.Add(header);
                var pane=new Grid{RowDefinitions=new("Auto,*,Auto,Auto"),RowSpacing=8};
                var frame=new Grid{ClipToBounds=true,Children={new EffectChecker(),new Canvas{Children={preview}}}};
                frame.Bind(Grid.BackgroundProperty,new DynamicResourceExtension("WorkshopSelectionSurface"));
                Grid.SetRow(frame,1);pane.Children.Add(frame);
                before.Click+=(_,_)=>Compare(true);
                after.Click+=(_,_)=>Compare(false);
                void Compare(bool showOriginal)
                {
                    compare=showOriginal;
                    before.Classes.Set("accent",compare);after.Classes.Set("accent",!compare);
                    Preview(stack);
                }
                pane.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=5,HorizontalAlignment=HorizontalAlignment.Center,Children={before,after}});
                var percent=new Button{Content="100 %"};
                double zoom=1;
                bool fit=true;
                void Zoom(double? requested)
                {
                    fit=requested==null;
                    double pixelScale=dialog.RenderScaling*scale/native;
                    double auto=Math.Min(frame.Bounds.Width/area.Width,frame.Bounds.Height/area.Height)*pixelScale;
                    zoom=requested==null?Math.Min(1.75,auto):Math.Clamp(requested.Value,.01,12);
                    preview.Width=area.Width*zoom/pixelScale;
                    preview.Height=area.Height*zoom/pixelScale;
                    Canvas.SetLeft(preview,(frame.Bounds.Width-preview.Width)/2);
                    Canvas.SetTop(preview,(frame.Bounds.Height-preview.Height)/2);
                    percent.Content=zoom.ToString("P0");
                }
                percent.Click+=(_,_)=>Zoom(1);
                frame.SizeChanged+=(_,_)=>Zoom(fit?null:zoom);
                ToolTip.SetTip(percent,"Afficher à 100 %");
                var navigation=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6,HorizontalAlignment=HorizontalAlignment.Center,
                    Children={WorkshopButton("−",()=>Zoom(zoom/1.25)),percent,WorkshopButton("+",()=>Zoom(zoom*1.25)),WorkshopButton("Recentrer",()=>Zoom(null))}};
                Grid.SetRow(navigation,2);pane.Children.Add(navigation);
                Grid.SetRow(warning,3);pane.Children.Add(warning);
                Grid.SetRow(pane,1);layout.Children.Add(pane);
                Compare(false);
                var options=GraphicProperties(stack,Preview,preview,styles);
                Grid.SetColumn(options,1);Grid.SetRow(options,1);layout.Children.Add(options);
                dialog.Bind(Window.BackgroundProperty,new DynamicResourceExtension("WorkshopSelectionSurface"));
                dialog.Content=layout;
                try { await dialog.ShowDialog<bool>(this); }
                finally { closed=true;(preview.Source as IDisposable)?.Dispose(); }
                return;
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
