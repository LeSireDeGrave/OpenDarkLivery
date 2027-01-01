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

    readonly Canvas _wheel=new(){Width=202,Height=202,Background=Brushes.Transparent,HorizontalAlignment=HorizontalAlignment.Center};
    readonly WrapPanel _proposal=new();
    readonly Dictionary<int,string> _locked=[];
    internal readonly ComboBox Kind=new(){ItemsSource=new[]{"Complémentaire","Analogue","Triadique","Complémentaire divisée","Tétradique","Monochromatique"},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
    readonly Slider _gap=new(){Minimum=1,Maximum=89,Value=30},_light=new(){Maximum=1,Value=1},_sat=new(){Maximum=1,Value=1};
    internal string[] Proposal=[];
    readonly TextBlock _baseLabel=Label("");
    bool _drawing;
    Control Harmonies()
    {
        for(int i=0;i<180;i++)
        {
            double a=i*Math.PI/90;
            var line=new Avalonia.Controls.Shapes.Line{StartPoint=new(101,101),EndPoint=new(101+77*Math.Cos(a),101+77*Math.Sin(a)),
                Stroke=Brush.Parse(Picker.FromHsv(i*2,1,1).ToHex()),StrokeThickness=3.5,IsHitTestVisible=false};
            _wheel.Children.Add(line);
        }
        var fade=new Avalonia.Controls.Shapes.Ellipse{Width=154,Height=154,IsHitTestVisible=false,
            Fill=new RadialGradientBrush{GradientStops=new GradientStops{new GradientStop(Colors.White,0),new GradientStop(Color.FromArgb(0,255,255,255),1)}}};
        Canvas.SetLeft(fade,24);Canvas.SetTop(fade,24);_wheel.Children.Add(fade);
        void Pick(PointerEventArgs e)
        {
            if(!e.GetCurrentPoint(_wheel).Properties.IsLeftButtonPressed)return;
            var p=e.GetPosition(_wheel);double x=p.X-101,y=p.Y-101;
            _h=(Math.Atan2(y,x)*180/Math.PI+360)%360;_s=Math.Min(1,Math.Sqrt(x*x+y*y)/77);Hsv();
        }
        _wheel.PointerPressed+=(_,e)=>{e.Pointer.Capture(_wheel);Pick(e);};
        _wheel.PointerMoved+=(_,e)=>{if(e.Pointer.Captured==_wheel)Pick(e);};
        _wheel.PointerReleased+=(_,e)=>e.Pointer.Capture(null);
        Kind.SelectionChanged+=(_,_)=>RefreshWheel();
        _sat.ValueChanged+=(_,_)=>{if(!_drawing){_s=_sat.Value;Hsv();}};
        _light.ValueChanged+=(_,_)=>{if(!_drawing){_v=_light.Value;Hsv();}};
        _gap.ValueChanged+=(_,_)=>RefreshWheel();
        return new StackPanel{Spacing=3,Children={Kind,_baseLabel,new Viewbox{Child=_wheel,MaxHeight=310,Stretch=Stretch.Uniform},_proposal,Label("Saturation"),_sat,Label("Luminosité"),_light,Label("Écart angulaire"),_gap,
            Cmd("Couleurs li\u00e9es","Lier la proposition",()=>MakeLinks(Proposal)),Cmd("Enregistrer la proposition","Nouvelle palette",()=>Create(Proposal))}};
    }
    internal void RefreshWheel()
    {
        if(_drawing||_bodies[5]?.IsVisible!=true)return;
        _drawing=true;
        try{
            _baseLabel.Text="Active "+Ink+(_locked.TryGetValue(0,out var first)&&first!=Ink?" · Base verrouillée "+first:"");
            _sat.Value=_s;_light.Value=_v;_gap.IsEnabled=Kind.SelectedIndex is 1 or 3 or 4;
            double d=_gap.Value;
            double[] shifts=Kind.SelectedIndex switch{1=>[0,-d,d],2=>[0,120,240],3=>[0,180-d,180+d],4=>[0,d,180,180+d],5=>[0,0,0,0],_=>[0,180]};
            var seed=VectorColor.Parse(Ink);
            var classic=Kind.SelectedIndex<=2 && d==30?PersonalPaletteDialog.Harmony(seed,Kind.SelectedIndex):[];
            Proposal=new string[shifts.Length];
            _proposal.Children.Clear();
            while(_wheel.Children.Count>181)_wheel.Children.RemoveAt(181);
            for(int i=0;i<shifts.Length;i++)
            {
                int k=i;double hue=(_h+shifts[i]+360)%360;
                var hex=Proposal[i]=_locked.GetValueOrDefault(i)??(i<classic.Length?classic[i]:i==0?Ink:
                    Picker.FromHsv(hue,_s,Kind.SelectedIndex==5?_v*(1-i*.22):_v,seed.A).ToHex());
                var chip=Chip(hex,hex,()=>SetInk(hex));
                var pin=Cmd(_locked.ContainsKey(i)?"◆":"◇","Verrouiller ou libérer "+hex,()=>{if(!_locked.Remove(k))_locked[k]=hex;RefreshWheel();});
                string label=i==0?"Base":"Ton "+(i+1);
                _proposal.Children.Add(_prefs.Mode==2?Row(Description(chip,hex,label),pin):
                    new StackPanel{Children={chip,pin,new TextBlock{Text=label,FontSize=12}}});
                double a=Picker.ToHsv(VectorColor.Parse(hex)).Hue*Math.PI/180;
                double radius=Kind.SelectedIndex==5?89-i*19:89;
                var dot=new Avalonia.Controls.Shapes.Ellipse{Width=18,Height=18,Stroke=Brushes.White,StrokeThickness=i==0?4:2,Fill=Brush.Parse(hex),IsHitTestVisible=false};
                Canvas.SetLeft(dot,92+radius*Math.Cos(a));Canvas.SetTop(dot,92+radius*Math.Sin(a));_wheel.Children.Add(dot);
            }
        }finally{_drawing=false;}
    }

    internal Func<Task<ImagePixels?>>? LibraryImage;
    CancellationTokenSource? _job;
    ImagePixels? _source;
    readonly Image _preview=new(){Height=120,Stretch=Stretch.Uniform};
    readonly StackPanel _samples=new();
    readonly TextBlock _summary=new(){TextWrapping=TextWrapping.Wrap};
    internal readonly NumericUpDown CountBox=new(){Minimum=1,Maximum=RasterVectorization.MaximumDominantColors,Value=8,Increment=1,FormatString="0"};
    internal string[] Extracted=[];
    readonly HashSet<string> _excluded=[];

    (string Hex,long Count)[] _shares=[];
    Control Extraction()
    {
        var grid=new StackPanel{Spacing=5,Children={_preview,_samples}};
        var zone=new Border{BorderThickness=new Thickness(1),BorderBrush=Brushes.Gray,Background=Brushes.Transparent,Padding=new Thickness(4),
            Child=new StackPanel{Children={Label("Déposer une image ici"),grid}}};
        DragDrop.SetAllowDrop(zone,true);
        void Over(object? sender,DragEventArgs e){e.Handled=true;e.DragEffects=DragDropEffects.Copy;}
        zone.AddHandler(DragDrop.DragOverEvent,Over);zone.AddHandler(DragDrop.DragEnterEvent,Over);
        zone.AddHandler(DragDrop.DropEvent,async (_,e)=>{
            e.Handled=true;
            try{if(e.DataTransfer.TryGetFiles() is [IStorageFile file] && file.TryGetLocalPath() is string path)await Extract(null,path);}
            catch(Exception ex){_summary.Text=ex.Message;}
        });
        return new StackPanel{Spacing=4,Children={Row(Async("Fichier","PNG, JPEG, DDS ou autre image compatible",async ()=>{
            var files=await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new(){Title="Extraire une palette",AllowMultiple=false,
                FileTypeFilter=[new FilePickerFileType("Images"){Patterns=new RasterImporter().SupportedExtensions.Select(x=>"*"+x).ToArray()}]});
            if(files.FirstOrDefault()?.TryGetLocalPath() is string path)await Extract(null,path);
        }),Async("Document","Image sélectionnée",()=>Extract(SelectedPaletteImage?.Invoke())),
        Async("Bibliothèque","Image de l’élément sélectionné",async ()=>await Extract(await LibraryImage!()))),
        Label("Nombre de nuances"),CountBox,Async("Extraire / Actualiser","Recalculer les proportions",()=>Extract(_source??SelectedPaletteImage?.Invoke())),
        zone,_summary,Row(Cmd("Tout","Tout cocher",()=>{_excluded.Clear();Samples();}),Cmd("Aucune","Tout retirer",()=>{_excluded.UnionWith(Extracted);Samples();})),
        Cmd("Couleurs li\u00e9es","Depuis les nuances retenues",()=>MakeLinks(Extracted.Except(_excluded))),
        Cmd("Nouvelle palette","Enregistrer les nuances cochées",()=>Create(Extracted.Except(_excluded).ToArray())),
        Cmd("Ajouter à la palette","Ajouter les nuances cochées",()=>Append(Extracted.Except(_excluded).ToArray()))}};
    }
    internal async Task Extract(ImagePixels? pixels,string? path=null)
    {
        _job?.Cancel();using var job=new CancellationTokenSource();_job=job;var token=job.Token;
        try{
            if(CountBox.Value is not decimal n || n!=decimal.Truncate(n)||n<1||n>RasterVectorization.MaximumDominantColors)throw new IOException("Nombre de nuances invalide");
            _summary.Text="Extraction…";
            if(path!=null)pixels=await Task.Run(()=>new RasterImporter().Import(path,token).ActiveLayer.Shapes.OfType<ImageShape>().First().Pixels,token);
            if(pixels==null)throw new IOException("Sélectionnez une image.");
            var shares=await Task.Run(()=>RasterVectorization.DominantShares(pixels,(int)n,token),token);
            token.ThrowIfCancellationRequested();
            var thumbnail=await Task.Run(()=>ObjectBrowserThumbnail.Get(pixels),token);
            token.ThrowIfCancellationRequested();
            _source=pixels;_preview.Source=thumbnail;
            _shares=shares;Extracted=shares.Select(x=>x.Hex).ToArray();_excluded.Clear();Samples();
        }catch(OperationCanceledException){}catch(Exception e){if(!token.IsCancellationRequested)_summary.Text=e.Message;}
        finally{if(_job==job)_job=null;}
    }
    void Samples()
    {
        _samples.Children.Clear();
        double total=_shares.Sum(x=>x.Count);
        if(_shares.Length>0){
            var shares=_shares;
            _samples.Children.Add(VirtualRows(shares.Length,Math.Max(1,(int)((Bounds.Width-65)/150)),i=>{
                var (hex,count)=shares[i];
                var check=new CheckBox{IsChecked=!_excluded.Contains(hex),MinWidth=20};
                check.IsCheckedChanged+=(_,_)=>{if(check.IsChecked==true)_excluded.Remove(hex);else _excluded.Add(hex);};
                var chip=Chip(hex,hex,()=>SetInk(hex));
                return Row(check,chip,new TextBlock{Text=$"{hex}\n{count/total:P1}"+(_prefs.Mode==2?"\nα "+VectorColor.Parse(hex).A:""),FontSize=12});
            },520));
        }
        _summary.Text=_shares.Length==0?"Aucune couleur visible":$"{_shares.Length} nuances";
    }
}
