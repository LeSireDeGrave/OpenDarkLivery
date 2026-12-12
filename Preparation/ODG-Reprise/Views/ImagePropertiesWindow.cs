// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class ImagePropertiesWindow : Window
{
    internal ImagePropertiesDraft Draft { get; }
    private bool _refreshing,_busy,_closed;
    internal ImageImportPreview Preview { get; }
    private readonly TextBlock _placement=new(){Name="ImagePlacement",TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock _advice=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock _details=new(){TextWrapping=TextWrapping.Wrap};
    private readonly ComboBox _sizeMode=new(){Name="ImageSizeMode",ItemsSource=new[]{"Ajuster à la page et centrer","Conserver la taille d'origine","Personnaliser"},HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly TextBlock _source=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock _dpiY=new(){TextWrapping=TextWrapping.Wrap};
    private readonly ComboBox _mode=new(){Name="ImageSourceMode",ItemsSource=new[]{"Incorporer au document","Lier au fichier externe"},HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly ComboBox _sampling=new(){Name="ImageSampling",ItemsSource=new[]{"Aucun filtrage","Lisse","Bloc / pixels nets"},HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly CheckBox _aspect=new(){Name="ImageKeepAspect",Content="Conserver les proportions"};
    private readonly CheckBox _never=new(){Name="ImageNeverAsk",Content="Ne plus demander à l'importation"};
    private readonly Button _apply=new(){Name="ImagePropertiesApply",Content="Valider",IsDefault=true};
    private readonly Button _find=new(){Name="ImageFindSource",Content="Retrouver le fichier…"};
    private readonly NumericStepperControl[] _numbers=new NumericStepperControl[3];
    private readonly Slider[] _sliders=new Slider[3];
    private readonly HashSet<int> _invalidInputs=new();
    private bool _invalidInput=>_invalidInputs.Count>0;

    internal ImagePropertiesWindow(ImagePropertiesDraft draft,bool importing,Action<ImagePropertiesDraft> apply,Func<Task<string?>> choose)
    {
        Draft=draft;Name="ImagePropertiesWindow";Title=importing?"Importer une image":"Propriétés de l'image";
        if (importing) _apply.Content = "Importer";
        var sizes = new List<string>
        {
            draft.DropCenter is null ? "Ajuster à la page et centrer" : "Ajuster la taille à la page",
            "Conserver la taille d'origine", "Personnaliser"
        };
        if (draft.Atlas != null) sizes.Add("Adapter la taille au cadre de l’atlas UV");
        _sizeMode.ItemsSource = sizes;
        var body=new StackPanel{Spacing=10};
        void Section(string title,Control content,bool expanded=true)
        {
            var section=new Expander{Header=title,Content=content,IsExpanded=expanded,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            section.Classes.Add("od-panel-section");body.Children.Add(section);
        }
        var source=new StackPanel{Spacing=6};source.Children.Add(_source);source.Children.Add(_find);Section("Source",source);
        source.Children.Add(_mode);source.Children.Add(Label("Incorporer garde le document autonome. Lier dépend du fichier local."));
        var placement=new StackPanel{Spacing=6};placement.Children.Add(_sizeMode);placement.Children.Add(_placement);
        placement.Children.Add(_advice);
        Section("Placement et taille proposée",placement);
        var dimensions=new StackPanel{Spacing=6};
        for(int i=0;i<3;i++)
        {
            var index=i;dimensions.Children.Add(Label(i==0?"Largeur (mm)":i==1?"Hauteur (mm)":"Résolution effective horizontale (PPP)"));
            var row=new Grid{ColumnDefinitions=new("*,150"),ColumnSpacing=6};
            var slider=_sliders[i]=new Slider{Name="ImageDimensionSlider"+i,Minimum=.01,Maximum=i==2?2400:1000,Height=32,SmallChange=i==2?1:.1};
            slider.Classes.Add("od-panel-slider");
            var number=_numbers[i]=new NumericStepperControl{Name="ImageDimension"+i,Minimum=.000001,Maximum=GeometryConstants.MaxCoordinate,Step=i==2?1:.1,Width=150,FormatString="0.##########"};
            row.Children.Add(slider);Grid.SetColumn(number,1);row.Children.Add(number);dimensions.Children.Add(row);
            void Change(double value)
            {if(index==0)Draft.SetWidth(value);else if(index==1)Draft.SetHeight(value);else Draft.SetDpi(value);}
            slider.PropertyChanged+=(_,e)=>{if(e.Property==Slider.ValueProperty&&!_refreshing){Change(slider.Value);_invalidInputs.Remove(index);Refresh();}};
            number.PropertyChanged+=(_,e)=>
            {
                if(e.Property!=NumericStepperControl.TextProperty||_refreshing)return;
                var invalid=!double.TryParse(number.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out var v)||!double.IsFinite(v)||v<=0;
                if(invalid)_invalidInputs.Add(index);else {_invalidInputs.Remove(index);Change(v);}
                Refresh(editingIndex:index);
            };
            number.LostFocus+=(_,_)=>{if(!_invalidInput)Refresh();};
        }
        dimensions.Children.Add(_aspect);dimensions.Children.Add(_dpiY);
        dimensions.Children.Add(Label("Les PPP changent la taille sur la page, sans rééchantillonner les pixels ni modifier le fichier source."));
        Section("Dimensions",dimensions);
        var display=new StackPanel{Spacing=6};display.Children.Add(_sampling);
        display.Children.Add(Label("Aucun filtrage : pixels sans interpolation, bord lissé. Lisse : interpolation cubique. Bloc : pixels et bords sans lissage. Ces choix changent le rendu, pas la résolution de l'image."));
        display.Children.Add(_details);Section("Affichage avancé",display,false);
        _never.IsVisible=importing;body.Children.Add(_never);
        var cancel=new Button{Name="ImagePropertiesCancel",Content="Annuler",IsCancel=true};
        var reset=new Button{Name="ImagePropertiesReset",Content="Réinitialiser"};
        ToolTip.SetTip(reset,importing?"Restaure les valeurs initiales de l'importation.":"Restaure les valeurs présentes à l'ouverture de cette fenêtre.");
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};actions.Children.Add(reset);actions.Children.Add(cancel);actions.Children.Add(_apply);
        var root=new Grid{RowDefinitions=new("*,Auto"),RowSpacing=10,Margin=new Thickness(12)};
        var settings=new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Visible};
        settings.Classes.Add("od-panel-scroll");PanelInputLayout.SetEnabled(settings,false);
        Preview=new ImageImportPreview(draft);
        var zoom=new ComboBox{Name="ImagePreviewZoom",ItemsSource=new[]{"Ajuster","×2","×4","×8"},SelectedIndex=0,MinWidth=90};
        var previewLabel=Label("Aperçu du placement — molette : zoom ; glisser : déplacer la vue");
        previewLabel.MaxLines=1;previewLabel.TextTrimming=TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(Preview,previewLabel.Text);
        var focus=new Button{Name="ImagePreviewFocus",Content="Voir l’image"};focus.Click+=(_,_)=>Preview.FocusImage();
        var toolbar=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=6};toolbar.Children.Add(previewLabel);toolbar.Children.Add(focus);Grid.SetColumn(focus,1);toolbar.Children.Add(zoom);Grid.SetColumn(zoom,2);
        var left=new Grid{RowDefinitions=new("Auto,*"),RowSpacing=6};left.Children.Add(toolbar);left.Children.Add(Preview);Grid.SetRow(Preview,1);
        var main=new Grid{ColumnDefinitions=new("*,350"),ColumnSpacing=12,RowSpacing=8};main.Children.Add(left);main.Children.Add(settings);Grid.SetColumn(settings,1);
        var footer=new StackPanel{Spacing=4};footer.Children.Add(_status);footer.Children.Add(actions);
        root.Children.Add(main);Grid.SetRow(footer,1);root.Children.Add(footer);Content=root;
        WindowUx.Prepare(this);SizeToContent=SizeToContent.Manual;Width=1060;Height=720;CanResize=true;
        zoom.SelectionChanged+=(_,_)=>{if(zoom.SelectedIndex==0)Preview.Fit();else Preview.SetZoom(Math.Pow(2,zoom.SelectedIndex));};
        SizeChanged+=(_,_)=>
        {
            var compact=ClientSize.Width<680;
            main.ColumnDefinitions=new(compact?"*":"*,"+Math.Clamp(ClientSize.Width*.36,300,380).ToString(CultureInfo.InvariantCulture));
            main.RowDefinitions=new(compact?"3*,2*":"*");Grid.SetColumn(settings,compact?0:1);Grid.SetRow(settings,compact?1:0);
            previewLabel.IsVisible=ClientSize.Width>=1000;
        };
        _sizeMode.SelectionChanged+=(_,_)=>{if(!_refreshing&&_sizeMode.SelectedIndex>=0){Draft.ChooseSize((ImageSizeMode)_sizeMode.SelectedIndex);_invalidInputs.Clear();Refresh();}};
        _mode.SelectionChanged+=(_,_)=>{if(!_refreshing){Draft.Linked=_mode.SelectedIndex==1;Refresh();}};
        _sampling.SelectionChanged+=(_,_)=>{if(!_refreshing){Draft.Sampling=(ImageSampling)_sampling.SelectedIndex;Refresh();}};
        _aspect.IsCheckedChanged+=(_,_)=>{if(!_refreshing)Draft.LockAspect=_aspect.IsChecked==true;};
        _never.IsCheckedChanged+=(_,_)=>Draft.NeverAsk=_never.IsChecked==true;
        cancel.Click+=(_,_)=>Close(false);
        reset.Click+=(_,_)=>{Draft.Reset();_invalidInputs.Clear();Refresh();};
        _apply.Click+=(_,_)=>
        {
            if(!_apply.IsEnabled)return;
            try {apply(Draft);Close(true);}
            catch(Exception e){_status.Text=e.Message+" Corrigez les réglages ou retrouvez la source, puis réessayez.";}
        };
        _find.Click+=async(_,_)=>
        {
            _busy=true;Refresh();
            try
            {
                var path=await choose();if(path is null)return;
                var pixels=await Task.Run(()=>ImageLinkResolver.Decode(path));
                if(!_closed){Draft.Associate(path,pixels);Refresh();}
            }
            catch(Exception e){if(!_closed)_status.Text=e.Message+" Choisissez un fichier local PNG, JPEG ou WebP compatible.";}
            finally{_busy=false;if(!_closed){_find.IsEnabled=true;_apply.IsEnabled=!_invalidInput&&Draft.Error is null;}}
        };
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape){Close(false);e.Handled=true;}};
        Closed+=(_,_)=>{_closed=true;Preview.Dispose();};
        Refresh();
    }
    private static TextBlock Label(string text)=>new(){Text=text,TextWrapping=TextWrapping.Wrap};
    internal void Fit(Window owner,Services.OperationPalettePlacement? saved)
    {
        var screen=owner.Screens.ScreenFromWindow(owner);var scale=screen?.Scaling??1;
        var maxW=Math.Max(180,(screen?.WorkingArea.Width/scale??1600)-32);
        var maxH=Math.Max(160,(screen?.WorkingArea.Height/scale??1000)-64);
        MinWidth=Math.Min(360,maxW);MinHeight=Math.Min(240,maxH);MaxWidth=maxW;MaxHeight=maxH;
        Width=Math.Clamp(saved?.Width??1060,MinWidth,maxW);Height=Math.Clamp(saved?.Height??720,MinHeight,maxH);
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
    }
    private void Refresh(bool updateInputs=true,int editingIndex=-1)
    {
        _refreshing=true;
        try
        {
            _source.Text=string.Join("\n",Draft.SourceDescription.Split('\n')[..2]);_details.Text=Draft.SourceDescription;
            _advice.Text = Draft.FitsUvAtlas && Draft.Atlas is { } atlas
                ? $"Atlas {atlas.Width} × {atlas.Height} px. L’image garde son orientation après décodage et s’aligne sur le coin supérieur gauche. " +
                  (Draft.AtlasAspectMismatch ? "Proportions différentes : une partie de l’atlas restera découverte. " : string.Empty) +
                  "Comparez les îlots de l’image au filaire du véhicule dans l’atelier UV."
                : Draft.DropCenter is null ? "L’ajustement à la page garde 5 % de marge par côté et n’agrandit pas les petites images."
                : "Le centre de l’image reste au point de dépôt.";
            _sizeMode.SelectedIndex=(int)Draft.SizeMode;_sizeMode.IsEnabled=Draft.Page!=null;
            _placement.Text=Draft.Error is null?Draft.PlacementDescription:"";Preview.Update();_mode.SelectedIndex=Draft.Linked?1:0;_sampling.SelectedIndex=(int)Draft.Sampling;
            _mode.IsEnabled = _aspect.IsEnabled = !Draft.FitsUvAtlas;
            _aspect.IsChecked=Draft.LockAspect;_never.IsChecked=Draft.NeverAsk;
            if(updateInputs)
            {
                var values=new[]{Draft.Width,Draft.Height,Draft.DpiX};
                for(var i=0;i<3;i++){if(i!=editingIndex&&!_invalidInputs.Contains(i))_numbers[i].Text=values[i].ToString("0.##########",CultureInfo.CurrentCulture);_sliders[i].Value=values[i];_numbers[i].IsEnabled=_sliders[i].IsEnabled=!Draft.FitsUvAtlas;}
            }
            _dpiY.Text=$"PPP effectifs verticaux : {Draft.DpiY:0.##}";
            _apply.IsEnabled=!_busy&&!_invalidInput&&Draft.Error is null;_find.IsEnabled=!_busy;
            _status.Text=_busy?"Lecture de la source…":_invalidInput?"Saisissez une valeur positive valide.":Draft.Error??(Draft.Image.AvailablePixels is null?
                Draft.Image.LinkDiagnostic??"Image liée indisponible. Retrouvez le fichier pour afficher ses pixels.":
                Preview.Diagnostic??$"{Draft.PixelWidth} × {Draft.PixelHeight} px · {Draft.Width:0.##} × {Draft.Height:0.##} mm — pixels conservés.");
        }
        finally{_refreshing=false;}
    }
}
