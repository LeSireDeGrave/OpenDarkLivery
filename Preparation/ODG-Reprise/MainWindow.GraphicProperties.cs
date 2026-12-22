// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.VisualTree;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private GraphicStack? _styleClipboard;
    private void AddAdjustmentLayer(GraphicKind kind)
    {
        if(IsFinalArtworkPreview||_viewModel?.Document is not Document {Livery:{} p} doc)return;
        var layer=new Layer(GraphicOperation.Labels[(int)kind]);
        var effect=new LayerComposition(Graphics:new([new(kind)],true));
        if(_pixelSelection is {} selected)
        {
            if(selected.IsEmpty||RasterSize(p)!=(selected.Width,selected.Height)||!ActiveUvIslandsMatch(doc,p))
            { CreationHint("Recréez la sélection dans cet atlas.");return; }
            var alpha=ProtectRasterScope(doc,p,RasterSize(p),selected.Coverage);
            var mask=new ImageShape(ImagePixels.CompressRgba(selected.Width,selected.Height,MaskRgba(alpha)),
                new Core.Point(doc.PageBounds.CenterX,doc.PageBounds.CenterY),null,"Masque de composition")
                {IsLocked=true,IsVisible=false};
            mask.Resize(doc.PageBounds.Width,doc.PageBounds.Height);
            layer.AddShape(mask);
            effect=effect with {Mask=mask.Id};
        }
        EditRasterLayerPresence(doc,p,layer,doc.Layers.Count,WithRasterSettings(p,new(layer.Id,Composition:effect)),true);
        SelectRasterLayer(layer);
        _rasterTarget=null;
    }

    private Control GraphicProperties(GraphicStack? initial,Action<GraphicStack?> apply,Image? preview=null)
    {
        var stack=initial??new GraphicStack([]);
        int selectedCategory=0;
        int selectedOperation=stack.Items.Length-1;
        var body=new StackPanel{Spacing=5};
        var gallery=new ContentControl();
        var workspace=new Grid{RowDefinitions=new("Auto,*"),RowSpacing=10};
        if(preview!=null)
        {
            workspace.Children.Add(gallery);
            var scroll=new ScrollViewer{Content=body};
            Grid.SetRow(scroll,1);workspace.Children.Add(scroll);
        }
        var expander=new Expander{Header="Effets et réglages",Content=preview==null?body:null,IsExpanded=stack.Adjustment};
        void Store(GraphicStack next)
        {
            if(!next.Valid){CreationHint("Vérifiez les couleurs et les valeurs des effets.");return;}
            stack=next;
            apply(!next.Adjustment&&next.Items.Length==0&&next.Content==100?null:next);
            Render();
        }
        void Render()
        {
            body.Children.Clear();
            var categories=new TabControl();
            foreach(var (title,first,last) in new[]{
                ("Couleur",GraphicKind.Light,GraphicKind.Map),("Filtres",GraphicKind.Blur,GraphicKind.Edges),
                ("Effets",GraphicKind.Inside,GraphicKind.Texture),("Forme",GraphicKind.Warp,GraphicKind.Distort)})
            {
                var choices=new Avalonia.Controls.Primitives.UniformGrid{Columns=preview==null?2:3};
                for(int n=(int)first;n<=(int)last;n++)
                {
                    var kind=(GraphicKind)n;
                    var label=GraphicOperation.Labels[n];
                    var button=WorkshopButton(label,()=>{
                        selectedOperation=stack.Items.Length;
                        Store(stack with {Items=[..stack.Items,new(kind)]});
                    });
                    button.Height=66;button.Margin=new Thickness(3);
                    button.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch;
                    button.HorizontalContentAlignment=Avalonia.Layout.HorizontalAlignment.Center;
                    button.Classes.Set("accent",selectedOperation>=0 && selectedOperation<stack.Items.Length && stack.Items[selectedOperation].Kind==kind);
                    Control symbol;
                    if(kind>=GraphicKind.Blur && kind<=GraphicKind.Texture)
                    {
                        var sample=new Image{Width=92,Height=36};
                        var example=new GraphicOperation(kind,Amount:50,Radius:10,
                            First:kind is GraphicKind.Glow or GraphicKind.InnerGlow?"#FFDB84":"#27364A");
                        sample.AttachedToVisualTree+=(_,_)=>sample.Source=PresetImage(new(Guid.Empty,label,title,false,null,new([example])),1);
                        sample.DetachedFromVisualTree+=(_,_)=>{
                            var bitmap=sample.Source as IDisposable;
                            sample.Source=null;
                            bitmap?.Dispose();
                        };
                        symbol=sample;
                    }
                    else symbol=new Views.OpenDarkIcon{Width=20,Height=20,Key=kind switch{
                        GraphicKind.Light=>"sun",GraphicKind.Hue=>"palette",GraphicKind.Levels=>"list",
                        GraphicKind.Curve=>"polyline",GraphicKind.Balance=>"settings",GraphicKind.Exposure=>"speed",
                        GraphicKind.Vibrance=>"fill",GraphicKind.Mono=>"swatches",GraphicKind.Threshold=>"stroke",
                        GraphicKind.Negative=>"arrows-opposite",GraphicKind.Replace=>"eyedropper",GraphicKind.Map=>"gradient",
                        GraphicKind.Warp=>"stained-glass",GraphicKind.Crop=>"scan",GraphicKind.Perspective=>"cube",_=>"shapes"}};
                    button.Content=new StackPanel{Spacing=3,Children={symbol,new TextBlock{Text=label,TextWrapping=Avalonia.Media.TextWrapping.Wrap,TextAlignment=Avalonia.Media.TextAlignment.Center}}};
                    Avalonia.Automation.AutomationProperties.SetName(button,label);
                    choices.Children.Add(button);
                }
                categories.Items.Add(new TabItem{Header=title,Content=choices,FontSize=13,Padding=new Thickness(9,4)});
            }
            categories.SelectedIndex=selectedCategory;
            categories.SelectionChanged+=(_,_)=>{if(categories.SelectedIndex>=0)selectedCategory=categories.SelectedIndex;};
            if(preview==null)body.Children.Add(categories);
            else gallery.Content=categories;
            selectedOperation=Math.Clamp(selectedOperation,-1,stack.Items.Length-1);
            if(!stack.Adjustment)
            {
                var content=new NumericUpDown{Minimum=0,Maximum=100,Value=stack.Content};
                if(preview==null)body.Children.Add(LiveryRow(WorkshopSecondary("Contenu (%)"),content,
                    WorkshopButton("Appliquer",()=>Store(stack with {Content=(int)(content.Value??100)}))));
                else
                {
                    content.ValueChanged+=(_,_)=>{stack=stack with {Content=(int)(content.Value??100)};apply(stack);};
                    body.Children.Add(LiveryRow(WorkshopSecondary("Contenu (%)"),content));
                }
            }
            foreach(var (op,index) in stack.Items.Select((op,i)=>(op,i)))
            {
                var editor=new StackPanel{Spacing=4};
                void AddBoard(Canvas board,int inset)
                {
                    if(preview?.Source!=null)
                    {
                        var picture=new Image{Width=240-inset*2,Height=240-inset*2,Stretch=Avalonia.Media.Stretch.Fill,IsHitTestVisible=false};
                        picture.Bind(Image.SourceProperty,preview.GetObservable(Image.SourceProperty));
                        board.Background=Avalonia.Media.Brushes.Transparent;
                        editor.Children.Add(new Grid{Children={picture,board}});
                    }
                    else editor.Children.Add(board);
                }
                var active=new CheckBox{Content=op.Title,IsChecked=op.Enabled};
                void Update(GraphicOperation value)
                {
                    var copy=stack.Items.ToArray();copy[index]=value;Store(stack with {Items=copy});
                }
                active.IsCheckedChanged+=(_,_)=>Update(stack.Items[index] with {Enabled=active.IsChecked==true});
                void Move(int offset)
                {
                    int dest=index+offset;
                    if((uint)dest>=stack.Items.Length)return;
                    var copy=stack.Items.ToArray();(copy[index],copy[dest])=(copy[dest],copy[index]);
                    selectedOperation=dest;
                    Store(stack with {Items=copy});
                }
                body.Children.Add(LiveryRow(active,WorkshopButton("↑",()=>Move(-1)),WorkshopButton("↓",()=>Move(1)),
                    WorkshopButton("Retirer",()=>Store(stack with {Items=stack.Items.Where((_,i)=>i!=index).ToArray()}))));
                NumericUpDown Input(string label,int value,int min,int max)
                {
                    var input=new NumericUpDown{Minimum=min,Maximum=max,Value=value,Width=114,Increment=1};
                    if(preview==null)editor.Children.Add(LiveryRow(WorkshopSecondary(label),input));
                    else
                    {
                        var slider=new Slider{Minimum=min,Maximum=max,Value=value,Width=110,TickFrequency=1,IsSnapToTickEnabled=true};
                        slider.ValueChanged+=(_,_)=>input.Value=(decimal)Math.Round(slider.Value);
                        input.ValueChanged+=(_,_)=>slider.Value=(double)(input.Value??0);
                        editor.Children.Add(LiveryRow(WorkshopSecondary(label),slider,input));
                    }
                    return input;
                }
                var amount=Input(op.Kind switch {
                    GraphicKind.Light=>"Luminosité",GraphicKind.Crop=>"Marges X",GraphicKind.Balance=>"Rouge",
                    GraphicKind.Shadow or GraphicKind.InnerShadow=>"Distance",GraphicKind.Levels=>"Noir",
                    GraphicKind.Replace=>"Tolérance",_=>"Intensité"},op.Amount,-100,100);
                var second=Input(op.Kind switch {GraphicKind.Light=>"Contraste",GraphicKind.Hue=>"Saturation",
                    GraphicKind.Balance=>"Bleu",GraphicKind.Crop=>"Marges Y",_=>"Blanc · retrait"},op.Secondary,-100,100);
                var radius=Input("Rayon (px)",op.Radius,1,32);
                var angle=Input("Angle (°)",op.Angle,-180,180);
                var opacity=Input("Opacité (%)",op.Opacity,0,100);
                var first=new TextBox{Text=op.First,Width=110};var last=new TextBox{Text=op.Second,Width=110};
                editor.Children[0].IsVisible=op.Kind is GraphicKind.Light or GraphicKind.Levels or GraphicKind.Curve or GraphicKind.Balance
                    or GraphicKind.Exposure or GraphicKind.Vibrance or GraphicKind.Threshold or GraphicKind.Replace or GraphicKind.Crop
                    or GraphicKind.Sharpen or GraphicKind.Denoise or GraphicKind.Noise or GraphicKind.Posterize or GraphicKind.Edges
                    or GraphicKind.Shadow or GraphicKind.InnerShadow or GraphicKind.Bevel or GraphicKind.Texture;
                editor.Children[1].IsVisible=op.Kind is GraphicKind.Light or GraphicKind.Levels or GraphicKind.Balance or GraphicKind.Hue or GraphicKind.Crop;
                editor.Children[2].IsVisible=op.Kind is GraphicKind.Blur or GraphicKind.Sharpen or GraphicKind.Denoise or GraphicKind.Edges
                    or >=GraphicKind.Inside and <=GraphicKind.Bevel or GraphicKind.Pattern;
                editor.Children[3].IsVisible=op.Kind is GraphicKind.Hue or GraphicKind.Shadow or GraphicKind.InnerShadow
                    or GraphicKind.Bevel or GraphicKind.Pattern or GraphicKind.Gradient;
                if(op.Kind is GraphicKind.Replace or GraphicKind.Map or >=GraphicKind.Inside and <=GraphicKind.Pattern)
                {
                    last.IsVisible=op.Kind is GraphicKind.Map or GraphicKind.Replace or GraphicKind.Bevel or GraphicKind.Gradient or GraphicKind.Pattern;
                    Control Picker(TextBox field)
                    {
                        var picker=new Views.CompactColorPickerControl{ColorHex=field.Text!,IsVisible=field.IsVisible};
                        picker.PropertyChanged+=(_,e)=>{if(e.Property==Views.CompactColorPickerControl.ColorHexProperty)field.Text=picker.ColorHex;};
                        return picker;
                    }
                    editor.Children.Add(preview==null?LiveryRow(first,last):new StackPanel{Spacing=4,Children={Picker(first),Picker(last)}});
                }
                var blend=new ComboBox{ItemsSource=ViewModels.ImagePaletteViewModel.BlendNames,SelectedIndex=(int)op.Blend};
                if(op.Kind is >=GraphicKind.Inside and <=GraphicKind.Texture)
                    editor.Children.Add(LiveryRow(WorkshopSecondary("Fusion"),blend));
                int[]? controls=null;
                if(op.Kind is GraphicKind.Crop or GraphicKind.Curve or GraphicKind.Balance)
                {
                    editor.Children[0].IsVisible=editor.Children[1].IsVisible=false;
                    controls=op.EditControls();
                    if(op.Kind==GraphicKind.Crop)
                    {
                        Action refresh=()=>{};
                        var inputs=new NumericUpDown[4];
                        string[] names=["Gauche","Haut","Droite","Bas"];
                        for(int n=0;n<4;n++)
                        {
                            int i=n;
                            var field=inputs[i]=Input(names[i]+" (%)",0,0,100);
                            field.Increment=.1m;field.Value=controls[i]/100m;
                            field.ValueChanged+=(_,_)=>{controls[i]=(int)((field.Value??0)*100);refresh();};
                        }
                        AddBoard(GraphicHandles([0,2,6,8],i=>new(10+controls[i%3]*.022,10+controls[i/3+1]*.022),
                            (i,x,y)=>{
                                int a=i%3,b=i/3+1;
                                inputs[a].Value=(decimal)Math.Clamp(Math.Round((x-10)/.022),a==0?0:controls[0]+1,a==0?controls[2]-1:10000)/100;
                                inputs[b].Value=(decimal)Math.Clamp(Math.Round((y-10)/.022),b==1?0:controls[1]+1,b==1?controls[3]-1:10000)/100;
                            },draw=>refresh=draw),10);
                    }
                    else
                    {
                        bool curve=op.Kind==GraphicKind.Curve;
                        var band=new ComboBox{ItemsSource=curve?new[]{"RVB","Rouge","Vert","Bleu"}:new[]{"Ombres","Tons moyens","Hautes lumières"},SelectedIndex=0};
                        editor.Children.Add(band);
                        int count=curve?9:3;
                        string[] axes=["Cyan / rouge","Magenta / vert","Jaune / bleu"];
                        var fields=new NumericUpDown[count];
                        for(int n=0;n<count;n++)
                        {
                            int i=n;
                            var field=fields[i]=Input(curve?"Entrée "+Math.Min(255,i*32):axes[i],controls[i],curve?0:-100,curve?255:100);
                            field.ValueChanged+=(_,_)=>{if(band.SelectedIndex>=0)controls[band.SelectedIndex*count+i]=(int)(field.Value??0);};
                        }
                        band.SelectionChanged+=(_,_)=>{if(band.SelectedIndex>=0)for(int j=0;j<count;j++)fields[j].Value=controls[band.SelectedIndex*count+j];};
                    }
                }
                var grid=op.Grid?.ToArray();
                if(op.Kind is GraphicKind.Warp or GraphicKind.Distort or GraphicKind.Perspective)
                {
                    grid??=new int[18];
                    editor.Children.Add(WorkshopSecondary("Déplacez les poignées ou ajustez leur position en pixels."));
                    string[] labels=["Haut gauche","Haut","Haut droit","Gauche","Centre","Droite","Bas gauche","Bas","Bas droit"];
                    int[] indices=op.Kind==GraphicKind.Warp?[0,1,2,3,4,5,6,7,8]:[0,2,6,8];
                    var point=new ComboBox{ItemsSource=indices.Select(i=>labels[i]).ToArray(),SelectedIndex=0};
                    editor.Children.Add(point);
                    var x=Input("X",grid[0],-128,128);var y=Input("Y",grid[1],-128,128);
                    point.SelectionChanged+=(_,_)=>{if(point.SelectedIndex>=0){x.Value=grid[indices[point.SelectedIndex]*2];y.Value=grid[indices[point.SelectedIndex]*2+1];}};
                    Action refresh=()=>{};
                    x.ValueChanged+=(_,_)=>{if(point.SelectedIndex>=0)grid[2*indices[point.SelectedIndex]]=(int)(x.Value??0);refresh();};
                    y.ValueChanged+=(_,_)=>{if(point.SelectedIndex>=0)grid[2*indices[point.SelectedIndex]+1]=(int)(y.Value??0);refresh();};
                    double Origin(int n)=>44+76*n;
                    AddBoard(GraphicHandles(indices,i=>new(Origin(i%3)+grid[i*2]*.27,Origin(i/3)+grid[i*2+1]*.27),
                        (i,u,v)=>{
                            point.SelectedIndex=Array.IndexOf(indices,i);
                            x.Value=(int)Math.Clamp(Math.Round((u-Origin(i%3))/.27),-128,128);
                            y.Value=(int)Math.Clamp(Math.Round((v-Origin(i/3))/.27),-128,128);
                        },draw=>refresh=draw),44);
                }
                GraphicOperation Draft()=>op with {
                    Controls=controls?.ToArray(),Blend=(RasterBlend)blend.SelectedIndex,
                    Amount=(int)(amount.Value??0),Secondary=(int)(second.Value??0),Radius=(int)(radius.Value??1),
                    Angle=(int)(angle.Value??0),Opacity=(int)(opacity.Value??100),First=first.Text??"",Second=last.Text??"",Grid=grid?.ToArray()};
                void RefreshDraft()
                {
                    if(preview==null||!editor.IsAttachedToVisualTree())return;
                    var next=Draft();
                    if(!next.Valid)return;
                    var items=stack.Items.ToArray();items[index]=next;
                    stack=stack with {Items=items};apply(stack);
                }
                if(preview!=null)
                {
                    editor.AddHandler(NumericUpDown.ValueChangedEvent,(_,_)=>RefreshDraft());
                    first.TextChanged+=(_,_)=>RefreshDraft();last.TextChanged+=(_,_)=>RefreshDraft();
                    blend.SelectionChanged+=(_,_)=>RefreshDraft();
                }
                var reset=WorkshopButton("Réinitialiser",()=>Update(new(op.Kind)));
                editor.Children.Add(preview==null?LiveryRow(WorkshopButton("Appliquer",()=>Update(Draft())),reset):reset);
                if(preview==null)body.Children.Add(new Expander{Header="Modifier · "+op.Title,Content=editor,IsExpanded=index==stack.Items.Length-1});
                else if(index==selectedOperation)body.Children.Add(editor);
                else body.Children.Add(WorkshopButton("Modifier · "+op.Title,()=>{selectedOperation=index;Render();}));
            }
            var styles=new Avalonia.Controls.Primitives.UniformGrid{Columns=preview==null?1:3};
            styles.Children.Add(WorkshopButton("Copier le style",()=>_styleClipboard=stack));
            styles.Children.Add(WorkshopButton("Coller le style",()=>{if(_styleClipboard is {} copied)Store(copied with {Adjustment=stack.Adjustment});}));
            styles.Children.Add(PresetShelf(false,()=>stack,s=>Store(s with {Adjustment=stack.Adjustment})));
            foreach(var command in styles.Children){command.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch;command.Margin=new Thickness(3);}
            body.Children.Add(styles);
        }
        Render();return preview==null?expander:workspace;
    }

    private sealed record ToolPreset(Guid Id,string Name,string Category,bool Favorite,RasterBrush? Brush,GraphicStack? Style);
    private Control PresetShelf(bool brush,Func<GraphicStack>? current=null,Action<GraphicStack>? apply=null)
    {
        var panel=new StackPanel{Spacing=5,Width=255};
        var path=Path.Combine(PersonalLibrary.Root,"tools-v1.json");
        var name=new TextBox{PlaceholderText="Nom"};
        var category=new TextBox{PlaceholderText="Catégorie"};
        var search=new TextBox{PlaceholderText="Rechercher un nom ou une catégorie"};
        var favorite=new CheckBox{Content="Favori"};
        var favorites=new CheckBox{Content="Favoris uniquement"};
        var preview=new Image{Height=64,Stretch=Avalonia.Media.Stretch.Uniform};
        var entries=new ComboBox{MaxWidth=250};
        var hint=WorkshopSecondary("");
        ToolPreset[] shown=[];
        ToolPreset[] Load()
        {
            if(!File.Exists(path))return [];
            var items=JsonSerializer.Deserialize<ToolPreset[]>(File.ReadAllBytes(path))??throw new InvalidDataException();
            if(items.Any(p=>p==null||p.Id==Guid.Empty||string.IsNullOrWhiteSpace(p.Name)||p.Category==null||
                (p.Brush==null)==(p.Style==null)||p.Style is {Valid:false}||
                p.Brush is {} b&&b is not { Diameter:>=1 and <=1024, Spacing:>=.05 and <=1.5, Density:>=1 and <=96,
                    Opacity:>=0 and <=1,Hardness:>=0 and <=1,Flow:>=0 and <=1,Scatter:>=0 and <=1 }))
                throw new InvalidDataException("Préréglage invalide. Bibliothèque conservée.");
            return items;
        }
        void Refresh()
        {
            try
            {
                shown=Load().Where(p=>(p.Brush!=null)==brush&&(favorites.IsChecked!=true||p.Favorite)&&(p.Name+" "+p.Category).Contains(search.Text??"",StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(p=>p.Favorite).ThenBy(p=>p.Name).ToArray();
                entries.ItemsSource=shown.Select(p=>(p.Favorite?"★ ":"")+p.Name+" · "+p.Category).ToArray();
            }
            catch(Exception e){hint.Text=e.Message;}
        }
        ToolPreset? Pick()=>entries.SelectedIndex is var i&&(uint)i<shown.Length?shown[i]:null;
        entries.SelectionChanged+=(_,_)=>{
            var prior=preview.Source as IDisposable;preview.Source=null;prior?.Dispose();
            if(Pick() is not {} p)return;
            try{preview.Source=PresetImage(p);}catch(Exception e){hint.Text=e.Message;return;}
            name.Text=p.Name;category.Text=p.Category;favorite.IsChecked=p.Favorite;
            hint.Text=p.Brush is {} b?$"{b.Diameter} px · {b.Opacity:P0}":string.Join(", ",p.Style?.Items.Select(o=>o.Title)??[]);
        };
        search.TextChanged+=(_,_)=>Refresh();
        favorites.IsCheckedChanged+=(_,_)=>Refresh();
        void Save(bool update,bool delete=false,bool metadataOnly=false)
        {
            if(update&&Pick()==null||!delete&&string.IsNullOrWhiteSpace(name.Text))return;
            var id=update?Pick()!.Id:Guid.NewGuid();
            try
            {
                var list=Load().Where(p=>p.Id!=id).ToList();
                if(!delete)
                {
                    var value=metadataOnly?Pick()!:new ToolPreset(id,"","",false,brush?_rasterBrush:null,current?.Invoke());
                    value=value with {Name=name.Text!.Trim(),Category=category.Text?.Trim()??"",Favorite=favorite.IsChecked==true};
                    if(list.Any(p=>p.Name==value.Name&&p.Category==value.Category&&(p.Brush!=null)==brush))
                        throw new IOException("Ce nom existe déjà dans la catégorie.");
                    list.Add(value);
                }
                Directory.CreateDirectory(PersonalLibrary.Root);
                var tmp=path+"."+Guid.NewGuid()+".tmp";
                try{File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(list));File.Move(tmp,path,true);}
                finally{File.Delete(tmp);}
                Refresh();hint.Text="Bibliothèque mise à jour.";
            }
            catch(Exception e){hint.Text=e.Message;}
        }
        panel.Children.Add(search);panel.Children.Add(favorites);panel.Children.Add(entries);panel.Children.Add(preview);panel.Children.Add(hint);
        panel.Children.Add(WorkshopButton("Utiliser",()=>{
            if(Pick()?.Brush is {} b){_rasterBrush=b;if(_rasterContext!=null&&RasterActive)BuildRasterContext();hint.Text="Pinceau chargé.";}
            else if(Pick()?.Style is {Valid:true} s)apply?.Invoke(s);
        }));
        panel.Children.Add(name);panel.Children.Add(category);panel.Children.Add(favorite);
        panel.Children.Add(WorkshopButton("Renommer, classer ou marquer",()=>Save(true,metadataOnly:true)));
        panel.Children.Add(LiveryRow(WorkshopButton("Créer",()=>Save(false)),WorkshopButton("Actualiser",()=>Save(true)),
            WorkshopButton("Supprimer",()=>Save(true,true))));
        var button=new Button{Content=brush?"Pinceaux personnels":"Styles personnels"};
        var flyout=new Flyout{Content=panel};
        flyout.Opening+=(_,_)=>Refresh();
        flyout.Closed+=(_,_)=>{var old=preview.Source as IDisposable;preview.Source=null;old?.Dispose();};
        button.Flyout=flyout;return button;
    }

    private static Avalonia.Media.Imaging.Bitmap PresetImage(ToolPreset preset,double scale=.1)
    {
        using var bitmap=new SkiaSharp.SKBitmap(200,64,SkiaSharp.SKColorType.Rgba8888,SkiaSharp.SKAlphaType.Premul);
        using var canvas=new SkiaSharp.SKCanvas(bitmap);
        canvas.Clear();
        using var pen=new SkiaSharp.SKPaint{Color=SkiaSharp.SKColors.CornflowerBlue,IsAntialias=true};
        if(preset.Brush is {} brush)
        {
            float radius=(float)Math.Clamp(brush.Diameter/2,1,25);
            pen.Color=pen.Color.WithAlpha((byte)(255*brush.Opacity*brush.Flow));
            using var blur=SkiaSharp.SKMaskFilter.CreateBlur(SkiaSharp.SKBlurStyle.Normal,(float)Math.Max(.1,(1-brush.Hardness)*radius*.4));
            pen.MaskFilter=blur;
            for(double x=26;x<=174;x+=Math.Max(1,2*radius*brush.Spacing))canvas.DrawCircle((float)x,32,radius,pen);
        }
        else if(preset.Style is {} style)
        {
            canvas.DrawRoundRect(22,12,105,38,10,10,pen);pen.Color=SkiaSharp.SKColors.Gold;canvas.DrawCircle(148,32,22,pen);
            GraphicRendering.Apply(bitmap,style,new(0,0,200,64),200,64,scale);
        }
        using var data=bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
        using var stream=data.AsStream();
        return new(stream);
    }
}
