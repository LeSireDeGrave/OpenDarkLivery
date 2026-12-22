// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static bool HasTeamChanges(LiveryProject project, IEnumerable<IShape> roots)
    {
        var ids = roots.SelectMany(GroupHierarchy.Nodes).Select(s => s.Id).ToHashSet();
        return project.Variants.Any(v => v.Changes?.Any(c => ids.Contains(c.Shape)) == true
            ||v.Composition?.Poses?.Keys.Any(ids.Contains)==true);
    }

    private static IEnumerable<IShape> VariantObjects(Document document, LiveryProject project) =>
        document.Layers.Where(l => !project.IsVariantLayer(l.Id) && !project.IsRasterLayer(l.Id)
            && ArtworkLayerRoles.ForLayer(document, l) == ArtworkLayerRole.Decoration)
        .SelectMany(l => l.Shapes.SelectMany(GroupHierarchy.Nodes)
            .Where(s => ArtworkLayerRoles.ForShape(document, l, s) == ArtworkLayerRole.Decoration));

    private static async Task<bool> ConfirmVariantAction(Window owner, string action, string name)
    {
        var dialog = LiveryDialog(action + " · " + name, out var panel);
        dialog.Height = 340;
        panel.Children.Add(LiveryLabel(action switch
        {
            "Supprimer l’instantané" => "Supprimer uniquement cette copie ODL de la bibliothèque ? Le projet ouvert reste intact.",
            "Dissocier" => "Figer la décoration et les objets personnels. La base du véhicule et ses protections restent communes. Les modifications de la décoration maître ne se propageront plus.",
            "Réinitialiser" => "Effacer les champs pilote, les écarts et les objets personnels et rétablir le lien au maître. Le nom est conservé.",
            _ => "Supprimer la variante avec ses objets personnels et ses personnalisations."
        }));
        panel.Children.Add(LiveryRow(LiveryButton("Annuler", () => dialog.Close(false)), LiveryButton(action, () => dialog.Close(true))));
        return await dialog.ShowDialog<bool>(owner);
    }

    private Func<bool> ShowVariantProperties(StackPanel panel, Document document, IShape[] shapes, LiveryVariant? current,
        TextBlock warning, Action<LiveryVariant> save)
    {
        var search = new TextBox { Name = "TeamSearch", PlaceholderText = "Rechercher un objet ou un calque…" };
        var filter = new ComboBox { Name = "TeamFilter", ItemsSource = new[] { "Tous", "Hérité", "Personnalisé", "Propre" }, SelectedIndex = 0 };
        var find = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        find.Children.Add(search);
        Grid.SetColumn(filter, 1);
        find.Children.Add(filter);
        panel.Children.Add(find);
        var list = new ListBox { Name = "TeamObjects", MinHeight = 100, Height = 248 };
        var fields = new StackPanel { Spacing = 5 };
        var layout = new Grid { ColumnDefinitions = new("2*,3*"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 10, RowSpacing = 6 };
        layout.Children.Add(list);
        layout.Children.Add(fields);
        Grid.SetColumn(fields, 1);
        panel.Children.Add(layout);
        layout.SizeChanged += (_, _) =>
        {
            bool narrow = layout.Bounds.Width < 620;
            Grid.SetColumnSpan(list, narrow ? 2 : 1);
            Grid.SetColumn(fields, narrow ? 0 : 1);
            Grid.SetRow(fields, narrow ? 1 : 0);
            Grid.SetColumnSpan(fields, narrow ? 2 : 1);
            list.Height = narrow ? 120 : 248;
        };
        var entries = (current?.Detached == true ? Array.Empty<IShape>() : shapes)
            .Concat(document.Layers.Where(l => current?.Owns(l.Id) == true).SelectMany(l => l.Shapes.SelectMany(GroupHierarchy.Nodes)))
            .Select(s => (Shape: s, Layer: DocumentHierarchyLocator.Find(document, s)!.Layer)).ToArray();
        var rows = new System.Collections.ObjectModel.ObservableCollection<string>();
        list.ItemsSource = rows;
        var displayed = new List<IShape>();
        Func<bool> store = () => true;
        bool loading = false;
        int previous = -1;
        string Kind(IShape s)
        {
            if (current == null) return "Commun";
            if (current.Owns(DocumentHierarchyLocator.Find(document, s)!.Layer.Id)) return "Propre";
            return current.Changes?.Any(c => c.Shape == s.Id) == true ? "Personnalisé" : "Hérité";
        }
        void Reload(Guid? selected = null)
        {
            if (!store()) return;
            loading = true;
            previous = -1;
            rows.Clear();
            displayed.Clear();
            foreach (var (shape,layer) in entries)
            {
                var state = Kind(shape);
                var value = shape is ITextShape t ? t.Content : shape.Name;
                if (filter.SelectedIndex > 0 && state != filter.SelectedItem as string) continue;
                if (!(value + " " + shape.Name + " " + layer.Name).Contains(search.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)) continue;
                rows.Add(state + "  ·  " + shape.Name + (shape is ITextShape ? "  " + value : ""));
                displayed.Add(shape);
            }
            loading = false;
            if (rows.Count == 0)
            {
                fields.Children.Clear();
                fields.Children.Add(LiveryLabel("Aucun objet correspondant."));
                store = () => true;
                return;
            }
            var i = displayed.FindIndex(s => s.Id == selected);
            list.SelectedIndex = Math.Max(0, i);
            list.ScrollIntoView(list.SelectedIndex);
        }
        list.SelectionChanged += (_, _) =>
        {
            if (loading || list.SelectedIndex < 0) return;
            var index = list.SelectedIndex;
            if (!store())
            {
                loading = true;
                list.SelectedIndex = previous;
                loading = false;
                return;
            }
            previous = index;
            store = () => true;
            fields.Children.Clear();
            var shape = displayed[index];
            var layer = DocumentHierarchyLocator.Find(document, shape)!.Layer;
            var status = LiveryLabel(Kind(shape) + "  ·  " + layer.Name);
            fields.Children.Add(status);
            if (current == null || current.Owns(layer.Id))
            {
                fields.Children.Add(LiveryLabel(current == null ? "Modifiez cet objet dans la livrée maître." : "Modifiez cet objet dans le calque personnel."));
                return;
            }
            var c = current.Changes?.FirstOrDefault(c => c.Shape == shape.Id) ?? new VariantChange(shape.Id);
            var form = new WrapPanel();
            fields.Children.Add(form);
            TextBox Field(string label, string id, object? value)
            {
                var field = new TextBox { Name = id, Text = value?.ToString(), Width = 85, PlaceholderText = "Hérité" };
                var reset = LiveryButton("↶", () => field.Text = "");
                ToolTip.SetTip(reset, "Rétablir " + label + " du maître");
                var row = LiveryRow(field, reset);
                var caption = LiveryLabel(label);
                form.Children.Add(new StackPanel { Width = 176, Children = { caption, row } });
                return field;
            }
            var x = Field("X · mm", "DeltaX", c.X);
            var y = Field("Y · mm", "DeltaY", c.Y);
            var width = Field("Largeur · %", "DeltaWidth", c.Width);
            var height = Field("Hauteur · %", "DeltaHeight", c.Height);
            var angle = Field("Rotation · °", "DeltaAngle", c.Angle);
            var opacity = Field("Opacité · %", "DeltaOpacity", c.Opacity);
            var color = shape is IGroupShape or ImageShape ? null : Field("Fond · #RRGGBB", "DeltaColor", c.Color);
            var text = shape is ITextShape ? Field("Texte", "DeltaText", c.Text) : null;
            var visible = new ComboBox { ItemsSource = new[] { "Héritée", "Visible", "Masqué" },
                SelectedIndex = c.Visible switch { true => 1, false => 2, _ => 0 } };
            form.Children.Add(new StackPanel { Width = 164, Children = { LiveryLabel("Visibilité"), visible } });
            static string? Value(TextBox? field) => string.IsNullOrEmpty(field?.Text) ? null : field.Text;
            static double? Number(TextBox field) => Value(field) is string s ? double.Parse(s, NumberStyles.Float, CultureInfo.CurrentCulture) : null;
            store = () =>
            {
                try
                {
                    var change = new VariantChange(shape.Id, Number(x), Number(y), Number(width), Number(height),
                        Number(angle), Number(opacity), visible.SelectedIndex switch { 1 => true, 2 => false, _ => null },
                        Value(color), Value(text));
                    if (change == c) return true;
                    if (!change.Valid) throw new ArgumentException("Dimensions positives, opacité de 0 à 100 et couleur #RRGGBB requises.");
                    change.Matrix(shape);
                    save(current = current.Set(change));
                    c = change;
                    status.Text = Kind(shape) + "  ·  " + layer.Name;
                    warning.Text = "";
                    return true;
                }
                catch (Exception ex) { warning.Text = ex.Message; return false; }
            };
            fields.Children.Add(LiveryButton("Enregistrer les écarts", () => Reload(shape.Id)));
        };
        search.TextChanged += (_, _) => Reload();
        filter.SelectionChanged += (_, _) => Reload();
        var ids = entries.Select(e => e.Shape.Id).ToHashSet();
        foreach (var orphan in current?.Changes?.Where(c => !ids.Contains(c.Shape)).ToArray() ?? [])
        {
            var row = LiveryRow(LiveryLabel("Conflit · objet absent " + orphan.Shape));
            row.Children.Add(LiveryButton("Abandonner cet écart", () =>
            {
                save(current = current!.Set(new(orphan.Shape)));
                row.IsVisible = false;
            }));
            panel.Children.Add(row);
        }
        Reload(shapes.FirstOrDefault(s => s.IsSelected)?.Id ?? current?.Changes?.FirstOrDefault()?.Shape);
        return () => store();
    }

    private void ChangeVariant(Document document, LiveryProject project, List<LiveryVariant> variants, int index, string operation)
    {
        var entries = variants.ToList();
        var v = entries[index];
        var old = document.Layers.FirstOrDefault(l => l.Id == v.CustomLayer);
        var previous = document.ActiveLayerId;
        var duplicate = operation == "Dupliquer";
        var delete = operation == "Supprimer";
        var detach = operation == "Dissocier";
        var owned = document.Layers.Where(l => v.Owns(l.Id)).ToArray();
        if (owned.Length != (v.LocalLayers?.Length ?? 0) + (v.CustomLayer.HasValue ? 1 : 0))
            throw new InvalidOperationException("Calque personnel absent. Restaurez le calque avant de modifier la variante.");
        var retire = duplicate ? Array.Empty<ILayer>() : owned;
        if (retire.Any(l => LinkedCloneService.ExternalDependents(document, l.Shapes).Count > 0))
            throw new InvalidOperationException("Déliez les clones extérieurs aux calques personnels.");
        var removed = retire.Select(l => (Layer: l, Index: document.Layers.IndexOf(l))).ToArray();
        var settings = (project.LayerSettings ?? []).Where(s => !retire.Any(l => l.Id == s.Layer)).ToList();
        var layers = new List<ILayer>();
        var remap=new Dictionary<Guid,Guid>();
        if (duplicate || detach)
        {
            if (detach && v.Detached) throw new InvalidOperationException("Variante déjà dissociée.");
            var projection = new VariantProjection(detach ? v.Changes ?? [] : [],detach?v.Composition:null);
            var ids = VariantObjects(document, project).Select(s => s.Id).ToHashSet();
            if (detach && v.Changes?.Any(c => !ids.Contains(c.Shape)) == true)
                throw new InvalidOperationException("Restaurez les objets manquants ou résolvez les conflits.");
            var copied = new Dictionary<Guid, IShape>();
            IShape Freeze(IShape s)
            {
                var change = projection.For(s);
                IShape copy;
                if (s is LinkedCloneShape link && copied.TryGetValue(link.SourceId, out var localSource)
                    && change?.Color == null && change?.Opacity == null && change?.Text == null)
                {
                    copy = new LinkedCloneShape(localSource.Id, id => LinkedCloneService.Nodes(document).FirstOrDefault(n => n.Id == id)
                        ?? (id == localSource.Id ? localSource : null), link.Transform, name: link.Name);
                    copy.DocumentTransform = projection.Transform(s) * AffineGeometry.EffectiveTransform(s);
                }
                else if (s is IGroupShape group and not DynamicArrayShape)
                {
                    copy = new GroupShape(group.Children.Select(Freeze), name: s.Name);
                    copy.VisualStyle.Opacity = s.VisualStyle.Opacity;
                }
                else
                {
                    copy = s.Clone();
                    var actual = s is LinkedCloneShape clone ? clone.Materialize() : s;
                    copy.DocumentTransform = projection.Transform(s) * AffineGeometry.EffectiveTransform(actual);
                }
                copy.IsVisible = projection.Visible(s);
                projection.Style(s,copy);
                return copy;
            }
            string label = v.Name;
            if (duplicate)
            {
                label += " (copie)";
                for (int n = 2; entries.Any(e => e.Name == label); n++) label = v.Name + $" (copie {n})";
            }
            ILayer? personal = null;
            var sources = duplicate ? owned : document.Layers.Where(l =>
                ArtworkLayerRoles.IncludesPaintLayer(document, project, l, v)).ToArray();
            foreach (var source in sources)
            {
                var layer = new Layer("Variante · " + label) { IsVisible = false };
                if (source == old) personal = layer;
                var raster = project.IsRasterLayer(source.Id);
                copied.Clear();
                foreach (var s in source.Shapes)
                    if (!raster && s is not LinkedCloneShape && LinkedCloneService.SupportsSource(s)
                        && GroupHierarchy.Nodes(s).All(n => projection.For(n) == null&&projection.Pose(n)==null))
                        copied.Add(s.Id, s.Clone());
                foreach (var s in source.Shapes)
                {
                    bool mask=project.Settings(source).Composition?.Mask==s.Id;
                    if (!mask&&!raster && ArtworkLayerRoles.ForShape(document, source, s) != ArtworkLayerRole.Decoration) continue;
                    var clone=copied.GetValueOrDefault(s.Id) ?? (raster||mask ? s.Clone() : Freeze(s));
                    layer.AddShape(clone);
                    foreach(var (from,to) in GroupHierarchy.Nodes(s).Zip(GroupHierarchy.Nodes(clone)))remap[from.Id]=to.Id;
                }
                remap[source.Id]=layer.Id;
                if (project.LayerSettings?.FirstOrDefault(x => x.Layer == source.Id) is { } config)
                    settings.Add(config with { Layer = layer.Id, Export = true });
                layers.Add(layer);
            }
            if (personal == null)
            {
                personal = new Layer("Variante · " + label) { IsVisible = false };
                layers.Add(personal);
            }
            var local = layers.Where(l => l != personal).Select(l => l.Id).ToArray();
            var next = v with { Name = label, VariantId = duplicate ? Guid.NewGuid() : v.VariantId,
                Detached = detach || v.Detached, Changes = detach ? null : v.Changes,
                Composition=v.Composition?.Remap(remap,detach),
                CustomLayer = personal.Id, LocalLayers = local.Length == 0 ? null : local };
            if (duplicate) entries.Add(next);
            else entries[index] = next;
        }
        else if (delete) entries.RemoveAt(index);
        else if (operation == "Réinitialiser")
            entries[index] = new(v.Name, "", "", "", "", "", VariantId: v.VariantId);
        else throw new ArgumentException(nameof(operation));

        Guid? Map(Guid? id)=>id is Guid key?remap.GetValueOrDefault(key,key):null;
        var newLayers=layers.Select(l=>l.Id).ToHashSet();
        var graphics=project.ObjectGraphics?.ToDictionary();
        if(graphics!=null)
            foreach(var (from,to) in remap)
                if(graphics.TryGetValue(from,out var stack))graphics[to]=stack;
        var updated = project with { Variants = entries.ToArray(),ObjectGraphics=graphics,
            LayerSettings = settings.Select(s=>newLayers.Contains(s.Layer)&&s.Composition is {} c?
                s with {Composition=c with {Mask=Map(c.Mask),Anchor=Map(c.Anchor),ClipLayer=Map(c.ClipLayer)}}:s).ToArray() };
        updated.Validate();
        document.History.Push(new LiveryEdit(operation + " · " + v.Name, () =>
        {
            foreach (var layer in retire) document.RemoveLayer(layer);
            foreach (var layer in layers) document.AddLayer(layer);
            document.Livery = updated;
        }, () =>
        {
            document.Livery = project;
            foreach (var layer in layers) document.RemoveLayer(layer);
            foreach (var item in removed)
            {
                document.AddLayer(item.Layer);
                document.MoveLayer(item.Layer, item.Index);
            }
            document.ActiveLayerId = previous;
        }));
        _selectionService.ReplaceSelection([]);
        RefreshAfterHistory();
    }
}
