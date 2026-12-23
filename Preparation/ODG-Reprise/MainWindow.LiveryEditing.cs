// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void OnLiveryLogos(object? sender, RoutedEventArgs e) => OpenPersonalLibrary();

    private async void OnLiveryPosition(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document
            || !IsLiveryPageAligned(document, project) || !CanEditSelection(ShapeEditingLocks.Position))
        {
            await ShowMessage("Position dans la texture", "Sélectionnez un objet déplaçable dans une livrée avec un guide UV aligné.");
            return;
        }
        var selection = _selectionService.GetSelectedShapes().ToArray();
        if (selection.Length == 0) return;
        var bounds = selection.Select(s => s.GetWorldBounds()).ToArray();
        var centerX = (bounds.Min(b => b.MinX) + bounds.Max(b => b.MaxX)) / 2;
        var centerY = (bounds.Min(b => b.MinY) + bounds.Max(b => b.MaxY)) / 2;
        var page = document.PageBounds;
        var (u, v) = project.CanvasToUv(page, centerX, centerY);
        var dialog = LiveryDialog("Position dans la texture", out var body);
        body.Children.Add(LiveryLabel("Position du centre de la sélection, mesurée en pixels depuis le coin supérieur gauche de la texture."));
        NumericUpDown Coordinate(double value, string caption)
        {
            var entry = new NumericUpDown { Value = (decimal)value, Minimum = -100_000, Maximum = 100_000, FormatString = "0.###" };
            body.Children.Add(new StackPanel { Children = { LiveryLabel(caption), entry } });
            return entry;
        }
        var x = Coordinate(u * project.Width, "X (px)");
        var y = Coordinate(v * project.Height, "Y (px)");
        body.Children.Add(LiveryButton("Déplacer", () => dialog.Close(true)));
        if (!await dialog.ShowDialog<bool>(this) || x.Value == null || y.Value == null) return;
        try
        {
            if (document.Livery != project || !_selectionService.GetSelectedShapes().SequenceEqual(selection)
                || !CanEditSelection(ShapeEditingLocks.Position)) return;
            var dx = page.MinX + (double)x.Value / project.Width * page.Width - centerX;
            var dy = page.MinY + (double)y.Value / project.Height * page.Height - centerY;
            MoveLiverySelection(selection, dx, dy, "Position dans la texture");
        }
        catch (Exception ex) { await ShowMessage("Position dans la texture", ex.Message); }
    }

    private void MoveLiverySelection(IShape[] selection, double dx, double dy, string name)
    {
        if (!CanTransformLinked(selection, ShapeEditingLocks.Position, explain: true)) return;
        selection = LinkedTransformRoots(selection);
        var before = ShapeStateCapture.CaptureMany(selection);
        AffineGeometry.ApplyWorld(selection, DocumentAffine.Translation(dx, dy));
        RecordShapeHistory(name, before, ShapeStateCapture.CaptureMany(selection), coalesce: false);
        _shapeProperties?.Refresh();
        UpdateSelectionUI();
        RedrawShapes();
    }

    private async void OnLiverySymmetry(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document || project.Zones.Length < 2)
        {
            await ShowMessage("Placement symétrique", "Définissez les deux zones de carrosserie dans le gabarit UV.");
            return;
        }
        var dialog = LiveryDialog("Placement entre zones symétriques", out var body);
        body.Children.Add(LiveryLabel("Associez deux zones dont les UV ont une correspondance linéaire vérifiée. "
            + "Le déplacement conserve l’orientation et la lisibilité de la décoration. "
            + "Sélectionnez un clone lié ou une copie pour conserver l’élément de départ."));
        var names = project.Zones.Select(z => z.Name).ToArray();
        var source = new ComboBox { ItemsSource = names, SelectedIndex = 0 };
        var target = new ComboBox { ItemsSource = names, SelectedIndex = 1 };
        var mirrorU = new CheckBox { Content = "Inverser U dans la zone d’arrivée" };
        var mirrorV = new CheckBox { Content = "Inverser V dans la zone d’arrivée" };
        var confirmed = new CheckBox { Content = "J’ai vérifié la correspondance des deux zones sur ce template." };
        body.Children.Add(LiveryLabel("Zone de départ"));
        body.Children.Add(source);
        body.Children.Add(LiveryLabel("Zone d’arrivée"));
        body.Children.Add(target);
        body.Children.Add(mirrorU);
        body.Children.Add(mirrorV);
        body.Children.Add(confirmed);
        var error = LiveryLabel("");
        body.Children.Add(error);
        var refreshing = false;
        bool Matches(LiverySymmetry pair) => (pair.Source == source.SelectedItem as string && pair.Target == target.SelectedItem as string)
            || (pair.Target == source.SelectedItem as string && pair.Source == target.SelectedItem as string);
        void Refresh()
        {
            refreshing = true;
            var pair = project.Symmetries?.FirstOrDefault(Matches);
            mirrorU.IsChecked = pair?.MirrorU == true;
            mirrorV.IsChecked = pair?.MirrorV == true;
            confirmed.IsChecked = pair != null;
            refreshing = false;
        }
        source.SelectionChanged += (_, _) => Refresh();
        target.SelectionChanged += (_, _) => Refresh();
        mirrorU.IsCheckedChanged += (_, _) => { if (!refreshing) confirmed.IsChecked = false; };
        mirrorV.IsCheckedChanged += (_, _) => { if (!refreshing) confirmed.IsChecked = false; };
        Refresh();
        var actions = LiveryRow(LiveryButton("Enregistrer la correspondance", () => Apply(move: false)),
            LiveryButton("Placer la sélection", () => Apply(move: true)));
        body.Children.Add(actions);
