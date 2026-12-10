// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshHullResult(AutoMeshPart Surface, double VoxelMetres, string[] FittingViews);

internal static class AutoMeshPerspectiveHull
{
    private sealed record Mask(DenseCamera Camera, BitArray Pixels, int Left, int Top, int Right, int Bottom, string Name, bool CloseUp);
    private readonly record struct Plane(Vector3 Normal, Vector3 Point)
    {
        internal float Distance(Vector3 position) => Vector3.Dot(Normal, position - Point);
    }

    internal static AutoMeshHullResult Reconstruct(DenseFit fit, IReadOnlyList<DenseCapture> captures,
        IReadOnlyDictionary<string, DenseCamera> cameras, float spacing, CancellationToken token,
        string maskName = "silhouette.png")
    {
        if (!(spacing > 0) || !float.IsFinite(spacing))
            throw new InvalidDataException("Le pas de l’enveloppe doit être positif.");
        var masks = new List<Mask>();
        foreach (var capture in captures)
        {
            token.ThrowIfCancellationRequested();
            if (capture.Holdout || !cameras.TryGetValue(capture.Name, out var camera)) continue;
            var file = Path.Combine(Path.GetDirectoryName(capture.AnchorPath)!, maskName);
            if (!File.Exists(file)) continue;
            using var image = AutoMeshDensePattern.ReadBitmap(file);
            if (image.Width != camera.Width || image.Height != camera.Height)
                throw new InvalidDataException($"Le masque {capture.Name} doit avoir la résolution de sa caméra.");
            var pixels = new BitArray(checked(image.Width * image.Height));
            var rgba = image.GetPixelSpan();
            int left = image.Width, top = image.Height, right = 0, bottom = 0;
            for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
            {
                var at = y * image.Width + x;
                if (rgba[at * 4] <= 127) continue;
                pixels[at] = true;
                left = Math.Min(left, x); top = Math.Min(top, y);
                right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1);
            }
            if (right <= left || bottom <= top) throw new InvalidDataException($"Masque de silhouette vide : {capture.Name}.");
            masks.Add(new(camera, pixels, left, top, right, bottom, capture.Name, capture.CloseUp));
        }
        if (masks.Count < 2) throw new InvalidDataException("Des masques de silhouette provenant de poses d’ajustement distinctes sont requis.");

        var frame = fit.Frame;
        var subpixel = maskName != "silhouette.png";
        var radius = 2 * MathF.Max(masks.Max(mask => frame.Convert(mask.Camera.Center).Length()),
            fit.Surface.Points.Max(point => point.Length()));
        var polyhedron = Cube(radius);
        foreach (var mask in masks)
        {
            token.ThrowIfCancellationRequested();
            if (mask.CloseUp) continue;
            var camera = mask.Camera;
            var origin = frame.Convert(camera.Center);
            var interior = camera.Ray(new((mask.Left + mask.Right) / 2f, (mask.Top + mask.Bottom) / 2f));
            var a = new Vector2(mask.Left, mask.Top);
            var b = new Vector2(mask.Right, mask.Top);
            var c = new Vector2(mask.Right, mask.Bottom);
            var d = new Vector2(mask.Left, mask.Bottom);
            if (mask.Top > 0) ClipEdge(a, b);
            if (mask.Right < camera.Width) ClipEdge(b, c);
            if (mask.Bottom < camera.Height) ClipEdge(c, d);
            if (mask.Left > 0) ClipEdge(d, a);
            // The camera only constrains the region in front of its image plane.
            polyhedron = Clip(polyhedron, new(Direction(Vector3.Transform(Vector3.UnitZ,
                Quaternion.Conjugate(camera.Rotation))), origin), radius);
            if (polyhedron.Count == 0) throw new InvalidDataException("Les silhouettes calibrées n’encadrent aucun volume commun.");

            void ClipEdge(Vector2 p, Vector2 q)
            {
                var normal = Vector3.Cross(camera.Ray(p), camera.Ray(q));
                if (Vector3.Dot(normal, interior) < 0) normal = -normal;
                polyhedron = Clip(polyhedron, new(Direction(normal), origin), radius);
            }
            Vector3 Direction(Vector3 vector) => Vector3.Normalize(new(Vector3.Dot(vector, frame.Lateral),
                Vector3.Dot(vector, frame.Up), Vector3.Dot(vector, frame.Front)));
        }
        var vertices = polyhedron.SelectMany(face => face).ToArray();
        if (vertices.Any(p => MathF.Max(MathF.Abs(p.X), MathF.Max(MathF.Abs(p.Y), MathF.Abs(p.Z))) >= radius * (1 - 1e-5f)))
            throw new InvalidDataException("Les silhouettes ne bornent pas le volume. Ajoutez des vues recouvrantes prises de directions opposées.");
        var min = vertices.Aggregate(Vector3.Min);
        var max = vertices.Aggregate(Vector3.Max);
        var hull = AutoMeshVisualHull.Reconstruct(min, max, spacing, Inside, token, manifoldContour: true, refineEdges: subpixel) with
        {
            Name = "Enveloppe approximée · silhouettes perspectives"
        };
        return new(hull, spacing, masks.Select(m => m.Name).ToArray());

