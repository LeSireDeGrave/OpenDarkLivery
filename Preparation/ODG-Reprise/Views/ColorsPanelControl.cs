// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

public enum PaletteTarget { Fill, Stroke, Stop }
public sealed class ColorsPanelControl : UserControl, IDisposable
{
    private ShapePropertiesViewModel _properties;
    private readonly Func<IDocument> _document;
    private readonly WrapPanel _recent=new(), _documentColors=new();
    private readonly WrapPanel _personalColors = new() { Name = "PersonalPaletteSwatches" };
    private readonly ComboBox _personalPalettes = new()
    {
        Name = "PersonalPalettesSelector", HorizontalAlignment = HorizontalAlignment.Stretch,
        DisplayMemberBinding = new Binding(nameof(ColorPalette.Name))
    };
    private readonly Button _fillTarget, _strokeTarget, _stopTarget;
    private readonly Button _eyedropper, _canvasEditor;
    private readonly GradientEditorControl _gradientEditor=new();
    private string? _documentSignature, _recentSignature;
    private IDocument? _paletteDocument;
    private bool _queued, _disposed, _attached;
    private readonly TextBlock _regionTarget=new(){TextWrapping=TextWrapping.Wrap,FontWeight=FontWeight.SemiBold};
    private readonly CompactColorPickerControl _regionColor=new(){Name="RegionColorPicker"};
    private readonly StackPanel _regionEditor=new(){Spacing=5};
    private Control _fillAppearance=null!;
    private bool _regionRefreshing, _glassPainting;
    private StainedGlassFill? _glassFill;
    public event Action<VectorColor>? RegionColorChanged;
    public Func<VectorColor,bool>? PaletteColorInterceptor { get; set; }
    internal Func<ImagePixels?>? SelectedPaletteImage { get; set; }
    internal PersonalPaletteStore? PaletteStoreOverride { get; set; }
    private PersonalPaletteStore PaletteStore => PaletteStoreOverride ?? PersonalPaletteStore.ForCurrentProfile();
    public PaletteTarget Target { get; private set; }
    public event Action? TargetChanged;
    public event Action? EyedropperRequested;
    public event Action? GradientToolRequested;
    public event Action? PaletteChanged;
    public ColorsPanelControl(ShapePropertiesViewModel properties,Func<IDocument> document)
    {
        _properties=properties;_document=document;DataContext=properties;
        var content=new StackPanel { Spacing=8,Margin=new Thickness(0) };
        var status=new TextBlock { TextWrapping=TextWrapping.Wrap };status.Bind(TextBlock.TextProperty,new Binding(nameof(ShapePropertiesViewModel.SelectionStatus)));status.Bind(IsVisibleProperty,new Binding(nameof(ShapePropertiesViewModel.HasNoSelection)));content.Children.Add(status);
        var cloneNote=new TextBlock { Text="Apparence liée à la source. Rompre le lien pour la modifier ici.",TextWrapping=TextWrapping.Wrap };
        cloneNote.Bind(IsVisibleProperty,new Binding(nameof(ShapePropertiesViewModel.HasLinkedCloneSelection)));content.Children.Add(cloneNote);
        _fillAppearance=Appearance("Remplissage","fill","FillEnabled","FillColor","ShowsFill");
        var appearance=new StackPanel { Name="MainAppearance",Spacing=6 };
        Grid.SetIsSharedSizeScope(appearance,true);
        var appearanceTitle=Label("APPARENCE");appearanceTitle.Margin=new Thickness(0,8,0,0);appearance.Children.Add(appearanceTitle);
        appearance.Children.Add(Appearance("Contour","stroke","StrokeEnabled","StrokeColor","ShowsStroke"));
        var thickness=(Grid)Field("Épaisseur","CommonStrokeWidth","ShowsStroke",.1,StrokeStyle.MaxWidth,"mm");
        thickness.ColumnDefinitions=new ColumnDefinitions("Auto,24,*");
        thickness.ColumnDefinitions[0].SharedSizeGroup="AppearanceLabel";
        Grid.SetColumn(thickness.Children[1],2);
        var appearanceSwap=new Button { Name="AppearanceSwapFillAndStrokeButton",Content="↕",Width=24,Height=24,MinWidth=0,MinHeight=0,Padding=new Thickness(0),VerticalAlignment=VerticalAlignment.Center };
        appearanceSwap.Bind(ToolTip.TipProperty,new DynamicResourceExtension("Appearance.SwapFillStroke"));
        appearanceSwap.Bind(Avalonia.Automation.AutomationProperties.NameProperty,new DynamicResourceExtension("Appearance.SwapFillStroke"));
        appearanceSwap.Bind(IsEnabledProperty,new Binding(nameof(ShapePropertiesViewModel.ShowsAppearance)));
        appearanceSwap.Click+=(_,_)=>_properties.SwapFillAndStroke();
        Grid.SetColumn(appearanceSwap,1);thickness.Children.Add(appearanceSwap);
        appearance.Children.Add(thickness);
        appearance.Children.Add(_fillAppearance);
        appearance.Children.Add(Field("Opacité","StyleOpacity","ShowsAppearance",.05,1,""));
        appearance.Bind(IsVisibleProperty,new Binding(nameof(ShapePropertiesViewModel.ShowsAppearance)));
        content.Children.Add(appearance);
        content.Children.Add(_gradientEditor);
        _regionEditor.Children.Add(_regionTarget);_regionEditor.Children.Add(_regionColor);content.Children.Add(_regionEditor);_regionEditor.IsVisible=false;
        _regionColor.PropertyChanged+=(_,e)=>{if(!_regionRefreshing&&e.Property==CompactColorPickerControl.ColorHexProperty&&VectorColor.TryParse(_regionColor.ColorHex,out var color))RegionColorChanged?.Invoke(color);};
        var note=WindowUx.Label("Color.Groups"); note.FontSize=11;
        note.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("SecondaryTextBrush"));content.Children.Add(note);
        var targets=new WrapPanel { Orientation=Orientation.Horizontal };
        _fillTarget=new Button { Content="Remplissage" };_strokeTarget=new Button { Content="Contour" };
        _fillTarget.Classes.Add("od-choice");_strokeTarget.Classes.Add("od-choice");
        ToolTip.SetTip(_fillTarget,"Les palettes appliquent au remplissage");ToolTip.SetTip(_strokeTarget,"Les palettes appliquent au contour");
        _fillTarget.Click+=(_,_)=>SetTarget(PaletteTarget.Fill);_strokeTarget.Click+=(_,_)=>SetTarget(PaletteTarget.Stroke);
        var swap=new Button { Name="SwapFillAndStrokeButton",Content="↔",Padding=new Thickness(6,2),Margin=new Thickness(6,0) };
        swap.Bind(ToolTip.TipProperty,new DynamicResourceExtension("Appearance.SwapFillStroke"));
        swap.Bind(Avalonia.Automation.AutomationProperties.NameProperty,new DynamicResourceExtension("Appearance.SwapFillStroke"));
        swap.Bind(IsEnabledProperty,new Binding(nameof(ShapePropertiesViewModel.ShowsAppearance)));
        swap.Click+=(_,_)=>_properties.SwapFillAndStroke();
        targets.Children.Add(_fillTarget);targets.Children.Add(swap);targets.Children.Add(_strokeTarget);
        _stopTarget=new Button { Content="Stop actif" };_stopTarget.Classes.Add("od-choice");
        _stopTarget.Bind(IsVisibleProperty,new Binding("HasGradient"));
        ToolTip.SetTip(_stopTarget,"Les palettes modifient la couleur du stop actif, sans remplacer le dégradé");
        _stopTarget.Click+=(_,_)=>SetTarget(PaletteTarget.Stop);targets.Children.Add(_stopTarget);
        _gradientEditor.StopEditingRequested+=()=>SetTarget(PaletteTarget.Stop);
        var standardsTitle=Label("Standards");standardsTitle.Margin=new Thickness(0,6,0,0);
        content.Children.Add(standardsTitle);var standard=new WrapPanel();FillPalette(standard,CompactColorPickerControl.QuickPalette,standard:true);content.Children.Add(standard);
        content.Children.Add(Label("Récentes"));content.Children.Add(_recent);
        var managePalettes = WindowUx.Action("PersonalPalettes.Manage", "ManagePersonalPalettes");
        managePalettes.Click += async (_, _) => await ManagePersonalPalettesAsync();
        content.Children.Add(managePalettes);
        content.Children.Add(_personalPalettes);
        content.Children.Add(_personalColors);
        _personalPalettes.SelectionChanged += (_, _) => FillPalette(_personalColors,
            (_personalPalettes.SelectedItem as ColorPalette)?.Colors ?? []);
        _personalPalettes.DropDownOpened += (_, _) => ReloadPersonalPalettes();
        content.Children.Add(Label("Document"));content.Children.Add(new ScrollViewer { Content=_documentColors,MaxHeight=140,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        var error=new TextBlock { TextWrapping=TextWrapping.Wrap };error.Bind(TextBlock.TextProperty,new Binding(nameof(ShapePropertiesViewModel.ErrorMessage)));error.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("ErrorBrush"));content.Children.Add(error);
        var header=new StackPanel { Spacing=4,Margin=new Thickness(0,0,0,10) };
        header.Children.Add(WindowUx.Heading("Color.Title", "Help.Color"));
        content.Children.Insert(content.Children.IndexOf(note)+1,new TextBlock { Text="Cible des palettes",FontSize=11 });content.Children.Insert(content.Children.IndexOf(note)+2,targets);
        var tools=new StackPanel { Spacing=10,Margin=new Thickness(0,4,0,0) };
        Button Tool(string key,string title,string tooltip,Action action)
        {
            var button=new Button { HorizontalAlignment=HorizontalAlignment.Left,Content=new StackPanel { Orientation=Orientation.Horizontal,Spacing=6,
                Children={new OpenDarkIcon {Key=key,Width=18,Height=18},new TextBlock {Text=title,TextWrapping=TextWrapping.Wrap}} } };
            button.Classes.Add("od-choice");ToolTip.SetTip(button,tooltip);
            Avalonia.Automation.AutomationProperties.SetName(button,title);
            button.Click+=(_,_)=> { _properties.EndGradientInteraction();action(); };tools.Children.Add(button);return button;
        }
        _eyedropper=Tool("eyedropper","Pipette","Prélever une couleur dans le document",()=>EyedropperRequested?.Invoke());
        _canvasEditor=Tool("gradient","Éditer le dégradé","Afficher et déplacer les poignées du dégradé sur le canvas",()=>GradientToolRequested?.Invoke());
        ((StackPanel)_canvasEditor.Content!).Children.OfType<TextBlock>().Single().Bind(TextBlock.TextProperty,new DynamicResourceExtension("Colors.EditGradient"));
        _canvasEditor.Bind(Avalonia.Automation.AutomationProperties.NameProperty,new DynamicResourceExtension("Colors.EditGradient"));
        content.Children.Insert(content.Children.IndexOf(targets)+1,tools);
        var scroll=new ScrollViewer { Classes={"od-panel-scroll"},Content=content,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var root=new Grid { Margin=new Thickness(10),RowDefinitions=new RowDefinitions("Auto,*") };root.Children.Add(header);Grid.SetRow(scroll,1);root.Children.Add(scroll);Content=root;
        WindowUx.Localize(this);
        _properties.PropertyChanged+=OnPropertiesChanged;CompactColorPickerControl.RecentColors.Changed+=RefreshDocumentColors;
        AttachedToVisualTree+=(_,_)=> { _attached=true;RefreshDocumentColors();ReloadPersonalPalettes(); };
        DetachedFromVisualTree+=(_,_)=>_attached=false;
        SetTarget(PaletteTarget.Fill);RefreshDocumentColors();
    }
    private static TextBlock Label(string text)=>new() { Text=text,TextWrapping=TextWrapping.Wrap,FontWeight=FontWeight.SemiBold };
    private static Control Field(string title,string property,string enabled,double step,double maximum,string unit)
    {
        var stack=new Grid { ColumnDefinitions=new ColumnDefinitions("Auto,*"),ColumnSpacing=6 };stack.Children.Add(new TextBlock { Text=title,TextWrapping=TextWrapping.Wrap,MaxWidth=120,VerticalAlignment=VerticalAlignment.Center });
        var input=new NumericStepperControl { Name=property+"Stepper",Step=step,Minimum=unit=="mm"?StrokeStyle.MinWidth:0,Maximum=maximum,Unit=unit,ShiftMultiplier=unit=="mm"?10:1 };
        input.Bind(NumericStepperControl.TextProperty,new Binding(property){Mode=BindingMode.TwoWay});input.Bind(IsEnabledProperty,new Binding(enabled));ToolTip.SetTip(input,title+(unit=="mm"?" · Pas 0,1 mm ; Maj : 1 mm":" · Pas 0,05"));Grid.SetColumn(input,1);stack.Children.Add(input);stack.Bind(IsVisibleProperty,new Binding(enabled));return stack;
    }
    private static Control Appearance(string title,string icon,string enabled,string color,string available)
    {
        var stack=new Grid { Name=title=="Contour"?"StrokeAppearance":"FillAppearance",ColumnDefinitions=new ColumnDefinitions("Auto,24,*"),ColumnSpacing=6 };
        stack.ColumnDefinitions[0].SharedSizeGroup="AppearanceLabel";
        var check=new CheckBox { Content=title,IsThreeState=true };check.Bind(Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty,new Binding(enabled){Mode=BindingMode.TwoWay});stack.Children.Add(check);
        var picker=new CompactColorPickerControl();picker.Bind(CompactColorPickerControl.ColorHexProperty,new Binding(color){Mode=BindingMode.TwoWay});ToolTip.SetTip(picker,title+" : HEX, RGB, HSV et alpha");Grid.SetColumn(picker,1);stack.Children.Add(picker);
        var hex=new TextBox { PlaceholderText="#RRGGBB",HorizontalContentAlignment=HorizontalAlignment.Center };hex.Bind(TextBox.TextProperty,new Binding(color){Mode=BindingMode.TwoWay});ToolTip.SetTip(hex,title+" : #RRGGBB ou #AARRGGBB");Grid.SetColumn(hex,2);stack.Children.Add(hex);
        if(color=="FillColor")
        {
            picker.Bind(IsVisibleProperty,new Binding("ShowsBaseFillColor"));
            hex.Bind(IsVisibleProperty,new Binding("ShowsBaseFillColor"));
        }
        stack.Bind(IsEnabledProperty,new Binding(available));return stack;
    }
    public void SetProperties(ShapePropertiesViewModel properties)
    {
        if(ReferenceEquals(_properties,properties))return;
        _properties.PropertyChanged-=OnPropertiesChanged;_properties=properties;DataContext=properties;
        _properties.PropertyChanged+=OnPropertiesChanged;RefreshDocumentColors();
    }
    public void SetTarget(PaletteTarget target)
    {
        if(target==PaletteTarget.Stop && !_properties.HasGradient)return;
        Target=target;_fillTarget.Classes.Set("selected",target==PaletteTarget.Fill);_strokeTarget.Classes.Set("selected",target==PaletteTarget.Stroke);
        _stopTarget.Classes.Set("selected",target==PaletteTarget.Stop);RefreshRegionTarget();TargetChanged?.Invoke();
    }
    public void SetStainedGlassContext(StainedGlassFill? fill,bool painting,VectorColor brush)
    {
        _glassFill=fill;_glassPainting=painting;
        _regionRefreshing=true;
        try{_regionColor.ColorHex=brush.ToHex();}
        finally{_regionRefreshing=false;}
        RefreshRegionTarget();
    }
    private void RefreshRegionTarget()
    {
        var regionTarget=_glassFill!=null&&_glassPainting&&Target==PaletteTarget.Fill;
        _regionEditor.IsVisible=regionTarget;
        _fillAppearance.IsVisible=!regionTarget;_gradientEditor.IsVisible=!regionTarget;
        _canvasEditor.IsVisible=!regionTarget;
        _regionTarget.Text=_glassFill?.Regions.Any(r=>r.Id==_glassFill.ActiveRegionId)==true?"Cible : Région Vitrail":"Couleur à appliquer — cliquer une région";
    }
    public void SetActiveTools(bool eyedropper,bool gradient)
    {
        _eyedropper.Classes.Set("selected",eyedropper);
        _canvasEditor.Classes.Set("selected",gradient && !eyedropper);
    }
    public void ApplyPaletteColor(string color)
    {
        if(VectorColor.TryParse(color,out var vector) && PaletteColorInterceptor?.Invoke(vector)==true) { CompactColorPickerControl.RecentColors.Add(color);return; }
        if(Target==PaletteTarget.Stop) { if(!_properties.HasGradient)return;_properties.StopColor=color; }
        else if(Target==PaletteTarget.Fill) { if(!_properties.ShowsFill)return;_properties.FillColor=color; }
        else { if(!_properties.ShowsStroke)return;_properties.StrokeColor=color; }
        CompactColorPickerControl.RecentColors.Add(color);
    }

    private async System.Threading.Tasks.Task ManagePersonalPalettesAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var seed = Target switch
        {
            PaletteTarget.Stop => _properties.StopColor,
            PaletteTarget.Stroke => _properties.StrokeColor,
            _ => _properties.FillColor
        };
        var dialog = new PersonalPaletteDialog(PaletteStore,
            (_personalPalettes.SelectedItem as ColorPalette)?.Id, seed, SelectedPaletteImage);
        await dialog.ShowDialog(owner);
        ReloadPersonalPalettes(dialog.SelectedId);
    }

