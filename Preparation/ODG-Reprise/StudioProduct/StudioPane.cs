using OpenDarkLivery.Candidate.Core.Persistence;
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
    private (string key,string message)? _unavailable007;
    private void AddStudio007Cards(StackPanel main)
    {
        if(!_run007 && Environment.GetEnvironmentVariable("ODL_SHOWROOM_KEY") is { } key && StudioRegistry.IsKey(key))
        {
            _run007=true;
            Dispatcher.UIThread.Post(()=>{
                if(StudioRegistry.Find(key) is {} car)OpenPhotoRoom(car);
            },DispatcherPriority.Background);
        }
        if(Studio007Start.Proof!=null && !_run007){
            _run007=true;
            Dispatcher.UIThread.Post(RunStudio007Proof,DispatcherPriority.Background);
        }
    }

    private System.Threading.CancellationTokenSource? _opening007;
    private async Task CreateStudio007(string key,StudioPane? sibling=null,ModelTarget? destination=null)
    {
        if(_odlIoBusy)return;
        _opening007?.Cancel();
        using var request=new System.Threading.CancellationTokenSource();
        _opening007=request;
        try{
            var timing=WorkshopTiming.Begin("vehicle");
            var car=await Task.Run(()=>new StudioProfile(key,timing,request.Token),request.Token);
            request.Token.ThrowIfCancellationRequested();
            if(_workshopEditorOpened || _workshops.Active!=this || _odlIoBusy || _workshopDraft!=null)return;
            if(_viewModel?.Document is not Document current || !await ConfirmDiscardChangesAsync())return;
            request.Token.ThrowIfCancellationRequested();
            var doc=car.Create(destination);
            if(sibling!=null && car.Personal?.Atlas is {} meta){
                var state=sibling.Settings;
                if(state.Materials?.TryGetValue(meta.Index,out var stored)==true){
                    using var data=new MemoryStream(stored);
                    doc=OdlArchive.Read(data).Document;
                    if(doc.Livery?.Vehicle!=key)throw new InvalidDataException("Cet espace possède déjà des calques sur un autre atlas. Ouvrez le nouveau canal dans une session séparée.");
                    car.Validate(doc);
                }
                var project=doc.Livery!;
                doc.Livery=project with {Model=project.Model! with {Islands=(project.Model!.Islands??new IslandSettings(state.Session)) with {Session=state.Session,Materials=state.Materials}}};
            }
            if(sibling!=null&&car.Personal is {} scoped&&doc.Livery is {} currentProject&&currentProject.Model?.Islands is {} islands){
                var context=destination!=null?scoped.Context(destination):sibling.Settings.Destination??islands.Destination;
                doc.Livery=currentProject with{Model=currentProject.Model with{Islands=islands with{Destination=context}}};
            }
            timing?.Mark("document");
            OdlSession.Reset();
            current.AdoptOdl(doc,null);
            current.History.InvalidateSavePoint();current.NotifyModified();
            _prepared007=car;
            RefreshOpenedDocument();
            if(sibling!=null && _studio007 is {} target)target.CopyView(sibling);
            timing?.Mark("editor");
            CanvasViewport.CancelPendingImportedFit();
            RefreshDocumentBackground();
        }catch(OperationCanceledException) when(request.IsCancellationRequested){
        }catch(Exception ex){
            if(request.IsCancellationRequested)return;
            if(Studio007Start.Proof!=null)throw;
            await ShowMessage("Studio 3D",ex.Message);
        }finally{if(_opening007==request)_opening007=null;}
    }
    private void AttachStudio007(Document document,LiveryProject project)
    {
        if(project.Game!="studio3d" || project.Model==null)return;
        try{
            if(_prepared007==null && _unavailable007 is { } failure && failure.key==project.Vehicle)
                throw new InvalidDataException(failure.message);
            var car=_prepared007?.Key==project.Vehicle?_prepared007:new StudioProfile(project.Vehicle);
            car.Validate(document);
            var pane=new StudioPane(this,document,car);
            _studio007=pane;
            var bodyButton=ObjectBrowserView.FindControl<Button>("StudioBodyButton")!;
            bodyButton.IsVisible=car.Personal!=null&&car.Islands!=null;
            bodyButton.Click+=OnStudioBody;
            if(car.Islands!=null)_uvReferenceOpacity=pane.Settings.Alpha;
            _workshopPreviewHost!.Content=pane.Frame;
            _workshopToolbar!.Children.Add(pane.Tools);
            ArrangeStudio007();
            Dispatcher.UIThread.Post(pane.PrepareFirstTexture,DispatcherPriority.Background);
            Dispatcher.UIThread.Post(()=>FitWorkshopPage(document),DispatcherPriority.Loaded);
        }catch(Exception e){
            _workshopToolbar!.Children.Add(LiveryLabel("Studio 3D indisponible · "+e.Message));
        }finally{_prepared007=null;_unavailable007=null;}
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
        var layout=_freeWorkshopLayout??DockShell.Layout;
        if(split && !only && layout.WorkshopSplitManual)
        {
            grid.ColumnDefinitions[0].Width=new GridLength(layout.WorkshopSideBySideShare,GridUnitType.Star);
            grid.ColumnDefinitions[2].Width=new GridLength(1-layout.WorkshopSideBySideShare,GridUnitType.Star);
        }
        pane.Host.Resize();
    }
    private void DetachStudio007()
    {
        if(_studio007 is not { } pane)return;
        var bodyButton=ObjectBrowserView.FindControl<Button>("StudioBodyButton")!;
        bodyButton.Click-=OnStudioBody;
        bodyButton.IsVisible=false;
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
        internal Action<byte[]>? SeamDraft;
        internal Guid[]? SeamHidden;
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
        private Task<(string hash,string data)>? firstTexture;
        private System.Threading.CancellationTokenSource? preparation;

        private void DiscardPreparation()
        {
            preparation?.Cancel();
            preparation?.Dispose();
            preparation=null;
            firstTexture=null;
        }

        private byte[] EncodeTexture(int size,byte[] pixels)
        {
            if(Car.Personal==null)return LiveryTextures.EncodePng(size,size,pixels);
            // Preserve straight RGBA through the browser, including translucent edges.
            using var buffer=new MemoryStream();
            using(var zip=new System.IO.Compression.GZipStream(buffer,System.IO.Compression.CompressionLevel.Fastest,true))
                zip.Write(pixels);
            return buffer.ToArray();
        }
        internal void PrepareFirstTexture()
        {
            if(disposed || Ready || !Shown || Error!=null || Doc.Links007B.Any())return;
            // Capture the live document on its UI thread. Only immutable pixel data crosses threads.
            try
            {
                textureClock=Stopwatch.StartNew();
                Car.Timing?.Mark("compositeStart");
                var pixels=owner.StudioPixels(Doc,Car);
                Car.Timing?.Mark("composite");
                var size=Car.Size;
                var timing=Car.Timing;
                preparation=new();
                var token=preparation.Token;
                firstTexture=Task.Run(()=>
                {
                    var hash=StudioProfile.Hash(pixels);
                    token.ThrowIfCancellationRequested();
                    var png=EncodeTexture(size,pixels);
                    token.ThrowIfCancellationRequested();
                    var data=Convert.ToBase64String(png);
                    timing?.Mark("encoded");
                    return (hash,data);
                },token);
                _=firstTexture.ContinueWith(task=>Trace.TraceWarning("Texture initiale. {0}",task.Exception),
                    TaskContinuationOptions.OnlyOnFaulted);
            }
            catch(Exception e) when (e is InvalidOperationException or InvalidDataException or RasterImportException)
            {
                Trace.TraceWarning("Préparation différée de la texture. {0}",e.Message);
            }
        }
        internal PersonalModel? SurfaceModel;
        internal ModelTarget? Association;
        internal readonly HashSet<int> Surfaces=new();
        internal int? FocusSlot;
        internal bool SurfacePicking;
        private Button surfaceCommand=null!;
        internal void MarkSurface(bool enabled,int? preview=null){
            SurfacePicking=enabled;
            surfaceCommand.Content=enabled?"Quitter la sélection":"Sélectionner une surface";
            if(!enabled){if(Ready)Host.Post(new{op="surfaceMode",enabled=false});return;}
            var slots=SurfaceModel!.Atlas!.Slots;
            Host.Post(new{op="surfaceMode",enabled=true,ids=preview.HasValue?new[]{preview.Value}:Surfaces.ToArray(),
                labels=slots.ToDictionary(x=>x.Index.ToString(),x=>x.Summary)});
            info.Text=(slots.FirstOrDefault(x=>x.Index==FocusSlot)?.Summary??"Survolez puis cliquez sur la voiture")
                +" · "+Surfaces.Count+" sélection(s) · Ctrl + clic pour ajouter ou retirer · Matériau et UV pour ouvrir · Échap pour quitter";
        }
        internal async Task<PersonalModel> SurfaceSource(){
            if(SurfaceModel==null){
                SurfaceModel=await Task.Run(()=>{
                    var model=Car.Personal??PersonalModel.Reference(StudioRegistry.Find(Car.Key)??throw new InvalidDataException("Profil indisponible"));
                    model.Classify();return model;
                });
            }
            if(Car.Personal==null&&Association==null&&StudioRegistry.Find(Car.Key) is {Standalone:false} entry){
                Association=new VehicleChoice(entry.Game,entry.NativeId,entry.Label,entry.Manufacturer,entry)
                    .Apply(new ModelTarget(entry.Game,entry.NativeId,SurfaceModel.Key,"","","","","",entry.Game));
            }
            return SurfaceModel;
        }
        private async void ToggleSurface(){
            try{
                if(!Ready)return;
                await SurfaceSource();
                MarkSurface(!SurfacePicking);
                if(!SurfacePicking)info.Text=Car.Material;
            }catch(Exception e){info.Text=e.Message;}
        }
        internal void DescribeSurface(string state){info.Text=state;}
        internal StudioPane(MainWindow window,Document doc,StudioProfile car)
        {
            owner=window;Doc=doc;Car=car;visualRevision=doc.VisualRevision;
            Host=RenderProvider.Create(car.Key,Receive,Fail);
            var bar=new Border{Background=Brush.Parse("#182932"),Child=status};
            var footer=new Border{Child=info};
            Grid.SetRow(Host,1);Grid.SetRow(footer,2);
            Frame.Children.Add(bar);Frame.Children.Add(Host);Frame.Children.Add(footer);
            var views=new[]{"avant","flanc","gauche","dessus","dos","arriere","face"};
            Camera.SelectionChanged+=(_,_)=>{if(Camera.SelectedIndex>=0)View(views[Camera.SelectedIndex]);};
            var light=new ComboBox{ItemsSource=new[]{"Studio neutre","Lumière naturelle","Directionnel","Contrasté"},SelectedIndex=0};
            light.SelectionChanged+=(_,_)=>Host.Post(new{op="light",name=light.SelectedIndex switch{1=>"courtyard",2=>"direction",3=>"contrast",_=>"studio"}});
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
            var photo=WorkshopButton("Showroom",OpenPhotos);
            var full=new Button{Content="Plein écran ⛶"};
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
            SurfaceModel=car.Personal;
            Association=car.Personal?.Recover(doc.Livery?.Model?.Islands?.Destination);
            surfaceCommand=WorkshopButton("Sélectionner une surface",ToggleSurface);
            var materialCommand=WorkshopButton("Matériau et UV",()=>owner.ChooseSurface(this,FocusSlot));
            Tools=car.Personal==null?LiveryRow(modes,photo,Camera,light,surfaceCommand,materialCommand,WorkshopButton("Finitions",owner.OpenFinishes),drag,properties,Actions(),export,full)
                :LiveryRow(modes,photo,Camera,light,full,surfaceCommand,materialCommand,WorkshopButton("Livrée d’origine",()=>owner.EditBody(this)),IslandButton(),
                    WorkshopButton("Ajouter à la bibliothèque de véhicules",()=>owner.BindPersonalModel(car.Personal!)),
                    WorkshopButton("Exporter…",()=>owner.ExportVehicle(this)));
            ToolTip.SetTip(UseGpu,"Accélérer la visibilité du projecteur. Retour au CPU si OpenCL est indisponible.");
            ToolTip.SetTip(project,"Sélectionnez un graphisme 2D et cliquez sur la carrosserie. La copie projetée utilise le moteur du laboratoire.");
            ToolTip.SetTip(rebuild,"Sélectionnez la source ou la copie projetée. La projection est enregistrée dans le document.");
            info.Text="Sélectionnez le graphisme puis cliquez sur la voiture · Glisser pour tourner · Alt + clic sur l’UV";
            status.Text="STUDIO 3D    /    Chargement…";
            if(car.Personal is { } own)info.Text=own.HasUv?"Décorez en 2D pour voir le résultat sur les surfaces avec UV.":"Modèle sans UV · vue 3D libre";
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
        internal void ExportFromFooter() => export.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        internal async Task<JsonElement> Export()
        {
            await owner.SyncSources(this);
            var pixels=owner.StudioPixels(Doc,Car,true);
            return await Worker.Request(new{op="export",key=Car.Key,source=Convert.ToBase64String(LiveryTextures.EncodePng(Car.Size,Car.Height,pixels))});
        }
        private FinishMask[]? masks;
        private readonly System.Collections.Generic.HashSet<Guid> dirtyInks=new();
        internal int ReusedInkMasks;
        private Guid[]? maskKeys;
        private System.Threading.CancellationTokenSource? finishWork;
        private bool hasFinish;
        internal int FinishRevision;
        private bool sentProtection;
        private readonly Stopwatch finishClock=new();
        internal double FinishMs;
        internal bool Original;
        private FinishSet? _surfaceReference;
        internal void CompareSurface(bool before,FinishSet? initial)
        {
            _surfaceReference=before?initial:null;
            Compare(before&&initial==null);
            RefreshFinish();
        }
        internal void Compare(bool original)
        {
            Original=original;
            Host.Post(new{op="compare",original});
        }
        private async void RefreshFinish()
        {
            if(!Ready||disposed||Car.Personal!=null)return;
            finishWork?.Cancel();finishWork?.Dispose();finishWork=null;
            var displayed=_surfaceReference??Doc.Finishes;
            if(displayed==null)
            {
                if(hasFinish)Host.Post(new{op="finish",size=0});
                masks=null;hasFinish=false;return;
            }
            finishWork=new();
            finishClock.Restart();
            var token=finishWork.Token;
            try
            {
                await Task.Delay(54,token);
                var set=displayed.Active(Doc);
                if(set==null){Host.Post(new{op="finish",size=0});return;}
                var keys=set.Values.Keys.ToArray();
                if(masks==null||maskKeys==null||!keys.SequenceEqual(maskKeys)||dirtyInks.Count>0)
                {
                    var previous=dirtyInks.Count>0?masks:null;
                    masks=owner.CaptureFinishMasks(Doc,set,Car.Size,Car.Height,true,previous:previous,dirty:dirtyInks);
                    dirtyInks.Clear();
                    ReusedInkMasks=previous==null?0:masks.Zip(previous).Count(pair=>ReferenceEquals(pair.First,pair.Second));
                    maskKeys=keys;
                }
                var cached=masks;
                var side=cached.Length==0&&set.Values.GetValueOrDefault(Guid.Empty)?.Texture==null?1:Car.Size;
                var protection=sentProtection?null:Car.Protection;
                var message=await Task.Run(()=>{
                    var maps=FinishMaps.Compose(set,cached,side,side,token);
                    return maps.Message(token,protection,Car.Size);
                },token);
                if(!disposed&&!token.IsCancellationRequested){hasFinish=true;Host.Post(message);sentProtection=true;}
            }
            catch(OperationCanceledException){}
            catch(Exception e){if(!disposed)info.Text=e.Message;}
        }
        private long visualRevision;
        private void Changed(object? sender,EventArgs e){
            if(Doc.InkMetadataOnly || visualRevision==Doc.VisualRevision)return;
            visualRevision=Doc.VisualRevision;
            if(Doc.PresentationOnlyChange){RefreshFinish();return;}
            if(!Doc.InkRgbOnly && (owner._shapeProperties?.SolidRgbChange!=true || owner._viewModel?.Document!=Doc))
            {
                if(Doc.InkMaskChanges is {Length:>0} dirty && masks!=null)dirtyInks.UnionWith(dirty);
                else {masks=null;dirtyInks.Clear();}
                if(Doc.Finishes!=null||hasFinish)RefreshFinish();
            }
            DiscardPreparation();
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
            if(!Shown || !Ready || (!Picking&&!e.KeyModifiers.HasFlag(KeyModifiers.Alt)))return;
            var canvas=owner.CanvasViewport;
            var point=canvas.ViewportState.ScreenToWorld(e.GetPosition(canvas.InteractionSurface));
            var uv=Doc.Livery!.CanvasToUv(Doc.PageBounds,point.X,point.Y);
            e.Handled=true;
            if(Car.Islands!=null){BeginPick(e,uv.U,uv.V);return;}
            Target(uv.U,uv.V);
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
            timer.Stop();DiscardPreparation();Ready=false;
            Error=message;info.Text=message;status.Text="Studio 3D indisponible · atelier 2D conservé";
        }
        private readonly Dictionary<string,TaskCompletionSource<string>> teamImages=new();
        internal async Task<byte[]> TeamImage(LiveryVariant? variant)
        {
            if(!Ready||!Shown||disposed||Received==0||Doc.Livery is not {Model.UvConfirmed:true} p)
                throw new InvalidOperationException("Studio indisponible");
            Car.Validate(Doc);
            var scene=owner.StudioScene(Doc,Car,true,variant);
            var rgba=scene.ReadTextureBytes(p.Width,p.Height,new PixelRect(0,0,p.Width,p.Height));
            var pixels=FinishStudioPixels(Doc,p,Car,true,rgba);
            var data=await Task.Run(()=>Convert.ToBase64String(EncodeTexture(p.Width,pixels)));
            var id=Guid.NewGuid().ToString("N");
            var reply=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            teamImages.Add(id,reply);
            try
            {
                Host.Post(new{op="teamImage",id,data,width=p.Width,height=p.Height});
                var png=await reply.Task.WaitAsync(TimeSpan.FromSeconds(6));
                if(png.Length==0)throw new IOException("Vue 3D indisponible");
                return Convert.FromBase64String(png);
            }
            finally{teamImages.Remove(id);}
        }
        private void Receive(JsonElement q)
        {
            if(disposed)return;
            if(photos?.Receive(q)==true)return;
            switch(q.GetProperty("type").GetString()){
                case "teamImage":
                    if(teamImages.TryGetValue(q.GetProperty("id").GetString()!,out var reply))
                        reply.TrySetResult(q.GetProperty("png").GetString()??"");
                    break;
                case "orbit": Orbit=q.Clone();break;
                case "marked": Marked=q.GetProperty("marked").GetInt32();break;
                case "surfaceExit":MarkSurface(false);info.Text=Car.Material;break;
                case "surface":
                    if(!SurfacePicking)break;
                    var idSurface=q.GetProperty("material").GetInt32();
                    if(!q.GetProperty("toggle").GetBoolean())Surfaces.Clear();
                    if(!Surfaces.Add(idSurface))Surfaces.Remove(idSurface);
                    FocusSlot=idSurface;
                    MarkSurface(true);break;
                case "island": PickFromView(q);break;
                case "thumbnail":
                    if(Car.Personal is { } own && q.GetProperty("png").GetString() is {Length:<1000000} png)
                    {
                        try{File.WriteAllBytes(Path.Combine(PersonalModel.Folder(own.Key),"thumbnail.png"),Convert.FromBase64String(png));}
                        catch(Exception e) when(e is IOException or UnauthorizedAccessException or FormatException)
                        {Trace.TraceWarning("Vignette indisponible. {0}",e.Message);}
                    }
                    break;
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
                    Car.Timing?.Mark("scene");
                    if(q.GetProperty("vehicle").GetString()!=Car.Key || (Car.Personal==null && q.GetProperty("triangles").GetInt32()!=Car.Triangles))
                        throw new InvalidDataException("Géométrie inattendue "+q);
                    Error=null;sentFaces=false;sentSource=null;Scene=q;Ready=true;RestoreOrbit();Sent=Received=0;sentProtection=false;Handles(Doc.CaptureLinks()?.LastOrDefault());
                    timer.Stop();Refresh();break;
                case "finish":FinishMs=finishClock.Elapsed.TotalMilliseconds;FinishRevision++;break;
                case "texture":
                    Received=q.GetProperty("id").GetInt32();Last=q;
                    if(Received==1&&Doc.Finishes!=null)RefreshFinish();
                    TextureMs=textureClock!.Elapsed.TotalMilliseconds;
                    if(Car.Timing is { } timing && Received==Sent && !dirty)
                    {
                        timing.Mark("textureAck");
                        Dispatcher.UIThread.Post(() =>
                        {
                            if(!disposed && !dirty && !Busy && !syncing && Received==Sent && Shown &&
                               owner._workshops.Active==owner && owner.IsEnabled && Host.IsEffectivelyVisible &&
                               Host.Bounds.Width>0 && Host.Bounds.Height>0 && !owner._odlIoBusy)
                                timing.Complete(new { Car.Key,Car.Size,Triangles=Scene.GetProperty("triangles").GetInt32(),Hash,Scene,Last });
                        }, DispatcherPriority.Background);
                    }
                    status.Text=(Car.Personal==null?"":"Expérimental · UV non vérifiées · ")+$"STUDIO 3D    /    {Car.Material}     ·     UV {Car.Islands?.Atlas.Current.Channel??0}     ·     {Car.Size} × {Car.Height}     ·     {Car.Codec}";
                    if(Car.Islands!=null)SendSelection();
                    if(Car.Personal is { } personal)status.Text=(Association is {} target ? target.Game.ToUpperInvariant()+" · "+target.NativeId : "ESSAI LIBRE")+"    /    "+personal.Caption;
                    if(dirty)Queue();break;
                case "hit":
                    SetHit(q.GetProperty("h").Deserialize<StudioHit>(new JsonSerializerOptions{PropertyNameCaseInsensitive=true}));break;
                case "bench":Benchmark=q;break;
                case "pose":Pose=q;break;
            }
        }
        private bool lastSource;
        private async void Refresh()
        {
            if(disposed||!Ready||!Shown||Received!=Sent)return;
            if(syncing){Queue();return;}
            dirty=false;
            try{
                syncing=true;await owner.SyncSources(this);if(disposed)return;
                string hash,data;
                if(firstTexture is { } prepared)
                {
                    firstTexture=null;
                    try{(hash,data)=await prepared;}
                    catch(OperationCanceledException) when(disposed||dirty){return;}
                    finally{DiscardPreparation();}
                }
                else
                {
                    textureClock=Stopwatch.StartNew();
                    Car.Timing?.Mark("compositeStart");
                    var project=Doc.Livery!;
                    bool Obsolete()=>disposed || dirty || !Ready || !Shown;
                    var scene=owner.StudioScene(Doc,Car,false);
                    var rgba=await scene.InteractivePixels(project.Width,project.Height,Obsolete);
                    if(Obsolete())return;
                    SeamDraft?.Invoke(rgba);
                    var pixels=FinishStudioPixels(Doc,project,Car,false,rgba);
                    Car.Timing?.Mark("composite");
                    hash=await Task.Run(()=>StudioProfile.Hash(pixels));
                    if(Obsolete() || hash==Hash && Sent>0 && lastSource==Car.ShowSource(Doc))return;
                    data=await Task.Run(()=>Convert.ToBase64String(EncodeTexture(project.Width,pixels)));
                }
                if(disposed || !Ready || !Shown)return;
                if(dirty){Queue();return;}
                var id=++Sent;
                Hash=hash;
                Car.Timing?.Mark("encoded");
                lastSource=Car.ShowSource(Doc);
                Host.Post(new{op="texture",sourceVisible=lastSource,height=Car.Height,size=Car.Size,id,data,verify=Studio007Start.Proof!=null});
                Car.Timing?.Mark("posted");
            }catch(OperationCanceledException) when(disposed || dirty || !Ready || !Shown) { }
            catch(Exception e){Received=Sent;info.Text=e.Message;}finally{syncing=false;}
        }
        public void Dispose()
        {
            if(Host.FullScreen)Showroom(false);
            finishWork?.Cancel();finishWork?.Dispose();masks=null;
            disposed=true;DiscardPreparation();timer.Stop();Doc.StateChanged-=Changed;
            owner.CanvasViewport.InteractionSurface.RemoveHandler(InputElement.PointerPressedEvent,OnUv);
            owner.CanvasViewport.ZoomChanged-=MovePin;
            owner.CanvasViewport.InteractionSurface.Children.Remove(pin);
            Worker.Dispose();
        }
    }
}
