// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class PersonalPaletteDialog : Window
{
    private static readonly FilePickerFileType PaletteFile = new("Palette ODL") { Patterns = ["*.odlpalette.json"] };
    private readonly PersonalPaletteStore _store;
    private readonly Func<ImagePixels?>? _selectedImage;
    private readonly ComboBox _palettes = new() { DisplayMemberBinding = new Avalonia.Data.Binding(nameof(ColorPalette.Name)) };
    private readonly TextBox _name = new() { Name = "PersonalPaletteName" };
    private readonly TextBox _colors = new() { Name = "PersonalPaletteColors", AcceptsReturn = true, MinHeight = 85, TextWrapping = TextWrapping.Wrap };
    private readonly NumericUpDown _count = new()
    {
        Name = "PersonalPaletteExtractionCount", Minimum = 1, Maximum = RasterVectorization.MaximumDominantColors,
        Value = 8, Increment = 1, FormatString = "0", Width = 104
    };
    private readonly ListBox _preview = new() { Name = "PersonalPalettePreview", MaxHeight = 104 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly CancellationTokenSource _lifetime = new();
    private string? _selectedId;
    private bool _refreshing, _busy;
    internal string? SelectedId => _selectedId;

    internal PersonalPaletteDialog(PersonalPaletteStore store, string? selected, string? seed, Func<ImagePixels?>? selectedImage)
    {
        _store = store;
        _selectedImage = selectedImage;
        Title = WindowUx.Text("PersonalPalettes.Manage");
        Name = "PersonalPaletteDialog";
        Width = 530;
        // Leave room for swatches that appear after extraction while keeping the file actions visible.
        Height = 670;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var picker = new CompactColorPickerControl
        { Name = "PersonalPaletteSeed", ColorHex = VectorColor.TryParse(seed, out var color) ? color.ToHex() : "#3758A5" };
        var body = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        var pickerRow = new WrapPanel { Children = { picker } };
        var saveRow = new WrapPanel();
        var fileRow = new WrapPanel();
        var extractRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        void ButtonAt(Panel row, string label, Func<Task> command)
        {
            var button = WindowUx.Action("PersonalPalettes." + label, "PersonalPalette" + label);
            button.Margin = new Thickness(0, 0, 6, 4);
            button.Click += async (_, _) => await RunAsync(command);
            row.Children.Add(button);
        }
        static Func<Task> Sync(Action action) => () => { action(); return Task.CompletedTask; };
        ButtonAt(saveRow, "New", Sync(() => { _palettes.SelectedIndex = -1; Select(null); _name.Focus(); }));
        ButtonAt(saveRow, "Save", Sync(() =>
        {
            var colors = _colors.Text?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
            var palette = _store.Save(_selectedId, _name.Text ?? "", colors);
            Reload(palette.Id);
            _status.Text = WindowUx.Text("PersonalPalettes.Saved");
        }));
        ButtonAt(saveRow, "Delete", async () =>
        {
            if (_selectedId is not { } id) return;
            if (!await PersonalLibraryEntryDialog.Confirm(this, WindowUx.Text("PersonalPalettes.Delete") + " " + _name.Text + " ?")) return;
            _store.Delete(id);
            Reload(null);
        });
        ButtonAt(pickerRow, "Add", Sync(() => AddColors([picker.ColorHex])));
        var harmonies = new ComboBox
        {
            Name = "PersonalPaletteHarmony",
            ItemsSource = new[] { "Complementary", "Analogous", "Triadic" }.Select(key => WindowUx.Text("PersonalPalettes." + key)).ToArray(),
            SelectedIndex = 0, Margin = new Thickness(0, 0, 6, 4)
        };
        pickerRow.Children.Add(harmonies);
        ButtonAt(pickerRow, "Harmony", Sync(() => AddColors(Harmony(VectorColor.Parse(picker.ColorHex), harmonies.SelectedIndex))));
        var countLabel = WindowUx.Label("PersonalPalettes.ExtractionCount");
        countLabel.Margin = new Thickness(0, 0, 6, 4);
        _count.Margin = new Thickness(0, 0, 6, 4);
        _count.Bind(Avalonia.Automation.AutomationProperties.NameProperty,
            new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PersonalPalettes.ExtractionCount"));
        extractRow.Children.Add(countLabel);
        extractRow.Children.Add(_count);
        ButtonAt(extractRow, "Extract", ExtractAsync);
        ButtonAt(fileRow, "Import", ImportAsync);
        ButtonAt(fileRow, "Export", ExportAsync);
        _palettes.SelectionChanged += (_, _) => { if (!_refreshing) Select(_palettes.SelectedItem as ColorPalette); };
        var close = WindowUx.Action("PersonalPalettes.Close", isCancel: true);
        close.Click += (_, _) => Close();
        body.Children.Add(_palettes);
        body.Children.Add(saveRow);
        body.Children.Add(WindowUx.Label("Library.Name"));
        body.Children.Add(_name);
        body.Children.Add(WindowUx.Label("PersonalPalettes.Colors"));
        body.Children.Add(_colors);
        _preview.ItemTemplate = new FuncDataTemplate<string[]>((row, _) =>
        {
            if (row == null) return null;
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var color in row)
            {
                var swatch = new Border { Width = 30, Height = 22, Background = Brush.Parse(color) };
                ToolTip.SetTip(swatch, color);
                Avalonia.Automation.AutomationProperties.SetName(swatch, color);
                strip.Children.Add(swatch);
            }
            return strip;
        });
        _colors.TextChanged += (_, _) => RefreshPreview();
        _preview.IsVisible = false;
        body.Children.Add(_preview);
        body.Children.Add(pickerRow);
        body.Children.Add(extractRow);
        body.Children.Add(fileRow);
        body.Children.Add(_status);
        body.Children.Add(close);
        Content = body;
        Closed += (_, _) => { _lifetime.Cancel(); _lifetime.Dispose(); };
        Opened += async (_, _) => await RunAsync(Sync(() => Reload(selected)));
        WindowUx.Prepare(this);
    }

    private async Task RunAsync(Func<Task> work)
    {
        if (_busy) return;
        _busy = true;
        _status.Text = "";
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (Exception error) when (PersonalPaletteStore.IsFileError(error)) { if (IsVisible) _status.Text = error.Message; }
        finally { _busy = false; }
    }

    private void Reload(string? select)
    {
        var palettes = _store.List();
        var target = palettes.FirstOrDefault(palette => palette.Id == select);
        _refreshing = true;
        try { _palettes.ItemsSource = palettes; _palettes.SelectedItem = target; }
        finally { _refreshing = false; }
        Select(target);
    }

    private void Select(ColorPalette? palette)
    {
        _selectedId = palette?.Id;
        _name.Text = palette?.Name ?? "";
        _colors.Text = palette == null ? "" : string.Join(" ", palette.Colors);
    }

    private void AddColors(string[] colors)
    {
        var current = _colors.Text?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
        _colors.Text = string.Join(" ", current.Concat(colors).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private void RefreshPreview()
    {
        var tokens = _colors.Text?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
        var rows = tokens.Where(token => VectorColor.TryParse(token, out _)).Chunk(12).ToArray();
        _preview.ItemsSource = rows;
        _preview.IsVisible = rows.Length > 0;
    }

    internal static string[] Harmony(VectorColor seed, int kind)
    {
        var (hue, saturation, value) = CompactColorPickerControl.ToHsv(seed);
        double[] shifts = kind switch { 1 => [-30, 30], 2 => [120, 240], _ => [180] };
        return new[] { seed.ToHex() }.Concat(shifts.Select(shift =>
            CompactColorPickerControl.FromHsv((hue + shift + 360) % 360, saturation, value, seed.A).ToHex()))
            .Distinct().ToArray();
    }

    private async Task ExtractAsync()
    {
        if (_count.Value is not { } requested || requested is < 1 or > RasterVectorization.MaximumDominantColors ||
            requested != decimal.Truncate(requested))
        {
            _status.Text = WindowUx.Text("PersonalPalettes.InvalidExtractionCount");
            return;
        }
        var token = _lifetime.Token;
        var image = _selectedImage?.Invoke();
        if (image == null)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = WindowUx.Text("PersonalPalettes.Extract"),
                FileTypeFilter = [new FilePickerFileType("Images")
                { Patterns = new RasterImporter().SupportedExtensions.Select(extension => "*" + extension).ToArray() }]
            });
            if (files.Count == 0) return;
            var path = files[0].TryGetLocalPath() ?? throw new IOException("Choisissez une image locale.");
            image = await Task.Run(() => new RasterImporter().Import(path).ActiveLayer.Shapes.OfType<ImageShape>().Single().Pixels, token);
        }
        _status.Text = WindowUx.Text("Library.Working");
        var colors = await Task.Run(() => RasterVectorization.DominantColors(image, (int)requested, token), token);
        token.ThrowIfCancellationRequested();
        AddColors(colors);
        _status.Text = colors.Length == 0 ? WindowUx.Text("PersonalPalettes.NoColors") : "";
    }

    private async Task ImportAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new()
        { Title = WindowUx.Text("PersonalPalettes.Import"), FileTypeFilter = [PaletteFile] });
        if (files.Count == 0) return;
        var count = _store.Import(files[0].TryGetLocalPath() ?? throw new IOException("Choisissez un fichier local."));
        Reload(_selectedId);
        _status.Text = WindowUx.Format("PersonalPalettes.Imported", count);
    }

    private async Task ExportAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = WindowUx.Text("PersonalPalettes.Export"), SuggestedFileName = "Palettes.odlpalette.json",
            FileTypeChoices = [PaletteFile]
        });
        if (file == null) return;
        _store.Export(file.TryGetLocalPath() ?? throw new IOException("Choisissez un fichier local."));
        _status.Text = WindowUx.Text("Library.BackupWritten");
    }
}
