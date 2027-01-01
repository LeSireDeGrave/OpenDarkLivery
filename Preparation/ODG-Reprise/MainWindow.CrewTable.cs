// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static string[] DriverTeams(CrewBook book,DriverCard d)=>book.Teams
        .Where(t=>t.Drivers.Contains(d.Id)||(book.Cars??[]).Any(c=>c.Team==t.Id&&c.Members.Contains(d.Id)))
        .Select(t=>t.Name).Append(d.Team).Where(s=>s.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static Control DriverTable(CrewBook book,Action<Guid> open,HashSet<Guid> selection,Action<DriverCard>? apply)
    {
        var root=new Grid{RowDefinitions=new("Auto,*"),RowSpacing=8};
        var search=new TextBox{PlaceholderText="Rechercher…",Width=228};
        ComboBox Choices(string caption,IEnumerable<string> options)=>new(){Width=170,
            ItemsSource=options.Where(x=>x!="").Distinct().Order().Prepend(caption).ToArray(),SelectedIndex=0};
        var teams=Choices("Toutes les équipes",book.Teams.Select(x=>x.Name).Concat(book.Drivers.Select(d=>d.Team)));
        var countries=Choices("Tous les pays",book.Drivers.Select(x=>x.Country));
        var count=LiveryLabel("");
        var filters=LiveryRow(search,teams,countries,count);
        root.Children.Add(filters);
        var table=new Grid{RowDefinitions=new("Auto,*")};
        var viewport=new ScrollViewer{Content=table,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        Grid.SetRow(viewport,1);
        root.Children.Add(viewport);
        var list=new ListBox{Name="CrewTable",SelectionMode=SelectionMode.Multiple};
        Grid.SetRow(list,1);
        table.Children.Add(list);
        var header=new Grid{Margin=new Thickness(9,0,9,3),HorizontalAlignment=HorizontalAlignment.Left};
        table.Children.Add(header);
        string[] titles=["Drapeau","Nom d’affichage","Prénom","Nom","Pseudonyme","N° favori","Équipe","Sponsor personnel"];
        double[] widths=[86,152,98,104,116,88,142,160];
        int sort=1;
        bool descending=false;
        var rows=new List<Grid>();
        var buttons=new List<Button>();
        var data=book.Drivers.Select(d=>(Driver:d,Teams:DriverTeams(book,d))).Select(x=>
            (x.Driver,x.Teams,Cells:new[]{x.Driver.Country,x.Driver.Display,x.Driver.First,x.Driver.Last,x.Driver.Alias,x.Driver.Favorite,string.Join(", ",x.Teams),x.Driver.Sponsor})).ToArray();
        var use=CrewButton("Utiliser le pilote",()=>{if(selection.Count==1)apply?.Invoke(book.Drivers.First(x=>selection.Contains(x.Id)));});
        for(int i=0;i<titles.Length;i++)
        {
            int k=i;
            var col=new ColumnDefinition{Width=new GridLength(widths[i]),MinWidth=72};
            header.ColumnDefinitions.Add(col);
            var b=CrewButton(titles[i],()=>{descending=sort==k&&!descending;sort=k;Refresh();});
            b.HorizontalAlignment=HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment=HorizontalAlignment.Left;
            b.Padding=new Thickness(4);
            ToolTip.SetTip(b,titles[i]+" · Trier");
            Grid.SetColumn(b,2*i);
            buttons.Add(b);
            header.Children.Add(b);
            b.SizeChanged+=(_,e)=>{foreach(var row in rows)row.ColumnDefinitions[k].Width=new GridLength(e.NewSize.Width+5);};
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(5)});
            var grip=new GridSplitter{ResizeDirection=GridResizeDirection.Columns,ResizeBehavior=GridResizeBehavior.PreviousAndNext,
                Width=5,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Stretch};
            Grid.SetColumn(grip,2*i+1);
            header.Children.Add(grip);
        }
        header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(120),MinWidth=1});
        if(apply!=null)filters.Children.Add(use);
        void Count()
        {
            count.Text=rows.Count+" pilotes · "+selection.Count+" sélection";
            use.IsEnabled=selection.Count==1;
        }
        list.SelectionChanged+=(_,_)=>{
            selection.Clear();
            foreach(var n in list.Selection.SelectedIndexes)if(n>=0&&n<rows.Count&&rows[n].Tag is Guid id)selection.Add(id);
            Count();
        };
        void Refresh()
        {
            list.SelectedIndex=-1;
            selection.Clear();
            rows.Clear();
            for(int i=0;i<titles.Length;i++)buttons[i].Content=titles[i]+(sort==i?descending?" ↓":" ↑":"");
            var filtered=data.Where(x=>(teams.SelectedIndex<=0||x.Teams.Contains(teams.SelectedItem as string??""))&&
                (countries.SelectedIndex<=0||x.Driver.Country==(countries.SelectedItem as string))&&
                x.Cells.Any(s=>s.Contains(search.Text?.Trim()??"",StringComparison.CurrentCultureIgnoreCase)));
            var ordered=filtered.OrderBy(x=>x.Cells[sort],StringComparer.CurrentCultureIgnoreCase);
            foreach(var item in descending?ordered.Reverse():ordered.AsEnumerable())
            {
                var row=new Grid{Tag=item.Driver.Id,HorizontalAlignment=HorizontalAlignment.Left};
                row.DoubleTapped+=(_,e)=>{e.Handled=true;open(item.Driver.Id);};
                for(int i=0;i<titles.Length;i++)
                {
                    row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(header.ColumnDefinitions[2*i].Width.Value+5)});
                    var label=new TextBlock{Text=item.Cells[i]==""?"—":item.Cells[i],TextTrimming=TextTrimming.CharacterEllipsis,
                        VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,6,0),FontSize=13};
                    Control cell=i==0?new StackPanel{Orientation=Orientation.Horizontal,Children={DriverFlag(item.Driver,25),label}}:label;
                    ToolTip.SetTip(cell,label.Text);
                    Grid.SetColumn(cell,i);
                    row.Children.Add(cell);
                }
                rows.Add(row);
            }
            list.ItemsSource=rows.ToArray();
            Count();
        }
        search.TextChanged+=(_,_)=>Refresh();
        countries.SelectionChanged+=(_,_)=>Refresh();
        teams.SelectionChanged+=(_,_)=>Refresh();
        Refresh();
        return root;
    }
}
