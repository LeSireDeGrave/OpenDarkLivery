// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _bitmapConversionOpen;
    private bool CanConvertSelectionToBitmap() => !_bitmapConversionOpen && _viewModel != null && ShellCanTransform() &&
        BitmapConversionService.CanConvert(_viewModel.Document, _selectionService.GetSelectedShapes());

    private void BindBitmapMenus(UiCommand command, params MenuItem[] menus)
    {
        BindFlattenMenus(command, menus);
        void ExplainAvailability()
        {
            var reason = _viewModel == null ? WindowUx.Text("Bitmap.Title") :
                BitmapConversionService.UnavailableReason(_viewModel.Document, _selectionService.GetSelectedShapes());
            foreach (var menu in menus)
            {
                ToolTip.SetShowOnDisabled(menu, true);
                ToolTip.SetTip(menu, reason ?? WindowUx.Text("Bitmap.Title"));
            }
        }
        command.CanExecuteChanged += (_, _) => ExplainAvailability();
        ExplainAvailability();
    }

    private async Task ConvertSelectionToBitmapAsync()
    {
        if (!CanConvertSelectionToBitmap()) return;
        _bitmapConversionOpen = true;
        IDocument? observedDocument = null;
        EventHandler? observedChange = null;
        try
        {
            EndImagePreview(true);
            var document = _viewModel!.Document;
            var documentChanged = false;
            observedDocument = document;
            observedChange = (_, _) => documentChanged = true;
            document.StateChanged += observedChange;
            var sources = BitmapConversionService.Roots(_selectionService.GetSelectedShapes());
            var states = sources.SelectMany(GroupHierarchy.Nodes).Select(s => (Shape: s, State: ShapeStateCapture.Capture(s))).ToArray();
            var batch = new BitmapConversionBatch(document, sources, CreateShapeControl);
            var bounds = batch.Bounds;
            using var cancelToken = new CancellationTokenSource();
            var token = cancelToken.Token;
            var dialog = WindowUx.Dialog("Bitmap.Title", 580);
            dialog.Height = 800;
            var dpi = new NumericStepperControl { Name = "BitmapDpi", Text = "300", Minimum = .000001, Step = 1 };
            var width = new NumericStepperControl { Name = "BitmapWidth", Minimum = 1, Step = 1 };
            var height = new NumericStepperControl { Name = "BitmapHeight", Minimum = 1, Step = 1 };
            var background = WindowUx.Choice("BitmapBackground", "Bitmap.Transparent", "Bitmap.White", "Bitmap.Color");
            var color = new CompactColorPickerControl { Name = "BitmapColor", ColorHex = "#FFFFFF", IsVisible = false };
            color.SetCaption(WindowUx.Text("Bitmap.Background"));
            var keep = new CheckBox { Name = "BitmapKeepOriginals", Content = WindowUx.Text("Bitmap.Keep"), IsChecked = true };
            var dimensions = new TextBlock { Name = "BitmapDimensions", TextWrapping = TextWrapping.Wrap };
            var memory = new TextBlock { Name = "BitmapMemory", TextWrapping = TextWrapping.Wrap };
            var outputCount = new TextBlock { Name = "BitmapOutputCount", TextWrapping = TextWrapping.Wrap,
                Text = WindowUx.Format("Bitmap.OutputCount", batch.Count) };
            var error = new TextBlock { Name = "BitmapError", TextWrapping = TextWrapping.Wrap };
            var preview = new Image { Name = "BitmapPreview", Height = 180, Stretch = Stretch.Uniform };
            var previewButton = WindowUx.Action("Bitmap.Preview", "BitmapPreviewButton");
            var apply = WindowUx.Action("Bitmap.Apply", "BitmapApply", isDefault: true);
            var cancel = WindowUx.Action("Action.Cancel", "BitmapCancel", isCancel: true);
            Bitmap? previewBitmap = null;
            BitmapConversionOptions? options = null;
            var updating = false;
            var busy = false;
            var previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            previewTimer.Tick += (_, _) => { previewTimer.Stop(); RefreshPreview(); };
            bool Read(NumericStepperControl editor, out double value) =>
                double.TryParse(editor.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) && double.IsFinite(value) && value > 0;
            void Update(string source)
            {
                if (updating || busy) return;
                updating = true;
                try
                {
                    options = null;
                    preview.Source = null; preview.IsVisible = false;
                    previewBitmap?.Dispose(); previewBitmap = null;
                    color.IsVisible = background.SelectedIndex == 2;
                    if (!Read(source == "width" ? width : source == "height" ? height : dpi, out var value))
                        throw new ArgumentException(WindowUx.Text("Bitmap.Invalid"));
                    var resolution = source == "width" ? value * 25.4 / bounds.Width : source == "height" ? value * 25.4 / bounds.Height : value;
                    var candidate = new BitmapConversionOptions { Dpi = resolution, Background = (RasterExportBackground)background.SelectedIndex,
                        BackgroundColor = VectorColor.Parse(color.ColorHex) };
                    var estimate = batch.Measure(candidate);
                    // The frame may contain large empty gaps: it is not one allocated bitmap.
                    var frameWidth = Math.Max(1, Math.Round(bounds.Width * resolution / 25.4, MidpointRounding.AwayFromZero));
                    var frameHeight = Math.Max(1, Math.Round(bounds.Height * resolution / 25.4, MidpointRounding.AwayFromZero));
                    dpi.Text = resolution.ToString(resolution < .001 ? "G8" : "0.###", CultureInfo.CurrentCulture);
                    width.Text = frameWidth.ToString("0", CultureInfo.CurrentCulture); height.Text = frameHeight.ToString("0", CultureInfo.CurrentCulture);
                    dimensions.Text = WindowUx.Format("Bitmap.Dimensions", bounds.Width.ToString("0.######"), bounds.Height.ToString("0.######"), frameWidth, frameHeight);
                    memory.Text = WindowUx.Format("Bitmap.Memory", (estimate.PixelBytes / 1048576d).ToString("0.0"),
                        (estimate.PeakBytes / 1048576d).ToString("0.0"), (RasterMemoryBudget.CurrentBudget() / 1048576d).ToString("0.0"));
                    RasterMemoryBudget.Ensure(estimate.PeakBytes);
                    options = candidate; error.Text = "";
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or OverflowException) { error.Text = ex.Message; }
                finally
                {
                    apply.IsEnabled = options != null; previewButton.IsEnabled = options != null; updating = false;
                    previewTimer.Stop(); if (options != null) previewTimer.Start();
                }
            }
            Control NumericRow(string label, NumericStepperControl editor)
            {
                editor.Width = editor.MaxWidth = 180;
                editor.HorizontalAlignment = HorizontalAlignment.Stretch;
                editor.Margin = new Thickness(0, 0, 8, 0);
                // Units are already in each row's label. Hide the redundant unit
                // column so the shared stepper fits a narrow scrollable body.
                editor.FindControl<TextBlock>("UnitLabel")!.IsVisible = false;
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
                var slider = new Slider { Minimum = 1, Maximum = 1200, Value = 300 };
                var synchronizing = false;
                slider.PropertyChanged += (_, e) =>
                {
                    if (e.Property != Slider.ValueProperty || synchronizing) return;
                    editor.Text = Math.Round(slider.Value).ToString(CultureInfo.CurrentCulture);
                };
                editor.PropertyChanged += (_, e) =>
                {
                    if (e.Property != NumericStepperControl.TextProperty || !Read(editor, out var value)) return;
                    synchronizing = true;
                    try { slider.Maximum = Math.Max(1200, value); slider.Value = value; }
                    finally { synchronizing = false; }
                };
                row.Children.Add(slider); Grid.SetColumn(editor, 1); row.Children.Add(editor);
                return new StackPanel { Spacing = 3, Children = { WindowUx.Label(label), row } };
            }
            var dpiRow = NumericRow("Bitmap.Dpi", dpi);
            var widthRow = NumericRow("Bitmap.Width", width);
            var heightRow = NumericRow("Bitmap.Height", height);
            dpi.PropertyChanged += (_, e) => { if (e.Property == NumericStepperControl.TextProperty) Update("dpi"); };
            width.PropertyChanged += (_, e) => { if (e.Property == NumericStepperControl.TextProperty) Update("width"); };
            height.PropertyChanged += (_, e) => { if (e.Property == NumericStepperControl.TextProperty) Update("height"); };
            background.SelectionChanged += (_, _) => Update("dpi");
            keep.IsCheckedChanged += (_, _) => Update("dpi");
            color.PropertyChanged += (_, e) => { if (e.Property == CompactColorPickerControl.ColorHexProperty) Update("dpi"); };
            void RefreshPreview()
            {
                previewTimer.Stop();
                if (options is null || busy || token.IsCancellationRequested) return;
                try
                {
                    using var stream = new MemoryStream(batch.Preview(document, options, keep.IsChecked == true, CreateShapeControl));
                    preview.Source = null; previewBitmap?.Dispose();
                    previewBitmap = new Bitmap(stream); preview.Source = previewBitmap; preview.IsVisible = true;
                }
                catch (Exception ex) { error.Text = ex.Message; }
            }
            previewButton.Click += (_, _) => RefreshPreview();
            cancel.Click += (_, _) => { cancelToken.Cancel(); dialog.Close(); };
            dialog.Closed += (_, _) => { previewTimer.Stop(); cancelToken.Cancel(); };
            apply.Click += async (_, _) =>
            {
                if (options is null || busy) return;
                var requested = options;
                var keepOriginals = keep.IsChecked == true;
                busy = true; apply.IsEnabled = previewButton.IsEnabled = false;
                dpiRow.IsEnabled = widthRow.IsEnabled = heightRow.IsEnabled = background.IsEnabled = color.IsEnabled = keep.IsEnabled = false;
                error.Text = WindowUx.Text("Bitmap.Working");
                try
                {
                    // Yield so Cancel is usable before the synchronous Avalonia render.
                    await Task.Delay(1, token);
                    var estimate = batch.Measure(requested);
                    using var reservation = RasterMemoryBudget.Reserve(estimate.PeakBytes);
                    var images = await batch.RenderAsync(requested, WindowUx.Text("Bitmap.ImageName"), token);
                    token.ThrowIfCancellationRequested();
                    if (documentChanged || !ReferenceEquals(_viewModel?.Document, document) || states.Any(s => !s.State.StateEquals(ShapeStateCapture.Capture(s.Shape))))
                        throw new InvalidOperationException(WindowUx.Text("Bitmap.Changed"));
                    // Use the existing exact persistence preflight before touching originals.
                    if (document is Document nativeDocument) nativeDocument.ValidateImageImports(images);
                    // Process any Cancel/input queued during the synchronous renderer
                    // or persistence preflight before the atomic document mutation.
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    token.ThrowIfCancellationRequested();
                    if (documentChanged || !ReferenceEquals(_viewModel?.Document, document) || states.Any(s => !s.State.StateEquals(ShapeStateCapture.Capture(s.Shape))))
                        throw new InvalidOperationException(WindowUx.Text("Bitmap.Changed"));
                    var command = BitmapConversionService.Prepare(document, sources, images, keepOriginals, SelectHistoryShapes);
                    ExitPathEditing(); command.Execute(); document.History.Record(command);
                    _objectBrowser?.RefreshTree(); _shapeProperties?.Refresh(); UpdateSelectionUI(); RedrawShapes();
                    dialog.Close();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { if (dialog.IsVisible) error.Text = ex.Message; }
                finally
                {
                    busy = false;
                    dpiRow.IsEnabled = widthRow.IsEnabled = heightRow.IsEnabled = background.IsEnabled = color.IsEnabled = keep.IsEnabled = true;
                    apply.IsEnabled = previewButton.IsEnabled = options != null;
                }
            };
            dialog.Content = new StackPanel { Margin = new Thickness(18), Spacing = 8, Children =
            {
                dpiRow, widthRow, heightRow, dimensions, outputCount, memory, WindowUx.Label("Bitmap.Background"), background, color, keep,
                previewButton, WindowUx.Label("Bitmap.PreviewNote"), preview, error,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancel, apply } }
            } };
            Update("dpi"); RefreshPreview(); WindowUx.Prepare(dialog);
            await dialog.ShowDialog(this);
            preview.Source = null; previewBitmap?.Dispose();
        }
        catch (Exception ex) { await ShowMessage(WindowUx.Text("Bitmap.Title"), ex.Message); }
        finally
        {
            if (observedDocument != null && observedChange != null) observedDocument.StateChanged -= observedChange;
            _bitmapConversionOpen = false; UpdateShellContext();
        }
    }

}
