// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Linq;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    internal RasterExportScene CaptureRasterExport(RasterExportScope scope, Guid? layerId = null) =>
        RasterExportScene.Capture(_viewModel!.Document, scope, _selectionService.GetSelectedShapes().ToArray(), layerId, CreateShapeControl);

    private bool _rasterExportPending;
    private async void OnExportRasterClick(object? sender, RoutedEventArgs e)
    {
        if (_rasterExportPending || _viewModel == null) return;
        _rasterExportPending=true;
        try
        {
            EndImagePreview(true);
            var layers = _viewModel.Document.Layers.ToArray();
            ComboBox Choice(string name, string[] choices, int selected = 0) => new()
            { Name = name, ItemsSource = choices, SelectedIndex = selected, HorizontalAlignment = HorizontalAlignment.Stretch };
            var scope = Choice("RasterExportScope", new[] { "Document", "Sélection", "Calque" });
            var layer = Choice("RasterExportLayer", layers.Select(l => l.Name).ToArray(), Array.FindIndex(layers, l => l.Id == _viewModel.Document.ActiveLayer.Id));
            var format = Choice("RasterExportFormat", new[] { "PNG", "JPEG / JPG", "WebP" });
            bool texture=layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).OfType<ImageShape>().Any(i=>i.SourceFormat==DocumentFormat.Dds);
            var preset = Choice("RasterExportDpiPreset", new[] { WindowUx.Text("Quality.Standard"), WindowUx.Text("Quality.Good"), WindowUx.Text("Quality.High"), WindowUx.Text("Quality.VeryHigh"), WindowUx.Text("Quality.Custom") }, texture?0:2);
            var dpi = new NumericUpDown { Name = "RasterExportDpi", Minimum = 1, Maximum = 2400, Value = texture?96:300, Increment = 1, FormatString = "0.###" };
            var background = Choice("RasterExportBackground", new[] { "Transparent", "Blanc", "Couleur" });
            var color = new CompactColorPickerControl { Name = "RasterExportColor", ColorHex = "#FFFFFF" }; color.SetCaption("Fond d'export");
            var quality = new NumericUpDown { Name = "RasterExportQuality", Minimum = 1, Maximum = 100, Value = RasterExportOptions.DefaultQuality };
            var qualityLabel = WindowUx.Heading("Export.Compression", "Help.ImageCompression");
            var notice = new TextBlock { Name = "RasterExportNotice", TextWrapping = TextWrapping.Wrap };
            var dimensions = new TextBlock { Name = "RasterExportDimensions", TextWrapping = TextWrapping.Wrap };
            var details = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var error = new TextBlock { Name = "RasterExportError", TextWrapping = TextWrapping.Wrap };
            var export = new Button { Name = "RasterExportConfirm", Content = "Exporter", IsDefault = true };
            var cancel = new Button { Content = "Annuler", IsCancel = true };
            var dialog = new Window { Title = "Exporter une image", Width = 440, SizeToContent = SizeToContent.Height,
                CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            RasterExportScene? scene = null;
            RasterExportOptions options = new();
            int capturedScope = -1, capturedLayer = -1;
            var updating = false;
            void Update()
            {
                if (updating) return;
                updating = true;
                try
                {
                    layer.IsVisible = scope.SelectedIndex == 2;
                    color.IsVisible = background.SelectedIndex == 2;
                    dpi.IsVisible = preset.SelectedIndex == 4;
                    quality.IsVisible = qualityLabel.IsVisible = format.SelectedIndex != 0;
                    if (format.SelectedIndex == 1 && background.SelectedIndex == 0)
                    {
                        background.SelectedIndex = 1;
                        notice.Text = WindowUx.Text("Export.JpegBackground");
                    }
                    else if (format.SelectedIndex != 1) notice.Text = "";
                    options = new RasterExportOptions { Format = (RasterExportFormat)format.SelectedIndex, TextureSurface=texture,
                        Dpi = (double)(dpi.Value ?? 0), Background = (RasterExportBackground)background.SelectedIndex,
                        BackgroundColor = VectorColor.Parse(color.ColorHex), Quality = (int)(quality.Value ?? 0) };
                    if (scene == null || capturedScope != scope.SelectedIndex || capturedLayer != layer.SelectedIndex)
                    {
                        scene = CaptureRasterExport((RasterExportScope)scope.SelectedIndex, layer.SelectedIndex >= 0 ? layers[layer.SelectedIndex].Id : null);
                        capturedScope = scope.SelectedIndex; capturedLayer = layer.SelectedIndex;
                    }
                    var size = scene.Measure(options);
                    dimensions.Text = WindowUx.Format("Export.Dimensions", scope.SelectedItem!, format.SelectedItem!,
                        size.WidthMm.ToString("0.######", CultureInfo.CurrentCulture), size.HeightMm.ToString("0.######", CultureInfo.CurrentCulture), size.Width, size.Height);
                    details.Text = WindowUx.Format("Export.ImageDetails", size.Dpi.ToString("0.###", CultureInfo.CurrentCulture),
                        background.SelectedItem!, (size.EstimatedBytes / 1048576d).ToString("0.#", CultureInfo.CurrentCulture));
                    error.Text = ""; export.IsEnabled = true;
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
                { error.Text = ex.Message; dimensions.Text = ""; export.IsEnabled = false; }
                finally { updating = false; }
            }
            scope.SelectionChanged += (_, _) => Update(); layer.SelectionChanged += (_, _) => Update();
            format.SelectionChanged += (_, _) => Update(); background.SelectionChanged += (_, _) => Update();
            color.PropertyChanged += (_, args) => { if (args.Property == CompactColorPickerControl.ColorHexProperty) Update(); };
            preset.SelectionChanged += (_, _) => { if (preset.SelectedIndex is >= 0 and < 4) dpi.Value = new[] { 96m, 150m, 300m, 600m }[preset.SelectedIndex]; };
            dpi.ValueChanged += (_, _) =>
            {
                var values = new[] { 96m, 150m, 300m, 600m };
                var index = Array.IndexOf(values, dpi.Value ?? 0); preset.SelectedIndex = index < 0 ? 4 : index; Update();
            };
            quality.ValueChanged += (_, _) => Update();
            cancel.Click += (_, _) => dialog.Close(false); export.Click += (_, _) => dialog.Close(true);
            dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 8, Children =
            { new TextBlock { Text = "Zone" }, scope, layer, WindowUx.Heading("Export.Format", "Help.ImageFormat"), format,
                WindowUx.Heading("Quality.Title", "Help.Quality"), preset, dpi, WindowUx.Heading("Export.Background", "Help.ImageBackground"), background, color,
                notice, qualityLabel, quality, dimensions, new Expander { Header = WindowUx.Text("Window.Details"), Content = details }, error,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10, Children = { cancel, export } } } };
            Update();
            WindowUx.Prepare(dialog);
            if (!await dialog.ShowDialog<bool>(this) || scene == null) return;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Exporter une image",
                SuggestedFileName = "dessin" + options.Extension, DefaultExtension = options.Extension[1..], ShowOverwritePrompt = false,
                FileTypeChoices = new[] { new FilePickerFileType(options.Format.ToString()) { Patterns = options.Format == RasterExportFormat.Jpeg
                    ? new[] { "*.jpg", "*.jpeg" } : new[] { "*" + options.Extension } } } });
            if (file == null) return;
            var path = file.Path.LocalPath;
            var extension = Path.GetExtension(path);
            if (!extension.Equals(options.Extension, StringComparison.OrdinalIgnoreCase) && !(options.Format == RasterExportFormat.Jpeg && extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)))
            {
                path += options.Extension;
            }
            var replace=File.Exists(path);
            if (replace && !await ConfirmOdlOverwrite(path)) return;
            await scene.WriteAsync(path, options,replace);
        }
        catch (Exception ex) { await ShowMessage("Erreur d'export image", ex.Message); }
        finally { _rasterExportPending=false; }
    }
}
