// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
    private UvIslandCandidate[] _chosenUvIslands = [];
    private string? _chosenUvAtlas;
    private ContextMenu? _uvIslandMenu;
    private bool _snapUvWireframe = true;
    private (ImagePixels Guide, byte[] Ink)? _uvAssistInk;
    private (ImagePixels Guide, int Width, int Height, WorkshopUvProfile? Profile,
        ImagePixels? Protection, RasterUvCoverage Result)? _wireCoverage;
    private KeyModifiers _rasterPolygonModifiers;

    private byte[] AssistInk(ImagePixels guide)
    {
        if (_uvAssistInk is not { } cache || !ReferenceEquals(cache.Guide, guide))
            _uvAssistInk = cache = (guide, RasterUvCoverage.WireInk(guide));
        return cache.Ink;
    }

    // Keep inferred outlines out of official paint masks and export padding.
    private RasterUvCoverage? WireCoverage(Document document, LiveryProject project, (int Width, int Height) size)
    {
        if (LiveryTextures.ArtworkGuide(document, project) is not { } guide) return null;
        var profile = CurrentUvProfile(document, project);
        var protection = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
        if (_wireCoverage is { } cache && ReferenceEquals(cache.Guide, guide)
            && (cache.Width, cache.Height) == size && ReferenceEquals(profile, cache.Profile)
            && ReferenceEquals(protection, cache.Protection)) return cache.Result;
        var wire = RasterUvCoverage.WirePieces(AssistInk(guide),guide.Width,guide.Height,size.Width,size.Height);
        var safe = ProtectRasterScope(document,project,size,wire.Pixels);
        if (!ReferenceEquals(safe,wire.Pixels)) wire = new(size.Width,size.Height,safe,null,true);
        _wireCoverage = (guide,size.Width,size.Height,profile,protection,wire);
        return wire;
    }

#if ODL_STUDIO_PRODUCT
    private IslandMap? PersonalAtlas(Document document, LiveryProject project) =>
        _studio007 is {Car.Islands: { } map} pane && pane.Doc == document && pane.Car.Sha == project.Model?.Sha256
            && pane.Car.Guide.ContentKey == project.GuideHash ? map : null;
