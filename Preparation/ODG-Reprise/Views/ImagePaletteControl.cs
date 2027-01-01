// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

// Optional, real sections supplied by the host. The shared palette knows only
// controls and resource keys; application-specific features stay in the host.
internal sealed record ImagePaletteSection(string Id,string HeaderResourceKey,Func<ImagePaletteViewModel,Control> CreateContent,bool IsExpanded=false);

internal sealed class ImagePaletteControl : UserControl
{
    internal readonly Dictionary<string,Expander> Sections=new();
    internal readonly Dictionary<string,Slider> Sliders=new();
    internal readonly Dictionary<string,NumericStepperControl> Numbers=new();
    internal readonly Dictionary<string,Button> Buttons=new();
    internal readonly Dictionary<string,Button> Resets=new();
    private readonly CompactColorPickerControl _alphaPicker = new();
    private Guid _alphaSelection;
    private string? _alphaSetting;
    private readonly ComboBox _imageBlend = new();
    internal readonly Dictionary<string,CheckBox> Flags=new();
    private readonly TextBlock _selection=new(),_status=new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private bool _refreshing;
    private NumericStepperControl? _editingNumber;
    private readonly ImageHistogramControl _histogram=new();
    internal ImagePaletteViewModel Model { get; }
    internal ScrollViewer Scroll { get; }
    internal ImagePaletteControl(ImagePaletteViewModel model,IEnumerable<ImagePaletteSection>? additionalSections=null)
    {
        Model=model;DataContext=model;
        string Text(string key)=>Application.Current!.TryFindResource("Image."+key,out var value)?value?.ToString()??key:key;
        TextBlock Label(string key)
        {
            var label=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
            label.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("SecondaryTextBrush"));
            label.Bind(TextBlock.TextProperty,new DynamicResourceExtension("Image."+key));return label;
        }
        var root=new StackPanel{Spacing=8,VerticalAlignment=VerticalAlignment.Top};
        void Section(string id,string resourceKey,Control content,bool expanded=true)
        {
            if(string.IsNullOrWhiteSpace(id)||Sections.ContainsKey(id))throw new ArgumentException("Section IDs must be unique.",nameof(additionalSections));
            ArgumentNullException.ThrowIfNull(content);
            var section=new Expander{Name="ImageSection"+id,Content=content,IsExpanded=expanded,HorizontalAlignment=HorizontalAlignment.Stretch,
                HorizontalContentAlignment=HorizontalAlignment.Stretch};
            section.Classes.Add("od-panel-section");
            section.Bind(Expander.HeaderProperty,new DynamicResourceExtension(resourceKey));
            Sections.Add(id,section);root.Children.Add(section);
        }
        Button Button(string key)
        {
            var button=new Button{Name="Image"+key,MinHeight=32,HorizontalAlignment=HorizontalAlignment.Stretch};
            button.ContentTemplate=new FuncDataTemplate<string>((text,_)=>new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap});
            button.Bind(Avalonia.Controls.Button.ContentProperty,new DynamicResourceExtension("Image."+key));
            button.Command=model.Commands[key];Buttons.Add(key,button);return button;
        }
        var crop=new StackPanel{Spacing=6};crop.Children.Add(_selection);
        crop.Children.Add(new Button{Name="ImageEditProperties",Content="Modifier l'image…",Command=model.Commands["Properties"],HorizontalAlignment=HorizontalAlignment.Stretch});
        crop.Children.Add(Button("Crop"));crop.Children.Add(Button("ResetCrop"));Section("Image","Image.Title",crop);
        _selection.TextWrapping=TextWrapping.Wrap;_selection.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("SecondaryTextBrush"));
        var destination=new StackPanel{Spacing=8};
        void Number(string key,double min,double max,double neutral,double step,string? literal=null)
        {
            var row=new StackPanel{Spacing=4};var heading=new Grid{ColumnDefinitions=new("*,28")};heading.Children.Add(literal == null ? Label(key) : new TextBlock { Text=literal, TextWrapping=TextWrapping.Wrap });row.Children.Add(heading);
            var grid=new Grid{ColumnDefinitions=new("*,114"),ColumnSpacing=6};
            var slider=new Slider{Name="Image"+key+"Slider",Minimum=min,Maximum=max,Value=neutral,SmallChange=step,LargeChange=step*10,
                TickFrequency=step,IsSnapToTickEnabled=true,Height=32,MinHeight=0,MinWidth=24};
            slider.Classes.Add("od-panel-slider");
            var number=new NumericStepperControl{Name="Image"+key+"Number",Minimum=min,Maximum=max,Text=neutral.ToString(CultureInfo.CurrentCulture),Step=step,
                FormatString="0.##",Width=114,MinWidth=114,MaxWidth=114,HorizontalAlignment=HorizontalAlignment.Stretch};
            number.FindControl<TextBlock>("UnitLabel")!.IsVisible=false;
            var reset=OpenDarkIcons.Button("reset",Text("ResetOne"),model.Resets[key]);reset.Name="Image"+key+"Reset";reset.Classes.Add("od-small");
            reset.Bind(ToolTip.TipProperty,new DynamicResourceExtension("Image.ResetOne"));Resets[key]=reset;heading.Children.Add(reset);Grid.SetColumn(reset,1);
            grid.Children.Add(slider);grid.Children.Add(number);Grid.SetColumn(number,1);row.Children.Add(grid);destination.Children.Add(row);
            Sliders[key]=slider;Numbers[key]=number;
            void Change(double value)
            {
                if(_refreshing)return;
                model.ValueCommand.Execute(new ImageValueChange(key,value));
            }
            slider.PropertyChanged+=(_,e)=>{if(e.Property==Slider.ValueProperty)Change(slider.Value);};
            number.PropertyChanged+=(_,e)=>
            {
                if(e.Property!=NumericStepperControl.TextProperty||_refreshing)return;
                if((double.TryParse(number.Text,NumberStyles.Float,number.Culture,out var value)||double.TryParse(number.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out value))&&double.IsFinite(value))
                { _editingNumber=number;try{Change(value);}finally{_editingNumber=null;} }
            };
            slider.AddHandler(PointerPressedEvent,(_,_)=>model.BeginDrag(this),RoutingStrategies.Tunnel);
            slider.AddHandler(PointerReleasedEvent,(_,_)=>model.EndDrag(this),RoutingStrategies.Bubble,handledEventsToo:true);
            slider.PointerCaptureLost+=(_,_)=>model.EndDrag(this);
            var stepButtons=new[]{number.FindControl<Button>("DecrementButton")!,number.FindControl<Button>("IncrementButton")!};
            number.AddHandler(PointerPressedEvent,(_,e)=>
            {
                if(!number.IsEffectivelyEnabled||!e.GetCurrentPoint(number).Properties.IsLeftButtonPressed)return;
                foreach(var button in stepButtons)
                    if(new Rect(button.Bounds.Size).Contains(e.GetPosition(button))){model.BeginDrag(this);break;}
            },RoutingStrategies.Tunnel,handledEventsToo:true);
            number.AddHandler(PointerReleasedEvent,(_,_)=>model.EndDrag(this),RoutingStrategies.Tunnel,handledEventsToo:true);
            foreach(var button in stepButtons)button.PointerCaptureLost+=(_,_)=>model.EndDrag(this);
        }
        Section("Settings","Image.Settings",destination);
        Number("Brightness",-100,100,0,1);Number("Contrast",-100,100,0,1);Number("Gamma",.1,5,1,.05);Number("Saturation",0,200,100,1);
        destination=new StackPanel{Spacing=8};
        var blendSection = new Expander { Name="ImageSectionBlend", Header="Fusion de l’image", Content=destination,
            IsExpanded=false, HorizontalAlignment=HorizontalAlignment.Stretch, HorizontalContentAlignment=HorizontalAlignment.Stretch };
        blendSection.Classes.Add("od-panel-section");Sections.Add("Blend", blendSection);root.Children.Add(blendSection);
        _imageBlend.ItemsSource=ImagePaletteViewModel.BlendNames;
        _imageBlend.SelectionChanged+=(_,_) =>
        {
            if (!_refreshing && _imageBlend.SelectedIndex >= 0)
                Model.SetImageBlend?.Invoke(ImagePaletteViewModel.BlendKeys[_imageBlend.SelectedIndex]);
        };
        destination.Children.Add(_imageBlend);
        destination=new StackPanel{Spacing=8};
        var fadeSection = new Expander { Name="ImageSectionFade", Header="Fondu des bords", Content=destination,
            IsExpanded=false, HorizontalAlignment=HorizontalAlignment.Stretch, HorizontalContentAlignment=HorizontalAlignment.Stretch };
        fadeSection.Classes.Add("od-panel-section");Sections.Add("Fade", fadeSection);root.Children.Add(fadeSection);
        Number("FadeLeft",0,100,0,1,"Gauche (%)");Number("FadeRight",0,100,0,1,"Droite (%)");
        Number("FadeTop",0,100,0,1,"Haut (%)");Number("FadeBottom",0,100,0,1,"Bas (%)");
        Number("FadeLeftPixels",0,8192,0,1,"Gauche (px)");Number("FadeRightPixels",0,8192,0,1,"Droite (px)");
        Number("FadeTopPixels",0,8192,0,1,"Haut (px)");Number("FadeBottomPixels",0,8192,0,1,"Bas (px)");
        Number("FadeStrength",0,100,100,1,"Intensité (%)");Number("FadeSoftness",0,100,0,1,"Douceur (%)");
        destination=new StackPanel{Spacing=8};
        var alphaSection = new Expander { Name="ImageSectionColorAlpha", Header="Couleur vers alpha", Content=destination,
            IsExpanded=false, HorizontalAlignment=HorizontalAlignment.Stretch, HorizontalContentAlignment=HorizontalAlignment.Stretch };
        alphaSection.Classes.Add("od-panel-section");Sections.Add("ColorAlpha", alphaSection);root.Children.Add(alphaSection);
        _alphaPicker.SetCaption("Couleur à rendre transparente");
        destination.Children.Add(_alphaPicker);
        Number("ColorAlphaTolerance",0,100,0,1,"Tolérance (%)");
        var alphaActions = new StackPanel { Orientation=Orientation.Horizontal, Spacing=6 };
        var alphaApply = new Button { Content="Appliquer" };
        alphaApply.Click += (_,_) => Model.SetColorAlpha?.Invoke(_alphaPicker.ColorHex);
        var alphaPick = new Button { Content="Pipette" };
        alphaPick.Click += (_,_) => Model.PickColorAlpha?.Invoke();
        var alphaReset = new Button { Content="Retirer" };
        alphaReset.Click += (_,_) => Model.SetColorAlpha?.Invoke(null);
        alphaActions.Children.Add(alphaApply);alphaActions.Children.Add(alphaPick);alphaActions.Children.Add(alphaReset);
        destination.Children.Add(alphaActions);
        destination=new StackPanel{Spacing=8};Section("Levels","Image.Levels",destination);
        destination.Children.Add(Label("Histogram"));destination.Children.Add(_histogram);
        Number("LevelsBlack",0,254,0,1);Number("LevelsMid",.1,5,1,.05);Number("LevelsWhite",1,255,255,1);
        destination=new StackPanel{Spacing=8};Section("Effects","Image.Effects",destination);
        var flags=new StackPanel{Spacing=4};destination.Children.Add(flags);
        foreach(var key in new[]{"Grayscale","Invert","Threshold"})
        {
            var box=new CheckBox{Name="Image"+key,Command=model.Commands[key],IsThreeState=true,Margin=new Thickness(0,0,6,0)};
            box.Bind(CheckBox.ContentProperty,new DynamicResourceExtension("Image."+key));Flags[key]=box;flags.Children.Add(box);
        }
        Number("ThresholdValue",0,255,128,1);
        var actions=new StackPanel{Spacing=6};actions.Children.Add(Button("BeforeAfter"));actions.Children.Add(Button("Reset"));Section("Comparison","Image.Comparison",actions);
        foreach(var section in additionalSections??Array.Empty<ImagePaletteSection>())Section(section.Id,section.HeaderResourceKey,section.CreateContent(model),section.IsExpanded);
        root.Children.Add(_status);
        var layout=new Grid{RowDefinitions=new("Auto,*"),Margin=new Thickness(6,10)};
        var title=new TextBlock{FontWeight=FontWeight.Bold,Margin=new Thickness(0,0,0,10)};title.Bind(TextBlock.TextProperty,new DynamicResourceExtension("Image.Title"));layout.Children.Add(title);
        // Fill the available viewport; a height cap would center the scroller
        // in a tall host and leave an artificial gap above the first section.
        var scroll=new ScrollViewer{Name="ImageScroll",Content=root,VerticalContentAlignment=VerticalAlignment.Top,
            VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};scroll.Classes.Add("od-panel-scroll");
        Scroll=scroll;
        // This is a slider + fixed-width stepper row, not a label/input grid.
        PanelInputLayout.SetEnabled(scroll,false);Grid.SetRow(scroll,1);layout.Children.Add(scroll);Content=layout;
        LostFocus+=(_,_)=>model.FinishInput();
        // Both controls live for the owner's lifetime, including while a tab
        // is hidden or the floating host is closed. Keep their values current.
        model.PropertyChanged+=ModelChanged;
        AttachedToVisualTree+=(_,_)=>Refresh();
        DetachedFromVisualTree+=(_,_)=>{model.EndDrag(this);_histogram.SetBins(null);};
        Refresh();
    }
    private void ModelChanged(object? sender,PropertyChangedEventArgs args)
    {
        if(args.PropertyName==nameof(ImagePaletteViewModel.HistogramBins))_histogram.SetBins(Model.HistogramBins);
        else Refresh();
    }
    private void Refresh()
    {
        _refreshing=true;
        try
        {
            _selection.Text=Model.SelectionText;_status.Text=Model.StatusText;
            _histogram.SetBins(Model.HistogramBins);
            var image = Model.Selection.Count > 0 ? Model.Selection[0] : null;
            var id = image?.Id ?? Guid.Empty;
            var alpha = image?.VisibleAdjustments.ColorToAlpha;
            if (id != _alphaSelection || alpha != _alphaSetting)
            {
                _alphaSelection=id;_alphaSetting=alpha;
                _alphaPicker.ColorHex=alpha??"#FFFFFF";
            }
            _alphaPicker.IsEnabled=Model.Compatible;
            _imageBlend.IsEnabled=Model.Compatible;
            var blend = image?.ArtworkBlend ?? "norm";
            _imageBlend.SelectedIndex=Array.IndexOf(ImagePaletteViewModel.BlendKeys, blend);
            foreach(var key in Buttons.Keys)Buttons[key].IsEnabled=Model.Commands[key].CanExecute(null);
            foreach(var key in Flags.Keys)Flags[key].IsEnabled=Model.Commands[key].CanExecute(null);
            foreach(var key in Resets.Keys)Resets[key].IsEnabled=Model.Resets[key].CanExecute(null);
            foreach(var key in Sliders.Keys)
            {
                var value=Model.SliderValue(key);Sliders[key].Value=value;
                if(!ReferenceEquals(_editingNumber,Numbers[key]))Numbers[key].Text=Model.NumberValue(key)?.ToString("0.##",Numbers[key].Culture)??"";
                Sliders[key].IsEnabled=Numbers[key].IsEnabled=Model.ValueCommand.CanExecute(new ImageValueChange(key,value));
            }
            foreach(var key in Flags.Keys)Flags[key].IsChecked=Model.Flag(key);
            Buttons["BeforeAfter"].Opacity=Model.BeforeAfter?.6:1;
        }
        finally {_refreshing=false;}
    }
}
