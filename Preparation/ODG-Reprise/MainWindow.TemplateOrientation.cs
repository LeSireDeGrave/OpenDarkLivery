// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Control? _templateOrientationButtons;
    private string? _orientationTemplateKey;

    private void RestoreTemplateOrientation(Document? document)
    {
        var key = TemplateOrientationKey(document);
        CanvasViewport.ViewportState.UsePageDisplayOrigin=key!=null;
        if (key == _orientationTemplateKey) return;
        _orientationTemplateKey = key;
        CanvasViewport.SetTemplateOrientationControls(key == null ? null : _templateOrientationButtons ??= CreateTemplateOrientationButtons());
        CanvasViewport.SetViewOrientation(key != null && Application.Current is App app ? app.TemplateOrientation(key) : 0);
    }

    private Control CreateTemplateOrientationButtons()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        row.Children.Add(Button("uv-rotate-left", "Tourner le gabarit de 90° vers la gauche", -1));
        row.Children.Add(Button("uv-rotate-right", "Tourner le gabarit de 90° vers la droite", 1));
        row.Children.Add(Button("uv-rotate-half", "Tourner le gabarit de 180°", 2));
        row.Children.Add(Button("reset", "Revenir à l’orientation originale du gabarit", null));
        return row;

        Button Button(string icon, string tooltip, int? delta)
        {
            var button = OpenDarkIcons.Button(icon, tooltip);
            button.Width = button.Height = 36;
            if (button.Content is OpenDarkIcon glyph) glyph.Width = glyph.Height = 22;
            button.Click += (_, _) =>
            {
                RestoreTemplateOrientation(_viewModel?.Document as Document);
                if (_orientationTemplateKey is not { } key) return;
                var turns = delta is { } step ? (CanvasViewport.ViewportState.QuarterTurns + step + 4) % 4 : 0;
                if (CanvasViewport.SetViewOrientation(turns) && Application.Current is App app)
                    app.RememberTemplateOrientation(key, turns);
            };
            return button;
        }
    }

    private static string? TemplateOrientationKey(Document? document)
    {
        if (document?.Livery is { } project) return $"{project.Game}/{project.Vehicle}/{project.GuideHash}";
        if (document?.LayeredSource == null) return null;
        var guide = document.Layers.Where(layer => ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.UvReference)
            .SelectMany(layer => layer.Shapes.OfType<ImageShape>()).Select(image => image.AvailablePixels?.ContentKey)
            .FirstOrDefault(hash => hash != null);
        return $"import/{guide ?? document.OdlId.ToString("N")}";
    }
}
