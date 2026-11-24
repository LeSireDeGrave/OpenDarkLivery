// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

public sealed class StainedGlassPanelControl : UserControl
{
    private readonly StackPanel _tools=Section(), _construction=Section(), _editing=Section(), _state=Section();
    private readonly WrapPanel _painting=new();
    private readonly TextBlock _status=Text(), _counts=Text(), _region=Text(), _identity=Text(), _topology=Text();
    private readonly NumericStepperControl _expected=new(){Minimum=1,Maximum=10000,Step=1,Text="5",Unit="",ShiftMultiplier=1,Width=140};
    private readonly Button _activate=new(){Content="Activer le Mode Vitrail"}, _repair=new(){Content="Analyser / Réparer"}, _convert=new(){Content="Convertir en chemin"};
    private readonly Button _separate=new(){Content="Séparer"}, _paint=new(){Content="Colorier"};
    private readonly Button _finalize=new(){Name="FinalizeStainedGlass",Content="Finaliser le Vitrail"}, _edit=new(){Name="EditStainedGlass",Content="Modifier le Vitrail"};
    private readonly TextBlock _sessionSummary=Text();
    private readonly Button _finish=new(), _delete=new(), _deleteNode=new();
    private readonly WrapPanel _kinds=new();
    private readonly Grid _layout=new();
    private readonly Border _suggestionsBorder=new(){BorderThickness=new Thickness(0,1,0,0)};
    private readonly TextBlock _suggestionsTitle=Text("Suggestions pour cette forme");
    private readonly Expander _suggestions=new(){IsExpanded=true,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Top};
    private readonly Grid _main=new();
    private readonly StackPanel _summary=Section();
    private readonly ContextHelpButton _contextHelp=new(){Name="StainedGlassHelp",HelpKey="Help.Vitrail",HorizontalAlignment=HorizontalAlignment.Right,IsVisible=false};
    private readonly Grid _actionBody=new(){MinHeight=116};
    private bool _refreshing, _enabled;
    public StainedGlassSuggestionsViewModel Suggestions { get; }=new();
    public bool IsWideLayout { get; private set; }
    public bool SuggestionsExpanded { get=>_suggestions.IsExpanded;set=>_suggestions.IsExpanded=value; }
    public event Action? FinalizeRequested,EditRequested;
    public event Action? ActivateRequested,DeactivateRequested,RepairRequested,ConvertRequested,FinishRequested,DeleteRequested,DeleteNodeRequested,ColorsRequested;
    public event Action<bool>? ModeRequested,SuggestionsExpandedChanged;
    public event Action<string>? BoundaryKindRequested;
    public event Action<int>? ExpectedChanged;
    private static TextBlock Text(string text="")=>new(){Text=text,TextWrapping=TextWrapping.Wrap};
    private static StackPanel Section(){var panel=new StackPanel();panel.Bind(StackPanel.SpacingProperty,new DynamicResourceExtension("OdSectionGap"));return panel;}
    private static void Decorate(Button button,string icon,string tip)
    {
        button.Classes.Add("od-vitrail-action");
        button.Bind(MinHeightProperty,new DynamicResourceExtension("OdButtonNormal"));
        button.Bind(MarginProperty,new DynamicResourceExtension("OdSpacing"));
        button.ContentTemplate=new FuncDataTemplate<string>((label,_)=>
        {
            var row=new StackPanel{Orientation=Orientation.Horizontal};
            row.Bind(StackPanel.SpacingProperty,new DynamicResourceExtension("OdRelatedGap"));
            row.Children.Add(new OpenDarkIcon{Key=icon,Width=16,Height=16});row.Children.Add(Text(label));return row;
        });
        ToolTip.SetTip(button,tip);
    }
    public StainedGlassPanelControl()
    {
        Focusable=true;_editing.Name="BoundaryEditing";
        var header=Text("VITRAIL");header.FontWeight=FontWeight.Bold;_summary.Children.Add(new Grid { ColumnDefinitions=new ColumnDefinitions("*,Auto"), Children={header} });
        Grid.SetColumn(_contextHelp,1);((Grid)_summary.Children[^1]).Children.Add(_contextHelp);
        var identity=new WrapPanel{Children={_identity,_topology}};_topology.Bind(MarginProperty,new DynamicResourceExtension("OdSpacing"));
        _identity.FontWeight=FontWeight.SemiBold;_summary.Children.Add(identity);
        _activate.Click+=(_,_)=>{if(_enabled)DeactivateRequested?.Invoke();else ActivateRequested?.Invoke();};
        ToolTip.SetTip(_activate,"Désactiver masque le remplissage et conserve les séparations et les couleurs pour la réactivation.");
        _activate.Content=new TextBlock{Text="Activer le Mode Vitrail",TextWrapping=TextWrapping.Wrap};
        _summary.Children.Add(_activate);
        _summary.Children.Add(_sessionSummary);_summary.Children.Add(_finalize);_summary.Children.Add(_edit);
        _finalize.Click+=(_,_)=>FinalizeRequested?.Invoke();_edit.Click+=(_,_)=>EditRequested?.Invoke();
        _separate.Classes.Add("od-choice");_paint.Classes.Add("od-choice");
        Decorate(_separate,"stained-glass","Séparer — construire et modifier les frontières");Decorate(_paint,"fill","Colorier — choisir une région sur le dessin");
        _separate.Click+=(_,_)=>ModeRequested?.Invoke(false);_paint.Click+=(_,_)=>ModeRequested?.Invoke(true);
        _tools.Children.Add(Text("TRAVAIL"));_tools.Children.Add(new WrapPanel{Children={_separate,_paint}});
        foreach(var kind in new[]{"Droite","Polyligne","Bézier"})
        {var b=new Button{Content=kind};b.Classes.Add("od-choice");Decorate(b,kind=="Droite"?"line":kind=="Polyligne"?"polyline":"path",kind+" — créer une séparation"+(kind=="Bézier"?" courbe":""));b.Click+=(_,_)=>BoundaryKindRequested?.Invoke(kind);_kinds.Children.Add(b);}
        _construction.Children.Add(_kinds);_actionBody.Children.Add(_construction);_tools.Children.Add(_actionBody);
        void ActionButton(Button b,string title,Action action){b.Content=Text(title);b.Click+=(_,_)=>action();_editing.Children.Add(b);}
        ActionButton(_finish,"Terminer la séparation",()=>FinishRequested?.Invoke());
        ActionButton(_delete,"Supprimer séparation",()=>DeleteRequested?.Invoke());
        ActionButton(_deleteNode,"Supprimer nœud",()=>DeleteNodeRequested?.Invoke());
        foreach(var b in new[]{_delete,_deleteNode}){b.Classes.Add("od-vitrail-delete");ToolTip.SetTip(b,"Supprimer l’élément sélectionné");}
        _construction.Children.Add(_editing);
        _painting.Children.Add(_region);
        _region.MaxWidth=200;_region.Bind(MarginProperty,new DynamicResourceExtension("OdSpacing"));
        var colors=new Button{Content="Couleurs"};Decorate(colors,"palette","Ouvrir Couleurs — couleur active, palettes et Pipette");
        var pipette=new Button{Content="Pipette"};Decorate(pipette,"eyedropper","Accéder à la Pipette dans le panneau Couleurs");
        colors.Click+=(_,_)=>ColorsRequested?.Invoke();pipette.Click+=(_,_)=>ColorsRequested?.Invoke();
        _painting.Children.Add(new WrapPanel{Children={colors,pipette}});_actionBody.Children.Add(_painting);_main.Children.Add(_summary);_main.Children.Add(_tools);
        _state.Children.Add(Text("ZONES"));
        _state.Children.Add(new WrapPanel{Children={new TextBlock{Text="Prévues",VerticalAlignment=VerticalAlignment.Center},_expected}});
        _state.Children.Add(_counts);
        _summary.Children.Add(_status);_summary.Children.Add(_repair);_summary.Children.Add(_convert);
        _suggestions.Header=_suggestionsTitle;_suggestions.Classes.Add("od-suggestions");
        _suggestions.Content=Text(Suggestions.EmptyMessage);_suggestionsBorder.Child=_suggestions;
        _suggestionsBorder.Bind(Border.BorderBrushProperty,new DynamicResourceExtension("BorderBrush"));
        _suggestionsBorder.Bind(Border.PaddingProperty,new DynamicResourceExtension("OdPanelPadding"));
        _suggestions.PropertyChanged+=(_,e)=>{if(e.Property==Expander.IsExpandedProperty)SuggestionsExpandedChanged?.Invoke(_suggestions.IsExpanded);};
        _layout.Children.Add(_main);_layout.Children.Add(_state);_layout.Children.Add(_suggestionsBorder);
        _layout.Bind(MarginProperty,new DynamicResourceExtension("OdPanelPadding"));
        Content=new ScrollViewer{Classes={"od-panel-scroll"},Content=_layout,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        SizeChanged+=(_,_)=>Reflow(Bounds.Width);
        _repair.Click+=(_,_)=>RepairRequested?.Invoke();_convert.Click+=(_,_)=>ConvertRequested?.Invoke();
        _expected.PropertyChanged+=(_,e)=>{if(!_refreshing && e.Property==NumericStepperControl.TextProperty && int.TryParse(_expected.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out var n)&&n>=1&&n<=10000)ExpectedChanged?.Invoke(n);};
        SetEditingContext(false,false,false);Reflow(0);RefreshSelection(null,false);
    }
    private void Reflow(double width)
    {
        var wide=width>=880;
        if(_layout.RowDefinitions.Count>0&&wide==IsWideLayout)return;
        IsWideLayout=wide;
        _actionBody.MinHeight=IsWideLayout?48:116;
        _tools.Bind(StackPanel.SpacingProperty,new DynamicResourceExtension(IsWideLayout?"OdRelatedGap":"OdSectionGap"));
        _main.ColumnDefinitions=new ColumnDefinitions(IsWideLayout?"150,*":"*");
        _main.RowDefinitions=new RowDefinitions(IsWideLayout?"Auto":"Auto,Auto");
        Grid.SetColumn(_tools,IsWideLayout?1:0);Grid.SetRow(_tools,IsWideLayout?0:1);
        _tools.Bind(MarginProperty,new DynamicResourceExtension("OdSpacing"));
        _layout.ColumnDefinitions=new ColumnDefinitions(IsWideLayout?"3*,240,1.3*":"*");
        _layout.RowDefinitions=new RowDefinitions(IsWideLayout?"Auto":"Auto,Auto,Auto");
        Grid.SetColumn(_main,0);Grid.SetRow(_main,0);
        Grid.SetColumn(_state,IsWideLayout?1:0);Grid.SetRow(_state,IsWideLayout?0:1);
        Grid.SetColumn(_suggestionsBorder,IsWideLayout?2:0);Grid.SetRow(_suggestionsBorder,IsWideLayout?0:2);
        _state.Bind(MarginProperty,new DynamicResourceExtension("OdPanelPadding"));
        _suggestionsBorder.BorderThickness=IsWideLayout?new Thickness(1,0,0,0):new Thickness(0,1,0,0);
    }
    public void RefreshSelection(IShape? shape,bool painting,string? diagnostic=null,bool canEdit=true,string kind="Droite",bool editing=true)
    {
        Suggestions.Refresh(shape);_suggestionsTitle.Text=Suggestions.Title;_identity.Text=shape?.Name??"";_identity.IsVisible=shape!=null;
        var closed=shape!=null&&shape is not IGroupShape and not ITextShape&&StainedGlassEditing.CanActivate(shape);
        _contextHelp.IsVisible=shape!=null;
        Refresh(shape?.VisualStyle.StainedGlass,painting,diagnostic,shape is ITextShape,shape?.VisualStyle.FillEnabled==true,kind);
        if(!editing){_separate.Classes.Remove("selected");_paint.Classes.Remove("selected");foreach(var button in _kinds.Children.OfType<Button>())button.Classes.Remove("selected");}
        _activate.IsVisible=closed&&canEdit;_activate.IsEnabled=closed&&canEdit;
        _tools.IsVisible&=closed&&canEdit&&editing;_state.IsVisible=_enabled&&closed&&canEdit;_expected.IsEnabled=editing;
        _finalize.IsVisible=_enabled&&closed&&canEdit&&editing;
        _edit.IsVisible=_enabled&&closed&&canEdit&&!editing;
        _sessionSummary.Text=_enabled?$"Vitrail actif — {shape!.VisualStyle.StainedGlass!.Regions.Count} régions":"";
        _sessionSummary.IsVisible=_enabled;
        _suggestionsBorder.IsVisible=closed&&canEdit;
        _topology.Text=shape==null?"Sélectionnez une forme fermée pour utiliser le Mode Vitrail.":
            shape is IGroupShape?"Sélectionnez une forme du groupe.":
            shape is ITextShape?"Texte — convertir en chemin pour utiliser le Mode Vitrail.":
            !canEdit?"Forme non modifiable — vérifier le verrouillage et la visibilité.":
            closed?"✓ Fermé":"Forme ouverte";
        if(shape!=null&&!closed&&shape is not IGroupShape and not ITextShape)_status.Text="Le Mode Vitrail nécessite une forme fermée.";
        _status.IsVisible=!string.IsNullOrEmpty(_status.Text);
        _repair.IsVisible=shape!=null&&!closed&&canEdit&&shape is not ITextShape and not IGroupShape;
        _convert.IsVisible=shape is ITextShape&&canEdit;_convert.IsEnabled=_convert.IsVisible;
    }
    public void SetCommandEligibility(bool canUse,bool canEditGeometry,bool canFinalize)
    {
        _paint.IsEnabled=canUse;_expected.IsEnabled=canUse&&_enabled;
        _edit.IsEnabled=canEditGeometry&&_enabled;_finalize.IsEnabled=canFinalize;
        foreach(var button in _kinds.Children.OfType<Button>().Concat(new[]{_separate,_finish,_delete,_deleteNode}))
            button.IsEnabled=canEditGeometry;
    }
    public void SetEditingContext(bool building,bool boundary,bool node)
    {_finish.IsVisible=building;_delete.IsVisible=boundary&&!building;_deleteNode.IsVisible=node&&!building;}
    public void Refresh(StainedGlassFill? fill,bool painting,string? diagnostic=null,bool text=false,bool enabled=true,string kind="Droite")
    {
        _refreshing=true;try
        {
            _finalize.IsVisible=false;_edit.IsVisible=false;_sessionSummary.IsVisible=false;
            _enabled=fill!=null&&enabled;_activate.Content=_enabled?"Désactiver":"Activer le Mode Vitrail";
            _tools.IsVisible=_enabled;_state.IsVisible=_enabled;_construction.IsVisible=!painting;_painting.IsVisible=painting;_editing.IsVisible=!painting;
            _status.Text=diagnostic??fill?.BoundaryDiagnostic??"";
            _status.IsVisible=!string.IsNullOrEmpty(_status.Text);
            _counts.Text=fill==null?"":$"Détectées   {fill.Regions.Count}"+(fill.Regions.Count==fill.ExpectedRegions?" ✓":" ·");
            ToolTip.SetTip(_counts,"Le nombre prévu est un repère ; il ne bloque pas la création.");
            var active=fill?.Regions.FirstOrDefault(r=>r.Id==fill.ActiveRegionId);
            _region.Text=active==null?"Sélectionnez une région sur le dessin.":$"Région active   {fill!.Regions.ToList().IndexOf(active)+1}\nCouleur active   {active.Color.ToHex()}";
            _repair.IsVisible=fill==null&&diagnostic!=null&&!text;_convert.IsVisible=text;
            if(fill!=null)_expected.Text=fill.ExpectedRegions.ToString(CultureInfo.InvariantCulture);
            _separate.Classes.Set("selected",!painting);_paint.Classes.Set("selected",painting);
            foreach(var button in _kinds.Children.OfType<Button>())button.Classes.Set("selected",Equals(button.Content,kind));
        }finally{_refreshing=false;}
    }
}
