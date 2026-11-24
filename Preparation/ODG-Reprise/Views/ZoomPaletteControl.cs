// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using System.Collections.Generic;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class ZoomPaletteControl : UserControl
{
    internal readonly Slider ZoomSlider=new(){Name="ZoomSlider",Minimum=0,Maximum=1000,VerticalAlignment=VerticalAlignment.Center};
    internal readonly NumericStepperControl Percentage=new(){Name="ZoomPercentage",Unit="%",Step=5,FormatString="0.##"};
    internal readonly Button Page=WindowUx.Action("StatusBar.FitPage","FitPageButton");
    internal readonly Button Selection=WindowUx.Action("StatusBar.FitSelection","FitSelectionButton");
    internal readonly Dictionary<double,Button> Presets=new();
    private readonly CanvasViewportControl _viewport;
    private readonly TextBox _editor;
    private bool _refreshing;
    internal ZoomPaletteControl(CanvasViewportControl viewport)
    {
        _viewport=viewport;
        Width=264;
        var body=new StackPanel{Spacing=8};
        var heading=WindowUx.Label("StatusBar.ZoomTitle");heading.FontWeight=FontWeight.SemiBold;
        body.Children.Add(heading);
        var row=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),ColumnSpacing=8};
        row.Children.Add(ZoomSlider);Grid.SetColumn(Percentage,1);row.Children.Add(Percentage);body.Children.Add(row);
        var choices=new UniformGrid{Columns=4};
        foreach(var percentage in new[]{25d,50,75,100,125,150,200,400})
        {
            var button=new Button{Name="ZoomPreset"+percentage,Content=percentage.ToString(CultureInfo.CurrentCulture)+" %",MinWidth=0,Height=28,MinHeight=28,FontSize=12,Padding=new Thickness(4,0),HorizontalContentAlignment=HorizontalAlignment.Center,Margin=new Thickness(2)};
            button.Classes.Add("od-choice");
            button.Click+=(_,_)=>{_viewport.SetZoomPercentage(percentage);Refresh();};
            choices.Children.Add(button);Presets.Add(percentage,button);
        }
        body.Children.Add(choices);
        var actions=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*"),ColumnSpacing=4};
        foreach(var button in new[]{Page,Selection})
        {
            button.HorizontalAlignment=HorizontalAlignment.Stretch;button.MinWidth=0;button.FontSize=12;
            button.ContentTemplate=WindowUx.WrappedChoice;button.Bind(ToolTip.TipProperty,new DynamicResourceExtension(button==Page?"StatusBar.FitPage":"StatusBar.FitSelection"));
            Grid.SetColumn(button,button==Page?0:1);actions.Children.Add(button);
        }
        body.Children.Add(actions);
        Content=new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        _editor=Percentage.FindControl<TextBox>("ValueEditor")!;
        foreach(var name in new[]{"IncrementButton","DecrementButton"})Percentage.FindControl<Button>(name)!.Focusable=true;
        ZoomSlider.Bind(AutomationProperties.NameProperty,new DynamicResourceExtension("StatusBar.ZoomSettings"));
        _editor.Bind(AutomationProperties.NameProperty,new DynamicResourceExtension("StatusBar.ZoomPercentage"));
        Percentage.FindControl<Button>("DecrementButton")!.Bind(AutomationProperties.NameProperty,new DynamicResourceExtension("StatusBar.ZoomOut"));
        Percentage.FindControl<Button>("IncrementButton")!.Bind(AutomationProperties.NameProperty,new DynamicResourceExtension("StatusBar.ZoomIn"));
        Percentage.FindControl<Button>("DecrementButton")!.Bind(ToolTip.TipProperty,new DynamicResourceExtension("StatusBar.ZoomOut"));
        Percentage.FindControl<Button>("IncrementButton")!.Bind(ToolTip.TipProperty,new DynamicResourceExtension("StatusBar.ZoomIn"));
        Percentage.PropertyChanged+=(_,e)=>{if(e.Property==NumericStepperControl.TextProperty&&!_refreshing&&!_editor.IsFocused)CommitPercentage();};
        Percentage.ValueStepped+=CommitPercentage;
        _editor.LostFocus+=(_,_)=>CommitPercentage();
        _editor.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){CommitPercentage();e.Handled=true;}};
        _editor.KeyUp+=(_,e)=>{if(e.Key is Key.Up or Key.Down)CommitPercentage();};
        ZoomSlider.ValueChanged+=(_,_)=>
        {
            if(_refreshing)return;
            var min=_viewport.MinimumZoomPercentage;var max=_viewport.MaximumZoomPercentage;
            _viewport.SetZoomPercentage(min*Math.Pow(max/min,ZoomSlider.Value/1000));Refresh();
        };
        Refresh();
    }
    private void CommitPercentage()
    {
        if(_refreshing)return;
        if(double.TryParse(Percentage.Text,NumberStyles.Float,Percentage.Culture,out var value)||
            double.TryParse(Percentage.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out value))_viewport.SetZoomPercentage(value);
        Refresh();
    }
    internal void Refresh()
    {
        if(_refreshing)return;_refreshing=true;
        try
        {
            var state=_viewport.ViewportState;var percent=state.Zoom/state.ReferenceZoom*100;
            var text=percent.ToString("0.##",CultureInfo.CurrentCulture)+" %";
            AutomationProperties.SetHelpText(ZoomSlider,text);
            Percentage.Minimum=_viewport.MinimumZoomPercentage;Percentage.Maximum=_viewport.MaximumZoomPercentage;
            Percentage.Text=percent.ToString("0.##",Percentage.Culture);
            Percentage.FindControl<Button>("DecrementButton")!.IsEnabled=percent>Percentage.Minimum;
            Percentage.FindControl<Button>("IncrementButton")!.IsEnabled=percent<Percentage.Maximum;
            ZoomSlider.Value=Math.Log(percent/Percentage.Minimum)/Math.Log(Percentage.Maximum/Percentage.Minimum)*1000;
            foreach(var (value,button) in Presets)
            {button.IsVisible=value>=Percentage.Minimum&&value<=Percentage.Maximum;button.Classes.Set("selected",Math.Abs(percent-value)<.00001);}
        }
        finally{_refreshing=false;}
    }
}
