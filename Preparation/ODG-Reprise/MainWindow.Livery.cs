// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
    private static readonly FilePickerFileType LiveryPng = new("Image PNG") { Patterns = ["*.png"] };
    private static readonly FilePickerFileType LiveryPngOrTga = new("Texture PNG ou TGA") { Patterns = ["*.png", "*.tga"] };
    private LiveryObjMesh? _liveryMesh;
    private Guid _liveryMeshDocument;

    private static string? CompanionRegion(string? paint)
    {
        if (paint == null || !string.Equals(Path.GetFileName(paint), "customskin.tga", StringComparison.OrdinalIgnoreCase)) return null;
        var candidate = Path.Combine(Path.GetDirectoryName(paint)!, "customskin_region.tga");
        return File.Exists(candidate) ? candidate : null;
    }

    private static Layer AddTechnicalImage(Document document, ImagePixels pixels, string name, bool visible)
    {
        var page = document.PageBounds;
        var layer = new Layer(name) { IsVisible = visible, IsLocked = true };
        layer.AddShape(new ImageShape(pixels, new Core.Point(page.CenterX, page.CenterY), name: name) { IsLocked = true });
        document.AddLayer(layer);
        return layer;
    }

    private static Window LiveryDialog(string title, out StackPanel body)
    {
        body = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
        var dialog = new Window { Title = title, Width = 660, Height = 650, MinWidth = 420, MinHeight = 340,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new ScrollViewer { Content = body } };
        WindowUx.Prepare(dialog);
        return dialog;
    }

    private static TextBlock LiveryLabel(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    private static TextBox LiveryField(Panel parent, string name, string value)
    {
        var field = new TextBox { Text = value, MaxLength = 256 };
        parent.Children.Add(new StackPanel { Spacing = 4, Children = { LiveryLabel(name), field } });
        return field;
    }
    private static WrapPanel LiveryRow(params Control[] controls)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var control in controls)
        {
            control.Margin = new Thickness(0, 0, 8, 6);
            panel.Children.Add(control);
        }
        return panel;
    }
    private static Button LiveryButton(string text, Action action)
    {
        var button = new Button { Content = text };
        button.Click += (_, _) => action();
        return button;
    }

    private Task<string?> PickLiveryDirectory(string title, string? initialDirectory = null) =>
        PickLiveryDirectory(this, title, initialDirectory);

    internal Func<string, Task<string?>>? LiveryFolderPickerForTests { get; set; }

    private async Task<string?> PickLiveryDirectory(Window owner, string title, string? initialDirectory)
    {
        if (LiveryFolderPickerForTests != null) return await LiveryFolderPickerForTests(title);
        var initial = initialDirectory == null ? null : await owner.StorageProvider.TryGetFolderFromPathAsync(initialDirectory);
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new()
        {
            Title = title, AllowMultiple = false, SuggestedStartLocation = initial
        });
        return folders.Count == 1 ? folders[0].TryGetLocalPath() : null;
    }

    private sealed class LiveryTexturePicker
    {
        private readonly StackPanel _panel;
        internal string? Path { get; private set; }
        internal bool IsVisible { set => _panel.IsVisible = value; }

        internal LiveryTexturePicker(MainWindow owner, Panel parent, string title, bool allowTga = false)
        {
            var selected = LiveryLabel("Aucun fichier");
            _panel = new StackPanel { Spacing = 3, Children = { LiveryLabel(title), LiveryRow(
                LiveryButton(allowTga ? "Choisir une texture…" : "Choisir un PNG…", async () =>
                {
                    try
                    {
                        var top = TopLevel.GetTopLevel(_panel) ?? owner;
                        var files = await top.StorageProvider.OpenFilePickerAsync(new()
                        {
                            Title = title, AllowMultiple = false, FileTypeFilter = [allowTga ? LiveryPngOrTga : LiveryPng]
                        });
                        if (files.Count != 1 || files[0].TryGetLocalPath() is not { } path) return;
                        Path = path;
                        selected.Text = System.IO.Path.GetFileName(path);
                    }
                    catch (Exception ex) { selected.Text = ex.Message; }
                }),
                LiveryButton("Retirer", () => { Path = null; selected.Text = "Aucun fichier"; })), selected } };
            parent.Children.Add(_panel);
        }
    }
}
