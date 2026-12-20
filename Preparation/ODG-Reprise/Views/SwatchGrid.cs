// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using Picker=OpenDarkLivery.Candidate.Views.CompactColorPickerControl;
namespace OpenDarkLivery.Candidate.Views;

public sealed partial class ColorsPanelControl
{

    readonly StackPanel _standards=new();
    readonly HashSet<Button> _visibleChips=[];
    int ChipSide=>_prefs.Mode==0?26:40;
    int Columns=>Math.Max(1,(int)((Bounds.Width-75)/(_prefs.Mode==2?188:ChipSide+2)));
    readonly ComboBox _mode=new(){ItemsSource=new[]{"Compact","Standard","Détaillé"},HorizontalAlignment=HorizontalAlignment.Stretch};
    internal void SetMode(int i)=>_mode.SelectedIndex=i;
    Control DisplayModes()
    {
        _mode.SelectedIndex=_prefs.Mode;
        ToolTip.SetTip(_mode,"Présentation des nuances");
        _mode.SelectionChanged+=(_,_)=>Guard(()=>{
            if(_mode.SelectedIndex<0)return;
            _prefs.Mode=_mode.SelectedIndex;_prefs.Save();Reflow();
        });
        int cols=0,samples=0;
        SizeChanged+=(_,_)=>{
            int next=Math.Max(1,(int)((Bounds.Width-65)/150));
            if(cols==Columns&&samples==next)return;
            cols=Columns;samples=next;
            Avalonia.Threading.Dispatcher.UIThread.Post(()=>{if(_attached)Reflow();});
        };
        return _mode;
    }
    void Reflow()
    {
        _recentSignature=_documentSignature=_linkSignature=null;
        FillPalette(_standards,Picker.QuickPalette,true);
        RefreshDocumentColors();Cards();Samples();RefreshWheel();
    }
    Control VirtualRows(int count,int columns,Func<int,Control> make,double limit=260)
    {
        var list=new ListBox{MaxHeight=limit,Padding=new Thickness(0),BorderThickness=new Thickness(0),
            Background=Brushes.Transparent,HorizontalAlignment=HorizontalAlignment.Stretch};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        list.PreparingContainer+=(_,e)=>{
            if(e.Container is ListBoxItem item){
                item.MinHeight=0;item.Padding=new Thickness(0);item.Margin=new Thickness(0);
                item.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            }
        };
        list.ItemTemplate=new FuncDataTemplate<int>((row,_)=>{
            int start=row*columns;
            if(columns==1)return make(start);
            var line=new StackPanel{Orientation=Orientation.Horizontal};
            for(int i=start;i<Math.Min(start+columns,count);i++)line.Children.Add(make(i));
            return line;
        });
        list.ItemsSource=Enumerable.Range(0,(count+columns-1)/columns).ToArray();
        return list;
    }
    Control Description(Button b,string hex,string name)
    {
        if(_prefs.Mode!=2)return b;
        var panel=new DockPanel{Width=184};
        DockPanel.SetDock(b,Dock.Left);panel.Children.Add(b);
        panel.Children.Add(new TextBlock{Margin=new Thickness(4,0),VerticalAlignment=VerticalAlignment.Center,
            Text=(string.IsNullOrWhiteSpace(name)?"Nuance":name)+"\n"+hex+"  α "+VectorColor.Parse(hex).A,
            TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12});
        return panel;
    }
    void Highlight()
    {
        foreach(var b in _visibleChips)MarkChip(b);
    }
    void MarkChip(Button b)
    {
        bool active=(string?)b.Tag==Ink;
        b.BorderBrush=active?Brushes.Gold:Brushes.Gray;
        b.BorderThickness=new Thickness(active?3:1);
    }
    void DecorateChip(Button b,string hex)
    {
        b.Tag=hex;b.Width=b.Height=ChipSide;
        b.AttachedToVisualTree+=(_,_)=>{_visibleChips.Add(b);MarkChip(b);};
        b.DetachedFromVisualTree+=(_,_)=>_visibleChips.Remove(b);
        var menu=b.ContextMenu=new ContextMenu();
        void Item(string text,Action action){
            var option=new MenuItem{Header=text};option.Click+=(_,_)=>Guard(action);menu.Items.Add(option);
        }
        Item("Appliquer la couleur",()=>ApplyPaletteColor(hex));
        Item("Appliquer comme couleur liée",()=>MakeLinks([hex],true));
        Item("Créer une couleur liée",()=>MakeLinks([hex]));
        Item("Ajouter à une palette personnelle",()=>Append([hex]));
    }
    sealed record DragShade(string Palette,Guid Id);
    static readonly DataFormat<DragShade> ShadeFormat=DataFormat.CreateInProcessFormat<DragShade>("odl-shade");
    void EnableDrag(Button b,ColorPalette row,int i)
    {
        PointerPressedEventArgs? press=null;Avalonia.Point origin=default;
        b.AddHandler(PointerPressedEvent,(_,e)=>{
            if(e.GetCurrentPoint(b).Properties.IsLeftButtonPressed){press=e;origin=e.GetPosition(b);}
        },Avalonia.Interactivity.RoutingStrategies.Tunnel);
        b.AddHandler(PointerReleasedEvent,(_,_)=>press=null,Avalonia.Interactivity.RoutingStrategies.Tunnel);
        b.AddHandler(PointerMovedEvent,async (_,e)=>{
            if(press is not {} start||!e.GetCurrentPoint(b).Properties.IsLeftButtonPressed||((Vector)(e.GetPosition(b)-origin)).Length<5)return;
            press=null;
            var item=new DataTransferItem();item.Set(ShadeFormat,new DragShade(row.Id,row.ShadeIds[i]));
            var data=new DataTransfer();data.Add(item);
            try{await DragDrop.DoDragDropAsync(start,data,DragDropEffects.Move);}
            catch(Exception ex){_message.Text=ex.Message;}
        },Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(b,true);
        DragDrop.AddDragOverHandler(b,(_,e)=>{
            if(e.DataTransfer.TryGetValue(ShadeFormat)?.Palette!=row.Id)return;
            e.Handled=true;e.DragEffects=DragDropEffects.Move;
            if(b.FindAncestorOfType<ScrollViewer>() is {} scroll){
                double y=e.GetPosition(scroll).Y;
                if(y<28)scroll.LineUp();else if(y>scroll.Bounds.Height-28)scroll.LineDown();
            }
        });
        DragDrop.AddDropHandler(b,(_,e)=>{
            if(e.DataTransfer.TryGetValue(ShadeFormat) is not {} source||source.Palette!=row.Id)return;
            e.Handled=true;
            int from=Array.IndexOf(row.ShadeIds,source.Id);
            if(from>=0)Guard(()=>MoveShade(from,i));
        });
    }
}