        bool Inside(Vector3 point)
        {
            var unscaled = frame.Source(point);
            foreach (var mask in masks)
            {
                var camera = mask.Camera;
                if (camera.Project(unscaled) is not { } p)
                {
                    if (mask.CloseUp) continue;
                    return false;
                }
                if (p.X < 0 || p.Y < 0 || p.X >= camera.Width || p.Y >= camera.Height) continue;
                if (subpixel ? Coverage(mask, p) < .5f : !mask.Pixels[(int)p.Y * camera.Width + (int)p.X]) return false;
            }
            return true;
        }

        static float Coverage(Mask mask, Vector2 p)
        {
            var x = Math.Clamp(p.X - .5f, 0, mask.Camera.Width - 1);
            var y = Math.Clamp(p.Y - .5f, 0, mask.Camera.Height - 1);
            var left = (int)x;
            var top = (int)y;
            var right = Math.Min(left + 1, mask.Camera.Width - 1);
            var bottom = Math.Min(top + 1, mask.Camera.Height - 1);
            var u = x - left;
            var v = y - top;
            var upper = (1 - u) * At(left, top) + u * At(right, top);
            var lower = (1 - u) * At(left, bottom) + u * At(right, bottom);
            return (1 - v) * upper + v * lower;

            int At(int column, int row) => mask.Pixels[row * mask.Camera.Width + column] ? 1 : 0;
        }
    }

    private static List<Vector3[]> Cube(float radius)
    {
        var a = new Vector3(-radius, -radius, -radius);
        var b = new Vector3(radius, -radius, -radius);
        var c = new Vector3(radius, radius, -radius);
        var d = new Vector3(-radius, radius, -radius);
        var offset = new Vector3(0, 0, radius * 2);
        var (e, f, g, h) = (a + offset, b + offset, c + offset, d + offset);
        return [[a, b, c, d], [e, f, g, h], [a, b, f, e], [c, d, h, g], [a, d, h, e], [b, c, g, f]];
    }

    private static List<Vector3[]> Clip(List<Vector3[]> faces, Plane plane, float scale)
    {
        var clipped = new List<Vector3[]>(faces.Count + 1);
        var border = new List<Vector3>();
        var tolerance = scale * 1e-6f;
        foreach (var face in faces)
        {
            var output = new List<Vector3>(face.Length + 1);
            var previous = face[^1];
            var previousDistance = plane.Distance(previous);
            foreach (var p in face)
            {
                var distance = plane.Distance(p);
                if ((distance >= 0) != (previousDistance >= 0))
                {
                    var crossing = Vector3.Lerp(previous, p, previousDistance / (previousDistance - distance));
                    output.Add(crossing);
                    if (!border.Any(v => Vector3.DistanceSquared(v, crossing) < tolerance * tolerance)) border.Add(crossing);
                }
                if (distance >= 0) output.Add(p);
                previous = p;
                previousDistance = distance;
            }
            if (output.Count >= 3) clipped.Add(output.ToArray());
        }
        if (border.Count >= 3)
        {
            var center = border.Aggregate(Vector3.Zero, (sum, p) => sum + p) / border.Count;
            var right = Vector3.Normalize(Vector3.Cross(plane.Normal, Math.Abs(plane.Normal.Y) < .99f
                ? Vector3.UnitY : Vector3.UnitX));
            var up = Vector3.Cross(plane.Normal, right);
            clipped.Add(border.OrderBy(p => MathF.Atan2(Vector3.Dot(p - center, up), Vector3.Dot(p - center, right))).ToArray());
        }
        return clipped;
    }
}
