// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void InitializeObjectContextMenu()
    {
        MenuItem Item(string name) => CanvasViewport.FindControl<MenuItem>(name)!;
        // ContextMenu lives in a detached popup: observe the owner's resources
        // explicitly, including while closed and when the language changes.
        foreach(var (name,key) in new[]{("BooleanContextMenuItem","Boolean.Menu"),("SmartCutContextMenu","SmartCut.CutMenu"),
            ("SmartCutDirectContextMenu","SmartCut.Scissors"),("SmartCutShapeContextMenu","SmartCut.Shape"),
            ("ImageSettingsContextMenu","Image.ContextSettings"),("ImageCropContextMenu","Image.Crop"),("PathContextMenu","SmartCut.ContextPath"),
            ("TextPathContextMenu","TextPath.Title"),("OrderContextMenu","SmartCut.ContextOrder"),
            ("AlignContextMenu","SmartCut.ContextAlign"),("DistributeContextMenu","SmartCut.ContextDistribute"),
            ("TransformContextMenu","SmartCut.ContextTransform"),("SymmetryContextMenu","Window.Symmetry")})
            Item(name).Bind(MenuItem.HeaderProperty,this.GetResourceObservable(key));
        Item("OffsetContextMenuItem").Command = UiCommands.FindCommand("path.offset");
        Item("RepairContextMenuItem").Command = UiCommands.FindCommand("path.repair");
        Item("PatternsContext").Command=new ViewModels.UiCommand(OpenPatterns);
        Item("CreateSymmetryContextMenu").Command = UiCommands.CreateSymmetry;
        Item("EditSymmetryContextMenu").Command = UiCommands.EditSymmetry;
        foreach(var (name,group) in new[]{("Order","order"),("Align","align"),("Distribute","distribution")})
            ObjectActionCatalog.Populate(Item(name+"ContextMenu"),_objectActions,group);
        foreach(var action in _shellActions.Where(a=>a.Id is "object.position.edit" or "object.rotation.edit" or "object.mirror.horizontal" or "object.mirror.vertical"))
            Item("TransformContextMenu").Items.Insert(0,new MenuItem { Header=action.Label,Command=action.Command,Icon=new OpenDarkIcon{Key=action.Icon} });
        var menu=CanvasViewport.FindControl<ContextMenu>("ViewportContextMenu")!;
        ObjectBrowserView.SymmetricCopyMenu = SymmetricCopyMenu;
        var symmetryIndex = menu.Items.IndexOf(Item("SymmetryContextMenu"));
        var extend=new MenuItem{Header="Raccorder à une autre pièce UV…",Icon=new OpenDarkIcon{Key="move"}};
        extend.Click+=(_,_)=>ExtendUv();
        menu.Items.Insert(symmetryIndex,extend);
        var adjust=new MenuItem{Header="Modifier le raccord UV…"};
        var unlink=new MenuItem{Header="Dissocier le raccord UV"};
        var removeJoin=new MenuItem{Header="Supprimer le raccord UV"};
        adjust.Click+=(_,_)=>ExtendUv(true);
        unlink.Click+=(_,_)=>ChangeJoin(false);
        removeJoin.Click+=(_,_)=>ChangeJoin(true);
        menu.Items.Insert(symmetryIndex+1,adjust);
        menu.Items.Insert(symmetryIndex+2,unlink);
        menu.Items.Insert(symmetryIndex+3,removeJoin);
        MenuItem? duplicate = null;
        menu.Closed += (_,_) => Avalonia.Threading.Dispatcher.UIThread.Post(() => _smartCutAccessMode = null);
        WindowUx.Localize(menu);
        menu.Opening += (_,_) =>
        {
            if (duplicate != null) menu.Items.Remove(duplicate);
            extend.IsVisible=_viewModel?.Document is Document {Livery:not null};
            extend.IsEnabled=UvSource()!=null;
            var pair=SelectedJoin();
            adjust.IsVisible=removeJoin.IsVisible=pair!=null;
            unlink.IsVisible=pair?.Copy is LinkedCloneShape;
            extend.IsVisible&=pair==null;
            duplicate = SymmetricCopyMenu(_selectionService.GetSelectedShapes().ToArray(), menu);
            menu.Items.Insert(symmetryIndex, duplicate);
            bool Available(MenuItem item)
            {
                if(!item.IsVisible)return false;
                var nested=item.Items.OfType<MenuItem>().ToArray();
                if(nested.Length==0)return item.Command?.CanExecute(item.CommandParameter) ?? item.IsEnabled;
                item.IsEnabled=nested.Select(Available).ToArray().Any(available=>available);
                return item.IsEnabled;
            }
            Available(Item("BooleanContextMenuItem"));
            // Availability stays owned by existing commands/handlers. Hide text-only
            // sections and grey empty action families using their visible children.
            foreach(var name in new[]{"SmartCut","Path","TextPath","TextObject","Clones","Order","Align","Distribute","Transform","Symmetry"})
            {
                var parent=Item(name+"ContextMenu");
                var children=parent.Items.OfType<MenuItem>().Where(i=>i.IsVisible).ToArray();
                parent.IsEnabled=children.Select(Available).ToArray().Any(available=>available);
                if(name=="TextObject")parent.IsVisible=children.Length>0;
            }
        };
    }
}
