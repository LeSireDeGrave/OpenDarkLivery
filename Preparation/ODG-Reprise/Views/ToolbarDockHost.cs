// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Four bounded bands around one unchanged content instance.</summary>
public sealed class ToolbarDockHost : Grid
{
    private readonly Dictionary<ToolbarDock,StackPanel> _bands=new();
    public ToolbarDockHost()
    {
        ColumnDefinitions=new("Auto,*,Auto");RowDefinitions=new("Auto,*,Auto");
        foreach(var side in Enum.GetValues<ToolbarDock>())
        {
            var vertical=side is ToolbarDock.Left or ToolbarDock.Right;
            var band=new StackPanel { Orientation=vertical?Orientation.Horizontal:Orientation.Vertical };
            SetColumn(band,side==ToolbarDock.Right?2:0);SetRow(band,side==ToolbarDock.Bottom?2:vertical?1:0);
            if(!vertical)SetColumnSpan(band,3);
            _bands.Add(side,band);Children.Add(band);
        }
    }
    public void SetContent(Control content) { SetColumn(content,1);SetRow(content,1);Children.Add(content); }
    public void ClearBars() { foreach(var band in _bands.Values)band.Children.Clear(); }
    public void AddBar(ToolbarFrame frame,ToolbarDock dock)=>_bands[dock].Children.Add(frame);
}

