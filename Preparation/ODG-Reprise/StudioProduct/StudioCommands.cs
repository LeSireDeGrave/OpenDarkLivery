// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private sealed partial class StudioPane
    {
        internal bool Only3D;
        private WindowState previousWindow;
        internal void Showroom(bool full)
        {
            if(Host.FullScreen==full)return;
            if(full){
                previousWindow=owner.DesktopFrame.WindowState;
                Shown=true;
                owner.ArrangeStudio007();
                owner.DesktopFrame.WindowState=WindowState.FullScreen;
                owner.AddHandler(KeyDownEvent,ExitFull,Avalonia.Interactivity.RoutingStrategies.Tunnel);
            }else{
                if(photos!=null){Host.Post(new{op="photoClose"});photos=null;}



                owner.DesktopFrame.WindowState=previousWindow;
                owner.RemoveHandler(KeyDownEvent,ExitFull);
            }
            Host.FullScreen=full; Host.Post(new{op="showroom",value=full});
            Dispatcher.UIThread.Post(Host.Resize,DispatcherPriority.Loaded);
        }
        private void ExitFull(object? sender,KeyEventArgs e){
            if(e.Key!=Key.Escape)return;
            e.Handled=true;




            Showroom(false);
        }
        private ProjectionRecipe ActiveLink()
        {
            var id=owner._selectionService.GetSelectedShapes().FirstOrDefault()?.Id;
            var links=Doc.CaptureLinks()??[];
            return links.LastOrDefault(r=>r.Cache==id)??links.LastOrDefault(r=>r.Id==active)??links.LastOrDefault()
                ??throw new InvalidOperationException("Sélectionnez une projection");
        }
        private IShape Find(Guid id)=>Doc.Layers.SelectMany(l=>l.Shapes).Single(x=>x.Id==id);
        internal async Task Limit(string kind)
        {
            var r=ActiveLink();
            var m=r.Limits??new ProjectionLimits([],[],[]);
            if(kind=="panel"){
                var target=Hit??throw new InvalidOperationException("Visez une pièce avec Alt + clic dans l’atlas.");
                m=m with {Panels=[..m.Panels,target.Uv]};
            }else if(kind=="clear")m=new([],[],[]);
            else{
                var id=Selected().Id;
                if(id==r.Source || Doc.Links007B.Any(x=>x.Cache==id) ||
                   !Doc.Layers.Any(l=>!l.IsLocked && l.Shapes.Any(s=>s.Id==id)))
                    throw new InvalidDataException("Choisissez une forme UV indépendante.");
                m=new(m.Include.Where(v=>v!=id).Concat(kind=="in"?[id]:Array.Empty<Guid>()).ToArray(),
                    m.Exclude.Where(v=>v!=id).Concat(kind=="out"?[id]:Array.Empty<Guid>()).ToArray(),m.Panels);
            }
            await owner.UpdateLink(this,r with {Limits=m},r.Hit,r.Width,r.Angle,r.Perspective,false);
            info.Text=$"Masque · {m.Include.Length} inclusions · {m.Exclude.Length} exclusions · {m.Panels.Length} surfaces";
        }
        internal void RemoveLink(string what)
        {
            var r=ActiveLink();
            var before=Doc.Links007B;
            var removed=new System.Collections.Generic.HashSet<Guid>();
            if(what=="source"){
                removed.Add(r.Source);
                var clones=Doc.Layers.SelectMany(l=>l.Shapes).OfType<LinkedCloneShape>().ToArray();
                while(clones.Any(c=>removed.Contains(c.SourceId)&&removed.Add(c.Id))){}
            }
            var targets=before.Where(x=>what=="source"?removed.Contains(x.Source):x.Id==r.Id).ToArray();
            if(what!="detach")removed.UnionWith(targets.Select(x=>x.Cache));
            var items=Doc.Layers.SelectMany(l=>l.Shapes.Where(s=>removed.Contains(s.Id)).Select(s=>(layer:l,shape:s,index:l.Shapes.IndexOf(s)))).ToArray();
            if(items.Any(x=>owner.IsEffectivelyLocked(x.shape)))throw new InvalidOperationException("Objet verrouillé");
            void Change(bool apply){
                using var batch=Doc.DeferStateChanges();
                owner._selectionService.DeselectAll();
                Doc.Links007B=apply?before.Except(targets).ToArray():before;
                if(apply){foreach(var item in items)item.layer.RemoveShape(item.shape);}
                else foreach(var item in items)item.layer.Shapes.Insert(item.index,item.shape);
                owner.RedrawShapes();owner._objectBrowser?.RefreshTree();Doc.NotifyModified();
            }
            Doc.History.Push(new UndoableAction(what=="detach"?"Dissocier la projection":"Supprimer la projection",()=>Change(false),()=>Change(true)));
        }
        internal async Task DuplicateLink(ProjectionRecipe r){
            var result=await owner.Project007(this,Find(r.Source),r.Hit,r.Width,r.Angle,r.Perspective,limits:r.Limits);
            owner._selectionService.Select(Find(result.recipe.Cache));
        }
        internal bool DuplicateSelection(){
            var selected=owner._selectionService.GetSelectedShapes().ToArray();
            var r=selected.Length==1?Doc.Links007B.FirstOrDefault(x=>x.Cache==selected[0].Id):null;
            if(r==null)return false;
            _=Run(()=>DuplicateLink(r));return true;
        }
        private ProjectionRecipe? copied;
        private Button Actions()
        {
            var menu=new MenuFlyout();
            void Add(string name,Func<Task> command){
                var row=new MenuItem{Header=name};row.Click+=async (_,_)=>await Run(command);menu.Items.Add(row);
            }
            Add("Inclure la forme UV sélectionnée",()=>Limit("in"));
            Add("Exclure la forme UV sélectionnée",()=>Limit("out"));
            Add("Ajouter le panneau visé",()=>Limit("panel"));
            Add("Effacer le masque",()=>Limit("clear"));
            Add("Copier la projection",()=>{copied=ActiveLink();return Task.CompletedTask;});
            Add("Coller la projection ici",()=>{
                if(copied==null || copied.Document!=Doc.OdlId || Doc.CaptureLinks()?.Any(x=>x.Id==copied.Id)!=true)
                    throw new InvalidOperationException("Copiez une projection de ce document.");
                var current=Doc.CaptureLinks()!.Single(x=>x.Id==copied.Id);
                return DuplicateLink(current with{Hit=Hit??current.Hit});
            });
            Add("Dupliquer la projection",()=>DuplicateLink(ActiveLink()));
            Add("Dissocier la projection",()=>{RemoveLink("detach");return Task.CompletedTask;});
            Add("Supprimer la projection",()=>{RemoveLink("projection");return Task.CompletedTask;});
            Add("Supprimer la source, ses clones et leurs projections",()=>{RemoveLink("source");return Task.CompletedTask;});
            return new Button{Content="Projection ▾",Flyout=menu};
        }
    }
}
