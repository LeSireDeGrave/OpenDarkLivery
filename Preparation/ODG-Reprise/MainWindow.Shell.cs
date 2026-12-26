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
    private readonly DispatcherTimer _layoutSaveTimer=new() { Interval=TimeSpan.FromMilliseconds(350) };
    private bool ShellCanTransform()=>_viewModel!=null && !HasWorkOperation && !_symmetryActive && !_booleanActive && !_contourActive && _selectionService.HasSelection && CanEditSelection(ShapeEditingLocks.None);
    private WorkspaceLayout CreateStartupLayout()
    {
        var screen = Screens.Primary;
        return WorkspaceLayout.Startup(screen == null ? 1920 : screen.WorkingArea.Width / screen.Scaling);
    }

    private void InheritWorkspace(MainWindow previous)
    {
        var saved = (previous._freeWorkshopLayout ?? previous.DockShell.Layout).Normalize();
        var hidden = previous._freeWorkshopLayout == null
            ? previous.DockShell.HiddenSides.ToArray() : previous._freeWorkshopHiddenSides.ToArray();
        previous._layoutSaveTimer.Stop();
        if (_freeWorkshopLayout == null)
        {
            DockShell.Restore(saved);
            DockShell.SetHiddenSides(hidden);
            (Application.Current as App)?.SetHiddenDockSides(hidden);
            return;
        }
        _freeWorkshopLayout = saved;
        _freeWorkshopHiddenSides = hidden;
        DockShell.Restore(CreateStudioLayout(saved.Normalize()));
        ArrangeStudioInspectors();
#if ODL_STUDIO_PRODUCT
        ArrangeStudio007();
#endif
    }

    private void ResetStartupLayout()
    {
        var startup = CreateStartupLayout();
        startup.Navigation3d = DockShell.Layout.Navigation3d;
        _workspaceLayoutStore?.Save(startup);
        if (_freeWorkshopLayout != null)
        {
            _freeWorkshopHiddenSides=[];
            (Application.Current as App)?.SetHiddenDockSides(_freeWorkshopHiddenSides);
            _freeWorkshopLayout=startup.Normalize();
            DockShell.Restore(CreateStudioLayout(startup));
            ArrangeStudioInspectors();
#if ODL_STUDIO_PRODUCT
            ArrangeStudio007();
#endif
            return;
        }
        DockShell.Restore(startup);
        DockShell.ShowPanel("properties");
    }

    private void InitializeShell()
    {
        InitializeEditingGuideVisibility();
        InitializeRasterPainting();
        var document=new ToolbarDockHost();
        foreach(var control in ShellControlStorage.Children.ToArray())ShellControlStorage.Children.Remove(control);
        document.SetContent(CreateWorkshopWorkspace());OuterToolbarHost.SetContent(DockShell);
        _colorsPanel=new ColorsPanelControl(_shapeProperties!,()=>_viewModel!.Document)
        {
            Selection=()=>_selectionService.GetSelectedShapes().ToArray(),
            SelectUsers=shapes=>{_selectionService.ReplaceSelection(shapes);_shapeProperties!.Refresh();RedrawShapes();},
            LibraryImage=async ()=>LibraryPanel.Selected is {} entry
                ? (await PersonalLibrary.LoadAsync(entry.Id)).SelectMany(GroupHierarchy.Leaves).OfType<ImageShape>().FirstOrDefault()?.AvailablePixels:null,
            SelectedPaletteImage = () => _selectionService.GetSelectedShapes() is [ImageShape image] ? image.AvailablePixels : null
        };
        _stainedGlassPanel=new StainedGlassPanelControl();
        InitializeStainedGlass();
        CanvasViewport.PaintOverlayRequested+=DrawGradientHandles;
        CanvasViewport.PaintOverlayRequested+=DrawPaintMaskOverlay;
        _colorsPanel.EyedropperRequested+=()=>StartColorTool(ColorTool.Eyedropper);
        _colorsPanel.GradientToolRequested+=()=>StartColorTool(ColorTool.Gradient);
        _recentSaveTimer.Tick+=(_,_)=>FlushRecentColor();
        _workspaceLayoutStore=new WorkspaceLayoutStore(Path.Combine(CandidatePaths.DataDirectory,"OpenDarkLivery.Candidate","workspace-layout.json"));
        var startupLayout = _workshops.Active is { } active
            ? (active._freeWorkshopLayout ?? active.DockShell.Layout).Normalize()
            : _workspaceLayoutStore.Load(CreateStartupLayout());
        ObjectBrowserView.CreateRasterLayerRequested = () => { if (!IsFinalArtworkPreview) AddRasterLayer(); };
        ObjectBrowserView.AddAdjustment = AddAdjustmentLayer;
        ObjectBrowserView.Batch = BatchLayers;
        ObjectBrowserView.Snapshots = ShowSnapshots;
        ObjectBrowserView.ObjectTools = EditObjectTools;
        if(ShapePropertiesView.FindControl<ContentControl>("EffectsActionHost") is {} properties)
        {
            var effects=WorkshopButton("Effets et réglages…",()=>EditObjectTools(_selectionService.GetSelectedShapes().ToArray(),"edit"));
            effects.Classes.Set("accent",true);
            effects.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch;
            effects.HorizontalContentAlignment=Avalonia.Layout.HorizontalAlignment.Center;
            effects.Content=LiveryRow(new OpenDarkIcon{Key="settings",Width=16,Height=16},new TextBlock{Text="Effets et réglages"});
            properties.Content=effects;
            void ShowEffects()
            {
                var shapes=_selectionService.GetSelectedShapes().ToArray();
                effects.IsEnabled=_viewModel?.Document is Document {Livery:not null} doc &&
                    !IsFinalArtworkPreview && shapes.Length>0 && ShapeEditPolicy.CanEdit(doc,shapes,ShapeEditingLocks.None);
            }
            _selectionService.SelectionChanged+=_=>ShowEffects();
            ShowEffects();
        }
        ObjectBrowserView.CreateBasePaintRequested = CreateStudioBasePaint;
        ObjectBrowserView.EditSolidColorRequested = layer =>
        {
            if (_viewModel?.Document is Document owner && layer is Layer { Fill: {} fill, IsLocked: false } target)
            {
                EditLayerFill(owner, target, fill);
                return true;
            }
            if (_viewModel?.Document is not Document doc || layer.IsLocked ||
                layer.Shapes.Where(shape=>shape.IsVisible).ToArray() is not [RectangleShape rectangle] ||
                !ShapeEditPolicy.CanEdit(doc,rectangle,ShapeEditingLocks.None) || rectangle.VisualStyle.FillKind!=FillKind.Solid || rectangle.GetWorldBounds()!=doc.PageBounds)
                return false;
            EditSolidLayerColor(doc,rectangle);
            return true;
        };
        ObjectBrowserView.CreateFillLayerRequested = gradient =>
        {
            if (IsFinalArtworkPreview || _viewModel?.Document is not Document document || _objectBrowser == null) return;
            var bottom = 0;
            if (document.Livery?.Paint is {} paint)
            {
                var baseLayer = document.Layers.FirstOrDefault(item => item.Id == paint.Layer);
                if (baseLayer != null) bottom = document.Layers.IndexOf(baseLayer) + 1;
            }
#if ODL_STUDIO_PRODUCT
            if (_studio007 is {} studio && studio.Doc == document)
            {
                var image = studio.Car.Original(document);
                var original = image == null ? null : document.Layers.FirstOrDefault(item => item.Shapes.Contains(image));
                if (original != null) bottom = Math.Max(bottom, document.Layers.IndexOf(original) + 1);
            }
#endif
            var fill = gradient
                ? new LayerFill(ArtworkKind.Linear, [new(0, "#FFFFFFFF"), new(1, "#FF000000")])
                : LayerFill.Solid("#FFFFFFFF");
            using (document.DeferStateChanges())
                _objectBrowser.CreateLayerAt(bottom, fill, gradient ? "Dégradé" : "Couleur unie");
            RedrawShapes();
        };
        ObjectBrowserView.CreateImageLayerRequested = async () =>
        {
            if (IsFinalArtworkPreview || _objectBrowser == null || _viewModel?.Document is not Document document) return;
            var file = await ChooseDocumentFileAsync(FileBrowserPurpose.Import);
            if (file == null || !ReferenceEquals(document, _viewModel?.Document)) return;
            _objectBrowser.CreateLayer();
            await ImportFilesAsync([file]);
        };
        ObjectBrowserView.CreateTextLayerRequested = () =>
        {
            if (IsFinalArtworkPreview || _objectBrowser == null) return;
            _objectBrowser.CreateLayer();
            CreateShape(ShapeType.Text);
        };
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
            ("library","Bibliothèque",LibraryPanel),("agent","Agent IA",AgentDockHost),("colors","Couleurs et palettes",_colorsPanel),
            ("workshop-resources","Ressources de la livrée",CreateWorkshopResourcesPanel()),
            ("finishes","Matériaux et finitions",FinishPanel())
        },startupLayout);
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
        _layoutSaveTimer.Tick+=(_,_)=> { _layoutSaveTimer.Stop();if (_workshops.Active==this) _workspaceLayoutStore.Save(_freeWorkshopLayout ?? DockShell.Layout); };
        DockShell.LayoutChanged+=()=> { _stainedGlassPanel.SuggestionsExpanded=DockShell.Layout.StainedGlassSuggestionsExpanded;_layoutSaveTimer.Stop();_layoutSaveTimer.Start();UpdatePanelMenu();_toolbarDock.Refresh();UpdateToolbarMenu();UpdateShellContext(); };
        Closing+=(_,_)=> { if (_workshops.Active==this) _workspaceLayoutStore.Save(_freeWorkshopLayout ?? DockShell.Layout); };
        Closed+=(_,_)=> { _layoutSaveTimer.Stop();FlushRecentColor();_colorsPanel.Dispose();if(_boundShellProperties!=null){_boundShellProperties.PropertyChanged-=OnShellPropertiesChanged;_boundShellProperties.ColorApplied-=OnShellColorApplied;} };
        TextContextEditors.DataContext=_shapeProperties;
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
        Add("pattern.open",PatternTitle,"duplicate","color",OpenPatterns,()=>_viewModel!=null,()=>DockShell.IsPanelPresented("array"));
        Add("color.eyedropper","Pipette","eyedropper","color",()=>StartColorTool(ColorTool.Eyedropper),CanSampleColor,()=>_colorTool==ColorTool.Eyedropper);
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
        Add("layer.up","Monter le calque actif","up","layer",()=>_objectBrowser?.MoveLayers([_viewModel!.Document.ActiveLayer],true),list:_layerActions);
        Add("layer.down","Descendre le calque actif","down","layer",()=>_objectBrowser?.MoveLayers([_viewModel!.Document.ActiveLayer],false),list:_layerActions);
        UiCommands.Register("workspace.layout.reset",new UiCommand(ResetStartupLayout),"Réinitialiser l’espace de travail","Vue");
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
        SizeChanged+=(_,_)=> { UpdateShellContext();UpdatePanelMenu(); };
    }
    private void OnShellPropertiesChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName==nameof(ShapePropertiesViewModel.DeferredPathLength))CanvasViewport.RefreshContextualInformation();
        if((_propertyUpdateDepth>0||_finishingPropertyUpdate)&&_propertyUpdateKind==PropertyUpdateKind.Translation)return;
        if(!_shellReady || _shellUiRefreshQueued)return;_shellUiRefreshQueued=true;
        Dispatcher.UIThread.Post(()=> { _shellUiRefreshQueued=false;ContextToolBar.Refresh(); },DispatcherPriority.Background);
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
        _syncFinishes?.Invoke();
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
        foreach(var id in new[]{"pattern.open","color.eyedropper","color.gradient.edit","tool.measure","object.flatten","object.bitmap","path.convert","path.nodes.edit","object.group.enter","object.group.exit","path.segment.cubic","path.segment.line","path.node.insert"})
            if(UiCommands.FindCommand(id) is UiCommand colorCommand)colorCommand.RaiseCanExecuteChanged();
        if(!ReferenceEquals(_boundShellProperties,_shapeProperties))
        {
            if(_boundShellProperties!=null){_boundShellProperties.PropertyChanged-=OnShellPropertiesChanged;_boundShellProperties.ColorApplied-=OnShellColorApplied;}
            _boundShellProperties=_shapeProperties;
            BindTextPathProperties();
            if(_boundShellProperties!=null){_boundShellProperties.PropertyChanged+=OnShellPropertiesChanged;_boundShellProperties.ColorApplied+=OnShellColorApplied;}
            TextContextEditors.DataContext=_shapeProperties;_colorsPanel?.SetProperties(_shapeProperties!);
        }
        var selection=_selectionService.GetSelectedShapes();var kind=selection.Count>1?"Sélection multiple":selection.FirstOrDefault() switch { ITextShape=>"Texte",ITypedPathShape=>"Chemin",IGroupShape=>"Groupe",null=>_shellLayerContext?"Calque":"Document",_=>"Forme" };
        if (_rasterContext != null)
        {
#if ODL_STUDIO_3D
            _rasterContext.IsVisible = RasterActive || SurfaceRasterEnabled;
#else
            _rasterContext.IsVisible = RasterActive;
#endif
            _contextFrame?.WrapExtras(_rasterContext.IsVisible);
            ContextExtras.Orientation = _rasterContext.IsVisible ? Avalonia.Layout.Orientation.Vertical : Avalonia.Layout.Orientation.Horizontal;
        }
#if ODL_STUDIO_3D
        ContextToolBar.IsVisible = !(RasterActive || SurfaceRasterEnabled);
#else
        ContextToolBar.IsVisible = !RasterActive;
#endif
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
    }
}