    private void ReloadPersonalPalettes(string? selectedId = null)
    {
        try
        {
            var palettes = PaletteStore.List();
            selectedId ??= (_personalPalettes.SelectedItem as ColorPalette)?.Id;
            _personalPalettes.ItemsSource = palettes;
            _personalPalettes.SelectedItem = palettes.FirstOrDefault(palette => palette.Id == selectedId) ?? palettes.FirstOrDefault();
            _personalPalettes.IsVisible = palettes.Length > 0;
        }
        catch (Exception error) when (PersonalPaletteStore.IsFileError(error))
        {
            // Opening the manager reports the read error without replacing the stored collection.
            _personalPalettes.ItemsSource = null;
            _personalPalettes.IsVisible = false;
        }
    }
    public static IReadOnlyList<string> DocumentColors(IDocument document)=>document.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves)
        .SelectMany(shape=>new[]{shape.VisualStyle.FillEnabled && shape.VisualStyle.FillGradient==null && ShapePropertiesViewModel.CanFill(shape)?shape.VisualStyle.FillColor.ToHex():null,shape.VisualStyle.Stroke.IsEnabled?shape.VisualStyle.Stroke.Color.ToHex():null,shape is ITextShape { IsHighlightEnabled: true } text?text.HighlightColor.ToHex():null})
        .OfType<string>().Concat(document.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).Where(s=>s.VisualStyle.FillEnabled && s.VisualStyle.FillGradient!=null).SelectMany(s=>s.VisualStyle.FillGradient!.Stops.Select(stop=>stop.Color.ToHex()))).Concat(document.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).Where(s=>s.VisualStyle.StainedGlass!=null).SelectMany(s=>s.VisualStyle.StainedGlass!.Regions.Select(r=>r.Color.ToHex()))).Distinct().OrderBy(c=>c,StringComparer.Ordinal).ToArray();
    private void FillPalette(Panel panel,IEnumerable<string> colors,bool standard=false)
    {
        panel.Children.Clear();foreach(var color in colors)
        {
            var button=new Button { Width=24,Height=24,MinWidth=0,MinHeight=0,Padding=new Thickness(0),Margin=new Thickness(2),Background=Brush.Parse(color) };
            var identity=standard || ReferenceEquals(panel,_personalColors)?null:ReferenceEquals(panel,_recent)?PaletteSectionLabels.Recent(CompactColorPickerControl.RecentColors).ForColor(color):PaletteSectionLabels.Document(_document()).ForColor(color);
            StandardPaletteChip.Label(button,color,identity);
            button.Bind(BorderBrushProperty,new DynamicResourceExtension("BorderBrush"));ToolTip.SetTip(button,CompactColorPickerControl.ColorTooltip(color,identity)+" → cible choisie ci-dessus");button.Click+=(_,_)=>ApplyPaletteColor(color);panel.Children.Add(button);
        }
    }
    private void OnPropertiesChanged(object? sender,PropertyChangedEventArgs args)
    {
        if(Target==PaletteTarget.Stop && !_properties.HasGradient)SetTarget(PaletteTarget.Fill);
        RefreshDocumentColors();
    }
    public void RefreshDocumentColors()
    {
        if(_queued || _disposed || !_attached)return;_queued=true;
        Dispatcher.UIThread.Post(()=>
        {
            _queued=false;if(_disposed || !_attached)return;
            var recent=CompactColorPickerControl.RecentColors.Colors.ToArray();var recentKey=string.Join(";",recent);
            if(recentKey!=_recentSignature){_recentSignature=recentKey;FillPalette(_recent,recent);}
            var document=_document();
            if(!ReferenceEquals(document,_paletteDocument)){_paletteDocument=document;_documentSignature=null;}
            var colors=DocumentColors(document);var key=string.Join(";",colors);
            if(key!=_documentSignature){_documentSignature=key;FillPalette(_documentColors,colors);}
            PaletteChanged?.Invoke();
        },DispatcherPriority.Background);
    }
    public void Dispose()
    { _disposed=true;_gradientEditor.Dispose();_properties.PropertyChanged-=OnPropertiesChanged;CompactColorPickerControl.RecentColors.Changed-=RefreshDocumentColors; }
}
