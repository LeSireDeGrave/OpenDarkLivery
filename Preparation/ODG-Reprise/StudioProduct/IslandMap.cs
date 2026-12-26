// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SkiaSharp;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

internal sealed class IslandMap
{
    internal readonly ModelAtlas Atlas;
    internal readonly Dictionary<string,int[]> Faces;
    private readonly PersonalModel source;
    private readonly int w,h;
    private readonly int[] data;
    private IslandSettings? prior;
    private ImagePixels? visual;
    private int[]? clipped;
    private byte[]? mask;
    internal IslandMap(PersonalModel model,int width,int height){
        source=model;Atlas=model.Atlas!;w=width;h=height;
        Faces=JsonSerializer.Deserialize<Dictionary<string,int[]>>(File.ReadAllBytes(model.Data("faces.json")))!;
        var bytes=File.ReadAllBytes(model.Data("triangles.bin"));
        if(bytes.Length%28!=0)throw new InvalidDataException("Cache UV incomplet");
        data=new int[bytes.Length/4];Buffer.BlockCopy(bytes,0,data,0,bytes.Length);
    }
    internal IEnumerable<int> All=>Enumerable.Range(1,Atlas.Count);
    internal int[] Query(double u,double v,double endU,double endV){
        double x=u*(w-1),y=v*(h-1),r=endU*(w-1),b=endV*(h-1);
        var found=new HashSet<int>();
        for(int i=0;i<data.Length;i+=7){
            double ax=data[i+1],ay=data[i+2],bx=data[i+3],by=data[i+4],cx=data[i+5],cy=data[i+6];
            if(Math.Max(ax,Math.Max(bx,cx))<Math.Min(x,r)||Math.Min(ax,Math.Min(bx,cx))>Math.Max(x,r)||
               Math.Max(ay,Math.Max(by,cy))<Math.Min(y,b)||Math.Min(ay,Math.Min(by,cy))>Math.Max(y,b))continue;
            bool Separates(double a,double d,double e,double f){
                double Cross(double m,double n)=>(e-a)*(n-d)-(f-d)*(m-a);
                var sign=Math.Sign((bx-ax)*(cy-ay)-(cx-ax)*(by-ay));
                return sign==0||Cross(x,y)*sign<0&&Cross(r,y)*sign<0&&Cross(r,b)*sign<0&&Cross(x,b)*sign<0;
            }
            if(!Separates(ax,ay,bx,by)&&!Separates(bx,by,cx,cy)&&!Separates(cx,cy,ax,ay))found.Add(data[i]);
        }
        return found.Order().ToArray();
    }
    private void Paint(SKCanvas canvas,HashSet<int> ids,SKColor color){
        using var paint=new SKPaint{Color=color,Style=SKPaintStyle.Fill};
        using var path=new SKPath();
        for(int i=0;i<data.Length;i+=7){
            if(!ids.Contains(data[i]))continue;
            path.Rewind();path.MoveTo(data[i+1],data[i+2]);path.LineTo(data[i+3],data[i+4]);path.LineTo(data[i+5],data[i+6]);path.Close();
            canvas.DrawPath(path,paint);
        }
    }
    private (int Id, PixelSelection Selection)? recent;
    internal UvIslandCandidate Candidate(int id) =>
        new($"personal:{id}", $"Îlot UV {id} · modèle personnel", UvEntryOrigin.ProfileSelection, () =>
        {
            if (recent is { } cached && cached.Id == id) return cached.Selection;
            var selection = new PixelSelection(w,h,RenderMask([id]));
            recent = (id,selection);
            return selection;
        });

