// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record UvIslandCandidate(string Id, string Label, UvEntryOrigin Origin, Func<PixelSelection> Mask);

internal sealed class RasterUvCoverage(int width, int height, byte[] coverage, LiveryObjMesh? mesh, bool wire = false)
{
    internal byte[] Pixels { get; } = coverage;
    internal bool HasPixels { get; } = coverage.AsSpan().IndexOfAnyExcept((byte)0) >= 0;
    private PixelSelection? _recentIsland;
    private int? _recentIslandId;
    private int? _recentPanelId;
    private PixelSelection? _recentPanel;
    private MeshLookup? _meshLookup;
    private int _recentComponent = -1;

    internal static bool GuideHasOpaqueMatte(ReadOnlySpan<byte> rgba, int width, int height) =>
        rgba[3] >= 240 && rgba[(width - 1) * 4 + 3] >= 240 && rgba[^1] >= 240 && rgba[(height - 1) * width * 4 + 3] >= 240;

    internal static byte GuideInk(ReadOnlySpan<byte> rgba, int offset, bool matte)
    {
        var contrast = matte ? Math.Max(Math.Abs(rgba[offset] - rgba[0]),
            Math.Max(Math.Abs(rgba[offset + 1] - rgba[1]), Math.Abs(rgba[offset + 2] - rgba[2]))) : 255;
        return (byte)(rgba[offset + 3] * contrast / 255);
    }

    internal static bool GuideName(string name) =>
        new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant() is
            "wireframe" or "wire" or "bodyuv" or "uv" or "uvw" or "uvmap" or "uvguide" or "guideuv"
            or "uvlayout" or "uvwireframe" or "uvmesh" or "uvtemplate";

    internal static bool AnonymousLayer(string name) =>
        name.TrimEnd(" 0123456789_-".ToCharArray()).ToLowerInvariant() is "layer" or "calque" or "";

    internal static bool UsableGuide(ImagePixels pixels, bool requireWire = false)
    {
        var rgba = pixels.Rgba;
        var w = pixels.Width;
        var h = pixels.Height;
        var matte = GuideHasOpaqueMatte(rgba, w, h);
        int marks = 0, edges = 0, minX = w, maxX = 0, minY = h, maxY = 0;
        for (int y = 0, i = 0; y < h; y++)
        {
            bool previous = false;
            for (int x = 0; x < w; x++, i += 4)
            {
                bool ink = GuideInk(rgba, i, matte) > 10;
                if (ink && ++marks > 1 && !requireWire && marks < i / 4 + 1) return true;
                if (ink && requireWire)
                {
                    minX = Math.Min(x, minX); maxX = Math.Max(x, maxX);
                    minY = Math.Min(y, minY); maxY = Math.Max(y, maxY);
                }
                if (x != 0 && ink != previous) edges++;
                previous = ink;
            }
        }
        if (!requireWire) return marks > 1 && marks < w * h;
        return marks > w * h * .002 && marks < w * h * .42 && edges > marks * .25
            && maxX - minX > w * .55 && maxY - minY > h * .55;
    }

    internal static byte[] WireInk(ImagePixels guide)
    {
        var rgba = guide.Rgba;
        var ink = new byte[guide.Width * guide.Height];
        var matte = GuideHasOpaqueMatte(rgba, guide.Width, guide.Height);
        for (int i = 0; i < ink.Length; i++) ink[i] = GuideInk(rgba, i * 4, matte);
        return ink;
    }

