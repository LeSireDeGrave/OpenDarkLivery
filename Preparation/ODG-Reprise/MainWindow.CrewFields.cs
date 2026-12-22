// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{

    private void RefreshCrewFields()
    {
        if(ShapePropertiesView?.FindControl<StackPanel>("CrewFields") is not {} fields)return;
        if(_viewModel?.Document is not Document {Livery:{} p} doc||_selectedShapes.Count!=1||
           _selectedShapes.First() is not ITextShape text)
        {
            fields.Children.Clear();fields.Tag=null;return;
        }
        var variant=ActivePilot(doc)??p.Variants.FirstOrDefault();
        if(fields.Tag is ValueTuple<ITextShape,LiveryVariant?,string?> last&&ReferenceEquals(last.Item1,text)
            &&ReferenceEquals(last.Item2,variant)&&last.Item3==(text as TextShape)?.NameFit)return;
        fields.Tag=(text,variant,(text as TextShape)?.NameFit);
        fields.Children.Clear();
        var box=ShapePropertiesView.FindControl<TextBox>("TextContentEditor")!;
        Button TokenButton(string caption,string token)
        {
            var button=CrewButton(caption,()=>Insert(token));
            button.Focusable=false;
            button.HorizontalAlignment=HorizontalAlignment.Stretch;
            return button;
        }
        void Insert(string token)
        {
            if(!CanEditSelection(ShapeEditingLocks.None)||box.IsReadOnly)return;
            var at=Math.Min(box.SelectionStart,box.SelectionEnd);
            box.SelectedText="{"+token+"}";
            box.Focus();
            box.CaretIndex=box.SelectionStart=box.SelectionEnd=at+token.Length+2;
        }
        void Section(string title,Button? action=null)
        {
            fields.Children.Add(new Separator{Margin=new Thickness(0,3)});
            var heading=new Grid{ColumnDefinitions=new("*,Auto"),Children={
                new TextBlock{Text=title,FontSize=12,FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center}}};
            if(action!=null){Grid.SetColumn(action,1);heading.Children.Add(action);}
            fields.Children.Add(heading);
        }
        var extra=new WrapPanel{IsVisible=false};
        var more=CrewButton("Autres champs…",()=>extra.IsVisible=!extra.IsVisible);
        more.Focusable=false;
        more.MinHeight=22;
        more.Padding=new Thickness(6,2);
        more.FontSize=11;
        Section("Identité dynamique",more);
        var cards=new UniformGrid{Columns=3};
        fields.Children.Add(cards);
        void Card(string title,string icon,Button b)
        {
            b.HorizontalAlignment=HorizontalAlignment.Stretch;
            b.Margin=new Thickness(2);
            b.Padding=new Thickness(1);
            b.Height=48;
            var symbol=new TextBlock{Text=icon,FontFamily=new FontFamily(icon=="#"?"Segoe UI":"Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=15,HorizontalAlignment=HorizontalAlignment.Center};
            symbol.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("AccentBrush"));
            b.Content=new StackPanel{Spacing=3,Children={symbol,new TextBlock{Text=title,FontSize=11,HorizontalAlignment=HorizontalAlignment.Center}}};
            cards.Children.Add(b);
        }
        Card("Pilote","\uE77B",TokenButton("Pilote","pilote"));
        Card("Copilote","\uE716",TokenButton("Copilote","copilote"));
        Card("Numéro","#",TokenButton("Numéro","numero"));
        Card("Drapeau","\uE7C1",Flag(1,CrewFlags.Member(variant,1)));
        Card("Équipe","\uEA18",TokenButton("Équipe","equipe"));
        Card("Sponsor","\uE8EC",TokenButton("Sponsor","sponsor"));
        fields.Children.Add(extra);
        foreach(var (label,key) in new[]{("Prénom","prenom"),("Nom","nom"),("Pseudonyme","pseudo"),
            ("Initiales","initiales"),("Nationalité","pays"),("Pays copilote","copilote_pays"),
            ("Équipe courte","equipe_court"),("Catégorie","categorie")})
            extra.Children.Add(TokenButton(label,key));
        Button Flag(int rank,DriverCard? member)
        {
            var flag=CrewButton("Drapeau",()=>{
                if(CrewFlags.Pixels(member) is not {} pixels||!CanEditSelection(ShapeEditingLocks.None))return;
                var shape=new ImageShape(pixels,new(text.PositionX,text.PositionY),name:"Drapeau · pilote "+rank){CrewFlag=rank};
                var h=Math.Max(1,text.Height);
                shape.Resize(h*pixels.Width/pixels.Height,h);
                var offset=(text.Width+shape.Width)*.5+h*.15;
                var angle=text.RotationDegrees*Math.PI/180;
                shape.PositionX=text.PositionX-offset*Math.Cos(angle);
                shape.PositionY=text.PositionY-offset*Math.Sin(angle);
                shape.Rotate(text.RotationDegrees);
                _viewModel.AddShape(shape);
                SelectHistoryShapes(new IShape[]{text});UpdateSelectionUI();RedrawShapes();
            });
            flag.IsEnabled=CrewFlags.Pixels(member)!=null;
            ToolTip.SetTip(flag,flag.IsEnabled?member?.Display:"Choisissez la nationalité dans Variantes d’équipe");
            flag.Focusable=false;
            return flag;
        }
        for(int rank=1;rank<=(variant?.Crew?.Members.Length??1);rank++)
        {
            if(CrewFlags.Member(variant,rank) is not {} member||string.IsNullOrWhiteSpace(member.Display))continue;
            if(rank==1)Section("Équipage");
            var role=variant?.Crew?.Mode switch{CrewMode.Rally when rank==2=>"Copilote",CrewMode.Endurance=>"Pilote "+rank,_=>"Pilote"};
            var row=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=4};
            var name=TokenButton(member.Display,"pilote_"+rank);
            name.HorizontalContentAlignment=HorizontalAlignment.Left;
            name.Content=new TextBlock{Text=role+" · "+member.Display,FontSize=12,TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis};
            ToolTip.SetTip(name,member.Display+" · "+role);
            var flag=Flag(rank,member);
            flag.Content=flag.IsEnabled?DriverFlag(member,24):string.IsNullOrEmpty(member.Country)?"Drapeau":member.Country;
            ToolTip.SetTip(flag,flag.IsEnabled?"Insérer le drapeau · "+member.Country:"Choisissez la nationalité dans Variantes d’équipe");
            flag.MaxWidth=85;
            Grid.SetColumn(flag,1);
            row.Children.Add(name);row.Children.Add(flag);fields.Children.Add(row);
        }
        if(text is not TextShape regular)return;
        Section("Ajustement du texte");
        var width=new NumericUpDown{Minimum=.01m,Maximum=100000m,Increment=1,FormatString="0.##",Width=110,
            Value=(decimal)Math.Clamp(regular.ReservedWidth>0?regular.ReservedWidth:regular.Width,.01,100000)};
        Grid.SetColumn(width,1);
        fields.Children.Add(new Grid{ColumnDefinitions=new("*,Auto"),Children={
            new TextBlock{Text="Largeur disponible (mm)",FontSize=12,VerticalAlignment=VerticalAlignment.Center},width}});
        void Fit(string mode)
        {
            if(!CanEditSelection(ShapeEditingLocks.None))return;
            var before=regular.NameFit;
            double prior=regular.ReservedWidth,target=(double)(width.Value??1);
            void Apply(string? fit,double size)
            {
                regular.NameFit=fit;regular.ReservedWidth=size;
                fields.Tag=null;RefreshCrewFields();RedrawShapes();
            }
            doc.History.Push(new LiveryEdit("Largeur du nom",()=>Apply(mode,target),()=>Apply(before,prior)));
        }
        var modes=new UniformGrid{Columns=3};
        foreach(var mode in new[]{"Libre","Ajuster","Fixe"})
        {
            var button=CrewButton(mode,()=>Fit(mode),mode==(regular.NameFit??"Libre"));
            button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.Margin=new Thickness(1);
            modes.Children.Add(button);
        }
        fields.Children.Add(modes);
    }
}
