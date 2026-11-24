// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Views;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private async void OnExportSvgClick(object? sender,RoutedEventArgs e)
    {
        EndImagePreview(true);
        if(_viewModel==null)return;
        try
        {
            var document=_viewModel.Document;var selection=_selectionService.GetSelectedShapes().ToArray();var layers=document.Layers.ToArray();
            var scope=new ComboBox { Name="SvgExportScope",ItemsSource=new[]{"Document","Sélection","Calque"},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch };
            var layer=new ComboBox { Name="SvgExportLayer",ItemsSource=layers.Select(l=>l.Name).ToArray(),SelectedIndex=Array.FindIndex(layers,l=>l.Id==document.ActiveLayer.Id),IsVisible=false };
            var dimensions=new TextBlock { Name="SvgExportDimensions",TextWrapping=Avalonia.Media.TextWrapping.Wrap };
            var export=new Button { Name="SvgExportConfirm",Content="Exporter",IsDefault=true };var cancel=new Button { Content="Annuler" };
            var dialog=new Window { Title="Exporter SVG",Width=460,SizeToContent=SizeToContent.Height,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner };
            SvgExportOptions Options()=>new() { Scope=(SvgExportScope)scope.SelectedIndex,Selection=selection,LayerId=layer.SelectedIndex>=0?layers[layer.SelectedIndex].Id:null };
            Document? snapshot=null;
            void Refresh()
            {
                layer.IsVisible=scope.SelectedIndex==2;
                try { snapshot=Options().Snapshot(document);dimensions.Text=$"{snapshot.WidthMm:0.######} × {snapshot.HeightMm:0.######} mm";export.IsEnabled=true; }
                catch(Exception ex) { snapshot=null;dimensions.Text=ex.Message;export.IsEnabled=false; }
            }
            scope.SelectionChanged+=(_,_)=>Refresh();layer.SelectionChanged+=(_,_)=>Refresh();
            cancel.Click+=(_,_)=>dialog.Close(false);export.Click+=(_,_)=>dialog.Close(true);
            dialog.Content=new StackPanel { Margin=new Thickness(20),Spacing=12,Children={scope,layer,dimensions,
                WindowUx.Label("Svg.Description"),
                new StackPanel { Orientation=Orientation.Horizontal,Spacing=10,HorizontalAlignment=HorizontalAlignment.Right,Children={cancel,export} }} };
            Refresh();WindowUx.Prepare(dialog);if(!await dialog.ShowDialog<bool>(this)||snapshot==null)return;
            var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title="Exporter SVG",SuggestedFileName="dessin.svg",DefaultExtension="svg",ShowOverwritePrompt=true,FileTypeChoices=new[]{ProjectFileDialogConfiguration.SvgFiles} });
            if(file==null)return;
            var path=file.Path.LocalPath;
            if(!string.Equals(System.IO.Path.GetExtension(path),".svg",StringComparison.OrdinalIgnoreCase))
            {
                path+=".svg";
                if(System.IO.File.Exists(path)&&!await ConfirmAsync("Remplacer le SVG ?",System.IO.Path.GetFileName(path),"Remplacer",240))return;
            }
            new SvgExporter(_userFontLibrary).Export(snapshot,path);
        }
        catch(Exception ex) { await ShowMessage("Erreur d'export SVG",ex.Message); }
    }
}