    // Traverse the background with four neighbours and the strokes with eight.
    // Crossing one connected network of lines changes parity once, regardless
    // of how many triangles it contains. Nested independent loops cut holes.
    internal static RasterUvCoverage WirePieces(byte[] ink, int w, int h, int targetW, int targetH)
    {
        var state = new byte[ink.Length];
        for (int i = 0; i < ink.Length; i++) state[i] = ink[i] >= 24 ? (byte)1 : (byte)0;
        // Only bridge a missing sample between two aligned free ends.
        for (int y = 2; y < h - 2; y++)
        for (int x = 2; x < w - 2; x++)
        {
            int k = y*w+x;
            if (state[k] != 0) continue;
            bool Gap(int d, int n) => ink[k-d]>=24 && ink[k+d]>=24 && ink[k-2*d]>=24 && ink[k+2*d]>=24
                && ink[k-n]<24 && ink[k+n]<24 && ink[k-d-n]<24 && ink[k-d+n]<24 && ink[k+d-n]<24 && ink[k+d+n]<24;
            if (Gap(1,w) || Gap(w,1)) state[k] = 1;
        }
        var current = new Queue<int>();
        var next = new Queue<int>();
        int depth = 0;
        void Visit(int k)
        {
            var value = state[k];
            if (value > 1) return;
            bool same = value == (depth & 1);
            int level = same ? depth : depth + 1;
            state[k] = (byte)((level & 3) + 2);
            (same ? current : next).Enqueue(k);
        }
        for (int x = 0; x < w; x++) { Visit(x); Visit(state.Length-w+x); }
        for (int y = 0; y < h; y++) { Visit(y*w); Visit(y*w+w-1); }
        while (current.Count + next.Count > 0)
        {
            while (current.TryDequeue(out int k))
            {
                int x = k % w;
                if (x > 0) Visit(k-1);
                if (x < w-1) Visit(k+1);
                if (k >= w) Visit(k-w);
                if (k < state.Length-w) Visit(k+w);
                if ((depth & 1) == 0) continue;
                if (k >= w) { if (x>0) Visit(k-w-1); if (x<w-1) Visit(k-w+1); }
                if (k < state.Length-w) { if (x>0) Visit(k+w-1); if (x<w-1) Visit(k+w+1); }
            }
            (current,next) = (next,current);
            depth++;
        }
        // An open line or an isolated mark is not a selectable face.
        for (int k = 0; k < state.Length; k++)
        {
            if (state[k] != 3) continue;
            int x = k % w;
            if (x > 0 && state[k-1] == 4 || x < w-1 && state[k+1] == 4 ||
                k >= w && state[k-w] == 4 || k < state.Length-w && state[k+w] == 4)
            {
                state[k] = 6;
                current.Enqueue(k);
            }
        }
        void Extend(int i)
        {
            if (state[i] != 3) return;
            state[i] = 6;
            current.Enqueue(i);
        }
        while (current.TryDequeue(out int k))
        {
            if (k%w != 0) Extend(k-1);
            if (k%w != w-1) Extend(k+1);
            if (k >= w) Extend(k-w);
            if (k < state.Length-w) Extend(k+w);
        }
        for (int i = 0; i < state.Length; i++) state[i] = state[i] is 6 or 4 ? (byte)255 : (byte)0;
        return new(targetW,targetH,Resize(state,w,h,targetW,targetH),null,true);
    }

    internal static RasterUvCoverage? Load(Document document, LiveryProject project, LiveryObjMesh? model, int width, int height)
    {
        if (model != null && project.Model is { UvConfirmed: true } verified && verified.Sha256 == model.Sha256)
        {
            var mesh = model;
            var coverage = Rasterize(mesh, width, height, null);
            return new(width, height, coverage, mesh);
        }
        var (resource, embedded) = CoverageResource(document, project);
        if (resource == null) return null;
        if (embedded) return new(width, height, ResizeAlpha(resource, width, height), null);
        if (PaintMask.FromTemplate(resource, project) is { } reliable)
            return new(width, height, Resize(reliable.Coverage, project.Width, project.Height, width, height), null);
        return null;
    }

    internal static (ImagePixels? Resource, bool Embedded) CoverageResource(Document document, LiveryProject project)
    {
        if (LiveryTextures.ArtworkGuide(document, project) == null) return default;
        if (project.UvCoverage is { } source && source.GuideHash == project.GuideHash
            && LiveryTextures.TechnicalImage(document, source.Layer, source.PixelsHash) is { } pixels
            && (pixels.Width, pixels.Height) == (project.Width, project.Height))
            return (pixels, true);
        var official = document.Layers.FirstOrDefault(layer =>
            project.TemplateLayers?.Contains(layer.Id) == true && layer.IsLocked && layer.Name == NativeWorkshopPsd.BodyPaintMaskName);
        if (official?.Shapes is [ImageShape { IsLocked: true, AvailablePixels: { } mask }]
            && LiveryTextures.TechnicalImage(document, official.Id, mask.ContentKey) != null
            && (mask.Width, mask.Height) == (project.Width, project.Height))
            return (mask, false);
        return default;
    }

