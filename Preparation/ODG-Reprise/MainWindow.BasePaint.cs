// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Control? _basePaintPanel;
    private Button? _basePaintButton;
    private Border? _basePaintSwatch;

    private Control CreateBasePaintPanel(Document document)
    {
        _basePaintButton = WorkshopButton("Peindre ma voiture", () => _ = EditBasePaintAsync(), major: true);
        _basePaintSwatch = new Border { Width = 18, Height = 18, CornerRadius = new(5), VerticalAlignment = VerticalAlignment.Center };
        var row = LiveryRow(WorkshopHeading("Peinture de la voiture", 15), _basePaintSwatch, _basePaintButton);
        _basePaintPanel = WorkshopPanel(row, 7);
        RefreshBasePaintPanel(document);
        return _basePaintPanel;
    }

    private void RefreshBasePaintPanel(Document document)
    {
        if (_basePaintPanel == null || _basePaintButton == null || _basePaintSwatch == null) return;
        var paint = document.Livery?.Paint;
        _basePaintButton.Content = paint == null ? "Peindre ma voiture" : "Modifier la couleur";
        _basePaintSwatch.IsVisible = paint != null;
        if (paint != null) _basePaintSwatch.Background = new SolidColorBrush(Color.Parse(paint.Color));
    }

    private async Task EditBasePaintAsync()
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document || IsFinalArtworkPreview) return;
        var guide = LiveryTextures.TechnicalImage(document, project.GuideLayer, project.GuideHash);
        var protection = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
        if (guide == null || (guide.Width, guide.Height) != (project.Width, project.Height)
            || project.ProtectedLayer.HasValue && (protection == null || (protection.Width, protection.Height) != (project.Width, project.Height)))
        {
            await OdlMessage("Peinture de la voiture", "Vérifiez le guide UV et les protections de cette voiture avant de choisir les zones à peindre.");
            return;
        }

        var dialog = LiveryDialog("Peinture de la voiture", out var body);
        dialog.Width = 760;
        dialog.Height = 605;
        body.Children.Add(WorkshopHeading("Peinture de la voiture"));
        var vehicle = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
        body.Children.Add(WorkshopSecondary(vehicle.Label + " · " + BasePaint.TextureRole(project.Game)));
        var picker = new CompactColorPickerControl { ColorHex = project.Paint?.Color ?? project.BaseColor };
        picker.SetCaption("Couleur personnalisée");
        var status = LiveryLabel("");
        var confirmation = new CheckBox { Content = LiveryLabel("J’ai vérifié que les zones excluent les vitres, plaques et pièces non peinturables.") };
        var controls = new StackPanel { Spacing = 10 };
        controls.Children.Add(WorkshopHeading("Couleur", 16));
        var palette = new WrapPanel();
        foreach (var (label, hex) in new[] { ("Blanc", "#FFFFFF"), ("Noir", "#18181B"), ("Bleu", "#215AE6"),
            ("Rouge", "#E03242"), ("Orange", "#F47724"), ("Vert", "#137A58"), ("Jaune", "#F1CA38") })
        {
            var swatch = new Button { Padding = new(3), Margin = new(0, 0, 4, 4), Content =
                new Border { Width = 22, Height = 22, CornerRadius = new(5), Background = new SolidColorBrush(Color.Parse(hex)) } };
            AutomationProperties.SetName(swatch, label);
            ToolTip.SetTip(swatch, label);
            swatch.Click += (_, _) => picker.ColorHex = hex;
            palette.Children.Add(swatch);
        }
        controls.Children.Add(palette);
        controls.Children.Add(picker);
        var colorError = LiveryLabel("Choisissez une couleur opaque.");
        controls.Children.Add(colorError);
        controls.Children.Add(new Separator());
        controls.Children.Add(WorkshopHeading("Surfaces peinturables", 16));
        controls.Children.Add(status);

        var ratio = Math.Min(324d / project.Width, 430d / project.Height);
        var width = Math.Max(1, (int)Math.Round(project.Width * ratio));
        var height = Math.Max(1, (int)Math.Round(project.Height * ratio));
        using var guidePreview = BuildPaintGuide(guide, width, height);
        var colored = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
        var pointsOverlay = new Canvas { IsHitTestVisible = false };
        var preview = new Grid { Width = width, Height = height, Background = new SolidColorBrush(Color.Parse("#17191F")),
            VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true,
            Children = { colored, new Image { Source = guidePreview, Stretch = Stretch.Fill, Opacity = .55, IsHitTestVisible = false }, pointsOverlay } };
        AutomationProperties.SetName(preview, "Atlas de peinture");
        var columns = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 16 };
        columns.Children.Add(preview);
        Grid.SetColumn(controls, 1);
        columns.Children.Add(controls);
        body.Children.Add(columns);

        Bitmap? rendered = null;
        PaintMask? mask = project.Paint is { } saved && BasePaint.Pixels(document, project) is { } pixels
            ? PaintMask.FromPaint(saved, pixels) : null;
        var original = mask;
        var limited = mask != null && BasePaint.IsLimited(mask);
        var zones = new List<WorldPoint[]>();
        var current = new List<WorldPoint>();
        var drawing = false;
        var apply = WorkshopButton("Appliquer", () => dialog.Close(true), major: true);
        var accept = new Button { Content = "Valider cette zone" };
        var remove = new Button { Content = "Retirer le dernier point" };
        accept.Click += (_, _) =>
        {
            zones.Add(current.ToArray());
            current.Clear();
            SetMask(PaintMask.FromZones(project, zones));
        };
        remove.Click += (_, _) =>
        {
            current.RemoveAt(current.Count - 1);
            RefreshPoints();
        };
        controls.Children.Add(LiveryRow(
            LiveryButton("Délimiter sur le guide", () =>
            {
                drawing = true;
                zones.Clear();
                current.Clear();
                SetMask(null);
            }),
            LiveryButton("Charger un masque PNG…", async () =>
            {
                var filter = new FilePickerFileType("Masque PNG") { Patterns = ["*.png"] };
                var file = (await dialog.StorageProvider.OpenFilePickerAsync(new() { Title = "Masque de la carrosserie",
                    AllowMultiple = false, FileTypeFilter = [filter] })).FirstOrDefault()?.TryGetLocalPath();
                if (file == null) return;
                dialog.IsEnabled = false;
                try
                {
                    var imported = await Task.Run(() => PaintMask.FromPng(file, project));
                    drawing = false;
                    current.Clear();
                    SetMask(imported);
                }
                catch (Exception error) { status.Text = error.Message; }
                finally { dialog.IsEnabled = true; }
            })));
        controls.Children.Add(LiveryRow(accept, remove));
        controls.Children.Add(confirmation);
        controls.Children.Add(LiveryRow(apply, LiveryButton("Annuler", () => dialog.Close(false))));

        preview.PointerPressed += (_, args) =>
        {
            if (!drawing || !args.GetCurrentPoint(preview).Properties.IsLeftButtonPressed || zones.Count >= 32 || current.Count >= 128) return;
            var point = args.GetPosition(preview);
            current.Add(new(Math.Clamp(point.X / width, 0, 1), Math.Clamp(point.Y / height, 0, 1)));
            RefreshPoints();
            args.Handled = true;
        };
        picker.PropertyChanged += (_, e) =>
        {
            if (e.Property == CompactColorPickerControl.ColorHexProperty) RefreshColor();
        };
        confirmation.IsCheckedChanged += (_, _) => RefreshPoints();
        Refresh();
        try
        {
            if (await dialog.ShowDialog<bool>(this) && mask != null && ReferenceEquals(document.Livery, project)
                && VectorColor.TryParse(picker.ColorHex, out var color) && color.A == 255)
            {
                try { ApplyBasePaint(document, project, mask, color); }
                catch (Exception error) { await OdlMessage("Peinture de la voiture", error.Message); }
            }
        }
        finally
        {
            colored.Source = null;
            rendered?.Dispose();
        }

        void SetMask(PaintMask? candidate)
        {
            mask = candidate == null ? null : BasePaint.ExcludeProtection(candidate, protection);
            limited = mask != null && BasePaint.IsLimited(mask);
            confirmation.IsChecked = false;
            Refresh();
        }
        void Refresh()
        {
            status.Text = drawing
                ? "Cliquez autour d’une partie peinte, puis validez la zone. Vous pouvez ajouter d’autres zones."
                : mask == null
                    ? "Ce projet ne contient pas de masque validé. Délimitez les parties à peindre, ou chargez le masque de cette voiture."
                    : ReferenceEquals(mask, original)
                        ? $"{mask.Source} · couleur modifiable"
                        : "Vérifiez la superposition. Les parties hors masque conservent leur apparence dans la livrée.";
            if (mask != null && !limited)
                status.Text = "Sélectionnez une partie de l’atlas. Un masque vide ou couvrant toute la texture ne peut pas être appliqué.";
            ToolTip.SetTip(status, mask == null ? null : $"Masque SHA-256 : {mask.SourceHash}\nGuide intégré : {project.GuideHash}");
            RefreshColor();
        }
        void RefreshPoints()
        {
            accept.IsVisible = remove.IsVisible = drawing;
            accept.IsEnabled = current.Count >= 3 && zones.Count < 32;
            remove.IsEnabled = current.Count > 0;
            confirmation.IsVisible = mask != null && !ReferenceEquals(mask, original);
            apply.IsEnabled = current.Count == 0 && limited
                && (ReferenceEquals(mask, original) || confirmation.IsChecked == true)
                && VectorColor.TryParse(picker.ColorHex, out var color) && color.A == 255;
            pointsOverlay.Children.Clear();
            if (current.Count > 0)
            {
                var points = current.Select(p => new Avalonia.Point(p.X * width, p.Y * height)).ToList();
                pointsOverlay.Children.Add(new Avalonia.Controls.Shapes.Polyline { Points = points, Stroke = Brushes.White, StrokeThickness = 2 });
                foreach (var p in points)
                {
                    var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 6, Height = 6, Fill = Brushes.White };
                    Canvas.SetLeft(dot, p.X - 3);
                    Canvas.SetTop(dot, p.Y - 3);
                    pointsOverlay.Children.Add(dot);
                }
            }
        }
        void RefreshColor()
        {
            var previous = rendered;
            rendered = null;
            var opaque = VectorColor.TryParse(picker.ColorHex, out var color) && color.A == 255;
            colorError.IsVisible = !opaque;
            if (mask != null && opaque)
            {
                var rgba = new byte[width * height * 4];
                for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var i = (y * width + x) * 4;
                    rgba[i] = color.R;
                    rgba[i + 1] = color.G;
                    rgba[i + 2] = color.B;
                    rgba[i + 3] = mask.Coverage[y * project.Height / height * project.Width + x * project.Width / width];
                }
                using var stream = new MemoryStream(LiveryTextures.EncodePng(width, height, rgba), writable: false);
                rendered = new Bitmap(stream);
            }
            colored.Source = rendered;
            previous?.Dispose();
            RefreshPoints();
        }
    }

    private static Bitmap BuildPaintGuide(ImagePixels guide, int width, int height)
    {
        var rgba = guide.Rgba;
        var preview = new byte[checked(width * height * 4)];
        var hasMatte = rgba[3] >= 240;
        for (var y = 0; y < guide.Height; y++)
        for (var x = 0; x < guide.Width; x++)
        {
            var source = (y * guide.Width + x) * 4;
            var contrast = hasMatte ? Math.Max(Math.Abs(rgba[source] - rgba[0]),
                Math.Max(Math.Abs(rgba[source + 1] - rgba[1]), Math.Abs(rgba[source + 2] - rgba[2]))) : 255;
            var alpha = (byte)(rgba[source + 3] * contrast / 255);
            var i = (y * height / guide.Height * width + x * width / guide.Width) * 4;
            preview[i + 3] = Math.Max(preview[i + 3], alpha);
        }
        for (var i = 0; i < preview.Length; i += 4)
            preview[i] = preview[i + 1] = preview[i + 2] = 233;
        using var stream = new MemoryStream(LiveryTextures.EncodePng(width, height, preview), writable: false);
        return new Bitmap(stream);
    }

    private void ApplyBasePaint(Document document, LiveryProject project, PaintMask mask, VectorColor color)
    {
        var guide = LiveryTextures.TechnicalImage(document, project.GuideLayer, project.GuideHash);
        var protection = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
        if (guide == null || (guide.Width, guide.Height) != (project.Width, project.Height)
            || project.ProtectedLayer.HasValue && protection == null || color.A != 255
            || mask.Coverage.Length != checked(project.Width * project.Height))
            throw new InvalidDataException("Le masque et les protections doivent correspondre à l’atlas de la voiture.");
        mask = BasePaint.ExcludeProtection(mask, protection);
        if (!BasePaint.IsLimited(mask)) throw new InvalidDataException("La peinture doit couvrir une partie vérifiée de l’atlas.");
        var existing = document.Layers.FirstOrDefault(layer => layer.Id == project.Paint?.Layer);
        if (existing != null && (existing.Shapes.Count != 1 || existing.Shapes[0] is not ImageShape))
            throw new InvalidDataException("Le calque de peinture contient d’autres objets. Conservez ces objets dans un calque de décoration avant de recréer la peinture.");
        var pixels = BasePaint.Tint(mask, project.Width, project.Height, color);
        var layer = existing ?? new Layer(BasePaint.LayerName) { IsLocked = true };
        var priorLock = layer.IsLocked;
        var prior = existing?.Shapes.Single();
        var page = document.PageBounds;
        var image = new ImageShape(pixels, new(page.CenterX, page.CenterY), prior?.Id, BasePaint.LayerName) { IsLocked = true };
        image.SetSampling(ImageSampling.Pixelated);
        if (image.Width != page.Width || image.Height != page.Height) image.Resize(page.Width, page.Height);
        var paint = new LiveryBasePaint(layer.Id, project.Game, project.Vehicle, BasePaint.TextureRole(project.Game), project.GuideHash,
            mask.Origin, mask.Source, mask.SourceHash, project.ProtectedHash, color.ToHex(), pixels.ContentKey);
        if (paint == project.Paint && BasePaint.Pixels(document, project) != null) return;
        var updated = project with { Paint = paint };
        updated.Validate();
        document.History.Push(new LiveryEdit("Peinture de la voiture", () => Edit(true), () => Edit(false)));
        RedrawShapes();

        void Edit(bool forward)
        {
            using var batch = document.DeferStateChanges();
            if (forward && existing == null)
            {
                document.AddLayer(layer);
                document.MoveLayer(layer, 0);
            }
            layer.Shapes.Clear();
            if (forward) layer.Shapes.Add(image);
            else if (prior != null) layer.Shapes.Add(prior);
            layer.IsLocked = forward || priorLock;
            document.Livery = forward ? updated : project;
            if (!forward && existing == null) document.RemoveLayer(layer);
        }
    }
}
