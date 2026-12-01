// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record ModelAtlasAnalysis(int Triangles, int Islands, int Surfaces, bool? Overlapping, string? FirstOverlap = null);

internal static class StudioModelAtlas
{
    internal static ModelAtlasAnalysis Analyze(LiveryObjMesh mesh)
    {
        var faces = mesh.Faces.Select((face, index) => (face, index)).Where(pair => pair.face.ActiveUv).ToArray();
        string? firstOverlap = null;
        var overlaps = Overlap();
        return new(faces.Length, faces.Select(pair => mesh.Islands[pair.index]).Distinct().Count(),
            faces.Select(pair => pair.face.Surface).Where(name => name.Length > 0).Distinct().Count(), overlaps, firstOverlap);

        bool? Overlap()
        {
            const int side = 48;
            var cells = new List<int>?[side * side];
            var visited = new int[faces.Length];
            var triangles = new (Vector2 A, Vector2 B, Vector2 C)[faces.Length];
            var work = 0;
            for (var i = 0; i < faces.Length; i++)
            {
                var f = faces[i].face;
                var a = mesh.Uvs[f.A.Uv]; var b = mesh.Uvs[f.B.Uv]; var c = mesh.Uvs[f.C.Uv];
                var triangle = (a, b, c);
                triangles[i] = triangle;
                var left = Cell(Math.Min(a.X, Math.Min(b.X, c.X)));
                var right = Cell(Math.Max(a.X, Math.Max(b.X, c.X)));
                var top = Cell(Math.Min(a.Y, Math.Min(b.Y, c.Y)));
                var bottom = Cell(Math.Max(a.Y, Math.Max(b.Y, c.Y)));
                for (var y = top; y <= bottom; y++)
                for (var x = left; x <= right; x++)
                {
                    if (++work > 3_000_000) return null;
                    var entries = cells[y * side + x] ??= [];
                    foreach (var other in entries)
                    {
                        if (++work > 3_000_000) return null;
                        if (visited[other] == i + 1) continue;
                        visited[other] = i + 1;
                        if (!Separates(triangle, triangles[other]) && !Separates(triangles[other], triangle))
                        {
                            firstOverlap = string.Join(" / ", new[] { faces[i].face.Surface, faces[other].face.Surface }
                                .Where(label => label.Length > 0).Distinct());
                            return true;
                        }
                    }
                    entries.Add(i);
                }
            }
            return false;
        }

        static int Cell(float value) => Math.Clamp((int)(value * 48), 0, 47);
        static bool Separates((Vector2 A, Vector2 B, Vector2 C) l, (Vector2 A, Vector2 B, Vector2 C) r) =>
            Edge(l.A, l.B, l.C, r) || Edge(l.B, l.C, l.A, r) || Edge(l.C, l.A, l.B, r);
        static bool Edge(Vector2 a, Vector2 b, Vector2 c, (Vector2 A, Vector2 B, Vector2 C) r)
        {
            var inside = MathF.Sign(StudioModel.Cross(a, b, c));
            const float epsilon = 1e-10f;
            return inside * StudioModel.Cross(a, b, r.A) <= epsilon
                && inside * StudioModel.Cross(a, b, r.B) <= epsilon
                && inside * StudioModel.Cross(a, b, r.C) <= epsilon;
        }
    }

    internal static ImagePixels Guide(LiveryObjMesh mesh, int width, int height, int? island = null)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { Color = new(115, 177, 201, 230), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
        using var path = new SKPath();
        for (var index = 0; index < mesh.Faces.Length; index++)
        {
            var f = mesh.Faces[index];
            if (!f.ActiveUv || island.HasValue && mesh.Islands[index] != island.Value) continue;
            var a = mesh.Uvs[f.A.Uv]; var b = mesh.Uvs[f.B.Uv]; var c = mesh.Uvs[f.C.Uv];
            path.MoveTo(a.X * width, a.Y * height);
            path.LineTo(b.X * width, b.Y * height);
            path.LineTo(c.X * width, c.Y * height);
            path.Close();
        }
        canvas.DrawPath(path, paint);
        canvas.Flush();
        return ImagePixels.FromRgba(width, height, bitmap.GetPixelSpan());
    }

    internal static ImagePixels Coverage(LiveryObjMesh mesh, int width, int height)
    {
        var alpha = RasterUvCoverage.Rasterize(mesh, width, height, null);
        var pixels = new byte[alpha.Length * 4];
        for (var i = 0; i < alpha.Length; i++) pixels[4 * i + 3] = alpha[i];
        return ImagePixels.FromRgba(width, height, pixels).Compact();
    }

    internal static void SaveSelections(LiveryObjMesh mesh, UvProfileKey key, string path)
    {
        var profile = File.Exists(path) ? WorkshopUvProfile.Read(path, key) : new(1, key, []);
        var populated = GenerateSelections(mesh, profile);
        if (populated != profile) populated.Write(path);
    }

    internal static WorkshopUvProfile GenerateSelections(LiveryObjMesh mesh, WorkshopUvProfile profile)
    {
        var key = profile.Key;
        var entries = profile.Entries.ToList();
        var subsets = mesh.Faces.Where(f => f.ActiveUv).GroupBy(f => (f.Surface, f.Material))
            .OrderByDescending(group => group.Count());
        foreach (var group in subsets)
        {
            var (surface, material) = group.Key;
            var name = Labels(surface, mesh.Source?.Material(material).Name ?? "");
            if (name.Length > 0) Add(name, null, f => f.Surface == surface && f.Material == material);
        }
        foreach (var island in mesh.Islands.Where(i => i >= 0).Distinct())
            Add($"Îlot UV {island + 1}", island, null);
        return entries.Count > profile.Entries.Length ? profile with { Entries = entries.ToArray() } : profile;

        void Add(string name, int? island, Func<MeshFace, bool>? exact)
        {
            if (entries.Count >= WorkshopUvProfile.MaximumEntries
                || entries.Count - profile.Entries.Length >= Math.Min(40, 100_000_000L / (key.Width * key.Height))) return;
            name = string.Concat(name.Where(c => !char.IsControl(c))).Trim();
            if (name.Length > 90) name = name[..90];
            if (name.Length == 0 || entries.Any(entry => entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
            var pixels = new PixelSelection(key.Width, key.Height, RasterUvCoverage.Rasterize(mesh, key.Width, key.Height, island, exact));
            if (pixels.IsEmpty) return;
            var mask = UvProfileMask.From(pixels);
            if (entries.Sum(entry => (long)entry.Mask.Width * entry.Mask.Height) + (long)mask.Width * mask.Height > 120L * 1024 * 1024
                || entries.Sum(entry => entry.Mask.Data.LongLength) + mask.Data.LongLength > 8 * 1024 * 1024) return;
            entries.Add(new(Guid.NewGuid(), name, UvEntryRole.Selection, UvEntryOrigin.ConfirmedMesh, UvEntryReview.Draft, mask));
        }

        static string Labels(string surface, string material) =>
            string.Join(" · ", new[] { surface, material }.Where(label => !string.IsNullOrWhiteSpace(label)).Distinct());
    }
}
