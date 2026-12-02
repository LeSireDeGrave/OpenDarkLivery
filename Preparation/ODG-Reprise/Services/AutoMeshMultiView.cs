// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal enum AutoMeshDirection { Side, Front, Rear, Top, OppositeSide }
internal sealed record AutoMeshImagePoint(float X, float Y);
internal sealed record AutoMeshScale(AutoMeshImagePoint Pixel, float Horizontal, float Vertical);
internal sealed record AutoMeshBackground(byte Red, byte Green, byte Blue, byte Tolerance);
internal sealed record AutoMeshFeature(string Name, AutoMeshImagePoint Pixel, string? Part = null,
    AutoMeshVector? ApproximateCenter = null, int? UvCode = null);
internal sealed record AutoMeshFiducial(string Name, AutoMeshImagePoint[] Corners);
internal sealed record AutoMeshSilhouette(string Name, AutoMeshDirection Direction, bool Holdout, int Width, int Height,
    AutoMeshScale[] Scale, AutoMeshImagePoint[]? Outline = null, string? Mask = null, AutoMeshBackground? Background = null,
    AutoMeshFeature[]? Features = null, string? CalibrationImage = null, AutoMeshFiducial[]? Fiducials = null);
internal sealed record AutoMeshMultiViewInput(int Version, string GuideHash, string Provenance, AutoMeshSilhouette[] Views,
    float? EnvelopeSpacing = null);
internal sealed record AutoMeshFeatureScore(string Name, double? InitialError, double? RefinedError, string Unit);
internal sealed record AutoMeshSilhouetteScore(string View, bool Holdout, double InitialIoU, double RefinedIoU,
    double InitialWidthError, double RefinedWidthError, double InitialHeightError, double RefinedHeightError,
    AutoMeshFeatureScore[] Features);
internal sealed record AutoMeshReprojection(string View, bool Holdout, double ErrorPixels);
internal sealed record AutoMeshTrack(int Code, AutoMeshVector Position, AutoMeshReprojection[] Reprojection);
internal sealed record AutoMeshMultiViewReport(string Provenance, AutoMeshSilhouetteScore[] Views,
    AutoMeshTrack[]? Tracks = null);
internal sealed record AutoMeshMultiViewResult(AutoMeshPart[] Parts, AutoMeshMultiViewReport Report, AutoMeshPart? Envelope);

