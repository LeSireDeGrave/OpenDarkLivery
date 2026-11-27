// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private ImagePixels? _referenceSource;
    private bool _referenceLightInk;
    private Bitmap? _bodyReference;
    private Bitmap? _uvReference;
    private Image? _referenceVisual;
    private Image? _uvOverlayVisual;
    private bool _showBodyReference = true;
    private double _bodyReferenceOpacity = .35;
    private Control? _referenceOptions;

    private Control CreateReferenceOptions(bool available)
    {
        var toggle = new CheckBox { Content = "Fond de référence", IsChecked = _showBodyReference };
        ToolTip.SetTip(toggle, "Carrosserie atténuée et non sélectionnable");
        var opacity = new Slider { Minimum = 0, Maximum = 100, Value = _bodyReferenceOpacity * 100,
            TickFrequency = 5, IsSnapToTickEnabled = true, Width = 132, VerticalAlignment = VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(opacity, "Opacité du fond de référence");
        var percentage = new TextBlock { Text = $"{opacity.Value:0} %", VerticalAlignment = VerticalAlignment.Center, MinWidth = 42 };
        toggle.IsCheckedChanged += (_, _) =>
        {
            _showBodyReference = toggle.IsChecked == true;
            if (_referenceVisual != null) _referenceVisual.IsVisible = _showBodyReference;
        };
        opacity.ValueChanged += (_, _) =>
        {
            _bodyReferenceOpacity = opacity.Value / 100;
            percentage.Text = $"{opacity.Value:0} %";
            if (_referenceVisual != null) _referenceVisual.Opacity = _bodyReferenceOpacity;
        };
        var options = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { toggle, opacity, percentage } };
        options.IsEnabled = available;
        if (!available) ToolTip.SetTip(options, "Le projet ne contient pas de guide UV compatible.");
        return options;
    }

    private void ClearCreationReference()
    {
        if (_referenceVisual != null) _referenceVisual.Source = null;
        if (_uvOverlayVisual != null) _uvOverlayVisual.Source = null;
        _referenceVisual = null;
        _uvOverlayVisual = null;
        _referenceSource = null;
        _bodyReference?.Dispose();
        _uvReference?.Dispose();
        _bodyReference = _uvReference = null;
    }

    private void AddCreationReference(List<Control> visuals, bool overlay)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document || IsFinalArtworkPreview ||
            overlay && _artworkView != ArtworkView.TemplateUv) return;
        var pixels = LiveryTextures.TechnicalImage(document, project.GuideLayer, project.GuideHash);
        var lightInk = CanvasViewport.BoundsOverlay.DocumentBackgroundBrush is ISolidColorBrush background &&
            WorkspaceBoundsOverlay.IsDarkPaint(background.Color);
        if (!ReferenceEquals(pixels, _referenceSource) || lightInk != _referenceLightInk)
        {
            ClearCreationReference();
            _referenceSource = pixels;
            _referenceLightInk = lightInk;
        }
        if (pixels == null) return;
        var bitmap = overlay ? _uvReference ??= BuildReference(pixels, true, lightInk)
            : _bodyReference ??= BuildReference(pixels, false, lightInk);
        ref var slot = ref (overlay ? ref _uvOverlayVisual : ref _referenceVisual);
        var view = slot ??= new Image { Name = overlay ? "UvContours" : "CreationReference",
            IsHitTestVisible = false, Stretch = Stretch.Fill };
        view.Source = bitmap;
        view.Opacity = overlay ? .78 : _bodyReferenceOpacity;
        view.IsVisible = overlay || _showBodyReference;
        var page = document.PageBounds;
        view.Width = page.Width;
        view.Height = page.Height;
        Canvas.SetLeft(view, page.MinX);
        Canvas.SetTop(view, page.MinY);
        visuals.Add(view);
    }

    private static Bitmap BuildReference(ImagePixels pixels, bool contours, bool lightInk)
    {
        var factor = Math.Min(1, (contours ? 2048d : 1024d) / Math.Max(pixels.Width, pixels.Height));
        var width = Math.Max(1, (int)Math.Round(pixels.Width * factor));
        var height = Math.Max(1, (int)Math.Round(pixels.Height * factor));
        var rgba = pixels.Rgba;
        var ink = new byte[width * height];
        var matte = rgba[3] >= 240;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var source = ((y * pixels.Height / height) * pixels.Width + x * pixels.Width / width) * 4;
            var contrast = matte ? Math.Max(Math.Abs(rgba[source] - rgba[0]),
                Math.Max(Math.Abs(rgba[source + 1] - rgba[1]), Math.Abs(rgba[source + 2] - rgba[2]))) : 255;
            ink[y * width + x] = (byte)(rgba[source + 3] * contrast / 255);
        }
        var output = new byte[ink.Length * 4];
        var (red, green, blue) = lightInk ? (233, 233, 233) : contours ? (30, 82, 110) : (48, 48, 48);
        // The working backdrop uses local UV density to show the main islands.
        // The UV mode uses the actual lines with their matte removed.
        var sums = contours ? Array.Empty<int>() : new int[(width + 1) * (height + 1)];
        if (!contours)
            for (var y = 0; y < height; y++)
            {
                var row = 0;
                for (var x = 0; x < width; x++)
                {
                    row += ink[y * width + x];
                    sums[(y + 1) * (width + 1) + x + 1] = sums[y * (width + 1) + x + 1] + row;
                }
            }
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var index = y * width + x;
            var alpha = ink[index];
            if (!contours)
            {
                var left = Math.Max(0, x - 7);
                var right = Math.Min(width, x + 8);
                var top = Math.Max(0, y - 7);
                var bottom = Math.Min(height, y + 8);
                var density = sums[bottom * (width + 1) + right] - sums[bottom * (width + 1) + left]
                    - sums[top * (width + 1) + right] + sums[top * (width + 1) + left];
                alpha = (byte)Math.Min(240, density * 12 / ((bottom - top) * (right - left)));
            }
            output[index * 4] = (byte)red;
            output[index * 4 + 1] = (byte)green;
            output[index * 4 + 2] = (byte)blue;
            output[index * 4 + 3] = alpha;
        }
        using var stream = new MemoryStream(LiveryTextures.EncodePng(width, height, output));
        return new Bitmap(stream);
    }
}