#endif

    private void ClearUvHover()
    {
        _uvHoverTimer.Stop();
        _uvHoverLabel = null;
        _uvHoverOutline = _hoverFill = null;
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
        var (candidates, label, blocked) = FindUvIslands(document, project, RasterSize(project), (int)Math.Floor(position.X), (int)Math.Floor(position.Y));
        var selection = !blocked && candidates is [var candidate] ? candidate.Mask() : null;
        if (!ReferenceEquals(selection, _uvHoverSelection))
        {
            _uvHoverSelection = selection;
            _hoverFill = selection == null ? null : new StreamGeometry();
            _uvHoverOutline = selection == null ? null : SelectionOutline(selection, _hoverFill);
        }
        _uvHoverLabel = selection != null || blocked || candidates.Length > 1 ? label : null;
        CanvasViewport.RefreshPaintOverlay();
    }

    private (UvIslandCandidate[] Candidates, string Label, bool Blocked) FindUvIslands(Document document,
        LiveryProject project, (int Width, int Height) size, int x, int y)
    {
        if ((uint)x >= size.Width || (uint)y >= size.Height) return ([], "", false);
        var resource = GetUvCoverage(document, project, size);
        if (resource?.UsesMesh == true)
        {
            var (candidates, selfOverlap) = resource.CandidatesAt(x, y, project);
            if (selfOverlap)
                return (candidates, "Autochevauchement UV · une même carte recouvre plusieurs faces du même îlot.", true);
            if (candidates.Length == 1 && project.Game == "studio3d" && resource.PanelsAt(x, y) is { Length: > 0 } panels)
                return Describe(panels);
            return Describe(candidates);
        }
#if ODL_STUDIO_PRODUCT
        if (resource?.UsesMesh != true && PersonalAtlas(document,project) is { } map)
        {
            double u = (x+.5)/size.Width, v = (y+.5)/size.Height;
            var ids = map.Query(u,v,u,v);
            if (ids.Length > 0) return Describe(ids.Select(id => map.Candidate(id)).ToArray());
            return ([], "Aucun îlot du modèle sous le pointeur.", false);
        }
#endif
        if (CurrentUvProfile(document, project) is { } profile)
        {
            var matches = new List<UvIslandCandidate>();
            foreach (var entry in profile.Entries)
            {
                var area = entry.Mask;
                if (entry.Role == UvEntryRole.Selection || x < area.X || y < area.Y
                    || x >= area.X + area.Width || y >= area.Y + area.Height
                    || !area.Contains(x, y, EntryPixels(entry))) continue;
                if (entry.Role == UvEntryRole.Protected) return ([], "Zone UV protégée.", true);
                matches.Add(ProfileIsland(profile, entry));
            }
            if (matches.Count > 0) return Describe(matches.ToArray());
        }
        if (resource != null) return Describe(resource.CandidatesAt(x,y,project).Candidates);
        var wire = WireCoverage(document,project,size);
        if (wire == null) return ([], "Guide UV absent ou désaligné.", true);
        var pieces = wire.CandidatesAt(x,y,project).Candidates;
        if (pieces.Length == 0) return ([], "Aucun contour fermé ici ou zone protégée.", true);
        return Describe(pieces);

        static (UvIslandCandidate[], string, bool) Describe(UvIslandCandidate[] candidates)
        {
            if (candidates is [var only]) return (candidates, only.Label, false);
            if (candidates.Length == 0) return (candidates, "", false);
            var duplicateNames = candidates.GroupBy(item => item.Label).Where(group => group.Count() > 1)
                .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
            if (duplicateNames.Count > 0)
                candidates = candidates.Select((item, index) => duplicateNames.Contains(item.Label)
                    ? item with { Label = $"{item.Label} ({index + 1})" } : item).ToArray();
            return (candidates, "Îlots superposés · " + string.Join(" / ", candidates.Take(2).Select(item => item.Label))
                + (candidates.Length > 2 ? $" (+{candidates.Length - 2})" : ""), false);
        }
    }

    private UvIslandCandidate ProfileIsland(WorkshopUvProfile profile, UvProfileEntry entry)
    {
        var role = entry.Role switch { UvEntryRole.Paintable => "peinturable", UvEntryRole.Protected => "protégée", _ => "revue locale" };
        return new($"profile:{entry.Id:D}", $"{entry.Name} · {role}", UvEntryOrigin.ProfileSelection, () => ExpandUvEntry(profile, entry));
    }

    private void PickUvIsland(Document document, LiveryProject project, (int Width, int Height) size, int x, int y, KeyModifiers modifiers)
    {
        var (candidates, label, blocked) = FindUvIslands(document, project, size, x, y);
        ClearUvHover();
        _uvIslandMenu?.Close();
        _uvIslandMenu = null;
        RasterStatus(label);
        if (blocked) return;
        if (candidates is [var candidate])
            ApplyUvIsland(document, candidate, modifiers);
        else if (candidates.Length == 0)
        {
            if (label.Length == 0) RecordUvSelection(document, null, [], UvEntryOrigin.UserSelection);
        }
        else
        {
            var id = document.OdlId;
            var menu = new ContextMenu { Placement = PlacementMode.Pointer };
            foreach (var choice in candidates)
            {
                var item = new MenuItem { Header = choice.Label };
                item.Click += (_, _) =>
                {
                    if (document.OdlId != id || document.Livery != project || _rasterTool != RasterTool.Island) return;
                    ApplyUvIsland(document, choice, modifiers);
                    RasterStatus(choice.Label + " · Les pixels partagés restent communs à l’atlas.");
                };
                menu.Items.Add(item);
            }
            _uvIslandMenu = menu;
            menu.Open(CanvasViewport.InteractionSurface);
        }
    }

    private void ApplyUvIsland(Document document, UvIslandCandidate candidate, KeyModifiers modifiers)
    {
        if (document.Livery is { } project && !ActiveUvIslandsMatch(document, project))
            SetPixelSelection(null);
        var add = modifiers.HasFlag(KeyModifiers.Shift);
        var remove = modifiers.HasFlag(KeyModifiers.Alt);
        if (!add && !remove)
        {
            add = _pixelSelectionOperation is PixelSelectionOperation.Add or PixelSelectionOperation.Intersect;
            remove = _pixelSelectionOperation is PixelSelectionOperation.Subtract or PixelSelectionOperation.Intersect;
        }
        var existing = _chosenUvIslands;
        if (!add && !remove && existing is [var current] && current.Id == candidate.Id) return;
        if (add && !remove && existing.Any(item => item.Id == candidate.Id)) return;
        if (remove && !add && existing.Length != 0)
        {
            var remaining = existing.Where(item => item.Id != candidate.Id).ToArray();
            if (existing.Length == remaining.Length) return;
            RecordUvSelection(document, UnionUvIslands(remaining), remaining, candidate.Origin);
            return;
        }
        var picked = candidate.Mask();
        if (!add && !remove) RecordUvSelection(document, picked, [candidate], candidate.Origin);
        else if (_pixelSelection is { IsEmpty: false } previous)
        {
            var operation = add && remove ? PixelSelectionOperation.Intersect
                : add ? PixelSelectionOperation.Add : PixelSelectionOperation.Subtract;
            RecordUvSelection(document, previous.Combine(picked, operation),
                add && !remove && existing.Length != 0 ? [.. existing, candidate] : [], candidate.Origin);
        }
        else if (add && !remove) RecordUvSelection(document, picked, [candidate], candidate.Origin);
    }

    private void RecordUvSelection(Document document, PixelSelection? selection, UvIslandCandidate[] ids, UvEntryOrigin origin)
    {
        if (selection?.IsEmpty == true) selection = null;
        if (ReferenceEquals(selection, _pixelSelection) && ids.Select(item => item.Id)
            .SequenceEqual(_chosenUvIslands.Select(item => item.Id))) return;
        var oldIds = _chosenUvIslands;
        var oldOrigin = _uvSelectionOrigin;
        var oldScope = _rasterScope;
        var oldAtlas = _chosenUvAtlas;
        var restoreBefore = UvSelectionSnapshot(_pixelSelection, oldIds);
        var restoreAfter = UvSelectionSnapshot(selection, ids);
        var nextScope = selection == null ? oldScope : RasterPaintScope.Selection;
        var atlas = ids.Length != 0 && document.Livery is { } project ? CurrentIslandAtlas(document, project) : null;
        var firstApply = true;
        document.History.Push(new LiveryEdit("Sélection par îlot UV",
            () =>
            {
                var mask = firstApply ? selection : restoreAfter();
                firstApply = false;
                selection = null;
                Apply(mask, ids, origin, nextScope, atlas);
            },
            () => Apply(restoreBefore(), oldIds, oldOrigin, oldScope, oldAtlas)));
        void Apply(PixelSelection? mask, UvIslandCandidate[] islands, UvEntryOrigin source, RasterPaintScope scope, string? binding)
        {
            document.PresentationOnlyChange = true;
            SetPixelSelection(mask);
            _chosenUvIslands = mask == null ? [] : islands;
            _chosenUvAtlas = mask == null ? null : binding;
            _uvSelectionOrigin = mask == null ? UvEntryOrigin.UserSelection : source;
            _rasterScope = scope;
            if (!RasterSelectionTool && _rasterScopeChoice != null) _rasterScopeChoice.SelectedIndex = (int)scope;
#if ODL_STUDIO_3D
            _refreshWorkshopUvSelection?.Invoke();
#endif
        }
    }

    private static Func<PixelSelection?> UvSelectionSnapshot(PixelSelection? selection, UvIslandCandidate[] ids)
    {
        if (selection == null || selection.IsEmpty) return () => null;
        if (ids.Length != 0) return () => UnionUvIslands(ids);
        var mask = UvProfileMask.From(selection);
        var width = selection.Width;
        var height = selection.Height;
        return () =>
        {
            var pixels = new byte[checked(width * height)];
            mask.Apply(pixels, width, mask.Decode());
            return new(width, height, pixels);
        };
    }

    private static PixelSelection? UnionUvIslands(UvIslandCandidate[] islands)
    {
        PixelSelection? union = null;
        foreach (var island in islands)
        {
            var mask = island.Mask();
            union = union == null ? mask : union.Combine(mask, PixelSelectionOperation.Add);
        }
        return union;
    }

    private bool ActiveUvIslandsMatch(Document document, LiveryProject project) =>
        _chosenUvAtlas == null || _chosenUvAtlas == CurrentIslandAtlas(document, project);

    private string CurrentIslandAtlas(Document document, LiveryProject project) =>
        UvIslandAtlasBinding(document, project, CurrentUvProfile(document, project));

    private static string UvIslandAtlasBinding(Document document, LiveryProject project, WorkshopUvProfile? profile)
    {
        var binding = new StringBuilder().AppendLine(project.GuideHash.ToUpperInvariant())
            .AppendLine(project.Model is { } model ? $"{model.Sha256}/{model.UvSet}/{model.Material}/{model.UvConfirmed}" : "")
            .AppendLine(RasterUvCoverage.CoverageResource(document, project).Resource?.ContentKey)
            .AppendLine(project.ProtectedHash);
        if(project.Model?.Islands!=null)binding.AppendLine(project.Vehicle);
        foreach (var entry in (profile?.Entries ?? []).Where(entry => entry.Role != UvEntryRole.Selection).OrderBy(entry => entry.Id))
            binding.AppendLine($"{entry.Id:D}/{entry.Role}/{entry.Mask.X},{entry.Mask.Y},{entry.Mask.Width},{entry.Mask.Height}/"
                + Convert.ToHexString(SHA256.HashData(entry.Mask.Data)));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(binding.ToString().Replace("\r\n", "\n"))));
    }

    private UvIslandCandidate[] RestoreUvIslands(Document document, LiveryProject project, WorkshopUvProfile profile,
        UvIslandBinding binding)
    {
        if (binding.Atlas != UvIslandAtlasBinding(document, project, profile))
            throw new System.IO.InvalidDataException("La carte UV, le matériau ou les repères ont changé. Recréez la sélection.");
        var resource = GetUvCoverage(document, project, RasterSize(project));
        return binding.Ids.Select(id =>
        {
            if (id.StartsWith("profile:", StringComparison.Ordinal) && Guid.TryParse(id.AsSpan(8), out var key)
                && profile.Entries.FirstOrDefault(entry => entry.Id == key && entry.Role != UvEntryRole.Selection) is { } entry)
                return ProfileIsland(profile, entry);
#if ODL_STUDIO_PRODUCT
            if (id.StartsWith("personal:",StringComparison.Ordinal) && int.TryParse(id.AsSpan(9),out var index)
                && PersonalAtlas(document,project) is { } map && index > 0 && index <= map.Atlas.Count)
                return map.Candidate(index);
#endif
            if (id.StartsWith("wire:",StringComparison.Ordinal)) resource ??= WireCoverage(document,project,RasterSize(project));
            return resource?.Resolve(id) ?? throw new System.IO.InvalidDataException("Un îlot sauvegardé ne correspond plus aux données disponibles.");
        }).ToArray();
    }

    private SKPoint SnapUvVertex(SKPoint point, Document document, LiveryProject project, (int Width, int Height) size)
    {
        if (!_snapUvWireframe || LiveryTextures.ArtworkGuide(document, project) is not { } guide) return point;
        var ink = AssistInk(guide);
        var origin = RasterScreen(new(0, 0), document, size);
        var opposite = RasterScreen(new(size.Width, size.Height), document, size);
        var scaleX = Math.Abs(opposite.X - origin.X) / guide.Width;
        var scaleY = Math.Abs(opposite.Y - origin.Y) / guide.Height;
        if (scaleX <= 0 || scaleY <= 0) return point;
        var guideX = point.X / size.Width * guide.Width;
        var guideY = point.Y / size.Height * guide.Height;
        var rx = Math.Clamp((int)Math.Ceiling(_snapDistance / scaleX), 1, 24);
        var ry = Math.Clamp((int)Math.Ceiling(_snapDistance / scaleY), 1, 24);
        var closest = (double)_snapDistance * _snapDistance;
        var snapped = point;
        for (var y = Math.Max(0, (int)guideY - ry); y <= Math.Min(guide.Height - 1, (int)guideY + ry); y++)
        for (var x = Math.Max(0, (int)guideX - rx); x <= Math.Min(guide.Width - 1, (int)guideX + rx); x++)
        {
            var intensity = ink[y * guide.Width + x];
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
            : UvProfileCoverage(document, project).Islands ?? (WireCoverage(document,project,size) is { HasPixels:true } wire
                ? new PixelSelection(size.Width,size.Height,wire.Pixels) : null);
        if (reference == null) { RasterStatus("Identifiez les zones UV avant d’inverser dans leurs limites."); return; }
        SetPixelSelection(_pixelSelection == null ? reference : reference.Combine(_pixelSelection, PixelSelectionOperation.Subtract));
        _uvSelectionOrigin = UvEntryOrigin.UserSelection;
    }
}