internal static class AutoMeshMultiView
{
    internal static AutoMeshMultiViewResult Refine(IReadOnlyList<AutoMeshPart> parts, AutoMeshMultiViewInput input,
        string directory, string guideHash, float step, CancellationToken cancellation = default)
    {
        Validate(input, guideHash);
        if (!(step > 0) || !float.IsFinite(step)) throw new ArgumentOutOfRangeException(nameof(step));
        using var memory = RasterMemoryBudget.Reserve(checked(input.Views.Sum(
            view => (long)view.Width * view.Height * 4)));
        var views = input.Views.Select(view => Read(view, directory)).ToArray();
        var side = Required(AutoMeshDirection.Side);
        var top = Required(AutoMeshDirection.Top);
        var frontal = views.Where(view => !view.Spec.Holdout && view.Spec.Direction is AutoMeshDirection.Front or AutoMeshDirection.Rear).ToArray();
        if (frontal.Length == 0) throw new InvalidDataException("Une vue frontale ou arrière est requise pour le relief transversal.");

        var initial = views.ToDictionary(view => view, view => Project(parts, view, cancellation));
        var sideField = new Field(side.Reference, initial[side], side.Camera, step);
        var topField = new Field(top.Reference, initial[top], top.Camera, step);
        var frontFields = frontal.Select(view => (view.Spec.Direction, new Field(view.Reference, initial[view], view.Camera, step))).ToArray();
        var training = views.Where(view => !view.Spec.Holdout).ToArray();
        var scores = training.ToDictionary(view => view, view => Score(view.Reference, initial[view], view.Camera).IoU);
        var refined = parts.ToArray();
        var best = 0d;
        foreach (var controls in new Controls[] { new(1,0,0), new(1,.25f,.6f), new(1,.5f,.9f), new(1,1,1),
                     new(.5f,.5f,.9f), new(1,.25f,1), new(1,0,1), new(1,.22f,0), new(.65f,.4f,.3f) })
        {
            var candidate = parts.Select(part => Deform(part, controls)).ToArray();
            var gain = training.Sum(view =>
            {
                var improvement = Score(view.Reference, Project(candidate, view, cancellation), view.Camera).IoU - scores[view];
                return improvement >= 0 ? improvement : 3 * improvement;
            });
            if (gain <= best) continue;
            refined = candidate;
            best = gain;
        }
        var report = views.Select(view =>
        {
            var a = Score(view.Reference, initial[view], view.Camera);
            var b = Score(view.Reference, Project(refined, view, cancellation), view.Camera);
            return new AutoMeshSilhouetteScore(view.Spec.Name, view.Spec.Holdout, a.IoU, b.IoU, a.Width, b.Width, a.Height, b.Height,
                (view.Spec.Features ?? []).Select(feature => Evaluate(feature, view.Camera, parts, refined)).ToArray());
        }).ToArray();
        var envelope = input.EnvelopeSpacing is { } spacing ? Reconstruct(views,side,top,spacing,cancellation) : null;
        return new(refined, new(input.Provenance, report, Triangulate(views)), envelope);

        View Required(AutoMeshDirection direction)
        {
            var candidates = views.Where(view => !view.Spec.Holdout && view.Spec.Direction == direction).ToArray();
            if (candidates.Length != 1) throw new InvalidDataException($"Une vue de reconstruction {direction} est requise.");
            return candidates[0];
        }

        AutoMeshPart Deform(AutoMeshPart source, Controls controls)
        {
            cancellation.ThrowIfCancellationRequested();
            var points = source.Points.Select(point => Map(point, controls)).ToArray();
            var normals = new Vector3[points.Length];
            for (var i = 0; i < source.Indices.Length; i += 3)
            {
                var a = source.Indices[i];
                var b = source.Indices[i + 1];
                var c = source.Indices[i + 2];
                var normal = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
                normals[a] += normal;
                normals[b] += normal;
                normals[c] += normal;
            }
            for (var i = 0; i < normals.Length; i++)
                normals[i] = normals[i].LengthSquared() > 1e-16f ? Vector3.Normalize(normals[i]) : source.Normals[i];
            return source with { Points = points, Normals = normals };
        }

        Vector3 Map(Vector3 p, Controls controls)
        {
            var sideDelta = sideField.At(p.Z);
            var topDelta = topField.At(p.Z);
            var cross = 0f;
            var weight = 0f;
            foreach (var (direction, field) in frontFields)
            {
                var front = direction == AutoMeshDirection.Front;
                var w = Math.Clamp((front ? p.Z : -p.Z) / side.Camera.HorizontalSpan * 2, 0, 1);
                var edge = field.At(front ? p.X : -p.X);
                cross += w * edge.Upper;
                weight += w;
            }
            var crossResidual = weight > 0 ? cross / weight - sideDelta.Upper : 0;
            // Keep the ground and the longitudinal station fixed. Only the envelope influence
            // increases toward the exposed upper skin; all parts use the same deformation.
            var vertical = Math.Clamp(p.Y / Math.Max(step, sideDelta.InitialUpper), 0, 1);
            var height = p.Y + vertical * (controls.Side * sideDelta.Upper + .5f * controls.Cross * weight * crossResidual);
            var edgeWidth = p.X >= 0 ? topDelta.InitialUpper : -topDelta.InitialLower;
            var outer = Math.Clamp(Math.Abs(p.X) / Math.Max(step, edgeWidth), 0, 1);
            var width = p.X + controls.Top * outer * (p.X >= 0 ? topDelta.Upper : topDelta.Lower);
            return new(width, Math.Max(0, height), p.Z);
        }
    }

