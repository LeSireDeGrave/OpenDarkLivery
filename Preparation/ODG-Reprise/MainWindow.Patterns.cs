// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using P=OpenDarkLivery.Candidate.Core.Point;
using Color=OpenDarkLivery.Candidate.Core.VectorColor;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    const string PatternTitle="Répétitions et motifs";
    static readonly string[] Modes=["Ligne","Grille","Cercle","Chemin","Motif"];
    int _mode9=4,_tile9;
    readonly Dictionary<string,double> _v9=new();
    readonly StackPanel _fields9=new(){Spacing=5};
    readonly TextBlock _hint9=new(){TextWrapping=TextWrapping.Wrap};
    readonly Border _demo9=new(){Height=155,CornerRadius=new CornerRadius(8),ClipToBounds=true};
    readonly TextBox _front9=new(){Text="#E32142",Width=110},_back9=new(){Text="#242630",Width=110};
    readonly TextBox _palette9=new(){PlaceholderText="HEX séparés par des espaces"};
    readonly TextBox _title9=new(){PlaceholderText="Nom dans la bibliothèque"};
    readonly ComboBox _inkA9=new(),_inkB9=new();
    readonly CheckBox _alternate9=new(){Content="Retourner une instance sur deux"},_reverse9=new(){Content="Inverser le sens"},_random9=new(){Content="Couleurs aléatoires"},_aspect9=new(){Content="Conserver les proportions",IsChecked=true};
    readonly ComboBox _orientation9=new(){ItemsSource=new[]{"Fixe","Radiale / suivre le chemin","Tangentielle"},SelectedIndex=0};
    readonly ComboBox _anchor9=new(){ItemsSource=new[]{"Ancrer le début","Centrer la série","Ancrer la fin"},SelectedIndex=0};
    IShape? _guide9;
    bool _loading9;
    double N(string id,double fallback=0)=>_v9.GetValueOrDefault(id,fallback);
    void OpenPatterns(){DockShell.ShowPanel("array");LoadPatternSelection();}
    void Run9(Action action){try{_hint9.Text="";action();}catch(Exception e){_hint9.Text=e.Message;}}
    Button B9(string label,Action run,string? hint=null){
        var b=new Button{Content=label,Margin=new Thickness(2),Padding=new Thickness(7,5)};
        ToolTip.SetTip(b,hint??label);b.Click+=(_,_)=>Run9(run);return b;
    }
    static WrapPanel Row9(params Control[] controls){var r=new WrapPanel();foreach(var c in controls)r.Children.Add(c);return r;}
    static TextBlock T9(string t)=>new(){Text=t,TextWrapping=TextWrapping.Wrap,FontWeight=FontWeight.SemiBold};
    Control BuildPatterns(){
        var modes=new WrapPanel();
        string[] icons=["↗","▦","◌","∿","▧"];
        for(int i=0;i<5;i++){
            int k=i;var b=B9(icons[i]+" "+Modes[i],()=>{_mode9=k;Fields9();});modes.Children.Add(b);
        }
        foreach(var box in new[]{_front9,_back9})box.TextChanged+=(_,_)=>Preview9();
        foreach(var combo in new[]{_inkA9,_inkB9})combo.SelectionChanged+=(_,_)=>Preview9();
        foreach(var option in new[]{_aspect9,_random9,_alternate9,_reverse9})option.IsCheckedChanged+=(_,_)=>Preview9();
        _palette9.TextChanged+=(_,_)=>Preview9();
        _anchor9.SelectionChanged+=(_,_)=>Preview9();
        _orientation9.SelectionChanged+=(_,_)=>Preview9();
        _arrayPanel!.MaxHeight=480;
        var save=B9("Enregistrer dans Motifs",()=>{});
        save.Click+=async (_,_)=>{
            try{
                var shapes=_selectionService.GetSelectedShapes().ToArray();
                if(shapes.Length==0)throw new InvalidOperationException("Sélectionnez un objet.");
                await PersonalLibrary.AddAsync(PersonalLibraryContent.Capture(_viewModel!.Document,shapes),string.IsNullOrWhiteSpace(_title9.Text)?Modes[_mode9]:_title9.Text,"Motifs","",_personalLibraryLifetime.Token);
                _hint9.Text="Enregistré dans Motifs";LibraryPanel.Start(LibraryPanel.ReloadAsync);
            }catch(Exception e){_hint9.Text=e.Message;}
        };
        var body=new StackPanel{Spacing=6,Margin=new Thickness(9),Children={
            T9(PatternTitle),modes,_demo9,_hint9,
            Row9(B9("Appliquer",Apply9),B9("Annuler les réglages",LoadPatternSelection)),
            _fields9,new Expander{Header="Maître et conversion",Content=new StackPanel{Children={
                Row9(B9("Éditer la source",EnterSelectedGroup),B9("Dissocier tout",ConvertDynamicArray)),_arrayPanel}}},
            new Expander{Header="Bibliothèque personnelle",Content=new StackPanel{Children={_title9,Row9(save,B9("Bibliothèque",OpenPersonalLibrary))}}}}};
        return new ScrollViewer{Content=body,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
    }
    void LoadPatternSelection(){
        if(_arrayPanel==null||_viewModel==null||_loading9||!DockShell.IsPanelPresented("array")&&SelectedDynamicArray==null)return;
        _loading9=true;
        try{
            _v9.Clear();_guide9=null;_palette9.Text="";
            var array=SelectedDynamicArray;
            var style=_selectionService.GetSelectedShapes().FirstOrDefault()?.VisualStyle;
            var inks=((Document)_viewModel.Document).GlobalColors;
            void Inks(ComboBox combo,InkKey? key){
                combo.ItemsSource=new[]{"Indépendante"}.Concat(inks.Select(x=>"🔗 "+x.Name)).ToArray();
                combo.SelectedIndex=Array.FindIndex(inks,c=>c.Id==key?.Id)+1;
            }
            Inks(_inkA9,style?.FillKey);Inks(_inkB9,style?.Pattern?.Key);
            _anchor9.SelectedIndex=0;
            if(array!=null){
                var p=array.Parameters;var d=p.Layout??new Distribution{Mode=p.Mode==DynamicRepeatMode.Circular?"Cercle":"Grille",Step=array.StepX,Rise=array.StepY};
                _mode9=Array.IndexOf(Modes,d.Mode);
                _v9["Progression X"]=d.DriftX;_v9["Progression Y"]=d.DriftY;
                _anchor9.SelectedIndex=(int)Math.Clamp(d.Anchor*2,0,2);
                foreach(var (key,value) in new (string,double)[]{("Nombre",p.Mode==DynamicRepeatMode.Circular?p.InstanceCount:p.Columns),("Lignes",p.Rows),("Pas",d.Step),("Pas Y",d.Rise),("Angle",d.Angle),("Décalage lignes",d.Stagger),("Décalage colonnes",d.Shift),("Rayon",p.Radius),("Centre X",array.CircleCentre.X),("Centre Y",array.CircleCentre.Y),("Départ",p.StartAngle),("Arc",p.TotalAngle),("Rotation",d.Rotation),("Rotation par pas",d.Turn),("Échelle %",d.Scale*100),("Échelle finale %",d.EndScale*100),("Opacité finale %",d.EndOpacity*100),("Pas progressif",d.Acceleration),("Marge début",d.Start),("Marge fin",d.End),("Latéral",d.Side),("Position ±",d.Jitter),("Angle ±",d.Spin),("Taille ± %",d.SizeNoise*100),("Opacité ± %",d.Fade*100),("Graine",d.Seed)})_v9[key]=value;
                _orientation9.SelectedIndex=d.Orientation;_alternate9.IsChecked=d.Alternate;_reverse9.IsChecked=_mode9==2?!p.Clockwise:d.Reverse;
                _palette9.Text=string.Join(" ",d.Palette);_random9.IsChecked=d.RandomColors;
                _guide9=_viewModel.Document.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).FirstOrDefault(s=>s.Id==d.Guide);
            }else if(style?.Pattern is {} tile){
                _mode9=4;_tile9=tile.Kind;_front9.Text=style.FillColor.ToHex();_back9.Text=tile.Background;
                _aspect9.IsChecked=tile.Size==tile.Height;
                _v9["Taille"]=tile.Size;_v9["Hauteur"]=tile.Height;_v9["Angle"]=tile.Angle;_v9["Épaisseur"]=tile.Weight;_v9["X"]=tile.X;_v9["Y"]=tile.Y;
            }else{_alternate9.IsChecked=_reverse9.IsChecked=_random9.IsChecked=false;_orientation9.SelectedIndex=0;}
            Fields9();
        }finally{_loading9=false;}
        Preview9();
    }
    void Fields9(){
        foreach(Control child in new Control[]{_front9,_back9,_inkA9,_inkB9,_palette9,_random9,_orientation9,_aspect9,_alternate9,_reverse9})
            if(child.Parent is Panel parentPanel)parentPanel.Children.Remove(child);
        var body=_fields9;body.Children.Clear();body.Children.Add(T9(Modes[_mode9]));
        void Field(string id,double value=0,double min=-100000,double max=100000,bool slider=false,StackPanel? parent=null){
            var box=new NumericUpDown{Value=(decimal)Math.Clamp(N(id,value),min,max),Minimum=(decimal)min,Maximum=(decimal)max,FormatString="0.##",Width=130,Increment=1};
            var bar=new DockPanel();DockPanel.SetDock(box,Dock.Right);bar.Children.Add(box);bar.Children.Add(T9(id));(parent??body).Children.Add(bar);
            box.ValueChanged+=(_,_)=>{if(box.Value is decimal v){_v9[id]=(double)v;Preview9();}};
            if(slider){
                var slide=new Slider{Minimum=min,Maximum=Math.Min(max,id=="Angle"?360:200),Value=(double)box.Value!.Value};
                slide.ValueChanged+=(_,_)=>box.Value=(decimal)Math.Round(slide.Value,2);(parent??body).Children.Add(slide);
            }
        }
        if(_mode9==4){
            var tiles=new WrapPanel();
            for(int i=0;i<PatternRecipe.Names.Length;i++){
                int k=i;var b=B9(PatternRecipe.Names[i],()=>{_tile9=k;Preview9();});
                b.Content=new Border{Width=49,Height=32,Background=PatternBrush.Create(new(k,21,0,21,50,0,0,"#242630",null),Color.Parse("#F83B58"))};
                tiles.Children.Add(b);
            }
            body.Children.Add(tiles);
            Field("Taille",20,.1,10000,true);Field("Angle",0,-360,360,true);
            body.Children.Add(_aspect9);Field("Hauteur",20,.1);Field("Épaisseur",45,1,100,true);Field("X");Field("Y");
            body.Children.Add(T9("Motif et fond · HEX ou liaison"));
            Control InkEditor(string label,TextBox field,ComboBox link)
            {
                var swatch=new Border{Width=34,Height=20,CornerRadius=new CornerRadius(3)};
                swatch.Bind(Border.BackgroundProperty,new Avalonia.Data.Binding(nameof(TextBox.Text)){Source=field,
                    Converter=new Avalonia.Data.Converters.FuncValueConverter<string,IBrush>(hex=>
                        Avalonia.Media.Color.TryParse(hex,out var color)?new SolidColorBrush(color):Brushes.Transparent)});
                var picker=new Button{Content=swatch};
                ToolTip.SetTip(picker,"Choisir la couleur · "+label);
                picker.Click+=async (_,_)=>{
                    if(_colorEditor!=null)return;
                    var original=field.Text;
                    try{
                        var selected=await ChooseColor(label,Color.Parse(original??""),color=>field.Text=color.ToHex());
                        field.Text=selected?.ToHex()??original;
                    }catch(Exception error){field.Text=original;_hint9.Text=error.Message;}
                };
                picker.Bind(IsEnabledProperty,new Avalonia.Data.Binding(nameof(ComboBox.SelectedIndex)){
                    Source=link,Converter=new Avalonia.Data.Converters.FuncValueConverter<int,bool>(index=>index<=0)});
                ToolTip.SetTip(link,"Indépendante conserve la couleur choisie. Une couleur nommée suit les modifications de la palette du projet.");
                return Row9(T9(label),picker,field,link);
            }
            body.Children.Add(InkEditor("Motif",_front9,_inkA9));body.Children.Add(InkEditor("Fond",_back9,_inkB9));
            body.Children.Add(B9("?",()=>ShowCreatorHelp("Couleur liée"),"Comprendre la liaison des couleurs"));
            body.Children.Add(Row9(B9("Active → motif",()=>{_inkA9.SelectedIndex=0;_front9.Text=_colorsPanel!.Ink;}),B9("Fond transparent",()=>{_inkB9.SelectedIndex=0;_back9.Text="#00000000";}),B9("Retirer",()=>Paint9(null))));
        }else{
            Field("Nombre",8,1,10000000);
            if(_mode9<2){Field("Pas",20);Field("Angle",0,-360,360,true);Field("Pas progressif");}
            if(_mode9==0){
                Field("Longueur totale",0,0);body.Children.Add(_anchor9);
                body.Children.Add(Row9(B9("Pointer le pas",()=>_point9=true),B9("Répartir",()=>{
                    if(N("Longueur totale")<=0||N("Pas",20)<=0)throw new ArgumentException("Indiquez une longueur et un pas positifs.");
                    _v9["Nombre"]=Math.Max(2,1+Math.Round(N("Longueur totale")/N("Pas",20)));Fields9();
                })));
            }
            if(_mode9==1){Field("Lignes",3,1,10000000);Field("Pas Y",20);Field("Décalage lignes");Field("Décalage colonnes");body.Children.Add(Row9(B9("Quinconce",()=>{_v9["Décalage lignes"]=N("Pas",20)/2;Fields9();}),B9("Couvrir la page",()=>{var page=_viewModel!.Document.PageBounds;_v9["Nombre"]=Math.Ceiling(page.Width/Math.Max(.1,Math.Abs(N("Pas",20))));_v9["Lignes"]=Math.Ceiling(page.Height/Math.Max(.1,Math.Abs(N("Pas Y",20))));Fields9();})));}
            if(_mode9==2){
                var b=SelectedDynamicArray?.SourceBounds??_selectionService.GetSelectedShapes().FirstOrDefault()?.GetWorldBounds()??default;
                Field("Centre X",b.CenterX);Field("Centre Y",b.CenterY);Field("Rayon",30,0);Field("Départ");Field("Arc",360,.01,360);
                body.Children.Add(Row9(B9("Pointer le centre",()=>{_radius9=false;_point9=true;}),B9("Pointer le rayon",()=>{_radius9=true;_point9=true;})));
            }
            if(_mode9==3){body.Children.Add(T9("Sélectionnez le maître puis le tracé, ou gardez le guide existant."));Field("Marge début",0,0);Field("Marge fin",0,0);Field("Latéral");Field("Distance",0,0);}
            if(_mode9>=2){body.Children.Add(_orientation9);body.Children.Add(_reverse9);}
            Field("Rotation");Field("Rotation par pas");Field("Échelle %",100,1);Field("Échelle finale %",100,1);Field("Opacité finale %",100,0,100);
            Field("Progression X");Field("Progression Y");body.Children.Add(_alternate9);
            var effects=new StackPanel();foreach(string id in new[]{"Position ±","Angle ±","Taille ± %","Opacité ± %"})Field(id,0,0,id.Contains('%')?99:10000,false,effects);
            Field("Graine",1,0,int.MaxValue,false,effects);effects.Children.Add(B9("Nouvelle variante",()=>{_v9["Graine"]=Random.Shared.Next();Fields9();}));
            effects.Children.Add(_palette9);effects.Children.Add(_random9);
            effects.Children.Add(Row9(B9("Palette",()=>{
                var palettes=Services.PersonalPaletteStore.ForCurrentProfile().List();
                if(palettes.Length==0)throw new InvalidOperationException("Créez une palette dans Couleurs et palettes.");
                var menu=new ContextMenu();
                foreach(var palette in palettes){
                    var item=new MenuItem{Header=palette.Name};
                    item.Click+=(_,_)=>_palette9.Text=string.Join(" ",palette.Colors);menu.Items.Add(item);
                }
                menu.Open(_palette9);
            }),B9("Harmonie",()=>{
                var panel=_colorsPanel!;
                panel.Reveal(5,true);_palette9.Text=string.Join(" ",panel.Proposal);
            })));
            body.Children.Add(new Expander{Header="Variations et alternance",Content=effects});
            if(SelectedDynamicArray!=null){
                var local=new StackPanel();Field("Instance",1,1,10000000,false,local);Field("Déplacer X",0,-100000,100000,false,local);Field("Déplacer Y",0,-100000,100000,false,local);
                local.Children.Add(Row9(B9("Modifier",()=>Local9(0)),B9("Masquer",()=>Local9(1)),B9("Rétablir",()=>Local9(2)),B9("Détacher",()=>Local9(3))));
                body.Children.Add(new Expander{Header="Instance locale",Content=local});
            }
        }
        Preview9();
    }
    GlobalInk? SelectedInk9(ComboBox box)=>box.SelectedIndex>0?((Document)_viewModel!.Document).GlobalColors.ElementAtOrDefault(box.SelectedIndex-1):null;
    PatternRecipe Tile9()=>new(_tile9,N("Taille",20),N("Angle"),_aspect9.IsChecked==true?N("Taille",20):N("Hauteur",20),N("Épaisseur",45),N("X"),N("Y"),SelectedInk9(_inkB9)?.Hex??Color.Parse(_back9.Text??"").ToHex(),SelectedInk9(_inkB9)?.Key);
    Color Front9()=>Color.Parse(SelectedInk9(_inkA9)?.Hex??_front9.Text??"");
    void Paint9(PatternRecipe? tile){
        var doc=(Document)_viewModel!.Document;
        var shapes=_selectionService.GetSelectedShapes().SelectMany(GroupHierarchy.Leaves).Where(s=>!IsEffectivelyLocked(s)&&s is not (ImageShape or ITextShape or LinkedCloneShape)&&ViewModels.ShapePropertiesViewModel.CanFill(s)&&s.VisualStyle.StainedGlass==null).ToArray();
        if(shapes.Length==0)throw new InvalidOperationException("Sélectionnez une forme vectorielle fermée et déverrouillée.");
        var ink=tile==null?default:Front9();tile?.Validate();
        var before=ShapeStateCapture.CaptureMany(shapes);
        foreach(var s in shapes){
            var style=s.VisualStyle;style.Pattern=tile;
            if(tile!=null){style.FillEnabled=true;style.FillGradient=null;style.FillColor=ink;style.FillKey=SelectedInk9(_inkA9)?.Key;}
        }
        var after=ShapeStateCapture.CaptureMany(shapes);
        doc.History.Record(ShapeStateCapture.Command("Remplissage par motif",before,after,select:SelectHistoryShapes));
        RedrawShapes();
    }
    bool _point9,_radius9;
    DynamicArrayShape? _drag9;
    DynamicArrayParameters? _prior9;
    void Move9(Avalonia.Input.PointerEventArgs e,bool finish){
        var a=_drag9!;var b=a.SourceBounds;
        var world=GetWorldPointerPosition(e);var point=AffineGeometry.ToNative(a,new(world.X,world.Y));
        double x=point.X-b.CenterX,y=point.Y-b.CenterY;
        var next=_prior9! with{Layout=_prior9.Layout! with{Step=double.Hypot(x,y),Angle=Math.Atan2(y,x)*180/Math.PI}};
        e.Handled=true;
        if(finish){
            a.RestoreParameters(_prior9);_drag9=null;e.Pointer.Capture(null);
            ChangeDynamicArrayParameters(next,"Direction");LoadPatternSelection();
        }else Run9(()=>{a.SetParameters(next);RedrawShapes();});
    }
    void Pick9(P world){
        _point9=false;
        var b=SelectedDynamicArray?.SourceBounds??_selectionService.GetSelectedShapes().First().GetWorldBounds();
        if(_mode9==0){
            double x=world.X-b.CenterX,y=world.Y-b.CenterY;
            _v9["Pas"]=double.Hypot(x,y);_v9["Angle"]=Math.Atan2(y,x)*180/Math.PI;
        }else if(_radius9)_v9["Rayon"]=double.Hypot(world.X-N("Centre X",b.CenterX),world.Y-N("Centre Y",b.CenterY));
        else{_v9["Centre X"]=world.X;_v9["Centre Y"]=world.Y;}
        Fields9();
    }
    DynamicArrayParameters Recipe9(IShape master){
        var old=master as DynamicArrayShape;
        var b=old?.SourceBounds??master.GetWorldBounds();
        int n=(int)N("Nombre",8),rows=_mode9==1?(int)N("Lignes",3):1;
        double step=_mode9==0&&N("Longueur totale")>0?N("Longueur totale")/Math.Max(1,n-1):N("Pas",20);
        var guide=_mode9==3?_selectionService.GetSelectedShapes().FirstOrDefault(s=>s!=master)??_guide9:null;
        if(guide==master)guide=null;
        var route=guide==null?old?.Parameters.Layout?.Route:Distribution.Trace(guide);
        bool closed=route is {Length:>=4}&&route[0]==route[^2]&&route[1]==route[^1];
        if(_mode9==3){
            if(route==null)throw new InvalidOperationException("Sélectionnez aussi un chemin.");
            if(N("Distance")>0)n=Math.Max(1,checked((int)((Distribution.Lengths(route)[^1]-N("Marge début")-N("Marge fin"))/N("Distance")))+(closed?0:1));
        }
        var d=new Distribution{Mode=Modes[_mode9],Step=step,Rise=N("Pas Y",20),Angle=N("Angle"),Stagger=_mode9==1?N("Décalage lignes"):0,Shift=_mode9==1?N("Décalage colonnes"):0,
            DriftX=N("Progression X"),DriftY=N("Progression Y"),Anchor=_anchor9.SelectedIndex*.5,
            Rotation=N("Rotation"),Turn=N("Rotation par pas"),Acceleration=N("Pas progressif"),Scale=N("Échelle %",100)/100,EndScale=N("Échelle finale %",100)/100,EndOpacity=N("Opacité finale %",100)/100,
            Orientation=_orientation9.SelectedIndex,Reverse=_reverse9.IsChecked==true,Alternate=_alternate9.IsChecked==true,
            Jitter=N("Position ±"),Spin=N("Angle ±"),SizeNoise=N("Taille ± %")/100,Fade=N("Opacité ± %")/100,Seed=(int)N("Graine",1),
            Palette=(_palette9.Text??"").Split(' ',StringSplitOptions.RemoveEmptyEntries),RandomColors=_random9.IsChecked==true,
            Guide=guide?.Id,Route=_mode9==3?route:null,Closed=closed,Start=N("Marge début"),End=N("Marge fin"),Side=N("Latéral"),
            Edits=old?.Parameters.Layout?.Mode==Modes[_mode9]?old.Parameters.Layout.Edits:[]};
        return new DynamicArrayParameters(n,rows,0,0){Layout=d,Mode=_mode9==2?DynamicRepeatMode.Circular:DynamicRepeatMode.Grid,InstanceCount=n,
            Radius=N("Rayon",30),StartAngle=N("Départ"),TotalAngle=N("Arc",360),Clockwise=!d.Reverse,CentreX=N("Centre X",b.CenterX),CentreY=N("Centre Y",b.CenterY)};
    }
    void Preview9(){
        if(_loading9||_viewModel==null)return;
        Run9(()=>{
            _demo9.Child=null;
            if(_mode9==4){
                var tile=Tile9();_demo9.Background=PatternBrush.Create(tile with{Size=tile.Size*2,Height=tile.Height*2},Front9());
                _hint9.Text=PatternRecipe.Names[_tile9]+"  ·  "+tile.Size.ToString("0.##")+" mm";return;
            }
            _demo9.Background=Brushes.Transparent;
            var master=SelectedDynamicArray??_selectionService.GetSelectedShapes().FirstOrDefault();
            if(master==null){_hint9.Text="Sélectionnez un maître.";return;}
            var p=Recipe9(master);p.Validate();var source=(master as DynamicArrayShape)?.Source??master;
            var cost=DynamicArrayPolicy.Estimate(source,p);
            _hint9.Text=$"{p.Occurrences} instances · coût {cost.TotalUnits:F0} / {DynamicArrayPolicy.MeasuredWorkBudget:F0}";
            DynamicArrayPolicy.Require(source,p);
            var b=(master as DynamicArrayShape)?.SourceBounds??master.GetWorldBounds();
            var place=p.Layout!.Provider(p,b);
            var group=new DrawingGroup();
            long stride=Math.Max(1,(p.Occurrences+399)/400);
            if(stride>1)_hint9.Text+=" · aperçu échantillonné";
            for(long i=0;i<p.Occurrences;i+=stride){
                var m=place(i);
                var geometry=new RectangleGeometry(new Rect(b.MinX,b.MinY,Math.Max(.5,b.Width),Math.Max(.5,b.Height))){Transform=new MatrixTransform(new Matrix(m.A,m.B,m.C,m.D,m.E,m.F))};
                int color=p.Layout.Color(i);
                group.Children.Add(new GeometryDrawing{Geometry=geometry,Brush=new SolidColorBrush(Avalonia.Media.Color.Parse(color>=0?p.Layout.Palette[color]:source.VisualStyle.FillEnabled?source.VisualStyle.FillColor.ToHex():"#D9A441"),p.Layout.Opacity(i,p))});
            }
            _demo9.Child=new Image{Source=new DrawingImage(group),Stretch=Stretch.Uniform,Margin=new Thickness(10)};
        });
    }
    void Apply9(){
        if(_mode9==4){Paint9(Tile9());return;}
        var master=SelectedDynamicArray??_selectionService.GetSelectedShapes().FirstOrDefault()??throw new InvalidOperationException("Sélectionnez un maître.");
        var p=Recipe9(master);
        if(master is DynamicArrayShape current){
            if(IsEffectivelyLocked(current))throw new InvalidOperationException("Répétition verrouillée.");
            DynamicArrayPolicy.Require(current.Source,p);ChangeDynamicArrayParameters(p,"Paramètres");return;
        }
        if(LinkedCloneService.HasClones(_viewModel!.Document,master)||!CanEditShape(master,ShapeEditingLocks.Geometry)||GroupHierarchy.Nodes(master).Any(s=>s is LinkedCloneShape or DynamicArrayShape))
            throw new InvalidOperationException("Source verrouillée, clone ou répétition imbriquée.");
        var doc=_viewModel!.Document;
        var loc=DocumentHierarchyLocator.Find(doc,master)!;
        if(loc.Ancestors.Any(s=>s is DynamicArrayShape))throw new InvalidOperationException("Répétition imbriquée.");
        DynamicArrayPolicy.Require(master,p);
        var a=new DynamicArrayShape(master,p,name:"Répétition · "+Modes[_mode9],preserveSourcePlacement:true);
        doc.History.Push(new UndoableAction("Créer une répétition",
            ()=>{DocumentHierarchyLocator.Find(doc,a)?.RemoveAtIndex();AffineGeometry.SetParent(master,loc.ParentGroup);loc.Insert(loc.Index,master);SelectHistoryShapes([master]);},
            ()=>{DocumentHierarchyLocator.Find(doc,master)?.RemoveAtIndex();loc.Insert(loc.Index,a);AffineGeometry.SetParent(master,a);SelectHistoryShapes([a]);}));
        RedrawShapes();UpdateSelectionUI();
    }
    void Local9(int action){
        var a=SelectedDynamicArray!;
        if(IsEffectivelyLocked(a))throw new InvalidOperationException("Répétition verrouillée.");
        var p=a.Parameters;var d=p.Layout??throw new InvalidOperationException("Appliquez les paramètres avant l’édition locale.");
        long i=(long)N("Instance",1)-1;
        if(i<0||i>=p.Occurrences)throw new ArgumentException("Instance absente.");
        long id=d.Key(i,p.Columns);var edits=d.Edits.Where(e=>e.Id!=id).ToList();
        if(action!=2)edits.Add(new(id,N("Déplacer X"),N("Déplacer Y"),action!=0));
        var next=p with{Layout=d with{Edits=edits.ToArray()}};
        if(action!=3){ChangeDynamicArrayParameters(next,"Instance"+id);return;}
        if(d.Opacity(i,p)<=0)throw new InvalidOperationException("Rétablissez cette instance avant de la détacher.");
        var copy=a.Source.Clone();copy.DocumentTransform=a.DocumentTransform*a.CreatePlacementProvider()(i)*copy.DocumentTransform;copy.VisualStyle.Opacity*=d.Opacity(i,p);
        if(d.Color(i) is int index&&index>=0)foreach(var leaf in GroupHierarchy.Leaves(copy).Where(s=>s is not ImageShape))leaf.VisualStyle.FillColor=Color.Parse(d.Palette[index]);
        var doc=_viewModel!.Document;var loc=DocumentHierarchyLocator.Find(doc,a)!;
        doc.History.Push(new UndoableAction("Détacher une instance",
            ()=>{DocumentHierarchyLocator.Find(doc,copy)?.RemoveAtIndex();a.RestoreParameters(p);SelectHistoryShapes([a]);},
            ()=>{a.RestoreParameters(next);loc.Insert(loc.Index+1,copy);SelectHistoryShapes([copy]);}));
    }
}
