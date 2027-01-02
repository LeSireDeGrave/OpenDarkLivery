// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Bitmap = Avalonia.Media.Imaging.Bitmap;
using static OpenDarkLivery.Candidate.AutoMeshJob;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static bool GeneratedPreview(PersonalModel? model) => model!=null &&
        (File.Exists(model.Data("automesh.json")) || File.Exists(model.Data("automesh-wire.png")) ||
         model.Name.Contains("AutoMesh",StringComparison.OrdinalIgnoreCase));

    private static Control PreviewPurpose()
    {
        var text=WorkshopSecondary(T("previewInfo"));
        text.IsVisible=false;
        text.TextWrapping=Avalonia.Media.TextWrapping.Wrap;
        var info=WorkshopButton("ⓘ",()=>text.IsVisible=!text.IsVisible);
        info.FontSize=16;
        info.Padding=new Thickness(5,1);
        info.MinWidth=25;
        info.MinHeight=25;
        ToolTip.SetTip(info,T("previewInfo"));
        Avalonia.Automation.AutomationProperties.SetName(info,T("previewLabel"));
        var label=WorkshopSecondary(T("previewLabel"));
        label.FontSize=12;
        label.VerticalAlignment=VerticalAlignment.Center;
        label.TextWrapping=Avalonia.Media.TextWrapping.Wrap;
        var line=new DockPanel{LastChildFill=true};
        DockPanel.SetDock(info,Dock.Left);
        line.Children.Add(info);
        line.Children.Add(label);
        return new StackPanel{Spacing=4,Children={line,text}};
    }

    private sealed partial class StudioPane
    {
        internal async Task ShowGeneratedModel()
        {
            for (int i=0;i<600 && !disposed && Error==null && (!Ready || Received==0);i++) await Task.Delay(100);
            if (!disposed && Ready && Received>0) OpenPhotos();
            else if (!disposed) await owner.ShowMessage("Showroom Premium", Error ?? Status());
        }
    }
}
