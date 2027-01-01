// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static readonly FilePickerFileType DdsFiles=new("Texture DDS"){Patterns=["*.dds"]};
    private static bool DdsPath(string path)=>Path.GetExtension(path).Equals(".dds",StringComparison.OrdinalIgnoreCase);
    private static Document ReadDdsDocument(string path)
    {
        if(DocumentFormatDetector.Detect(path).Format!=DocumentFormat.Dds)
            throw new InvalidDataException("Le fichier ne contient pas une texture DDS.");
        return (Document)new RasterImporter().Import(path);
    }

    private static (int Width,int Height) TextureDimensions(Document doc)
    {
        if(doc.Livery is { } project)return LiveryGames.Get(project).OutputSize(project);
        return (Math.Max(1,checked((int)Math.Round(doc.WidthMm*96/25.4))),
            Math.Max(1,checked((int)Math.Round(doc.HeightMm*96/25.4))));
    }

    private byte[] CaptureTextureSurface(Document doc,int width,int height)
    {
        if(doc.Livery is { } project)
        {
#if ODL_STUDIO_PRODUCT
            if(_studio007 is { } pane && pane.Doc==doc)return StudioPixels(doc,pane.Car,export:true);
#endif
            var profile=LiveryGames.Get(project);
            var errors=CheckLivery(doc,project,profile,out _,out var overlay,null,checkNative:false);
            if(errors.Count!=0)throw new IOException(string.Join(Environment.NewLine,errors));
            return CaptureLiveryPaint(doc,project,overlay,width,height,null,profile.PreserveAlpha(project));
        }
        var scene=CaptureRasterExport(RasterExportScope.Document);
        return scene.ReadTextureBytes(width,height,new PixelRect(0,0,width,height));
    }

    private async void OnExportDds(object? sender,RoutedEventArgs e)
    {
        if(_viewModel?.Document is not Document doc || _odlIoBusy)return;
        try
        {
            EndImagePreview(true);
            var (width,height)=TextureDimensions(doc);
            var images=doc.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).OfType<ImageShape>();
            var origin=_selectionService.GetSelectedShapes().OfType<ImageShape>().FirstOrDefault(i=>i.DdsOriginal!=null)
                ??images.FirstOrDefault(i=>i.DdsOriginal!=null);
            var source=origin?.DdsOriginal;
            var input=source==null?default:DdsTexture.Inspect(source.Bytes);
            var game=doc.Livery?.Game;
            var preferred=game switch {
                "ac" or "acr" or "ams2"=>"BC3_UNORM",
                "pmr"=>"BC7_UNORM",
                _=>input.Format switch {
                    71 or 72 or 74 or 75 or 77 or 78 or 80 or 83 or 98 or 99=>input.Label+"_UNORM"+(input.Srgb?"_SRGB":""),
                    _=>DdsTexture.Outputs[input.Srgb?1:0]
                }
            };
            var format=new ComboBox{ItemsSource=DdsTexture.Outputs,SelectedItem=preferred,MinWidth=240};
            var mips=new CheckBox{Content="Générer les niveaux de détail (mipmaps)",IsChecked=game=="pmr" || game!="acr" && input.Levels>1};
            var dialog=new Window{Title="Exporter la texture DDS",Width=510,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var body=new StackPanel{Spacing=12,Margin=new Thickness(20)};
            body.Children.Add(WorkshopHeading($"Sortie DDS · {width} × {height} px",20));
            if (doc.Livery is {} project && (width,height) != (project.Width,project.Height))
                body.Children.Add(WorkshopSecondary($"Atelier · {WorkshopDimensions(project)}. Le profil redimensionne la texture à l’export. Le PNG conserve les dimensions de travail."));
            if(source!=null)body.Children.Add(WorkshopSecondary($"{origin!.SourceName} · {input.Label} {(input.Srgb?"sRGB":"")} · {input.Levels} niveau(x)"));
            if(input.Format is 95 or 96 or 81 or 84)
                body.Children.Add(WorkshopSecondary("La vue éditable utilise 8 bits par canal. Pour retrouver les valeurs HDR ou signées, extraire l’original."));
            body.Children.Add(WorkshopSecondary("La compression BC peut altérer les pixels. BC4 conserve le rouge, BC5 le rouge et le vert. Le projet ODL conserve la source DDS."));
            var advanced=new StackPanel{Spacing=6,Children={format,mips}};
            var original=false;
            if(source!=null)advanced.Children.Add(WorkshopButton("Extraire le DDS original sans modifications…",()=>{original=true;dialog.Close(true);}));
            body.Children.Add(new Expander{Header="Format et niveaux de détail",Content=advanced});
            var action=WorkshopButton("Exporter en "+preferred,()=>dialog.Close(true),true);
            format.SelectionChanged+=(_,_)=>action.Content="Exporter en "+format.SelectedItem;
            body.Children.Add(LiveryRow(action,WorkshopButton("Annuler",()=>dialog.Close(false))));
            dialog.Content=body;
            if(!await dialog.ShowDialog<bool>(this))return;
            var file=await StorageProvider.SaveFilePickerAsync(new(){Title="Exporter la texture DDS",DefaultExtension="dds",
                SuggestedFileName="texture.dds",FileTypeChoices=[DdsFiles],ShowOverwritePrompt=false});
            if(file?.TryGetLocalPath() is not { } path)return;
            if(!DdsPath(path))path+=".dds";
            var replace=File.Exists(path);
            if(replace && !await ConfirmOdlOverwrite(path))return;
            if(original)
            {
                var staged=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try
                {
                    await File.WriteAllBytesAsync(staged,source!.Bytes);
                    File.Move(staged,path,replace);
                }
                finally {File.Delete(staged);}
                return;
            }
            var selected=(string)format.SelectedItem!;
            var generate=mips.IsChecked==true;
            var pixels=CaptureTextureSurface(doc,width,height);
            await Task.Run(()=>DdsTexture.Export(path,width,height,pixels,selected,generate,replace));
        }
        catch(Exception ex){await ShowMessage("Export DDS",ex.Message);}
    }
}