    internal byte[]? Mask(IslandSettings? settings){
        if(settings?.Clip!=true)return null;
        var ids=settings.Selection??[];
        if(mask!=null&&clipped!=null&&ids.SequenceEqual(clipped))return mask;
        mask=RenderMask(ids);
        clipped=ids;
        return mask;
    }
    private byte[] RenderMask(int[] ids){
        using var bmp=new SKBitmap(w,h,SKColorType.Alpha8,SKAlphaType.Premul);
        using var canvas=new SKCanvas(bmp);canvas.Clear(SKColors.Transparent);Paint(canvas,ids.ToHashSet(),SKColors.White);
        var mask=new byte[checked(w*h)];
        var data=bmp.GetPixelSpan();
        for(int y=0;y<h;y++)data.Slice(y*bmp.RowBytes,w).CopyTo(mask.AsSpan(y*w,w));
        return mask;
    }
    internal ImagePixels Guide(IslandSettings settings){
        if(visual!=null&&prior==settings)return visual;
        using var bmp=new SKBitmap(w,h,SKColorType.Rgba8888,SKAlphaType.Unpremul);
        using var canvas=new SKCanvas(bmp);canvas.Clear(SKColors.Transparent);
        var hidden=(settings.Hidden??[]).ToHashSet();
        Paint(canvas,(settings.Selection??[]).Except(hidden).ToHashSet(),new SKColor(255,172,26,155));
        if(!SKColor.TryParse(settings.Color,out var color))color=SKColors.DeepSkyBlue;
        void Draw(string name,SKColor ink,int radius){
            using var image=SKBitmap.Decode(source.Data(name));
            using var paint=new SKPaint{ColorFilter=SKColorFilter.CreateBlendMode(ink,SKBlendMode.SrcIn)};
            for(int y=-radius;y<=radius;y++)for(int x=-radius;x<=radius;x++)canvas.DrawBitmap(image,x,y,paint);
        }
        if(settings.Mode is 1 or 2)Draw("triangles.png",color.WithAlpha(settings.Mode==1?(byte)90:(byte)255),0);
        if(settings.Mode!=2 && source.Template is string guide){
            using var official=SKBitmap.Decode(guide);
            canvas.DrawBitmap(official,0,0);
        }else if(settings.Mode!=2)Draw("uv.png",color,Math.Clamp(settings.Stroke-1,0,3));
        if(hidden.Count>0){
            using var erase=new SKBitmap(w,h,SKColorType.Alpha8,SKAlphaType.Premul);
            using var ec=new SKCanvas(erase);ec.Clear(SKColors.Transparent);Paint(ec,hidden,SKColors.White);
            using var clear=new SKPaint{BlendMode=SKBlendMode.DstOut};canvas.DrawBitmap(erase,0,0,clear);
        }
        if(settings.Overlap){
            using var overlap=SKBitmap.Decode(source.Data("overlap.png"));
            var bytes=overlap.GetPixelSpan();var dest=bmp.GetPixelSpan();
            for(int i=0;i<w*h;i++)if(bytes[i*overlap.BytesPerPixel]>0){dest[4*i]=255;dest[4*i+1]=35;dest[4*i+2]=102;dest[4*i+3]=185;}
        }
        visual=ImagePixels.FromRgba(w,h,bmp.GetPixelSpan());prior=settings;return visual;
    }
}

