// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using OpenDarkLivery.Candidate.ViewModels;
using WPoint=OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private ImagePaletteControl? _imagePalette;
    private ImagePaletteViewModel? _imagePaletteViewModel;
    private ContextualOperationPanel? _imagePanel;
    private ImageShape[] _imagePreviewTargets=Array.Empty<ImageShape>();
    private IReadOnlyList<IShapeStateSnapshot>? _imagePreviewBefore;
    private bool _imageBeforeAfter,_imageChanging;
    private ImageShape? _cropImage;
    private ImageCrop? _cropFrame,_cropStart;
    private WPoint _cropPointerStart;
    private int _cropHandle=-1;
    private IPointer? _cropPointer;
    private ImageShape[] ImageSelection()=>_selectionService.GetSelectedShapes().OfType<ImageShape>().ToArray();
    // Product-specific hosts can contribute real sections without changing the
    // common Image controls or depending on any manufacturing API here.
    private bool _imageAlphaEyedropper;
    partial void ConfigureImagePaletteSections(ImagePaletteViewModel model,List<ImagePaletteSection> sections);
    private bool CanImageSettings()
    {
        var selected=_selectionService.GetSelectedShapes();
        return _viewModel!=null&&!HasWorkOperation&&!_clipboardBusy&&!OperationPaletteDecisionPending&&!_smartCutActive&&!_symmetryActive&&!_booleanActive&&!_contourActive&&_cropImage==null&&
            selected.Count>0&&selected.All(s=>s is ImageShape {AvailablePixels:not null}&&CanEditShape(s,ShapeEditingLocks.None)&&IsShapeEffectivelyVisible(s));
    }
    private bool CanImageCrop()=>CanImageSettings()&&ImageSelection().Length==1&&CanEditShape(ImageSelection()[0],ShapeEditingLocks.Geometry|ShapeEditingLocks.Dimensions)&&
        (AffineGeometry.EffectiveTransform(ImageSelection()[0])*ImageSelection()[0].PixelPlacement).TryInverse(out _);
    private string ImageText(string key)=>CutText("Image."+key);
    private void InitializeImageTools()
    {
        InitializeImageProperties();
        void Register(string id,string key,Action action,Func<bool>? can=null)
        {UiCommands.Register(id,new UiCommand(action,can??CanImageSettings),ImageText(key),"image");}
        Register("image.palette","Title",()=>{EndImagePreview(true);_imagePanel!.IsVisible=true;RefreshImageTools();});
        Register("image.crop","Crop",BeginImageCrop,CanImageCrop);
        Register("image.resetCrop","ResetCrop",()=>ImageAction(ImageText("ResetCrop"),i=>i.SetCrop(null)),()=>CanImageCrop()&&ImageSelection()[0].Crop!=null);
        Register("image.grayscale","Grayscale",()=>ToggleImageFlag("Grayscale"));
        Register("image.invert","Invert",()=>ToggleImageFlag("Invert"));
        Register("image.threshold","Threshold",()=>ToggleImageFlag("Threshold"));
        Register("image.reset","Reset",()=>ImageAction(ImageText("Reset"),i=>i.SetAdjustments(ImageAdjustments.Neutral)),()=>CanImageSettings()&&ImageSelection().Any(i=>i.Adjustments!=ImageAdjustments.Neutral||i.VisibleAdjustments!=ImageAdjustments.Neutral));
        Register("image.beforeAfter","BeforeAfter",()=>{EndImagePreview(true);SetImageBeforeAfter(!_imageBeforeAfter);},()=>CanImageSettings()&&(_imageBeforeAfter||ImageSelection().Any(i=>i.VisibleAdjustments!=ImageAdjustments.Neutral)));
        Register("image.crop.apply","ApplyCrop",ApplyImageCrop,()=>_cropImage!=null&&!OperationPaletteDecisionPending);
        Register("image.crop.cancel","CancelCrop",CancelImageCrop,()=>_cropImage!=null&&!OperationPaletteDecisionPending);
        _imagePaletteViewModel=new ImagePaletteViewModel(UiCommands,PreviewImageValue,()=>EndImagePreview(true));
        _imagePaletteViewModel.SetImageBlend = mode =>
        {
            if (!CanImageSettings() || !ArtworkBlending.CanRender(mode, false) || _viewModel?.Document is not Document document) return;
            EndImagePreview(true);
            var targets = ImageSelection();
            var before = targets.Select(image => image.ArtworkBlend).ToArray();
            if (targets.All(image => (image.ArtworkBlend ?? "norm") == mode)) return;
            document.History.Push(new LiveryEdit("Fusion de l’image", () => Apply(true), () => Apply(false)));
            void Apply(bool forward)
            {
                for (int i = 0; i < targets.Length; i++) targets[i].ArtworkBlend = forward ? mode : before[i];
                document.NotifyModified();
                RedrawImagePreview();RefreshImageTools();
            }
        };
        _imagePaletteViewModel.SetColorAlpha = color =>
        {
            if (!CanImageSettings()) return;
            if (color != null)
            {
                if (!VectorColor.TryParse(color, out var value)) return;
                color = new VectorColor(value.R, value.G, value.B).ToHex();
            }
            var next = color;
            ImageAction("Couleur vers alpha", image => image.SetAdjustments(image.Adjustments with { ColorToAlpha = next }));
        };
        _imagePaletteViewModel.PickColorAlpha = () =>
        {
            if (!CanImageSettings()) return;
            StartColorTool(ColorTool.Eyedropper);
            _imageAlphaEyedropper = _colorTool == ColorTool.Eyedropper;
        };
        var sections=new List<ImagePaletteSection>();ConfigureImagePaletteSections(_imagePaletteViewModel,sections);
        _imagePalette=new ImagePaletteControl(_imagePaletteViewModel,sections);
        var integrated=new ImagePaletteControl(_imagePaletteViewModel,sections);
        _imagePanel=new ContextualOperationPanel{Name="ImagePalette",Child=_imagePalette,IsVisible=false,PreferredWidth=380};
        AttachOperationPalette("ImagePalette","Image.Title",()=>{_imagePaletteViewModel.FinishInput(force:true);_imagePanel.IsVisible=false;},_imagePanel);
        var menu=this.FindControl<MenuItem>("ImageToolsMenu")!;
        foreach(var (id,key) in new[]{("palette","MenuSettings"),("crop","Crop"),("resetCrop","ResetCrop"),("grayscale","Grayscale"),("invert","Invert"),("threshold","Threshold"),("beforeAfter","BeforeAfter"),("reset","Reset")})
        {
            var item=new MenuItem{Tag="image."+id,Command=UiCommands.FindCommand("image."+id)};
            item.Bind(MenuItem.HeaderProperty,this.GetResourceObservable("Image."+key));menu.Items.Add(item);
        }
        CanvasViewport.FindControl<MenuItem>("ImageSettingsContextMenu")!.Command=UiCommands.FindCommand("image.palette");
        CanvasViewport.FindControl<MenuItem>("ImageCropContextMenu")!.Command=UiCommands.FindCommand("image.crop");
        DockShell.AddPanel("image",ImageText("Title"),integrated);
        DockShell.LocalizePanelTitle("image","Image.Title","Image.Title");UpdatePanelMenu();
        CanvasViewport.PaintOverlayRequested+=DrawImageCrop;
        App.LanguageChanged+=RefreshImageTools;
        Closed+=(_,_)=>{EndImagePreview(false);CancelImageCrop();_imagePaletteViewModel.Dispose();App.LanguageChanged-=RefreshImageTools;CanvasViewport.PaintOverlayRequested-=DrawImageCrop;};
        RefreshImageTools();
    }
    private void RefreshImageTools()
    {
        (UiCommands.FindCommand("image.properties") as UiCommand)?.RaiseCanExecuteChanged();
        RefreshVectorization();
        if(_imagePaletteViewModel==null||_imageChanging)return;
        _imagePaletteViewModel.Refresh(ImageSelection(),CanImageSettings(),_imageBeforeAfter);
        foreach(var id in new[]{"palette","crop","resetCrop","grayscale","invert","threshold","reset","beforeAfter","crop.apply","crop.cancel"})
            (UiCommands.FindCommand("image."+id) as UiCommand)?.RaiseCanExecuteChanged();
        var available=CanImageSettings();
        this.FindControl<MenuItem>("ImageToolsMenu")!.IsEnabled=available||CanImageProperties();
        CanvasViewport.FindControl<MenuItem>("ImageSettingsContextMenu")!.IsEnabled=available;
        CanvasViewport.FindControl<MenuItem>("ImageCropContextMenu")!.IsEnabled=CanImageCrop();
    }
    private void ImageSelectionChanged()
    {
        VectorizationSourceChanged();
        if(_imageChanging)return;
        EndImagePreview(false);SetImageBeforeAfter(false);CancelImageCrop();RefreshImageTools();
    }
    private void ImageDocumentChanged()
    {
        VectorizationSourceChanged();
        if(_imageChanging)return;
        EndImagePreview(false);SetImageBeforeAfter(false);CancelImageCrop();RefreshImageTools();
    }
    private void RedrawImagePreview()
    {
        foreach(var panel in DrawingCanvas.GetVisualDescendants().OfType<Panel>().Prepend(DrawingCanvas))
            DocumentImageControl.Compose(panel.Children.ToArray());
        foreach(var c in DrawingCanvas.GetVisualDescendants().OfType<DocumentImageControl>())c.InvalidateVisual();
    }
    private void SetImageBeforeAfter(bool before)
    {
        // Clear on every selection/document change and palette close.
        foreach(var i in _imagePreviewTargets)i.PreviewAdjustments=null;
        _imagePreviewTargets=before?ImageSelection():Array.Empty<ImageShape>();
        foreach(var i in _imagePreviewTargets)i.PreviewAdjustments=ImageAdjustments.Neutral;
        _imageBeforeAfter=before;RedrawImagePreview();RefreshImageTools();
    }
    private void PreviewImageValue(string key,double value)
    {
        if(!CanImageSettings())return;
        if(_imageBeforeAfter)SetImageBeforeAfter(false);
        if(_imagePreviewBefore==null)
        {_imagePreviewTargets=ImageSelection();_imagePreviewBefore=ShapeStateCapture.CaptureMany(_imagePreviewTargets);}
        ImageAdjustments Change(ImageAdjustments a)=>key switch{
            "Brightness"=>a with{Brightness=value},"Contrast"=>a with{Contrast=value},"Gamma"=>a with{Gamma=value},"Saturation"=>a with{Saturation=value},
            "LevelsBlack"=>a with{LevelsBlack=Math.Min(value,a.LevelsWhite-1)},"LevelsWhite"=>a with{LevelsWhite=Math.Max(value,a.LevelsBlack+1)},
            "LevelsMid"=>a with{LevelsMid=value},
            "FadeLeft"=>a with{FadeLeft=value},"FadeRight"=>a with{FadeRight=value},"FadeTop"=>a with{FadeTop=value},"FadeBottom"=>a with{FadeBottom=value},
            "FadeLeftPixels"=>a with{FadeLeftPixels=value},"FadeRightPixels"=>a with{FadeRightPixels=value},
            "FadeTopPixels"=>a with{FadeTopPixels=value},"FadeBottomPixels"=>a with{FadeBottomPixels=value},
            "FadeStrength"=>a with{FadeStrength=value},"FadeSoftness"=>a with{FadeSoftness=value},
            "ColorAlphaTolerance"=>a with{ColorAlphaTolerance=value},
            _=>a with{ThresholdValue=value}};
        foreach(var i in _imagePreviewTargets){var a=Change(i.VisibleAdjustments);a.Validate();i.PreviewAdjustments=a;}
        RedrawImagePreview();RefreshImageTools();
    }
    private void EndImagePreview(bool commit)
    {
        var before=_imagePreviewBefore;if(before==null)return;
        _imagePreviewBefore=null;var targets=_imagePreviewTargets;_imagePreviewTargets=Array.Empty<ImageShape>();
        _imageChanging=true;
        try
        {
            foreach(var i in targets){if(commit&&CanEditShape(i,ShapeEditingLocks.None))i.SetAdjustments(i.VisibleAdjustments);i.PreviewAdjustments=null;}
            if(commit)RecordShapeHistory(ImageText("Settings"),before,ShapeStateCapture.CaptureMany(targets),coalesce:false);
        }
        finally {_imageChanging=false;}
        RedrawImagePreview();RefreshImageTools();
    }
    private void ImageAction(string name,Action<ImageShape> change)
    {
        EndImagePreview(true);SetImageBeforeAfter(false);
        var targets=ImageSelection();var before=ShapeStateCapture.CaptureMany(targets);
        _imageChanging=true;
        try {foreach(var i in targets)change(i);RecordShapeHistory(name,before,ShapeStateCapture.CaptureMany(targets),coalesce:false);}
        catch {foreach(var state in before)state.Restore();throw;}
        finally {_imageChanging=false;}
        RefreshAfterHistory();RefreshImageTools();
    }
    private void ToggleImageFlag(string key)
    {
        EndImagePreview(true);var images=ImageSelection();
        bool Flag(ImageAdjustments a)=>key switch{"Grayscale"=>a.IsGrayscale,"Invert"=>a.IsInverted,_=>a.ThresholdEnabled};
        var enabled=!images.All(i=>Flag(i.Adjustments));
        ImageAction(ImageText(key),i=>i.SetAdjustments(key switch{"Grayscale"=>i.Adjustments with{IsGrayscale=enabled},"Invert"=>i.Adjustments with{IsInverted=enabled},_=>i.Adjustments with{ThresholdEnabled=enabled}}));
    }
    private void BeginImageCrop()
    {
        EndImagePreview(true);SetImageBeforeAfter(false);CancelSmartCut();
        EndColorTool();EndInlineTextEditing();ExitPathEditing();CancelPathCreation();
        if(_measurement.IsActive)EndMeasurement();
        if(_symmetryActive)CancelSymmetry();
        if(_booleanActive)CancelBooleanPreview();
        if(_contourActive)CancelContourTool();
        _cropImage=ImageSelection().Single();
        var b=_cropImage.Clip?.Bounds(DocumentAffine.Identity)??new ShapeBounds(0,0,1,1);
        _cropFrame=_cropImage.Crop??new ImageCrop(Math.Clamp(b.MinX,0,1),Math.Clamp(b.MinY,0,1),Math.Clamp(b.MaxX,0,1),Math.Clamp(b.MaxY,0,1));
        RefreshImageTools();_imagePaletteViewModel!.Status(ImageText("CropHint"));
        RefreshTransformationSelection();
        CanvasViewport.InteractionSurface.Focus();DrawImageCrop();
    }
    private void CancelImageCrop()
    {
        var wasActive=_cropImage!=null;
        var pointer=_cropPointer;_cropPointer=null;_cropHandle=-1;_cropImage=null;_cropFrame=null;_cropStart=null;
        if(pointer?.Captured==CanvasViewport.InteractionSurface)pointer.Capture(null);
        foreach(var c in CanvasViewport.InteractionOverlayCanvas.Children.Where(c=>Equals(c.Tag,"image-crop")).ToArray())CanvasViewport.InteractionOverlayCanvas.Children.Remove(c);
        if(wasActive)RefreshTransformationSelection();
        VectorizationCropCancelled();
        RefreshImageTools();
    }
    private void ApplyImageCrop()
    {
        if(TryApplyVectorizationCrop())return;
        if(_cropImage==null||_cropFrame==null||!CanEditShape(_cropImage,ShapeEditingLocks.Geometry|ShapeEditingLocks.Dimensions))return;
        var image=_cropImage;var crop=_cropFrame;var before=ShapeStateCapture.CaptureMany(new[]{image});
        try {image.SetCrop(crop);}
        catch(ArgumentException){_imagePaletteViewModel!.Status(ImageText("EmptyCrop"));return;}
        CancelImageCrop();_imageChanging=true;
        try{RecordShapeHistory(ImageText("Crop"),before,ShapeStateCapture.CaptureMany(new[]{image}),coalesce:false);}
        finally{_imageChanging=false;}
        RefreshAfterHistory();RefreshImageTools();
    }
    private Avalonia.Point CropScreen(WPoint local)
    {
        var world=(AffineGeometry.EffectiveTransform(_cropImage!)*_cropImage!.PixelPlacement).Apply(local);
        return CanvasViewport.ViewportState.WorldToScreen(new(world.X,world.Y));
    }
    private WPoint CropLocal(PointerEventArgs e)
    {
        var world=GetWorldPointerPosition(e);
        return (AffineGeometry.EffectiveTransform(_cropImage!)*_cropImage!.PixelPlacement).Inverse().Apply(new(world.X,world.Y));
    }
    private WPoint[] CropHandles()
    {
        var f=_cropFrame!;var x=(f.Left+f.Right)/2;var y=(f.Top+f.Bottom)/2;
        return new[]{new WPoint(f.Left,f.Top),new WPoint(x,f.Top),new WPoint(f.Right,f.Top),new WPoint(f.Right,y),new WPoint(f.Right,f.Bottom),new WPoint(x,f.Bottom),new WPoint(f.Left,f.Bottom),new WPoint(f.Left,y)};
    }
    private void DrawImageCrop()
    {
        var overlay=CanvasViewport.InteractionOverlayCanvas;
        foreach(var c in overlay.Children.Where(c=>Equals(c.Tag,"image-crop")).ToArray())overlay.Children.Remove(c);
        if(_cropImage==null||_cropFrame==null)return;
        var handles=CropHandles();
        overlay.Children.Add(new Avalonia.Controls.Shapes.Polygon{Tag="image-crop",Points=new Avalonia.Collections.AvaloniaList<Avalonia.Point>(handles.Where((_,i)=>i%2==0).Select(CropScreen)),Stroke=Brushes.DodgerBlue,StrokeThickness=2,Fill=Brushes.Transparent});
        foreach(var p in handles.Select(CropScreen))
        {var dot=new Avalonia.Controls.Shapes.Rectangle{Tag="image-crop",Width=8,Height=8,Fill=Brushes.White,Stroke=Brushes.DodgerBlue,StrokeThickness=1};Canvas.SetLeft(dot,p.X-4);Canvas.SetTop(dot,p.Y-4);overlay.Children.Add(dot);}
        RefreshVectorizationCropInfo();
    }
    private void ImageCropPress(PointerPressedEventArgs e)
    {
        if(!e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed)return;
        var screen=e.GetPosition(CanvasViewport.InteractionSurface);var handles=CropHandles();
        _cropHandle=Array.FindIndex(handles,p=>Avalonia.Point.Distance(CropScreen(p),screen)<=10);
        var local=CropLocal(e);var f=_cropFrame!;
        if(_cropHandle<0 && local.X>=f.Left&&local.X<=f.Right&&local.Y>=f.Top&&local.Y<=f.Bottom)_cropHandle=8;
        if(_cropHandle>=0){_cropPointerStart=local;_cropStart=f;_cropPointer=e.Pointer;e.Pointer.Capture(CanvasViewport.InteractionSurface);}
        e.Handled=true;
    }
    private void ImageCropMove(PointerEventArgs e)
    {
        if(_cropHandle<0||_cropStart==null)return;
        var p=CropLocal(e);var f=_cropStart;var dx=p.X-_cropPointerStart.X;var dy=p.Y-_cropPointerStart.Y;
        var l=f.Left;var t=f.Top;var r=f.Right;var b=f.Bottom;
        if(_cropHandle==8){dx=Math.Clamp(dx,-l,1-r);dy=Math.Clamp(dy,-t,1-b);l+=dx;r+=dx;t+=dy;b+=dy;}
        else
        {
            if(_cropHandle is 0 or 6 or 7)l=Math.Clamp(l+dx,0,r-1e-5);
            if(_cropHandle is 2 or 3 or 4)r=Math.Clamp(r+dx,l+1e-5,1);
            if(_cropHandle is 0 or 1 or 2)t=Math.Clamp(t+dy,0,b-1e-5);
            if(_cropHandle is 4 or 5 or 6)b=Math.Clamp(b+dy,t+1e-5,1);
        }
        _cropFrame=new(l,t,r,b);DrawImageCrop();e.Handled=true;
    }
    private void ImageCropRelease(PointerReleasedEventArgs e)
    {
        _cropHandle=-1;_cropStart=null;var pointer=_cropPointer;_cropPointer=null;
        if(pointer?.Captured==CanvasViewport.InteractionSurface)pointer.Capture(null);e.Handled=true;
    }
}
