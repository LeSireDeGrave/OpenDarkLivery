// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using P=OpenDarkLivery.Candidate.Core.Point;
using Line=Avalonia.Controls.Shapes.Line;
using SkiaSharp;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static void BlendSeam(byte[] rgba,int width,int height,byte[] draft,int w,int h)
    {
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            int src=(y*h/height*w+x*w/width)*4;
            int a=draft[src+3];
            if(a==0)continue;
            int dst=(y*width+x)*4;
            int b=(rgba[dst+3]*(255-a)+127)/255;
            for(int j=0;j<3;j++)rgba[dst+j]=(byte)((a*draft[src+j]+b*rgba[dst+j])/(a+b));
            rgba[dst+3]=(byte)(a+b);
        }
    }

    private IShape? UvSource()
    {
        if(IsFinalArtworkPreview||_viewModel?.Document is not Document {Livery:{} p} doc||
            _selectionService.GetSelectedShapes().ToArray() is not [var s]||
            s is LinkedCloneShape or DynamicArrayShape||!LinkedCloneService.CanCreate(doc,s)||IsEffectivelyLocked(s)||
            doc.Layers.FirstOrDefault(l=>l.Shapes.Contains(s)) is not {} layer||
            ArtworkLayerRoles.ForLayer(doc,layer)!=ArtworkLayerRole.Decoration||p.IsRasterLayer(layer.Id)||p.IsVariantLayer(layer.Id)||
            p.IsStudioChannel(layer.Id)||GroupHierarchy.Nodes(s).Any(x=>x is TextShape {PathBinding:not null}||
                x!=s&&p.ObjectGraphics?.ContainsKey(x.Id)==true))return null;
        return s;
    }

    private static DocumentAffine SeamMap(P a,P b,P c,P d,bool reverse,bool flip,double angle,double sx,double sy,double dx,double dy)
    {
        if(reverse)(c,d)=(d,c);
        static DocumentAffine Basis(P from,P to)
        {
            double x=to.X-from.X,y=to.Y-from.Y;
            return new(x,y,-y,x,from.X,from.Y);
        }
        var result=DocumentAffine.Translation(dx,dy)*DocumentAffine.Around(new((c.X+d.X)/2,(c.Y+d.Y)/2),
            DocumentAffine.Rotation(angle))*Basis(c,d)*DocumentAffine.Scale(sx,flip?-sy:sy)*Basis(a,b).Inverse();
        if(!result.TryInverse(out _))throw new InvalidOperationException("Écartez les deux points de chaque bord.");
        return result;
    }

    private void CommitUvExtension(Document doc,LiveryProject project,ILayer basis,IShape source,
        DocumentAffine map,PixelSelection mask,bool linked)
    {
        if(doc.Livery!=project||!basis.Shapes.Contains(source)||!LinkedCloneService.CanCreate(doc,source)||
            mask.IsEmpty||RasterSize(project)!=(mask.Width,mask.Height))throw new InvalidOperationException("Vérifiez la source et la destination.");
        var copy=GuideDuplication.MakeCopy(doc,source,
            new GuideClonePlacement(GuideOrientation.Horizontal,0,SymmetryContentOrientation.Preserve){Manual=true},linked);
        copy.Name=linked?"Raccord UV lié":"Raccord UV indépendant";
        copy.DocumentTransform=map*copy.DocumentTransform;
        var page=doc.PageBounds;
        var layer=new Layer(copy.Name);
        var stencil=new ImageShape(ImagePixels.CompressRgba(mask.Width,mask.Height,MaskRgba(mask.Coverage)),
            new P(page.CenterX,page.CenterY),null,"Masque de composition"){IsVisible=false,IsLocked=true};
        stencil.Resize(page.Width,page.Height);
        layer.AddShape(stencil);
        layer.AddShape(copy);
        var updated=WithRasterSettings(project,new(layer.Id,Opacity:project.LayerOpacity(basis),
            Export:project.IsExportVisible(basis),Composition:new(Mask:stencil.Id)));
        if(!linked&&project.ObjectGraphics is {} effects&&effects.TryGetValue(source.Id,out var stack))
            updated=updated with{ObjectGraphics=new(effects){[copy.Id]=stack}};
        updated.Validate();
        EditRasterLayerPresence(doc,project,layer,doc.Layers.IndexOf(basis)+1,updated,true);
        _selectionService.ReplaceSelection([copy]);
        RefreshAfterHistory();
    }

    private async void ExtendUv()
    {
        if(UvSource() is not {} source||_viewModel?.Document is not Document {Livery:{} project} doc)return;
        var basis=doc.Layers.First(l=>l.Shapes.Contains(source));
        const string title="Prolonger vers une autre pièce UV";
        try
        {
            EndInlineTextEditing();
            var dialog=LiveryDialog(title,out _);
            dialog.Width=1190;dialog.Height=820;dialog.MinWidth=780;dialog.MinHeight=540;
            var shell=new Grid{Margin=new Thickness(14),ColumnDefinitions=new("*,315"),ColumnSpacing=16};
            dialog.Content=shell;
            var page=doc.PageBounds;
            var size=RasterSize(project);
            var ratio=Math.Min(1,1536d/Math.Max(size.Width,size.Height));
            int w=Math.Max(1,(int)Math.Round(size.Width*ratio)),h=Math.Max(1,(int)Math.Round(size.Height*ratio));
            var area=new PixelRect(0,0,w,h);
            var surface=new Canvas{Name="SeamAtlas",Width=w,Height=h,Background=Brushes.Transparent,
                RenderTransformOrigin=new RelativePoint(0,0,RelativeUnit.Relative)};
            var view=new Viewbox{Child=surface,Stretch=Stretch.Uniform};
            var stage=new Grid{ClipToBounds=true,Children={view}};
            shell.Children.Add(stage);
            var panel=new StackPanel{Spacing=8};
            var right=new Grid{RowDefinitions=new("Auto,Auto,*,Auto"),RowSpacing=8};
            Grid.SetColumn(right,1);shell.Children.Add(right);
            right.Children.Add(WorkshopHeading("Raccord UV",20));
            var prompt=LiveryLabel("");Grid.SetRow(prompt,1);right.Children.Add(prompt);
            var tools=new ScrollViewer{Content=panel};Grid.SetRow(tools,2);right.Children.Add(tools);
            var accept=new Button{Content="Valider",Classes={"accent"},IsEnabled=false};
            var footer=LiveryRow(accept,CrewButton("Annuler",dialog.Close));
            Grid.SetRow(footer,3);right.Children.Add(footer);
            Action<byte[]?> studioDraft=_=>{};
#if ODL_STUDIO_PRODUCT
            if(_studio007 is {Shown:true,Ready:true} studio&&studio.Doc==doc)
            {
                studioDraft=bytes=>{studio.SeamDraft=bytes==null?null:(pixels=>BlendSeam(pixels,project.Width,project.Height,bytes,w,h));studio.Queue();};
                panel.Children.Add(LiveryLabel("Aperçu 3D actif dans l’atelier · Déplacez la fenêtre pour le voir."));
            }
#endif
            var variant=ActivePilot(doc);
            var background=CaptureLiveryPaint(doc,project,null,w,h,variant,applyUvPadding:false,previewArea:area);
            static Bitmap Picture(int width,int height,byte[] rgba)
            {
                using var stream=new MemoryStream(LiveryTextures.EncodePng(width,height,rgba));
                return new Bitmap(stream);
            }
            using var original=Picture(w,h,background);
            var paint=new Image{Source=original,Width=w,Height=h,Stretch=Stretch.Fill};
            surface.Children.Add(paint);
            using var wire=LiveryTextures.ArtworkGuide(doc,project) is {} guide?BuildUvReference(guide,false,false):null;
            var grid=new Image{Source=wire,Width=w,Height=h,Stretch=Stretch.Fill,Opacity=.48,IsHitTestVisible=false};
            surface.Children.Add(grid);
            var marks=new Canvas{IsHitTestVisible=false};
            surface.Children.Add(marks);
            var points=new List<P>();
            var polygon=new List<P>();
            PixelSelection? mask=null;
            bool tracing=false;
            double zoom=1,tx=0,ty=0;
            Bitmap? sample=null;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(95)};
            void Queue(){accept.IsEnabled=false;timer.Stop();if(points.Count==4)timer.Start();}
            var invert=new CheckBox{Content="Inverser le sens du bord"};
            void Mark()
            {
                marks.Children.Clear();
                void Stroke(P a,P b,IBrush brush,double weight)
                {
                    marks.Children.Add(new Line{StartPoint=new(a.X,a.Y),EndPoint=new(b.X,b.Y),Stroke=brush,StrokeThickness=weight/zoom});
                }
                void Edge(int index,IBrush brush,bool reverse)
                {
                    if(points.Count<=index)return;
                    var a=points[index];
                    if(points.Count<=index+1){Stroke(new(a.X-6/zoom,a.Y),new(a.X+6/zoom,a.Y),brush,7);return;}
                    var b=points[index+1];
                    if(reverse)(a,b)=(b,a);
                    Stroke(a,b,Brushes.Black,7);Stroke(a,b,brush,4);
                    var angle=Math.Atan2(b.Y-a.Y,b.X-a.X);
                    foreach(var dir in new[]{angle-.5,angle+.5})
                        Stroke(b,new(b.X-18*Math.Cos(dir)/zoom,b.Y-18*Math.Sin(dir)/zoom),brush,5);
                }
                Edge(0,Brushes.DeepSkyBlue,false);
                Edge(2,Brushes.OrangeRed,invert.IsChecked==true);
                for(int i=1;i<polygon.Count;i++)Stroke(polygon[i-1],polygon[i],Brushes.OrangeRed,3);
                if(polygon.Count>=3)Stroke(polygon[^1],polygon[0],Brushes.OrangeRed,2);
            }
            var linked=new CheckBox{Content="Copie liée à la source",IsChecked=true};
            var flip=new CheckBox{Content="Inverser la profondeur"};
            var wireToggle=new CheckBox{Content="Guide UV",IsChecked=true,IsEnabled=wire!=null};
            wireToggle.IsCheckedChanged+=(_,_)=>grid.IsVisible=wireToggle.IsChecked==true;
            Button back=null!,trace=null!,close=null!,useSelection=null!;
            back=CrewButton("Point précédent",()=>{
                if(tracing&&polygon.Count>0)polygon.RemoveAt(polygon.Count-1);
                else if(points.Count>0){points.RemoveAt(points.Count-1);tracing=false;polygon.Clear();}
                mask=null;Update();
            });
            var restart=CrewButton("Reprendre les bords",()=>{points.Clear();polygon.Clear();tracing=false;mask=null;Update();});
            panel.Children.Add(LiveryRow(back,restart));
            panel.Children.Add(LiveryLabel("Bleu · source     Rouge · destination"));
            panel.Children.Add(LiveryLabel("Molette pour zoomer · Glisser avec le bouton droit pour déplacer la vue."));
            trace=CrewButton("Tracer la pièce",()=>{polygon.Clear();mask=null;tracing=true;Update();});
            close=CrewButton("Fermer le contour",()=>{
                if(polygon.Count<3)return;
                SetMask(PixelSelection.Shape(size.Width,size.Height,RasterTool.Polygon,
                    polygon.Select(p=>new SKPoint((float)(p.X*size.Width/w),(float)(p.Y*size.Height/h))).ToArray()));
            });
            useSelection=CrewButton("Utiliser la sélection UV",()=>{if(_pixelSelection is {} m)SetMask(m);});
            bool available=_pixelSelection is {} selection&&!selection.IsEmpty&&
                (selection.Width,selection.Height)==size&&ActiveUvIslandsMatch(doc,project);
            useSelection.IsVisible=available;
            panel.Children.Add(WorkshopHeading("Confinement",15));
            panel.Children.Add(LiveryRow(trace,close,useSelection));
            panel.Children.Add(WorkshopHeading("Orientation et dimensions",15));
            panel.Children.Add(invert);panel.Children.Add(flip);
            NumericUpDown Value(string caption,decimal initial,decimal min,decimal max,decimal step=1)
            {
                var field=new NumericUpDown{Width=118,Minimum=min,Maximum=max,Increment=step,Value=initial,FormatString="0.##"};
                var row=new Grid{ColumnDefinitions=new("*,Auto")};
                var label=LiveryLabel(caption);label.VerticalAlignment=VerticalAlignment.Center;
                row.Children.Add(label);Grid.SetColumn(field,1);row.Children.Add(field);
                field.ValueChanged+=(_,_)=>Queue();panel.Children.Add(row);return field;
            }
            var angle=Value("Rotation (°)",0,-180,180,.5m);
            var dx=Value("Horizontal (px)",0,-size.Width,size.Width);
            var dy=Value("Vertical (px)",0,-size.Height,size.Height);
            var scale=Value("Échelle (%)",100,1,1000);
            var width=Value("Largeur (%)",100,1,500);
            var depth=Value("Profondeur (%)",100,1,500);
            panel.Children.Add(CrewButton("Réinitialiser les réglages",()=>{
                angle.Value=dx.Value=dy.Value=0;scale.Value=width.Value=depth.Value=100;
                invert.IsChecked=flip.IsChecked=false;
            }));
            panel.Children.Add(linked);
            panel.Children.Add(wireToggle);
            P World(P p)=>new(page.MinX+p.X*page.Width/w,page.MinY+p.Y*page.Height/h);
            DocumentAffine Map()
            {
                double Read(NumericUpDown field)=>(double)(field.Value??throw new InvalidOperationException("Complétez les réglages."));
                return SeamMap(World(points[0]),World(points[1]),World(points[2]),World(points[3]),
                    invert.IsChecked==true,flip.IsChecked==true,Read(angle),Read(scale)*Read(width)/10000,
                    Read(scale)*Read(depth)/10000,Read(dx)*page.Width/size.Width,Read(dy)*page.Height/size.Height);
            }
            void Render()
            {
                timer.Stop();
                accept.IsEnabled=false;
                if(points.Count!=4)return;
                try
                {
                    var matrix=Map();
                    var scene=RasterExportScene.Capture(doc,RasterExportScope.Selection,[source],null,CreateShapeControl,frameBounds:page,
                        includeLayer:l=>l==basis,respectLayerVisibility:false,rootShapes:_=>[source],
                        previewTransform:_=>matrix);
                    var ink=scene.ReadTextureBytes(w,h,area);
                    var result=(byte[])background.Clone();
                    bool visible=false;
                    for(int y=0;y<h;y++)
                    for(int x=0;x<w;x++)
                    {
                        int k=(y*w+x)*4;
                        if(ink[k+3]==0)continue;
                        int alpha=ink[k+3]*(mask==null?145:mask.Coverage[(int)((y+.5)*size.Height/h)*size.Width+(int)((x+.5)*size.Width/w)])/255;
                        ink[k+3]=(byte)alpha;
                        if(alpha==0)continue;
                        visible=true;

                    }
                    BlendSeam(result,w,h,ink,w,h);
                    var previous=sample;
                    paint.Source=sample=Picture(w,h,result);
                    previous?.Dispose();
                    studioDraft(mask==null?null:ink);
                    accept.IsEnabled=mask!=null&&visible;
                    if(mask!=null)prompt.Text=visible?"Aperçu confiné · Vérifiez le sens et l’alignement des bords.":"Aucun motif sur la pièce. Inversez la profondeur ou ajustez les bords.";
                }
                catch(Exception ex){prompt.Text=ex.Message;}
            }
            timer.Tick+=(_,_)=>Render();
            invert.IsCheckedChanged+=(_,_)=>{Mark();Queue();};
            flip.IsCheckedChanged+=(_,_)=>Queue();
            void Update()
            {
                Mark();
                close.IsEnabled=tracing&&polygon.Count>=3;
                trace.IsEnabled=useSelection.IsEnabled=points.Count==4;
                back.IsEnabled=points.Count>0;
                prompt.Text=points.Count switch{
                    0=>"Cliquez au début du bord de la pièce source, là où le motif dépasse.",
                    1=>"Cliquez à la fin du bord source.",
                    2=>"Sur la pièce destination, cliquez au point correspondant au début du bord bleu.",
                    3=>"Terminez le bord destination dans le sens correspondant.",
                    _=>tracing?"Cliquez autour de la pièce destination, puis fermez le contour.":"Aperçu libre · Cliquez dans l’îlot destination ou tracez son contour."};
                if(points.Count<4){paint.Source=original;studioDraft(null);}
                Queue();
            }
            void SetMask(PixelSelection pixel)
            {
                mask=new(size.Width,size.Height,ProtectRasterScope(doc,project,size,pixel.Coverage));
                tracing=false;Update();
            }
            void Pick(P point)
            {
                if(point.X<0||point.X>=w||point.Y<0||point.Y>=h)return;
                if(points.Count<4)
                {
                    if(points.Count%2==1&&points[^1].DistanceTo(point)<.5)return;
                    points.Add(point);Update();return;
                }
                if(tracing){polygon.Add(point);Mark();close.IsEnabled=polygon.Count>=3;return;}
                try
                {
                    var (found,_,blocked)=FindUvIslands(doc,project,size,(int)(point.X*size.Width/w),(int)(point.Y*size.Height/h));
                    if(!blocked&&found is [var single])
                    {
                        polygon.Clear();SetMask(single.Mask());return;
                    }
                    prompt.Text="Îlot absent ou ambigu. Utilisez Tracer la pièce pour délimiter le raccord.";
                }
                catch(Exception ex){prompt.Text=ex.Message;}
            }
            Avalonia.Point? drag=null;
            void MoveView()
            {
                surface.RenderTransform=new MatrixTransform(new Matrix(zoom,0,0,zoom,tx,ty));
                Mark();
            }
            surface.PointerWheelChanged+=(_,e)=>{
                var p=e.GetPosition(surface);
                var next=Math.Clamp(zoom*Math.Pow(1.25,e.Delta.Y),1,32);
                tx+=p.X*(zoom-next);ty+=p.Y*(zoom-next);zoom=next;
                if(zoom==1)tx=ty=0;
                MoveView();e.Handled=true;
            };
            surface.PointerPressed+=(_,e)=>{
                var p=e.GetCurrentPoint(surface);
                if(p.Properties.IsRightButtonPressed){drag=e.GetPosition(view);e.Pointer.Capture(surface);}
                else if(p.Properties.IsLeftButtonPressed)Pick(new(p.Position.X,p.Position.Y));
                e.Handled=true;
            };
            surface.PointerMoved+=(_,e)=>{
                if(drag is not {} start)return;
                var end=e.GetPosition(view);var factor=Math.Min(view.Bounds.Width/w,view.Bounds.Height/h);
                if(factor<=0)return;
                tx+=(end.X-start.X)/factor;ty+=(end.Y-start.Y)/factor;drag=end;MoveView();
            };
            surface.PointerReleased+=(_,e)=>{if(drag!=null){drag=null;e.Pointer.Capture(null);}};
            surface.PointerCaptureLost+=(_,_)=>drag=null;
            accept.Click+=(_,_)=>{Render();if(accept.IsEnabled)dialog.Close(true);};
            dialog.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)dialog.Close(false);};
            Update();
            bool accepted;
            try{accepted=await dialog.ShowDialog<bool>(this);}
            finally{timer.Stop();studioDraft(null);sample?.Dispose();}
            if(accepted&&mask!=null&&doc==_viewModel?.Document&&UvSource()==source)
                CommitUvExtension(doc,project,basis,source,Map(),mask,linked.IsChecked==true);
        }
        catch(Exception ex){await ShowMessage(title,ex.Message);}
    }
}