#if ODL_STUDIO_3D
        LiveryPreviewControl? preview = null;
        Grid? previewHost = null;
        if (Studio3dEnabled && _liveryMesh is { HasActiveUvs: true } mesh && _liveryMeshDocument == document.OdlId
            && mesh.Sha256 == project.Model?.Sha256)
        {
            void InvalidatePreview() { if (previewHost != null) previewHost.IsVisible = false; }
            source.SelectionChanged += (_, _) => InvalidatePreview();
            target.SelectionChanged += (_, _) => InvalidatePreview();
            mirrorU.IsCheckedChanged += (_, _) => InvalidatePreview();
            mirrorV.IsCheckedChanged += (_, _) => InvalidatePreview();
            actions.Children.Add(LiveryButton("Prévisualiser en 3D", () =>
            {
                try
                {
                    if (document.Livery != project || !IsLiveryPageAligned(document, project) || !CanEditSelection(ShapeEditingLocks.Position))
                        throw new InvalidOperationException("Sélectionnez un objet déplaçable sur le gabarit UV.");
                    var (pair, from, to) = ReadPair(requireConfirmed: false);
                    var shapes = _selectionService.GetSelectedShapes().ToArray();
                    var (dx, dy) = Displacement(shapes, pair, from, to);
                    var moved = shapes.SelectMany(GroupHierarchy.RenderLeaves).ToHashSet();
                    var delta = DocumentAffine.Translation(dx, dy);
                    var (w, h) = (project.Width, project.Height);
                    var layers = shapes.Select(shape => DocumentHierarchyLocator.Find(document, shape)?.Layer.Id).ToHashSet();
                    var variant = project.Variants.FirstOrDefault(value => value.CustomLayer is { } id && layers.Contains(id));
                    var overlay = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
                    var pixels = CaptureLiveryPaint(document, project, overlay, w, h, variant,
                        preserveAlpha: StudioModelPreservesAlpha(mesh, project), applyUvPadding: false,
                        previewArea: new PixelRect(0, 0, w, h), previewTransform: shape => moved.Contains(shape) ? delta : null);
                    if (preview == null)
                    {
                        var other = mesh.Source is { } model ? CaptureOtherStudioAtlases(document, model) : [];
                        preview = new LiveryPreviewControl(mesh, project.Zones, showroom: true);
                        preview.RenderError += reason => error.Text = reason;
                        previewHost = CreateWorkshopOperationPreview(preview);
                        previewHost.Height = 320;
                        preview.SetOtherAtlases(other);
                        body.Children.Add(previewHost);
                    }
                    error.Text = "";
                    preview.SetTexture(pixels, w, h);
                    previewHost!.IsVisible = true;
                }
                catch (Exception ex) { InvalidatePreview(); error.Text = ex.Message; }
            }));
        }

