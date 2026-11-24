// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Layout;

namespace OpenDarkLivery.Candidate.Views;

public sealed record ShellAction(string Id,string Label,string Icon,string Group,ICommand Command,Func<bool>? Selected=null);
public static class ToolbarOverflow
{
    public static int VisibleCount(double width,int count)=>Math.Clamp((int)Math.Floor(Math.Max(0,width-40)/38),0,count);
}
public sealed class ResponsiveToolBar : Grid
{
    private readonly StackPanel _items=new() { Orientation=Orientation.Horizontal,Spacing=4 };
    private readonly Button _overflow=OpenDarkIcons.Button("more","Autres actions");
    private ShellAction[] _actions=Array.Empty<ShellAction>();
    private readonly List<(ShellAction Action,Button Button)> _buttons=new();
    private int _visible=-1;
    public Orientation Orientation { get; private set; } = Orientation.Horizontal;
    public void SetOrientation(Orientation orientation)
    {
        if(Orientation==orientation)return;
        Orientation=orientation;_items.Orientation=orientation;
        ColumnDefinitions=new ColumnDefinitions(orientation==Orientation.Vertical?"*":"*,Auto");
        RowDefinitions=new RowDefinitions(orientation==Orientation.Vertical?"*,Auto":"*");
        SetColumn(_overflow,orientation==Orientation.Vertical?0:1);SetRow(_overflow,orientation==Orientation.Vertical?1:0);
        _visible=-1;Reflow();
    }
    public ResponsiveToolBar()
    {
        _overflow.Classes.Add("od-navigation");
        ColumnDefinitions=new ColumnDefinitions("*,Auto");Children.Add(_items);SetColumn(_overflow,1);Children.Add(_overflow);ClipToBounds=true;
        SizeChanged+=(_,_)=>Reflow();
    }
    public void SetActions(IEnumerable<ShellAction> actions)
    {
        var next=actions.ToArray();
        if(_actions.Select(a=>a.Id).SequenceEqual(next.Select(a=>a.Id))) { Refresh();return; }
        _actions=next;_visible=-1;Reflow();
    }
    public void Refresh()
    {
        using var hierarchy = new OpenDarkLivery.Candidate.Core.DocumentHierarchyReadScope();
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("Toolbar.Refresh");
        foreach(var (action,button) in _buttons)
        {
            button.IsEnabled=action.Command.CanExecute(null);
            button.Classes.Set("selected",action.Selected?.Invoke()==true);
        }
    }
    internal void RefreshCommand(System.Windows.Input.ICommand command)
    {
        // A local palette change must not reevaluate every dense-selection
        // command in this toolbar. Keep this command's explicit state current.
        foreach(var (action,button) in _buttons)
            if(ReferenceEquals(action.Command,command))
            {
                button.IsEnabled=command.CanExecute(null);
                button.Classes.Set("selected",action.Selected?.Invoke()==true);
            }
    }
    private static string Family(ShellAction action) => action.Group switch
    {
        "creation" => "creation",
        "selection" or "color" or "measure" or "text" or "node" or "path" or "boolean" => "editing",
        "transform" => "transform",
        "order" or "align" or "distribution" or "layer" => "organization",
        "view" => "interface",
        _ => action.Group.Split('.')[0]
    };
    private void Reflow()
    {
        var available=Math.Max(0,(Orientation==Orientation.Vertical?Bounds.Height:Bounds.Width)-40);
        var count=0;
        for(var i=0;i<_actions.Length;i++)
        {
            var extent=Orientation==Orientation.Horizontal && _actions[i].Id.StartsWith("vitrail.",StringComparison.Ordinal)?100:32;
            var gap=i>0?4:0;
            var separator=i>0 && Family(_actions[i])!=Family(_actions[i-1])?8:0;
            if(available<extent+gap+separator)break;
            available-=extent+gap+separator;count++;
        }
        if(count==_visible) { Refresh();return; }
        _visible=count;_items.Children.Clear();_buttons.Clear();
        for(var i=0;i<count;i++)
        {
            var action=_actions[i];var button=OpenDarkIcons.Button(action.Icon,action.Label,action.Command);
            if(action.Id is "path.smartCut" or "path.smartCut.Shape")
            {
                button.Bind(ToolTip.TipProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(action.Id=="path.smartCut" ? "SmartCut.Scissors" : "SmartCut.ShapeHint"));
                button.Bind(AutomationProperties.NameProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(action.Id=="path.smartCut" ? "SmartCut.Scissors" : "SmartCut.Shape"));
            }
            if(action.Id=="path.nodes.edit")
            {
                button.Bind(ToolTip.TipProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Path.EditNodes"));
                button.Bind(AutomationProperties.NameProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Path.EditNodes"));
            }
            if(action.Id=="image.vectorize")
            {
                button.Bind(ToolTip.TipProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Vectorize.Hint"));
                button.Bind(AutomationProperties.NameProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Vectorize.Title"));
            }
            if(Orientation==Orientation.Horizontal && action.Id.StartsWith("vitrail.",StringComparison.Ordinal))
            {button.Width=100;button.Content=action.Label;}
            if(action.Id=="workspace.panels")button.Classes.Add("od-navigation");
            if(i>0 && Family(action)!=Family(_actions[i-1]))
            {
                var separator=new Border { IsHitTestVisible=false };
                separator.Classes.Add("od-toolbar-separator");
                if(Orientation==Orientation.Vertical){separator.Height=1;separator.Margin=new Avalonia.Thickness(6,1,6,2);}
                else {separator.Width=1;separator.Margin=new Avalonia.Thickness(1,6,2,6);}
                _items.Children.Add(separator);
            }
            _buttons.Add((action,button));_items.Children.Add(button);
        }
        var flyout=new MenuFlyout();
        foreach(var action in _actions.Skip(count))
        {
            var item=new MenuItem { Header=action.Label,Icon=new OpenDarkIcon { Key=action.Icon },Command=action.Command };
            if(action.Id is "path.smartCut" or "path.smartCut.Shape")item.Bind(MenuItem.HeaderProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(action.Id=="path.smartCut" ? "SmartCut.Scissors" : "SmartCut.Shape"));
            if(action.Id=="path.nodes.edit")item.Bind(MenuItem.HeaderProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Path.EditNodes"));
            if(action.Id=="image.vectorize")item.Bind(MenuItem.HeaderProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Vectorize.Title"));
            if(action.Id=="workspace.panels")item.Classes.Add("od-navigation");
            flyout.Items.Add(item);
        }
        _overflow.Flyout=flyout;_overflow.IsVisible=count<_actions.Length;Refresh();
    }
}
