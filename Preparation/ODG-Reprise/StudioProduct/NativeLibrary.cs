// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Services;
using static OpenDarkLivery.Candidate.AutoMeshJob;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record NativeRow(WorkshopVehicle Car,NativeAdapter Adapter,NativeSource? Native,
        ManagedModel? Model,string State,string? Picture,string Detail,string[] Variants)
    {
        internal string Key=>Native?.Identity??Car.Key+"/"+Model?.Entry.Key;
        internal string Title=>Native?.Title??Car.Label;
        internal string Search=>string.Join(" ",Title,Car.Id,Car.DisplayCategory,Detail,Adapter.Format,string.Join(' ',Variants));
    }

    private static NativeRow[] NativeInventory(ManagedVehicle[] cars,NativeAdapter[] adapters)
    {
        var rows=new List<NativeRow>();
        foreach(var adapter in adapters){
            var group=cars.Where(c=>c.Vehicle.Game==adapter.Game).ToArray();
            var covered=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var source in adapter.Available){
                var found=group.FirstOrDefault(c=>c.Vehicle.Id==source.Id);
                var car=found?.Vehicle??new WorkshopVehicle(source.Game,"SDK",source.Id,source.Title);
                var previous=found?.Models.FirstOrDefault(m=>m.Personal?.SourceHash==source.Mesh.Sha&&m.Target?.Variant==source.Variant);
                var thumbnail=File.Exists(source.Preview)?source.Preview:ModelPicture(previous)??source.Thumbnail;
                rows.Add(new(car,adapter,source,null,"nativeReady",thumbnail,source.Variant,
                    adapter.Variants.GetValueOrDefault(source.Id)??[source.Variant]));
                covered.Add(car.Id);
            }
            foreach(var item in group){
                var car=item.Vehicle;
                var ids=new[]{car.Id,car.InstalledId,car.Reference?.Car.NativeId,car.Reference?.Car.Id}.OfType<string>().ToArray();
                var variants=ids.Select(i=>adapter.Variants.GetValueOrDefault(i)).FirstOrDefault(v=>v!=null)??[];
                foreach(var id in ids)covered.Add(id);
                // Never promote installed demos, a label, or a filename to official status.
                var ordered=item.Models.Where(m=>m.Entry.Key is not ("zhonghua" or "formula") && ModelPresent(m))
                    .OrderBy(SourcePriority).Select(m=>(Model:m,State:SourceState(m))).ToArray();
                bool native=adapter.Available.Any(p=>p.Id==car.Id);
                foreach(var option in ordered)
                    rows.Add(new(car,adapter,null,option.Model,option.State,ModelPicture(option.Model)??item.Picture,
                        option.Model.Personal?.Name??option.Model.Entry.Label,variants));
                if(native||ordered.Length!=0)continue;
                string? thumb=item.Picture;
                if(car.Game=="ac"&&AcGarage.Current.Cars.TryGetValue(car.Id,out var ac))
                    thumb??=AcGarage.Skins(ac).FirstOrDefault(s=>s.Preview!=null)?.Preview;
                var state=adapter.Found&&(adapter.Game!="ac"||adapter.Variants.ContainsKey(car.Id))?"nativeRights":"nativeFormat";
                rows.Add(new(car,adapter,null,null,state,thumb,item.Variant,variants));
            }
            foreach(var (id,variants) in adapter.Variants.Where(v=>!covered.Contains(v.Key)&&!v.Key.StartsWith('_')))
                rows.Add(new(new(adapter.Game,adapter.Format,id,id.Replace('_',' ')),adapter,null,null,"nativeRights",null,"",variants));
        }
        string[] priority=["nativeReady","nativeOfficial","nativeOwn","nativeOther","nativeAuto","nativeRights","nativeFormat"];
        return rows.OrderBy(r=>Array.IndexOf(priority,r.State)).ThenBy(r=>r.Title).ToArray();
    }

    private enum NativeAction { Load, Showroom, Create }
    private static string SourceState(ManagedModel model)=>GeneratedPreview(model.Personal)?"nativeAuto":
        model.Personal!=null?"nativeOwn":model.Entry.Provenance=="official-preview"?"nativeOfficial":"nativeOther";
    private static int SourcePriority(ManagedModel model)=>SourceState(model) switch{
        "nativeOfficial"=>0,"nativeAuto"=>2,_=>1};
    private static ManagedModel[] PreferredModels(ManagedVehicle item,bool editing){
        var usable=item.Models.Where(m=>ModelPresent(m)&&(!editing||m.Personal?.HasUv!=false)).ToArray();
        return usable.GroupBy(SourcePriority).OrderBy(g=>g.Key).FirstOrDefault()?.ToArray()??[];
    }
    private async Task<bool> TryNativeVehicle(WorkshopVehicle car,bool photo)
    {
        if(car.Game!="ac")return false;
        var source=await Task.Run(()=>NativeAdapter.AcNative.Match(car));
        if(source==null)return false;
        await UseNative(new NativeAdapter.AcNative(),source,photo?NativeAction.Showroom:NativeAction.Create,CancellationToken.None);
        return true;
    }
    private async Task UseNative(NativeAdapter adapter,NativeSource source,NativeAction action,CancellationToken token)
    {
        var session=await Task.Run(async()=>await adapter.Acquire(source,token),token);
        bool transferred=false;
        try{
            token.ThrowIfCancellationRequested();
            if(action==NativeAction.Create){
                var model=await Task.Run(()=>session.WorkingCopy(token),token);
                token.ThrowIfCancellationRequested();
                await NewWorkshopTab(skipHome:true).CreateStudio007(model.Key,null,model.Links.Single());
                return;
            }
            if(action==NativeAction.Showroom)OpenPhotoRoom(session.Entry,session);
            else{
                var window=new Window{Title=session.Entry.Label+" · "+T("nativeTitle"),Width=1100,Height=690,
                    MinWidth=720,MinHeight=460,Icon=DesktopFrame.Icon,WindowStartupLocation=WindowStartupLocation.CenterOwner};
                var state=WorkshopSecondary(T("nativeBusy"));
                var host=RenderProvider.Create(session.Entry.Key,q=>{
                    switch(q.GetProperty("type").GetString()){
                        case "ready":state.Text=source.Author+" · "+source.License+" · "+source.Material+" · UV0";break;
                        case "exit":window.Close();break;
                        case "error":state.Text=q.GetProperty("message").GetString();break;
                    }
                },error=>state.Text=error);
                if(host is StudioHost viewer)viewer.Native=session;
                var back=WorkshopButton("← "+T("nativeBack"),()=>window.Close());
                var bar=LiveryRow(back,state);
                bar.Margin=new Thickness(12,8,12,0);
                var grid=new Grid{RowDefinitions=new("Auto,*"),Children={bar,host}};
                Grid.SetRow(host,1);
                window.Content=grid;
                window.Closed+=(_,_)=>session.Dispose();
                _=window.ShowDialog(DesktopFrame);
            }
            transferred=true;
        }finally{if(!transferred)session.Dispose();}
    }

    private async void ShowNativeLibrary(bool refresh=false)
    {
        if(_workshopEditorOpened){NewWorkshopTab(skipHome:true).ShowNativeLibrary(refresh);return;}
        _workshopDraft=null;
        var page=WorkshopPage(10);
        var screen=WorkshopScreen("Modèles 3D",page);
        screen.Tag="native-library";
        var life=new CancellationTokenSource();
        var token=life.Token;
        screen.DetachedFromVisualTree+=(_,_)=>{if(WorkshopStartContent.Content!=screen)life.Cancel();};
        var status=WorkshopSecondary(T("nativeBusy"));
        status.Name="NativeStatus";
        var help=WorkshopSecondary(T("nativeHelp"));
        help.TextWrapping=TextWrapping.Wrap;
        help.IsVisible=false;
        var title=WorkshopHeading(T("nativeTitle"),30);
        var back=WorkshopButton("← "+T("nativeBack"),()=>ShowStudioLibrary());
        var info=WorkshopButton("?",()=>help.IsVisible=!help.IsVisible);
        ToolTip.SetTip(info,T("nativeHelp"));
        page.Children.Add(LiveryRow(back,title,info,PreviewPurpose()));
        page.Children.Add(help);
        page.Children.Add(status);
        SetWorkshopScreen(screen);
        try{
            if(refresh)await Task.WhenAll(StudioRegistry.EnsureIndex(true),Task.Run(()=>AcGarage.Refresh(WorkshopCatalog.InstalledRoot(LiveryGames.Get("ac"))),token));
            var inventory=await ReadManagedVehicles();
            var adapters=await Task.Run(()=>NativeAdapter.Detect(token),token);
            var rows=await Task.Run(()=>NativeInventory(inventory,adapters),token);
            if(WorkshopStartContent.Content!=screen||token.IsCancellationRequested)return;



            var installed=adapters.Count(a=>a.Root!=null);
            var file=Path.Combine(Studio007Start.State,"native-favorites-v1.json");
            var saved=new HashSet<string>();
            if(File.Exists(file))saved=JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllBytes(file))??[];
            var search=new TextBox{Name="NativeSearch",PlaceholderText=T("nativeSearch"),Width=255};
            var games=new ComboBox{Name="NativeGame",ItemsSource=new[]{T("nativeGames")}.Concat(adapters.Select(a=>
                LiveryGames.Get(a.Game).Name+(a.Root==null?"  · "+T("nativeCatalogue"):"  ✓"))).ToArray(),SelectedIndex=0,MaxWidth=260};
            var states=new[]{"nativeStates","nativeReady","nativeOfficial","nativeOwn","nativeOther","nativeAuto","nativeRights","nativeFormat"};
            var filter=new ComboBox{Name="NativeState",ItemsSource=states.Select(T).ToArray(),SelectedIndex=0,MaxWidth=260};
            var favorites=new CheckBox{Name="NativeFavorites",Content="★ "+T("nativeStars")};
            var reset=WorkshopButton("↺ "+T("nativeReset"),()=>{search.Clear();games.SelectedIndex=0;filter.SelectedIndex=0;favorites.IsChecked=false;});
            var refreshButton=WorkshopButton("⟳ "+T("nativeRefresh"),()=>ShowNativeLibrary(true));
            var filters=LiveryRow(search,games,filter,favorites,reset,refreshButton);
            page.Children.Add(filters);
            var deck=new ListBox{Name="NativeModels",ItemsPanel=new FuncTemplate<Panel?>(()=>new VirtualizingStackPanel())};
            var detail=new StackPanel{Spacing=10};
            var right=WorkshopPanel(new ScrollViewer{Content=detail},16);
            var body=new Grid{ColumnDefinitions=new("*,340"),ColumnSpacing=16,Children={deck,right}};
            Grid.SetColumn(right,1);
            page.Children.Add(body);
            var stop=WorkshopButton(T("cancel"),()=>{});
            stop.IsVisible=false;
            var progress=WorkshopSecondary("");
            progress.TextWrapping=TextWrapping.Wrap;
            var feedback=LiveryRow(stop,progress);
            page.Children.Insert(page.Children.Count-1,feedback);
            CancellationTokenSource? active=null;
            stop.Click+=(_,_)=>active?.Cancel();
            int columns=1;
            NativeRow? current=null;
            ToggleButton? selectedCard=null;
            var first=Array.Empty<NativeRow>();
            void Select(NativeRow row){
                current=row;
                detail.Children.Clear();
                detail.Children.Add(SimulatorIdentity([row.Car.Game],false));
                detail.Children.Add(WorkshopHeading(row.Title,22));
                void Text(string value){
                    if(string.IsNullOrWhiteSpace(value))return;
                    var text=WorkshopSecondary(value);
                    text.TextWrapping=TextWrapping.Wrap;
                    detail.Children.Add(text);
                }
                Text(row.Detail);
                Text(T(row.State));
                var source=row.Native;
                var fallback=row.Model;
                async Task Execute(NativeAction action){
                    if(active!=null)return;
                    using var request=CancellationTokenSource.CreateLinkedTokenSource(token);
                    active=request;
                    body.IsEnabled=filters.IsEnabled=false;
                    stop.IsVisible=true;
                    progress.Text=T("nativeBusy");
                    try{
                        if(source!=null)await UseNative(row.Adapter,source,action,request.Token);
                        else if(fallback!=null){
                            if(action==NativeAction.Showroom)OpenPhotoRoom(fallback.Entry);
                            else NewWorkshopTab(skipHome:true).OpenVehicleEntry(fallback.Personal,fallback.Entry,row.Car.Game,fallback.Target);
                        }
                        progress.Text="";
                    }catch(OperationCanceledException) when(request.IsCancellationRequested){progress.Text="";}
                    catch(Exception error){progress.Text=error.Message;}
                    finally{active=null;stop.IsVisible=false;body.IsEnabled=filters.IsEnabled=true;}
                }
                void Command(string name,string icon,NativeAction action,bool enabled){
                    var button=WorkshopButton(icon+"  "+T(name),async()=>await Execute(action),action==NativeAction.Load);
                    button.Name=name;
                    button.IsEnabled=enabled;
                    button.HorizontalAlignment=HorizontalAlignment.Stretch;
                    button.Content=new TextBlock{Text=icon+"  "+T(name),TextWrapping=TextWrapping.Wrap};
                    ToolTip.SetTip(button,T(name)+"\n"+T("nativeHelp"));
                    detail.Children.Add(button);
                }
                if(source!=null)Command("nativeLoad","◈",NativeAction.Load,true);
                Command("nativeOpen","◉",NativeAction.Showroom,source!=null||fallback!=null);
                Command("nativeCreate","✎",NativeAction.Create,source!=null||fallback is {Personal:null}||fallback?.Personal?.HasUv==true);
                Text(row.Adapter.Format+" · "+row.Car.Id);
                if(source!=null){
                    Text(source.Material+" · UV0 · "+source.Size+"²");
                    Text(source.Author+"\n"+source.License+" · "+T("nativeLocal"));
                    Text(source.Mesh.File+" · SHA-256 "+source.Mesh.Sha[..12]+"…");
                    ToolTip.SetTip(detail,source.Origin+"\n"+source.Mesh.Sha);
                }else{
                    Text(fallback?.Personal?.Card?.Description??fallback?.Entry.Provenance??row.Adapter.Rights);
                    ToolTip.SetTip(detail,row.Adapter.Root??T("nativeCatalogue"));
                }
                Text(row.Adapter.Problem??"");
                if(row.Variants.Length>0)Text(T("nativeVariants")+" · "+row.Variants.Length+"\n"+string.Join(" · ",row.Variants));
            }
            void Apply(){
                var words=(search.Text??"").Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
                first=rows.Where(r=>(games.SelectedIndex<=0||adapters[games.SelectedIndex-1]==r.Adapter)
                    &&(filter.SelectedIndex<=0||r.State==states[filter.SelectedIndex])
                    &&(favorites.IsChecked!=true||saved.Contains(r.Key))
                    &&words.All(w=>SearchContains(r.Search,w))).ToArray();
                status.Text=$"{T("nativeInstalled")}  {installed}/6      ·      {T("nativeItems")}  {first.Length}/{rows.Length}      ·      {T("nativeReady")}  {first.Where(r=>r.State=="nativeReady").Select(r=>r.Car.Key).Distinct().Count()}";
                if(first.Length==0){detail.Children.Clear();current=null;detail.Children.Add(WorkshopSecondary(T("nativeMissing")));}
                else Select(current!=null&&first.Contains(current)?current:first[0]);
                deck.ItemsSource=first.Chunk(columns).ToArray();
                if(first.Length>0)deck.ScrollIntoView(0);
            }
            deck.ItemTemplate=new FuncDataTemplate<NativeRow[]>((items,_)=>{
                var grid=new Grid{ColumnDefinitions=new(string.Join(',',Enumerable.Repeat("*",columns))),ColumnSpacing=10};
                foreach(var (row,i) in (items??[]).Select((r,i)=>(r,i))){
                    ToggleButton? tileButton=null;
                    var card=WorkshopChoice(row.Title,"vehicle",row==current,()=>{
                        if(selectedCard!=null)selectedCard.IsChecked=false;
                        selectedCard=tileButton;
                        if(selectedCard!=null)selectedCard.IsChecked=true;
                        Select(row);
                    },
                        (row.Detail.Length==0?"":row.Detail+"\n")+T(row.State),studioThumbnail:row.Picture,largePreview:true,simulatorIds:[row.Car.Game]);
                    card.HorizontalAlignment=HorizontalAlignment.Stretch;
                    card.Name="NativeCard";
                    tileButton=card;
                    if(row==current)selectedCard=card;
                    card.DoubleTapped+=(_,_)=>{Select(row);if(detail.Children.OfType<Button>().FirstOrDefault(b=>b.IsEnabled) is {} open)
                        open.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));};
                    var star=CardActions.Favorite(saved.Contains(row.Key));
                    ToolTip.SetTip(star,T("nativeStars"));
                    star.IsCheckedChanged+=(_,_)=>{
                        if(star.IsChecked==true)saved.Add(row.Key);else saved.Remove(row.Key);
                        try{
                            Directory.CreateDirectory(Studio007Start.State);
                            File.WriteAllBytes(file+".tmp",JsonSerializer.SerializeToUtf8Bytes(saved));
                            File.Move(file+".tmp",file,true);
                        }catch(Exception e){progress.Text=e.Message;}
                        if(favorites.IsChecked==true)Apply();
                    };
                    var tile=new StackPanel{Spacing=4,Children={card,LiveryRow(star,WorkshopSecondary(row.Adapter.Format))}};
                    Grid.SetColumn(tile,i);grid.Children.Add(tile);
                }
                return grid;
            });
            void Fit(){
                body.Height=Math.Max(270,screen.Bounds.Height-filters.Bounds.Height-(help.IsVisible?help.Bounds.Height:0)-205);
                int next=Math.Max(1,(int)((page.Bounds.Width-360)/300));
                if(next!=columns){columns=next;deck.ItemsSource=first.Chunk(columns).ToArray();}
            }
            filters.SizeChanged+=(_,_)=>Fit();
            screen.SizeChanged+=(_,_)=>Fit();
            page.SizeChanged+=(_,_)=>Fit();
            search.TextChanged+=(_,_)=>Apply();
            games.SelectionChanged+=(_,_)=>Apply();
            filter.SelectionChanged+=(_,_)=>Apply();
            favorites.IsCheckedChanged+=(_,_)=>Apply();
            Fit();Apply();
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception e){status.Text=e.Message;}
    }
}