    internal (PixelSelection? Selection, string Message) At(int x, int y, LiveryProject project)
    {
        var (candidates, selfOverlap) = CandidatesAt(x, y, project);
        if (selfOverlap || candidates.Length > 1) return (null, "Îlots superposés · sélection ambiguë");
        return candidates is [var candidate] ? (candidate.Mask(), candidate.Label) : (null, "Aucun îlot vérifié sous le pointeur.");
    }

    internal (UvIslandCandidate[] Candidates, bool SelfOverlap) CandidatesAt(int x, int y, LiveryProject project)
    {
        if ((uint)x >= width || (uint)y >= height || Pixels[y * width + x] == 0)
            return ([], false);
        if (mesh == null)
        {
            ComponentAt(x, y);
            return ([Resolve((wire ? "wire:" : "mask:") + _recentComponent)!], false);
        }
        var at = new SKPoint(x + .5f, y + .5f);
        var hits = new Dictionary<int, (HashSet<string> Surfaces, int Interiors)>();
        _meshLookup ??= new MeshLookup(mesh, width, height);
        foreach (var i in _meshLookup.At(x, y))
        {
            var face = mesh.Faces[i];
            if (!face.ActiveUv) continue;
            if (!Inside(at, Uv(mesh, face.A, width, height), Uv(mesh, face.B, width, height),
                Uv(mesh, face.C, width, height), out var interior))
                continue;
            var id = mesh.Islands[i];
            if (!hits.TryGetValue(id, out var hit)) hit = (new(StringComparer.Ordinal), 0);
            hit.Surfaces.Add(face.Surface);
            if (interior) hit.Interiors++;
            hits[id] = hit;
        }
        return (hits.OrderBy(pair => pair.Key).Select(pair =>
        {
            var candidate = MeshIsland(pair.Key);
            var surfaces = pair.Value.Surfaces;
            var named = project.Zones.Where(zone => zone.Surface != null && surfaces.Contains(zone.Surface))
                .Select(zone => zone.Name).Distinct().ToArray();
            var supplied = mesh.Source != null && surfaces.Count == 1 ? surfaces.Single() : "";
            return candidate with { Label = named.Length == 1 ? named[0]
                : supplied.Length > 0 ? $"{supplied} · {candidate.Label}" : candidate.Label };
        }).ToArray(), hits.Values.Any(hit => hit.Interiors > 1));
    }

    internal UvIslandCandidate? Resolve(string id)
    {
        if (id.StartsWith("panel:", StringComparison.Ordinal) && mesh != null
            && int.TryParse(id.AsSpan(6), out var panelId))
        {
            var panel = mesh.Faces.FirstOrDefault(face => face.ActiveUv && face.Panel?.Id == panelId).Panel;
            if (panel != null) return PanelCandidate(panel);
        }
        if (id.StartsWith("mesh:", StringComparison.Ordinal) && mesh != null
            && int.TryParse(id.AsSpan(5), out var island) && island >= 0 && mesh.Islands.Contains(island))
            return MeshIsland(island);
        if (id.StartsWith(wire ? "wire:" : "mask:", StringComparison.Ordinal) && mesh == null
            && int.TryParse(id.AsSpan(5), out var seed) && (uint)seed < Pixels.Length && Pixels[seed] != 0)
            return new(id, wire ? "Îlot UV · contour du gabarit" : "Zone UV connectée · masque de couverture", wire ? UvEntryOrigin.WireframeAssisted : UvEntryOrigin.CoverageMask,
                () => ComponentAt(seed % width, seed / width));
        return null;
    }

    internal UvIslandCandidate? PanelAtFace(int index) =>
        mesh != null && (uint)index < mesh.Faces.Length
        && mesh.Faces[index] is { ActiveUv: true, Panel: { } panel } ? PanelCandidate(panel) : null;

    internal UvIslandCandidate[] PanelsAt(int x, int y)
    {
        if (mesh == null || (uint)x >= width || (uint)y >= height || Pixels[y * width + x] == 0) return [];
        _meshLookup ??= new MeshLookup(mesh, width, height);
        var point = new SKPoint(x + .5f, y + .5f);
        return _meshLookup.At(x, y).Select(index => mesh.Faces[index])
            .Where(face => face.ActiveUv && face.Panel != null
                && Inside(point, Uv(mesh, face.A, width, height), Uv(mesh, face.B, width, height), Uv(mesh, face.C, width, height), out _))
            .Select(face => face.Panel!).DistinctBy(panel => panel.Id).OrderBy(panel => panel.Id)
            .Select(PanelCandidate).ToArray();
    }

