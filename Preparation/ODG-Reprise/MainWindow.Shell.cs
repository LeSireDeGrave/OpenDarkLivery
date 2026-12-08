// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    internal static IReadOnlyList<(ShapeType Type,string Icon,string Label)> ShellCreationTools { get; } = Array.AsReadOnly(new[]{(ShapeType.Line,"line","Ligne"),(ShapeType.Rectangle,"rectangle","Rectangle"),(ShapeType.Circle,"circle","Cercle"),(ShapeType.Ellipse,"circle","Ellipse"),(ShapeType.Triangle,"triangle","Triangle"),(ShapeType.Diamond,"diamond","Losange"),(ShapeType.RegularPolygon,"polygon","Polygone"),(ShapeType.Star,"star","Étoile"),(ShapeType.Spiral,"spiral","Spirale"),(ShapeType.Text,"text","Texte"),(ShapeType.Path,"path","Chemin")});

    private WorkspaceLayoutStore? _workspaceLayoutStore;
    private ToolbarDockController? _toolbarDock;
    private ToolbarFrame? _contextFrame;
    private ColorsPanelControl? _colorsPanel;
    private StainedGlassPanelControl? _stainedGlassPanel;
    private ShapePropertiesViewModel? _boundShellProperties;
    private string? _pendingRecentColor;
    private readonly DispatcherTimer _recentSaveTimer=new() { Interval=TimeSpan.FromMilliseconds(600) };
    private readonly List<ShellAction> _shellActions=new();
    private readonly List<ShellAction> _textActions=new();
    private readonly List<ShellAction> _nodeActions=new();
    private readonly List<ShellAction> _layerActions=new();
    private readonly List<ShellAction> _glassActions=new();
    private IReadOnlyList<ShellAction> _objectActions=Array.Empty<ShellAction>();
    private bool _shellReady, _shellLayerContext;
    private bool _shellUiRefreshQueued;
    private string? _recentPaletteSignature;
    private readonly DispatcherTimer _layoutSaveTimer=new() { Interval=TimeSpan.FromMilliseconds(350) };
    private bool ShellCanTransform()=>_viewModel!=null && !HasWorkOperation && !_symmetryActive && !_booleanActive && !_contourActive && _selectionService.HasSelection && CanEditSelection(ShapeEditingLocks.None);
    private WorkspaceLayout CreateStartupLayout()
    {
        var screen = Screens.Primary;
        return WorkspaceLayout.Startup(screen == null ? 1920 : screen.WorkingArea.Width / screen.Scaling);
    }

    private void ResetStartupLayout()
    {
        var startup = CreateStartupLayout();
        startup.Navigation3d = DockShell.Layout.Navigation3d;
        if (_freeWorkshopLayout != null)
        {
            CopyInspectorPreferences(startup, _freeWorkshopLayout);
            DockShell.Restore(CreateStudioLayout(startup));
            ArrangeStudioInspectors();
            return;
        }
        DockShell.Restore(startup);
        DockShell.ShowPanel("properties");
    }

    private static void CopyInspectorPreferences(WorkspaceLayout source, WorkspaceLayout target)
    {
        target.StudioLayersVisible = source.StudioLayersVisible;
        target.StudioPropertiesVisible = source.StudioPropertiesVisible;
        target.StudioInspectorsStacked = source.StudioInspectorsStacked;
        target.StudioLayersWidth = source.StudioLayersWidth;
        target.StudioPropertiesWidth = source.StudioPropertiesWidth;
        target.StudioInspectorStackShare = source.StudioInspectorStackShare;
        target.StudioInspectorStackWidth = source.StudioInspectorStackWidth;
    }

    private void InitializeShell()
    {
        InitializeEditingGuideVisibility();
        InitializeRasterPainting();
        var document=new ToolbarDockHost();
        foreach(var control in ShellControlStorage.Children.ToArray())ShellControlStorage.Children.Remove(control);
        document.SetContent(CreateWorkshopWorkspace());OuterToolbarHost.SetContent(DockShell);
        _colorsPanel=new ColorsPanelControl(_shapeProperties!,()=>_viewModel!.Document);
        _colorsPanel.PaletteChanged+=RefreshRecentPalette;
        var paletteDocument=_viewModel!.Document;
        EventHandler paletteDocumentChanged=(_,_)=>RefreshRecentPalette();
        paletteDocument.StateChanged+=paletteDocumentChanged;
        Closed+=(_,_)=>paletteDocument.StateChanged-=paletteDocumentChanged;
        _stainedGlassPanel=new StainedGlassPanelControl();
        InitializeStainedGlass();
        CanvasViewport.PaintOverlayRequested+=DrawGradientHandles;
        CanvasViewport.PaintOverlayRequested+=DrawPaintMaskOverlay;
        _colorsPanel.EyedropperRequested+=()=>StartColorTool(ColorTool.Eyedropper);
        _colorsPanel.GradientToolRequested+=()=>StartColorTool(ColorTool.Gradient);
        _recentSaveTimer.Tick+=(_,_)=>FlushRecentColor();
        OpenColorsButton.Click+=(_,_)=>DockShell.ShowPanel("colors");
        var synchronizingPaletteTarget=false;
        QuickPaletteTarget.SelectionChanged+=(_,_)=> {if(!synchronizingPaletteTarget)_colorsPanel.SetTarget(QuickPaletteTarget.SelectedIndex==1?PaletteTarget.Stroke:PaletteTarget.Fill);};
        _colorsPanel.TargetChanged+=()=> { synchronizingPaletteTarget=true;try {var index=_colorsPanel.Target==PaletteTarget.Stroke?1:_colorsPanel.Target==PaletteTarget.Stop?-1:0;QuickPaletteTarget.PlaceholderText=index<0?"Stop actif":"";QuickPaletteTarget.SelectedIndex=index;ToolTip.SetTip(QuickPaletteTarget,index<0?"Cible des palettes : stop actif":"Cible des palettes : remplissage ou contour");}finally {synchronizingPaletteTarget=false;}RefreshRecentPalette(); };
        _workspaceLayoutStore=new WorkspaceLayoutStore(Path.Combine(CandidatePaths.DataDirectory,"OpenDarkLivery.Candidate","workspace-layout.json"));
        var startupLayout = CreateStartupLayout();
        var savedLayout = _workspaceLayoutStore.Load();
        CopyInspectorPreferences(savedLayout, startupLayout);
        ObjectBrowserView.CreateRasterLayerRequested = () => { if (!IsFinalArtworkPreview) AddRasterLayer(); };
        ObjectBrowserView.CreateBasePaintRequested = CreateStudioBasePaint;
        ObjectBrowserView.EditRasterMask = (layer, remove) =>
        {
            if (!IsFinalArtworkPreview && _viewModel?.Document is Document current) ApplyRasterLayerMask(current, layer, remove);
        };
        ObjectBrowserView.EditSelectedObjects = duplicate =>
        {
            var command = duplicate ? UiCommands.DuplicateSelection : UiCommands.DeleteSelection;
            if (command.CanExecute(null)) command.Execute(null);
        };
        static Control Scroll(Control content)=>new ScrollViewer { Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        DockShell.Initialize(CreateStudioFrame(document),new (string,string,Control)[]
        {
            ("objects","Calques",ObjectBrowserView),("properties","Propriétés",ShapePropertiesView),("vitrail","Vitrail",_stainedGlassPanel),
            ("shapes","Formes",Scroll(CreationToolPalette)),("creations",WindowUx.Text("Creations.Title"),new CreationsPanelControl(_creationCatalog)),
            ("library","Bibliothèque",LibraryPanel),("agent","Agent IA",AgentDockHost),("colors","Couleurs",_colorsPanel),
            ("workshop-resources","Ressources de la livrée",CreateWorkshopResourcesPanel())
        },startupLayout);
        // A former session must not hide Properties, including at compact widths.
        DockShell.ShowPanel("properties");
        _stainedGlassPanel.SuggestionsExpanded=DockShell.Layout.StainedGlassSuggestionsExpanded;
        _stainedGlassPanel.SuggestionsExpandedChanged+=expanded=>{DockShell.Layout.StainedGlassSuggestionsExpanded=expanded;_layoutSaveTimer.Stop();_layoutSaveTimer.Start();};
        ShapePropertiesView.OpenStainedGlassRequested+=OpenStainedGlassPanel;
        _contextFrame=new ToolbarFrame("Contextuelle",ContextToolBar,ContextExtras);
        _contextFrame.ExtrasOrientationChanged += ArrangeRasterContext;
        _toolbarDock=new ToolbarDockController(OuterToolbarHost,document,new Dictionary<string,ToolbarFrame> { ["main"]=new("Outils",MainToolBar),["context"]=_contextFrame },()=>DockShell.Layout);
        _toolbarDock.Changed+=()=>
        {
            if (_freeWorkshopLayout != null)
                _freeWorkshopLayout.StudioContext = DockShell.Layout.Toolbars.Single(toolbar => toolbar.Id == "context");
            _layoutSaveTimer.Stop();_layoutSaveTimer.Start();UpdateToolbarMenu();UpdateShellContext();
        };
        _layoutSaveTimer.Tick+=(_,_)=> { _layoutSaveTimer.Stop();_workspaceLayoutStore.Save(_freeWorkshopLayout ?? DockShell.Layout); };
        DockShell.LayoutChanged+=()=> { _stainedGlassPanel.SuggestionsExpanded=DockShell.Layout.StainedGlassSuggestionsExpanded;_layoutSaveTimer.Stop();_layoutSaveTimer.Start();UpdatePanelMenu();_toolbarDock.Refresh();UpdateToolbarMenu();UpdateShellContext(); };
        Closed+=(_,_)=> { _layoutSaveTimer.Stop();_workspaceLayoutStore.Save(_freeWorkshopLayout ?? DockShell.Layout);FlushRecentColor();_colorsPanel.Dispose();CompactColorPickerControl.RecentColors.Changed-=RefreshRecentPalette;if(_boundShellProperties!=null){_boundShellProperties.PropertyChanged-=OnShellPropertiesChanged;_boundShellProperties.ColorApplied-=OnShellColorApplied;} };
        TextContextEditors.DataContext=_shapeProperties;QuickColorAccess.DataContext=_shapeProperties;
        ShellAction Add(string id,string label,string icon,string group,Action run,Func<bool>? enabled=null,Func<bool>? selected=null,List<ShellAction>? list=null)
        {
            var command=new UiCommand(()=> { if(id!="tool.measure" && group!="view")EndMeasurement(); if(!id.StartsWith("color.",StringComparison.Ordinal)&&!id.StartsWith("vitrail.",StringComparison.Ordinal))EndColorTool();run(); },enabled);UiCommands.Register(id,command,label,group,selected);
            var action=new ShellAction(id,label,icon,group,command,selected);(list??_shellActions).Add(action);return action;
        }
        void Existing(string id,string label,string icon,string group,System.Windows.Input.ICommand command,Func<bool>? enabled=null)
        {
            if(command is UiCommand ui) ui.SetContext(() => { if(group!="view")EndMeasurement();EndColorTool(); },enabled);
            UiCommands.Register(id,command,label,group);
            _shellActions.Add(new ShellAction(id,label,icon,group,command));
        }
        var measure=Add("tool.measure","Mesure — distance, ΔX, ΔY et angle","measure","measure",ToggleMeasurement,()=>_measurement.IsActive || CanMeasure(),()=>_measurement.IsActive);
        MeasurementMenu.Command=measure.Command; CanvasViewport.PaintOverlayRequested+=DrawMeasurement;
        Add("color.eyedropper","Pipette","eyedropper","color",()=>StartColorTool(ColorTool.Eyedropper),ShellCanTransform,()=>_colorTool==ColorTool.Eyedropper);
        Add("color.gradient.edit","Éditer le dégradé","gradient","color",()=>StartColorTool(ColorTool.Gradient),ShellCanTransform,()=>_colorTool==ColorTool.Gradient);
        Add("vitrail.separate","Séparer","stained-glass","vitrail",()=>SetGlassMode(false),()=>CanUseGlassTools(true),selected:()=>_colorTool==ColorTool.StainedGlass&&!_glassPainting,list:_glassActions);
        Add("vitrail.paint","Colorier","fill","vitrail",()=>SetGlassMode(true),()=>CanUseGlassTools(),selected:()=>_colorTool==ColorTool.StainedGlass&&_glassPainting,list:_glassActions);
        foreach(var (id,label,icon) in new[]{("line","Droite","line"),("polyline","Polyligne","path"),("bezier","Bézier","path")})
            Add("vitrail."+id,label,icon,"vitrail.boundary",()=>SetGlassKind(label),()=>CanUseGlassTools(true),selected:()=>_colorTool==ColorTool.StainedGlass&&!_glassPainting&&_glassKind==label,list:_glassActions);
        Existing("selection.clear","Sélection — terminer / désélectionner","select","selection",UiCommands.ClearSelection);
        foreach(var (type,icon,label) in ShellCreationTools)
        {
            if(type==ShapeType.Spiral)continue; // Registered by InitializeEditingCommands; reuse that command below.
            Add("create."+type.ToString().ToLowerInvariant(),label,icon,"creation",()=>UiCommands.CreateShape.Execute(type));
        }
        Existing("object.group","Grouper · Ctrl+G","group","transform",UiCommands.GroupSelection);
        Existing("object.ungroup","Dégrouper · Ctrl+Shift+G","ungroup","transform",UiCommands.UngroupSelection);
        var enterGroup=Add("object.group.enter","Entrer dans le groupe","import","transform",EnterSelectedGroup,CanEnterSelectedGroup);
        var exitGroup=Add("object.group.exit","Quitter le groupe","export","transform",ExitGroup,CanExitSelectedGroup);
        CanvasViewport.FindControl<MenuItem>("EnterGroupContextMenuItem")!.Command=enterGroup.Command;
        CanvasViewport.FindControl<MenuItem>("ExitGroupContextMenuItem")!.Command=exitGroup.Command;
        Add("object.position.edit","Déplacement — saisir la position","move","transform",()=>FocusTransformField("PositionXEditor"),()=>ShellCanTransform()&&CanEditSelection(ShapeEditingLocks.Position)&&_selectionService.GetSelectionCount()==1);
        Add("object.rotation.edit","Rotation — saisir l’angle","rotate","transform",()=>FocusTransformField("RotationEditor"),()=>ShellCanTransform()&&CanEditSelection(ShapeEditingLocks.Rotation)&&_shapeProperties?.ShowsRotation==true);
        UiCommands.MirrorHorizontal.SetContext(null,()=>ShellCanTransform()&&CanEditSelection(ShapeEditingLocks.All));
        UiCommands.MirrorVertical.SetContext(null,()=>ShellCanTransform()&&CanEditSelection(ShapeEditingLocks.All));
        UiCommands.CreateSymmetry.SetContext(null,()=>!HasWorkOperation);
        UiCommands.EditSymmetry.SetContext(null,()=>!HasWorkOperation);
        // Reuse the established mirror IDs, without shadowing their command objects.
        _shellActions.Add(new("object.mirror.horizontal","Miroir horizontal — haut/bas","mirror-horizontal","transform",UiCommands.MirrorHorizontal));
        _shellActions.Add(new("object.mirror.vertical","Miroir vertical — gauche/droite","mirror-vertical","transform",UiCommands.MirrorVertical));
        _shellActions.Add(new("path.symmetry.create","Dessiner en symétrie","symmetry","path",UiCommands.CreateSymmetry));
        foreach(var operation in Enum.GetValues<BooleanOperation>())
        {
            var action = Add("path.boolean."+operation.ToString().ToLowerInvariant(),BooleanGeometry.Name(operation),operation switch { BooleanOperation.Union=>"union",BooleanOperation.Difference=>"difference",BooleanOperation.Intersection=>"intersection",_=>"xor" },"boolean",()=>BeginBooleanPreview(operation),()=>CanBoolean(operation));
            BindBooleanCommand(operation, (UiCommand)action.Command);
        }
        Add("path.offset","Décalage de contour","offset","path",()=>BeginContourTool(false),()=>ShellCanTransform()&&CanEditSelection(ShapeEditingLocks.All)&&_selectionService.GetSelectedShapes() is [var offsetSource]&&!IsFinalizedVectorComposition(offsetSource));
        Add("path.repair","Analyser / Réparer","repair","path",()=>BeginContourTool(true),()=>ShellCanTransform()&&_selectionService.GetSelectedShapes() is [ITypedPathShape repairSource]&&!IsFinalizedVectorComposition(repairSource));
        InitializePathSimplification(Add("path.simplify", "Simplifier…", "node-smooth", "path", BeginPathSimplification, CanSimplifyPath).Command as UiCommand ?? throw new InvalidOperationException());
        var pathConversion=Add("path.convert","Convertir en chemin","path","path",async()=>await ConvertSelectionToPathAsync(),()=>ShellCanTransform()&&CanEditSelection(ShapeEditingLocks.All)&&CanConvertSelectionToPath());
        CanvasViewport.FindControl<MenuItem>("ConvertSelectionToPathContextMenuItem")!.Command=pathConversion.Command;
        FlattenMenuItem.Command = Add("object.flatten","Aplatir…","flatten","path",async()=>await FlattenSelectionAsync(),CanFlattenSelection).Command;
        BindFlattenMenus((UiCommand)FlattenMenuItem.Command, FlattenMenuItem,
            CanvasViewport.FindControl<MenuItem>("FlattenContextMenuItem")!);
        ConvertBitmapMenuItem.Command = Add("object.bitmap", WindowUx.Text("Bitmap.Title"), "image", "object",
            async () => await ConvertSelectionToBitmapAsync(), CanConvertSelectionToBitmap).Command;
        BindBitmapMenus((UiCommand)ConvertBitmapMenuItem.Command, ConvertBitmapMenuItem,
            CanvasViewport.FindControl<MenuItem>("ConvertBitmapContextMenuItem")!);
        Existing("object.center","Centrer dans l’espace de travail","center","align",UiCommands.CenterSelection,()=>ShellCanTransform()&&CanEditSelection(ShapeEditingLocks.Position));
        _objectActions=ObjectActionCatalog.Create(UiCommands.ArrangeSelection,OrderSelectedShapes,CanOrderSelectedShapes);
        foreach(var action in _objectActions)UiCommands.Register(action.Id,action.Command,action.Label,action.Group,action.Selected);
        ObjectActionCatalog.Populate(ObjectOrderMenu,_objectActions,"order");
        ObjectActionCatalog.Populate(ObjectAlignMenu,_objectActions,"align");
        ObjectActionCatalog.Populate(ObjectDistributeMenu,_objectActions,"distribution");
        InitializeLinkedClones();
        Existing("view.zoom.in","Zoom avant","plus","view",UiCommands.ZoomIn);Existing("view.zoom.out","Zoom arrière","minus","view",UiCommands.ZoomOut);
        Add("workspace.panels","Panneaux et disposition","panels","view",()=>ShowPanelsFlyout());
        void TextAction(string id,string label,string icon,Func<bool> get,Action<bool> set)=>Add("text."+id,label,icon,"text",()=>set(!get()),()=>_selectionService.GetSelectedShapes() is [ITextShape]&&CanEditSelection(ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position),get,_textActions);
        TextAction("bold","Gras","bold",()=>_shapeProperties?.TextBold==true,v=>_shapeProperties!.TextBold=v);
        TextAction("italic","Italique","italic",()=>_shapeProperties?.TextItalic==true,v=>_shapeProperties!.TextItalic=v);
        TextAction("underline","Souligné","underline",()=>_shapeProperties?.TextUnderline==true,v=>_shapeProperties!.TextUnderline=v);
        TextAction("overline","Trait supérieur","overline",()=>_shapeProperties?.TextOverline==true,v=>_shapeProperties!.TextOverline=v);
        TextAction("strike","Barré","strike",()=>_shapeProperties?.TextStrikethrough==true,v=>_shapeProperties!.TextStrikethrough=v);
        foreach(var align in Enum.GetValues<TextHorizontalAlignment>())
            Add("text.align."+align,align switch {TextHorizontalAlignment.Left=>"Texte à gauche",TextHorizontalAlignment.Right=>"Texte à droite",_=>"Texte centré"},align switch { TextHorizontalAlignment.Left=>"align-left",TextHorizontalAlignment.Right=>"align-right",_=>"align-center" },"text",()=>_shapeProperties?.SetTextAlignment(align),()=>_selectionService.GetSelectedShapes() is [ITextShape]&&CanEditSelection(ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position),list:_textActions);
        foreach(var type in Enum.GetValues<BezierNodeType>())
            Add("path.node."+type,type switch {BezierNodeType.Angle=>"Nœud Angle",BezierNodeType.Smooth=>"Nœud Lisse",_=>"Nœud Symétrique"},type switch { BezierNodeType.Angle=>"node-angle",BezierNodeType.Smooth=>"node-smooth",_=>"node-symmetric" },"node",()=>SetSelectedPathNodeType(type),()=>_pathNodeEditing?.SelectedNodeIds.Count>0,list:_nodeActions);
        Add("path.closed.toggle","Ouvrir / Fermer le chemin","open-path","node",ToggleEditedPathClosed,()=>CanChangePathTopology&&_pathNodeEditing!=null,list:_nodeActions);
        Add("path.segment.cubic","Segment Bézier","bezier","node",ConvertSelectedPathSegmentToBezier,()=>CanConvertPathSegment(PathSegmentKind.Line),list:_nodeActions);
        UiCommands.Register("path.segment.line", new UiCommand(ConvertSelectedPathSegmentToLine, () => CanConvertPathSegment(PathSegmentKind.CubicBezier)), "Convertir en ligne", "node");
        UiCommands.Register("path.node.insert", new UiCommand(InsertNodeOnSelectedPathSegment, CanInsertNodeOnSelectedPathSegment), "Ajouter un nœud ici", "node");
        CanvasViewport.FindControl<MenuItem>("ConvertPathSegmentToBezierContextMenuItem")!.Command = UiCommands.FindCommand("path.segment.cubic");
        CanvasViewport.FindControl<MenuItem>("ConvertPathSegmentToLineContextMenuItem")!.Command = UiCommands.FindCommand("path.segment.line");
        CanvasViewport.FindControl<MenuItem>("InsertPathNodeContextMenuItem")!.Command = UiCommands.FindCommand("path.node.insert");
        Add("layer.visible","Calque actif visible / masqué","visible","layer",()=>_objectBrowser?.ToggleLayerVisibility(_viewModel!.Document.ActiveLayer),list:_layerActions);
        Add("layer.locked","Calque actif verrouillé / déverrouillé","locked","layer",()=>_objectBrowser?.ToggleLayerLocked(_viewModel!.Document.ActiveLayer),list:_layerActions);
        Add("layer.up","Monter le calque actif","up","layer",()=>_objectBrowser?.MoveLayer(_viewModel!.Document.ActiveLayer,-1),list:_layerActions);
        Add("layer.down","Descendre le calque actif","down","layer",()=>_objectBrowser?.MoveLayer(_viewModel!.Document.ActiveLayer,1),list:_layerActions);
        UiCommands.Register("workspace.layout.reset",new UiCommand(ResetStartupLayout),"Réinitialiser la disposition","Vue");
        InitializeTextPathCommands();
        InitializeLockCommands();
        InitializeEditingCommands();
        var nodeEditing=UiCommands.FindCommand("path.nodes.edit")!;
        BindFlattenMenus((UiCommand)nodeEditing, this.FindControl<MenuItem>("EditPathNodesMenuItem")!,
            CanvasViewport.FindControl<MenuItem>("EditPathNodesContextMenuItem")!,
            CanvasViewport.FindControl<MenuItem>("EditPathNodesDirectContextMenuItem")!);
        this.FindControl<MenuItem>("ConvertPathMenuItem")!.Command=pathConversion.Command;
        _shellActions.Insert(_shellActions.FindIndex(action=>action.Id=="path.convert"),
            new ShellAction("path.nodes.edit","Éditer les nœuds","node-angle","path",nodeEditing));
        var spiralTool=ShellCreationTools.Single(tool=>tool.Type==ShapeType.Spiral);
        _shellActions.Insert(_shellActions.FindIndex(action=>action.Id=="create.text"),
            new ShellAction("create.spiral",spiralTool.Label,spiralTool.Icon,"creation",UiCommands.FindCommand("create.spiral")!));
        InitializeLayerMerge();
        InitializeLocalCommandAliases();
        _shellActions.Insert(_shellActions.FindIndex(a => a.Id == "selection.clear") + 1,
            new ShellAction(SmartCutSession.CommandId, CutText("SmartCut.Scissors"), "scissors", "path", UiCommands.FindCommand(SmartCutSession.CommandId)!));
        _shellActions.Insert(_shellActions.FindIndex(a => a.Id == SmartCutSession.CommandId) + 1,
            new ShellAction("path.smartCut.Shape", CutText("SmartCut.Shape"), "cut-shape", "path", UiCommands.FindCommand("path.smartCut.Shape")!));
        InitializeObjectContextMenu();
        InitializeStatusBarPremium();
        _shellReady=true;MainToolBar.SetActions(_shellActions);UpdatePanelMenu();UpdateToolbarMenu();UpdateShellContext();
        CompactColorPickerControl.RecentColors.Changed+=RefreshRecentPalette;
        SizeChanged+=(_,_)=> { UpdateShellContext();UpdatePanelMenu(); };
    }
    private void OnShellPropertiesChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName==nameof(ShapePropertiesViewModel.DeferredPathLength))CanvasViewport.RefreshContextualInformation();
        if((_propertyUpdateDepth>0||_finishingPropertyUpdate)&&_propertyUpdateKind==PropertyUpdateKind.Translation)return;
        if(!_shellReady || _shellUiRefreshQueued)return;_shellUiRefreshQueued=true;
        Dispatcher.UIThread.Post(()=> { _shellUiRefreshQueued=false;ContextToolBar.Refresh();RefreshRecentPalette(); },DispatcherPriority.Background);
    }
    private void OnShellColorApplied(string color) { _pendingRecentColor=color;_recentSaveTimer.Stop();_recentSaveTimer.Start(); }
    private void FlushRecentColor()
    { _recentSaveTimer.Stop();if(_pendingRecentColor is {} color){_pendingRecentColor=null;CompactColorPickerControl.RecentColors.Add(color);} }
    private void UpdateToolbarMenu()
    {
        if(_toolbarDock==null)return;WorkspaceToolbarsMenu.Items.Clear();
        WorkspaceToolbarsMenu.IsEnabled = _freeWorkshopLayout == null;
        if (_freeWorkshopLayout != null) return;
        foreach(var (id,title) in new[]{("main","Outils"),("context","Contextuelle")})
        {
            var menu=new MenuItem { Header=title,Classes={"od-navigation"} };foreach(var item in _toolbarDock.MenuItems(id))menu.Items.Add(item);WorkspaceToolbarsMenu.Items.Add(menu);
        }
    }
    private void FocusTransformField(string name)
    {
        DockShell.ShowPanel("properties");
        Dispatcher.UIThread.Post(()=>
        {
            var stepper=ShapePropertiesView.FindControl<NumericStepperControl>(name);
            stepper?.BringIntoView();var input=stepper?.FindControl<TextBox>("ValueEditor");input?.Focus();input?.SelectAll();
        },DispatcherPriority.Loaded);
    }
    private void UpdatePanelMenu()
    {
        WorkspacePanelsMenu.Items.Clear();
        if (_freeWorkshopLayout is { } layout)
        {
            AddInspector("Calques", "objects", layout.StudioLayersVisible);
            AddInspector("Propriétés", "properties", layout.StudioPropertiesVisible);
            var stacked = new MenuItem { Header = "Empiler Calques et Propriétés", ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = layout.StudioInspectorsStacked };
            stacked.Click += (_, _) => { layout.StudioInspectorsStacked = !layout.StudioInspectorsStacked; ApplyStudioInspectorPreferences(); };
            WorkspacePanelsMenu.Items.Add(stacked);
            WorkspacePanelsMenu.Items.Add(new Separator());
        }
        foreach(var panel in DockShell.Panels)
        {
            if(!DockShell.IsPanelAvailable(panel.Key))continue;
            var state=DockShell.Layout.Panels.Single(p=>p.Id==panel.Key);
            var id="workspace.panel."+panel.Key;
            var command=UiCommands.FindCommand(id);
            if(command==null)
            {
                command=new UiCommand(()=>DockShell.ShowPanel(panel.Key,!DockShell.IsPanelPresented(panel.Key)));
                UiCommands.Register(id,command,panel.Value.Title,"Vue",()=>DockShell.IsPanelPresented(panel.Key));
            }
            WorkspacePanelsMenu.Items.Add(new MenuItem { Header=panel.Value.Title,Classes={"od-navigation"},ToggleType=MenuItemToggleType.CheckBox,IsChecked=DockShell.IsPanelPresented(panel.Key),Command=command });
        }

        void AddInspector(string title, string id, bool visible)
        {
            var item = new MenuItem { Header = title, ToggleType = MenuItemToggleType.CheckBox, IsChecked = visible };
            item.Click += (_, _) => SetStudioInspectorVisibility(id, !visible);
            WorkspacePanelsMenu.Items.Add(item);
        }
    }
    private void ShowPanelsFlyout()
    {
        var flyout=new MenuFlyout();
        foreach(var panel in DockShell.Panels.Where(p=>DockShell.IsPanelAvailable(p.Key)))flyout.Items.Add(new MenuItem { Header=panel.Value.Title,Classes={"od-navigation"},Command=new UiCommand(()=>DockShell.ShowPanel(panel.Key)) });
        flyout.ShowAt(MainToolBar);
    }
    private void OnResetWorkspaceLayout(object? sender,RoutedEventArgs e)=>UiCommands.FindCommand("workspace.layout.reset")?.Execute(null);
    private void UpdateShellContext()
    {
        if(!_shellReady)return;
        RefreshStatusBarPremium();
        LibraryPanel.RefreshAvailability();
        RefreshAgentCommands();
        (UiCommands.FindCommand("library.add") as UiCommand)?.RaiseCanExecuteChanged();
        RefreshLayerMerge();
        foreach (var operation in Enum.GetValues<BooleanOperation>())
            if (UiCommands.FindCommand("path.boolean." + operation.ToString().ToLowerInvariant()) is UiCommand booleanCommand)
                booleanCommand.RaiseCanExecuteChanged();
        UiCommands.ArrangeSelection.RaiseCanExecuteChanged();
        foreach(var command in _cloneCommands)command.RaiseCanExecuteChanged();
        foreach(var action in _objectActions)if(action.Command is UiCommand command)command.RaiseCanExecuteChanged();
        foreach(var action in _glassActions)if(action.Command is UiCommand command)command.RaiseCanExecuteChanged();
        foreach(var id in new[]{"color.eyedropper","color.gradient.edit","tool.measure","object.flatten","object.bitmap","path.convert","path.nodes.edit","object.group.enter","object.group.exit","path.segment.cubic","path.segment.line","path.node.insert"})
            if(UiCommands.FindCommand(id) is UiCommand colorCommand)colorCommand.RaiseCanExecuteChanged();
        if(!ReferenceEquals(_boundShellProperties,_shapeProperties))
        {
            if(_boundShellProperties!=null){_boundShellProperties.PropertyChanged-=OnShellPropertiesChanged;_boundShellProperties.ColorApplied-=OnShellColorApplied;}
            _boundShellProperties=_shapeProperties;
            BindTextPathProperties();
            if(_boundShellProperties!=null){_boundShellProperties.PropertyChanged+=OnShellPropertiesChanged;_boundShellProperties.ColorApplied+=OnShellColorApplied;}
            QuickColorAccess.DataContext=_shapeProperties;TextContextEditors.DataContext=_shapeProperties;_colorsPanel?.SetProperties(_shapeProperties!);
        }
        var selection=_selectionService.GetSelectedShapes();var kind=selection.Count>1?"Sélection multiple":selection.FirstOrDefault() switch { ITextShape=>"Texte",ITypedPathShape=>"Chemin",IGroupShape=>"Groupe",null=>_shellLayerContext?"Calque":"Document",_=>"Forme" };
        if (_rasterContext != null)
        {
            _rasterContext.IsVisible = RasterActive || SurfaceRasterEnabled;
            _contextFrame?.WrapExtras(_rasterContext.IsVisible);
            ContextExtras.Orientation = _rasterContext.IsVisible ? Avalonia.Layout.Orientation.Vertical : Avalonia.Layout.Orientation.Horizontal;
        }
        ContextToolBar.IsVisible = !(RasterActive || SurfaceRasterEnabled);
        CanvasViewport.FindControl<MenuItem>("EditPathNodesDirectContextMenuItem")!.IsVisible = selection is [ITypedPathShape] && _pathNodeEditing == null;
        RefreshTextPathCommands();
        ShellContextLabel.Text=selection is [CompoundPathShape]?"Chemin composé":kind;ShellContextLabel.IsVisible=!RasterActive && Bounds.Width>=900;
        TextContextEditors.IsVisible=!RasterActive && kind=="Texte" && Bounds.Width>=1100 && _contextFrame?.IsVertical!=true;
        var actions=kind switch
        {
            "Texte"=>_textActions.Concat(_shellActions.Where(a=>a.Id is "path.convert" or "path.offset")),
            "Chemin"=>_nodeActions.Concat(_shellActions.Where(a=>a.Group is "path" or "transform")),
            "Calque"=>_freeWorkshopLayout == null ? _layerActions.AsEnumerable() : Enumerable.Empty<ShellAction>(),
            "Document"=>_shellActions.Where(a=>a.Group == "view"),
            "Groupe"=>_shellActions.Where(a=>a.Group is "transform" or "align"),
            _=>_shellActions.Where(a=>a.Group is "transform" or "boolean" or "path" or "align")
        };
        actions=actions.Concat(_shellActions.Where(action=>action.Id=="object.flatten")).DistinctBy(action=>action.Id);
        if(selection is [ImageShape] && _vectorizeShellAction!=null)actions=new[]{_vectorizeShellAction}.Concat(actions);
        if (selection.Count == 2 && selection.Any(s => s is ITextShape))
            actions = actions.Concat(_textActions.Where(a => a.Id.StartsWith("text.path.", StringComparison.Ordinal))).DistinctBy(a => a.Id);
        if(selection.Count>0)actions=_objectActions.Concat(actions);
        if(_colorTool==ColorTool.StainedGlass&&GlassShape() is {VisualStyle.FillEnabled:true,VisualStyle.StainedGlass:not null})
        {
            ShellContextLabel.Text="Mode Vitrail";
            actions=_glassActions.Where(a=>!_glassPainting||a.Group=="vitrail");
        }
        if(_measurement.IsActive) { ShellContextLabel.Text="Mesure";TextContextEditors.IsVisible=false;actions=Array.Empty<ShellAction>(); }
        // Keep navigation visible ahead of generic alignment/order actions.
        // Disabled states still come from the same command as the direct menu.
        var groupNavigation=_measurement.IsActive?Enumerable.Empty<ShellAction>():
            _shellActions.Where(a=>a.Id=="object.group.enter"&&selection is [IGroupShape] ||
                a.Id=="object.group.exit"&&_groupEditPath.Count>0);
        actions=groupNavigation.Concat(actions.Where(a=>a.Id is not ("object.group.enter" or "object.group.exit")));
        if (!_measurement.IsActive && selection is [ITypedPathShape] && _pathNodeEditing == null)
        {
            var edit = _shellActions.Where(a=>a.Id=="path.nodes.edit");
            actions = edit.Concat(actions.Where(a=>a.Id!="path.nodes.edit"));
        }
        ContextToolBar.SetActions(actions);MainToolBar.Refresh();
        RefreshRecentPalette();
    }
    private void RefreshRecentPalette()
    {
        var colors=PaletteSectionLabels.QuickEntries(_viewModel?.Document,CompactColorPickerControl.RecentColors);
        var signature=_colorsPanel?.Target+string.Join(";",colors.Select(c=>c.Label+":"+c.Color));
        if(signature==_recentPaletteSignature)return;
        _recentPaletteSignature=signature;
        RecentColorStrip.Children.Clear();
        char previousSection='\0';
        foreach(var (color,identity) in colors)
        {
            var section=char.IsDigit(identity[0])?'S':identity[0];
            if(section!=previousSection)
            {
                var title=new TextBlock { Text=section.ToString(),FontSize=11,VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center,Margin=new Thickness(6,0,2,0) };
                title.Bind(TextBlock.ForegroundProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("SecondaryTextBrush"));
                ToolTip.SetTip(title,section=='S'?"Standards":section=='R'?"Récentes":"Document");RecentColorStrip.Children.Add(title);previousSection=section;
            }
            var button=new Button { Width=22,Height=22,MinWidth=0,Padding=new Thickness(0),Margin=new Thickness(2),Background=Brush.Parse(color) };
            StandardPaletteChip.Label(button,color,identity,"WindowBackground");
            ToolTip.SetTip(button,(_colorsPanel?.Target==PaletteTarget.Stop?"Stop actif : ":_colorsPanel?.Target==PaletteTarget.Stroke?"Contour : ":"Remplissage : ")+CompactColorPickerControl.ColorTooltip(color,identity));
            button.Click+=(_,_)=> { if(ShellCanTransform())_colorsPanel?.ApplyPaletteColor(color); };
            RecentColorStrip.Children.Add(button);
        }
    }
}