public partial class MainWindow
{
    private sealed partial class StudioPane
    {
        private bool Picking,sentFaces;
        private int pickMode;
        internal IslandSettings Settings=>Doc.Livery!.Model!.Islands??new IslandSettings(Doc.OdlId);
        internal int Marked;
        private JsonElement Orbit;
        internal void CopyView(StudioPane from){
            Orbit=from.Orbit;
            if(Ready)RestoreOrbit();
        }
        private void RestoreOrbit(){
            if(Orbit.ValueKind==JsonValueKind.Object)
                Host.Post(new{op="orbit",eye=Orbit.GetProperty("eye"),aim=Orbit.GetProperty("aim")});
        }
        internal void SendSelection(){
            if(!Ready||Car.Islands==null)return;
            Host.Post(new{op="islands",faces=sentFaces?null:Car.Islands.Faces,ids=Settings.Selection??[],pick=Picking,mode=pickMode});sentFaces=true;
        }
        internal void SetIslands(IslandSettings settings){
            var project=Doc.Livery!;
            Doc.Livery=project with {Model=project.Model! with {Islands=settings}};
            Doc.History.InvalidateSavePoint();Doc.NotifyModified();
            owner.ClearCreationReference();owner.RedrawShapes();SendSelection();Queue();
            info.Text=$"{settings.Selection?.Length??0} îlot(s) sélectionné(s) · "+(settings.Clip?"Décoration confinée":"Décoration libre")+
                (Car.Islands!.Atlas.Ambiguous?" · Texels communs possibles, non indépendants":"");
        }
        internal void SelectIslands(int[] ids,bool toggle){
            var next=toggle?(Settings.Selection??[]).ToHashSet():new HashSet<int>();
            foreach(int id in ids.Except(Settings.Hidden??[]))if(!next.Add(id))next.Remove(id);
            SetIslands(Settings with {Selection=next.Order().ToArray()});
        }
        private void BeginPick(PointerPressedEventArgs e,double u,double v){
            var canvas=owner.CanvasViewport;
            var target=canvas.InteractionSurface;
            void End(object? sender,PointerReleasedEventArgs up){
                target.RemoveHandler(InputElement.PointerReleasedEvent,End);
                up.Handled=true;up.Pointer.Capture(null);
                var point=canvas.ViewportState.ScreenToWorld(up.GetPosition(target));
                var end=Doc.Livery!.CanvasToUv(Doc.PageBounds,point.X,point.Y);
                var hits=Car.Islands!.Query(u,v,end.U,end.V);
                SelectIslands(hits,e.KeyModifiers.HasFlag(KeyModifiers.Control));
            }
            target.AddHandler(InputElement.PointerReleasedEvent,End,RoutingStrategies.Tunnel);
            e.Pointer.Capture(target);
        }
        private void PickFromView(JsonElement q){
            if(Car.Islands==null)return;
            int material=q.GetProperty("material").GetInt32();
            if(material!=Car.Islands.Atlas.Index){owner.ChooseSurface(this,material);return;}
            SelectIslands(q.GetProperty("ids").Deserialize<int[]>()??[],q.GetProperty("toggle").GetBoolean());
        }
        private Button IslandButton(){
            var button=WorkshopButton("Îlots UV…",IslandOptions);
            button.IsEnabled=Car.Islands!=null;
            ToolTip.SetTip(button,"Alt + clic ou rectangle en 2D et Alt + clic en 3D. Ctrl pour ajouter ou retirer.");
            return button;
        }
        private void IslandOptions(){
            if(Car.Islands is not {} map)return;
            var state=Settings;
            var dialog=new Window{Title="Îlots UV",Width=540,Height=690,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var modes=new ComboBox{ItemsSource=new[]{"Contours des îlots","Contours et maillage","Triangulation","Original et contours","Final et contours","UV seules"},SelectedIndex=state.Mode};
            var method=new ComboBox{ItemsSource=new[]{"Îlot UV","Matériau","Maillage"},SelectedIndex=pickMode};
            var pick=new CheckBox{Content="Sélection par clic dans les deux vues",IsChecked=Picking};
            var clip=new CheckBox{Content="Confiner la décoration aux îlots sélectionnés",IsChecked=state.Clip};
            var overlap=new CheckBox{Content="Afficher en rose les texels partagés",IsChecked=state.Overlap};
            var color=new TextBox{Text=state.Color,Width=130};
            var width=new Slider{Minimum=1,Maximum=4,Value=state.Stroke,Width=130};
            var opacity=new Slider{Minimum=0,Maximum=1,Value=owner._uvReferenceOpacity,Width=130};
            var names=new Dictionary<int,string>(state.Names??new());
            var selected=(state.Selection??[]).ToHashSet();
            var hidden=(state.Hidden??[]).ToHashSet();
            var list=new ComboBox{Width=210};
            void Populate(int index){list.ItemsSource=map.All.Select(i=>(selected.Contains(i)?"✓ ":"")+names.GetValueOrDefault(i,"Îlot "+i)).ToArray();list.SelectedIndex=index;}
            Populate(Math.Max(0,selected.FirstOrDefault()-1));
            var name=new TextBox{PlaceholderText="Nom de l’îlot",Width=180};
            Button Action(string title,Action operation)=>WorkshopButton(title,()=>{operation();Populate(list.SelectedIndex);});
            var panel=new StackPanel{Spacing=10,Margin=new Thickness(18),Children={
                WorkshopHeading($"{map.Atlas.Count} îlots · UV {map.Atlas.Current.Channel}",20),
                WorkshopSecondary("Alt + clic ou rectangle en 2D · Alt + clic en 3D · Ctrl pour ajouter ou retirer"),
                LiveryRow(modes,method),pick,
                WorkshopSecondary("Couleur · épaisseur · opacité"),LiveryRow(color,width,opacity),
                LiveryRow(list,Action("Ajouter / retirer",()=>{int i=list.SelectedIndex+1;if(!selected.Add(i))selected.Remove(i);})),
                LiveryRow(name,Action("Renommer",()=>{if(!string.IsNullOrWhiteSpace(name.Text))names[list.SelectedIndex+1]=name.Text;})),
                LiveryRow(Action("Tous",()=>selected=map.All.ToHashSet()),Action("Aucun",selectedClear),Action("Inverser",()=>selected=map.All.Except(selected).ToHashSet())),
                LiveryRow(Action("Isoler",()=>hidden=map.All.Except(selected).ToHashSet()),Action("Masquer",()=>hidden.UnionWith(selected)),Action("Restaurer",()=>hidden.Clear())),
                clip,overlap,WorkshopSecondary((map.Atlas.Outside?"UV hors cadre. ":"")+(map.Atlas.Reversed?"Orientation inversée détectée. ":"")+
                    (map.Atlas.Ambiguous?"Recouvrement d’intention indéterminée. Les mêmes texels ne peuvent pas porter deux décors indépendants.":"")),
                LiveryRow(WorkshopButton("Appliquer",()=>{
                    Picking=pick.IsChecked==true;pickMode=method.SelectedIndex;
                    owner._uvReferenceOpacity=opacity.Value;
                    SetIslands(state with {Mode=modes.SelectedIndex,Selection=selected.ToArray(),Hidden=hidden.ToArray(),Names=names,
                        Color=color.Text??state.Color,Stroke=(int)width.Value,Alpha=opacity.Value,Clip=clip.IsChecked==true,Overlap=overlap.IsChecked==true});
                    dialog.Close();
                },true),WorkshopButton("Annuler",dialog.Close))}};
            void selectedClear()=>selected.Clear();
            dialog.Content=new ScrollViewer{Content=panel};dialog.ShowDialog(owner);
        }
    }
    private void CaptureMaterials(StudioPane pane)
    {
        if(pane.Car.Islands==null)return;
        var state=pane.Settings;
        var layers=new Dictionary<int,byte[]>(state.Materials??new());
        layers.Remove(pane.Car.Islands.Atlas.Index);
        foreach(var page in _workshops.Pages){
            if(page._studio007 is not { Car.Islands:{} map } other||other==pane||
               other.Settings.Session!=state.Session||other.Car.Sha!=pane.Car.Sha)continue;
            var project=other.Doc.Livery!;
            try{
                other.Doc.Livery=project with {Model=project.Model! with {Islands=other.Settings with{Materials=null}}};
                using var buffer=new MemoryStream();
                OdlArchive.Write(buffer,OdlGraphMapper.Capture(other.Doc));
                layers[map.Atlas.Index]=buffer.ToArray();
            }finally{other.Doc.Livery=project;}
        }
        var active=pane.Doc.Livery!;
        pane.Doc.Livery=active with {Model=active.Model! with {Islands=state with{Materials=layers.Count==0?null:layers}}};
    }