public sealed class ToolbarFrame : Grid
{
    public ResponsiveToolBar Toolbar { get; }
    public Button DockButton { get; }
    public Control? Extras { get; }
    public bool IsVertical { get; private set; }
    private bool _wrapExtras;
    private bool _configured, _configuredWrap;
    private readonly ScrollViewer? _extrasScroller;
    internal event Action<bool>? ExtrasOrientationChanged;
    public ToolbarFrame(string title,ResponsiveToolBar toolbar,Control? extras=null)
    {
        Toolbar=toolbar;Extras=extras;ClipToBounds=true;Margin=new Thickness(2);
        ColumnDefinitions = new("Auto,*,Auto");
        RowDefinitions = new("*,0,0");
        DockButton=OpenDarkIcons.Button("dock-top","Disposition de la barre "+title);
        DockButton.Classes.Add("od-navigation");
        Children.Add(DockButton);Children.Add(toolbar);
        if (extras != null)
        {
            _extrasScroller = new ScrollViewer
            {
                Content = extras,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            Children.Add(_extrasScroller);
        }
        SetOrientation(false);
    }
    public void SetOrientation(bool vertical)
    {
        if (_configured && IsVertical == vertical && _configuredWrap == _wrapExtras) return;
        _configured = true;
        _configuredWrap = _wrapExtras;
        IsVertical = vertical;
        Width = vertical ? _wrapExtras ? 244 : 36 : double.NaN;
        Height = vertical || _wrapExtras ? double.NaN : 36;
        // Keep the cells stable when a tool or orientation changes during a layout pass.
        var collapsed = new GridLength(0);
        ColumnDefinitions[0].Width = vertical ? GridLength.Star : GridLength.Auto;
        ColumnDefinitions[1].Width = vertical ? collapsed : GridLength.Star;
        ColumnDefinitions[2].Width = vertical || _wrapExtras ? collapsed : GridLength.Auto;
        RowDefinitions[0].Height = vertical ? GridLength.Auto : GridLength.Star;
        RowDefinitions[1].Height = vertical && !_wrapExtras ? GridLength.Star : collapsed;
        RowDefinitions[2].Height = vertical && _wrapExtras ? GridLength.Star : collapsed;
        SetColumn(Toolbar,vertical?0:1);SetRow(Toolbar,vertical?1:0);
        if (_extrasScroller != null)
        {
            SetColumn(_extrasScroller, vertical ? 0 : _wrapExtras ? 1 : 2);
            SetRow(_extrasScroller, vertical ? 2 : 0);
            _extrasScroller.IsVisible = !vertical || _wrapExtras;
            _extrasScroller.MaxHeight = _wrapExtras && !vertical ? 132 : double.PositiveInfinity;
            _extrasScroller.VerticalScrollBarVisibility = _wrapExtras ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        }
        DockButton.HorizontalAlignment = vertical && _wrapExtras ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        DockButton.VerticalAlignment = _wrapExtras ? VerticalAlignment.Top : VerticalAlignment.Center;
        Toolbar.SetOrientation(vertical?Orientation.Vertical:Orientation.Horizontal);
        ExtrasOrientationChanged?.Invoke(vertical && _wrapExtras);
    }

    internal void WrapExtras(bool wrap)
    {
        if (_wrapExtras == wrap) return;
        _wrapExtras = wrap;
        SetOrientation(IsVertical);
    }
}

/// <summary>Reparents only toolbars, never the document or its shapes.</summary>
public sealed class ToolbarDockController
{
    private readonly ToolbarDockHost _outer, _inner;
    private readonly IReadOnlyDictionary<string,ToolbarFrame> _frames;
    private readonly Func<WorkspaceLayout> _layout;
    public event Action? Changed;
    public ToolbarDockController(ToolbarDockHost outer,ToolbarDockHost inner,IReadOnlyDictionary<string,ToolbarFrame> frames,Func<WorkspaceLayout> layout)
    { _outer=outer;_inner=inner;_frames=frames;_layout=layout;Refresh(); }
    public void Update(string id,ToolbarDock? dock=null,bool? visible=null,bool? inside=null,int delta=0)
    {
        var states=_layout().Toolbars;var index=states.FindIndex(t=>t.Id==id);var state=states[index];
        state=state with { Dock=dock??state.Dock,Visible=visible??state.Visible,InsidePanels=inside??state.InsidePanels };
        states[index]=state;
        if(delta!=0)
        {
            var siblings=states.Where(t=>t.Dock==state.Dock && t.Visible && (!t.IsVertical || t.InsidePanels==state.InsidePanels)).OrderBy(t=>t.Order).ToList();
            var current=siblings.FindIndex(t=>t.Id==id);
            if(current>=0)
            {
                siblings.RemoveAt(current);siblings.Insert(Math.Clamp(current+delta,0,siblings.Count),state);
                for(var i=0;i<siblings.Count;i++)states[states.FindIndex(t=>t.Id==siblings[i].Id)]=siblings[i] with { Order=i };
            }
        }
        Refresh();Changed?.Invoke();
    }
    public void Refresh()
    {
        _outer.ClearBars();_inner.ClearBars();
        foreach(var state in _layout().Toolbars.OrderBy(t=>t.Order))
        {
            if(!_frames.TryGetValue(state.Id,out var frame))continue;
            frame.SetOrientation(state.IsVertical);frame.DockButton.Flyout=CreateMenu(state.Id);
            if(state.Visible)(state.IsVertical && state.InsidePanels?_inner:_outer).AddBar(frame,state.Dock);
        }
    }
    public MenuFlyout CreateMenu(string id)
    {
        var flyout=new MenuFlyout();foreach(var item in MenuItems(id))flyout.Items.Add(item);return flyout;
    }
    public IEnumerable<MenuItem> MenuItems(string id)
    {
        var state=_layout().Toolbars.Single(t=>t.Id==id);
        foreach(var side in Enum.GetValues<ToolbarDock>())
        {
            var item=new MenuItem { Header=side switch { ToolbarDock.Top=>"En haut",ToolbarDock.Bottom=>"En bas",ToolbarDock.Left=>"À gauche",_=>"À droite" },ToggleType=MenuItemToggleType.Radio,IsChecked=state.Dock==side,Icon=new OpenDarkIcon { Key="dock-"+side.ToString().ToLowerInvariant() } };
            item.Classes.Add("od-navigation");item.Click+=(_,_)=>Update(id,dock:side,visible:true);yield return item;
        }
        var inside=new MenuItem { Header="Entre les panneaux et le canvas",ToggleType=MenuItemToggleType.CheckBox,IsChecked=state.InsidePanels,IsEnabled=state.IsVertical };
        inside.Classes.Add("od-navigation");inside.Click+=(_,_)=>Update(id,inside:!state.InsidePanels);yield return inside;
        foreach(var delta in new[]{-1,1})
        { var item=new MenuItem { Header=delta<0?"Placer avant l’autre barre":"Placer après l’autre barre" };item.Classes.Add("od-navigation");item.Click+=(_,_)=>Update(id,delta:delta);yield return item; }
        var visible=new MenuItem { Header="Visible",ToggleType=MenuItemToggleType.CheckBox,IsChecked=state.Visible };
        visible.Classes.Add("od-navigation");visible.Click+=(_,_)=>Update(id,visible:!state.Visible);yield return visible;
    }
}
