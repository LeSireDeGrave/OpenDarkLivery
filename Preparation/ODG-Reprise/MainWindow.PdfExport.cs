// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async void OnExportPdfClick(object? sender,RoutedEventArgs e)
    {
        EndImagePreview(true);
        if(_viewModel==null)return;
        PdfExportScene? scene=null;
        try
        {
            var document=_viewModel.Document;var selection=_selectionService.GetSelectedShapes().ToArray();var layers=document.Layers.ToArray();
            var scope=new ComboBox { Name="PdfExportScope",ItemsSource=new[]{"Document","Sélection","Calque"},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch };
            var layer=new ComboBox { Name="PdfExportLayer",ItemsSource=layers.Select(l=>l.Name).ToArray(),SelectedIndex=Array.FindIndex(layers,l=>l.Id==document.ActiveLayer.Id),IsVisible=false };
            var dimensions=new TextBlock { Name="PdfExportDimensions",TextWrapping=Avalonia.Media.TextWrapping.Wrap };
            var export=new Button { Name="PdfExportConfirm",Content="Exporter",IsDefault=true };var cancel=new Button { Content="Annuler" };
            var dialog=new Window { Title="Exporter PDF",Width=460,SizeToContent=SizeToContent.Height,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner };
            void Refresh()
            {
                scene?.Dispose();scene=null;layer.IsVisible=scope.SelectedIndex==2;
                try
                {
                    scene=PdfExportScene.Capture(document,new() { Scope=(PdfExportScope)scope.SelectedIndex,Selection=selection,LayerId=layer.SelectedIndex>=0?layers[layer.SelectedIndex].Id:null });
                    dimensions.Text=$"{scene.Bounds.Width:0.######} × {scene.Bounds.Height:0.######} mm";export.IsEnabled=true;
                }
                catch(Exception ex) { dimensions.Text=ex.Message;export.IsEnabled=false; }
            }
            scope.SelectionChanged+=(_,_)=>Refresh();layer.SelectionChanged+=(_,_)=>Refresh();
            cancel.Click+=(_,_)=>dialog.Close(false);export.Click+=(_,_)=>dialog.Close(true);
            dialog.Content=new StackPanel { Margin=new Thickness(20),Spacing=12,Children={scope,layer,dimensions,
                new TextBlock { Text="PDF graphique : couleurs du dessin, texte en contours. Sélection et calque : page ajustée au contenu visible.",TextWrapping=Avalonia.Media.TextWrapping.Wrap },
                new StackPanel { Orientation=Orientation.Horizontal,Spacing=10,HorizontalAlignment=HorizontalAlignment.Right,Children={cancel,export} }} };
            Refresh();WindowUx.Prepare(dialog);if(!await dialog.ShowDialog<bool>(this)||scene==null)return;
            var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title="Exporter PDF",SuggestedFileName="dessin.pdf",DefaultExtension="pdf",ShowOverwritePrompt=true,
                FileTypeChoices=new[]{new FilePickerFileType("PDF") { Patterns=new[]{"*.pdf"} }} });
            if(file==null)return;
            var path=file.Path.LocalPath;
            if(!string.Equals(System.IO.Path.GetExtension(path),".pdf",StringComparison.OrdinalIgnoreCase))
            {
                path+=".pdf";
                if(System.IO.File.Exists(path)&&!await ConfirmAsync("Remplacer le PDF ?",System.IO.Path.GetFileName(path),"Remplacer",240))return;
            }
            scene.Write(path);
        }
        catch(Exception ex) { await ShowMessage("Erreur d’export PDF",ex.Message); }
        finally { scene?.Dispose(); }
    }
}