    internal static AutoMeshPart Reconstruct(AutoMeshMultiViewInput input, string directory, string guideHash,
        CancellationToken cancellation = default)
    {
        Validate(input, guideHash);
        if (input.EnvelopeSpacing is not { } spacing)
            throw new InvalidDataException("Renseignez le pas de reconstruction de l’enveloppe en mètres.");
        using var memory = RasterMemoryBudget.Reserve(checked(input.Views.Sum(
            view => (long)view.Width * view.Height * 4)));
        var views = input.Views.Where(view => !view.Holdout).Select(view => Read(view,directory)).ToArray();
        var side = views.Where(view => view.Spec.Direction == AutoMeshDirection.Side).ToArray();
        var top = views.Where(view => view.Spec.Direction == AutoMeshDirection.Top).ToArray();
        if (side.Length != 1 || top.Length != 1)
            throw new InvalidDataException("L’enveloppe multivue exige un profil et une vue de dessus.");
        return Reconstruct(views,side[0],top[0],spacing,cancellation);
    }

    private static AutoMeshPart Reconstruct(View[] views, View side, View top, float spacing, CancellationToken cancellation)
    {
        var constraints = views.Where(view => !view.Spec.Holdout).ToArray();
        if (!constraints.Any(view => view.Spec.Direction is AutoMeshDirection.Front or AutoMeshDirection.Rear))
            throw new InvalidDataException("L’enveloppe multivue exige une vue avant ou arrière.");
        var s = Bounds(side.Reference, side.Camera.Width);
        var t = Bounds(top.Reference, top.Camera.Width);
        var minimum = new Vector3((top.Camera.Y-t.Max.Y)/top.Camera.ScaleY, (side.Camera.Y-s.Max.Y)/side.Camera.ScaleY,
            (s.Min.X-side.Camera.X)/side.Camera.ScaleX);
        var maximum = new Vector3((top.Camera.Y-t.Min.Y)/top.Camera.ScaleY, (side.Camera.Y-s.Min.Y)/side.Camera.ScaleY,
            (s.Max.X-side.Camera.X)/side.Camera.ScaleX);
        return AutoMeshVisualHull.Reconstruct(minimum,maximum,spacing,Inside,cancellation);

        bool Inside(Vector3 point)
        {
            foreach (var view in constraints)
            {
                var pixel = view.Camera.Project(point);
                var (x,y) = ((int)MathF.Round(pixel.X),(int)MathF.Round(pixel.Y));
                if (x < 0 || y < 0 || x >= view.Spec.Width || y >= view.Spec.Height
                    || view.Reference[y*view.Spec.Width+x] == 0) return false;
            }
            return true;
        }
    }

    private static void Validate(AutoMeshMultiViewInput input,string guideHash)
    {
        if (input.Version != 1 || string.IsNullOrWhiteSpace(input.Provenance) || string.IsNullOrWhiteSpace(guideHash)
            || !string.Equals(input.GuideHash, guideHash, StringComparison.OrdinalIgnoreCase)
            || input.Views == null || input.Views.Any(view => view == null || view.Width <= 0 || view.Height <= 0)
            || input.Views.Select(view => view.Name).Distinct(StringComparer.Ordinal).Count() != input.Views.Length)
            throw new InvalidDataException("Le dossier multivue doit identifier ses sources, ses vues et le gabarit du projet.");
    }

    private readonly record struct Controls(float Top, float Side, float Cross);

