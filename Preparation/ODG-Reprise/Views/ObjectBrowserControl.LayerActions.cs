// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

public partial class ObjectBrowserControl
{
    internal Func<IShape[], ContextMenu, MenuItem>? SymmetricCopyMenu { get; set; }
    internal Action<ILayer[],string>? Batch {get;set;}
    internal Action? Snapshots {get;set;}
    internal Action<IShape[],string>? ObjectTools {get;set;}
    private void OnEditGraphicEffects(object? sender,Avalonia.Interactivity.RoutedEventArgs e)
    {
        if(sender is Button {DataContext:ObjectBrowserShapeRowViewModel row})ObjectTools?.Invoke([row.Shape],"edit");
        e.Handled=true;
    }

    private ILayer[] SelectedLayers() => (SelectedItems ?? Array.Empty<object>())
        .Cast<object>().SelectMany<object, ILayer>(row => row switch
        {
            ObjectBrowserLayerRowViewModel layer => [layer.Layer],
            ObjectBrowserLayerGroup group => group.Members,
            ObjectBrowserShapeRowViewModel shape => [shape.Layer],
            _ => Array.Empty<ILayer>()
        }).Distinct().ToArray();

    private void GroupSelectedRows()
    {
        if (_browser == null) return;
        var rows = (SelectedItems ?? Array.Empty<object>()).Cast<object>().ToArray();
        _browser.GroupSelection(rows.OfType<ObjectBrowserLayerRowViewModel>().Select(row => row.Layer),
            rows.OfType<ObjectBrowserLayerGroup>());
    }

    private ObjectBrowserLayerRowViewModel? SelectedLayerRow =>
        (SelectedItems ?? Array.Empty<object>()).OfType<ObjectBrowserLayerRowViewModel>().LastOrDefault();

    private ILayer[] ExplicitLayerSelection() => (SelectedItems ?? Array.Empty<object>())
        .Cast<object>().SelectMany<object, ILayer>(row => row switch
        {
            ObjectBrowserLayerRowViewModel layer => [layer.Layer],
            ObjectBrowserLayerGroup { IsSystem: false } group => group.Members,
            _ => Array.Empty<ILayer>()
        }).Distinct().ToArray();

    private void UpdateLayerActions()
    {
        var layer = SelectedLayerRow;
        var selection = ExplicitLayerSelection();
        var technical = layer != null && (_browser?.Document as Document)?.Livery?.IsTechnical(layer.Layer.Id) == true;
        this.FindControl<Button>("IsolateLayersButton")!.IsEnabled = SelectedLayers().Length != 0;
        this.FindControl<Button>("RestoreVisibilityButton")!.IsEnabled = _browser?.CanRestoreVisibility == true;
        this.FindControl<Button>("RaiseLayerButton")!.IsEnabled = _browser?.CanMoveLayers(selection, true) == true;
        this.FindControl<Button>("LowerLayerButton")!.IsEnabled = _browser?.CanMoveLayers(selection, false) == true;
        this.FindControl<Button>("DuplicateLayerButton")!.IsEnabled = layer != null && !technical;
        this.FindControl<Button>("DeleteLayerButton")!.IsEnabled = layer is { Layer.IsLocked: false } && !technical;
    }

    private void OnShowAll(object? sender, RoutedEventArgs e) => _browser?.SetAllVisible(true);
    private void OnHideAll(object? sender, RoutedEventArgs e) => _browser?.SetAllVisible(false);
    private void OnInvertLayers(object? sender, RoutedEventArgs e) => _browser?.InvertVisibility();
    private void OnShowActiveTab(object? sender, RoutedEventArgs e) => _browser?.SetTabVisibility(true);
    private void OnHideActiveTab(object? sender, RoutedEventArgs e) => _browser?.SetTabVisibility(false);
    private void OnInvertActiveTab(object? sender, RoutedEventArgs e) => _browser?.InvertTabVisibility();
    private void OnIsolateLayers(object? sender, RoutedEventArgs e) => _browser?.IsolateLayers(SelectedLayers());
    private void OnRestoreVisibility(object? sender, RoutedEventArgs e) => _browser?.RestoreVisibility();
    private void OnExpandTree(object? sender, RoutedEventArgs e) => _browser?.SetTreeExpanded(true);
    private void OnCollapseTree(object? sender, RoutedEventArgs e) => _browser?.SetTreeExpanded(false);
    private void OnNewGroup(object? sender, RoutedEventArgs e)
    {
        var selection = SelectedLayers();
        SelectPersonalLayers();
        _browser?.CreateFolder(selection);
    }

