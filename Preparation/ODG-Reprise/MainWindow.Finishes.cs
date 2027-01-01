// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static readonly Dictionary<FinishKind,Bitmap> FinishSwatches=new();
    private Action? _syncFinishes;
    private readonly Dictionary<int,Button> _finishButtons=new();
    private Expander? _materialShelf,_finishSettings,_mapShelf;
    private void OnOpenFinishes(object? sender,RoutedEventArgs e)=>OpenFinishes();
    private void OpenFinishes()
    {
        DockShell.ShowPanel("finishes");
        _syncFinishes?.Invoke();
    }

    private Control FinishPanel()
    {
        var host=new ScrollViewer{HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        host.AttachedToVisualTree+=(_,_)=>{
            if(host.Content==null)host.Content=BuildFinishes(host);
            _syncFinishes?.Invoke();
        };
        return host;
    }

    private Control BuildFinishes(ScrollViewer host)
    {
        var stack=new StackPanel{Spacing=8,Margin=new Thickness(9)};
        var note=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12};
        var target=new ComboBox{ItemsSource=new[]{"Auto · sélection ou carrosserie","Carrosserie","Calque actif","Objets / groupes","Sélection pixels / UV"},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
        var title=new TextBlock{FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap};
        var sample=new Image{Height=90,Stretch=Stretch.UniformToFill};
        var compare=new ToggleButton{Content="Comparer avant / après",HorizontalAlignment=HorizontalAlignment.Stretch};
        var sliders=new Dictionary<string,(Slider Bar,TextBlock Label,Func<CarFinish,int> Read)>();
        var tiles=new UniformGrid{Columns=2};
        var settings=new StackPanel{Spacing=5};
        var tint=new TextBox{PlaceholderText="#RRGGBB"};
        var current=CarFinish.Presets[0];
        var busy=false;
        Document? Doc()=>_viewModel?.Document as Document;
        FinishArea? zone=null;
        byte[]? lastCoverage=null;
        CarFinish? baseline=null;
        FinishSet? reference=null;
        Guid[] lastTargets=[];
        (Guid[] Ids,string Label,CarFinish? Active) Scope(Document doc)
        {
            if(target.SelectedIndex==4||target.SelectedIndex==0&&_pixelSelection!=null)
            {
                if(doc.Livery is not {} project||_pixelSelection is not {} pixels||
                   RasterSize(project)!=(pixels.Width,pixels.Height)||!ActiveUvIslandsMatch(doc,project))
                    return ([],"Sélection absente ou atlas incompatible",null);
                var coverage=ProtectRasterScope(doc,project,RasterSize(project),pixels.Coverage);
                if(!ReferenceEquals(lastCoverage,coverage))
                {
                    zone=null;
                    if(coverage.AsSpan().IndexOfAnyExcept((byte)0)>=0)
                    {
                        var mask=UvProfileMask.From(new(pixels.Width,pixels.Height,coverage));
                        zone=doc.Finishes?.Areas?.LastOrDefault(a=>a.Width==pixels.Width&&a.Height==pixels.Height&&
                            a.Mask.X==mask.X&&a.Mask.Y==mask.Y&&a.Mask.Width==mask.Width&&a.Mask.Height==mask.Height&&
                            a.Mask.Data.AsSpan().SequenceEqual(mask.Data))??new(Guid.NewGuid(),pixels.Width,pixels.Height,mask);
                    }
                    lastCoverage=coverage;
                }
                if(zone==null)return ([],"Sélection vide ou protégée",null);
                return ([zone.Id],"Sélection pixels / UV",doc.Finishes?.Values.GetValueOrDefault(zone.Id)
                    ??doc.Finishes?.Values.GetValueOrDefault(Guid.Empty));
            }
            var selected=_selectionService.GetSelectedShapes().ToArray();
            if(target.SelectedIndex==2)
            {
                var layer=doc.ActiveLayer;
                if(layer.IsLocked)return ([],"Calque verrouillé",null);
                return (ArtworkLayerRoles.IsCreationLayer(doc,layer)?[layer.Id]:[],"Calque · "+layer.Name,doc.Finishes?.Resolve(doc,layer,null));
            }
            if(target.SelectedIndex==0&&selected.Length==0&&_rasterScope==RasterPaintScope.Selection)
                return ([],"Sélection de pixels absente",null);
            if(target.SelectedIndex==1||target.SelectedIndex==0&&selected.Length==0)
                return ([Guid.Empty],"Carrosserie",doc.Finishes?.Values.GetValueOrDefault(Guid.Empty));
            var items=selected.Where(x=>DocumentHierarchyLocator.Find(doc,x) is {} loc&&ArtworkLayerRoles.IsCreationLayer(doc,loc.Layer)).ToArray();
            if(items.Length==0||items.Length!=selected.Length)return ([],"Sélectionnez uniquement des objets décoratifs",null);
            if(items.Any(x=>x.IsLocked||DocumentHierarchyLocator.Find(doc,x)!.IsEffectivelyLocked))
                return ([],"Objet ou parent verrouillé",null);
            return (items.Select(i=>i.Id).ToArray(),items.Length==1?items[0].Name:items.Length+" objets",
                doc.Finishes?.Resolve(doc,DocumentHierarchyLocator.Find(doc,items[0])!.Layer,items[0]));
        }

        void Preview()
        {
            var original=compare.IsChecked==true;
            var old=sample.Source as Bitmap;
            var doc=Doc();
            var swatch=doc?.Livery?.BaseColor;
            var shape=_selectionService.GetSelectedShapes().FirstOrDefault();
            if(target.SelectedIndex==1||shape==null)
                shape=doc?.Layers.Where(l=>l.IsVisible).SelectMany(l=>l.Shapes).LastOrDefault(s=>s.IsVisible&&s.VisualStyle.FillEnabled&&s is RectangleShape);
            if(shape is not null and not ImageShape&&shape.VisualStyle.FillEnabled)
            {
                var fill=shape.VisualStyle.FillColor;
                swatch=$"#{fill.R:X2}{fill.G:X2}{fill.B:X2}";
            }
            sample.Source=FinishSample.Render(original?baseline??CarFinish.Presets[0]:current,swatch,360,122);
            old?.Dispose();
            compare.Content=original?"Avant · afficher les finitions":"Comparer avant / après";
        }
        void Bind(CarFinish value)
        {
            busy=true;
            current=value;
            foreach(var (name,(bar,label,read)) in sliders)
            {
                int n=read(value);bar.Value=n;label.Text=name+"   "+n+(name=="Orientation"?"°":" %");
            }
            tint.Text=value.Tint;
            int preset=Array.IndexOf(CarFinish.Presets,value);
            foreach(var (i,b) in _finishButtons)b.Classes.Set("accent",i==(preset<0?(int)FinishKind.Custom:preset));
            Preview();busy=false;
        }
        void Sync()
        {
            if(busy||!host.IsEffectivelyVisible||Doc() is not {} doc)return;
            var t=Scope(doc);
            if(!lastTargets.SequenceEqual(t.Ids))
            {
                lastTargets=t.Ids;
                reference=doc.Finishes;
                baseline=t.Active??CarFinish.Presets[0];
                compare.IsChecked=false;
                Preview();
            }
            var inherited=t.Ids.Count(id=>doc.Finishes?.Values.ContainsKey(id)!=true);
            string material=t.Active==null?"Brillant":Array.IndexOf(CarFinish.Presets,t.Active)<0?"Personnalisé · "+t.Active.Title:t.Active.Title;
            title.Text=(target.SelectedIndex==0?"Auto → ":"")+t.Label+(t.Ids.Length==0?"":" · "+
                (inherited==0?"Local":inherited==t.Ids.Length?"Hérité":"Mixte")+" · "+material);
            if(current!=t.Active&&t.Active!=null)Bind(t.Active);
            if(t.Active==null&&current!=CarFinish.Presets[0])Bind(CarFinish.Presets[0]);
            note.Text=FinishNotice(doc.Livery?.Game);
#if ODL_STUDIO_PRODUCT
            if(_studio007?.Car.Personal!=null)note.Text="Modèle libre sans surfaces qualifiées. Utilisez l’échantillon 2D.";
#endif
        }
        _syncFinishes=Sync;
        void Apply(CarFinish? value)
        {
            if(Doc() is not {} doc)return;
            var selection=Scope(doc);
            if(selection.Ids.Length==0){note.Text=selection.Label;Bind(current);return;}
            if(compare.IsChecked==true)compare.IsChecked=false;
            ApplyFinish(doc,selection.Ids,value,zone!=null&&selection.Ids.Contains(zone.Id)?zone:null);
            if(value!=null&&value!=current)Bind(value);
            Sync();
        }
        compare.IsCheckedChanged+=(_,_)=>{
#if ODL_STUDIO_PRODUCT
            _studio007?.CompareSurface(compare.IsChecked==true,reference);
#endif
            Preview();
        };
        target.SelectionChanged+=(_,_)=>Sync();
        host.DetachedFromVisualTree+=(_,_)=>compare.IsChecked=false;
        stack.Children.Add(WorkshopHeading("Matériaux et finitions",17));
        stack.Children.Add(target);stack.Children.Add(title);
        stack.Children.Add(new Border{CornerRadius=new CornerRadius(8),ClipToBounds=true,Child=sample});
        stack.Children.Add(compare);
        stack.Children.Add(WorkshopHeading("Finitions rapides",15));
        stack.Children.Add(tiles);
        foreach(var preset in CarFinish.Presets)
        {
            if(!FinishSwatches.TryGetValue(preset.Kind,out var bitmap))FinishSwatches[preset.Kind]=bitmap=FinishSample.Render(preset);
            var button=new Button{Padding=new Thickness(4),Margin=new Thickness(2),HorizontalAlignment=HorizontalAlignment.Stretch,
                HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=new StackPanel{Spacing=3,Children={
                    new Border{Child=new Image{Source=bitmap,Stretch=Stretch.UniformToFill,Height=72},CornerRadius=new CornerRadius(6),ClipToBounds=true},
                    new TextBlock{Text=preset.Title,FontWeight=FontWeight.SemiBold,FontSize=12,HorizontalAlignment=HorizontalAlignment.Center}}}};
            button.Click+=(_,_)=>Apply(preset);
            Avalonia.Automation.AutomationProperties.SetName(button,preset.Title);
            tiles.Children.Add(button);_finishButtons[(int)preset.Kind]=button;
        }
        stack.Children.Add(WorkshopButton("Hériter du matériau du parent",()=>Apply(null)));
        void Add(string name,Func<CarFinish,int> get,Func<CarFinish,int,CarFinish> set,int max=100)
        {
            var label=new TextBlock{FontSize=12};
            var bar=new Slider{Minimum=0,Maximum=max,TickFrequency=1,IsSnapToTickEnabled=true,MinHeight=22};
            sliders[name]=(bar,label,get);
            settings.Children.Add(label);settings.Children.Add(bar);
            bar.ValueChanged+=(_,_)=>{if(!busy)Apply(set(current,(int)Math.Round(bar.Value)));};
        }
        Add("Brillance",f=>100-f.Rough,(f,v)=>f with{Rough=100-v});
        Add("Rugosité",f=>f.Rough,(f,v)=>f with{Rough=v});
        Add("Métallisation",f=>f.Metal,(f,v)=>f with{Metal=v});
        Add("Vernis",f=>f.Coat,(f,v)=>f with{Coat=v});
        Add("Rugosité du vernis",f=>f.CoatRough,(f,v)=>f with{CoatRough=v});
        Add("Réflexion",f=>f.Reflect,(f,v)=>f with{Reflect=v});
        Add("Intensité de l’effet",f=>f.Strength,(f,v)=>f with{Strength=v});
        Add("Taille des flocons / tissage",f=>f.GrainSize,(f,v)=>f with{GrainSize=v});
        Add("Densité des flocons",f=>f.Density,(f,v)=>f with{Density=v});
        Add("Orientation",f=>f.Angle,(f,v)=>f with{Angle=v},180);
        settings.Children.Add(WorkshopSecondary("Teinte des particules, de la nacre ou du chrome"));
        settings.Children.Add(tint);
        settings.Children.Add(WorkshopButton("Appliquer la teinte",()=>{
            try{var value=current with{Tint=tint.Text?.Trim()??""};value.Validate();Apply(value);}
            catch(InvalidDataException){note.Text="Saisissez une couleur #RRGGBB.";}
        }));
        settings.Children.Add(WorkshopButton("Flocons bordeaux · LMU",()=>Apply(CarFinish.Presets[3] with{Tint="#510000"})));
        settings.Children.Add(WorkshopSecondary("Carbone · tissage simulé"));
        settings.Children.Add(LiveryRow(WorkshopButton("Mat",()=>Apply(current with{Kind=FinishKind.Carbon,Coat=0,Rough=82})),
            WorkshopButton("Satiné",()=>Apply(current with{Kind=FinishKind.Carbon,Coat=25,Rough=48,CoatRough=34})),
            WorkshopButton("Verni",()=>Apply(current with{Kind=FinishKind.Carbon,Coat=100,Rough=38,CoatRough=8}))));
        settings.Children.Add(WorkshopButton("Texture de rugosité…",async ()=>await FinishTask(async ()=>{
            var input=await StorageProvider.OpenFilePickerAsync(new(){Title="Texture · canal rouge",FileTypeFilter=[new("Texture"){Patterns=["*.png","*.dds","*.jpg","*.webp"]}]});
            if(input.FirstOrDefault()?.TryGetLocalPath() is not {} path)return;
            var grain=await Task.Run(()=>{
                var p=((ImageShape)new RasterImporter().Import(path).ActiveLayer.Shapes.Single()).Pixels;
                var red=new byte[p.Width*p.Height];
                for(int i=0;i<red.Length;i++)red[i]=p.Rgba[i*4];
                return new FinishGrain(p.Width,p.Height,red);
            });
            Apply(current with{Texture=grain});
        })));
        settings.Children.Add(WorkshopButton("Retirer la texture",()=>Apply(current with{Texture=null})));
        _finishSettings=new Expander{Header="Réglages",Content=settings};
        stack.Children.Add(_finishSettings);
        _materialShelf=new Expander{Header="Bibliothèque personnelle"};
        _materialShelf.Expanding+=(_,_)=>_materialShelf.Content=FinishShelf(()=>current,Apply);
        stack.Children.Add(_materialShelf);
        _mapShelf=new Expander{Header="Cartes techniques"};
        _mapShelf.Expanding+=(_,_)=>_mapShelf.Content=FinishMapPanel();
        stack.Children.Add(_mapShelf);
        stack.Children.Add(note);
        Bind(current);
        return stack;
    }

    private async Task FinishTask(Func<Task> task)
    {
        try{await task();}
        catch(Exception e){await ShowMessage("Matériaux et finitions",e.Message);}
    }
}
