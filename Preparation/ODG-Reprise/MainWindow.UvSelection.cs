// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private readonly DispatcherTimer _uvHoverTimer = new() { Interval = TimeSpan.FromMilliseconds(42) };
    private PixelSelection? _uvHoverSelection;
    private StreamGeometry? _uvHoverOutline;
    private string? _uvHoverLabel;
    private bool _snapUvWireframe = true;
    private (ImagePixels Guide, byte[] Ink)? _uvAssistInk;
    private KeyModifiers _rasterPolygonModifiers;

    private void ClearUvHover()
    {
        _uvHoverTimer.Stop();
        _uvHoverLabel = null;
        _uvHoverOutline = null;
        _uvHoverSelection = null;
    }

    private void ScheduleUvHover()
    {
        if (!_uvHoverTimer.IsEnabled) _uvHoverTimer.Start();
    }

    private void RefreshUvHover()
    {
        _uvHoverTimer.Stop();
        if (_rasterTool != RasterTool.Island || !RasterActive || _rasterPosition is not { } position
            || _viewModel?.Document is not Document { Livery: { } project } document) return;
        var (selection, label, _) = FindUvSurface(document, project, RasterSize(project), (int)Math.Floor(position.X), (int)Math.Floor(position.Y));
        if (!ReferenceEquals(selection, _uvHoverSelection))
        {
            _uvHoverSelection = selection;
            _uvHoverOutline = selection == null ? null : SelectionOutline(selection);
        }
        _uvHoverLabel = selection != null || label.Contains("superpos", StringComparison.OrdinalIgnoreCase) ? label : null;
        CanvasViewport.RefreshPaintOverlay();
    }

    private (PixelSelection? Selection, string Label, UvEntryOrigin Origin) FindUvSurface(Document document,
        LiveryProject project, (int Width, int Height) size, int x, int y)
    {
        if ((uint)x >= size.Width || (uint)y >= size.Height) return (null, "", UvEntryOrigin.UserSelection);
        if (CurrentUvProfile(document, project) is { } profile)
        {
            UvProfileEntry? match = null;
            foreach (var entry in profile.Entries)
            {
                var area = entry.Mask;
                if (entry.Role == UvEntryRole.Selection || x < area.X || y < area.Y
                    || x >= area.X + area.Width || y >= area.Y + area.Height
                    || !area.Contains(x, y, EntryPixels(entry))) continue;
                if (match != null) return (null, "Repères superposés · choisissez la zone dans Profil UV.", UvEntryOrigin.ProfileSelection);
                match = entry;
            }
            if (match != null)
            {
                var role = match.Role switch { UvEntryRole.Paintable => "peinturable", UvEntryRole.Protected => "protégée", _ => "revue locale" };
                return (ExpandUvEntry(profile, match), $"{match.Name} · {role}", UvEntryOrigin.ProfileSelection);
            }
        }
        var resource = GetUvCoverage(document, project, size);
        if (resource == null)
            return (null, "Îlots non vérifiés · utilisez Contour assisté sur le filaire.", UvEntryOrigin.UserSelection);
        var result = resource.At(x, y, project);
        return (result.Selection, result.Message, resource.UsesMesh ? UvEntryOrigin.ConfirmedMesh : UvEntryOrigin.CoverageMask);
    }

    private SKPoint SnapUvVertex(SKPoint point, Document document, LiveryProject project, (int Width, int Height) size)
    {
        if (!_snapUvWireframe || LiveryTextures.ArtworkGuide(document, project) is not { } guide) return point;
        if (_uvAssistInk is not { } cache || !ReferenceEquals(cache.Guide, guide))
        {
            var rgba = guide.Rgba;
            var ink = new byte[guide.Width * guide.Height];
            var matte = GuideHasOpaqueMatte(rgba, guide.Width, guide.Height);
            for (var i = 0; i < ink.Length; i++) ink[i] = GuideInk(rgba, i * 4, matte);
            _uvAssistInk = cache = (guide, ink);
        }
        var origin = RasterScreen(new(0, 0), document, size);
        var opposite = RasterScreen(new(size.Width, size.Height), document, size);
        var scaleX = Math.Abs(opposite.X - origin.X) / guide.Width;
        var scaleY = Math.Abs(opposite.Y - origin.Y) / guide.Height;
        if (scaleX <= 0 || scaleY <= 0) return point;
        var guideX = point.X / size.Width * guide.Width;
        var guideY = point.Y / size.Height * guide.Height;
        var rx = Math.Clamp((int)Math.Ceiling(5 / scaleX), 1, 24);
        var ry = Math.Clamp((int)Math.Ceiling(5 / scaleY), 1, 24);
        var closest = 25d;
        var snapped = point;
        for (var y = Math.Max(0, (int)guideY - ry); y <= Math.Min(guide.Height - 1, (int)guideY + ry); y++)
        for (var x = Math.Max(0, (int)guideX - rx); x <= Math.Min(guide.Width - 1, (int)guideX + rx); x++)
        {
            var intensity = cache.Ink[y * guide.Width + x];
            if (intensity < 52) continue;
            var dx = (x + .5 - guideX) * scaleX;
            var dy = (y + .5 - guideY) * scaleY;
            var score = dx * dx + dy * dy + (255 - intensity) / 80d;
            if (score >= closest) continue;
            closest = score;
            snapped = new((x + .5f) * size.Width / guide.Width, (y + .5f) * size.Height / guide.Height);
        }
        return snapped;
    }

    private void InvertOnUvSurfaces()
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document) return;
        var size = RasterSize(project);
        var reference = GetUvCoverage(document, project, size) is { } coverage
            ? new PixelSelection(size.Width, size.Height, coverage.Pixels)
            : UvProfileCoverage(document, project).Islands;
        if (reference == null) { RasterStatus("Identifiez les zones UV avant d’inverser dans leurs limites."); return; }
        SetPixelSelection(_pixelSelection == null ? reference : reference.Combine(_pixelSelection, PixelSelectionOperation.Subtract));
        _uvSelectionOrigin = UvEntryOrigin.UserSelection;
    }
}
