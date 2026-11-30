// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Internal docking host. Panel controls remain the same instances when reparented.</summary>
public sealed class DockWorkspace : Grid
{
    private readonly Dictionary<string,(string Title,Control View)> _panels=new();
    private readonly Dictionary<string,(string TitleKey,string HintKey)> _panelTitleResources=new();
    private readonly Dictionary<DockSide,TabControl> _tabs=new();
    private readonly Dictionary<DockSide,Border> _zones=new();
    private readonly ContentControl _document=new();
    private readonly TextBlock _dragHint=new() { Text="Déposer à gauche, à droite ou en bas",Margin=new Thickness(12),IsVisible=false,IsHitTestVisible=false };
    private bool _building;
    private DockSide? _compactSide;
    private string? _dragId;
    private Point _dragStart;
    private readonly Dictionary<DockSide,GridSplitter> _splitters=new();
    private readonly HashSet<DockSide> _hiddenSides=new();
    private readonly HashSet<string> _unavailablePanels=new() { "work" };
    private readonly HashSet<string> _fixedPanels = new();
    private (ContentControl Objects, ContentControl Properties)? _studioPanels;
    private readonly List<(DockSide Side,DockSide Target,Button Button)> _dockButtons=new();
    public bool IsPanelAvailable(string id)=>!_unavailablePanels.Contains(id) && !_fixedPanels.Contains(id);
    public void SetStudioPanels(ContentControl? objects, ContentControl? properties)
    {
        if (_studioPanels is { } previous)
        {
            previous.Objects.Content = null;
            previous.Properties.Content = null;
        }
        _fixedPanels.Clear();
        _studioPanels = null;
        if (objects != null && properties != null)
        {
            _fixedPanels.UnionWith(["objects", "properties"]);
            _studioPanels = (objects, properties);
        }
        Rebuild();
        if (_studioPanels is { } hosts)
        {
            hosts.Objects.Content = _panels["objects"].View;
            hosts.Properties.Content = _panels["properties"].View;
        }
        LayoutChanged?.Invoke();
    }
    public void SetPanelAvailable(string id,bool available)
    { if(available)_unavailablePanels.Remove(id);else _unavailablePanels.Add(id);Rebuild();LayoutChanged?.Invoke(); }
    public IReadOnlyList<DockSide> HiddenSides=>_hiddenSides.Order().ToArray();
    public bool CanToggleSide(DockSide side)=>Layout.Panels.Any(p=>p.Dock==side&&_panels.ContainsKey(p.Id)&&IsPanelAvailable(p.Id));
    public bool IsSidePresented(DockSide side)=>_zones[side].IsVisible&&Layout.Panels.Any(p=>p.Dock==side&&p.Visible&&_panels.ContainsKey(p.Id)&&IsPanelAvailable(p.Id));
    public void SetHiddenSides(IEnumerable<DockSide> sides)
    { _hiddenSides.Clear();foreach(var side in sides.Where(s=>Enum.IsDefined(s)))_hiddenSides.Add(side);ArrangeWorkspace(); }
    public void ToggleSide(DockSide side)
    {
        if(!CanToggleSide(side))return;
        if(IsSidePresented(side))_hiddenSides.Add(side);
        else
        {
            _hiddenSides.Remove(side);_compactSide=side;
            var candidates=Layout.Panels.Where(p=>p.Dock==side&&_panels.ContainsKey(p.Id)&&IsPanelAvailable(p.Id)).OrderBy(p=>p.Order).ToArray();
            if(!candidates.Any(p=>p.Visible))
                Layout.Show(candidates.FirstOrDefault(p=>p.Id==Layout.Active.GetValueOrDefault(side))?.Id??candidates[0].Id,true);
        }
        Rebuild();LayoutChanged?.Invoke();
    }
    public WorkspaceLayout Layout { get; private set; }=WorkspaceLayout.Default();
    public event Action? LayoutChanged;
    public event Action<string>? PanelActivated;
    public event Action<string,DockSide,DockSide>? PanelMoving;
    public WorkspaceAllocation Allocation { get; private set; }
    public IReadOnlyDictionary<string,(string Title,Control View)> Panels=>_panels;
    public static string PanelIcon(string id)=>id switch
    {
        "objects"=>"layers","properties"=>"settings","shapes"=>"shapes",
        "vitrail"=>"stained-glass","array"=>"repeat","creations"=>"creations","image"=>"image",
        "colors"=>"palette","library"=>"library",
        "agent"=>"agent-ai","work" or "workshop-tools"=>"tools","workshop-resources"=>"image",_=>"panels"
    };
    private static string? PanelTitleResource(string id)=>id switch
    {
        "objects"=>"Dock.Objects","properties"=>"Properties.Title","shapes"=>"Dock.Shapes",
        "vitrail"=>"Dock.StainedGlass","array"=>"DynamicArray.Title","creations"=>"Creations.Title","image"=>"Image.Title",
        "colors"=>"Dock.Colors","library"=>"Dock.Library",
        "agent"=>"Agent.Title","work"=>"Work.Title",_=>null
    };
    public bool IsPanelPresented(string id)
    {
        if (_fixedPanels.Contains(id)) return true;
        var panel=Layout.Panels.Single(p=>p.Id==id);
        return IsPanelAvailable(id) && panel.Visible && _zones[panel.Dock].IsVisible && ActiveId(panel.Dock)==id;
    }
    public DockWorkspace()
    {
        ClipToBounds=true; ColumnDefinitions=new ColumnDefinitions("Auto,4,*,4,Auto"); RowDefinitions=new RowDefinitions("*,4,Auto");
        SetColumn(_document,2);Children.Add(_document);
        foreach(var side in Enum.GetValues<DockSide>())
        {
            var tabs=new TabControl { Padding=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch };
            tabs.Classes.Add("od-dock-tabs");
            var actions=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=2 };
            foreach(var target in Enum.GetValues<DockSide>())
            {
                var button=OpenDarkIcons.Button("dock-"+target.ToString().ToLowerInvariant(),"Ancrer "+SideTitle(target)); button.Classes.Add("od-small");
                button.Classes.Add("od-navigation");
                button.Click+=(_,_)=> { if(ActiveId(side) is { } id) MovePanel(id,target); };actions.Children.Add(button);
                _dockButtons.Add((side,target,button));
            }
            foreach(var delta in new[]{-1,1})
            {
                var button=OpenDarkIcons.Button(delta<0?"left":"right",delta<0?"Onglet précédent : déplacer":"Onglet suivant : déplacer");button.Classes.Add("od-small");
                button.Classes.Add("od-navigation");
                button.Click+=(_,_)=> { if(ActiveId(side) is { } id) ReorderPanel(id,delta); };actions.Children.Add(button);
            }
            var hide=OpenDarkIcons.Button("close","Masquer le panneau actif");hide.Classes.Add("od-small");
            hide.Classes.Add("od-navigation");
            hide.Click+=(_,_)=> { if(ActiveId(side) is { } id) ShowPanel(id,false); };actions.Children.Add(hide);
            var content=new Grid { RowDefinitions=new RowDefinitions("Auto,*") };content.Children.Add(actions);SetRow(tabs,1);content.Children.Add(tabs);
            var border=new Border { Child=content,ClipToBounds=true };border.Classes.Add("od-surface");border.Classes.Add("od-structure");border.Classes.Add("od-dock-surface");
            _tabs[side]=tabs;_zones[side]=border;Children.Add(border);
            if(side==DockSide.Left)SetColumn(border,0);
            else if(side==DockSide.Right)SetColumn(border,4);
            else {SetColumn(border,0);SetColumnSpan(border,5);SetRow(border,2);}
            tabs.SelectionChanged+=(_,e)=>
            {
                if(_building || e.Source!=tabs || ActiveId(side) is not { } id) return;
                Layout.Active[side]=id;PanelActivated?.Invoke(id);LayoutChanged?.Invoke();
            };

        }
        _dragHint.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("AccentBrush"));SetColumn(_dragHint,2);_dragHint.VerticalAlignment=VerticalAlignment.Top;Children.Add(_dragHint);
        SizeChanged+=(_,_)=>ArrangeWorkspace();
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        App.LanguageChanged-=RefreshPanelTitles;App.LanguageChanged+=RefreshPanelTitles;
        if (_splitters.Count != 0) return;
        foreach (var side in Enum.GetValues<DockSide>())
        {
            var splitter=new GridSplitter { ResizeDirection=side==DockSide.Bottom?GridResizeDirection.Rows:GridResizeDirection.Columns,ResizeBehavior=GridResizeBehavior.PreviousAndNext,MinWidth=0,MinHeight=0 };
            if(side==DockSide.Bottom){SetRow(splitter,1);SetColumnSpan(splitter,5);splitter.HorizontalAlignment=HorizontalAlignment.Stretch;}
            else {SetColumn(splitter,side==DockSide.Left?1:3);splitter.VerticalAlignment=VerticalAlignment.Stretch;}
            void SaveDimensions()
            {
                if(ColumnDefinitions[0].ActualWidth>0)Layout.LeftWidth=ColumnDefinitions[0].ActualWidth;
                if(ColumnDefinitions[4].ActualWidth>0)Layout.RightWidth=ColumnDefinitions[4].ActualWidth;
                if(RowDefinitions[2].ActualHeight>0)Layout.BottomHeight=RowDefinitions[2].ActualHeight;
                Layout=Layout.Normalize();ArrangeWorkspace();LayoutChanged?.Invoke();
            }
            // Thumb handles PointerReleased itself; observe handled releases as well.
            splitter.AddHandler(PointerReleasedEvent,(_,_)=>SaveDimensions(),RoutingStrategies.Bubble,handledEventsToo:true);
            splitter.AddHandler(KeyUpEvent,(_,args)=>
            {
                if(args.Key is Key.Left or Key.Right or Key.Up or Key.Down)SaveDimensions();
            },RoutingStrategies.Bubble,handledEventsToo:true);
            _splitters[side]=splitter;Children.Add(splitter);
        }
        ArrangeWorkspace();
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {App.LanguageChanged-=RefreshPanelTitles;base.OnDetachedFromVisualTree(e);}
    private void RefreshPanelTitles()
    {
        foreach(var (id,resources) in _panelTitleResources)
            if(_panels.TryGetValue(id,out var panel))_panels[id]=(WindowUx.Text(resources.TitleKey),panel.View);
        Rebuild();LayoutChanged?.Invoke();
    }
    public static string SideTitle(DockSide side)=>side switch { DockSide.Left=>"à gauche",DockSide.Right=>"à droite",_=>"en bas" };
    public void Initialize(Control document,IEnumerable<(string Id,string Title,Control View)> panels,WorkspaceLayout layout)
    {
        _document.Content=document;
        foreach(var panel in panels)
        {
            _panels.Add(panel.Id,(panel.Title,panel.View));
            if(PanelTitleResource(panel.Id) is { } key)_panelTitleResources[panel.Id]=(key,key);
        }
        Layout=layout.Normalize();Rebuild();
    }
    public void Restore(WorkspaceLayout layout) { Layout=layout.Normalize();_hiddenSides.Clear();_compactSide=null;Rebuild();LayoutChanged?.Invoke(); }
    public void AddPanel(string id,string title,Control view)
    {
        _panels.Add(id,(title,view));
        if(PanelTitleResource(id) is { } key)_panelTitleResources[id]=(key,key);
        Rebuild();
    }
    public void LocalizePanelTitle(string id,string titleKey,string hintKey)
    {
        var panel=_panels[id];
        _panels[id]=(WindowUx.Text(titleKey),panel.View);
        _panelTitleResources[id]=(titleKey,hintKey);
        Rebuild();
    }
    public void ShowPanel(string id,bool visible=true) { if(_fixedPanels.Contains(id)||visible&&!IsPanelAvailable(id))return;Layout.Show(id,visible);_compactSide=visible?Layout.Panels.Single(p=>p.Id==id).Dock:null;if(visible)_hiddenSides.Remove(_compactSide!.Value);Rebuild();LayoutChanged?.Invoke(); }
    public void MovePanel(string id,DockSide side) { if(id=="work"&&side==DockSide.Bottom)return;PanelMoving?.Invoke(id,Layout.Panels.Single(p=>p.Id==id).Dock,side);Layout.Move(id,side);_hiddenSides.Remove(side);_compactSide=side;Rebuild();LayoutChanged?.Invoke(); }
    public void ReorderPanel(string id,int delta)
    {
        var panel=Layout.Panels.Single(p=>p.Id==id);var siblings=Layout.Panels.Where(p=>p.Dock==panel.Dock).OrderBy(p=>p.Order).ToList();
        var visible=siblings.Where(p=>p.Visible).ToList();var current=visible.FindIndex(p=>p.Id==id);
        if(current<0)return;var target=Math.Clamp(current+delta,0,visible.Count-1);if(target==current)return;
        var others=siblings.Where(p=>p.Id!=id).ToList();var index=others.FindIndex(p=>p.Id==visible[target].Id)+(delta>0?1:0);
        Layout.Move(id,panel.Dock,index);Rebuild();LayoutChanged?.Invoke();
    }
    private string? ActiveId(DockSide side)=>(_tabs[side].SelectedItem as TabItem)?.Tag as string;
    private void Rebuild()
    {
        _building=true;
        try
        {
            // Detach all content before giving any control a new logical parent.
            foreach(var tabs in _tabs.Values) {foreach(var tab in tabs.Items.OfType<TabItem>())tab.Content=null;tabs.Items.Clear();}
            foreach(var side in Enum.GetValues<DockSide>())
            {
                foreach(var state in Layout.Panels.Where(p=>p.Dock==side && p.Visible).OrderBy(p=>p.Order))
                {
                    if(!_panels.TryGetValue(state.Id,out var panel)||!IsPanelAvailable(state.Id))continue;
                    Control header=state.Id=="work"?WindowUx.Label("Work.Title"):new OpenDarkIcon{Key=PanelIcon(state.Id),Width=20,Height=20};
                    ToolTip.SetTip(header,panel.Title);
                    if(_panelTitleResources.TryGetValue(state.Id,out var resources))
                    {
                        header.Bind(ToolTip.TipProperty,new DynamicResourceExtension(resources.TitleKey));
                    }
                    header.PointerPressed+=(_,e)=> { if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)return;_dragId=state.Id;_dragStart=e.GetPosition(this);e.Pointer.Capture(header); };
                    header.PointerMoved+=(_,e)=> { var p=e.GetPosition(this);if(_dragId==state.Id && Math.Abs(p.X-_dragStart.X)+Math.Abs(p.Y-_dragStart.Y)>10)_dragHint.IsVisible=true; };
                    header.PointerReleased+=(_,e)=>
                    {
                        var move=_dragId==state.Id && _dragHint.IsVisible;_dragId=null;_dragHint.IsVisible=false;e.Pointer.Capture(null);
                        if(!move)return;var p=e.GetPosition(this);var dock=state.Id!="work"&&p.Y>Bounds.Height*.65?DockSide.Bottom:p.X<Bounds.Width*.5?DockSide.Left:DockSide.Right;
                        MovePanel(state.Id,dock);e.Handled=true;
                    };
                    var tab=new TabItem { Header=header,Tag=state.Id,Content=panel.View };tab.Classes.Add("od-tab");if(state.Id!="work")tab.Classes.Add("od-icon-tab");
                    AutomationProperties.SetName(tab,panel.Title);ToolTip.SetTip(tab,panel.Title);
                    if(_panelTitleResources.TryGetValue(state.Id,out var labels))
                    {
                        tab.Bind(AutomationProperties.NameProperty,new DynamicResourceExtension(labels.TitleKey));
                        tab.Bind(ToolTip.TipProperty,new DynamicResourceExtension(labels.TitleKey));
                    }
                    _tabs[side].Items.Add(tab);
                    if(Layout.Active.GetValueOrDefault(side)==state.Id)_tabs[side].SelectedItem=tab;
                }
                if(_tabs[side].SelectedItem==null && _tabs[side].Items.Count>0)_tabs[side].SelectedIndex=0;
                if(ActiveId(side) is { } active)Layout.Active[side]=active;
            }
        }
        finally { _building=false; }
        foreach(var item in _dockButtons)item.Button.IsEnabled=ActiveId(item.Side)!="work"||item.Target!=DockSide.Bottom;
        ArrangeWorkspace();
    }
    private void ArrangeWorkspace()
    {
        if(Bounds.Width<=0 || Bounds.Height<=0)return;
        var allocationLayout=Layout;
        if(_hiddenSides.Count>0||_unavailablePanels.Count>0)
        {
            allocationLayout=Layout.Normalize();
            allocationLayout.Panels=allocationLayout.Panels.Select(p=>_hiddenSides.Contains(p.Dock)||!IsPanelAvailable(p.Id)?p with{Visible=false}:p).ToList();
        }
        Allocation=WorkspaceAllocation.Calculate(Math.Max(0,Bounds.Width-8),Math.Max(0,Bounds.Height-4),allocationLayout,_compactSide);
        // Keep the canvas budget even while a splitter is being dragged.
        var sideBudget=Math.Max(0,Bounds.Width-8)*.38;
        ColumnDefinitions[0].MaxWidth=Math.Min(420,Math.Max(0,sideBudget-Allocation.Right));
        ColumnDefinitions[4].MaxWidth=Math.Min(460,Math.Max(0,sideBudget-Allocation.Left));
        RowDefinitions[2].MaxHeight=Math.Min(360,Bounds.Height*.32);
        ColumnDefinitions[0].Width=new GridLength(Allocation.Left);ColumnDefinitions[4].Width=new GridLength(Allocation.Right);RowDefinitions[2].Height=new GridLength(Allocation.Bottom);
        foreach(var side in Enum.GetValues<DockSide>())
        {
            var visible=(side==DockSide.Left?Allocation.Left:side==DockSide.Right?Allocation.Right:Allocation.Bottom)>0;
            _zones[side].IsVisible=visible;if(_splitters.TryGetValue(side,out var splitter))splitter.IsVisible=visible;
        }
        ColumnDefinitions[1].Width=new GridLength(Allocation.Left>0?4:0);ColumnDefinitions[3].Width=new GridLength(Allocation.Right>0?4:0);RowDefinitions[1].Height=new GridLength(Allocation.Bottom>0?4:0);
    }
}
