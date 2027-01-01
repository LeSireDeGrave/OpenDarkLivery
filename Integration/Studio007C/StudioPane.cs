// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private StudioPane? _studio007;
    private static bool _run007;
    private StudioProfile? _prepared007;
    private void AddStudio007Cards(StackPanel main)
    {
        if(Studio007Start.Proof!=null && !_run007){
            _run007=true;
            Dispatcher.UIThread.Post(RunStudio007Proof,DispatcherPriority.Background);
        }
    }

    private bool _opening007;
    private async Task CreateStudio007(string key)
    {
        if(_opening007||_odlIoBusy)return;
        _opening007=true;
        try{
            var car=await Task.Run(()=>new StudioProfile(key));
            if(_workshopEditorOpened || _workshops.Active!=this || _odlIoBusy || _workshopDraft!=null)return;
            if(_viewModel?.Document is not Document current || !await ConfirmDiscardChangesAsync())return;
            var doc=car.Create();
            OdlSession.Reset();
            current.AdoptOdl(doc,null);
            current.History.InvalidateSavePoint();current.NotifyModified();
            _prepared007=car;
            RefreshOpenedDocument();
            CanvasViewport.CancelPendingImportedFit();
            RefreshDocumentBackground();
        }catch(Exception ex){
            if(Studio007Start.Proof!=null)throw;
            await ShowMessage("Studio 3D",ex.Message);
        }finally{_opening007=false;}
    }
    private void AttachStudio007(Document document,LiveryProject project)
    {
        if(project.Game!="studio3d" || project.Vehicle is not ("formula" or "zhonghua") || project.Model==null)return;
        try{
            var car=_prepared007??new StudioProfile(project.Vehicle);
            car.Validate(document);
            var pane=new StudioPane(this,document,car);
            _studio007=pane;
            _workshopPreviewHost!.Content=pane.Frame;
            _workshopToolbar!.Children.Add(pane.Tools);
            ArrangeStudio007();
            Dispatcher.UIThread.Post(()=>FitWorkshopPage(document),DispatcherPriority.Loaded);
        }catch(Exception e){
            _workshopToolbar!.Children.Add(LiveryLabel("Studio 3D indisponible · "+e.Message));
        }finally{_prepared007=null;}
    }
    private void ArrangeStudio007()
    {
        if(_studio007 is not { } pane)return;
        var grid=_workshopViews!;
        bool split=pane.Shown && _artworkView!=ArtworkView.FinalExport;
        _workshopPreviewHost!.IsVisible=split;
        _workshopSplitter!.IsVisible=split;
        bool only=split && pane.Only3D;
        CanvasViewport.IsVisible=!only && _artworkView!=ArtworkView.FinalExport;
        _workshopSplitter.IsVisible=split&&!only;
        Grid.SetRow(_workshopPreviewHost,2);Grid.SetColumn(_workshopPreviewHost,0);
        Grid.SetRow(_workshopSplitter,2);Grid.SetColumn(_workshopSplitter,1);
        _workshopSplitter.ResizeDirection=GridResizeDirection.Columns;
        Grid.SetColumn(CanvasViewport,2);Grid.SetColumn(_finalExportHost!,2);
        grid.ColumnDefinitions=new ColumnDefinitions(only?"*,0,0":split?"1.22*,6,*":"0,0,*");
        pane.Host.Resize();
    }
    private void DetachStudio007()
    {
        if(_studio007 is not { } pane)return;
        _studio007=null;pane.Dispose();
        _workshopToolbar!.Children.Remove(pane.Tools);
        _workshopPreviewHost!.Content=null;
        _workshopSplitter!.IsVisible=false;
        _workshopViews!.ColumnDefinitions=new ColumnDefinitions("*,0,0");
        Grid.SetColumn(CanvasViewport,0);Grid.SetColumn(_finalExportHost!,0);
    }

    private sealed partial class StudioPane : IDisposable
    {
        private readonly MainWindow owner;
        internal readonly StudioProfile Car;
        internal readonly Document Doc;
        internal readonly StudioRenderer Host;
        internal readonly ProjectionWorker Worker=new();
        internal readonly Grid Frame=new(){RowDefinitions=new("Auto,*,Auto"),Margin=new Thickness(0,0,3,0)};
        internal readonly WrapPanel Tools;
        private readonly TextBlock info=new(){FontSize=12,Margin=new Thickness(10,6),TextWrapping=TextWrapping.Wrap};
        private readonly TextBlock status=new(){FontSize=12,Margin=new Thickness(8,6),Foreground=Brushes.White};
        private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(175)};
        private readonly Avalonia.Controls.Shapes.Ellipse pin=new(){Width=17,Height=17,Fill=Brushes.OrangeRed,Stroke=Brushes.White,StrokeThickness=2,IsHitTestVisible=false};
        internal readonly NumericUpDown WidthMetres=new(){Value=.55m,Minimum=.02m,Maximum=4,Increment=.05m,Width=144,FormatString="0.00"};
        internal readonly NumericUpDown Angle=new(){Value=0,Minimum=-360,Maximum=360,Increment=5,Width=138};
        private readonly CheckBox perspective=new(){Content="Perspective"};
        internal readonly CheckBox UseGpu=new(){Content="OpenCL"};
        internal readonly ComboBox Camera=new(){ItemsSource=new[]{"Trois-quarts avant","Profil droit","Profil gauche","Dessus","Arrière","Trois-quarts arrière","Avant"},SelectedIndex=0,MinWidth=150};
        private readonly Button project, rebuild, export;
        internal bool Shown=true,Ready,Busy;
        private bool disposed,dirty,syncing;
        internal int Sent,Received;
        internal string? Error,Hash;
        internal StudioHit? Hit;
        internal JsonElement Last,Scene,Benchmark,Pose;
        internal int Hits;
        internal JsonElement Location,PointerStats;
        internal double TextureMs;
        internal string Status()=>$"ready {Ready}, sent {Sent}, received {Received}, {info.Text}";
        private Stopwatch? textureClock;
        internal StudioPane(MainWindow window,Document doc,StudioProfile car)
        {
            owner=window;Doc=doc;Car=car;
            Host=RenderProvider.Create(car.Key,Receive,Fail);
            var bar=new Border{Background=Brush.Parse("#182932"),Child=status};
            var footer=new Border{Child=info};
            Grid.SetRow(Host,1);Grid.SetRow(footer,2);
            Frame.Children.Add(bar);Frame.Children.Add(Host);Frame.Children.Add(footer);
            var views=new[]{"avant","flanc","gauche","dessus","dos","arriere","face"};
            Camera.SelectionChanged+=(_,_)=>{if(Camera.SelectedIndex>=0)View(views[Camera.SelectedIndex]);};
            var light=new ComboBox{ItemsSource=new[]{"Studio","Extérieur"},SelectedIndex=0};
            light.SelectionChanged+=(_,_)=>Host.Post(new{op="light",name=light.SelectedIndex==0?"studio":"courtyard"});
            var modes=new StackPanel{Orientation=Orientation.Horizontal,Spacing=3};
            foreach(var label in new[]{"2D","Partagé","3D"}){
                var button=new Button{Content=label};button.Classes.Set("accent",label=="Partagé");
                button.Click+=(_,_)=>{
                    Shown=label!="2D";Only3D=label=="3D";
                    foreach(var b in modes.Children.OfType<Button>())b.Classes.Set("accent",b==button);
                    owner.ArrangeStudio007();
                    Dispatcher.UIThread.Post(()=>{if(!Only3D)owner.FitWorkshopPage(Doc);Host.Resize();Queue();},DispatcherPriority.Loaded);
                };
                modes.Children.Add(button);
            }
            var full=new Button{Content="Showroom ⛶"};
            full.Click+=(_,_)=>Showroom(true);
            project=LiveryButton("Projeter",async ()=>await Run(async ()=>{
                var hit=Hit??throw new InvalidOperationException("Cliquez sur une surface peignable.");
                var result=await owner.Project007(this,Selected(),hit,(double)(WidthMetres.Value??.55m),(double)(Angle.Value??0),perspective.IsChecked==true);
                var calc=result.result.GetProperty(result.result.GetProperty("used").GetString()!);
                info.Text=$"Projection · {calc.GetProperty("device").GetString()} · {calc.GetProperty("pixels").GetInt32():N0} texels · source conservée";
            }));
            rebuild=LiveryButton("Recalculer",async ()=>await Run(async ()=>{
                await owner.Rebuild007(this,Selected());info.Text="Projection actualisée depuis la source";
            }));
            export=LiveryButton("DDS",async ()=>await Run(async ()=>{
                var file=await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions{
                    Title="Exporter la texture protégée",SuggestedFileName=car.FileName,DefaultExtension="dds",
                    FileTypeChoices=[new("DDS"){Patterns=["*.dds"]}]});
                if(file==null)return;
                var result=await Export();
                await using var stream=await file.OpenWriteAsync();
                stream.SetLength(0);await stream.WriteAsync(result.GetProperty("data").GetBytesFromBase64());
                info.Text="Texture exportée · "+car.Codec;
            }));
            var drag=new Border{Child=LiveryLabel("✥  Déposer sur la voiture"),Background=Brush.Parse("#594222"),Padding=new Thickness(10,4),Cursor=new Cursor(StandardCursorType.Hand)};
            drag.PointerPressed+=(_,e)=>{e.Pointer.Capture(drag);e.Handled=true;};
            drag.PointerReleased+=(_,e)=>{
                if(e.Pointer.Captured!=drag)return;
                var p=e.GetPosition(Host);
                e.Pointer.Capture(null);
                if(Host.Bounds.Width>0 && Host.Bounds.Height>0)
                    Host.Post(new{op="drop",x=p.X/Host.Bounds.Width,y=p.Y/Host.Bounds.Height});
            };
            var apply=LiveryButton("Appliquer",async ()=>await Run(async ()=>{
                var r=Current()??throw new InvalidOperationException("Sélectionnez une projection");
                await owner.UpdateLink(this,r,Hit??r.Hit,(double)WidthMetres.Value!.Value,(double)Angle.Value!.Value,perspective.IsChecked==true,false);
            }));
            var properties=new Expander{Header="Propriétés de projection",Content=LiveryRow(LiveryLabel("Largeur (m)"),WidthMetres,LiveryLabel("Angle (°)"),Angle,perspective,UseGpu,project,rebuild,apply)};
            Tools=LiveryRow(modes,Camera,light,drag,properties,Actions(),export,full);
            ToolTip.SetTip(UseGpu,"Accélérer la visibilité du projecteur. Retour au CPU si OpenCL est indisponible.");
            ToolTip.SetTip(project,"Sélectionnez un graphisme 2D et cliquez sur la carrosserie. La copie projetée utilise le moteur du laboratoire.");
            ToolTip.SetTip(rebuild,"Sélectionnez la source ou la copie projetée. La projection est enregistrée dans le document.");
            info.Text="Sélectionnez le graphisme puis cliquez sur la voiture · Glisser pour tourner · Alt + clic sur l’UV";
            status.Text="STUDIO 3D    /    Chargement…";
            timer.Tick+=(_,_)=>{timer.Stop();if(!disposed)Refresh();};
            Doc.StateChanged+=Changed;
            owner.CanvasViewport.InteractionSurface.AddHandler(InputElement.PointerPressedEvent,OnUv,RoutingStrategies.Tunnel);
            owner.CanvasViewport.ZoomChanged+=MovePin;
        }
        internal (ProjectionRecipe recipe,JsonElement result)? Deposited;
        private string? sentSource;
        private Guid? active;
        private ProjectionRecipe? Current()=>Doc.Links007B.LastOrDefault(x=>x.Id==active);
        internal void Handles(ProjectionRecipe? r)
        {
            active=r?.Id;
            if(r!=null){ WidthMetres.Value=(decimal)r.Width;Angle.Value=(decimal)r.Angle;perspective.IsChecked=r.Perspective;Hit=r.Hit; }
            Host.Post(new{op="handles",r});
            if(r!=null && Ready && sentSource!=r.SourceHash){
                var source=Doc.Layers.SelectMany(l=>l.Shapes).FirstOrDefault(s=>s.Id==r.Source);
                if(source==null)return;
                try{
                    Host.Post(new{op="graphic",data=Convert.ToBase64String(owner.SourcePng(Doc,source))});
                    sentSource=r.SourceHash;
                }catch(Exception e){info.Text=e.Message;}
            }
        }
        private async Task Place(JsonElement q)
        {
            var h=q.GetProperty("h").Deserialize<StudioHit>(new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            SetHit(h);
            if(Hit==null)return;
            var r=Current();
            if(q.TryGetProperty("width",out var width)&&r!=null){
                await owner.UpdateLink(this,r,Hit,Math.Clamp(width.GetDouble(),.02,4),Math.Clamp(q.GetProperty("angle").GetDouble(),-360,360),r.Perspective,false);
                return;
            }
            var selection=owner._selectionService.GetSelectedShapes().ToArray();
            if(selection.Length!=1)return;
            var selected=selection[0];
            var prior=Doc.Links007B.LastOrDefault(v=>v.Cache==selected.Id||v.Source==selected.Id);
            if(prior!=null && !q.TryGetProperty("copy",out _))
                await owner.UpdateLink(this,prior,Hit,prior.Width,prior.Angle,prior.Perspective,false);
            else Deposited=await owner.Project007(this,selected,Hit,(double)WidthMetres.Value!.Value,(double)Angle.Value!.Value,perspective.IsChecked==true);
        }
        private IShape Selected()
        {
            var shapes=owner._selectionService.GetSelectedShapes().ToArray();
            if(shapes.Length!=1)throw new InvalidOperationException("Sélectionnez un seul graphisme dans l’atelier 2D.");
            return shapes[0];
        }
        private async Task Run(Func<Task> action)
        {
            if(Busy)return;
            Busy=true;project.IsEnabled=rebuild.IsEnabled=export.IsEnabled=false;
            try{await action();}
            catch(Exception e){info.Text=e.Message;}
            finally{Busy=false;project.IsEnabled=rebuild.IsEnabled=export.IsEnabled=true;}
        }
        internal async Task<JsonElement> Export()
        {
            await owner.SyncSources(this);
            var pixels=owner.StudioPixels(Doc,Car,true);
            return await Worker.Request(new{op="export",key=Car.Key,source=Convert.ToBase64String(LiveryTextures.EncodePng(Car.Size,Car.Size,pixels))});
        }
        private void Changed(object? sender,EventArgs e){
            var links=Doc.Links007B;
            Handles(links.LastOrDefault(r=>r.Id==active)??links.LastOrDefault());
            Queue();
        }
        internal void Queue()
        {
            dirty=true;
            if(Ready&&Shown&&!disposed&&!timer.IsEnabled&&Received==Sent)timer.Start();
        }
        internal void View(string name)=>Host.Post(new{op="pose",name});
        internal void Target(double u,double v)
        {
            if(!Car.Allowed(u,v)){Host.Post(new{op="clear"});SetHit(null);return;}
            Host.Post(new{op="uv",u,v});
        }
        private void OnUv(object? sender,PointerPressedEventArgs e)
        {
            if(!Shown || !Ready || !e.KeyModifiers.HasFlag(KeyModifiers.Alt))return;
            var canvas=owner.CanvasViewport;
            var point=canvas.ViewportState.ScreenToWorld(e.GetPosition(canvas.InteractionSurface));
            var uv=Doc.Livery!.CanvasToUv(Doc.PageBounds,point.X,point.Y);
            e.Handled=true;Target(uv.U,uv.V);
        }
        private void MovePin(object? sender,EventArgs e)
        {
            var overlay=owner.CanvasViewport.InteractionSurface;
            if(Hit==null){overlay.Children.Remove(pin);return;}
            var page=Doc.PageBounds;
            var center=owner.CanvasViewport.ViewportState.WorldToScreen(new(page.MinX+page.Width*Hit.Uv[0],page.MinY+page.Height*Hit.Uv[1]));
            if(!overlay.Children.Contains(pin)){
                pin.HorizontalAlignment=HorizontalAlignment.Left;pin.VerticalAlignment=VerticalAlignment.Top;
                pin.ZIndex=200;overlay.Children.Add(pin);
            }
            pin.RenderTransform=new TranslateTransform(center.X-8.5,center.Y-8.5);
        }
        private void SetHit(StudioHit? h)
        {
            Hits++;
            Hit=h!=null&&Car.Allowed(h.Uv[0],h.Uv[1])?h:null;
            if(h!=null&&Hit==null)Host.Post(new{op="clear"});
            info.Text=Hit==null?"Zone protégée, hors carrosserie ou UV ambiguë":
              $"{Hit.Node} · face {Hit.Face}   |   UV {Hit.Uv[0]:F5} / {Hit.Uv[1]:F5}   |   x {(int)(Hit.Uv[0]*Car.Size)}, y {(int)(Hit.Uv[1]*Car.Size)}";
            MovePin(null,EventArgs.Empty);
        }
        private void Fail(string message)
        {
            Error=message;info.Text=message;status.Text="Studio 3D indisponible · atelier 2D conservé";
        }
        private void Receive(JsonElement q)
        {
            if(disposed)return;
            switch(q.GetProperty("type").GetString()){
                case "studies":
                    if(Studio007Start.Proof!=null){
                        int n=0;foreach(var pic in q.GetProperty("images").EnumerateArray())
                            File.WriteAllBytes(Path.Combine(Studio007Start.Proof,Car.Key+(n++)+".png"),pic.GetBytesFromBase64());
                    }
                    break;
                case "exit": Showroom(false);break;
                case "location":Location=q;break;
                case "probe":
                    var h=q.GetProperty("h").Deserialize<StudioHit>(new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
                    if(h!=null)SetHit(h);break;
                case "place":q.TryGetProperty("pointer",out PointerStats);_ = Run(()=>Place(q));break;
                case "error":Fail(q.GetProperty("message").GetString()!);break;
                case "ready":
                    if(q.GetProperty("vehicle").GetString()!=Car.Key || q.GetProperty("triangles").GetInt32()!=Car.Triangles)
                        throw new InvalidDataException("Géométrie inattendue "+q);
                    sentSource=null;Scene=q;Ready=true;Sent=Received=0;Handles(Doc.CaptureLinks()?.LastOrDefault());Queue();break;
                case "texture":
                    Received=q.GetProperty("id").GetInt32();Last=q;
                    TextureMs=textureClock!.Elapsed.TotalMilliseconds;
                    status.Text=$"STUDIO 3D    /    {Car.Material}     ·     UV 0 mesurées     ·     {Car.Size}²     ·     {Car.Codec}";
                    if(dirty)Queue();break;
                case "hit":
                    SetHit(q.GetProperty("h").Deserialize<StudioHit>(new JsonSerializerOptions{PropertyNameCaseInsensitive=true}));break;
                case "bench":Benchmark=q;break;
                case "pose":Pose=q;break;
            }
        }
        private async void Refresh()
        {
            if(disposed||!Ready||!Shown||Received!=Sent)return;
            if(syncing){Queue();return;}
            dirty=false;
            try{
                syncing=true;await owner.SyncSources(this);if(disposed)return;
                textureClock=Stopwatch.StartNew();
                byte[] pixels=owner.StudioPixels(Doc,Car);
                string hash=StudioProfile.Hash(pixels);
                if(hash==Hash && Sent>0)return;
                var id=++Sent;
                var data=await Task.Run(()=>Convert.ToBase64String(LiveryTextures.EncodePng(Car.Size,Car.Size,pixels)));
                if(disposed)return;
                Hash=hash;
                Host.Post(new{op="texture",size=Car.Size,id,data,verify=Studio007Start.Proof!=null});
            }catch(Exception e){Received=Sent;info.Text=e.Message;}finally{syncing=false;}
        }
        public void Dispose()
        {
            if(Host.FullScreen)Showroom(false);
            disposed=true;timer.Stop();Doc.StateChanged-=Changed;
            owner.CanvasViewport.InteractionSurface.RemoveHandler(InputElement.PointerPressedEvent,OnUv);
            owner.CanvasViewport.ZoomChanged-=MovePin;
            owner.CanvasViewport.InteractionSurface.Children.Remove(pin);
            Worker.Dispose();
        }
    }
}