#endif
        (LiverySymmetry Pair, LiveryZone From, LiveryZone To) ReadPair(bool requireConfirmed)
        {
            if (source.SelectedIndex < 0 || target.SelectedIndex < 0 || source.SelectedIndex == target.SelectedIndex
                || requireConfirmed && confirmed.IsChecked != true)
                throw new InvalidOperationException(requireConfirmed
                    ? "Choisissez deux zones différentes et confirmez leur correspondance UV."
                    : "Choisissez deux zones différentes pour l’aperçu.");
            var from = project.Zones[source.SelectedIndex];
            var to = project.Zones[target.SelectedIndex];
            return (new(from.Name, to.Name, mirrorU.IsChecked == true, mirrorV.IsChecked == true), from, to);
        }

        (double Dx, double Dy) Displacement(IShape[] shapes, LiverySymmetry pair, LiveryZone from, LiveryZone to)
        {
            var bounds = shapes.Select(s => s.GetWorldBounds()).ToArray();
            var page = document.PageBounds;
            var (u, v) = project.CanvasToUv(page, (bounds.Min(b => b.MinX) + bounds.Max(b => b.MaxX)) / 2,
                (bounds.Min(b => b.MinY) + bounds.Max(b => b.MaxY)) / 2);
            var (x, y) = pair.Map(from, to, u, v);
            return ((x - u) * page.Width, (y - v) * page.Height);
        }
        void Apply(bool move)
        {
            try
            {
                var (pair, from, to) = ReadPair(requireConfirmed: true);
                if (move)
                {
                    if (!IsLiveryPageAligned(document, project) || !CanEditSelection(ShapeEditingLocks.Position))
                        throw new InvalidOperationException("Sélectionnez un objet déplaçable sur le gabarit UV.");
                    var shapes = _selectionService.GetSelectedShapes().ToArray();
                    var (dx, dy) = Displacement(shapes, pair, from, to);
                    MoveLiverySelection(shapes, dx, dy, "Placement symétrique");
                }
                else
                {
                    var pairs = (project.Symmetries ?? []).Where(p => !Matches(p)).Append(pair).ToArray();
                    if (!(project.Symmetries ?? []).SequenceEqual(pairs))
                        UpdateLiveryMetadata(document, project with { Symmetries = pairs }, "Correspondance symétrique UV");
                }
                dialog.Close();
            }
            catch (Exception ex) { error.Text = ex.Message; }
        }
        try { await dialog.ShowDialog(this); }
        finally
        {
#if ODL_STUDIO_3D
            preview?.Dispose();
#endif
        }
    }

    private async void OnLiveryZones(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document)
        {
            await ShowMessage("Zones UV", "Ouvrez ou créez une livrée avec un gabarit UV.");
            return;
        }
        var dialog = LiveryDialog("Zones de carrosserie", out var body);
        body.Children.Add(LiveryLabel("Coordonnées UV normalisées depuis le coin supérieur gauche. "
            + "Une zone protégée exige un rectangle opaque dans le PNG de protection. "
            + "Modifier ou supprimer une zone réinitialise ses correspondances symétriques."));
        var zones = project.Zones.ToList();
        var list = new ComboBox();
        body.Children.Add(list);
        var name = LiveryField(body, "Nom de la zone", "");
        var surface = LiveryField(body, "Surface OBJ", "");
        var fields = new[] { "U", "V", "Largeur", "Hauteur" }.Select(label =>
        {
            var number = new NumericUpDown { Minimum = 0, Maximum = 1, Increment = .01m, FormatString = "0.######", Width = 125 };
            return (Control: new StackPanel { Children = { LiveryLabel(label), number } }, Number: number);
        }).ToArray();
        body.Children.Add(LiveryRow(fields.Select(f => (Control)f.Control).ToArray()));
        var protect = new CheckBox { Content = "Zone protégée" };
        body.Children.Add(protect);
        var message = LiveryLabel("");
        body.Children.Add(message);
        void Refresh(int selected)
        {
            list.ItemsSource = new[] { "Nouvelle zone" }.Concat(zones.Select(z => z.Name)).ToArray();
            list.SelectedIndex = selected;
        }
        list.SelectionChanged += (_, _) =>
        {
            var zone = list.SelectedIndex > 0 ? zones[list.SelectedIndex - 1] : new LiveryZone("", 0, 0, .2, .2, false);
            name.Text = zone.Name;
            surface.Text = zone.Surface ?? "";
            fields[0].Number.Value = (decimal)zone.U;
            fields[1].Number.Value = (decimal)zone.V;
            fields[2].Number.Value = (decimal)zone.Width;
            fields[3].Number.Value = (decimal)zone.Height;
            protect.IsChecked = zone.Protected;
        };
        body.Children.Add(LiveryRow(
            LiveryButton("Enregistrer la zone", () =>
            {
                var index = list.SelectedIndex - 1;
                var values = fields.Select(f => (double)(f.Number.Value ?? 0)).ToArray();
                var zone = new LiveryZone(name.Text?.Trim() ?? "", values[0], values[1], values[2], values[3],
                    protect.IsChecked == true, string.IsNullOrWhiteSpace(surface.Text) ? null : surface.Text.Trim());
                if (zone.Name.Length == 0 || zones.Where((_, i) => i != index).Any(z => z.Name == zone.Name)
                    || zone.Width <= 0 || zone.Height <= 0
                    || zone.U + zone.Width > 1 || zone.V + zone.Height > 1 || (index < 0 && zones.Count >= 256))
                {
                    message.Text = "Renseignez un nom unique et un rectangle à l’intérieur de la texture.";
                    return;
                }
                if (index < 0) { zones.Add(zone); index = zones.Count - 1; }
                else zones[index] = zone;
                message.Text = "";
                Refresh(index + 1);
            }),
            LiveryButton("Supprimer la zone", () =>
            {
                if (list.SelectedIndex <= 0) return;
                zones.RemoveAt(list.SelectedIndex - 1);
                Refresh(0);
            }),
            LiveryButton("Voir dans l’éditeur", () => dialog.Close((true, list.SelectedIndex > 0 ? zones[list.SelectedIndex - 1] : null))),
            LiveryButton("Appliquer au projet", () => dialog.Close((true, (LiveryZone?)null)))));
        Refresh(0);
        var result = await dialog.ShowDialog<(bool Accepted, LiveryZone? Focus)>(this);
        if (!result.Accepted) return;
        if (!project.Zones.SequenceEqual(zones))
        {
            var retained = project.Zones.Intersect(zones).Select(z => z.Name).ToHashSet(StringComparer.Ordinal);
            var pairs = project.Symmetries?.Where(p => retained.Contains(p.Source) && retained.Contains(p.Target)).ToArray();
            UpdateLiveryMetadata(document, project with { Zones = zones.ToArray(), Symmetries = pairs }, "Zones de carrosserie");
        }
        if (result.Focus is { } focus) FitLiveryZone(document, focus);
    }

    private void FitLiveryZone(Document document, LiveryZone zone)
    {
        var p = document.PageBounds;
        CanvasViewport.FitWorldBounds(new(p.MinX + zone.U * p.Width, p.MinY + zone.V * p.Height,
            p.MinX + (zone.U + zone.Width) * p.Width, p.MinY + (zone.V + zone.Height) * p.Height));
    }

    private Avalonia.Media.Imaging.Bitmap VariantThumbnail(Document document,LiveryProject project,LiveryVariant? item)
    {
        double scale=400d/Math.Max(project.Width,project.Height);
        int w=Math.Max(1,(int)Math.Round(project.Width*scale)),h=Math.Max(1,(int)Math.Round(project.Height*scale));
        var pixels=CaptureLiveryPaint(document,project,null,w,h,item,applyUvPadding:false);
        using var buffer=new System.IO.MemoryStream(LiveryTextures.EncodePng(w,h,pixels));
        return new(buffer);
    }

    private async void OnLiveryVariants(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document) return;
        var dialog = LiveryDialog("Variantes d’équipe", out _);
        dialog.Width = 1080;
        dialog.Height = 730;
        dialog.MinWidth = 520;
        dialog.MinHeight = 420;
        var shell = new Grid { Margin = new Thickness(14), ColumnDefinitions = new("2*,7*"),
            RowDefinitions = new("Auto,*,Auto"), ColumnSpacing = 16, RowSpacing = 8 };
        dialog.Content = shell;
        var rail = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8 };
        Grid.SetRow(rail,1);
        shell.Children.Add(rail);
        var heading = LiveryLabel("ÉQUIPE");
        heading.FontWeight = Avalonia.Media.FontWeight.Bold;
        rail.Children.Add(heading);
        var list = new ListBox { Name = "TeamDrivers" };
        Grid.SetRow(list, 1);
        rail.Children.Add(list);
        var actions = new WrapPanel();
        Grid.SetColumnSpan(actions,2);
        shell.Children.Add(actions);
        var details = new StackPanel { Spacing = 9 };
        var right = new ScrollViewer { Content = details };
        Grid.SetColumn(right, 1);
        Grid.SetRow(right,1);
        shell.Children.Add(right);
        var footer = new StackPanel { Spacing = 5 };
        Grid.SetRow(footer, 2);
        Grid.SetColumnSpan(footer, 2);
        shell.Children.Add(footer);
        var warning = LiveryLabel("");
        footer.Children.Add(warning);
        var variants = project.Variants.Select(v => v.VariantId == null ? v with { VariantId = Guid.NewGuid() } : v).ToList();
        var rows = new System.Collections.ObjectModel.ObservableCollection<string> { "Livrée maître" };
        string Label(LiveryVariant v) => (v.Number.Length == 0 ? "" : v.Number + "  ·  ") + (v.Driver==""?v.Name:v.Driver)+"\n"+(v.Detached?"Indépendante":"Liée")+" · "+v.Country;
        foreach (var v in variants) rows.Add(Label(v));
        list.ItemsSource = rows;
        list.ItemTemplate=new Avalonia.Controls.Templates.FuncDataTemplate<string>((label,_)=>{
            var entry=variants.FirstOrDefault(v=>Label(v)==label);
            var caption=LiveryLabel(label);
            caption.TextWrapping=Avalonia.Media.TextWrapping.Wrap;
            if(entry==null)return caption;
            Grid.SetColumn(caption,1);
            return new Grid{ColumnDefinitions=new("Auto,*"),ColumnSpacing=7,
                Children={DriverFlag(CrewIdentity.From(entry).Members[0],24),caption}};
        });
        int Index() => list.SelectedIndex - 1;
        var title = LiveryLabel("");
        title.FontSize = 19;
        title.FontWeight = Avalonia.Media.FontWeight.Bold;
        var identity = new WrapPanel();
        TextBox Entry(string key, string caption)
        {
            var box = new StackPanel { Width = 218, Margin = new Thickness(0,0,8,4) };
            identity.Children.Add(box);
            var field = LiveryField(box, caption, "");
            field.Name = key;
            return field;
        }
        var name = Entry("TeamName", "Variante");
        var driver = new TextBox();
        var number = new TextBox{Name="TeamNumber",MaxLength=256};
        var country = new TextBox();
        var sponsor = Entry("TeamSponsor", "Sponsor");
        var category = Entry("TeamCategory", "Catégorie");
        var edit = new StackPanel { Spacing = 7 };
        bool loading = false;
        int current = -1;
        Func<bool> commit = () => true;
        var personal = LiveryButton("Objets propres dans l’atelier", () => Finish(Index(), true));
        var reset = LiveryButton("Réinitialiser…", () => Manage("Réinitialiser"));
        var unlink = LiveryButton("Dissocier…", () => Manage("Dissocier"));
        var tools = LiveryRow(personal, reset, unlink);
        var compareAction=LiveryButton("Comparer…",async ()=>
        {
            Store();
            if(current<0||!Valid())return;
            await Compare(variants[current],variants.ToArray(),false);
        });
        async System.Threading.Tasks.Task Compare(LiveryVariant selected,LiveryVariant[] options,bool batch)
        {
            var compare=LiveryDialog("Comparaison des variantes",out var panel);
            compare.Width=910;
            var choice=new ListBox{ItemsSource=options.Select(Label).Prepend("Livrée maître").ToArray(),SelectedIndex=batch?2:0,MaxHeight=108};
            var first=new Image{Width=390,Height=360};
            var second=new Image{Width=390,Height=360};
            var label=LiveryLabel("");
            string Summary(LiveryVariant? v)
            {
                var set=v?.Composition is {} c?c.Finishes:document.Finishes;
                return (v?.Name??"Livrée maître")+" · "+(set==null?"Finition héritée":
                    string.Join(", ",set.Values.Values.Select(m=>m.Title).Distinct()));
            }
            var mode=LiveryLabel("Aperçu 2D hors jeu");
            int revision=0;
            async void Refresh()
            {
                if(choice.SelectedIndex<0)return;
                int request=++revision;
                var other=choice.SelectedIndex==0?null:options[choice.SelectedIndex-1];
                var previous=second.Source as IDisposable;second.Source=null;previous?.Dispose();
                try
                {
                    (first.Source as IDisposable)?.Dispose();
                    first.Source=VariantThumbnail(document,project,selected);
                    second.Source=VariantThumbnail(document,project,other);
                    mode.Text="Aperçu 2D hors jeu";
                    label.Text=Summary(selected)+"   /   "+Summary(other);
#if ODL_STUDIO_PRODUCT
                    if(_studio007 is { Ready:true,Shown:true } pane && pane.Doc==document && project.Model?.UvConfirmed==true)
                    {
                        try
                        {
                            var left=await pane.TeamImage(selected);
                            if(request!=revision)return;
                            var right=await pane.TeamImage(other);
                            if(request!=revision)return;
                            using var a=new System.IO.MemoryStream(left);
                            using var b=new System.IO.MemoryStream(right);
                            (first.Source as IDisposable)?.Dispose();(second.Source as IDisposable)?.Dispose();
                            first.Source=new Avalonia.Media.Imaging.Bitmap(a);
                            second.Source=new Avalonia.Media.Imaging.Bitmap(b);
                            mode.Text="Studio 3D · couleurs sous l’éclairage actif · hors jeu";
                        }
                        catch(Exception){if(request==revision)mode.Text="Aperçu 2D hors jeu · Studio indisponible";}
                    }
#endif
                }
                catch(Exception error){label.Text=error.Message;}
            }
            try
            {
                panel.Children.Add(LiveryRow(mode,LiveryLabel(selected.Number+" "+selected.Driver+" à gauche. Comparer avec")));
                panel.Children.Add(choice);panel.Children.Add(LiveryRow(first,second));panel.Children.Add(label);
                panel.Children.Add(LiveryButton("Fermer",compare.Close));
                choice.SelectionChanged+=(_,_)=>Refresh();
                Refresh();await compare.ShowDialog(dialog);
            }
            catch(Exception error){warning.Text=error.Message;}
            finally{revision++;(first.Source as IDisposable)?.Dispose();(second.Source as IDisposable)?.Dispose();}
        }
        HashSet<Guid>? production=null;
        var produce=LiveryButton("Produire une écurie…",()=>
        {
            Store();
            if(!Valid())return;
            ShowProduction(dialog,document,project,variants,(v,set)=>Compare(v,set,true),selected=>
            {
                production=selected;
                dialog.Close((true,selected==null?-1:-3,false));
            },()=>dialog.Content=shell);
        });
        var duplicate = LiveryButton("Dupliquer", () => Manage("Dupliquer"));
        var delete = LiveryButton("Supprimer…", () => Manage("Supprimer"));
        var add = LiveryButton("+ Variante", () =>
        {
            if (!Valid()) return;
            var n = variants.Count + 1;
            while (variants.Any(v => v.Name == "Pilote " + n)) n++;
            var item = new LiveryVariant("Pilote " + n, "Pilote "+n, "", "", "", "", VariantId: Guid.NewGuid());
            variants.Add(item);
            rows.Add(Label(item));
            list.SelectedIndex = variants.Count;
            right.Offset=default;
        });
        var export = LiveryButton("Exporter la sélection…", () => Finish(-3));
        var objects = VariantObjects(document, project).ToArray();
        var csv=LiveryButton("CSV…",()=>
        {
            Store();
            if(!Valid())return;
            ProjectCsv(dialog,warning,variants,updated=>
            {
                loading=true;
                current=-1;
                commit=()=>true;
                variants.Clear();
                variants.AddRange(updated);
                rows.Clear();
                rows.Add("Livrée maître");
                foreach(var entry in variants)rows.Add(Label(entry));
                list.SelectedIndex=0;
                loading=false;
                Display();
                warning.Text="Variantes préparées. Choisissez Appliquer au projet pour valider.";
            });
        });
        void ChooseLibrary()
        {
            Store();
            if(!commit())return;
            var index=current;
            var original=index>=0?variants[index]:null;
            var crew=original==null?null:CrewIdentity.From(original);
            void Apply(CrewIdentity next,LiveryVariant? car=null)
            {
                var pilot=next.Members[0];
                var value=original??new LiveryVariant(car?.Name??pilot.Display,"","","","","",VariantId:Guid.NewGuid());
                value=value with{Crew=next,Driver=pilot.Display,Country=pilot.Country,
                    Number=car?.Number??value.Number,Sponsor=car?.Sponsor??value.Sponsor,Category=car?.Category??value.Category};
                loading=true;
                if(index<0)
                {
                    var title=value.Name;
                    int n=2;
                    while(variants.Any(x=>x.Name.Equals(value.Name,StringComparison.OrdinalIgnoreCase)))value=value with{Name=title+" "+n++};
                    variants.Add(value);
                    rows.Add(Label(value));
                    list.SelectedIndex=variants.Count;
                }
                else {variants[index]=value;rows[index+1]=Label(value);list.SelectedIndex=index+1;}
                current=-1;
                commit=()=>true;
                loading=false;
                Display();
                warning.Text="Identité préparée. Choisissez Appliquer au projet pour valider.";
            }
            OpenCrewBook(dialog,useDriver:m=>Apply(crew==null?new(CrewMode.Solo,[m]):crew with{Members=crew.Members.Skip(1).Prepend(m).ToArray()}),
                useTeam:crew==null?null:t=>Apply(crew with{Team=t}),useCar:v=>Apply(v.Crew!,v),
                draft:()=>project with{Variants=variants.ToArray()});
        }
        var library=CrewButton("Pilotes et équipes",ChooseLibrary);
        foreach (var button in new[] { produce, add, duplicate, delete,compareAction,export,csv,library })
        {
            button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            button.Margin=new Thickness(0,0,8,0);
            actions.Children.Add(button);
        }
        var workshop = LiveryButton("Éditer dans l’atelier UV", () => Finish(Index()));
        workshop.Classes.Add("accent");
        footer.Children.Add(LiveryRow(workshop, LiveryButton("Appliquer au projet", () => Finish(-1, false, true)),
            LiveryButton("Annuler", () => dialog.Close())));
        bool Valid()
        {
            if (!commit()) return false;
            if(variants.Any(v=>v.Crew?.Valid==false)){warning.Text="Vérifiez les noms des membres de chaque équipage.";return false;}
            if (variants.Any(v => string.IsNullOrWhiteSpace(v.Name)) ||
                variants.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            {
                warning.Text = "Chaque variante doit avoir un nom unique.";
                return false;
            }
            return true;
        }
        void Finish(int index, bool own = false, bool apply = false)
        {
            Store();
            if (Valid()) dialog.Close((true, apply ? -1 : index == -1 ? -2 : index, own));
        }
        void Store()
        {
            if (loading || current < 0) return;
            variants[current] = variants[current] with { Name = name.Text?.Trim() ?? "", Driver = driver.Text ?? "",
                Number = number.Text ?? "", Country = country.Text ?? "", Sponsor = sponsor.Text ?? "", Category = category.Text ?? "" };
            var label = Label(variants[current]);
            if (rows[current+1] != label || variants[current].Crew?.Members[0].Custom!=null)
            {
                loading = true;
                var selected = list.SelectedIndex;
                rows[current+1] = label;
                list.SelectedIndex = selected;
                loading = false;
            }
        }
        foreach (var box in new[] { name, driver, number, country, sponsor, category })
            box.TextChanged += (_, _) => Store();
        async void Manage(string operation)
        {
            Store();
            if (current < 0 || !Valid()) return;
            var index = current;
            if (operation != "Dupliquer" && !await ConfirmVariantAction(dialog, operation, variants[index].Name)) return;
            if (!ReferenceEquals(document.Livery, project)) return;
            try
            {
                ChangeVariant(document, project, variants, index, operation);
                dialog.Close();
                if (_artworkView == ArtworkView.Variant) ShowPilotCanvas();
                UpdateTeamContext();
            }
            catch (Exception ex) { warning.Text = ex.Message; }
        }
        void Display()
        {
            if (loading || list.SelectedIndex < 0) return;
            Store();
            if (!commit())
            {
                loading = true;
                list.SelectedIndex = current+1;
                loading = false;
                return;
            }
            loading = true;
            current = Index();
            var index = current;
            warning.Text = "";
            details.Children.Clear();
            edit.Children.Clear();
            details.Children.Add(title);
            compareAction.IsEnabled = duplicate.IsEnabled = delete.IsEnabled = index >= 0;
            export.IsEnabled = variants.Count > 0;
            var v = index >= 0 ? variants[index] : null;
            title.Text = v == null ? "Livrée maître" : v.Detached ? "Variante dissociée" : "Variante liée au maître";
            if (v != null)
            {
                (name.Text, driver.Text, number.Text, country.Text, sponsor.Text, category.Text) =
                    (v.Name, v.Driver, v.Number, v.Country, v.Sponsor, v.Category);
                number=new TextBox{Name="TeamNumber",Text=v.Number,MaxLength=256};
                number.TextChanged+=(_,_)=>Store();
                details.Children.Add(CrewEditor(dialog,v,number,sponsor,category,next=>{
                    if(current!=index)return;
                    variants[index]=variants[index] with{Crew=next};
                    driver.Text=next.Members[0].Display;
                    country.Text=next.Members[0].Country;
                    Store();
                },warning));
                details.Children.Add(identity);
                details.Children.Add(LiveryRow(LiveryButton("Mémoriser l’apparence actuelle",()=>
                {
                    if(!commit())return;
                    variants[index]=variants[index] with {Composition=VariantComposition.Capture(document,project,variants[index])};
                    Display();
                }),LiveryButton("Suivre l’apparence du maître",()=>
                {
                    if(!commit())return;
                    variants[index]=variants[index] with {Composition=null};Display();
                })));
                details.Children.Add(LiveryLabel(v.Composition==null?"Apparence héritée":
                    $"Apparence mémorisée · {v.Composition.Layers.Length} calques, positions, couleurs, effets et finitions"));
                if(v.Composition!=null)details.Children.Add(LiveryButton("Restaurer cette vue dans l’atelier",()=>Finish(index)));
                unlink.IsEnabled = !v.Detached;
                details.Children.Add(tools);
            }
            else details.Children.Add(LiveryLabel("Les objets communs se propagent aux pilotes liés. Variables de texte disponibles\n{pilote}   {numero}   {pays}   {sponsor}   {categorie}"));
            details.Children.Add(edit);
            commit = ShowVariantProperties(edit, document, objects, v, warning,
                updated => variants[index] = updated with { Crew=variants[index].Crew, Composition=variants[index].Composition,Name = variants[index].Name, Driver = variants[index].Driver,
                    Number = variants[index].Number, Country = variants[index].Country, Sponsor = variants[index].Sponsor,
                    Category = variants[index].Category });
            right.Offset = default;
            loading = false;
        }
        list.SelectionChanged += (_, _) => Display();
        identity.SizeChanged += (_, _) =>
        {
            double width = identity.Bounds.Width;
            if (width <= 0) return;
            foreach (var field in identity.Children) field.Width = Math.Max(90, Math.Floor(width / (width < 560 ? 2 : 3)) - 9);
        };
        dialog.SizeChanged += (_, _) => shell.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(dialog.Bounds.Width * .22, 142, 240));
        list.SelectedIndex = 1 + Array.FindIndex(variants.ToArray(), v => v.Owns(document.ActiveLayerId));
        var (accepted, focus, own) = await dialog.ShowDialog<(bool Accepted, int Focus, bool Own)>(this);
        if (!accepted || !ReferenceEquals(document.Livery, project)) return;
        if (focus is -3 or -1)
        {
            if (!project.Variants.SequenceEqual(variants))
                UpdateLiveryMetadata(document, project with { Variants = variants.ToArray() }, "Variantes d’équipe");
            UpdateTeamContext();
            if (focus == -3) await ExportLiveryVariants(document, document.Livery!, document.Livery!, LiveryGames.Get(document.Livery!), null, null,production);
            if (_artworkView == ArtworkView.Variant) ShowPilotCanvas();
        }
        else
        {
            FocusLiveryVariant(document, project, variants, focus);
            if (focus >= 0 && !own)
            {
                if (_artworkView == ArtworkView.Variant) ShowPilotCanvas();
                else SetArtworkView(ArtworkView.Variant);
            }
            else SetArtworkView(ArtworkView.Creation);
            UpdateTeamContext();
        }
    }

    private void FocusLiveryVariant(Document document, LiveryProject project, List<LiveryVariant> variants, int index)
    {
        var variant = index >= 0 ? variants[index] : null;
        var target = variant == null ? null : document.Layers.FirstOrDefault(layer => layer.Id == variant.CustomLayer);
        Layer? newLayer = variant != null && target == null
            ? new Layer("Variante · " + variant.Name, id: variant.CustomLayer) : null;
        if (newLayer != null)
        {
            target = newLayer;
            variants[index] = variant! with { CustomLayer = newLayer.Id };
        }
        var updated = project with { Variants = variants.ToArray() };
        updated.Validate();
        var previousActive = document.ActiveLayerId;
        var scoped = document.Layers.Where(layer => project.IsVariantLayer(layer.Id) || updated.IsVariantLayer(layer.Id))
            .Select(layer => (Layer: layer, Visible: layer.IsVisible)).ToArray();
        document.History.Push(new LiveryEdit("Calques de variantes", () =>
        {
            if (newLayer != null) document.AddLayer(newLayer);
            document.Livery = updated;
            foreach (var (layer, _) in scoped) layer.IsVisible = ReferenceEquals(layer, target) || variants.ElementAtOrDefault(index)?.Owns(layer.Id) == true;
            var active = target ?? document.Layers.FirstOrDefault(layer =>
                layer.IsVisible && !layer.IsLocked && !updated.IsTechnical(layer.Id) && !updated.IsVariantLayer(layer.Id));
            if (active != null) document.ActiveLayerId = active.Id;
        }, () =>
        {
            document.Livery = project;
            foreach (var (layer, visible) in scoped) layer.IsVisible = visible;
            if (newLayer != null) document.RemoveLayer(newLayer);
            document.ActiveLayerId = previousActive;
        }));
        _selectionService.ReplaceSelection([]);
        RefreshAfterHistory();
    }
}
