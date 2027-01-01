// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Threading;
using Editor = OpenDarkLivery.Candidate.Views.CompactColorPickerControl.Editor;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private TaskCompletionSource<VectorColor?>? _sampleFill;
    private ColorDraft? _fillDraft;
    private Editor? _colorEditor;

    private async Task<VectorColor?> ChooseColor(string title, VectorColor initial, Action<VectorColor> preview, bool opaque = false)
    {
        var current = initial;
        string[] favorites;
        try { favorites = ReadPaintFavorites().ToArray(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { favorites = []; }
        while (IsVisible)
        {
            _colorEditor = new Editor(title, initial, current, preview, favorites, opaque);
            var result = await _colorEditor.ShowDialog<Editor.Result?>(this);
            _colorEditor = null;
            if (result == null) return null;
            if (!result.Sample) return result.Color;
            current = result.Color;
            StartColorTool(ColorTool.Eyedropper);
            if (_colorTool != ColorTool.Eyedropper) continue;
            _sampleFill = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (await _sampleFill.Task is {} picked)
            {
                current = opaque ? picked with { A = 255 } : picked;
                preview(current);
            }
        }
        return null;
    }

    private void RefreshColorDraft(Document doc)
    {
        _compositionPreview = null;
        if (doc == _viewModel?.Document) RedrawShapes();
#if ODL_STUDIO_PRODUCT
        if (_studio007 is {} studio && studio.Doc == doc) studio.Queue();
#endif
    }

    private async void EditLayerFill(Document doc, Layer layer, LayerFill draft)
    {
        if (IsFinalArtworkPreview || layer.Fill is not {} original || !doc.Layers.Contains(layer) || _colorEditor != null || _sampleFill != null) return;
        bool Valid() => doc == _viewModel?.Document && doc.Layers.Contains(layer) && !layer.IsLocked && layer.Fill == original;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
        timer.Tick += (_, _) => { timer.Stop(); if (Valid()) RefreshColorDraft(doc); };
        void Preview(LayerFill fill)
        {
            if (!Valid()) return;
            _fillDraft = new(layer, fill);
            if (!timer.IsEnabled) timer.Start();
        }
        VectorColor? recent = null;
        try
        {
            if (original.Kind == ArtworkKind.Solid)
            {
                var start = VectorColor.Parse(original.Stops[0].Color);
                LayerFill Solid(VectorColor c) => original with { Stops = original.Stops.Select(p => p with { Color = c.ToHex() }).ToArray() };
                recent = await ChooseColor(layer.Name, start, c => Preview(Solid(c)));
                if (recent is not {} selected || selected == start) return;
                draft = Solid(selected);
            }
            else while (Valid())
            {
                var change = await new LayerFillProperties(draft, layer.Name).ShowDialog<LayerFillProperties.Change?>(this);
                if (change == null || !Valid()) return;
                draft = change.Fill;
                if (change.Point is not int index) break;
                LayerFill Recolor(VectorColor color)
                {
                    var stops = draft.Stops.ToArray();
                    stops[index] = stops[index] with { Color = color.ToHex() };
                    return draft with { Stops = stops };
                }
                var start = VectorColor.Parse(draft.Stops[index].Color);
                if (await ChooseColor(layer.Name, start, c => Preview(Recolor(c))) is {} point && point != start)
                {
                    draft = Recolor(point);
                    recent = point;
                }
                Preview(draft);
            }
            if (!Valid() || original.Kind == draft.Kind && original.Angle == draft.Angle && original.Stops.SequenceEqual(draft.Stops)) return;
            timer.Stop();
            _fillDraft = null;
            _compositionPreview = null;
            using var batch = doc.DeferStateChanges();
            doc.History.Push(new UndoableAction("Modifier le fond", () => layer.Fill = original,
                () => layer.Fill = draft) { NotifiesDocument = true });
            if (recent is {} color) CompactColorPickerControl.RecentColors.Add(color.ToHex());
        }
        finally
        {
            timer.Stop();
            if (_fillDraft != null) { _fillDraft = null; RefreshColorDraft(doc); }
        }
    }

    private async void EditSolidLayerColor(Document document,RectangleShape rectangle)
    {
        if(IsFinalArtworkPreview||!ShapeEditPolicy.CanEdit(document,rectangle,ShapeEditingLocks.None))return;
        var original=rectangle.VisualStyle.FillColor;
        var picker=new CompactColorPickerControl{ColorHex=original.ToHex()};
        var dialog=new Window{Title="Couleur du fond",Width=390,Height=220,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        picker.PropertyChanged+=(_,change)=>{
            if(ShapeEditPolicy.CanEdit(document,rectangle,ShapeEditingLocks.None) && change.Property==CompactColorPickerControl.ColorHexProperty && VectorColor.TryParse(picker.ColorHex,out var color))
            {
                rectangle.VisualStyle.FillColor=color;
                document.NotifyModified();RedrawShapes();
            }
        };
        dialog.Content=new StackPanel{Spacing=12,Margin=new Thickness(16),Children={picker,
            LiveryRow(WorkshopButton("Appliquer",()=>dialog.Close(true),true),WorkshopButton("Annuler",()=>dialog.Close(false)))}};
        bool accept=await dialog.ShowDialog<bool>(this);
        var selected=rectangle.VisualStyle.FillColor;
        if(!accept){rectangle.VisualStyle.FillColor=original;document.NotifyModified();RedrawShapes();return;}
        if(original!=selected)
            document.History.Record(new UndoableAction("Couleur du fond",()=>Apply(original),()=>Apply(selected)));
        void Apply(VectorColor color){rectangle.VisualStyle.FillColor=color;document.NotifyModified();RedrawShapes();}
    }

    private Bitmap? LayerThumbnail(ILayer layer,bool mask)
    {
        if(_viewModel?.Document is not Document document || !document.Layers.Contains(layer)) return null;
        try
        {
            if(mask)
            {
                var setting=document.Livery?.Settings(layer);
                var shape=FindMask(document,setting?.Composition?.Mask)??RasterPaintLayers.Mask(layer);
                if(shape?.AvailablePixels is not {} pixels) return null;
                using var original=PreviewSceneRenderer.Raster(pixels);
                using var thumbnail=original.Resize(new SkiaSharp.SKImageInfo(32,32),new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear));
                if(thumbnail==null)return null;
                // Show coverage as a grayscale map, including the transparent parts.
                for(int y=0;y<32;y++)for(int x=0;x<32;x++)
                {
                    byte value=thumbnail.GetPixel(x,y).Alpha;
                    thumbnail.SetPixel(x,y,new SkiaSharp.SKColor(value,value,value));
                }
                using var image=SkiaSharp.SKImage.FromBitmap(thumbnail);
                using var data=image.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
                return data==null?null:new Bitmap(new MemoryStream(data.ToArray()));
            }
            if(layer is not Layer { Fill: not null } && !layer.Shapes.Any(shape=>shape.IsVisible))return null;
            var scene=RasterExportScene.Capture(document,RasterExportScope.Layer,[],layer.Id,
                shape=>CreateShapeControl(shape),frameBounds:document.PageBounds,respectLayerVisibility:false);
            return new Bitmap(new MemoryStream(scene.Thumbnail(32,32)));
        }
        catch(Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Vignette du calque indisponible : {0}",ex.Message);
            return null;
        }
    }

    private Control CompositionProperties(Document doc, ILayer? layer, ObjectBrowserLayerGroup? group)
    {
        var panel = new StackPanel { Spacing=6 };
        if (doc.Livery == null || group?.IsSystem == true || (layer?.IsLocked ?? false)) return panel;
        LayerComposition Current()
        {
            var project = doc.Livery!;
            if(group != null) return project.FolderCompositions?.FirstOrDefault(f=>f.Path==group.Key)?.Effect ?? new();
            var setting = project.Settings(layer!);
            var effect=LayerComposition.ForLayer(project,layer!);
            if(setting.Raster!=null && effect.Mask==null)
                effect=effect with { Mask=RasterPaintLayers.Mask(layer!)?.Id,Disabled=setting.MaskDisabled };
            return effect;
        }
        void Change(LayerComposition effect, string name, ImageShape? old=null, ImageShape? replacement=null, bool editMask=false)
        {
            if(doc.Livery is not {} before || layer?.IsLocked==true) return;
            var owner=layer??group!.Members.FirstOrDefault();
            if(owner==null || !doc.Layers.Contains(owner))return;
            var oldOwner=old==null?owner:doc.Layers.FirstOrDefault(l=>l.Shapes.Contains(old))??owner;
            LiveryProject after;
            if(group!=null)
            {
                var folders=(before.FolderCompositions??[]).Where(f=>f.Path!=group.Key).Append(new FolderComposition(group.Key,effect)).ToArray();
                after=before with {FolderCompositions=folders};
            }
            else
            {
                var setting=before.Settings(owner);
                var updated=setting with { Opacity=effect.Opacity, Composition=effect with {Opacity=1},
                    Raster=setting.Raster==null?null:setting.Raster with {Blend=effect.Blend}, MaskDisabled=effect.Disabled };
                after=before with {LayerSettings=(before.LayerSettings??[]).Where(s=>s.Layer!=owner.Id).Append(updated).ToArray()};
            }
            after.Validate();
            using (doc.DeferStateChanges())
                doc.History.Push(new UndoableAction(name,()=>Apply(false),()=>Apply(true)) { NotifiesDocument = true });
            void Apply(bool forward)
            {
                using var batch=doc.DeferStateChanges();
                if(editMask)
                {
                    if(forward){if(old!=null)oldOwner.Shapes.Remove(old);if(replacement!=null)owner.Shapes.Add(replacement);}
                    else {if(replacement!=null)owner.Shapes.Remove(replacement);if(old!=null)oldOwner.Shapes.Add(old);}
                }
                doc.Livery=forward?after:before;
                doc.NotifyModified();
            }
        }
        var effect=Current();
        panel.Children.Add(GraphicProperties(effect.Graphics,stack=>Change(Current() with {Graphics=stack},"Effets et réglages")));
        if(layer!=null)
        {
            var bases=doc.Layers.Where(other=>other!=layer && ArtworkLayerRoles.IsCreationLayer(doc,other)
                && (other.BrowserFolder??doc.Livery.Settings(other).Group)==(layer.BrowserFolder??doc.Livery.Settings(layer).Group)
                && doc.Livery.Settings(other).Composition?.ClipLayer==null
                && doc.Livery.Settings(other).Composition?.Graphics?.Adjustment!=true).ToArray();
            var source=new ComboBox { ItemsSource=bases.Select(b=>b.Name).ToArray(),
                SelectedIndex=Array.FindIndex(bases,b=>b.Id==effect.ClipLayer) };
            if(effect.ClipLayer!=null)
            {
                panel.Children.Add(WorkshopSecondary("Écrêté par · "+(source.SelectedItem??"référence absente")));
                panel.Children.Add(WorkshopButton("Retirer l’écrêtage",()=>SetClip(null)));
            }
            else if(bases.Length>0 && !doc.Layers.Any(l=>doc.Livery.Settings(l).Composition?.ClipLayer==layer.Id))
            {
                panel.Children.Add(WorkshopSecondary("Silhouette du calque de référence"));
                panel.Children.Add(source);
                panel.Children.Add(WorkshopButton("Créer un écrêtage",()=>{
                    if(source.SelectedIndex>=0)SetClip(bases[source.SelectedIndex].Id);
                }));
            }
            void SetClip(Guid? id)
            {
                Change(Current() with {ClipLayer=id},"Écrêtage");
                panel.Children.Clear();panel.Children.Add(CompositionProperties(doc,layer,group));
            }
        }
        var blend=new ComboBox {ItemsSource=ImagePaletteViewModel.BlendNames,SelectedIndex=(int)effect.Blend};
        blend.SelectionChanged+=(_,_)=>{if(blend.SelectedIndex>=0 && Current().Blend!=(RasterBlend)blend.SelectedIndex)
            Change(Current() with {Blend=(RasterBlend)blend.SelectedIndex},"Fusion de la composition");};
        if(layer==null || doc.Livery.Settings(layer).Raster==null)
        {
            panel.Children.Add(WorkshopSecondary("Mode de fusion"));
            panel.Children.Add(Row9(blend,B9("?",()=>ShowCreatorHelp(blend.SelectedItem as string??"Normal"),"Illustrer ce mode de fusion")));
        }
        if(group!=null)
        {
            var opacity=new NumericUpDown{Minimum=0,Maximum=100,Increment=1,Value=(decimal)(effect.Opacity*100)};
            opacity.ValueChanged+=(_,_)=>{if(opacity.Value is decimal value && Current().Opacity!=(double)value/100)
                Change(Current() with {Opacity=(double)value/100},"Opacité du groupe");};
            panel.Children.Add(LiveryRow(WorkshopSecondary("Opacité (%)"),opacity));
        }
        var edit=WorkshopButton("Éditer le masque…",async ()=>{
            var initial=Current();
            var old=FindMask(doc,initial.Mask);
            var edited=await EditCompositionMask(doc,layer,group,initial,old);
            if(edited is {} result)
            {
                Change(result.Effect,"Modifier le masque",old,result.Mask,true);
                panel.Children.Clear();
                panel.Children.Add(CompositionProperties(doc,layer,group));
            }
        });
        var preview=new Image{Width=64,Height=48,Stretch=Avalonia.Media.Stretch.Uniform};
        if(FindMask(doc,effect.Mask)?.AvailablePixels is {} maskPixels)
        {
            using var full=PreviewSceneRenderer.Raster(maskPixels);
            using var thumb=full.Resize(new SkiaSharp.SKImageInfo(64,48),new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear));
            if(thumb!=null)
            {
                using var image=SkiaSharp.SKImage.FromBitmap(thumb);
                using var encoded=image.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
                if(encoded!=null)preview.Source=new Bitmap(new MemoryStream(encoded.ToArray()));
            }
        }
        panel.Children.Add(LiveryRow(preview,edit,B9("?",()=>ShowCreatorHelp("Masque de calque"),"Comprendre la couverture du masque")));
        if(effect.Mask!=null)
        {
            var density=new NumericUpDown{Minimum=0,Maximum=100,Value=(decimal)((effect.MaskDensity??1)*100)};
            panel.Children.Add(LiveryRow(WorkshopSecondary("Densité (%)"),density,WorkshopButton("Appliquer",()=>
                Change(Current() with {MaskDensity=(double)(density.Value??100)/100},"Densité du masque"))));
            panel.Children.Add(WorkshopButton("Activer / désactiver le masque",()=>Change(Current() with {Disabled=!Current().Disabled},"Visibilité du masque")));
            panel.Children.Add(WorkshopButton("Retirer le masque",()=>{
                var value=Current(); Change(value with {Mask=null,Anchor=null,AnchorFrame=null,MaskTransform=null},"Retirer le masque",FindMask(doc,value.Mask),null,true);
                panel.Children.Clear();panel.Children.Add(CompositionProperties(doc,layer,group));
            }));
        }
        return panel;
    }

    private static ImageShape? FindMask(Document doc,Guid? id) => id==null?null:
        doc.Layers.SelectMany(layer=>layer.Shapes).OfType<ImageShape>().FirstOrDefault(image=>image.Id==id);

    private async System.Threading.Tasks.Task<(LayerComposition Effect,ImageShape Mask)?> EditCompositionMask(
        Document doc, ILayer? layer,ObjectBrowserLayerGroup? group,LayerComposition effect,ImageShape? previous)
    {
        var project=doc.Livery!;
        var (w,h)=RasterSize(project);
        if(previous?.AvailablePixels is {} native){w=native.Width;h=native.Height;}
        var coverage=new byte[checked(w*h)];
        Array.Fill(coverage,(byte)255);
        if(previous?.AvailablePixels is {} pixels)
        {
            if(pixels.Width!=w||pixels.Height!=h)throw new InvalidDataException("Dimensions du masque incompatibles.");
            var rgba=pixels.CopyRgba();
            for(int i=0;i<coverage.Length;i++)coverage[i]=rgba[4*i+3];
        }
        int pw=Math.Max(1,(int)Math.Round(w*Math.Min(640d/w,420d/h)));
        int ph=Math.Max(1,(int)Math.Round(h*Math.Min(640d/w,420d/h)));
        using var bitmap=new WriteableBitmap(new PixelSize(pw,ph),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Opaque);
        var display=new Image{Source=bitmap,Width=pw,Height=ph,Stretch=Avalonia.Media.Stretch.Fill};
        void Refresh()
        {
            var row=new byte[pw*4];
            using var frame=bitmap.Lock();
            for(int y=0;y<ph;y++)
            {
                for(int x=0;x<pw;x++){byte value=coverage[(int)((long)y*h/ph)*w+(int)((long)x*w/pw)];row[x*4]=row[x*4+1]=row[x*4+2]=value;row[x*4+3]=255;}
                Marshal.Copy(row,0,frame.Address+y*frame.RowBytes,row.Length);
            }
            display.InvalidateVisual();
        }
        var tone=new Slider{Minimum=0,Maximum=255,Value=0};
        var radius=new NumericUpDown{Minimum=1,Maximum=2048,Value=64,Increment=4};
        var gradient=new CheckBox{Content="Dégradé vers transparent"};
        var linked=new CheckBox{Content="Lier les transformations au contenu",IsChecked=effect.Anchor!=null};
        var offsetX=new NumericUpDown{Minimum=-8192,Maximum=8192,Increment=8,Value=0};
        var offsetY=new NumericUpDown{Minimum=-8192,Maximum=8192,Increment=8,Value=0};
        var rotation=new NumericUpDown{Minimum=-360,Maximum=360,Increment=5,Value=0};
        var scale=new NumericUpDown{Minimum=1,Maximum=400,Increment=5,Value=100};
        Avalonia.Point? start=null,last=null;
        Avalonia.Point At(PointerEventArgs e)
        {
            var point=e.GetPosition(display);
            return new(Math.Clamp(point.X/pw*w,0,w-1),Math.Clamp(point.Y/ph*h,0,h-1));
        }
        void Paint(Avalonia.Point at)
        {
            double r=(double)(radius.Value??64);byte value=(byte)Math.Round(tone.Value);
            for(int y=Math.Max(0,(int)(at.Y-r));y<Math.Min(h,(int)(at.Y+r+1));y++)
                for(int x=Math.Max(0,(int)(at.X-r));x<Math.Min(w,(int)(at.X+r+1));x++)
                    if((x-at.X)*(x-at.X)+(y-at.Y)*(y-at.Y)<=r*r)coverage[y*w+x]=value;
        }
        display.PointerPressed+=(_,e)=>{if(!e.GetCurrentPoint(display).Properties.IsLeftButtonPressed)return;
            start=last=At(e);e.Pointer.Capture(display);
            if(gradient.IsChecked!=true){Paint(start.Value);Refresh();}};
        display.PointerMoved+=(_,e)=>{
            if(last is not {} prior || gradient.IsChecked==true)return;
            var next=At(e);var steps=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(Math.Pow(next.X-prior.X,2)+Math.Pow(next.Y-prior.Y,2))/Math.Max(1,(double)(radius.Value??64)/2)));
            for(int i=1;i<=steps;i++)Paint(new(prior.X+(next.X-prior.X)*i/steps,prior.Y+(next.Y-prior.Y)*i/steps));
            last=next;Refresh();
        };
        display.PointerReleased+=(_,e)=>{
            if(start is {} origin && gradient.IsChecked==true)
            {
                var end=At(e);double dx=end.X-origin.X,dy=end.Y-origin.Y,den=dx*dx+dy*dy;
                if(den>1)for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                    coverage[y*w+x]=(byte)Math.Round(tone.Value*(1-Math.Clamp(((x-origin.X)*dx+(y-origin.Y)*dy)/den,0,1)));
                Refresh();
            }
            start=last=null;e.Pointer.Capture(null);
        };
        var dialog=new Window{Title="Masque de composition",Width=740,Height=740,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var page=new StackPanel{Spacing=8,Margin=new Thickness(14)};
        page.Children.Add(display);
        page.Children.Add(LiveryRow(WorkshopButton("Noir",()=>{tone.Value=0;}),WorkshopButton("Gris",()=>{tone.Value=128;}),WorkshopButton("Blanc",()=>{tone.Value=255;})));
        page.Children.Add(LiveryRow(WorkshopSecondary("Niveau de gris"),tone,WorkshopSecondary("Rayon (px)"),radius));
        page.Children.Add(gradient);
        var edge=new NumericUpDown{Minimum=1,Maximum=64,Value=3};
        page.Children.Add(LiveryRow(WorkshopSecondary("Contour (px)"),edge,
            WorkshopButton("Lisser",()=>{coverage=new PixelSelection(w,h,coverage).Smooth((int)(edge.Value??3)).Coverage;Refresh();}),
            WorkshopButton("Progressif",()=>{coverage=new PixelSelection(w,h,coverage).Filter((int)(edge.Value??3),SelectionFilter.Feather).Coverage;Refresh();})));
        if(_pixelSelection is {} selected && (selected.Width,selected.Height)==(w,h))
            page.Children.Add(WorkshopButton("Depuis la sélection",()=>{coverage=(byte[])selected.Coverage.Clone();Refresh();}));
        page.Children.Add(LiveryRow(WorkshopButton("Tout blanc",()=>{Array.Fill(coverage,(byte)255);Refresh();}),
            WorkshopButton("Tout noir",()=>{Array.Clear(coverage);Refresh();}),
            WorkshopButton("Inverser",()=>{for(int i=0;i<coverage.Length;i++)coverage[i]=(byte)(255-coverage[i]);Refresh();})));
        page.Children.Add(linked);
        page.Children.Add(LiveryRow(WorkshopSecondary("Déplacement X / Y (px)"),offsetX,offsetY));
        page.Children.Add(LiveryRow(WorkshopSecondary("Rotation / échelle (%)"),rotation,scale));
        page.Children.Add(LiveryRow(WorkshopButton("Enregistrer",()=>dialog.Close(true),true),WorkshopButton("Annuler",()=>dialog.Close(false))));
        dialog.Content=new ScrollViewer{Content=page};
        Refresh();
        if(!await dialog.ShowDialog<bool>(this))return null;
        var bounds=doc.PageBounds;
        var center=new Core.Point(bounds.CenterX,bounds.CenterY);
        var attachment=effect.ResolveMask(doc);
        var shift=DocumentAffine.Translation((double)(offsetX.Value??0)*bounds.Width/w,(double)(offsetY.Value??0)*bounds.Height/h);
        double factor=(double)(scale.Value??100)/100;
        var transform=shift*DocumentAffine.Around(center,DocumentAffine.Rotation((double)(rotation.Value??0))*DocumentAffine.Scale(factor,factor))*attachment;
        var candidates=(layer==null?group!.Members:new[]{layer}).SelectMany(item=>item.Shapes)
            .Where(shape=>shape.IsVisible).ToArray();
        var anchor=candidates.FirstOrDefault(shape=>!shape.IsLocked)??candidates.FirstOrDefault();
        var mask=new ImageShape(ImagePixels.CompressRgba(w,h,MaskRgba(coverage)),center,previous?.Id,"Masque de composition"){IsLocked=true,IsVisible=false};
        mask.Resize(bounds.Width,bounds.Height);
        mask.SetSourceMetadata(layer!=null&&project.IsRasterLayer(layer.Id)?RasterPaintLayers.MaskName:"Masque de composition",null);
        bool follow=linked.IsChecked==true&&anchor!=null;
        return (effect with {Mask=mask.Id,Disabled=false,MaskTransform=transform,Anchor=follow?anchor!.Id:null,
            AnchorFrame=follow?LayerComposition.Frame(anchor!):null},mask);
    }
}