    private void OnLayerTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not TabStrip tabs || !ReferenceEquals(e.Source, tabs) || _browser == null) return;
        _objectBrowserList.Selection.Clear();
        _browser.SetTechnicalOnly(tabs.SelectedIndex == 1);
    }

    private void SelectPersonalLayers() => this.FindControl<TabStrip>("LayerTabs")!.SelectedIndex = 0;

    internal Action? CreateRasterLayerRequested { get; set; }
    internal Action? CreateBasePaintRequested { get; set; }
    internal Func<ILayer,bool>? EditSolidColorRequested { get; set; }
    internal Action<bool>? CreateFillLayerRequested { get; set; }
    internal Action? CreateImageLayerRequested { get; set; }
    internal Action? CreateTextLayerRequested { get; set; }
    private void OnCreateRasterLayer(object? sender, RoutedEventArgs e)
    {
        SelectPersonalLayers();
        CreateRasterLayerRequested?.Invoke();
    }
    private void OnCreateBasePaint(object? sender, RoutedEventArgs e)
    {
        SelectPersonalLayers();
        CreateBasePaintRequested?.Invoke();
    }

    private void OnGroupVisibility(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ObjectBrowserLayerGroup group }) _browser?.ToggleGroupVisibility(group);
        e.Handled = true;
    }

    private void OnTransformLinkClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: { } row }) _browser?.ToggleTransformLink(row);
        e.Handled = true;
    }

    private void OnBrowserKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Source is TextBox || _objectBrowserList.SelectedItem is not { } row) return;
        switch (e.Key)
        {
            case Key.F2:
                BeginRename(row);
                break;
            case Key.Apps:
            case Key.F10 when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                OpenLayerMenu(row);
                break;
            case Key.Right:
            case Key.Left:
                var expand = e.Key == Key.Right;
                if (row is ObjectBrowserLayerGroup group && expand != group.IsExpanded) _browser?.ToggleLayerGroup(group.Key);
                else if (row is ObjectBrowserLayerRowViewModel { CanExpand: true } layer &&
                    expand != _browser?.LayerIsExpanded(layer.Layer)) _browser?.ToggleLayerContents(layer.Layer);
                else if (row is ObjectBrowserShapeRowViewModel { Shape: IGroupShape objectGroup } shape &&
                    expand != shape.IsExpanded) _browser?.ToggleGroup(objectGroup);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnLayerThumbnailDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: ObjectBrowserLayerRowViewModel row })
            e.Handled = EditSolidColorRequested?.Invoke(row.Layer) == true;
    }

    private void OnRenameDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: { } row })
        {
            if (row is not ObjectBrowserLayerRowViewModel layer || layer.Layer is Layer { Fill: not null } || EditSolidColorRequested?.Invoke(layer.Layer)!=true)
                BeginRename(row);
            e.Handled = true;
        }
    }

    private void BeginRename(object row)
    {
        if (_browser is not { } browser || _objectBrowserList.ContainerFromItem(row) is not Control item) return;
        var editor = item.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(input => input.Classes.Contains("layer-name-editor"));
        var label = item.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(text => text.Classes.Contains("layer-name"));
        if (editor == null || label == null || editor.IsVisible) return;
        editor.Text = row switch
        {
            ObjectBrowserLayerRowViewModel layer when !browser.IsVehicleLayer(layer.Layer) => layer.Layer.Name,
            ObjectBrowserLayerGroup { IsSystem: false } group => group.Name,
            ObjectBrowserShapeRowViewModel { Shape.IsLocked: false, Layer.IsLocked: false, IsVehicleResource: false } shape => shape.Shape.Name,
            _ => null
        };
        if (editor.Text == null) return;
        label.IsVisible = false;
        editor.IsVisible = true;
        editor.KeyDown += OnEditorKeyDown;
        editor.LostFocus += OnEditorLostFocus;
        editor.Focus();
        editor.SelectAll();

        void OnEditorKeyDown(object? sender, KeyEventArgs args)
        {
            if (args.Key is not (Key.Enter or Key.Escape)) return;
            args.Handled = true;
            End(args.Key == Key.Enter);
            item.Focus();
        }

        void OnEditorLostFocus(object? sender, RoutedEventArgs args) => End(true);

        void End(bool commit)
        {
            editor.KeyDown -= OnEditorKeyDown;
            editor.LostFocus -= OnEditorLostFocus;
            var value = editor.Text?.Trim();
            editor.IsVisible = false;
            label.IsVisible = true;
            if (!commit || string.IsNullOrEmpty(value)) return;
            switch (row)
            {
                case ObjectBrowserLayerRowViewModel layer: browser.SetLayerName(layer.Layer, value); break;
                case ObjectBrowserLayerGroup group: browser.RenameFolder(group, value); break;
                case ObjectBrowserShapeRowViewModel shape: browser.RenameShape(shape.Shape, value); break;
            }
        }
    }

    private void OpenLayerMenu(object row)
    {
        if (_browser is not { } browser) return;
        if (SelectedItems?.Contains(row) != true) _objectBrowserList.SelectedItem = row;
        LayerContextMenu?.Close();
        var menu = new ContextMenu();
        if (row is not ObjectBrowserLayerGroup { IsSystem: true } &&
            row is not ObjectBrowserShapeRowViewModel { IsVehicleResource: true } &&
            (row is not ObjectBrowserRowViewModel browserRow || !browser.IsVehicleLayer(browserRow.Layer)))
            Add("Renommer · F2", () => Avalonia.Threading.Dispatcher.UIThread.Post(() => BeginRename(row)));
        if (row is ObjectBrowserLayerRowViewModel layerRow)
        {
            var layer = layerRow.Layer;
            var project = (browser.Document as Document)?.Livery;
            var editable = !browser.IsVehicleLayer(layer);
            Add("Dupliquer", () => Duplicate(layer), editable);
            if(editable)
            {
                var targets=ExplicitLayerSelection();
                Add("Renommer les calques…",()=>Batch?.Invoke(targets,"rename"));
                Add("Retirer les calques vides sélectionnés…",()=>Batch?.Invoke(targets,"empty"));
                var labels=new MenuItem{Header="Étiquette de couleur"};
                foreach(var color in new[]{"#E25555","#4E8DD6","#55A868","#C77CDA","#D89B3C","#45A9A5"})
                {
                    var tag=new MenuItem{Header=color,Foreground=new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(color))};
                    tag.Click+=(_,_)=>{foreach(var target in targets.Where(l=>!l.IsLocked&&!browser.IsVehicleLayer(l)))browser.SetLayerColor(target,color);};
                    labels.Items.Add(tag);
                }
                menu.Items.Add(labels);
                Add("Coller les effets",()=>Batch?.Invoke(targets,"style"));
                Add("Exporter les calques en PNG…",()=>Batch?.Invoke(targets,"export"));
                Add("Instantanés du projet…",()=>Snapshots?.Invoke());
            }
            Add("Supprimer", () => DeleteLayerRequested?.Invoke(this, new(layer)), editable && !layer.IsLocked);
            Add("Monter la sélection", () => browser.MoveLayers(ExplicitLayerSelection(), true), browser.CanMoveLayers(ExplicitLayerSelection(), true));
            Add("Descendre la sélection", () => browser.MoveLayers(ExplicitLayerSelection(), false), browser.CanMoveLayers(ExplicitLayerSelection(), false));
            Add("Définir comme calque actif", () => browser.SetActiveLayer(layer), editable && ActiveLayerNavigation.IsValidCreationDestination(layer));
            Add(layer.IsLocked ? "Déverrouiller" : "Verrouiller", () => browser.ToggleLayerLocked(layer), editable);
            Add("Afficher ou masquer la sélection", () => browser.ToggleVisibility(SelectedLayers()));
            Add("Grouper la sélection", GroupSelectedRows, editable);
            Add("Dégrouper la sélection", () => browser.Ungroup(SelectedLayers()), SelectedLayers().Any(item => browser.FolderOf(item) != null));
            if (project?.IsRasterLayer(layer.Id) == true)
            {
                Add("Créer un masque depuis la sélection", () => EditRasterMask?.Invoke(layer, false), !layer.IsLocked);
                Add("Retirer le masque", () => EditRasterMask?.Invoke(layer, true), !layer.IsLocked);
            }
            if (_mergeLayersCommand is { } merge)
            {
                var entry = new MenuItem { Header = _mergeLayersHeader, Command = merge, IsEnabled = merge.CanExecute(null) };
                ToolTip.SetTip(entry, _mergeLayersReason ?? _mergeLayersHeader);
                menu.Items.Add(entry);
            }
        }
        else if (row is ObjectBrowserLayerGroup group)
        {
            Add("Monter le groupe", () => browser.MoveLayers(group.Members, true), !group.IsSystem && browser.CanMoveLayers(group.Members, true));
            Add("Descendre le groupe", () => browser.MoveLayers(group.Members, false), !group.IsSystem && browser.CanMoveLayers(group.Members, false));
            Add("Afficher ou masquer le groupe", () => browser.ToggleGroupVisibility(group), group.Members.Length > 0);
            Add(group.IsExpanded ? "Réduire le groupe" : "Développer le groupe", () => browser.ToggleLayerGroup(group.Key));
            if (!group.IsSystem)
            {
                Add("Créer un sous-groupe", () => browser.CreateSubFolder(group));
                Add("Dissoudre le groupe", () => browser.DeleteFolder(group));
            }
        }
        else if (row is ObjectBrowserShapeRowViewModel shape)
        {
            var objects = (SelectedItems ?? Array.Empty<object>()).OfType<ObjectBrowserShapeRowViewModel>()
                .Select(item => item.Shape).Distinct().ToArray();
            Add("Dupliquer", () => EditSelectedObjects?.Invoke(true), !shape.IsVehicleResource);
            if(!shape.IsVehicleResource)
            {
                Add("Effets et réglages…",()=>ObjectTools?.Invoke(objects,"edit"));
                Add("Copier les propriétés",()=>ObjectTools?.Invoke(objects,"copy"),objects.Length==1);
                Add("Coller les propriétés",()=>ObjectTools?.Invoke(objects,"paste"));
                Add("Copier les effets",()=>ObjectTools?.Invoke(objects,"copyStyle"),objects.Length==1);
                Add("Coller les effets",()=>ObjectTools?.Invoke(objects,"pasteStyle"));
                Add("Ajouter les réglages et effets copiés",()=>ObjectTools?.Invoke(objects,"appendStyle"));
                Add("Extraire vers un nouveau calque",()=>ObjectTools?.Invoke(objects,"extract"));
                Add("Exporter en PNG…",()=>ObjectTools?.Invoke(objects,"export"));
            }
            if (!shape.IsVehicleResource && SymmetricCopyMenu != null) menu.Items.Add(SymmetricCopyMenu(objects, menu));
            Add("Supprimer", () => EditSelectedObjects?.Invoke(false), !shape.IsVehicleResource);
            Add(shape.Shape.IsVisible ? "Masquer l’objet" : "Afficher l’objet", () => browser.ToggleVisibility(shape.Shape));
            Add(shape.Shape.IsLocked ? "Déverrouiller" : "Verrouiller", () => browser.ToggleLocked(shape.Shape), shape.CanChangeLock);
            var destinations = new MenuItem { Header = WindowUx.Text("LayerTree.MoveTo") };
            foreach (var target in browser.Document.Layers.Reverse().Where(layer => !browser.IsVehicleLayer(layer)))
            {
                var name = browser.FolderOf(target)?.Replace('\u001f', '›');
                var reason = browser.MoveObjectsToLayerRefusal(objects, target);
                var entry = new MenuItem
                {
                    Header = name == null ? target.Name : name + " › " + target.Name,
                    IsEnabled = reason == null
                };
                if (reason != null) ToolTip.SetTip(entry, reason);
                entry.Click += (_, _) => browser.MoveObjectsToLayer(objects, target);
                destinations.Items.Add(entry);
            }
            menu.Items.Add(destinations);
            AddStack("LayerTree.Raise", ObjectStackMove.Raise);
            AddStack("LayerTree.Lower", ObjectStackMove.Lower);
            AddStack("LayerTree.Front", ObjectStackMove.Front);
            AddStack("LayerTree.Back", ObjectStackMove.Back);
            void AddStack(string key, ObjectStackMove operation) => Add(WindowUx.Text(key),
                () => browser.MoveObjectsInStack(objects, operation), browser.MoveObjectsInStack(objects, operation, checkOnly: true));
            if (shape.Shape is IGroupShape objectGroup)
                Add(shape.IsExpanded ? "Réduire le groupe" : "Développer le groupe", () => browser.ToggleGroup(objectGroup));
            if (shape.Shape is LinkedCloneShape clone)
            {
                Add("Sélectionner la source", () => SelectCloneSourceRequested?.Invoke(clone.Source));
                if (clone.IsGuideClone)
                    Add("Réinitialiser la symétrie", () => ResetCloneSymmetryRequested?.Invoke(clone),
                        LinkedCloneService.CanResetSymmetry(browser.Document, clone));
            }
        }
        Add("Isoler les calques sélectionnés", () => browser.IsolateLayers(SelectedLayers()), SelectedLayers().Length > 0);
        Add("Restaurer les visibilités précédentes", browser.RestoreVisibility, browser.CanRestoreVisibility);
        LayerContextMenu = menu;
        menu.Open(_objectBrowserList.ContainerFromItem(row) ?? _objectBrowserList);

        void Add(string header, Action action, bool enabled = true)
        {
            var entry = new MenuItem { Header = header, IsEnabled = enabled };
            entry.Click += (_, _) => action();
            menu.Items.Add(entry);
        }
    }

    private void Duplicate(ILayer layer)
    {
        if (DuplicateLayerRequested != null) DuplicateLayerRequested.Invoke(this, new LayerRequestedEventArgs(layer));
        else _browser?.DuplicateLayer(layer);
    }
}
