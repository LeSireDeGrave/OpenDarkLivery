// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    private bool _referencePanelGuide;
    private Bitmap? _uvReference;
    private Image? _uvOverlayVisual;
    private double _uvReferenceOpacity = .78;
    private Control? _referenceOptions;

    private Control CreateReferenceOptions(Document document, LiveryProject project)
    {
        var guide = document.Layers.FirstOrDefault(layer => layer.Id == project.GuideLayer);
        var toggle = new Button { Content = "UV" };
        var opacity = new Slider { Minimum = 0, Maximum = 100, Value = _uvReferenceOpacity * 100,
            Width = 78, VerticalAlignment = VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(opacity, "Opacité UV");
        ToolTip.SetTip(opacity, "Opacité UV");
        toggle.Click += (_, _) =>
        {
            if (guide == null) return;
            _objectBrowser?.ToggleLayerVisibility(guide);
            if (!guide.IsVisible && _artworkView == ArtworkView.TemplateUv) ShowStudioCreation();
        };
        opacity.ValueChanged += (_, _) =>
        {
            _uvReferenceOpacity = opacity.Value / 100;
            if (_uvOverlayVisual != null) _uvOverlayVisual.Opacity = _uvReferenceOpacity;
        };
        void Refresh()
        {
            var visible = guide?.IsVisible == true;
            toggle.Classes.Set("accent", visible);
            var caption = visible ? "Masquer les UV" : "Afficher les UV";
            Avalonia.Automation.AutomationProperties.SetName(toggle, caption);
            ToolTip.SetTip(toggle, caption);
        }
        if (guide != null)
        {
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (e.PropertyName == nameof(ILayer.IsVisible)) Refresh();
            };
            toggle.AttachedToVisualTree += (_, _) => { guide.PropertyChanged += changed; Refresh(); };
            toggle.DetachedFromVisualTree += (_, _) => guide.PropertyChanged -= changed;
        }
        Refresh();
        var options = LiveryRow(toggle, opacity);
        options.IsEnabled = LiveryTextures.ArtworkGuide(document, project) != null;
        if (!options.IsEnabled) ToolTip.SetTip(options, "Guide UV indisponible.");
        return options;
    }

    private void ClearCreationReference()
    {
        if (_uvOverlayVisual != null) _uvOverlayVisual.Source = null;
        _uvOverlayVisual = null;
        _referenceSource = null;
        _uvReference?.Dispose();
        _uvReference = null;
    }

    private void AddCreationReference(List<Control> visuals)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document || IsFinalArtworkPreview
            || (_artworkView == ArtworkView.Creation && _workshopDisplay != WorkshopDisplay.Composition)
            || document.Layers.FirstOrDefault(layer => layer.Id == project.GuideLayer)?.IsVisible != true) return;
#if ODL_STUDIO_PRODUCT
        // AdoptOdl publishes before the Studio attaches its material-specific UV guide.
        // Avoid allocating an entire temporary atlas which would be discarded immediately.
        if (project.Game=="studio3d" && _opening007!=null && _studio007==null) return;
#endif
        var pixels = LiveryTextures.ArtworkGuide(document, project);
        if (pixels == null) return;
#if ODL_STUDIO_PRODUCT
        if(_studio007 is {Car.Islands:{} map} studio && studio.Doc==document){
            var settings=studio.Settings;
            pixels=map.Guide(settings);

        }
#endif
        var lightInk = CanvasViewport.BoundsOverlay.DocumentBackgroundBrush is ISolidColorBrush background &&
            WorkspaceBoundsOverlay.IsDarkPaint(background.Color);
        if (_artworkView == ArtworkView.Creation && project.Paint is { Origin: "Free" } paint
            && document.Layers.FirstOrDefault(layer => layer.Id == paint.Layer) is { IsVisible: true } paintLayer
            && paintLayer.Shapes.FirstOrDefault()?.VisualStyle.Opacity >= .65)
            lightInk = WorkspaceBoundsOverlay.IsDarkPaint(Color.Parse(paint.Color));
        var panelGuide = project.Game == "studio3d" && _liveryMeshDocument == document.OdlId
            && _liveryMesh?.Sha256 == project.Model?.Sha256 && _liveryMesh?.Faces.Any(face => face.Panel != null) == true;
        if (!ReferenceEquals(pixels, _referenceSource) || lightInk != _referenceLightInk || panelGuide != _referencePanelGuide)
        {
            ClearCreationReference();
            _referenceSource = pixels;
            _referenceLightInk = lightInk;
            _referencePanelGuide = panelGuide;
        }
        var view = _uvOverlayVisual ??= new Image { Name = "UvContours", IsHitTestVisible = false, Stretch = Stretch.Fill };
        #if ODL_STUDIO_PRODUCT
        if(_studio007?.Car.Islands!=null)
            view.Source=_uvReference??=new Bitmap(new System.IO.MemoryStream(LiveryTextures.EncodePng(pixels.Width,pixels.Height,pixels.CopyRgba())));
        else
#endif
        view.Source = _uvReference ??= BuildUvReference(pixels, lightInk, panelGuide);
        view.Opacity = _uvReferenceOpacity;
        var page = document.PageBounds;
        view.Width = page.Width;
        view.Height = page.Height;
        Canvas.SetLeft(view, page.MinX);
        Canvas.SetTop(view, page.MinY);
        visuals.Add(view);
    }

    private static Bitmap BuildUvReference(ImagePixels pixels, bool lightInk, bool panelGuide)
    {
        var rgba = pixels.Rgba;
        if (panelGuide)
        {
            using var guide = new MemoryStream(LiveryTextures.EncodePng(pixels.Width, pixels.Height, rgba));
            return new Bitmap(guide);
        }
        var output = new byte[rgba.Length];
        var matte = GuideHasOpaqueMatte(rgba, pixels.Width, pixels.Height);
        var (red, green, blue) = lightInk ? (233, 233, 233) : (30, 82, 110);
        for (var i = 0; i < rgba.Length; i += 4)
        {
            output[i] = (byte)red;
            output[i + 1] = (byte)green;
            output[i + 2] = (byte)blue;
            output[i + 3] = GuideInk(rgba, i, matte);
        }
        using var stream = new MemoryStream(LiveryTextures.EncodePng(pixels.Width, pixels.Height, output));
        return new Bitmap(stream);
    }

    private static bool GuideHasOpaqueMatte(ReadOnlySpan<byte> rgba, int width, int height) =>
        rgba[3] >= 240 && rgba[(width - 1) * 4 + 3] >= 240 && rgba[^1] >= 240 && rgba[(height - 1) * width * 4 + 3] >= 240;

    private static byte GuideInk(ReadOnlySpan<byte> rgba, int offset, bool matte)
    {
        var contrast = matte ? Math.Max(Math.Abs(rgba[offset] - rgba[0]),
            Math.Max(Math.Abs(rgba[offset + 1] - rgba[1]), Math.Abs(rgba[offset + 2] - rgba[2]))) : 255;
        return (byte)(rgba[offset + 3] * contrast / 255);
    }
}
