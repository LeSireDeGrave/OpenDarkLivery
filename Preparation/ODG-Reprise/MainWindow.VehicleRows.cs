// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    // Keep an array of metadata. Only rows near the viewport own controls and thumbnails.
    private sealed class VehicleRows : ListBox
    {
        protected override Type StyleKeyOverride=>typeof(ListBox);
        internal Func<WorkshopVehicle,ToggleButton> CreateCard {private get;set;}=null!;
        private WorkshopVehicle[] cars=[];
        private int columns=5;
        private int first;
        private bool invalid;

        internal VehicleRows()
        {
            MaxHeight=460;
            ItemsPanel=new FuncTemplate<Panel?>(()=>new VirtualizingStackPanel());
            ItemTemplate=new FuncDataTemplate<WorkshopVehicle[]>((items,_)=>
            {
                if(items==null)return null;
                var row=new Grid{ColumnDefinitions=new(string.Join(',',Enumerable.Repeat("*",columns)))};
                for(int i=0;i<items.Length;i++)
                {
                    var button=CreateCard(items[i]);
                    button.Tag=items[i];
                    button.HorizontalAlignment=HorizontalAlignment.Stretch;
                    button.KeyDown+=Navigate;
                    Grid.SetColumn(button,i);
                    row.Children.Add(button);
                }
                return row;
            });
            SizeChanged+=(_,args)=>
            {
                var n=Math.Clamp((int)((args.NewSize.Width-32)/265),1,9);
                if(n==columns || args.NewSize.Width<=0)return;
                columns=n;
                ItemsSource=cars.Chunk(columns).ToArray();
            };
        }

        internal void InvalidateCars()=>invalid=true;
        internal void ShowCars(WorkshopVehicle[] shown,string? selected)
        {
            IsVisible=shown.Length>0;
            first=Math.Max(0,Array.FindIndex(shown,x=>x.Key==selected));
            if(!invalid && cars.SequenceEqual(shown))return;
            invalid=false;
            cars=shown;
            ItemsSource=cars.Chunk(columns).ToArray();
            if(cars.Length>0)ScrollIntoView(first/columns);
        }

        internal bool FocusCar()=>FocusAt(first);
        private bool FocusAt(int index)
        {
            if(index<0 || index>=cars.Length)return false;
            var target=cars[index];
            ScrollIntoView(index/columns);
            Dispatcher.UIThread.Post(()=>
            {
                if(!IsEffectivelyVisible || index>=cars.Length || cars[index]!=target)return;
                var button=this.GetVisualDescendants().OfType<ToggleButton>()
                    .FirstOrDefault(b=>ReferenceEquals(b.Tag,target));
                button?.Focus(NavigationMethod.Directional);
            },DispatcherPriority.Loaded);
            return true;
        }
        private void Navigate(object? sender,KeyEventArgs e)
        {
            if(sender is not ToggleButton{Tag:WorkshopVehicle car})return;
            int i=Array.IndexOf(cars,car);
            if(i<0)return;
            int next=e.Key switch{
                Key.Left=>i-1,Key.Right=>i+1,Key.Up=>i-columns,Key.Down=>i+columns,
                Key.Home=>0,Key.End=>cars.Length-1,_=>-1
            };
            if(FocusAt(next))e.Handled=true;
        }
    }
}
