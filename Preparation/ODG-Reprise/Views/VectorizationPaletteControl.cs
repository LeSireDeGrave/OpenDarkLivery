// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ICommand = System.Windows.Input.ICommand;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

internal enum VectorizationPreviewState { Waiting, Calculating, Ready, ComplexityLimit, Error, Empty, Invalid, Cropping }

internal sealed partial class VectorizationPaletteControl : UserControl,IDisposable
{
    internal readonly ComboBox Mode=new(){Name="VectorizeMode",HorizontalAlignment=HorizontalAlignment.Stretch,SelectedIndex=0};
    internal readonly CheckBox Invert=new(){Name="VectorizeInvert"};
    internal readonly Dictionary<string,Slider> Sliders=new();
    internal readonly Dictionary<string,NumericStepperControl> Numbers=new();
    internal readonly Dictionary<string,Expander> Sections=new();
    internal VectorizationPreviewState PreviewState { get; private set; }
    internal readonly TextBlock PreviewTitle=new(){Name="VectorizePreviewTitle",FontSize=18,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
    internal readonly TextBlock PreviewMessage=new(){Name="VectorizePreviewMessage",TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
    internal readonly TextBlock PreviewElapsed=new(){Name="VectorizePreviewElapsed",Text=" ",MaxLines=1,TextTrimming=TextTrimming.CharacterEllipsis,TextAlignment=TextAlignment.Right};
    internal readonly ProgressBar PreviewActivity=new(){Name="VectorizePreviewActivity",Height=4};
    internal readonly ScrollViewer PreviewNotice=new(){Name="VectorizePreviewNotice",VerticalAlignment=VerticalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center,
        HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto};
    internal readonly Expander TechnicalDetails=new(){Name="VectorizeTechnicalDetails",IsExpanded=false,VerticalAlignment=VerticalAlignment.Top,VerticalContentAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly SelectableTextBlock _technicalText=new(){TextWrapping=TextWrapping.Wrap};
    internal readonly Image Original=new(){Name="VectorizeOriginal",Stretch=Stretch.Uniform};
    internal readonly Image Result=new(){Name="VectorizeResult",Stretch=Stretch.Uniform};
    internal readonly TextBlock Status=new SelectableTextBlock{Name="VectorizeStatus",TextWrapping=TextWrapping.Wrap};
    internal readonly ScrollViewer Diagnostics=new(){Name="VectorizeDiagnostics",VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
    internal readonly TextBlock Dimensions=new SelectableTextBlock{Name="VectorizeDimensions",TextWrapping=TextWrapping.Wrap};
    internal readonly TextBlock ComplexityText=new(){Name="VectorizeComplexity",TextWrapping=TextWrapping.Wrap};
    internal readonly StackPanel ComplexityPanel=new(){Name="VectorizeComplexityPanel",Spacing=6,IsVisible=false};
    internal readonly Button Crop=new(){Name="VectorizeCrop",HorizontalAlignment=HorizontalAlignment.Stretch};
    internal Button Continue=>Apply;
    internal readonly Button Reset=new(){Name="VectorizeReset",HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
    internal readonly ComboBox Comparison=new(){Name="VectorizeComparison",SelectedIndex=0,MinWidth=100,HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly ComboBox Zoom=new(){Name="VectorizeZoom",SelectedIndex=0,MinWidth=80};
    internal readonly TextBlock State=new(){Name="VectorizeState",MaxLines=1,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    internal readonly ScrollViewer SettingsScroll=new(){Name="VectorizeSettingsScroll"};
    internal readonly Grid PreviewArea=new(){Name="VectorizePreviewArea",RowDefinitions=new("Auto,*"),RowSpacing=8};
    internal readonly Grid FeedbackArea=new(){Name="VectorizeFeedbackArea",RowDefinitions=new("Auto,*"),RowSpacing=6};
    internal readonly TextBlock CompactSummary=new(){Name="VectorizeCompactSummary",MaxLines=1,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    internal readonly Button DetailsButton=new(){Name="VectorizeShowDetails",ContentTemplate=WindowUx.WrappedChoice};
    internal readonly ScrollViewer EngineReceipt=new(){Name="VectorizeEngineReceipt",HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
    internal readonly ScrollViewer Analysis=new(){Name="VectorizeAnalysis",HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
    internal readonly Grid Header=new(){Name="VectorizeHeader",ColumnSpacing=12,RowSpacing=6};
    internal readonly Grid Footer=new(){Name="VectorizeFooter",ColumnDefinitions=new("*,128,128,128"),ColumnSpacing=8};
    internal TextBlock OriginalHeader { get; private set; }=null!;
    internal TextBlock ResultHeader { get; private set; }=null!;
    internal Border OriginalFrame { get; private set; }=null!;
    internal Border ResultFrame { get; private set; }=null!;
    internal event Action? DetailRequested;
    private bool _resetting;
    private TopLevel? _topLevel;
    private readonly List<(ScrollViewer Scroll,Image Image)> _previewViews=new();
    internal double PreviewZoom=>Math.Pow(2,Math.Max(0,Zoom.SelectedIndex));
    internal PixelSize DisplayPixels
    {
        get
        {
            var view=_previewViews.FirstOrDefault(v=>v.Scroll.IsEffectivelyVisible).Scroll;
            var density=_topLevel?.RenderScaling??1;
            var width=Math.Max(32,view?.Bounds.Width??384)*PreviewZoom*density;
            var height=Math.Max(32,view?.Bounds.Height??224)*PreviewZoom*density;
            var scale=Math.Min(1,2048/Math.Max(width,height));
            return new PixelSize(Math.Clamp((int)Math.Round(width*scale),32,2048),Math.Clamp((int)Math.Round(height*scale),32,2048));
        }
    }
    private void Changed(){if(!_resetting)OptionsChanged?.Invoke();}
    internal readonly Button CropApply=new(){Name="VectorizeCropApply",HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly Button CropCancel=new(){Name="VectorizeCropCancel",HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly StackPanel CropActions=new(){Spacing=6,IsVisible=false};
    internal readonly Button Apply=new(){Name="VectorizeApply",HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
    internal readonly Button Cancel=new(){Name="VectorizeCancel",HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
    private Bitmap? _original,_result;
    private readonly StackPanel _mono=new(){Spacing=6},_colors=new(){Spacing=6};
    internal event Action? OptionsChanged;
    internal bool HasValidOptions=>UsesGenericParameters?HasValidGenericOptions:UsesAdvancedParameters || Mode.SelectedIndex is 0 or 1 &&
        new[]{Mode.SelectedIndex==0?"Threshold":"Colors","Smoothing","Tolerance","Area","Denoise","Merge","Resolution"}.Where(key=>key!="Merge"||Mode.SelectedIndex==1).All(key=>
            (double.TryParse(Numbers[key].Text,NumberStyles.Float,Numbers[key].Culture,out var value)||double.TryParse(Numbers[key].Text,NumberStyles.Float,CultureInfo.InvariantCulture,out value))&&
            double.IsFinite(value)&&value>=Numbers[key].Minimum&&value<=Numbers[key].Maximum&&
            (key is not ("Threshold" or "Colors" or "Area" or "Denoise" or "Merge" or "Resolution")||value==Math.Truncate(value)));
    internal VectorizationOptions Options=>UsesAdvancedParameters?AdvancedHostOptions:HistoricalOptions;
    internal VectorizationOptions HistoricalOptions=>new(){Mode=(VectorizationMode)Mode.SelectedIndex,
        Threshold=(int)Sliders["Threshold"].Value,Invert=Invert.IsChecked==true,Colors=(int)Sliders["Colors"].Value,
        Smoothing=Sliders["Smoothing"].Value,ToleranceMm=Sliders["Tolerance"].Value,MinimumAreaPixels=(int)Sliders["Area"].Value,
        DenoisePasses=(int)Sliders["Denoise"].Value,MergeAreaPixels=Mode.SelectedIndex==1?(int)Sliders["Merge"].Value:0,WorkPercent=(int)Sliders["Resolution"].Value};
    internal VectorizationPaletteControl(ICommand apply,ICommand cancel)
    {
        Apply.Command=apply;Cancel.Command=cancel;
        TextBlock Label(string key)
        {var label=new TextBlock{TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};label.Bind(TextBlock.TextProperty,new DynamicResourceExtension("Vectorize."+key));return label;}
        var body=new StackPanel{Spacing=8,VerticalAlignment=VerticalAlignment.Top};
        var historicalColumns=new Grid{ColumnDefinitions=new("*"),RowDefinitions=new("Auto,Auto"),RowSpacing=8};
        var historicalLeft=new StackPanel{Spacing=8};var historicalRight=new StackPanel{Spacing=8};
        historicalColumns.Children.Add(historicalLeft);historicalColumns.Children.Add(historicalRight);Grid.SetRow(historicalRight,1);
        void Section(string id,string key,Control content,bool expanded=true)
        {
            var section=new Expander{Name="VectorizeSection"+id,Content=content,IsExpanded=expanded,
                HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            section.Classes.Add("od-panel-section");section.Bind(Expander.HeaderProperty,new DynamicResourceExtension("Vectorize."+key));Sections[id]=section;(id=="Geometry"?historicalRight:historicalLeft).Children.Add(section);
        }
        void Number(StackPanel parent,string key,double min,double max,double value,double step)
        {
            var row=new StackPanel{Spacing=4};
            var caption=Label(key);
            caption.Bind(ToolTip.TipProperty,new DynamicResourceExtension("Vectorize."+key));row.Children.Add(caption);
            var grid=new Grid{ColumnDefinitions=new("*,126"),ColumnSpacing=6};
            var slider=new Slider{Name="Vectorize"+key+"Slider",Minimum=min,Maximum=max,Value=value,SmallChange=step,LargeChange=step*10,
                TickFrequency=step,IsSnapToTickEnabled=true,Height=32,MinHeight=0,MinWidth=24};slider.Classes.Add("od-panel-slider");
            var number=new NumericStepperControl{Name="Vectorize"+key+"Number",Minimum=min,Maximum=max,Step=step,Text=value.ToString(CultureInfo.CurrentCulture),
                FormatString="0.###",Width=126,MinWidth=126,MaxWidth=126,HorizontalAlignment=HorizontalAlignment.Stretch};
            // WindowUx gives action buttons a 3-DIP margin; include it in the
            // stepper cells so neither button overflows the established editor.
            number.FindControl<Grid>("StepperLayout")!.ColumnDefinitions=new("*,32,32,Auto");
            number.FindControl<TextBlock>("UnitLabel")!.IsVisible=false;
            grid.Children.Add(slider);grid.Children.Add(number);Grid.SetColumn(number,1);row.Children.Add(grid);parent.Children.Add(row);
            Sliders[key]=slider;Numbers[key]=number;var updating=false;
            slider.PropertyChanged+=(_,e)=>
            {
                if(e.Property!=Slider.ValueProperty||updating)return;
                updating=true;try{number.Text=slider.Value.ToString("0.###",number.Culture);}finally{updating=false;}Changed();
            };
            number.PropertyChanged+=(_,e)=>
            {
                if(e.Property!=NumericStepperControl.TextProperty||updating)return;
                if(!(double.TryParse(number.Text,NumberStyles.Float,number.Culture,out var parsed)||double.TryParse(number.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out parsed))||!double.IsFinite(parsed))
                {Changed();return;}
                updating=true;try{slider.Value=Math.Clamp(parsed,min,max);}finally{updating=false;}Changed();
            };
        }
        var engineSelector=AddEngineSelector(body);AddGenericSettings(body,Number);body.Children.Add(historicalColumns);
        var settings=new StackPanel{Spacing=6};var scope=Label("PathScope");scope.Name="VectorizePathScope";_historicalScope=scope;
        scope.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("SecondaryTextBrush"));
        foreach(var key in new[]{"Mono","Color"}){var item=new ComboBoxItem();item.Bind(ContentControl.ContentProperty,new DynamicResourceExtension("Vectorize."+key));Mode.Items.Add(item);}
        Mode.SelectedIndex=0;
        settings.Children.Add(_mono);settings.Children.Add(_colors);Section("Mode","Settings",settings);
        Number(_mono,"Threshold",0,255,128,1);Invert.Bind(CheckBox.ContentProperty,new DynamicResourceExtension("Vectorize.Invert"));settings.Children.Add(Invert);
        Number(_colors,"Colors",2,32,6,1);_colors.IsVisible=false;
        Mode.SelectionChanged+=(_,_)=>
        {
            _mono.IsVisible=Mode.SelectedIndex==0;_colors.IsVisible=Mode.SelectedIndex==1;Invert.IsEnabled=Mode.SelectedIndex==0;
            if(Sliders.TryGetValue("Merge",out var merge)){merge.IsEnabled=Mode.SelectedIndex==1;Numbers["Merge"].IsEnabled=Mode.SelectedIndex==1;}
            Changed();
        };
        Invert.IsCheckedChanged+=(_,_)=>Changed();
        AddAutoAssistant(historicalRight);
        var preparation=new StackPanel{Spacing=8};
        Number(preparation,"Denoise",0,3,0,1);Number(preparation,"Merge",0,1000000,0,1);Number(preparation,"Resolution",10,100,100,1);
        foreach(var key in new[]{"Denoise","Merge","Resolution"})
        {
            Sliders[key].Bind(ToolTip.TipProperty,new DynamicResourceExtension("Vectorize."+key+"Hint"));
            Numbers[key].Bind(ToolTip.TipProperty,new DynamicResourceExtension("Vectorize."+key+"Hint"));
        }
        Sliders["Merge"].IsEnabled=Numbers["Merge"].IsEnabled=Mode.SelectedIndex==1;
        Section("Preparation","Preparation",preparation,expanded:false);
        var geometry=new StackPanel{Spacing=8};Number(geometry,"Smoothing",0,100,0,1);Number(geometry,"Tolerance",0,10,.1,.01);Number(geometry,"Area",0,1000000,0,1);
        foreach(var key in new[]{"Tolerance","Area"})
        {
            Sliders[key].Bind(ToolTip.TipProperty,new DynamicResourceExtension("Vectorize."+key+"Hint"));
            Numbers[key].Bind(ToolTip.TipProperty,new DynamicResourceExtension("Vectorize."+key+"Hint"));
        }
        Section("Geometry","Geometry",geometry);
        var preview=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=8};
        var toolbar=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=8};
        foreach(var key in new[]{"Comparison","Original","Result"})
        {var item=new ComboBoxItem();item.Bind(ContentControl.ContentProperty,new DynamicResourceExtension("Vectorize."+key));Comparison.Items.Add(item);}
        var fit=new ComboBoxItem();fit.Bind(ContentControl.ContentProperty,new DynamicResourceExtension("Vectorize.Fit"));Zoom.Items.Add(fit);
        foreach(var text in new[]{"×2","×4","×8"})Zoom.Items.Add(new ComboBoxItem{Content=text});
        Comparison.Bind(ToolTip.TipProperty,new DynamicResourceExtension("Vectorize.Comparison"));
        Zoom.Bind(ToolTip.TipProperty,new DynamicResourceExtension("Vectorize.ZoomHint"));
        toolbar.Children.Add(Comparison);toolbar.Children.Add(Zoom);Grid.SetColumn(Zoom,1);
        var displayLabel=Label("Comparison");var modeLabel=Label("Mode");var engineLabel=((StackPanel)engineSelector).Children[0];
        var displayGroup=new StackPanel{Spacing=6};displayGroup.Children.Add(displayLabel);displayGroup.Children.Add(toolbar);
        var modeGroup=new StackPanel{Spacing=6};modeGroup.Children.Add(modeLabel);modeGroup.Children.Add(Mode);modeGroup.Children.Add(GenericMode);
        Mode.Bind(Avalonia.Automation.AutomationProperties.NameProperty,new DynamicResourceExtension("Vectorize.Mode"));
        Header.Children.Add(displayGroup);Header.Children.Add(engineSelector);Header.Children.Add(modeGroup);
        Grid.SetColumn(engineSelector,1);Grid.SetColumn(modeGroup,2);
        PreviewArea.RowDefinitions=new("*");PreviewArea.Children.Add(preview);
        Comparison.SelectedIndex=Zoom.SelectedIndex=0;
        var columns=new List<Control>();var syncing=false;
        foreach(var (image,key,index) in new[]{(Original,"Original",0),(Result,"Result",1)})
        {
            var column=new Grid{RowDefinitions=new("Auto,*"),RowSpacing=4};var heading=Label(key);heading.Name="Vectorize"+key+"Header";column.Children.Add(heading);
            var view=new ScrollViewer{Name="Vectorize"+key+"Scroll",Content=image,
                HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
            Control content=view;
            if(image==Result)
            {
                var notices=new StackPanel{Margin=new Thickness(16),Spacing=10};
                notices.Children.Add(PreviewTitle);notices.Children.Add(PreviewMessage);
                PreviewNotice.Content=notices;
                PreviewNotice.Bind(BackgroundProperty,new DynamicResourceExtension("PanelBackground"));
                var layers=new Grid();layers.Children.Add(view);layers.Children.Add(PreviewNotice);content=layers;
            }
            var frame=new Border{Name="Vectorize"+key+"Frame",Child=content,ClipToBounds=true,BorderThickness=new Thickness(1)};
            if(image==Original){OriginalHeader=heading;OriginalFrame=frame;}else{ResultHeader=heading;ResultFrame=frame;}
            frame.Bind(Border.BackgroundProperty,new DynamicResourceExtension("PanelBackground"));frame.Bind(Border.BorderBrushProperty,new DynamicResourceExtension("SecondaryTextBrush"));
            column.Children.Add(frame);Grid.SetRow(frame,1);preview.Children.Add(column);Grid.SetColumn(column,index);columns.Add(column);
            _previewViews.Add((view,image));view.SizeChanged+=(_,_)=>{UpdatePreviewSizes();DetailRequested?.Invoke();};
            view.ScrollChanged+=(_,_)=>
            {
                if(syncing)return;syncing=true;
                try{foreach(var other in _previewViews)if(other.Scroll!=view)other.Scroll.Offset=view.Offset;}
                finally{syncing=false;}
            };
        }
        Comparison.SelectionChanged+=(_,_)=>
        {
            var single=Comparison.SelectedIndex>0;
            preview.ColumnDefinitions=new(single?"*":"*,*");
            for(var i=0;i<columns.Count;i++){columns[i].IsVisible=!single||Comparison.SelectedIndex==i+1;Grid.SetColumn(columns[i],single?0:i);}
            UpdatePreviewSizes();DetailRequested?.Invoke();
        };
        Zoom.SelectionChanged+=(_,_)=>{UpdatePreviewSizes();DetailRequested?.Invoke();};
        Status.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("SecondaryTextBrush"));
        var diagnostics=new StackPanel{Spacing=6};
        GenericSummary.Bind(IsVisibleProperty,GenericParameters.GetObservable(IsVisibleProperty));
        diagnostics.Children.Add(Status);
        diagnostics.Children.Add(_compactNotice);
        var details=_technicalText;details.Bind(TextBlock.TextProperty,Status.GetObservable(TextBlock.TextProperty));
        var technicalNotes=new StackPanel{Spacing=6};TechnicalDetails.Content=technicalNotes;TechnicalDetails.Classes.Add("od-panel-section");
        TechnicalDetails.Bind(Expander.HeaderProperty,new DynamicResourceExtension("Vectorize.TechnicalDetails"));
        diagnostics.Children.Add(details);
        diagnostics.Children.Add(GenericSummary);diagnostics.Children.Add(AutoSummary);
        var genericScope=Label("GenericScope");genericScope.Bind(IsVisibleProperty,GenericParameters.GetObservable(IsVisibleProperty));technicalNotes.Children.Add(genericScope);
        diagnostics.Children.Add(Dimensions);
        ComplexityText.Bind(IsVisibleProperty,ComplexityPanel.GetObservable(IsVisibleProperty));
        diagnostics.Children.Add(ComplexityText);
        Crop.Bind(Button.ContentProperty,new DynamicResourceExtension("Vectorize.CropNow"));
        CropApply.Bind(Button.ContentProperty,new DynamicResourceExtension("Vectorize.UseCrop"));
        CropCancel.Bind(Button.ContentProperty,new DynamicResourceExtension("Vectorize.CancelCrop"));
        ComplexityPanel.Children.Add(Crop);
        CropActions.Children.Add(CropApply);CropActions.Children.Add(CropCancel);
        var hint=Label("KeepOriginal");hint.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("SecondaryTextBrush"));technicalNotes.Children.Add(hint);technicalNotes.Children.Add(scope);
        diagnostics.Children.Add(ComplexityPanel);diagnostics.Children.Add(CropActions);
        diagnostics.Children.Add(TechnicalDetails);
        Diagnostics.Content=diagnostics;PanelInputLayout.SetEnabled(Diagnostics,false);Diagnostics.Classes.Add("od-panel-scroll");
        Diagnostics.VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        InitializeDetails();
        var actions=Footer;
        var actionCaption=new FuncDataTemplate<string>((value,_)=>new TextBlock{Text=value,MaxLines=1,TextTrimming=TextTrimming.CharacterEllipsis});
        Apply.ContentTemplate=Cancel.ContentTemplate=Reset.ContentTemplate=actionCaption;
        foreach(var (button,key,index) in new[]{(Reset,"Reset",1),(Cancel,"Cancel",2),(Apply,"Apply",3)})
        {
            button.Bind(Button.ContentProperty,new DynamicResourceExtension("Vectorize."+key));
            button.Bind(ToolTip.TipProperty,new DynamicResourceExtension("Vectorize."+key));
            actions.Children.Add(button);Grid.SetColumn(button,index);
        }
        State.Bind(ToolTip.TipProperty,State.GetObservable(TextBlock.TextProperty));
        // These controls remain present in every calculation state. Only their
        // text/indeterminate value changes, never visibility, rows or height.
        var stateArea=new Grid{RowDefinitions=new("Auto,4"),ColumnDefinitions=new("*,*"),ColumnSpacing=8,RowSpacing=3,VerticalAlignment=VerticalAlignment.Center};
        stateArea.Children.Add(State);stateArea.Children.Add(PreviewElapsed);Grid.SetColumn(PreviewElapsed,1);
        stateArea.Children.Add(PreviewActivity);Grid.SetRow(PreviewActivity,1);Grid.SetColumnSpan(PreviewActivity,2);
        PreviewElapsed.Bind(ToolTip.TipProperty,PreviewElapsed.GetObservable(TextBlock.TextProperty));
        actions.Children.Add(stateArea);Reset.Click+=(_,_)=>ResetOptions();
        SettingsScroll.Content=body;SettingsScroll.VerticalContentAlignment=VerticalAlignment.Top;
        SettingsScroll.TemplateApplied+=(_,e)=>
        {
            // Keep the existing theme's scrollbar gutter even while Auto hides
            // the bar. Its appearance must not rewrap/reposition parameters.
            if(e.NameScope.Find<ScrollBar>("PART_VerticalScrollBar") is{} bar&&
                bar.GetVisualParent() is Grid track&&Grid.GetColumn(bar)<track.ColumnDefinitions.Count)
                track.ColumnDefinitions[Grid.GetColumn(bar)].Bind(ColumnDefinition.MinWidthProperty,bar.GetObservable(MinWidthProperty));
        };
        SettingsScroll.VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        SettingsScroll.HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        SettingsScroll.Classes.Add("od-panel-scroll");PanelInputLayout.SetEnabled(SettingsScroll,false);
        var main=new Grid{Name="VectorizeMain",ColumnDefinitions=new("*,350"),RowDefinitions=new("*,160"),ColumnSpacing=12,RowSpacing=10};
        main.Children.Add(PreviewArea);main.Children.Add(SettingsScroll);Grid.SetColumn(SettingsScroll,1);Grid.SetRowSpan(SettingsScroll,2);
        main.Children.Add(FeedbackArea);Grid.SetRow(FeedbackArea,1);
        var layout=new Grid{RowDefinitions=new("Auto,*,Auto"),Margin=new Thickness(12),RowSpacing=12};
        layout.Children.Add(Header);layout.Children.Add(main);Grid.SetRow(main,1);
        layout.Children.Add(actions);Grid.SetRow(actions,2);Content=layout;
        SizeChanged+=(_,_)=>
        {
            var compact=Bounds.Width<620;
            var narrowHeader=Bounds.Width<900;
            var tinyHeader=Bounds.Width<400;
            // Below the native minimum the choices already name themselves;
            // retain their accessible names without three redundant label rows.
            displayLabel.IsVisible=modeLabel.IsVisible=engineLabel.IsVisible=!tinyHeader;
            Header.ColumnDefinitions=new(narrowHeader?"*,*":"1.2*,1.3*,*");
            Header.RowDefinitions=new(tinyHeader?"Auto,Auto,Auto":narrowHeader?"Auto,Auto":"Auto");
            Grid.SetColumn(engineSelector,narrowHeader?0:1);Grid.SetRow(engineSelector,narrowHeader?1:0);
            Grid.SetColumnSpan(engineSelector,tinyHeader?2:1);
            Grid.SetColumn(modeGroup,tinyHeader?0:narrowHeader?1:2);Grid.SetRow(modeGroup,tinyHeader?2:narrowHeader?1:0);
            Grid.SetColumnSpan(modeGroup,tinyHeader?2:1);Grid.SetColumnSpan(displayGroup,narrowHeader?2:1);
            main.ColumnDefinitions=new(compact?"*":"*,"+Math.Clamp(Bounds.Width*.25,300,370).ToString(CultureInfo.InvariantCulture));
            // Information height is allocated from the window, never measured
            // from diagnostics. Changing text or scrollbar cannot move a zone.
            var information=(compact?Math.Clamp(Bounds.Height*.12,48,80):Bounds.Height<400?Math.Clamp(Bounds.Height*.18,64,112):Math.Clamp(Bounds.Height*.18,112,180)).ToString(CultureInfo.InvariantCulture);
            main.RowDefinitions=new(compact?"*,*,"+information:"*,"+information);
            main.RowSpacing=compact?6:10;
            Grid.SetColumn(SettingsScroll,compact?0:1);Grid.SetRow(SettingsScroll,compact?1:0);Grid.SetRowSpan(SettingsScroll,compact?1:2);
            Grid.SetRow(FeedbackArea,compact?2:1);
            var narrow=Bounds.Width<500;
            actions.ColumnSpacing=narrow?2:8;
            actions.ColumnDefinitions=new(narrow?"*,*,*":"*,128,128,128");
            actions.RowDefinitions=new(narrow?"Auto,Auto":"Auto");
            Grid.SetColumnSpan(stateArea,narrow?3:1);
            foreach(var (button,index) in new[]{(Reset,0),(Cancel,1),(Apply,2)})
            {Grid.SetColumn(button,narrow?index:index+1);Grid.SetRow(button,narrow?1:0);}
        };
        SetEngineProfile(OpenDarkLivery.Candidate.Services.AdvancedGenericVectorization.Profile);
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel=TopLevel.GetTopLevel(this);
        if(_topLevel!=null)_topLevel.PropertyChanged+=PreviewTopLevelChanged;
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if(_topLevel!=null)_topLevel.PropertyChanged-=PreviewTopLevelChanged;
        CloseDetails();
        _topLevel=null;base.OnDetachedFromVisualTree(e);
    }
    private void PreviewTopLevelChanged(object? sender,AvaloniaPropertyChangedEventArgs e)
    {
        // Same density policy as FilePreviewControl; the display remains bounded.
        if(e.Property.Name==nameof(TopLevel.RenderScaling))DetailRequested?.Invoke();
    }
    private void UpdatePreviewSizes()
    {
        foreach(var (scroll,image) in _previewViews)
        {
            var zoom=PreviewZoom;
            scroll.HorizontalScrollBarVisibility=scroll.VerticalScrollBarVisibility=zoom>1
                ?Avalonia.Controls.Primitives.ScrollBarVisibility.Auto:Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
            image.Width=Math.Max(1,scroll.Viewport.Width>0?scroll.Viewport.Width:scroll.Bounds.Width)*zoom;
            image.Height=Math.Max(1,scroll.Viewport.Height>0?scroll.Viewport.Height:scroll.Bounds.Height)*zoom;
            if(zoom==1)scroll.Offset=default;
        }
    }
    internal void ResetOptions(){if(UsesGenericParameters)ResetGenericOptions();else SetOptions(new());}
    internal void SetOptions(VectorizationOptions defaults,bool notify=true)
    {
        _resetting=true;
        try
        {
            Mode.SelectedIndex=(int)defaults.Mode;Invert.IsChecked=defaults.Invert;
            foreach(var (key,value) in new[]{("Threshold",(double)defaults.Threshold),("Colors",defaults.Colors),("Smoothing",defaults.Smoothing),
                ("Tolerance",defaults.ToleranceMm),("Area",defaults.MinimumAreaPixels),("Denoise",defaults.DenoisePasses),("Merge",defaults.MergeAreaPixels),("Resolution",defaults.WorkPercent)})
            {Sliders[key].Value=value;Numbers[key].Text=value.ToString("0.###",Numbers[key].Culture);}
        }
        finally{_resetting=false;}
        if(notify)Changed();
    }
    internal void SetPreviewState(VectorizationPreviewState state,string title,string message)
    {
        PreviewState=state;State.Text=title;PreviewTitle.Text=title;PreviewMessage.Text=message;
        PreviewNotice.IsVisible=state is not (VectorizationPreviewState.Ready or VectorizationPreviewState.Waiting or VectorizationPreviewState.Calculating);
        PreviewActivity.IsIndeterminate=state is VectorizationPreviewState.Waiting or VectorizationPreviewState.Calculating;
        var technical=state is VectorizationPreviewState.Error or VectorizationPreviewState.ComplexityLimit;
        Status.IsVisible=!technical;_technicalText.IsVisible=technical;TechnicalDetails.IsVisible=true;
    }
    internal void SetImages(byte[]? original,byte[]? result)
    {
        if(original!=null){Original.Source=null;_original?.Dispose();_original=new Bitmap(new MemoryStream(original));Original.Source=_original;}
        Result.Source=null;_result?.Dispose();_result=result==null?null:new Bitmap(new MemoryStream(result));Result.Source=_result;
    }
    internal void ClearOriginal(){Original.Source=null;_original?.Dispose();_original=null;}
    public void Dispose(){CloseDetails();Original.Source=Result.Source=null;_original?.Dispose();_result?.Dispose();_original=_result=null;}
}
