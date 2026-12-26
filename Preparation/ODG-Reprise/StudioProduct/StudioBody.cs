// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void OnStudioBody(object? sender,Avalonia.Interactivity.RoutedEventArgs args)
    {
        if(_studio007 is {} pane)EditBody(pane);
    }

    private async void EditBody(StudioPane pane)=>await ApplyBody(pane);
    private async System.Threading.Tasks.Task ApplyBody(StudioPane pane,string? operation=null,VectorColor? shared=null,System.Collections.Generic.List<UndoableAction>? pending=null)
    {
        try{
            var doc=pane.Doc;
            var car=pane.Car;
            if(operation==null&&pane.Surfaces.Count>0&&pane.SurfaceModel is {} source){
                var bodies=source.Atlas!.Slots.Where(s=>pane.Surfaces.Contains(s.Index)&&s.Uv&&!s.Protected&&!s.Technical&&s.Category=="Carrosserie").ToArray();
                if(bodies.Length==0)throw new InvalidDataException("Aucune carrosserie sélectionnée. Vérifiez la catégorie dans Matériau et UV.");
                if(pane.Surfaces.Count>1||car.Islands?.Atlas.Index!=bodies[0].Index){
                    var batch=new Window{Title="Carrosseries sélectionnées",Width=540,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
                    batch.Content=new StackPanel{Spacing=10,Margin=new Thickness(16),Children={
                        WorkshopSecondary(string.Join(", ",bodies.Select(s=>s.Name))+" · "+(pane.Surfaces.Count-bodies.Length)+" exclu(s)"),
                        LiveryRow(WorkshopButton("Carrosserie vierge",()=>batch.Close("blank")),WorkshopButton("Restaurer l'origine",()=>batch.Close("restore")))}};
                    var action=await batch.ShowDialog<string?>(this);
                    if(action==null)return;
                    VectorColor? color=null;
                    if(action=="blank"){
                        color=await ChooseColor("Carrosserie vierge",new VectorColor(255,255,255),_=>{},true);
                        if(color==null)return;
                    }
                    var commands=new System.Collections.Generic.List<UndoableAction>();
                    foreach(var body in bodies){
                        var page=_workshops.Pages.FirstOrDefault(x=>x._studio007 is {} other&&other.Settings.Session==pane.Settings.Session&&other.Car.Islands?.Atlas.Index==body.Index);
                        if(page==null){
                            var model=await RunLiveryIo(()=>source.Parent.OpenSurface(pane.Association,body));
                            CaptureMaterials(pane);
                            page=NewWorkshopTab(skipHome:true);
                            await page.CreateStudio007(model.Key,pane.Car.Islands==null?null:pane,pane.Association);
                        }
                        if(page._studio007 is not {} targetPane)throw new InvalidDataException("Ouverture impossible · "+body.Name);
                        await page.ApplyBody(targetPane,action,color,commands);
                    }
                    SelectTab(this);
                    var transaction=new HistoryTransaction("Carrosserie · sélection de matériaux");
                    int completed=0;
                    try{
                        foreach(var step in commands){
                            step.Execute();
                            completed++;
                            transaction.AddExecuted(step);
                        }
                    }catch{
                        while(completed>0)commands[--completed].Undo();
                        throw;
                    }
                    transaction.Commit(doc.History);
                    CaptureMaterials(pane);return;
                }
            }
            if(car.Personal is not {} own||own.Atlas is not {} atlas||!atlas.Ready||atlas.Current.Protected||atlas.Current.Technical)
                throw new InvalidDataException("Choisissez un matériau de carrosserie avec des UV dans Matériau et UV.");
            var parent=own.Owner==null?own:PersonalModel.Read(own.Owner);
            var category=parent.Data("category-"+atlas.Index+".txt");
            if(File.Exists(category)&&File.ReadAllText(category) is not ("Carrosserie" or "Non classé" or "Ailerons"))
                throw new InvalidDataException("Ce matériau est classé hors carrosserie.");
            var before=car.BodyLayer(doc);
            var dialog=new Window{Title="Livrée d’origine",Width=510,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            Button ActionButton(string label,string code)=>WorkshopButton(label,()=>dialog.Close(code));
            dialog.Content=new StackPanel{Spacing=10,Margin=new Thickness(16),Children={
                WorkshopHeading(car.Material,20),
                WorkshopSecondary(before==null?"Livrée retirée du projet":before.Name+(before.IsVisible?" · visible":" · masquée")),
                LiveryRow(ActionButton("Conserver","keep"),ActionButton("Masquer","hide"),ActionButton("Restaurer l’origine","restore")),
                LiveryRow(ActionButton("Carrosserie vierge…","blank"),ActionButton("Remplacer…","replace")),
                ActionButton("Supprimer du projet","remove")}};
            var command=operation??await dialog.ShowDialog<string?>(this);
            if(command==null||command=="keep"||_studio007!=pane)return;
            if(before is Layer {Fill:not null,IsLocked:true})throw new InvalidDataException("Déverrouillez le calque de carrosserie avant de le modifier.");
            if(command=="blank"&&before is Layer {Fill:{Kind:ArtworkKind.Solid} fill} existing){
                if(shared is {} value){
                    var changed=LayerFill.Solid(value.ToHex());
                    void SetFill(LayerFill replacement){existing.Fill=replacement;doc.NotifyModified();RedrawShapes();_objectBrowser?.RefreshTree();}
                    pending!.Add(new UndoableAction("Modifier le fond",()=>SetFill(fill),()=>SetFill(changed)));
                }else EditLayerFill(doc,existing,fill);
                return;
            }
            if(command!="hide"&&before is Layer {Fill:not null,Shapes.Count:>0})
                throw new InvalidDataException("Déplacez les objets de la carrosserie vers un calque de décoration avant de remplacer le fond.");
            var project=doc.Livery!;
            var settings=pane.Settings;
            var active=doc.ActiveLayerId;
            var index=before==null?0:doc.Layers.IndexOf(before);
            var visible=before?.IsVisible??false;
            var exported=before?.ExportVisibility;
            var label="Livrée d’origine";
            Layer? next=null;
            ImagePixels? pixels=null;
            if(command=="blank"){
                if((shared??await ChooseColor("Carrosserie vierge",new VectorColor(255,255,255),_=>{},true)) is not {} c)return;
                next=new Layer("Carrosserie vierge"){Fill=LayerFill.Solid(c.ToHex())};
            }else if(command=="replace"){
                if(await StudioArtwork.Pick(this) is not string file)return;
                label="Carrosserie · "+Path.GetFileName(file);
                pixels=await RunLiveryIo(()=>LiveryTextures.ReadPng(File.ReadAllBytes(StudioArtwork.View(file,null,false,car.Size,car.Height)),8192));
            }else if(command=="restore"){
                pixels=car.CustomBase?await RunLiveryIo(()=>LiveryTextures.ReadPng(File.ReadAllBytes(parent.Space(atlas.Index).Data("original.png")),8192)):car.Base;
            }
            if(_studio007!=pane||doc.Livery!=project)return;
            if(pixels!=null){
                next=new Layer(label){IsLocked=true};
                next.AddShape(new ImageShape(pixels,new Core.Point(doc.PageBounds.CenterX,doc.PageBounds.CenterY),name:label){IsLocked=true});
            }
            if(before==null&&next==null)return;
            void Change(bool apply){
                if(command=="hide"){
                    before!.IsVisible=!apply&&visible;
                    before.ExportVisibility=apply?null:exported;
                }else{
                    ILayer? remove=apply?before:next;
                    ILayer? insert=apply?next:before;
                    if(remove!=null)doc.RemoveLayer(remove);
                    if(insert!=null){doc.AddLayer(insert);doc.Layers.Move(doc.Layers.IndexOf(insert),index);}
                    if(doc.Layers.Any(l=>l.Id==active))doc.ActiveLayerId=active;
                    var current=doc.Livery!;
                    doc.Livery=current with{Model=current.Model! with{Islands=pane.Settings with{
                        BodyLayer=apply?next?.Id??Guid.Empty:settings.BodyLayer}}};
                }
                doc.NotifyModified();RedrawShapes();_objectBrowser?.RefreshTree();
            }
            var change=new UndoableAction("Carrosserie · "+car.Material,()=>Change(false),()=>Change(true));
            if(pending==null)doc.History.Push(change);else pending.Add(change);
        }catch(Exception e) when(pending==null){await ShowMessage("Livrée d’origine",e.Message);}
    }
}
