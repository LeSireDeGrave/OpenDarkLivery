// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private ImagePropertiesWindow? _imagePropertiesWindow;
    private bool CanImageProperties()=>_imagePropertiesWindow is null&&_viewModel!=null&&!_clipboardBusy&&
        !OperationPaletteDecisionPending&&!_smartCutActive&&!_symmetryActive&&!_booleanActive&&!_contourActive&&_cropImage is null&&
        _selectionService.GetSelectedShapes().Count==1&&ImageSelection() is [var image]&&image.Width>0&&image.Height>0&&
        AffineGeometry.EffectiveTransform(image).TryInverse(out _)&&CanEditShape(image,ShapeEditingLocks.Dimensions|ShapeEditingLocks.Geometry)&&IsShapeEffectivelyVisible(image);
    private void InitializeImageProperties()
    {
        var command=new UiCommand(()=>_ =EditSelectedImageAsync(),CanImageProperties);
        UiCommands.Register("image.properties",command,"Propriétés de l'image…","image");
        var menu=new MenuItem{Name="ImagePropertiesMenu",Header="Propriétés de l'image…",Command=command};
        this.FindControl<MenuItem>("ImageToolsMenu")!.Items.Insert(0,menu);
        CanvasViewport.FindControl<MenuItem>("ImagePropertiesContextMenu")!.Command=command;
        this.FindControl<MenuItem>("ImageImportPreference")!.IsChecked=DockShell.Layout.ShowImageImportDialog;
        this.FindControl<MenuItem>("ImageImportPreference")!.Click+=(_,_)=>
        {
            DockShell.Layout.ShowImageImportDialog=this.FindControl<MenuItem>("ImageImportPreference")!.IsChecked;
            _workspaceLayoutStore?.Save(DockShell.Layout);
        };
        Closed+=(_,_)=>_imagePropertiesWindow?.Close(false);
    }
    private async Task<string?> ChooseImageSourceAsync()
    {
        var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title="Retrouver le fichier image",AllowMultiple=false,
            FileTypeFilter=new[]{new FilePickerFileType("Images raster"){Patterns=new[]{"*.png","*.jpg","*.jpeg","*.webp","*.bmp"}}}
        });
        return files.Count==1?files[0].TryGetLocalPath():null;
    }
    private async Task<bool> ShowImagePropertiesAsync(ImageShape image,bool importing,Action<ImagePropertiesDraft> apply,
        Point? dropCenter=null,ShapeBounds? page=null,LiveryProject? livery=null)
    {
        if(_imagePropertiesWindow!=null)return false;
        (int Width, int Height)? atlas = livery is null ? null : (livery.Width, livery.Height);
        if (livery is { Game: "ams2" } && Ams2Vehicle.Find(livery.Vehicle) is { } car
            && (long)livery.Width * car.AtlasSize.Height == (long)livery.Height * car.AtlasSize.Width)
            atlas = car.AtlasSize;
        var window=new ImagePropertiesWindow(new(image,page??_viewModel!.Document.PageBounds,importing,dropCenter,
            atlas),importing,apply,ChooseImageSourceAsync);
        _imagePropertiesWindow=window;
        DockShell.Layout.OperationPalettes.TryGetValue("ImageProperties014B",out var saved);window.Fit(this,saved);
        try {return await window.ShowDialog<bool>(this);}
        finally
        {
            DockShell.Layout.OperationPalettes["ImageProperties014B"]=new(window.Position.X,window.Position.Y,window.Width,window.Height);
            _imagePropertiesWindow=null;_workspaceLayoutStore?.Save(DockShell.Layout);RefreshImageTools();
        }
    }
    private async Task EditSelectedImageAsync()
    {
        if(!CanImageProperties())return;
        var image=ImageSelection()[0];EndImagePreview(true);
        var document=_viewModel!.Document;var before=ShapeStateCapture.Capture(image);var world=AffineGeometry.EffectiveTransform(image);
        await ShowImagePropertiesAsync(image,false,draft=>
        {
            if(!ReferenceEquals(document,_viewModel.Document)||DocumentHierarchyLocator.Find(document,image) is null||
                world!=AffineGeometry.EffectiveTransform(image)||!before.StateEquals(ShapeStateCapture.Capture(image))||!CanEditShape(image,ShapeEditingLocks.Dimensions|ShapeEditingLocks.Geometry))
                throw new InvalidOperationException("L'image a changé. Annulez puis rouvrez ses propriétés.");
            _imageChanging=true;
            try
            {
                draft.ApplyTo(image);
                RecordShapeHistory("Propriétés de l'image",new[]{before},ShapeStateCapture.CaptureMany(new[]{image}),coalesce:false);
            }
            catch {before.Restore();throw;}
            finally {_imageChanging=false;}
            RefreshAfterHistory();
        });
    }
    private Task<bool> PrepareImageImportAsync(ImageShape image,Action? commit=null,Point? dropCenter=null,
        ShapeBounds? page=null,LiveryProject? livery=null)=>ShowImagePropertiesAsync(image,true,draft=>
    {
        draft.ApplyTo(image);
        commit?.Invoke();
        if(draft.NeverAsk)
        {
            DockShell.Layout.ShowImageImportDialog=false;
            this.FindControl<MenuItem>("ImageImportPreference")!.IsChecked=false;
        }
    },dropCenter,page,livery);
}