    private UvIslandCandidate PanelCandidate(VehicleAtlasPanel panel) =>
        new($"panel:{panel.Id}", panel.Label, UvEntryOrigin.ConfirmedMesh, () =>
        {
            if (_recentPanelId != panel.Id)
            {
                _recentPanel = new(width, height, Rasterize(mesh!, width, height, null, face => face.Panel?.Id == panel.Id));
                _recentPanelId = panel.Id;
            }
            return _recentPanel!;
        });

    private PixelSelection ComponentAt(int x, int y)
    {
        if (_recentIsland?.Coverage[y * width + x] is not > 0)
        {
            _recentIsland = PixelSelection.Flood(width, height, x, y, (col, row) => Pixels[row * width + col] != 0);
            _recentComponent = _recentIsland.Coverage.AsSpan().IndexOfAnyExcept((byte)0);
        }
        return _recentIsland;
    }

    private UvIslandCandidate MeshIsland(int island) =>
        new($"mesh:{island}", $"Îlot UV {island + 1}", UvEntryOrigin.ConfirmedMesh, () =>
        {
            if (_recentIslandId != island)
            {
                _recentIsland = new(width, height, Rasterize(mesh!, width, height, island));
                _recentIslandId = island;
            }
            return _recentIsland!;
        });

    internal bool UsesMesh => mesh != null;
    internal LiveryObjMesh? ConfirmedMesh => mesh;

    internal bool IsShared(int x, int y)
    {
        if (mesh == null) return false;
        var point = new SKPoint(x + .5f, y + .5f);
        _meshLookup ??= new MeshLookup(mesh, width, height);
        var first = -1;
        var interiors = 0;
        foreach (var i in _meshLookup.At(x, y))
        {
            var face = mesh.Faces[i];
            if (!face.ActiveUv || !Inside(point, Uv(mesh, face.A, width, height), Uv(mesh, face.B, width, height),
                Uv(mesh, face.C, width, height), out var interior)) continue;
            if (first >= 0 && (mesh.Islands[first] != mesh.Islands[i] || mesh.Faces[first].Surface != face.Surface
                || mesh.Faces[first].Material != face.Material)) return true;
            first = i;
            if (interior && ++interiors > 1) return true;
        }
        return false;
    }

    internal string[] SurfaceNamesAt(int x, int y)
    {
        if (mesh == null || (uint)x >= width || (uint)y >= height) return [];
        _meshLookup ??= new MeshLookup(mesh, width, height);
        var at = new SKPoint(x + .5f, y + .5f);
        return _meshLookup.At(x, y).Select(index => mesh.Faces[index]).Where(face => face.ActiveUv
            && Inside(at, Uv(mesh, face.A, width, height), Uv(mesh, face.B, width, height), Uv(mesh, face.C, width, height), out _))
            .Select(face => face.Surface).Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().Order().ToArray();
    }

    private sealed class MeshLookup
    {
        private readonly int _width;
        private readonly int _height;
        private readonly int _faces;
        private readonly Dictionary<int, List<int>>? _cells;
        private const int Side = 48;

        internal MeshLookup(LiveryObjMesh model, int width, int height)
        {
            _width = width;
            _height = height;
            _faces = model.Faces.Length;
            var cells = new Dictionary<int, List<int>>();
            var entries = 0;
            for (var index = 0; index < _faces; index++)
            {
                var f = model.Faces[index];
                if (!f.ActiveUv) continue;
                var a = model.Uvs[f.A.Uv];
                var b = model.Uvs[f.B.Uv];
                var c = model.Uvs[f.C.Uv];
                var x0 = Cell(Math.Min(a.X, Math.Min(b.X, c.X)));
                var x1 = Cell(Math.Max(a.X, Math.Max(b.X, c.X)));
                var y0 = Cell(Math.Min(a.Y, Math.Min(b.Y, c.Y)));
                var y1 = Cell(Math.Max(a.Y, Math.Max(b.Y, c.Y)));
                entries += (x1 - x0 + 1) * (y1 - y0 + 1);
                if (entries > 2_000_000) return;
                for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    var key = y * Side + x;
                    if (!cells.TryGetValue(key, out var faces)) cells[key] = faces = [];
                    faces.Add(index);
                }
            }
            _cells = cells;
        }

