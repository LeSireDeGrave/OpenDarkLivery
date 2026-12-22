// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{

    private static Grid CrewPair(Control left,Control right)
    {
        Grid.SetColumn(right,1);
        return new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=12,Children={left,right}};
    }

    private static Image CrewIcon(byte[]? png,double width=40)
    {
        var image=new Image{Width=width,Height=width*.66,Stretch=Avalonia.Media.Stretch.Uniform};
        if(png!=null)
        {
            using var stream=new MemoryStream(png);
            var bitmap=Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream,(int)width*2);
            image.Source=bitmap;
            image.DetachedFromVisualTree+=(_,_)=>{image.Source=null;bitmap.Dispose();};
        }
        return image;
    }

    private static Control DriverFlag(DriverCard card,double width=30)
    {
        if(CrewFlags.Pixels(card) is not {} p)return WorkshopSecondary(card.Country);
        return CrewIcon(LiveryTextures.EncodePng(p.Width,p.Height,p.Rgba),width);
    }

    private static Button CrewButton(string label,Action action,bool selected=false)
    {
        var button=WorkshopButton(label,action,selected);
        button.FontSize=12;
        button.Padding=new Thickness(9,5);
        button.MinWidth=0;
        button.MinHeight=30;
        return button;
    }

    private static Control FlagChooser(Window owner,DriverCard card,Action<DriverCard> change)
    {
        var panel=new StackPanel{Spacing=4};
        var extra=new StackPanel{Spacing=5};
        void Refresh()
        {
            panel.Children.Clear();
            extra.Children.Clear();
            void Set(DriverCard value){card=value;change(value);Refresh();}
            Button Pick(string code)
            {
                var country=card with {Country=code,Flag="",Custom=null};
                var b=CrewButton(code,()=>Set(country),card.Custom==null&&card.Flag==""&&CrewFlags.Code(card.Country)==code);
                b.Content=new StackPanel{Spacing=3,Children={DriverFlag(country,21),new TextBlock{Text=code,FontSize=10,HorizontalAlignment=HorizontalAlignment.Center}}};
                ToolTip.SetTip(b,CrewFlags.Countries[code]);
                return b;
            }
            void More()
            {
                if(extra.Children.Count!=0){extra.Children.Clear();return;}
                var search=new TextBox{PlaceholderText="Rechercher un pays ou saisir un code ISO",MaxLength=64};
                var flags=new WrapPanel();
                var error=WorkshopSecondary("");
                void Filter()
                {
                    flags.Children.Clear();
                    var query=search.Text?.Trim()??"";
                    foreach(var (code,name) in CrewFlags.Countries)
                        if((code+" "+name).Contains(query,StringComparison.OrdinalIgnoreCase))flags.Children.Add(Pick(code));
                    if(query.Length==2&&query.All(char.IsAsciiLetter)&&!CrewFlags.Countries.ContainsKey(query.ToUpperInvariant()))
                        flags.Children.Add(CrewButton("Utiliser "+query.ToUpperInvariant(),()=>Set(card with{Country=query.ToUpperInvariant(),Flag="none",Custom=null})));
                }
                search.TextChanged+=(_,_)=>Filter();
                Filter();
                extra.Children.Add(search);
                extra.Children.Add(flags);
                extra.Children.Add(LiveryRow(CrewButton("Sans drapeau",()=>Set(card with{Custom=null,Flag="none"})),
                    CrewButton("Image PNG…",()=>PickCrewImage(owner,error,bytes=>Set(card with{Custom=bytes,Flag=""})))));
                extra.Children.Add(error);
                search.Focus();
            }
            var row=LiveryRow(CrewFlags.Countries.Keys.Take(5).Select(Pick).Append(CrewButton("…",More)).ToArray());
            panel.Children.Add(row);
            panel.Children.Add(extra);
        }
        Refresh();
        return panel;
    }

    private Control CrewEditor(Window owner,LiveryVariant variant,TextBox number,TextBox sponsor,TextBox category,
        Action<CrewIdentity> save,TextBlock warning)
    {
        var crew=CrewIdentity.From(variant);
        var reserve=crew.Members.ToList();
        var panel=new StackPanel{Spacing=10};
        var summary=new StackPanel{Spacing=6};
        var slots=new StackPanel{Spacing=8};
        var teamName=WorkshopHeading("",15);
        var top=new StackPanel{Spacing=6,Children={WorkshopSecondary("Équipe"),teamName}};
        var info=CrewPair(top,new StackPanel{Spacing=4,Children={WorkshopSecondary("Numéro de course"),number}});
        var modes=new WrapPanel();
        panel.Children.Add(modes);
        panel.Children.Add(info);
        panel.Children.Add(slots);
        var card=WorkshopPanel(summary,12);
        card.Bind(Border.BackgroundProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("WorkshopSelectionSurface"));
        panel.Children.Add(card);
        void Preview()
        {
            summary.Children.Clear();
            var names=new StackPanel{Spacing=4};
            foreach(var m in crew.Members)
                names.Children.Add(LiveryRow(DriverFlag(m),WorkshopHeading(m.Display,15),WorkshopSecondary(m.Country)));
            teamName.Text=crew.Team?.Name??crew.Members[0].Team;
            if(teamName.Text=="")teamName.Text="Équipe à définir";
            names.Children.Add(WorkshopSecondary(teamName.Text));
            var badge=WorkshopPanel(WorkshopHeading(number.Text??"",19),10);
            badge.VerticalAlignment=VerticalAlignment.Center;
            if(crew.Team is {} t)
            {
                badge.Background=Avalonia.Media.Brush.Parse(t.Primary);
                ((TextBlock)badge.Child!).Foreground=Avalonia.Media.Brush.Parse(t.Secondary);
            }
            summary.Children.Add(LiveryRow(badge,names,CrewIcon(crew.Team?.Logo,72)));
        }
        number.TextChanged+=(_,_)=>Preview();
        void Update(CrewIdentity next,bool rebuild=true)
        {
            crew=next;
            save(next);
            if(rebuild)Draw();
            Preview();
        }
        void Member(int i,DriverCard value)
        {
            var members=crew.Members.ToArray();
            members[i]=value;
            Update(crew with{Members=members},false);
        }
        void Cards(int index)
        {
            try
            {
                OpenCrewBook(owner,index<0?1:0,crew.Members[Math.Max(0,index)],m=>{
                    Member(Math.Max(0,index),m);
                    if(index==0&&m.Sponsor!="")sponsor.Text=m.Sponsor;
                    Draw();
                },t=>{
                    if(t!=null){sponsor.Text=t.Sponsors;category.Text=t.Category;}
                    Update(crew with{Team=t});
                },v=>{
                    number.Text=v.Number;sponsor.Text=v.Sponsor;category.Text=v.Category;
                    reserve=v.Crew!.Members.ToList();
                    Update(v.Crew);
                });
            }
            catch(Exception e){warning.Text=e.Message;}
        }
        top.Children.Add(CrewButton("Équipes…",()=>Cards(-1)));
        DriverCard New(int n)=>new(Guid.NewGuid(),"Pilote "+n);
        Control Slot(int i)
        {
            var m=crew.Members[i];
            var slot=new StackPanel{Spacing=5};
            var label=crew.Mode==CrewMode.Rally&&i==1?"Copilote":crew.Mode==CrewMode.Endurance?"Pilote "+(i+1):"Pilote";
            var input=LiveryField(slot,label,m.Display);
            input.Name="CrewMember"+i;
            input.TextChanged+=(_,_)=>{
                if(input.IsAttachedToVisualTree()&&i<crew.Members.Length&&input.Text!=crew.Members[i].Display)Member(i,crew.Members[i] with{Display=input.Text??""});
            };
            slot.Children.Add(FlagChooser(owner,m,d=>Member(i,d with{Display=crew.Members[i].Display})));
            slot.Children.Add(CrewButton("Fiches pilotes…",()=>Cards(i)));
            if(crew.Mode!=CrewMode.Endurance)return slot;
            var grip=CrewButton("⠿",()=>{});
            ToolTip.SetTip(grip,"Glisser pour déplacer ce pilote");
            grip.AddHandler(Avalonia.Input.InputElement.PointerPressedEvent,(_,e)=>{
                if(!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)return;
                e.Pointer.Capture(grip);e.Handled=true;
            },Avalonia.Interactivity.RoutingStrategies.Tunnel);
            grip.AddHandler(Avalonia.Input.InputElement.PointerReleasedEvent,(_,e)=>{
                if(e.Pointer.Captured!=grip)return;
                e.Pointer.Capture(null);e.Handled=true;
                var y=e.GetPosition(slots).Y;
                int j=slots.Children.ToList().FindIndex(c=>y>=c.Bounds.Top&&y<=c.Bounds.Bottom);
                if(j<0||j>=crew.Members.Length||j==i)return;
                var order=crew.Members.ToList();order.RemoveAt(i);order.Insert(j,crew.Members[i]);
                Update(crew with{Members=order.ToArray()});
            },Avalonia.Interactivity.RoutingStrategies.Tunnel);
            var remove=CrewButton("Retirer",()=>Update(crew with{Members=crew.Members.Where((_,n)=>n!=i).ToArray()}));
            remove.IsEnabled=crew.Members.Length>1;
            return new Grid{ColumnDefinitions=new("Auto,*,Auto"),ColumnSpacing=10,Children={grip,Column(slot,1),Column(remove,2)}};
        }
        static Control Column(Control c,int index){Grid.SetColumn(c,index);return c;}
        void Draw()
        {
            modes.Children.Add(WorkshopHeading("Identité de l’équipage   ",16));
            foreach(var (mode,label) in new[]{(CrewMode.Solo,"Individuel"),(CrewMode.Rally,"Rallye"),(CrewMode.Endurance,"Endurance")})
                modes.Children.Add(CrewButton(label,()=>{
                    if(mode==crew.Mode)return;
                    if(crew.Mode==CrewMode.Endurance)reserve=crew.Members.ToList();
                    else for(int k=0;k<crew.Members.Length;k++)
                        if(k<reserve.Count)reserve[k]=crew.Members[k];else reserve.Add(crew.Members[k]);
                    var count=mode==CrewMode.Endurance?Math.Max(2,reserve.Count):mode==CrewMode.Rally?2:1;
                    Update(new(mode,Enumerable.Range(0,count).Select(n=>reserve.ElementAtOrDefault(n)??New(n+1)).ToArray(),crew.Team));
                },crew.Mode==mode));
            foreach(var b in modes.Children.OfType<Button>())b.Margin=new Thickness(5,0,0,0);
            if(crew.Mode==CrewMode.Rally)slots.Children.Add(CrewPair(Slot(0),Slot(1)));
            else for(int i=0;i<crew.Members.Length;i++)slots.Children.Add(Slot(i));
            if(crew.Mode==CrewMode.Endurance)slots.Children.Add(CrewButton("+ Pilote",()=>
                Update(crew with{Members=crew.Members.Append(New(crew.Members.Length+1)).ToArray()})));
        }
        Draw();Preview();
        return WorkshopPanel(panel,14);
    }
}