    private static AutoMeshTrack[] Triangulate(View[] views)
    {
        var matches = views.SelectMany(view => (view.Spec.Features ?? []).Where(feature => feature.UvCode.HasValue)
            .Select(feature => (View: view, Feature: feature))).GroupBy(match => match.Feature.UvCode!.Value);
        var tracks = new List<AutoMeshTrack>();
        foreach (var group in matches)
        {
            if (group.Count(match => !match.View.Spec.Holdout) < 2) continue;
            var sum = Vector3.Zero;
            var count = Vector3.Zero;
            foreach (var (view, feature) in group.Where(match => !match.View.Spec.Holdout))
            {
                var (horizontal,vertical) = view.Camera.Axes();
                var x = (feature.Pixel.X-view.Camera.X)/view.Camera.ScaleX;
                var y = (view.Camera.Y-feature.Pixel.Y)/view.Camera.ScaleY;
                sum += horizontal*x + vertical*y;
                count += Vector3.Abs(horizontal)+Vector3.Abs(vertical);
            }
            if (count.X == 0 || count.Y == 0 || count.Z == 0) continue;
            var point = sum/count;
            var errors = group.Select(match =>
            {
                var p = match.View.Camera.Project(point);
                var pixel = match.Feature.Pixel;
                return new AutoMeshReprojection(match.View.Spec.Name,match.View.Spec.Holdout,double.Hypot(p.X-pixel.X,p.Y-pixel.Y));
            }).ToArray();
            tracks.Add(new(group.Key,new(point.X,point.Y,point.Z),errors));
        }
        return tracks.OrderBy(track => track.Code).ToArray();
    }

    private static AutoMeshFeatureScore Evaluate(AutoMeshFeature feature, Camera camera,
        IReadOnlyList<AutoMeshPart> initial, IReadOnlyList<AutoMeshPart> refined)
    {
        var pixel = new Vector2(feature.Pixel.X,feature.Pixel.Y);
        if (feature.UvCode is { } code)
        {
            var uv = AutoMeshUvMarker.Coordinates(code);
            return new(feature.Name, UvError(initial), UvError(refined), "UV");
            double? UvError(IReadOnlyList<AutoMeshPart> mesh) => PickUv(mesh, camera, pixel) is { } actual
                ? Vector2.Distance(uv, actual) : null;
        }

        var candidates = Enumerable.Range(0,initial.Count).Where(i => initial[i].Name == feature.Part);
        var index = candidates.DefaultIfEmpty(-1).MinBy(i => i < 0 ? float.PositiveInfinity
            : Vector3.DistanceSquared(Center(initial[i]),feature.ApproximateCenter!.Value));
        return index < 0 ? new(feature.Name,null,null,"px")
            : new(feature.Name,CenterError(initial[index]),CenterError(refined[index]),"px");

        static Vector3 Center(AutoMeshPart part) =>
            (part.Points.Aggregate(Vector3.Min)+part.Points.Aggregate(Vector3.Max))/2;
        double CenterError(AutoMeshPart part)
        {
            var projected = camera.Project(Center(part));
            return Vector2.Distance(pixel,new(projected.X,projected.Y));
        }
    }

    private static Vector2? PickUv(IReadOnlyList<AutoMeshPart> parts, Camera camera, Vector2 sample)
    {
        var closest = float.NegativeInfinity;
        Vector2? result = null;
        foreach (var part in parts)
        {
            var screen = part.Points.Select(camera.Project).Select(p => new Vector2(p.X,p.Y)).ToArray();
            for (var i = 0; i < part.Indices.Length; i += 3)
            {
                var (a,b,c) = (part.Indices[i],part.Indices[i+1],part.Indices[i+2]);
                var u = screen[b]-screen[a];
                var v = screen[c]-screen[a];
                var d = sample-screen[a];
                var det = Cross(u,v);
                if (Math.Abs(det) < 1e-6f) continue;
                var y = Cross(d,v)/det;
                var z = Cross(u,d)/det;
                var x = 1-y-z;
                if (x < 0 || y < 0 || z < 0) continue;
                var position = part.Points[a]*x+part.Points[b]*y+part.Points[c]*z;
                var depth = camera.Depth(position);
                if (depth <= closest) continue;
                closest = depth;
                result = part.Uvs is { } uv ? uv[a]*x+uv[b]*y+uv[c]*z : null;
            }
        }
        return result;

        static float Cross(Vector2 a,Vector2 b) => a.X*b.Y-a.Y*b.X;
    }