        internal IEnumerable<int> At(int x, int y)
        {
            if (_cells == null) return Enumerable.Range(0, _faces);
            var key = Cell((y + .5f) / _height) * Side + Cell((x + .5f) / _width);
            return _cells.TryGetValue(key, out var faces) ? faces : [];
        }

        private static int Cell(float uv) => Math.Clamp((int)(uv * Side), 0, Side - 1);
    }

    internal static byte[] Rasterize(LiveryObjMesh mesh, int width, int height, int? island, Func<MeshFace, bool>? include = null) =>
        PixelSelection.Render(width, height, (canvas, paint) =>
        {
            using var path = new SKPath { FillType = SKPathFillType.Winding };
            for (var i = 0; i < mesh.Faces.Length; i++)
            {
                if (island.HasValue && mesh.Islands[i] != island.Value) continue;
                var face = mesh.Faces[i];
                if (!face.ActiveUv || include != null && !include(face)) continue;
                var a = Uv(mesh, face.A, width, height);
                var b = Uv(mesh, face.B, width, height);
                var c = Uv(mesh, face.C, width, height);
                if (Cross(a, b, c) < 0) (b, c) = (c, b);
                path.MoveTo(a);
                path.LineTo(b);
                path.LineTo(c);
                path.Close();
            }
            canvas.DrawPath(path, paint);
        }, antialias: false);

    private static SKPoint Uv(LiveryObjMesh mesh, MeshCorner corner, int width, int height) =>
        new(mesh.Uvs[corner.Uv].X * width, mesh.Uvs[corner.Uv].Y * height);

    private static float Cross(SKPoint a, SKPoint b, SKPoint c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static bool Inside(SKPoint at, SKPoint a, SKPoint b, SKPoint c, out bool interior)
    {
        interior = false;
        if (Math.Abs(Cross(a, b, c)) < .0001f) return false;
        var ab = Cross(a, b, at);
        var bc = Cross(b, c, at);
        var ca = Cross(c, a, at);
        const float epsilon = .0001f;
        interior = ab > epsilon && bc > epsilon && ca > epsilon || ab < -epsilon && bc < -epsilon && ca < -epsilon;
        return (ab >= 0 && bc >= 0 && ca >= 0) || (ab <= 0 && bc <= 0 && ca <= 0);
    }

    internal static byte[] ResizeAlpha(ImagePixels image, int width, int height)
    {
        var source = image.Rgba;
        var result = new byte[checked(width * height)];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            result[y * width + x] = source[((y * image.Height / height) * image.Width + x * image.Width / width) * 4 + 3];
        return result;
    }

    private static byte[] Resize(byte[] source, int sourceWidth, int sourceHeight, int width, int height)
    {
        if ((sourceWidth, sourceHeight) == (width, height)) return source;
        var result = new byte[checked(width * height)];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            result[y * width + x] = source[(y * sourceHeight / height) * sourceWidth + x * sourceWidth / width];
        return result;
    }

    internal void Pad(byte[] rgba, int radius, ImagePixels? protection)
    {
        var protectedPixels = protection == null ? null : ResizeAlpha(protection, width, height);
        var visited = new byte[Pixels.Length];
        var queue = new Queue<(int Pixel, int Seed, int Depth)>();
        for (var i = 0; i < Pixels.Length; i++)
        {
            if (Pixels[i] == 0 || rgba[i * 4 + 3] == 0 || protectedPixels?[i] > 0) continue;
            Around(i, i, 1);
        }
        while (queue.TryDequeue(out var entry))
        {
            rgba.AsSpan(entry.Seed * 4, 4).CopyTo(rgba.AsSpan(entry.Pixel * 4, 4));
            if (entry.Depth < radius) Around(entry.Pixel, entry.Seed, entry.Depth + 1);
        }
        void Around(int pixel, int seed, int depth)
        {
            if (pixel % width > 0) Enqueue(pixel - 1, seed, depth);
            if (pixel % width < width - 1) Enqueue(pixel + 1, seed, depth);
            if (pixel >= width) Enqueue(pixel - width, seed, depth);
            if (pixel + width < Pixels.Length) Enqueue(pixel + width, seed, depth);
        }
        void Enqueue(int pixel, int seed, int depth)
        {
            if (Pixels[pixel] != 0 || visited[pixel] != 0 || protectedPixels?[pixel] > 0) return;
            visited[pixel] = 1;
            queue.Enqueue((pixel, seed, depth));
        }
    }
}
