// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record Ams2CaptureCard(string Source, byte[] Crop, Bitmap Preview, TextBox Id, TextBox Name,
        TextBox Race, CheckBox Reviewed, TextBlock Hint, Bitmap? Label) : IDisposable
    {
        public string Thumbnail { get; } = Convert.ToHexString(SHA256.HashData(Crop));
        public int? Number => int.TryParse(Id.Text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture,
            out var number) ? number : null;

        public void Dispose()
        {
            Preview.Dispose();
            Label?.Dispose();
        }
    }

    private async Task<bool> ShowAms2SelectorCapture(Window owner, string root, Ams2Vehicle car, string category)
    {
        var game = Ams2LiveryCatalogue.ReadGame(root);
        var directory = Ams2SlotCatalog.CheckInstallation(root, car).Directory;
        var active = Ams2Overrides.ReadCustomSlots(directory, car);
        var dialog = LiveryDialog("Relever les livrées d’AMS2", out var body);
        var screen = Screens.ScreenFromWindow(this);
        dialog.Width = screen == null ? 860 : Math.Min(860, screen.WorkingArea.Width / screen.Scaling - 36);
        dialog.MinHeight = 180;
        dialog.MaxHeight = screen == null ? 750 : Math.Min(750, screen.WorkingArea.Height / screen.Scaling - 72);
        var variant = car == Ams2Vehicle.Oreca ? "LMP2 IMSA · hors Gen1" : category;
        body.Children.Add(WorkshopHeading($"{car.Name} · {variant}", 20));
        body.Children.Add(LiveryLabel($"Build Steam {game.Build} · {car.Id}. Affichez les ID dans AMS2 avec {WorkshopCatalog.Ams2ShowLiveryIds}. "
            + "Importez ou collez une capture par page. Vérifiez le nombre après « ID » sur chaque carte."));
        var view = new Image { Stretch = Stretch.Uniform };
        var outline = new Rectangle { Stroke = Brushes.Yellow, StrokeThickness = 2,
            Fill = new SolidColorBrush(Color.FromArgb(32, 255, 230, 0)), IsHitTestVisible = false, IsVisible = false };
        var overlay = new Canvas { IsHitTestVisible = false, Children = { outline } };
        var visual = new Grid { ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Black, Children = { view, overlay } };
        var viewport = new ScrollViewer { Height = 295, IsVisible = false, Content = visual,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var zoom = new ComboBox { ItemsSource = new[] { "Ajuster la capture", "Zoom ×2", "Zoom ×3", "Zoom ×4" },
            SelectedIndex = 0, IsVisible = false };
        AutomationProperties.SetName(zoom, "Zoom de la capture");
        AutomationProperties.SetName(visual, "Capture à cadrer");
        var pending = new List<Ams2CaptureCard>();
        var tiles = new WrapPanel { Orientation = Orientation.Horizontal };
        var correctVehicle = new CheckBox { Content = LiveryLabel($"J’ai vérifié les ID et la variante {car.Name} ({variant}) pour ce build."),
            IsVisible = false };
        var summary = LiveryLabel("");
        var manual = new Expander { Header = "Cadrer une vignette manuellement", IsVisible = false };
        var closed = false;
        SKBitmap? pixels = null;
        Bitmap? bitmap = null;
        zoom.SelectionChanged += (_, _) => ResizeCapture();
        var source = "";
        Point? start = null;
        Rect crop = default;
        var status = LiveryLabel("");
        var fields = new StackPanel { IsVisible = false, Spacing = 5 };
        var id = LiveryField(fields, "Identifiant affiché dans AMS2", "");
        id.MaxLength = 10;
        AutomationProperties.SetName(id, "Identifiant affiché dans AMS2");
        var name = LiveryField(fields, "Nom affiché (facultatif)", "");
        name.MaxLength = 200;
        var race = LiveryField(fields, "Numéro de course visible (facultatif)", "");
        race.MaxLength = 24;
        var scroll = (ScrollViewer)dialog.Content!;
        var footer = new StackPanel { Margin = new Thickness(20, 4, 20, 10), Spacing = 4,
            Children = { status, summary, correctVehicle } };
        var load = new Button { Content = "Ouvrir une capture…" };
        var paste = new Button { Content = "Coller la capture" };
        load.Click += async (_, _) =>
        {
            try
            {
                var picked = await dialog.StorageProvider.OpenFilePickerAsync(new() { Title = "Capture du sélecteur AMS2",
                    FileTypeFilter = [WorkshopThumbnailFiles] });
                if (picked.Count != 1 || picked[0].TryGetLocalPath() is not { } path) return;
                var decoded = ReadSelectorCapture(path, out var hash);
                await LoadCapture(decoded, hash);
            }
            catch (Exception error) when (IsTargetError(error) || error is ArgumentException) { status.Text = error.Message; }
        };
        paste.Click += async (_, _) =>
        {
            try
            {
                using var pasted = dialog.Clipboard is { } clipboard ? await clipboard.TryGetBitmapAsync() : null;
                if (pasted == null) throw new IOException("Le presse-papiers ne contient pas de capture.");
                if (!ValidSelectorSize(pasted.PixelSize.Width, pasted.PixelSize.Height))
                    throw new InvalidDataException("La capture est trop grande.");
                using var png = new MemoryStream();
                pasted.Save(png, PngBitmapEncoderOptions.Default);
                var decoded = DecodeSelectorCapture(png.ToArray(), out var hash);
                await LoadCapture(decoded, hash);
            }
            catch (Exception error) when (IsTargetError(error) || error is ArgumentException) { status.Text = error.Message; }
        };
        body.Children.Add(LiveryRow(load, paste));
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control && e.Source is not TextBox && paste.IsEnabled)
            {
                e.Handled = true;
                paste.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }
        };
        manual.Content = new StackPanel { Spacing = 6, Children = { zoom, viewport, fields } };
        body.Children.Add(manual);
        body.Children.Add(tiles);

        visual.PointerPressed += (_, e) =>
        {
            if (!TryPosition(e.GetPosition(visual), out var point) || !e.GetCurrentPoint(visual).Properties.IsLeftButtonPressed) return;
            start = point;
            DrawCrop(new Rect(point, point));
            e.Pointer.Capture(visual);
        };
        visual.PointerMoved += (_, e) =>
        {
            if (start is { } first && TryPosition(e.GetPosition(visual), out var point, clamp: true))
                DrawCrop(new Rect(first, point).Normalize());
        };
        visual.PointerReleased += (_, e) =>
        {
            if (start == null) return;
            start = null;
            e.Pointer.Capture(null);
            id.Focus();
        };
        visual.PointerCaptureLost += (_, _) => start = null;
        fields.Children.Add(LiveryButton("Ajouter la vignette au relevé", () =>
        {
            try
            {
                if (pixels == null || crop.Width < .01 || crop.Height < .01
                    || !int.TryParse(id.Text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                    throw new IOException("Cadrez la vignette et saisissez l’identifiant entier affiché par AMS2.");
                if (pending.Any(card => card.Number == number) || pending.Count >= 48)
                    throw new IOException("Cet identifiant figure déjà dans le relevé ou le lot est plein.");
                AddCard(source, EncodeSelectorCrop(pixels, crop, 360), number, false, name.Text, race.Text);
                ResetCrop();
                RefreshRows();
                status.Text = "Vignette ajoutée. Cadrez la suivante ou enregistrez le relevé.";
            }
            catch (Exception error) when (IsTargetError(error) || error is ArgumentException) { status.Text = error.Message; }
        }));
        var save = LiveryButton("Enregistrer les identifiants vérifiés", () =>
        {
            try
            {
                if (pending.Count == 0) throw new IOException("Ajoutez au moins une vignette vérifiée.");
                if (correctVehicle.IsChecked != true) throw new IOException("Confirmez la catégorie du véhicule et les identifiants relevés.");
                var current = Ams2Overrides.ReadCustomSlots(directory, car);
                var rows = pending.Select(card =>
                {
                    if (card.Number is not { } number || card.Reviewed.IsVisible && card.Reviewed.IsChecked != true)
                        throw new IOException("Vérifiez ou retirez les cartes incertaines.");
                    var seen = active.GetValueOrDefault(number);
                    if (current.GetValueOrDefault(number) != seen)
                        throw new IOException("Les personnalisations d’AMS2 ont changé pendant le relevé.");
                    return ToRow(card);
                }).ToArray();
                Ams2GameLiveries.ValidateBatch(root, car, game, rows);
                foreach (var card in pending) Ams2GameLiveries.StoreThumbnail(card.Crop);
                Ams2GameLiveries.Record(root, car, game, rows);
                dialog.Close(true);
            }
            catch (Exception error) when (IsTargetError(error) || error is ArgumentException) { status.Text = error.Message; }
        });
        save.Name = "Ams2CaptureSave";
        save.IsEnabled = false;
        correctVehicle.IsCheckedChanged += (_, _) => save.IsEnabled = correctVehicle.IsChecked == true && correctVehicle.IsEnabled;
        footer.Children.Add(LiveryRow(save, LiveryButton("Annuler", () => dialog.Close(false))));
        dialog.Content = null;
        Grid.SetRow(footer, 1);
        dialog.Content = new Grid { RowDefinitions = new("*,Auto"), Children = { scroll, footer } };
        manual.PropertyChanged += (_, change) =>
        {
            if (change.Property == Expander.IsExpandedProperty)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => FitAms2Dialog(dialog, body, footer));
        };
        status.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextBlock.TextProperty) FitAms2Dialog(dialog, body, footer);
        };
        FitAms2Dialog(dialog, body, footer);
        try { return await dialog.ShowDialog<bool>(owner); }
        finally
        {
            closed = true;
            view.Source = null;
            bitmap?.Dispose();
            pixels?.Dispose();
            foreach (var card in pending) card.Dispose();
        }

        async Task LoadCapture(SKBitmap decoded, string hash)
        {
            if (closed) { decoded.Dispose(); return; }
            load.IsEnabled = paste.IsEnabled = manual.IsEnabled = tiles.IsEnabled = false;
            correctVehicle.IsChecked = false;
            correctVehicle.IsEnabled = false;
            status.Text = "Lecture locale des identifiants…";
            try
            {
                decoded.SetImmutable();
                var result = await Task.Run(() =>
                {
                    var display = EncodeSelectorCrop(decoded, new(0, 0, 1, 1), 1440);
                    var detected = Ams2SelectorReader.Detect(decoded);
                    byte[] Extract(SKRectI r)
                    {
                        var area = new Rect((double)r.Left / decoded.Width, (double)r.Top / decoded.Height,
                            (double)r.Width / decoded.Width, (double)r.Height / decoded.Height);
                        return EncodeSelectorCrop(decoded, area, 360);
                    }
                    var crops = detected.Select(tile => (tile, png: Extract(tile.Bounds), label: Extract(tile.Label))).ToArray();
                    return (display, crops);
                });
                if (closed) return;
                using var png = new MemoryStream(result.display, writable: false);
                var display = new Bitmap(png);
                view.Source = null;
                pixels?.Dispose();
                bitmap?.Dispose();
                pixels = decoded;
                bitmap = display;
                source = hash;
                view.Source = display;
                manual.IsVisible = viewport.IsVisible = zoom.IsVisible = fields.IsVisible = true;
                zoom.SelectedIndex = 0;
                ResizeCapture();
                ResetCrop();
                var count = pending.Count;
                foreach (var (tile, bytes, label) in result.crops)
                {
                    if (pending.Count == 48) break;
                    if (pending.Any(card => card.Source == hash && card.Crop.AsSpan().SequenceEqual(bytes))) continue;
                    AddCard(hash, bytes, tile.Id, tile.Uncertain, label: label);
                }
                manual.IsExpanded = result.crops.Length == 0;
                scroll.Offset = default;
                status.Text = manual.IsExpanded ? "Aucun « ID » détecté. Cadrez une vignette et saisissez son identifiant."
                    : pending.Count == 48 ? "Lot de 48 cartes atteint. Enregistrez ce lot avant d’ajouter les suivantes."
                    : pending.Count == count ? "Ces vignettes figurent déjà dans le relevé." : "";
            }
            finally
            {
                if (pixels != decoded) decoded.Dispose();
                if (!closed)
                {
                    load.IsEnabled = paste.IsEnabled = manual.IsEnabled = tiles.IsEnabled = true;
                    RefreshRows();
                }
            }
        }

        Ams2GameLiveries.Row ToRow(Ams2CaptureCard card)
        {
            var number = card.Number ?? throw new IOException("Identifiant invalide.");
            return new(number, Optional(card.Name.Text), Optional(card.Race.Text), active.GetValueOrDefault(number),
                "Capture du sélecteur vérifiée", card.Thumbnail, card.Source);
        }

        void AddCard(string hash, byte[] bytes, int? number, bool unsure, string? title = null,
            string? raceNumber = null, byte[]? label = null)
        {
            using var input = new MemoryStream(bytes, writable: false);
            var preview = new Bitmap(input);
            var image = new Image { Source = preview, Stretch = Stretch.Uniform, Height = 85 };
            var numberBox = new TextBox { Name = "Ams2CaptureId", Text = number?.ToString(CultureInfo.InvariantCulture),
                Width = 68, MaxLength = 10, PlaceholderText = "ID" };
            AutomationProperties.SetName(numberBox, "Identifiant de la vignette");
            var reviewed = new CheckBox { Content = "ID vérifié", IsVisible = unsure || number == null };
            var hint = LiveryLabel("");
            var details = new StackPanel { Spacing = 4 };
            var titleBox = LiveryField(details, "Nom (facultatif)", title ?? "");
            var raceBox = LiveryField(details, "N° de course (facultatif)", raceNumber ?? "");
            titleBox.MaxLength = 200;
            raceBox.MaxLength = 24;
            using var labelStream = label == null ? null : new MemoryStream(label, writable: false);
            var zoomed = labelStream == null ? null : new Bitmap(labelStream);
            var card = new Ams2CaptureCard(hash, bytes, preview, numberBox, titleBox, raceBox, reviewed, hint, zoomed);
            var panel = new StackPanel { Width = 248, Spacing = 3, Margin = new Thickness(0, 0, 12, 14) };
            var remove = LiveryButton("Retirer", () =>
            {
                pending.Remove(card);
                tiles.Children.Remove(panel);
                image.Source = null;
                card.Dispose();
                RefreshRows();
            });
            var extras = new Expander { Header = "Nom et n° de course", Content = details };
            panel.Children.Add(image);
            Control reference = zoomed == null ? LiveryLabel("ID") :
                new Image { Source = zoomed, Width = 80, Height = 32, Stretch = Stretch.Uniform };
            panel.Children.Add(LiveryRow(reference, numberBox, remove));
            panel.Children.Add(hint);
            panel.Children.Add(reviewed);
            panel.Children.Add(extras);
            tiles.Children.Add(panel);
            pending.Add(card);
            numberBox.PropertyChanged += (_, change) =>
            {
                if (change.Property != TextBox.TextProperty) return;
                reviewed.IsVisible = true;
                reviewed.IsChecked = false;
                RefreshRows();
            };
            reviewed.IsCheckedChanged += (_, _) => RefreshRows();
            titleBox.TextChanged += (_, _) => correctVehicle.IsChecked = false;
            raceBox.PropertyChanged += (_, change) =>
            {
                if (change.Property == TextBox.TextProperty) RefreshRows();
            };
        }

        void RefreshRows()
        {
            correctVehicle.IsVisible = pending.Count != 0;
            correctVehicle.IsChecked = false;
            var ready = 0;
            foreach (var card in pending)
            {
                var number = card.Number;
                var issue = number == null ? "ID manquant ou invalide"
                    : pending.Count(other => other.Number == number) > 1 ? "ID en double"
                    : card.Reviewed.IsVisible && card.Reviewed.IsChecked != true ? "À vérifier individuellement" : null;
                card.Reviewed.IsEnabled = number.HasValue;
                card.Hint.Text = issue ?? (active.TryGetValue(number!.Value, out var custom) ? $"En place · {custom}" : "");
                card.Hint.IsVisible = card.Hint.Text.Length != 0;
                if (issue == null) ready++;
            }
            var complete = ready == pending.Count && ready != 0;
            var conflict = complete ? Ams2GameLiveries.VariantIssue(car, game, pending.Select(ToRow).ToArray()) : null;
            correctVehicle.IsEnabled = complete && conflict == null;
            summary.Text = conflict ?? (pending.Count == 0 ? "" : $"{ready} / {pending.Count} cartes prêtes"
                + (complete ? "" : " · Corrigez, vérifiez ou retirez les cartes signalées."));
            FitAms2Dialog(dialog, body, footer);
        }

        void ResetCrop()
        {
            crop = default;
            outline.IsVisible = false;
            id.Text = name.Text = race.Text = "";
        }

        bool TryPosition(Point mouse, out Point point, bool clamp = false)
        {
            var display = ImageRect();
            point = default;
            if (display.Width <= 0 || !clamp && !display.Contains(mouse)) return false;
            point = new(Math.Clamp((mouse.X - display.X) / display.Width, 0, 1),
                Math.Clamp((mouse.Y - display.Y) / display.Height, 0, 1));
            return true;
        }

        void DrawCrop(Rect selection)
        {
            crop = selection;
            var display = ImageRect();
            outline.IsVisible = true;
            Canvas.SetLeft(outline, display.X + crop.X * display.Width);
            Canvas.SetTop(outline, display.Y + crop.Y * display.Height);
            outline.Width = crop.Width * display.Width;
            outline.Height = crop.Height * display.Height;
        }

        Rect ImageRect()
        {
            if (bitmap == null) return default;
            var scale = Math.Min(visual.Bounds.Width / bitmap.PixelSize.Width, visual.Bounds.Height / bitmap.PixelSize.Height);
            var width = bitmap.PixelSize.Width * scale;
            var height = bitmap.PixelSize.Height * scale;
            return new((visual.Bounds.Width - width) / 2, (visual.Bounds.Height - height) / 2, width, height);
        }

        void ResizeCapture()
        {
            if (bitmap == null) return;
            var scale = Math.Min((dialog.Width - 58) / bitmap.PixelSize.Width,
                (viewport.Height - 16) / bitmap.PixelSize.Height);
            scale *= zoom.SelectedIndex + 1;
            visual.Width = bitmap.PixelSize.Width * scale;
            visual.Height = bitmap.PixelSize.Height * scale;
            crop = default;
            outline.IsVisible = false;
        }
    }

    private static void FitAms2Dialog(Window dialog, StackPanel body, StackPanel? footer = null)
    {
        var available = new Size(dialog.Width - 16, double.PositiveInfinity);
        body.Measure(available);
        footer?.Measure(available);
        dialog.Height = Math.Clamp(body.DesiredSize.Height + (footer?.DesiredSize.Height ?? 0) + 10,
            dialog.MinHeight, dialog.MaxHeight);
    }

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static SKBitmap ReadSelectorCapture(string path, out string hash)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is < 16 or > 24 * 1024 * 1024) throw new InvalidDataException("Choisissez une capture PNG ou JPEG de 24 Mio maximum.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return DecodeSelectorCapture(bytes, out hash);
    }

    private static SKBitmap DecodeSelectorCapture(byte[] bytes, out string hash)
    {
        if (bytes.Length is < 16 or > 24 * 1024 * 1024) throw new InvalidDataException("Choisissez une capture PNG ou JPEG de 24 Mio maximum.");
        hash = Convert.ToHexString(SHA256.HashData(bytes));
        using var source = new SKMemoryStream(bytes);
        using var codec = SKCodec.Create(source);
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg)
            || !ValidSelectorSize(codec.Info.Width, codec.Info.Height))
            throw new InvalidDataException("La capture PNG ou JPEG est illisible ou trop grande.");
        return SKBitmap.Decode(codec, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul)) ?? throw new InvalidDataException("Impossible de décoder la capture.");
    }

    private static bool ValidSelectorSize(int width, int height) =>
        width is > 0 and <= 8192 && height is > 0 and <= 8192 && (long)width * height <= 40_000_000;

    private static byte[] EncodeSelectorCrop(SKBitmap pixels, Rect crop, int maximum)
    {
        var x = (float)(pixels.Width * crop.X);
        var y = (float)(pixels.Height * crop.Y);
        var width = (float)(pixels.Width * crop.Width);
        var height = (float)(pixels.Height * crop.Height);
        var scale = Math.Min(1, maximum / Math.Max(width, height));
        using var target = new SKBitmap(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
        using var canvas = new SKCanvas(target);
        using var original = SKImage.FromBitmap(pixels);
        canvas.DrawImage(original, SKRect.Create(x, y, width, height), SKRect.Create(target.Width, target.Height),
            new SKSamplingOptions(SKFilterMode.Linear));
        canvas.Flush();
        using var png = target.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