    private static View Read(AutoMeshSilhouette spec, string directory)
    {
        if (string.IsNullOrWhiteSpace(spec.Name) || spec.Width <= 0 || spec.Height <= 0 || !Enum.IsDefined(spec.Direction)
            || spec.Scale is not { Length: >= 2 })
            throw new InvalidDataException("Vue ou étalonnage orthographique incomplet.");
        if (spec.Fiducials is { Length: > 0 } marks)
        {
            using var image = LoadImage(spec.CalibrationImage, "Image de calibration");
            var features = new List<AutoMeshFeature>(spec.Features ?? []);
            foreach (var mark in marks)
            {
                if (mark?.Corners is not { Length: 4 } corners || corners.Any(corner => corner == null)
                    || !AutoMeshUvMarker.TrySample(image,corners.Select(corner => new Vector2(corner.X,corner.Y)).ToArray(),out var id,out var p))
                    throw new InvalidDataException($"Code UV illisible dans « {spec.Name} ». Contrôlez les quatre coins du marqueur.");
                features.Add(new(mark.Name,new(p.X,p.Y),UvCode:id));
            }
            spec = spec with { Features = features.ToArray() };
        }
        if (spec.Features?.Any(feature => feature?.Pixel == null || string.IsNullOrWhiteSpace(feature.Name)
            || !(feature.Pixel.X >= 0 && feature.Pixel.X < spec.Width && feature.Pixel.Y >= 0 && feature.Pixel.Y < spec.Height)
            || (feature.UvCode is { } code ? code < 0 || code >= AutoMeshUvMarker.Grid*AutoMeshUvMarker.Grid
                : string.IsNullOrWhiteSpace(feature.Part) || feature.ApproximateCenter == null
                    || !float.IsFinite(feature.ApproximateCenter.Value.LengthSquared()))) == true)
            throw new InvalidDataException("Un repère de contrôle est invalide.");
        if (spec.Features?.Where(item => item.UvCode.HasValue).GroupBy(item => item.UvCode).Any(group => group.Count()>1) == true)
            throw new InvalidDataException("Un code de calibration apparaît plusieurs fois dans la même vue.");
        RasterMemoryBudget.Ensure(RasterMemoryBudget.PixelBytes(spec.Width, spec.Height) * 4);
        var camera = Camera.Fit(spec);
        byte[] reference;
        if (spec.Outline is { Length: >= 3 })
        {
            if (spec.Mask != null || spec.Background != null)
                throw new InvalidDataException("Choisissez un contour, un masque ou un fond uni par vue.");
            using var path = new SKPath();
            var i = 0;
            foreach (var point in spec.Outline)
            {
                if (point == null || !(point.X >= 0 && point.X < spec.Width && point.Y >= 0 && point.Y < spec.Height))
                    throw new InvalidDataException("Un point du contour sort de l’image.");
                if (i++ == 0) path.MoveTo(point.X, point.Y);
                else path.LineTo(point.X, point.Y);
            }
            path.Close();
            reference = Draw(spec, (canvas, paint) => canvas.DrawPath(path, paint));
        }
        else
        {
            using var image = LoadImage(spec.Mask,"Masque ou photo de silhouette");
            var pixels = image.Pixels;
            reference = new byte[pixels.Length];
            for (var i = 0; i < pixels.Length; i++)
            {
                var pixel = pixels[i];
                var include = spec.Background is { } key
                    ? Math.Max(Math.Max(Math.Abs(pixel.Red-key.Red),Math.Abs(pixel.Green-key.Green)),Math.Abs(pixel.Blue-key.Blue)) > key.Tolerance
                    : pixel.Red + pixel.Green + pixel.Blue >= 384;
                if (pixel.Alpha >= 128 && include) reference[i] = 255;
            }
        }
        if (!reference.Any(value => value != 0)) throw new InvalidDataException($"La silhouette « {spec.Name} » est vide.");
        return new(spec, camera, reference);

        SKBitmap LoadImage(string? file,string label)
        {
            if (string.IsNullOrWhiteSpace(file) || Path.GetFileName(file) != file)
                throw new InvalidDataException($"{label} : choisissez un fichier situé à côté du profil.");
            using var stream = File.OpenRead(Path.Combine(directory,file));
            using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException($"{label} illisible.");
            if (codec.Info.Width != spec.Width || codec.Info.Height != spec.Height)
                throw new InvalidDataException($"{label} : dimensions incompatibles avec la vue.");
            return SKBitmap.Decode(codec) ?? throw new InvalidDataException($"{label} illisible.");
        }
    }

