// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

internal sealed partial class VectorizationPaletteControl
{
    internal readonly ComboBox AdvancedTreatment=new(){Name="VectorizeAdvancedTreatment",HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left};
    // Same control, retained as an internal accessor for existing UI helpers.
    internal ComboBox Engine=>AdvancedTreatment;
    internal readonly TextBlock EngineStatus=new(){Name="VectorizeEngineStatus",TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock _compactNotice=new(){Name="VectorizeCompactNotice",TextWrapping=TextWrapping.Wrap,IsVisible=false};
    internal readonly StackPanel AdvancedParameters=new(){Name="VectorizeAdvancedParameters",Spacing=6,IsVisible=false};
    private Control? _historicalScope;
    private bool _settingEngine;
    internal string? EngineProfile { get; private set; }
    internal bool UsesGenericParameters=>AdvancedCompactVectorization.IsGeneric(EngineProfile);
    internal bool UsesAdvancedParameters=>EngineProfile==VectorCoreExperimentalProfiles.MiniAdvanced||UsesGenericParameters;
    internal event Action? EngineChanged;

    private static VectorizationOptions AdvancedHostOptions=>new()
    {Mode=VectorizationMode.Color,Colors=5,ToleranceMm=0};

    private static string TreatmentCaption(string? profile)=>profile switch
    {
        null=>"EngineHistorical",
        AdvancedCompactVectorization.Profile=>"EngineOptimized",
        VectorCoreExperimentalProfiles.Existing=>"EngineExactDiagnostic",
        VectorCoreExperimentalProfiles.MiniExact=>"EngineMiniExactDiagnostic",
        _=>"EngineAdvanced"
    };
    private ComboBoxItem AddTreatment(string? profile)
    {
        var caption=new TextBlock{TextWrapping=TextWrapping.Wrap};
        caption.Bind(TextBlock.TextProperty,new DynamicResourceExtension("Vectorize."+TreatmentCaption(profile)));
        var item=new ComboBoxItem{Tag=profile,Content=caption};AdvancedTreatment.Items.Add(item);return item;
    }
    private Control AddEngineSelector(StackPanel body)
    {
        TextBlock Caption(string key)
        {
            var text=new TextBlock{TextWrapping=TextWrapping.Wrap};
            text.Bind(TextBlock.TextProperty,new DynamicResourceExtension("Vectorize."+key));return text;
        }
        var group=new StackPanel{Spacing=6};group.Children.Add(Caption("Treatment"));group.Children.Add(AdvancedTreatment);
        AddTreatment(AdvancedGenericVectorization.Profile);
        if(AdvancedCompactVectorization.Available)AddTreatment(AdvancedCompactVectorization.Profile);
        AddTreatment(null);AdvancedTreatment.SelectedIndex=0;
        AdvancedTreatment.Bind(AutomationProperties.NameProperty,new DynamicResourceExtension("Vectorize.Treatment"));
        AdvancedTreatment.Bind(ToolTip.TipProperty,new DynamicResourceExtension("Vectorize.Treatment"));
        double? nativeMinimum=null;
        void FitCaptions()
        {
            if(AdvancedTreatment.Bounds.Width<=0)return;
            nativeMinimum??=AdvancedTreatment.MinHeight;
            double width=Math.Max(1,AdvancedTreatment.Bounds.Width-56),height=0;
            foreach(var item in AdvancedTreatment.Items.OfType<ComboBoxItem>())
            {
                var caption=(TextBlock)item.Content!;caption.MaxWidth=width;
                var text=new TextBlock{Text=caption.Text,TextWrapping=TextWrapping.Wrap,FontFamily=AdvancedTreatment.FontFamily,
                    FontSize=AdvancedTreatment.FontSize,FontWeight=AdvancedTreatment.FontWeight};
                text.Measure(new Size(width,double.PositiveInfinity));height=Math.Max(height,text.DesiredSize.Height);
            }
            AdvancedTreatment.MinHeight=Math.Max(nativeMinimum.Value,height+AdvancedTreatment.Padding.Top+AdvancedTreatment.Padding.Bottom+
                AdvancedTreatment.BorderThickness.Top+AdvancedTreatment.BorderThickness.Bottom);
        }
        AdvancedTreatment.SizeChanged+=(_,_)=>FitCaptions();
        foreach(var item in AdvancedTreatment.Items.OfType<ComboBoxItem>())
            ((TextBlock)item.Content!).PropertyChanged+=(_,e)=>{if(e.Property==TextBlock.TextProperty)FitCaptions();};
        EngineStatus.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("SecondaryTextBrush"));
        _compactNotice.Bind(TextBlock.TextProperty,new DynamicResourceExtension("Vectorize.CompactNotice"));
        foreach(var key in new[]{"AdvancedScope","AdvancedContract","HistoricalSettingsKept"})AdvancedParameters.Children.Add(Caption(key));
        body.Children.Add(AdvancedParameters);
        AdvancedTreatment.SelectionChanged+=(_,_)=>{
            if(_settingEngine||AdvancedTreatment.SelectedItem is not ComboBoxItem item)return;
            EngineProfile=item.Tag as string;UpdateEnginePresentation();EngineChanged?.Invoke();
        };
        return group;
    }
    internal void SetEngineProfile(string? profile)
    {
        _settingEngine=true;
        try
        {
            EngineProfile=profile;
            // Process-only recipes keep their actual identity and caption.
            AdvancedTreatment.SelectedItem=AdvancedTreatment.Items.OfType<ComboBoxItem>().FirstOrDefault(i=>Equals(i.Tag,profile))??AddTreatment(profile);
            UpdateEnginePresentation();
        }
        finally{_settingEngine=false;}
    }
    private void UpdateEnginePresentation()
    {
        var selectedCaption=TreatmentCaption(EngineProfile);
        AdvancedTreatment.SelectionBoxItemTemplate=new FuncDataTemplate<object>((_,_)=>{
            var text=new TextBlock{Name="VectorizeSelectedEngineCaption",TextWrapping=TextWrapping.Wrap};
            text.Bind(TextBlock.TextProperty,new DynamicResourceExtension("Vectorize."+selectedCaption));return text;
        });
        AdvancedParameters.IsVisible=EngineProfile==VectorCoreExperimentalProfiles.MiniAdvanced;
        GenericParameters.IsVisible=UsesGenericParameters;
        _compactNotice.IsVisible=EngineProfile==AdvancedCompactVectorization.Profile;
        GenericPreserveSharpCorners.IsEnabled=EngineProfile!=AdvancedCompactVectorization.Profile;
        GenericMode.IsVisible=UsesGenericParameters;Mode.IsVisible=!UsesAdvancedParameters;
        foreach(var id in new[]{"Mode","Preparation","Geometry"})
            if(Sections.TryGetValue(id,out var section))section.IsVisible=!UsesAdvancedParameters;
        if(AutoSection!=null)AutoSection.IsVisible=EngineProfile==null;
        if(_historicalScope!=null)_historicalScope.IsVisible=!UsesAdvancedParameters;
    }
}
