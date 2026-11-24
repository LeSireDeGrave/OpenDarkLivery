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
    private async void OnExportDxfClick(object? sender,RoutedEventArgs e)
    {
        if(_viewModel==null)return;
        try
        {
            var document=_viewModel.Document;
            var selection=_selectionService.GetSelectedShapes().ToArray();
            var scope=new ComboBox { Name="DxfExportScope",SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch,
                ItemsSource=new[]{new ComboBoxItem{Content="Document"},new ComboBoxItem{Content="Sélection",IsEnabled=selection.Length>0},new ComboBoxItem{Content="Calque"}} };
            var layers=document.Layers.ToArray();
            var layer=new ComboBox { Name="DxfExportLayer",ItemsSource=layers.Select(l=>l.Name).ToArray(),
                SelectedIndex=Array.FindIndex(layers,l=>l.Id==document.ActiveLayer.Id),IsVisible=false,HorizontalAlignment=HorizontalAlignment.Stretch };
            scope.SelectionChanged+=(_,_)=>layer.IsVisible=scope.SelectedIndex==2;
            var units=new ComboBox { Name="DxfExportUnit",ItemsSource=new[]{"mm","cm","pouces"},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch };
            var dialog=new Window { Title="Exporter DXF",Width=420,SizeToContent=SizeToContent.Height,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner };
            var cancel=new Button{Content="Annuler"};var export=new Button{Content="Exporter",IsDefault=true};
            cancel.Click+=(_,_)=>dialog.Close(false);export.Click+=(_,_)=>dialog.Close(true);
            dialog.Content=new StackPanel { Margin=new Thickness(20),Spacing=12,Children={new TextBlock{Text="Contenu"},scope,layer,WindowUx.Heading("Export.Unit", "Help.DxfExportUnit"),units,
                new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=10,Children={cancel,export}}} };
            WindowUx.Prepare(dialog);
            if(!await dialog.ShowDialog<bool>(this))return;
            var options=new DxfExportOptions { Scope=(DxfExportScope)scope.SelectedIndex,Unit=(DxfExportUnit)units.SelectedIndex,
                Selection=selection,LayerId=layer.SelectedIndex>=0?layers[layer.SelectedIndex].Id:null };
            var plan=new DxfExporter().Prepare(document,options);
            if(plan.Report.RequiresConfirmation)
            {
                var report=plan.Report;
                var message=$"{report.ExportedObjects} objet(s) exportable(s).\n{report.SkippedObjects.Count} objet(s) non exportable(s).";
                foreach(var group in report.SkippedObjects.GroupBy(o=>o.Reason))message+=$"\n{group.Count()} — {group.Key}";
                foreach(var item in report.SkippedObjects.Take(20))message+=$"\n• {item.Name} ({item.Type})";
                if(report.SkippedObjects.Count>20)message+=$"\n… et {report.SkippedObjects.Count-20} autre(s).";
                foreach(var warning in report.Warnings)message+="\n"+warning;
                var warningDialog=new Window{Title="Export DXF — limitations",Width=560,Height=440,WindowStartupLocation=WindowStartupLocation.CenterOwner};
                var back=new Button{Content="Annuler",IsDefault=true};var proceed=new Button{Content="Continuer"};
                back.Click+=(_,_)=>warningDialog.Close(false);proceed.Click+=(_,_)=>warningDialog.Close(true);
                var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=10,Children={back,proceed}};
                DockPanel.SetDock(buttons,Dock.Bottom);
                warningDialog.Content=new DockPanel{Margin=new Thickness(20),Children={buttons,new ScrollViewer{Content=new TextBlock{Text=message,TextWrapping=Avalonia.Media.TextWrapping.Wrap,Margin=new Thickness(0,0,0,16)}}}};
                WindowUx.Prepare(warningDialog);
                if(!await warningDialog.ShowDialog<bool>(this))return;
            }
            var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title="Exporter DXF",SuggestedFileName="dessin.dxf",DefaultExtension="dxf",
                FileTypeChoices=new[]{ProjectFileDialogConfiguration.DxfFiles} });
            if(file==null)return;
            var path=file.Path.LocalPath;
            if(!string.Equals(System.IO.Path.GetExtension(path),".dxf",StringComparison.OrdinalIgnoreCase))path+=".dxf";
            // Limitations were already presented for an explicit decision above.
            plan.Write(path,acceptLimitations:true);
        }
        catch(Exception ex) { await ShowMessage("Erreur d'export DXF",ex.Message); }
    }
}