    private static byte[] Project(IReadOnlyList<AutoMeshPart> parts, View view, CancellationToken cancellation)
    {
        return Draw(view.Spec, (canvas, paint) =>
        {
            foreach (var part in parts)
            {
                cancellation.ThrowIfCancellationRequested();
                var points = part.Points.Select(view.Camera.Project).ToArray();
                using var path = new SKPath();
                for (var i = 0; i < part.Indices.Length; i += 3)
                {
                    var a = points[part.Indices[i]];
                    var b = points[part.Indices[i+1]];
                    var c = points[part.Indices[i+2]];
                    if ((b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X) < 0) (b,c) = (c,b);
                    path.MoveTo(a);
                    path.LineTo(b);
                    path.LineTo(c);
                    path.Close();
                }
                canvas.DrawPath(path, paint);
            }
        });
    }

    private static byte[] Draw(AutoMeshSilhouette spec, Action<SKCanvas, SKPaint> draw)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(spec.Width, spec.Height, SKColorType.Alpha8, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.White };
        canvas.Clear(SKColors.Transparent);
        draw(canvas, paint);
        canvas.Flush();
        var mask = new byte[checked(spec.Width * spec.Height)];
        var pixels = bitmap.GetPixelSpan();
        for (var y = 0; y < spec.Height; y++)
            pixels.Slice(y * bitmap.RowBytes, spec.Width).CopyTo(mask.AsSpan(y * spec.Width));
        return mask;
    }

    private static (double IoU, double Width, double Height) Score(byte[] reference, byte[] model, Camera camera)
    {
        var overlap = 0;
        var union = 0;
        for (var i = 0; i < reference.Length; i++)
        {
            if ((reference[i] | model[i]) != 0) union++;
            if ((reference[i] & model[i]) != 0) overlap++;
        }
        var a = Extent(reference, camera.Width);
        var b = Extent(model, camera.Width);
        return (overlap / (double)union, Math.Abs(a.X-b.X)/camera.ScaleX, Math.Abs(a.Y-b.Y)/camera.ScaleY);
    }

    private static Vector2 Extent(byte[] pixels, int width)
    {
        var (min,max) = Bounds(pixels,width);
        return max.X < 0 ? Vector2.Zero : max-min+Vector2.One;
    }

    private static (Vector2 Min,Vector2 Max) Bounds(byte[] pixels, int width)
    {
        var min = new Vector2(width, pixels.Length / width);
        var max = new Vector2(-1, -1);
        for (var i = 0; i < pixels.Length; i++)
        {
            if (pixels[i] == 0) continue;
            var point = new Vector2(i % width, i / width);
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        return (min,max);
    }

    private sealed record View(AutoMeshSilhouette Spec, Camera Camera, byte[] Reference);
    private sealed record Camera(AutoMeshDirection Direction, int Width, int Height, float ScaleX, float ScaleY, float X, float Y)
    {
        public float HorizontalSpan => Width / ScaleX;
        public float Depth(Vector3 p) => Direction switch
        {
            AutoMeshDirection.Top => p.Y,
            AutoMeshDirection.Front => p.Z,
            AutoMeshDirection.Rear => -p.Z,
            AutoMeshDirection.Side => p.X,
            _ => -p.X
        };
        public SKPoint Project(Vector3 p)
        {
            var (horizontal,vertical) = Axes();
            return new(X + ScaleX * Vector3.Dot(horizontal,p), Y - ScaleY * Vector3.Dot(vertical,p));
        }

        public (Vector3 Horizontal,Vector3 Vertical) Axes()
        {
            var horizontal = Direction switch
            {
                AutoMeshDirection.Top or AutoMeshDirection.Side => Vector3.UnitZ,
                AutoMeshDirection.OppositeSide => -Vector3.UnitZ,
                AutoMeshDirection.Rear => -Vector3.UnitX,
                _ => Vector3.UnitX
            };
            return (horizontal,Direction == AutoMeshDirection.Top ? Vector3.UnitX : Vector3.UnitY);
        }

        internal static Camera Fit(AutoMeshSilhouette view)
        {
            if (view.Scale.Any(mark => mark?.Pixel == null || !float.IsFinite(mark.Horizontal) || !float.IsFinite(mark.Vertical)
                || !float.IsFinite(mark.Pixel.X) || !float.IsFinite(mark.Pixel.Y)))
                throw new InvalidDataException("Repères de caméra invalides.");
            var (sx,x) = Linear(mark => mark.Horizontal, mark => mark.Pixel.X);
            var (sy,y) = Linear(mark => -mark.Vertical, mark => mark.Pixel.Y);
            if (!(sx > 0 && sy > 0) || !float.IsFinite(sx + sy + x + y))
                throw new InvalidDataException($"Les repères de caméra « {view.Name} » sont dégénérés ou inversés.");
            return new(view.Direction, view.Width, view.Height, sx, sy, x, y);

            (float Scale, float Offset) Linear(Func<AutoMeshScale,float> world, Func<AutoMeshScale,float> pixel)
            {
                var meanW = view.Scale.Average(world);
                var meanP = view.Scale.Average(pixel);
                var sum = view.Scale.Sum(mark => Math.Pow(world(mark)-meanW, 2));
                var slope = (float)(view.Scale.Sum(mark => (double)(world(mark)-meanW)*(pixel(mark)-meanP))/sum);
                return (slope, meanP-slope*meanW);
            }
        }
    }

    private sealed class Field
    {
        private readonly Camera _camera;
        private readonly Vector4[] _samples;

        internal Field(byte[] target, byte[] source, Camera camera, float step)
        {
            _camera = camera;
            var window = Math.Max(1, (int)Math.Min(camera.Width, Math.Ceiling(step * camera.ScaleX)));
            var columns = new Vector4?[camera.Width];
            for (var x = 0; x < camera.Width; x++)
            {
                var a = Span(target,x);
                var b = Span(source,x);
                if (a == null || b == null) continue;
                columns[x] = new(a.Value.X-b.Value.X,a.Value.Y-b.Value.Y,b.Value.X,b.Value.Y);
            }
            _samples = new Vector4[columns.Length];
            var left = 0;
            var right = 0;
            var sum = Vector4.Zero;
            var n = 0;
            for (var x = 0; x < columns.Length; x++)
            {
                while (right < columns.Length && right <= x+window)
                    if (columns[right++] is { } sample) { sum += sample; n++; }
                while (left < x-window)
                    if (columns[left++] is { } sample) { sum -= sample; n--; }
                if (n > 0) _samples[x] = sum/n;
            }

            Vector2? Span(byte[] mask, int x)
            {
                var first = 0;
                while (first < camera.Height && mask[first*camera.Width+x] == 0) first++;
                if (first == camera.Height) return null;
                var last = camera.Height-1;
                while (mask[last*camera.Width+x] == 0) last--;
                return new((camera.Y-last)/camera.ScaleY,(camera.Y-first)/camera.ScaleY);
            }
        }

        public (float Lower, float Upper, float InitialLower, float InitialUpper) At(float coordinate)
        {
            var u = Math.Clamp(_camera.X + coordinate * _camera.ScaleX, 0, _samples.Length-1);
            var i = (int)u;
            var sample = Vector4.Lerp(_samples[i],_samples[Math.Min(i+1,_samples.Length-1)],u-i);
            return (sample.X,sample.Y,sample.Z,sample.W);
        }
    }
}
