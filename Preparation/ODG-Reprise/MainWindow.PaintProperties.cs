// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Point = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private enum PaintMaskTool { None, Polygon, Brush, Eraser }

    private Document? _paintPropertiesDocument;
    private CompactColorPickerControl? _paintColor;
    private OpacityControl? _paintOpacity;
    private TextBlock? _paintStatus;
    private TextBlock? _paintError;
    private StackPanel? _paintMaskOptions;
    private Button? _paintVisibility;
    private Button? _paintLock;
    private Button? _paintConfirmation;
    private Button? _duplicatePaint;
    private ComboBox? _paintCopies;
    private Control? _paintCopiesRow;
    private StackPanel? _paintFinishes;
    private NumericUpDown? _paintRoughness;
    private NumericUpDown? _paintMetallic;
    private Control? _paintEditingTools;
    private bool _synchronizingPaintProperties;
    private PaintMask? _paintDraft;
    private Bitmap? _paintDraftPreview;
    private PaintMaskTool _paintMaskTool;
    private readonly List<Point> _paintPoints = [];
    private IPointer? _paintMaskPointer;
    private bool _subtractPaintPolygon;
    private bool _paintEyedropper;
    private WrapPanel? _paintFavorites;
    private const int MaxPaintFavorites = 12;
    private static string PaintFavoritesFile => Path.Combine(CandidatePaths.DataDirectory, "OpenDarkLivery.Candidate", "paint-favorites.txt");
    private ContentControl PaintPropertiesHost => ShapePropertiesView.FindControl<ContentControl>("PaintPropertiesHost")!;

    private void OpenPaintProperties()
    {
        if (_viewModel?.Document is not Document { Livery: not null } document || IsFinalArtworkPreview) return;
        _paintPropertiesDocument = document;
        if (PaintPropertiesHost.Content == null)
        {
            PaintPropertiesHost.Content = BuildPaintProperties();
            _synchronizingPaintProperties = true;
            _paintColor!.ColorHex = document.Livery!.Paint?.Color ?? document.Livery.BaseColor;
            _synchronizingPaintProperties = false;
        }
        RefreshBasePaintPanel(document);
        PaintPropertiesHost.BringIntoView();
    }

    private void CreateStudioBasePaint()
    {
        if (_viewModel?.Document is not Document { Livery: { Paint: null } project } document) return;
        ShowStudioCreation();
        OpenPaintProperties();
        ChangePaintColor(VectorColor.Parse(project.BaseColor));
    }

    private Control BuildPaintProperties()
    {
        _paintColor = new CompactColorPickerControl();
        _paintColor.UseBodyPaintFields();
        _paintColor.UseEditor(async () =>
        {
            var owner = _paintPropertiesDocument;
            if (owner == null || !VectorColor.TryParse(_paintColor.ColorHex, out var initial)) return;
            var layer = owner.Layers.FirstOrDefault(l => l.Id == owner.Livery?.Paint?.Layer);
            var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
            timer.Tick += (_, _) => { timer.Stop(); RefreshColorDraft(owner); };
            void Preview(VectorColor color)
            {
                if (layer == null || owner != _paintPropertiesDocument) return;
                _fillDraft = new(layer, null, color);
                if (!timer.IsEnabled) timer.Start();
            }
            try
            {
                if (await ChooseColor("Couleur de base", initial, Preview, true) is {} selected &&
                    owner == _paintPropertiesDocument && selected != initial)
                    _paintColor.ColorHex = selected.ToHex();
            }
            finally
            {
                timer.Stop();
                if (_fillDraft != null) { _fillDraft = null; RefreshColorDraft(owner); }
            }
        });
        _paintColor.SetCaption("Couleur de base");
        _paintColor.PropertyChanged += (_, change) =>
        {
            if (change.Property != CompactColorPickerControl.ColorHexProperty || _synchronizingPaintProperties) return;
            if (!VectorColor.TryParse(_paintColor.ColorHex, out var color) || color.A != 255)
            {
                _paintError!.Text = "Choisissez une couleur opaque. Réglez sa transparence avec Opacité.";
                return;
            }
            ChangePaintColor(color);
        };
        var palette = new WrapPanel();
        foreach (var (name, hex) in new[] { ("Blanc", "#FFFFFF"), ("Noir", "#18181B"), ("Rouge", "#E03242"),
            ("Bleu", "#215AE6"), ("Jaune", "#F1CA38"), ("Vert", "#137A58"), ("Orange", "#F47724") })
        {
            var swatch = new Button { Margin = new(0, 0, 4, 4), Padding = new(4), Content = new Border
                { Width = 18, Height = 18, CornerRadius = new(3), Background = new SolidColorBrush(Color.Parse(hex)) } };
            AutomationProperties.SetName(swatch, name);
            ToolTip.SetTip(swatch, name);
            swatch.Click += (_, _) => _paintColor.ColorHex = hex;
            palette.Children.Add(swatch);
        }
        _paintOpacity = new OpacityControl { BeginEdit = BeginPaintOpacity };
        _paintOpacity.SetCaption("Opacité de la peinture");
        _paintVisibility = WorkshopButton("Masquer", () => ChangePaintLayerFlag(false));
        _paintLock = WorkshopButton("Verrouiller", () => ChangePaintLayerFlag(true));
        _duplicatePaint = WorkshopButton("Dupliquer", () => DuplicatePaintLayer());
        _paintCopies = new ComboBox { PlaceholderText = "Choisir une autre version" };
        AutomationProperties.SetName(_paintCopies, "Autres versions de la peinture");
        _paintCopiesRow = LiveryRow(_paintCopies, WorkshopButton("Activer", ActivatePaintCopy));
        var pipette = WorkshopButton("Pipette", () =>
        {
            StartColorTool(ColorTool.Eyedropper);
            _paintEyedropper = _colorTool == ColorTool.Eyedropper;
        });
        _paintFavorites = new WrapPanel();
        var favorites = WorkshopButton("Épingler / retirer la couleur", TogglePaintFavorite);
        RefreshPaintFavorites();
        _paintEditingTools = new StackPanel { Spacing = 6, Children = { palette, _paintColor, pipette,
            WorkshopSecondary("Couleurs favorites"), _paintFavorites, favorites,
            WorkshopSecondary("Opacité (%)"), _paintOpacity } };
        _paintStatus = WorkshopSecondary("");
        _paintError = WorkshopSecondary("");
        _paintConfirmation = WorkshopButton("Valider le masque", ConfirmPaintMask);
        _paintMaskOptions = new StackPanel { Spacing = 5, Children =
        {
            WorkshopButton("Importer un masque PNG", () => _ = LoadPaintMaskAsync()),
            WorkshopButton("Polygone · ajouter", () => StartPaintMaskTool(PaintMaskTool.Polygon)),
            WorkshopButton("Polygone · soustraire", () => StartPaintMaskTool(PaintMaskTool.Polygon, true)),
            WorkshopButton("Pinceau de masque", () => StartPaintMaskTool(PaintMaskTool.Brush)),
            WorkshopButton("Gomme de masque", () => StartPaintMaskTool(PaintMaskTool.Eraser)),
            WorkshopButton("Ajouter la zone tracée", FinishPaintPolygon),
            WorkshopButton("Utiliser la sélection vectorielle", () => CapturePaintSelection(false)),
            WorkshopButton("Soustraire la sélection vectorielle", () => CapturePaintSelection(true)),
            _paintConfirmation,
            WorkshopButton("Quitter l’édition du masque", () => { ResetPaintMaskEdit(); ShowStudioCreation(); })
        } };
        _paintRoughness = new NumericUpDown { Minimum = 0, Maximum = 100, Increment = 5 };
        _paintMetallic = new NumericUpDown { Minimum = 0, Maximum = 100, Increment = 5 };
        _paintFinishes = new StackPanel { Spacing = 5, Children =
        {
            WorkshopHeading("Finition · Assetto Corsa Rally", 14),
            LiveryRow(WorkshopButton("Mat", () => SetPaintFinish(.85, 0)),
                WorkshopButton("Satiné", () => SetPaintFinish(.50, 0)),
                WorkshopButton("Brillant", () => SetPaintFinish(.20, 0)),
                WorkshopButton("Métallique", () => SetPaintFinish(.35, .70))),
            WorkshopSecondary("Rugosité (%)"), _paintRoughness,
            WorkshopSecondary("Métal (%)"), _paintMetallic,
            WorkshopButton("Appliquer la finition", () => SetPaintFinish(
                (double)(_paintRoughness.Value ?? 50) / 100, (double)(_paintMetallic.Value ?? 0) / 100)),
            WorkshopSecondary("Ces réglages modifient la finition de base du véhicule à l’export Rally.")
        } };
        var advanced = new Expander { Header = "Masque de carrosserie", Content = _paintMaskOptions };
        advanced.PropertyChanged += (_, change) =>
        {
            if (change.Property == Expander.IsExpandedProperty && !advanced.IsExpanded
                && (_paintDraft != null || _paintMaskTool != PaintMaskTool.None))
            {
                ResetPaintMaskEdit();
                ShowStudioCreation();
            }
        };
        return new StackPanel { Spacing = 7, Children =
        {
            WorkshopHeading(BasePaint.LayerName, 16),
            _paintStatus,
            LiveryRow(_paintVisibility, _paintLock, _duplicatePaint),
            _paintCopiesRow,
            _paintEditingTools,
            new Separator(),
            advanced,
            _paintFinishes,
            _paintError
        } };
    }

    private void RefreshBasePaintPanel(Document document)
    {
        if (_paintColor == null || _paintPropertiesDocument != document || document.Livery is not { } project) return;
        var layer = document.Layers.FirstOrDefault(item => item.Id == project.Paint?.Layer);
        var image = layer?.Shapes.FirstOrDefault() as ImageShape;
        _synchronizingPaintProperties = true;
        try
        {
            if (project.Paint != null) _paintColor.ColorHex = project.Paint.Color;
            if (image != null || !_paintOpacity!.Value.HasValue)
                _paintOpacity!.SetValue(image?.VisualStyle.Opacity ?? 1);
            _paintVisibility!.IsVisible = _paintLock!.IsVisible = layer != null;
            _paintVisibility.Content = layer?.IsVisible != false ? "Masquer" : "Afficher";
            _paintLock.Content = layer?.IsLocked == true ? "Déverrouiller" : "Verrouiller";
            _duplicatePaint!.IsVisible = layer != null;
            _duplicatePaint.IsEnabled = (project.PaintCopies?.Length ?? 0) < 8;
            var names = project.PaintCopies?.Select(copy => document.Layers.FirstOrDefault(item => item.Id == copy.Layer)?.Name
                ?? "Calque indisponible").ToArray() ?? [];
            if (_paintCopies!.ItemsSource is not string[] current || !current.SequenceEqual(names))
                _paintCopies.ItemsSource = names;
            _paintCopiesRow!.IsVisible = names.Length > 0;
            _paintEditingTools!.IsEnabled = layer?.IsLocked != true;
            _paintMaskOptions!.IsEnabled = layer?.IsLocked != true;
            _paintConfirmation!.IsEnabled = _paintDraft != null && BasePaint.IsLimited(_paintDraft);
            _paintFinishes!.IsVisible = project.Game == "acr";
            _paintFinishes.IsEnabled = layer?.IsLocked != true;
            _paintRoughness!.Value = (decimal)(project.Rally?.Roughness ?? .5) * 100;
            _paintMetallic!.Value = (decimal)(project.Rally?.Metallic ?? 0) * 100;
            _paintStatus!.Text = _paintDraft != null
                ? _paintConfirmation.IsEnabled
                    ? "Vert : inclus. Violet : exclu. Vérifiez les vitres et pièces protégées avant de valider."
                    : "Délimitez une partie de l’atlas hors des protections pour pouvoir valider."
                : project.Paint is { Origin: "Free" }
                    ? "Fond libre sur tout l’atlas."
                : project.Paint is { } paint
                    ? "Masque associé · " + paint.Source
                    : "Choisissez une couleur pour créer le fond libre.";
            ToolTip.SetTip(_paintStatus, project.Paint?.SourceHash);
        }
        finally { _synchronizingPaintProperties = false; }
    }

    private void DuplicatePaintLayer(Guid? sourceId = null)
    {
        if (_paintPropertiesDocument is not { Livery: { Paint: { } paint } project } document || IsFinalArtworkPreview
            || (project.PaintCopies?.Length ?? 0) >= 8) return;
        RunPaintAction(() =>
        {
            var sourcePaint = sourceId == null || sourceId == paint.Layer ? paint
                : project.PaintCopies?.FirstOrDefault(copy => copy.Layer == sourceId.Value);
            if (sourcePaint == null || BasePaint.Pixels(document, project with { Paint = sourcePaint }) == null)
                throw new InvalidDataException("Le masque associé est indisponible.");
            var source = document.Layers.Single(layer => layer.Id == sourcePaint.Layer);
            var n = 2;
            while (document.Layers.Any(layer => layer.Name == $"{BasePaint.LayerName} {n}")) n++;
            var copy = new Layer($"{BasePaint.LayerName} {n}", source.Color) { IsVisible = false };
            copy.AddShape(source.Shapes.Single().Clone());
            var next = project with { PaintCopies = [.. project.PaintCopies ?? [], sourcePaint with { Layer = copy.Id }] };
            next.Validate();
            document.History.Push(new LiveryEdit("Dupliquer la peinture", () =>
            {
                using var batch = document.DeferStateChanges();
                document.AddLayer(copy);
                document.Livery = next;
            }, () =>
            {
                using var batch = document.DeferStateChanges();
                document.Livery = project;
                document.RemoveLayer(copy);
            }));
            RedrawShapes();
        });
    }

    private void DeletePaintLayer(Document document, LiveryProject project, ILayer layer)
    {
        var index = document.Layers.IndexOf(layer);
        if (index < 0) return;
        var copies = (project.PaintCopies ?? []).Where(copy => copy.Layer != layer.Id).ToList();
        var active = project.Paint;
        if (active?.Layer == layer.Id)
        {
            active = copies.FirstOrDefault();
            if (active != null) copies.RemoveAt(0);
        }
        var next = project with { Paint = active, PaintCopies = copies.Count == 0 ? null : copies.ToArray() };
        next.Validate();
        ClosePaintProperties();
        document.History.Push(new LiveryEdit("Supprimer un calque de peinture", () =>
        {
            using var batch = document.DeferStateChanges();
            document.Livery = next;
            document.RemoveLayer(layer);
        }, () =>
        {
            using var batch = document.DeferStateChanges();
            document.AddLayer(layer);
            document.MoveLayer(layer, index);
            document.Livery = project;
        }));
    }

    private void ActivatePaintCopy()
    {
        if (_paintPropertiesDocument is not { Livery: { Paint: { } paint, PaintCopies: { } copies } project } document
            || IsFinalArtworkPreview || _paintCopies!.SelectedIndex is < 0) return;
        var alternative = copies[_paintCopies.SelectedIndex];
        var active = document.Layers.FirstOrDefault(layer => layer.Id == paint.Layer);
        var replacement = document.Layers.FirstOrDefault(layer => layer.Id == alternative.Layer);
        var next = project with { Paint = alternative, PaintCopies = copies.Select(copy => copy == alternative ? paint : copy).ToArray() };
        if (active == null || replacement == null || BasePaint.Pixels(document, next) == null)
        {
            _paintError!.Text = "Ce masque n’est pas disponible pour l’atlas actuel.";
            return;
        }
        ResetPaintMaskEdit();
        var activeVisible = active.IsVisible;
        var replacementVisible = replacement.IsVisible;
        document.History.Push(new LiveryEdit("Activer une version de la peinture",
            () => Apply(next, false, true), () => Apply(project, activeVisible, replacementVisible)));
        RedrawShapes();

        void Apply(LiveryProject state, bool originalVisible, bool alternativeVisible)
        {
            using var batch = document.DeferStateChanges();
            active.IsVisible = originalVisible;
            replacement.IsVisible = alternativeVisible;
            document.Livery = state;
        }
    }

    private void SetPaintFinish(double roughness, double metallic)
    {
        if (IsFinalArtworkPreview || _paintPropertiesDocument is not { Livery: { Game: "acr" } project } document) return;
        var finish = project.Rally ?? new RallyPaint(true, .5, 0, .5);
        var next = finish with { Roughness = roughness, Metallic = metallic };
        if (project.Rally != next) UpdateLiveryMetadata(document, project with { Rally = next }, "Finition de carrosserie");
    }

    private void TogglePaintFavorite()
    {
        RunPaintAction(() =>
        {
            var color = VectorColor.Parse(_paintColor!.ColorHex).ToHex();
            var colors = ReadPaintFavorites().ToList();
            if (!colors.Remove(color)) colors.Insert(0, color);
            var file = PaintFavoritesFile;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllLines(file, colors.Take(MaxPaintFavorites));
            RefreshPaintFavorites();
        });
    }

    private static IEnumerable<string> ReadPaintFavorites()
    {
        var file = PaintFavoritesFile;
        if (!File.Exists(file) || new FileInfo(file).Length > 1024) return [];
        return File.ReadAllLines(file).Where(value => VectorColor.TryParse(value, out var color) && color.A == 255)
            .Select(value => VectorColor.Parse(value).ToHex()).Distinct().Take(MaxPaintFavorites);
    }

    private void RefreshPaintFavorites()
    {
        _paintFavorites!.Children.Clear();
        string[] colors;
        try { colors = ReadPaintFavorites().ToArray(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }
        foreach (var color in colors)
        {
            var button = new Button { Padding = new(4), Content = new Border
                { Width = 18, Height = 18, Background = new SolidColorBrush(Color.Parse(color)) } };
            AutomationProperties.SetName(button, color);
            ToolTip.SetTip(button, color);
            button.Click += (_, _) => _paintColor!.ColorHex = color;
            _paintFavorites.Children.Add(button);
        }
        _paintFavorites.IsVisible = colors.Length != 0;
    }

    private void ClosePaintProperties()
    {
        ResetPaintMaskEdit();
        _paintPropertiesDocument = null;
        if (PaintPropertiesHost != null) PaintPropertiesHost.Content = null;
    }

    private void ChangePaintColor(VectorColor color)
    {
        if (_paintPropertiesDocument is not { Livery: { } project } document
            || IsFinalArtworkPreview || color.A != 255) return;
        RunPaintAction(() =>
        {
            if (project.Paint?.Color == color.ToHex() && BasePaint.Pixels(document, project) != null) return;
            var mask = project.Paint is { } paint
                ? PaintMask.FromPaint(paint, BasePaint.Pixels(document, project)
                    ?? throw new InvalidDataException("La peinture associée est indisponible."))
                : PaintMask.Free(project);
            ApplyBasePaint(document, project, mask, color);
            CompactColorPickerControl.RecentColors.Add(color.ToHex());
        });
    }

    private OpacityControl.Edit? BeginPaintOpacity()
    {
        if (_paintPropertiesDocument is not { Livery: { } project } document || IsFinalArtworkPreview) return null;
        if (project.Paint is not { } paint) return new(_ => { }, _ => { });
        if (document.Layers.FirstOrDefault(layer => layer.Id == paint.Layer) is not { IsLocked: false } layer
            || layer.Shapes.FirstOrDefault() is not ImageShape image) return null;
        var before = image.VisualStyle.Opacity;
        return new(Set, cancel =>
        {
            if (cancel) Set(before);
            else if (image.VisualStyle.Opacity is var after && after != before)
                document.History.Record(new LiveryEdit("Opacité de la peinture", () => Set(after), () => Set(before)));
        });

        void Set(double opacity)
        {
            image.VisualStyle.Opacity = opacity;
            _paintOpacity?.SetValue(opacity);
            RedrawShapes();
        }
    }

    private void ChangePaintLayerFlag(bool locking)
    {
        if (_paintPropertiesDocument is not { Livery.Paint: { } paint } document || IsFinalArtworkPreview
            || document.Layers.FirstOrDefault(item => item.Id == paint.Layer) is not { } layer) return;
        var value = locking ? layer.IsLocked : layer.IsVisible;
        if (locking) ResetPaintMaskEdit();
        document.History.Push(new LiveryEdit(locking ? "Verrouillage de la peinture" : "Visibilité de la peinture",
            () => Update(!value), () => Update(value)));
        RedrawShapes();

        void Update(bool next)
        {
            if (locking) layer.IsLocked = next;
            else layer.IsVisible = next;
        }
    }
}
