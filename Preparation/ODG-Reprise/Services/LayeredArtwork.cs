// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record ArtworkLayer(string Name, int Left, int Top, bool Visible, bool Locked,
    double Opacity, string Blend, ImagePixels? Pixels, List<ArtworkLayer>? Children = null, bool RasterMaskBaked = false);
internal readonly record struct ArtworkKnot(Point Incoming, Point Anchor, Point Outgoing);
internal sealed record ArtworkContour(ArtworkKnot[] Knots, bool Closed);
internal sealed record ArtworkVector(string Name, List<ArtworkContour> Contours);

// Layers at each level run from back to front, including hidden layers and empty groups.
internal sealed record LayeredArtwork(int Width, int Height, int Entries, string Format,
    List<ArtworkLayer> Layers, List<string> Diagnostics)
{
    internal const long MaxSourceBytes = 512L * 1024 * 1024;
    internal const int MaxPixels = 320_000_000;
    internal const long MaxCompressedBytes = 220L * 1024 * 1024;
    internal List<ArtworkVector> Paths { get; init; } = [];
    private const double Unit = 25.4 / ImagePixels.FallbackDpi;

    internal static bool Supports(string path) => Path.GetExtension(path).ToLowerInvariant() is ".psd" or ".xcf";

    internal static LayeredArtwork Read(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        if (input.Length > MaxSourceBytes) throw new InvalidDataException("Le fichier dépasse 512 Mio.");
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".psd" => PsdArtworkReader.Read(input),
            ".xcf" => XcfArtworkReader.Read(input),
            _ => throw new NotSupportedException("Choisissez un document PSD ou XCF.")
        };
    }

    internal Document ToDocument(string path)
    {
        var document = new Document
        {
            Title = Path.GetFileNameWithoutExtension(path),
            PageBounds = new(0, 0, Width * Unit, Height * Unit)
        };
        var notes = new List<string>(Diagnostics);
        var roles = new Dictionary<Guid, ArtworkLayerRole>();
        var initial = document.ActiveLayer;
        foreach (var source in Layers)
        {
            var layer = new Layer(source.Name) { IsVisible = source.Visible, IsLocked = source.Locked };
            layer.AddShape(ToShape(source, top: true));
            document.AddLayer(layer);
            RememberRole(layer.Id, source.Name);
        }
        if (Paths.Count > 0)
        {
            var vectors = new Layer("Tracés importés") { IsVisible = false };
            foreach (var source in Paths)
            {
                var strokes = new List<IShape>();
                foreach (var contour in source.Contours)
                {
                    if (contour.Knots.Length < 2 || contour.Knots.Any(knot =>
                        !Fits(knot.Incoming) || !Fits(knot.Anchor) || !Fits(knot.Outgoing)))
                    {
                        notes.Add($"{source.Name} · contour non transposé, coordonnées ou nombre de points invalides.");
                        continue;
                    }
                    var nodes = contour.Knots.Select(knot => new PathNode(ToMillimeters(knot.Anchor))).ToArray();
                    var edges = new List<IPathSegment>();
                    for (var i = 0; i < nodes.Length - (contour.Closed ? 0 : 1); i++)
                    {
                        var next = (i + 1) % nodes.Length;
                        edges.Add(new PathCubicBezierSegment(Guid.NewGuid(), nodes[i].Id, nodes[next].Id,
                            ToMillimeters(contour.Knots[i].Outgoing), ToMillimeters(contour.Knots[next].Incoming)));
                    }
                    strokes.Add(new PathShape(nodes, edges, contour.Closed, new StrokeStyle(), name: source.Name));
                }
                if (strokes.Count == 1) vectors.AddShape(strokes[0]);
                else if (strokes.Count > 1) vectors.AddShape(new GroupShape(strokes, name: source.Name));
            }
            if (vectors.Shapes.Count > 0)
            {
                notes.Add("Les courbes de Bézier converties sont modifiables dans le calque masqué « Tracés importés ».");
                document.AddLayer(vectors);
                roles.Add(vectors.Id, ArtworkLayerRole.Reference);
            }
        }
        document.LayeredSource = new(Format, Width, Height, notes.ToArray(), roles);
        document.AddLayer(new Layer("Décoration"));
        document.ActiveLayerId = document.Layers[^1].Id;
        document.Layers.Remove(initial);
        return document;

        void RememberRole(Guid id, string name)
        {
            var role = ArtworkLayerRoles.FromSourceName(name);
            if (role != ArtworkLayerRole.Decoration) roles.Add(id, role);
        }

        IShape ToShape(ArtworkLayer source, bool top = false)
        {
            IShape shape = source.Pixels is { } pixels
                ? new ImageShape(pixels, new((source.Left + pixels.Width * .5) * Unit,
                    (source.Top + pixels.Height * .5) * Unit), name: source.Name)
                    { ArtworkBlend = source.Blend, ArtworkMaskBaked = source.RasterMaskBaked }
                : new GroupShape(source.Children?.Select(child => ToShape(child)) ?? [], name: source.Name);
            shape.IsVisible = top || source.Visible;
            shape.IsLocked = !top && source.Locked;
            shape.VisualStyle.Opacity = source.Opacity;
            RememberRole(shape.Id, source.Name);
            return shape;
        }
    }

    private static Point ToMillimeters(Point point) => new(point.X * Unit, point.Y * Unit);
    private static bool Fits(Point point) => double.IsFinite(point.X) && double.IsFinite(point.Y)
        && Math.Abs(point.X * Unit) <= GeometryConstants.MaxCoordinate && Math.Abs(point.Y * Unit) <= GeometryConstants.MaxCoordinate;

    internal static IDisposable ReserveDecode(IEnumerable<long> surfaces)
    {
        var sizes = surfaces.ToArray();
        var total = sizes.Sum();
        if (total <= 0) throw new InvalidDataException("Le document ne contient aucun calque de peinture exploitable.");
        if (total > MaxPixels || sizes.Length > 128)
            throw new InvalidDataException($"Le document contient {total:N0} pixels de calques, au-delà du budget de 128 images ou 320 Mpx.");
        return RasterMemoryBudget.Reserve(Math.Min(total * 4, MaxCompressedBytes) + sizes.Max() * 8 + RasterMemoryBudget.WorkspaceBytes);
    }

    internal static ImagePixels Pixels(int width, int height, byte[] rgba, byte[]? icc, bool compact = true)
    {
        if (icc != null)
        {
            using var profile = SKColorSpace.CreateIcc(icc) ?? throw new InvalidDataException("Profil ICC RVB non reconnu.");
            using var srgb = SKColorSpace.CreateSrgb();
            if (!profile.IsSrgb)
            {
                var converted = new byte[rgba.Length];
                var source = GCHandle.Alloc(rgba, GCHandleType.Pinned);
                try
                {
                    var target = GCHandle.Alloc(converted, GCHandleType.Pinned);
                    try
                    {
                        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul, profile);
                        using var pixmap = new SKPixmap(info, source.AddrOfPinnedObject(), width * 4);
                        var destination = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul, srgb);
                        if (!pixmap.ReadPixels(destination, target.AddrOfPinnedObject(), width * 4, 0, 0))
                            throw new InvalidDataException("Conversion du profil ICC en sRGB impossible.");
                    }
                    finally { target.Free(); }
                }
                finally { source.Free(); }
                rgba = converted;
            }
        }
        return compact ? ImagePixels.CompressRgba(width, height, rgba)
            : ImagePixels.TakeRgba(width, height, rgba, ImagePixels.FallbackDpi, ImagePixels.FallbackDpi,
                ImageDpiOrigin.Fallback, ImageDpiOrigin.Fallback, ImageOrientation.Normal);
    }

    internal static long TrackCompressed(long bytes, ImagePixels? pixels)
    {
        bytes += pixels?.Compressed?.Blocks.Sum(block => (long)block.Length) ?? 0;
        if (bytes > MaxCompressedBytes) throw new InvalidDataException("Les calques compressés dépassent 220 Mio.");
        return bytes;
    }

    internal static void ApplyMask(byte[] rgba, int width, int height, byte[] plane, int maskWidth,
        int maskHeight, long offsetX, long offsetY, byte outside, bool invert)
    {
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var mx = x - offsetX;
            var my = y - offsetY;
            var value = mx >= 0 && mx < maskWidth && my >= 0 && my < maskHeight
                ? plane[(int)(my * maskWidth + mx)] : outside;
            var alpha = (y * width + x) * 4 + 3;
            rgba[alpha] = (byte)((rgba[alpha] * (invert ? 255 - value : value) + 127) / 255);
        }
    }
}
