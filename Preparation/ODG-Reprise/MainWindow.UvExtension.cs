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

    private sealed record JoinPair(ILayer Basis,IShape Source,ILayer Target,IShape Copy,UvJoin? State);
    private JoinPair? SelectedJoin()
    {
        if(IsFinalArtworkPreview||SingleCloneSelection is not {} selected||
            _viewModel?.Document is not Document {Livery:{} p} doc)return null;
        foreach(var layer in doc.Layers)
        {
            var setting=p.Settings(layer);
            if(setting.Composition?.Mask is not Guid mask||layer.IsLocked)continue;
            var state=setting.Join;
            var copy=layer.Shapes.FirstOrDefault(x=>x.Id!=mask&&(x.Id==state?.Copy||
                state==null&&x is LinkedCloneShape {Transform.GuidePlacement.Manual:true}&&x.Name.StartsWith("Raccord UV",StringComparison.Ordinal)));
            if(copy==null||copy.IsLocked)continue;
            var id=state?.Source??(copy as LinkedCloneShape)?.SourceId;
            if(selected!=copy&&selected.Id!=id)continue;
            var basis=doc.Layers.FirstOrDefault(l=>l.Shapes.Any(x=>x.Id==id));
            if(basis==null||basis.IsLocked)continue;
            var source=basis.Shapes.First(x=>x.Id==id);
            if(!source.IsLocked)return new(basis,source,layer,copy,state);
        }
        return null;
    }

    private async void ChangeJoin(bool remove)
    {
        if(SelectedJoin() is not {} pair||_viewModel?.Document is not Document {Livery:{} project} doc)return;
        try
        {
            if(remove)ReplaceJoin(doc,project,pair.Basis,pair.Source,pair,null,null,null,false);
            else if(pair.Copy is LinkedCloneShape clone)
            {
                var independent=clone.IndependentCopy(true);
                var index=pair.Target.Shapes.IndexOf(clone);
                var detached=project;
                if(project.ObjectGraphics is {} effects&&effects.TryGetValue(pair.Source.Id,out var stack))
                    detached=project with{ObjectGraphics=new(effects){[clone.Id]=stack}};
                void Set(IShape shape,LiveryProject p)
                {
                    using var batch=doc.DeferStateChanges();
                    pair.Target.Shapes[index]=shape;doc.Livery=p;
                }
                doc.History.Push(new LiveryEdit("Dissocier le raccord UV",()=>Set(independent,detached),()=>Set(clone,project)));
                _selectionService.ReplaceSelection([independent]);RefreshAfterHistory();
            }
        }
        catch(Exception ex){await ShowMessage("Raccord UV",ex.Message);}
    }

    private void ReplaceJoin(Document doc,LiveryProject project,ILayer basis,IShape source,JoinPair? old,
        UvJoin? state,PixelSelection? from,PixelSelection? to,bool linked)
    {
        if(doc.Livery!=project||!basis.Shapes.Contains(source)||basis.IsLocked||source.IsLocked)
            throw new InvalidOperationException("La source a changé.");
        var original=doc.Layers.FirstOrDefault(l=>l.Id==old?.State?.OriginalLayer)??basis;
        bool isolated=old?.State!=null;
        if(original.IsLocked||isolated&&original==basis||
           isolated&&basis.Shapes.Count!=2||old!=null&&(old.Target.Shapes.Count!=2||
           LinkedCloneService.ExternalDependents(doc,old.Target.Shapes).Count>0))
            throw new InvalidOperationException("Les calques du raccord ont changé. Préservez les objets ajoutés avant de continuer.");
        if(state!=null&&!isolated&&project.Settings(basis).Composition is {Active:true})
            throw new InvalidOperationException("Le calque source possède déjà une composition. Isolez le motif sur un calque simple.");
        int originalIndex=old?.State?.Index??basis.Shapes.IndexOf(source);
        int start=doc.Layers.IndexOf(basis),end=old==null?start+1:doc.Layers.IndexOf(old.Target);
        var next=project with{LayerSettings=project.LayerSettings?.Where(s=>s.Layer!=old?.Target.Id&&(!isolated||s.Layer!=basis.Id)).ToArray()};
        var page=doc.PageBounds;
        Layer Masked(string label,PixelSelection pixels)
        {
            var layer=new Layer(label);
            var stencil=new ImageShape(ImagePixels.CompressRgba(pixels.Width,pixels.Height,MaskRgba(pixels.Coverage)),
                new P(page.CenterX,page.CenterY),null,"Masque de composition"){IsVisible=false,IsLocked=true};
            stencil.Resize(page.Width,page.Height);
            layer.AddShape(stencil);
            next=WithRasterSettings(next,new(layer.Id,Opacity:project.LayerOpacity(basis),
                Export:project.IsExportVisible(basis),Composition:new(Mask:stencil.Id)));
            return layer;
        }
        Layer? left=null,right=null;
        IShape? copy=null;
        if(old!=null&&next.ObjectGraphics is {} previous&&previous.ContainsKey(old.Copy.Id))
            next=next with{ObjectGraphics=previous.Where(x=>x.Key!=old.Copy.Id).ToDictionary()};
        if(state!=null)
        {
            if(from==null||to==null||from.IsEmpty||to.IsEmpty||!LinkedCloneService.CanCreate(doc,source))
                throw new InvalidOperationException("Vérifiez les deux pièces.");
            left=Masked("Raccord UV · source",from);
            right=Masked(linked?"Raccord UV lié":"Raccord UV indépendant",to);
            if(!linked&&old is {State:{} saved,Copy:not LinkedCloneShape})
            {
                copy=old.Copy.Clone();
                copy.DocumentTransform=state.Map*saved.Map.Inverse()*copy.DocumentTransform;
            }
            else
            {
                copy=GuideDuplication.MakeCopy(doc,source,new GuideClonePlacement(GuideOrientation.Horizontal,0,
                    SymmetryContentOrientation.Preserve){Manual=true},linked);
                copy.DocumentTransform=state.Map*copy.DocumentTransform;
            }
            copy.Name=right.Name;right.AddShape(copy);
            next=WithRasterSettings(next,next.Settings(right) with{Join=state with{Copy=copy.Id,OriginalLayer=original.Id,Index=originalIndex}});
            var effectId=old?.Copy is LinkedCloneShape or null?source.Id:old.Copy.Id;
            if(!linked&&project.ObjectGraphics is {} effects&&effects.TryGetValue(effectId,out var stack))
                next=next with{ObjectGraphics=new(next.ObjectGraphics??[]){[copy.Id]=stack}};
        }
        next.Validate();
        void Insert(ILayer layer,int index)
        {
            doc.AddLayer(layer);doc.MoveLayer(layer,Math.Clamp(index,0,doc.Layers.Count-1));
        }
        void Apply(bool forward)
        {
            using var rows=_objectBrowser?.DeferRefresh();
            using var batch=doc.DeferStateChanges();
            var remove=forward?old?.Target:right;
            if(remove!=null)doc.RemoveLayer(remove);
            var before=forward?basis:left??original;
            var after=forward?left??original:basis;
            if(before!=after)
            {
                before.RemoveShape(source);
                if(before!=original)doc.RemoveLayer(before);
                if(after==original)after.Shapes.Insert(Math.Clamp(originalIndex,0,after.Shapes.Count),source);
                else{after.AddShape(source);Insert(after,isolated?start:start+1);}
            }
            if(forward&&right!=null)Insert(right,doc.Layers.IndexOf(after)+1);
            if(!forward&&old!=null)Insert(old.Target,end);
            doc.Livery=forward?next:project;
        }
        doc.History.Push(new LiveryEdit(state==null?"Supprimer le raccord UV":old==null?"Raccorder les pièces UV":"Modifier le raccord UV",
            ()=>Apply(true),()=>Apply(false)));
        _selectionService.ReplaceSelection([copy??source]);RefreshAfterHistory();
    }

    // The outside of a closed wireframe is reachable from the atlas border.
    // The enclosed faces and their shared lines form a candidate, not a 3D match.
    private static byte[] WirePieces(ImagePixels guide)
    {
        int w=guide.Width,h=guide.Height;
        var rgba=guide.Rgba;
        var opaque=GuideHasOpaqueMatte(rgba,w,h);
        var lines=new byte[w*h];
        for(int i=0;i<lines.Length;i++)lines[i]=GuideInk(rgba,i*4,opaque);
        var outside=PixelSelection.Flood(w,h,0,0,(x,y)=>x==0||x==w-1||y==0||y==h-1||lines[y*w+x]<24);
        for(int i=0;i<lines.Length;i++)lines[i]=outside.Coverage[i]==0?(byte)255:(byte)0;
        return lines;
    }

    private static bool InsidePiece(PixelSelection part,P point)
    {
        int x=(int)Math.Floor(point.X),y=(int)Math.Floor(point.Y);
        return (uint)x<part.Width&&(uint)y<part.Height&&part.Coverage[y*part.Width+x]>0;
    }

    // Fit only a locally straight edge, centred on the user's indication.
    private static (P A,P B)? PickEdge(PixelSelection part,P hit,double radius)
    {
        int w=part.Width,h=part.Height;
        double best=radius*radius;
        P? nearest=null;
        var outline=new List<P>();
        int r=(int)Math.Ceiling(radius+24);
        for(int y=Math.Max(1,(int)hit.Y-r);y<Math.Min(h-1,hit.Y+r);y++)
        for(int x=Math.Max(1,(int)hit.X-r);x<Math.Min(w-1,hit.X+r);x++)
        {
            int k=y*w+x;
            var a=part.Coverage;
            if(a[k]==0||a[k-1]!=0&&a[k+1]!=0&&a[k-w]!=0&&a[k+w]!=0)continue;
            var p=new P(x+.5,y+.5);
            outline.Add(p);
            double distance=(hit.X-p.X)*(hit.X-p.X)+(hit.Y-p.Y)*(hit.Y-p.Y);
            if(distance<best){best=distance;nearest=p;}
        }
        if(nearest is not {} center)return null;
        var near=outline.Where(p=>p.DistanceTo(center)<=20).ToArray();
        if(near.Length<12)return null;
        double cx=near.Average(p=>p.X),cy=near.Average(p=>p.Y);
        var angle=.5*Math.Atan2(2*near.Sum(p=>(p.X-cx)*(p.Y-cy)),
            near.Sum(p=>(p.X-cx)*(p.X-cx)-(p.Y-cy)*(p.Y-cy)));
        double u=Math.Cos(angle),v=Math.Sin(angle);
        if(near.Max(p=>Math.Abs((p.X-cx)*v-(p.Y-cy)*u))>2.2)return null;
        var along=(center.X-cx)*u+(center.Y-cy)*v;
        cx+=along*u;cy+=along*v;
        bool left=InsidePiece(part,new(cx-4*v,cy+4*u));
        if(left==InsidePiece(part,new(cx+4*v,cy-4*u)))return null;
        if(!left){u=-u;v=-v;}
        cx+=v*.5;cy-=u*.5;
        return (new(cx-18*u,cy-18*v),new(cx+18*u,cy+18*v));
    }

    private static (P[] Points,bool Flip)? MeshJoin(LiveryObjMesh mesh,PixelSelection a,PixelSelection b,byte[] ink,int w,int h)
    {
        P Uv(MeshCorner c)=>new(mesh.Uvs[c.Uv].X*w,mesh.Uvs[c.Uv].Y*h);
        bool On(PixelSelection mask,P p)=>InsidePiece(mask,new(p.X*mask.Width/w,p.Y*mask.Height/h));
        static double Cross(P p,P q,P r)=>(q.X-p.X)*(r.Y-p.Y)-(q.Y-p.Y)*(r.X-p.X);
        var candidates=new Dictionary<(System.Numerics.Vector3,System.Numerics.Vector3),(P A,P B,P C)>();
        (P[] Points,bool Flip)? result=null;
        DocumentAffine? first=null;
        int contacts=0,matched=0;
        for(int pass=0;pass<2;pass++)
        foreach(var f in mesh.Faces)
        {
            if(!f.ActiveUv)continue;
            var x=Uv(f.A);var y=Uv(f.B);var z=Uv(f.C);
            if(!On(pass==0?a:b,new((x.X+y.X+z.X)/3,(x.Y+y.Y+z.Y)/3)))continue;
            if(!Edge(f.A,f.B,z)||!Edge(f.B,f.C,x)||!Edge(f.C,f.A,y))return null;
            bool Edge(MeshCorner s,MeshCorner t,P third)
            {
                var p=Uv(s);var q=Uv(t);
                var key=(mesh.Positions[s.Position],mesh.Positions[t.Position]);
                if(pass==0)
                {
                    int length=(int)Math.Ceiling(p.DistanceTo(q));
                    if(length<2||length>4*Math.Max(w,h))return true;
                    for(int i=0;i<=length;i++)
                    {
                        double u=p.X+(q.X-p.X)*i/length,v=p.Y+(q.Y-p.Y)*i/length;
                        if(u<1||v<1||u>=w-1||v>=h-1||ink[((int)v*w+(int)u)*4+3]==0)continue;
                        if(On(a,new(u-1,v))&&On(a,new(u+1,v))&&On(a,new(u,v-1))&&On(a,new(u,v+1)))continue;
                        if(!candidates.TryAdd(key,(p,q,third)))return false;
                        contacts++;break;
                    }
                    return true;
                }
                if(!candidates.TryGetValue(key,out var edge))
                {
                    if(!candidates.TryGetValue((key.Item2,key.Item1),out edge))return true;
                    (p,q)=(q,p);
                }
                if(p.DistanceTo(q)<1)return false;
                bool flip=Cross(edge.A,edge.B,edge.C)*Cross(p,q,third)>0;
                if(first is {} map&&(map.Apply(edge.A).DistanceTo(p)>.75||map.Apply(edge.B).DistanceTo(q)>.75||result!.Value.Flip!=flip))return false;
                first??=SeamMap(edge.A,edge.B,p,q,false,flip,0,1,1,0,0);
                result??=([edge.A,edge.B,p,q],flip);
                matched++;return true;
            }
        }
        return contacts==matched?result:null;
    }

    private async void ExtendUv(bool edit=false)
    {
        var old=edit?SelectedJoin():null;
        if(edit&&old==null||_viewModel?.Document is not Document {Livery:{} project} doc)return;
        var source=old?.Source??UvSource();
        if(source==null)return;
        var basis=doc.Layers.First(l=>l.Shapes.Contains(source));
        var saved=old?.State;
        string title=edit?"Modifier le raccord UV":"Raccord UV";
        try
        {
            EndInlineTextEditing();
            var dialog=LiveryDialog(title,out _);
            dialog.Width=1120;dialog.Height=745;dialog.MinWidth=735;dialog.MinHeight=540;
            var shell=new Grid{Margin=new Thickness(14),ColumnDefinitions=new("*,345"),ColumnSpacing=16};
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
            right.Children.Add(WorkshopHeading(title,20));
            var prompt=LiveryLabel("");Grid.SetRow(prompt,1);right.Children.Add(prompt);
            var tools=new ScrollViewer{Content=panel};Grid.SetRow(tools,2);right.Children.Add(tools);
            var accept=new Button{Name="JoinApply",Content="Valider le raccord",Classes={"accent"},IsEnabled=false};
            var footer=LiveryRow(CrewButton("Annuler",dialog.Close),accept);
            accept.Padding=new Thickness(9,5);accept.FontSize=12;
            Grid.SetRow(footer,3);right.Children.Add(footer);
            Action<byte[]?> studioDraft=_=>{};
#if ODL_STUDIO_PRODUCT
            if(_studio007 is {Shown:true,Ready:true} studio&&studio.Doc==doc&&project.Model?.UvConfirmed==true)
            {
                studioDraft=bytes=>{studio.SeamHidden=bytes==null?null:[source.Id,old?.Copy.Id??Guid.Empty];studio.SeamDraft=bytes==null?null:(pixels=>BlendSeam(pixels,project.Width,project.Height,bytes,w,h));studio.Queue();};
                panel.Children.Add(LiveryLabel("Aperçu 3D actif dans l’atelier · Déplacez la fenêtre pour le voir."));
            }
#endif
            var variant=ActivePilot(doc);
            var background=CaptureLiveryPaint(doc,project,null,w,h,variant,applyUvPadding:false,previewArea:area);
            var clean=CaptureLiveryPaint(doc,project,null,w,h,variant,rootShapes:l=>l.Shapes.Where(s=>s!=source&&s!=old?.Copy),
                applyUvPadding:false,previewArea:area);
            byte[] Motif(IShape shape,ILayer layer,DocumentAffine matrix)=>RasterExportScene.Capture(doc,
                RasterExportScope.Selection,[shape],null,CreateShapeControl,frameBounds:page,
                includeLayer:l=>l==layer,respectLayerVisibility:false,rootShapes:_=>[shape],
                effectOverride:(_,effect)=>effect with{Mask=null},previewTransform:_=>matrix).ReadTextureBytes(w,h,area);
            var originalInk=Motif(source,basis,DocumentAffine.Identity);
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
            PixelSelection? from=null,mask=null;
            byte[]? enclosed=null;
            P? firstHit=null;
            bool manual=false,assisted=false;
            var firstLabel=WorkshopHeading("",15);var secondLabel=WorkshopHeading("",15);
            var info=LiveryLabel("");
            var hints=new StackPanel{Spacing=8};
            tools.Content=hints;
            var more=new Expander{Header="Ajustements avancés",Content=panel,IsExpanded=false,
                HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            var sourceOutline=new Avalonia.Controls.Shapes.Path{Stroke=Brushes.DeepSkyBlue,IsHitTestVisible=false};
            var destOutline=new Avalonia.Controls.Shapes.Path{Stroke=Brushes.Orange,IsHitTestVisible=false};
            foreach(var outline in new[]{sourceOutline,destOutline})
            {
                outline.RenderTransformOrigin=new RelativePoint(0,0,RelativeUnit.Relative);
                outline.RenderTransform=new ScaleTransform((double)w/size.Width,(double)h/size.Height);
                surface.Children.Add(outline);
            }
            bool tracing=false;
            double zoom=1,tx=0,ty=0;
            Bitmap? sample=null;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(95)};
            void Queue(){accept.IsEnabled=false;timer.Stop();if(points.Count==4&&from!=null&&mask!=null)timer.Start();}
            var invert=new CheckBox{Content="Inverser le sens"};
            void Mark()
            {
                marks.Children.Clear();
                sourceOutline.StrokeThickness=destOutline.StrokeThickness=3*size.Width/w/zoom;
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
                Edge(2,Brushes.Orange,invert.IsChecked==true);
                for(int i=1;i<polygon.Count;i++)Stroke(polygon[i-1],polygon[i],Brushes.Orange,3);
                if(polygon.Count>=3)Stroke(polygon[^1],polygon[0],Brushes.Orange,2);
            }
            var linked=new CheckBox{Content="Copie liée à la source",IsChecked=old==null||old.Copy is LinkedCloneShape};
            var flip=new CheckBox{Content="Inverser la profondeur"};
            var wireToggle=new CheckBox{Content="Guide UV",IsChecked=true,IsEnabled=wire!=null};
            wireToggle.IsCheckedChanged+=(_,_)=>grid.IsVisible=wireToggle.IsChecked==true;
            var legacyBase=saved?.LegacyBase;
            Button back=null!,trace=null!,close=null!,useSelection=null!,restart=null!,focus=null!;
            back=CrewButton("Point précédent",()=>{
                if(tracing&&polygon.Count>0)polygon.RemoveAt(polygon.Count-1);
                else if(points.Count>0)points.RemoveRange(manual?points.Count-1:Math.Max(0,points.Count-2),manual?1:Math.Min(2,points.Count));
                Update();
            });
            restart=CrewButton("Désigner les deux segments",()=>{points.Clear();legacyBase=null;manual=true;tracing=false;Update();});
            restart.Name="JoinSegments";
            panel.Children.Add(LiveryRow(back,restart));
            trace=CrewButton("Tracer la pièce",()=>{polygon.Clear();tracing=true;Update();});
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
            panel.Children.Add(flip);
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
            void Defaults()
            {
                angle.Value=dx.Value=dy.Value=0;scale.Value=width.Value=depth.Value=100;
                invert.IsChecked=flip.IsChecked=false;
            }
            var reset=CrewButton("Réinitialiser",()=>{
                Defaults();legacyBase=null;from=mask=null;points.Clear();polygon.Clear();manual=assisted=tracing=false;firstHit=null;
                sourceOutline.Data=destOutline.Data=null;linked.IsChecked=old==null||old.Copy is LinkedCloneShape;
                Update();
            });
            footer.Children.Insert(0,reset);
            panel.Children.Add(CrewButton("Réinitialiser les réglages",Defaults));
            panel.Children.Add(wireToggle);
            hints.Children.Add(firstLabel);hints.Children.Add(secondLabel);
            hints.Children.Add(invert);hints.Children.Add(linked);
            hints.Children.Add(info);
            focus=CrewButton("Voir le raccord de près",()=>{
                if(points.Count!=4)return;
                var cx=points.Average(x=>x.X);var cy=points.Average(x=>x.Y);
                double span=Math.Max(points.Max(x=>x.X)-points.Min(x=>x.X),points.Max(x=>x.Y)-points.Min(x=>x.Y));
                zoom=Math.Clamp(.75*Math.Min(w,h)/Math.Max(1,span),1,10);
                tx=w*.5-zoom*cx;ty=h*.5-zoom*cy;MoveView();
            });
            focus.Name="JoinFocus";
            hints.Children.Add(LiveryRow(focus,CrewButton("Vue entière",()=>{zoom=1;tx=ty=0;MoveView();})));
            hints.Children.Add(more);
            hints.Children.Add(WorkshopSecondary("Molette pour zoomer · Glisser avec le bouton droit pour déplacer la vue."));
            hints.Children.Add(WorkshopSecondary("Les parties hors de la source seront masquées, y compris sur les autres pièces. Supprimer le raccord restaure le motif."));
            P World(P p)=>new(page.MinX+p.X*page.Width/w,page.MinY+p.Y*page.Height/h);
            DocumentAffine Map()
            {
                double Read(NumericUpDown field)=>(double)(field.Value??throw new InvalidOperationException("Complétez les réglages."));
                return SeamMap(World(points[0]),World(points[1]),World(points[2]),World(points[3]),
                    invert.IsChecked==true,flip.IsChecked==true,Read(angle),Read(scale)*Read(width)/10000,
                    Read(scale)*Read(depth)/10000,Read(dx)*page.Width/size.Width,Read(dy)*page.Height/size.Height)*(legacyBase??DocumentAffine.Identity);
            }
            void Render()
            {
                timer.Stop();accept.IsEnabled=false;
                if(points.Count!=4||from==null||mask==null)return;
                try
                {
                    var matrix=Map();
                    var ink=old is {State:{} stored,Copy:not LinkedCloneShape}&&linked.IsChecked!=true
                        ?Motif(old.Copy,old.Target,matrix*stored.Map.Inverse()):Motif(source,basis,matrix);
                    var result=(byte[])clean.Clone();
                    bool visible=false,hasSource=false;
                    for(int y=0;y<h;y++)
                    for(int x=0;x<w;x++)
                    {
                        int k=(y*w+x)*4;
                        int index=(int)((y+.5)*size.Height/h)*size.Width+(int)((x+.5)*size.Width/w);
                        if(from.Coverage[index]!=0)
                        {
                            Array.Copy(originalInk,k,ink,k,4);
                            ink[k+3]=(byte)(ink[k+3]*from.Coverage[index]/255);
                            hasSource|=ink[k+3]!=0;
                        }
                        else
                        {
                            ink[k+3]=(byte)(ink[k+3]*mask.Coverage[index]/255);
                            visible|=ink[k+3]!=0;
                        }
                    }
                    BlendSeam(result,w,h,ink,w,h);
                    var previous=sample;
                    paint.Source=sample=Picture(w,h,result);
                    previous?.Dispose();
                    accept.IsEnabled=visible&&hasSource;
                    studioDraft(accept.IsEnabled?ink:null);
                    prompt.Text=!hasSource?"Le motif ne touche pas la source.":!visible?"Aucun prolongement visible. Vérifiez le bord ou inversez la profondeur.":
                        assisted?"Vérifiez le raccord · alignement assisté, à confirmer.":"Vérifiez le raccord.";
                }
                catch(Exception ex){prompt.Text=ex.Message;studioDraft(null);}
            }
            timer.Tick+=(_,_)=>Render();
            invert.IsCheckedChanged+=(_,_)=>{Mark();Queue();};
            linked.IsCheckedChanged+=(_,_)=>Queue();
            flip.IsCheckedChanged+=(_,_)=>Queue();
            void Update()
            {
                Mark();
                focus.IsEnabled=points.Count==4;
                firstLabel.Text=from==null?"①  Source":"✓  Pièce source sélectionnée";
                secondLabel.Text=mask==null?"②  Destination":"✓  Pièce destination sélectionnée";
                firstLabel.Foreground=Brushes.DeepSkyBlue;secondLabel.Foreground=Brushes.Orange;
                close.IsEnabled=tracing&&polygon.Count>=3;
                trace.IsEnabled=useSelection.IsEnabled=from==null||mask==null;
                restart.IsEnabled=mask!=null&&from!=null;
                back.IsEnabled=points.Count>0||polygon.Count>0;
                info.Text=from!=null&&mask!=null?"Confinement des deux pièces actif":"Le confinement suit le contour des pièces.";
                prompt.Text=tracing?"Cliquez autour de la pièce, puis fermez le contour.":
                    from==null?"Cliquez sur la pièce source, près du bord à prolonger.":
                    mask==null?"Cliquez sur la pièce destination, près du bord correspondant.":
                    points.Count==4?"Vérifiez le raccord.":manual?points.Count switch{
                        0=>"Indiquez le début du bord source.",1=>"Indiquez la fin du bord source.",
                        2=>"Indiquez le début correspondant sur la destination.",_=>"Indiquez la fin du bord destination."}:
                    points.Count==0?"Bords ambigus · cliquez sur le bord source au passage du motif.":"Cliquez sur le bord correspondant en orange.";
                if(points.Count<4){paint.Source=original;studioDraft(null);}
                Queue();
            }
            P Pixels(P point)=>new(point.X*size.Width/w,point.Y*size.Height/h);
            P Display(P p)=>new(p.X*w/size.Width,p.Y*h/size.Height);
            bool Indicate(P point)
            {
                var part=points.Count==0?from:mask;
                if(part==null||PickEdge(part,Pixels(point),Math.Clamp(10*size.Width/w/zoom,4,36)) is not {} edge)return false;
                var a=Display(edge.A);var b=Display(edge.B);
                if(points.Count==2)
                {
                    // Align outward with inward, without reflecting the artwork.
                    (a,b)=(b,a);
                }
                points.Add(a);points.Add(b);assisted=true;
                return true;
            }
            void SetMask(PixelSelection pixel,P? hit=null)
            {
                var piece=new PixelSelection(size.Width,size.Height,ProtectRasterScope(doc,project,size,pixel.Coverage));
                if(piece.IsEmpty){prompt.Text="Pièce protégée ou vide.";return;}
                if(from==null)
                {
                    from=piece;firstHit=hit;sourceOutline.Data=SelectionOutline(from);
                }
                else
                {
                    for(int i=0;i<piece.Coverage.Length;i++)
                        if(piece.Coverage[i]!=0&&from.Coverage[i]!=0){prompt.Text="Ces pièces se chevauchent. Choisissez une autre destination.";return;}
                    mask=piece;destOutline.Data=SelectionOutline(mask);
                }
                tracing=false;polygon.Clear();
                if(from!=null&&mask!=null&&points.Count==0)
                {
                    if(GetUvCoverage(doc,project,size)?.ConfirmedMesh is {} mesh&&MeshJoin(mesh,from,mask,originalInk,w,h) is {} match)
                    {
                        points.AddRange(match.Points);flip.IsChecked=match.Flip;
                    }
                    else if(firstHit is {} start&&hit is {} end&&Indicate(start))Indicate(end);
                }
                Update();
            }
            void Pick(P point)
            {
                if(point.X<0||point.X>=w||point.Y<0||point.Y>=h)return;
                if(tracing){polygon.Add(point);Mark();close.IsEnabled=polygon.Count>=3;back.IsEnabled=true;return;}
                try
                {
                    if(from!=null&&mask!=null)
                    {
                        if(points.Count==4)return;
                        if(manual)
                        {
                            if(points.Count%2==1&&points[^1].DistanceTo(point)<.5)return;
                            points.Add(point);assisted=true;
                        }
                        else if(!Indicate(point))
                        {
                            manual=true;points.Clear();more.IsExpanded=true;
                        }
                        Update();return;
                    }
                    var pos=Pixels(point);
                    int x=(int)pos.X,y=(int)pos.Y;
                    var (found,label,blocked)=FindUvIslands(doc,project,size,x,y);
                    if(!blocked&&found is [var single]){SetMask(single.Mask(),point);return;}
                    if(!blocked&&found.Length==0&&GetUvCoverage(doc,project,size)==null&&
                        LiveryTextures.ArtworkGuide(doc,project) is {} image&&(image.Width,image.Height)==size)
                    {
                        enclosed??=WirePieces(image);
                        var piece=PixelSelection.Flood(size.Width,size.Height,x,y,(u,v)=>enclosed[v*size.Width+u]!=0);
                        if(!piece.IsEmpty&&piece.Coverage.AsSpan().IndexOf((byte)0)>=0)
                        {
                            SetMask(piece,point);return;
                        }
                    }
                    more.IsExpanded=true;
                    prompt.Text=(blocked?label:"Contour non identifié.")+" Utilisez la sélection UV ou tracez la pièce.";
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
            PixelSelection ReadMask(ILayer layer)
            {
                var key=project.Settings(layer).Composition?.Mask;
                var image=layer.Shapes.OfType<ImageShape>().FirstOrDefault(x=>x.Id==key)?.AvailablePixels
                    ??throw new IOException("Masque du raccord absent.");
                return new(size.Width,size.Height,RasterUvCoverage.ResizeAlpha(image,size.Width,size.Height));
            }
            if(old!=null)
            {
                mask=ReadMask(old.Target);destOutline.Data=SelectionOutline(mask);
                if(saved is {Edges.Length:8})
                {
                    from=ReadMask(basis);sourceOutline.Data=SelectionOutline(from);
                    for(int i=0;i<8;i+=2)points.Add(new(saved.Edges[i]*w,saved.Edges[i+1]*h));
                    angle.Value=saved.Angle;dx.Value=saved.X;dy.Value=saved.Y;
                    scale.Value=saved.Scale;width.Value=saved.Width;depth.Value=saved.Depth;
                    invert.IsChecked=saved.Reverse;flip.IsChecked=saved.Flip;
                }
                else if(old.Copy is LinkedCloneShape legacy)
                {
                    legacyBase=legacy.Materialize().DocumentTransform*source.DocumentTransform.Inverse();
                    var bounds=legacy.GetWorldBounds();
                    var center=new P((bounds.CenterX-page.MinX)*w/page.Width,(bounds.CenterY-page.MinY)*h/page.Height);
                    points.AddRange([center,new(center.X+20,center.Y),center,new(center.X+20,center.Y)]);
                    assisted=true;
                }
            }
#if ODL_STUDIO_PRODUCT
            if(Studio007Start.Proof!=null)surface.Tag=(Action<double,double>)((x,y)=>Pick(Display(new(x,y))));
#endif
            Update();
            bool accepted;
            try{accepted=await dialog.ShowDialog<bool>(this);}
            finally{timer.Stop();studioDraft(null);sample?.Dispose();}
            if(accepted&&mask!=null&&from!=null&&doc==_viewModel?.Document)
            {
                var state=new UvJoin(source.Id,Guid.Empty,basis.Id,0,points.SelectMany(p=>new[]{p.X/w,p.Y/h}).ToArray(),
                    invert.IsChecked==true,flip.IsChecked==true,angle.Value!.Value,dx.Value!.Value,dy.Value!.Value,
                    scale.Value!.Value,width.Value!.Value,depth.Value!.Value,Map(),legacyBase);
                ReplaceJoin(doc,project,basis,source,old,state,from,mask,linked.IsChecked==true);
            }
        }
        catch(Exception ex){await ShowMessage(title,ex.Message);}
    }
}
