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

    internal sealed class Settings
    {
        public int[] Order {get;set;}=[0,7,1,3,2,4,5,6];
        public bool[] Open {get;set;}=[true,true,false,true,false,false,false,true];
        public string? Selected {get;set;}
        public List<string> Pins {get;set;}=[];
        public int Mode {get;set;}=1;
        public bool Compact {get;set;}
        public bool Remember {get;set;}=true;
        static string FileName=>Path.Combine(CandidatePaths.DataDirectory,"palette-view.json");
        internal static Settings Read()
        {
            try{
                var s=System.Text.Json.JsonSerializer.Deserialize<Settings>(File.ReadAllText(FileName));
                if(s?.Open?.Length==7 && s.Order?.Length==7){
                    s.Order=s.Order.SelectMany(i=>i==0?new[]{0,7}:new[]{i}).ToArray();s.Open=[..s.Open,true];s.Mode=s.Compact?0:1;
                }
                if(s?.Open?.Length==8 && s.Mode is >=0 and <=2 && s.Order!=null && s.Order.Order().SequenceEqual(Enumerable.Range(0,8))
                    && s.Pins!=null && s.Pins.All(x=>VectorColor.TryParse(x,out _)))return s;
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException){}
            return new();
        }
        internal void Save()
        {
            Directory.CreateDirectory(CandidatePaths.DataDirectory);
            File.WriteAllText(FileName+".tmp",System.Text.Json.JsonSerializer.Serialize(this));
            File.Move(FileName+".tmp",FileName,true);
        }
    }
    readonly Settings _prefs=Settings.Read();
    readonly StackPanel _sections=new(){Spacing=6};
    readonly TextBlock _message=new(){TextWrapping=TextWrapping.Wrap,FontSize=12};
    readonly StackPanel[] _bodies=new StackPanel[8];
    readonly Button[] _titles=new Button[8];
    readonly string[] _labels=["Couleur active","Couleurs récentes","Couleurs du document","Palettes personnelles","Palettes standards","Harmonies","Extraction depuis une image","Couleurs li\u00e9es"];
    void Guard(Action action)
    {
        try{action();}catch(Exception e){_message.Text=e.Message;}
    }
    Button Cmd(string label,string tip,Action click)
    {
        var b=new Button{Content=label,MinWidth=24,MinHeight=25,Padding=new Thickness(6,3),Margin=new Thickness(1),FontSize=12};
        ToolTip.SetTip(b,tip);
        b.Click+=(_,_)=>Guard(click);
        return b;
    }
    Button Async(string label,string tip,Func<Task> run)
    {
        var b=Cmd(label,tip,()=>{});
        b.Click+=async (_,_)=>{try{await run();}catch(OperationCanceledException){}catch(Exception e){_message.Text=e.Message;}};
        return b;
    }
    static WrapPanel Row(params Control[] controls)
    {
        var p=new WrapPanel();
        foreach(var c in controls)p.Children.Add(c);
        return p;
    }
    internal void Reveal(int i,bool open)
    {
        bool wasOpen=_prefs.Open[i];
        _prefs.Open[i]=_bodies[i].IsVisible=open;
        _titles[i].Content=new TextBlock{Text=(open?"▾   ":"▸   ")+_labels[i],TextWrapping=TextWrapping.Wrap,FontWeight=FontWeight.SemiBold};
        if(open && i==7)RefreshLinks();
        if(open && i==5)RefreshWheel();
        if(open && i==3 && _attached && (!wasOpen||Current?.Id!=_prefs.Selected))ReloadPersonalPalettes();
    }
    Control BuildSections(StackPanel appearance,StackPanel standard)
    {
        var remember=new CheckBox{Content="Retenir après fermeture",IsChecked=_prefs.Remember};
        remember.IsCheckedChanged+=(_,_)=>Guard(()=>{_prefs.Remember=remember.IsChecked==true;App.RememberRecent=_prefs.Remember;_prefs.Save();App.SaveShellPreferences();});
        var sections=new Control[][]{
            [Editor(),appearance],[_recent,remember],[_documentColors,Cmd("Enregistrer la sélection","Clic droit sur les nuances pour les sélectionner",()=>Create(_chosen.ToArray()))],
            [Library()],[standard],[Harmonies()],[Extraction()],[LinkedPanel()]};
        foreach(int i in _prefs.Order)
        {
            var body=_bodies[i]=new StackPanel{Spacing=5,Margin=new Thickness(3)};
            foreach(var c in sections[i])body.Children.Add(c);
            var title=_titles[i]=Cmd("",_labels[i],()=>{Reveal(i,!body.IsVisible);_prefs.Save();});
            title.HorizontalAlignment=HorizontalAlignment.Stretch;
            title.HorizontalContentAlignment=HorizontalAlignment.Left;
            var bar=new DockPanel();
            foreach(int d in new[]{-1,1})
            {
                var move=Cmd(d<0?"↑":"↓",d<0?"Monter la section":"Descendre la section",()=>{
                    int x=Array.IndexOf(_prefs.Order,i),y=x+d;
                    if(y<0||y>=8)return;
                    (_prefs.Order[x],_prefs.Order[y])=(_prefs.Order[y],i);
                    var item=_sections.Children[x];_sections.Children.RemoveAt(x);_sections.Children.Insert(y,item);_prefs.Save();
                });
                DockPanel.SetDock(move,Dock.Right);bar.Children.Add(move);
            }
            bar.Children.Add(title);
            _sections.Children.Add(new StackPanel{Children={bar,body}});
            Reveal(i,_prefs.Open[i]);
        }
        return new StackPanel{Children={_sections}};
    }

    internal string Ink="#AE233D";
    string _previous="#FFFFFF";
    readonly TextBox _hex=new(){Width=112};
    readonly Button _before=new(){Width=42,Height=30},_now=new(){Width=42,Height=30};
    readonly TextBox[] _numbers=Enumerable.Range(0,7).Select(_=>new TextBox{Width=49,Padding=new Thickness(4)}).ToArray();
    readonly Picker _picker=new();
    bool _sync;
    double _h,_s,_v;
    internal void SetInk(string text,bool hsv=false)
    {
        if(_sync||!VectorColor.TryParse(text,out var c))return;
        _sync=true;
        try{
            if(Ink!=c.ToHex()){_previous=Ink;Ink=c.ToHex();}
            _before.Background=Brush.Parse(_previous);_now.Background=Brush.Parse(Ink);
            ToolTip.SetTip(_before,"Reprendre "+_previous);ToolTip.SetTip(_now,"Appliquer "+Ink);
            if(!hsv)(_h,_s,_v)=Picker.ToHsv(c);
            _picker.ColorHex=Ink;
            _activePreview.Text="Créer ou modifier avec "+Ink;
            if(!_hex.IsFocused||!VectorColor.TryParse(_hex.Text,out var current)||current!=c)_hex.Text=Ink;
            double[] values=[c.R,c.G,c.B,c.A,_h,_s*100,_v*100];
            for(int i=0;i<7;i++)
                if(!int.TryParse(_numbers[i].Text,out int n)||n!=Math.Round(values[i]))_numbers[i].Text=Math.Round(values[i]).ToString();
            RefreshWheel();Highlight();
        }finally{_sync=false;}
    }
    void Hsv()=>SetInk(Picker.FromHsv(_h%360,_s,_v,VectorColor.Parse(Ink).A).ToHex(),true);
    Control Editor()
    {
        _before.Click+=(_,_)=>SetInk(_previous);_now.Click+=(_,_)=>ApplyPaletteColor(Ink);
        _picker.PropertyChanged+=(_,e)=>{if(e.Property==Picker.ColorHexProperty)SetInk(_picker.ColorHex);};
        _hex.TextChanged+=(_,_)=>{if(_hex.IsFocused)SetInk(_hex.Text??"");};
        _hex.LostFocus+=(_,_)=>_hex.Text=Ink;
        ToolTip.SetTip(_hex,"#RRGGBB ou #AARRGGBB");
        var channels=new WrapPanel();
        string[] labels=["R","V","B","α","T°","S %","V %"];
        for(int i=0;i<7;i++)
        {
            int k=i;var box=_numbers[k];
            channels.Children.Add(new StackPanel{Margin=new Thickness(2),Children={Label(labels[k]),box}});
            box.TextChanged+=(_,_)=>{
                if(_sync||!box.IsFocused||!int.TryParse(box.Text,out int n)||n<0||n>(k<4?255:k==4?360:100))return;
                var c=VectorColor.Parse(Ink);
                if(k<4)SetInk((k switch{0=>c with{R=(byte)n},1=>c with{G=(byte)n},2=>c with{B=(byte)n},_=>c with{A=(byte)n}}).ToHex());
                else{if(k==4)_h=n;else if(k==5)_s=n/100d;else _v=n/100d;Hsv();}
            };
            box.LostFocus+=(_,_)=>SetInk(Ink,true);
        }
        SetInk(Ink);
        return new StackPanel{Spacing=4,Children={Row(_before,_now,_hex,_picker),channels,
            Row(Async("Copier","Copier le code HEX",()=>Copy(Ink)),Async("Coller","Coller un code HEX",async ()=>{
                var text=await TopLevel.GetTopLevel(this)!.Clipboard!.TryGetTextAsync();
                if(!VectorColor.TryParse(text,out _))throw new FormatException("Code HEX invalide");
                SetInk(text!);}),Cmd("Appliquer","Utiliser sur la cible choisie",()=>ApplyPaletteColor(Ink)))}};
    }
    Task Copy(string hex)=>TopLevel.GetTopLevel(this)!.Clipboard!.SetTextAsync(hex);
}