    private Dictionary<int,(int W,int H,byte[] Data)> CollectMaterials(StudioPane pane,IEnumerable<int> selected)
    {
        var result=new Dictionary<int,(int,int,byte[])>();
        foreach(var slot in selected){
            var doc=pane.Doc;
            var car=pane.Car;
            if(slot!=car.Islands!.Atlas.Index){
                using var stream=new MemoryStream(pane.Settings.Materials![slot]);
                doc=OdlArchive.Read(stream).Document;
                if(doc.Livery is not {} p || !PersonalModel.IsPersonal(p.Vehicle))throw new InvalidDataException("Projet de matériau absent.");
                car=new StudioProfile(p.Vehicle);car.Validate(doc);
                if(car.Sha!=pane.Car.Sha||car.Islands?.Atlas.Index!=slot)throw new InvalidDataException("Atlas étranger au véhicule.");
            }
            if(car.Islands!.Atlas.Current.Protected&&!File.Exists(car.Personal!.Data("editable")))throw new InvalidDataException("Matériau protégé · "+car.Material);
            result[slot]=(car.Size,car.Height,StudioPixels(doc,car,true));
        }
        return result;
    }

    private static void WriteVehicleGlb(PersonalModel model,string path,Dictionary<int,(int W,int H,byte[] Data)> textures)
    {
        if(File.Exists(path))throw new IOException("Choisissez un nouveau nom de GLB.");
        var info=new System.Diagnostics.ProcessStartInfo(Path.Combine(Studio007Start.Engine,"python","python.exe")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true,
            ArgumentList={"-I","-B",Path.Combine(Studio007Start.Root,"vehicle_uv.py"),model.Mesh,path,"export"}};
        foreach(var slot in textures.Keys)info.ArgumentList.Add(slot.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var proc=System.Diagnostics.Process.Start(info)!;
        var error=proc.StandardError.ReadToEndAsync();
        using(var writer=new BinaryWriter(proc.StandardInput.BaseStream)){
            foreach(var value in textures.Values){
                var png=LiveryTextures.EncodePng(value.W,value.H,value.Data);
                writer.Write(png.Length);writer.Write(png);
            }
        }
        proc.WaitForExit();
        if(proc.ExitCode!=0)throw new InvalidDataException(error.GetAwaiter().GetResult());
    }
}
