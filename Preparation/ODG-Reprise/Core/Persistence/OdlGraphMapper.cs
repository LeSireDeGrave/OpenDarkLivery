// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Core.Persistence;

internal static class OdlGraphMapper
{
    private static readonly HashSet<string> Supported = new(StringComparer.Ordinal)
    {
        "LineShape", "RectangleShape", "CircleShape", "EllipseShape", "PolygonShape", "TriangleShape",
        "RegularPolygonShape", "StarShape", "SpiralShape", "DiamondShape", "PathShape", "CompoundPathShape",
        "TextShape", "ImageShape", "GroupShape", "DynamicArrayShape", "LinkedCloneShape", "VectorMasterShape",
        "BezierShape", "PolylineShape", "ArcShape", "CustomShape"
    };

    private static readonly ConditionalWeakTable<ImagePixels, List<(string Path, byte[] Bytes)>> CompressedImages = new();
    private static readonly Dictionary<string, WeakReference<ImagePixels>> SharedPixels = new(StringComparer.Ordinal);
    private static int _imagesSincePruning;

    internal static ImagePixels ShareVerifiedPixels(ImagePixels pixels)
    {
        lock (SharedPixels)
        {
            if (SharedPixels.TryGetValue(pixels.ContentKey, out var reference) && reference.TryGetTarget(out var existing))
                return existing;
            if (++_imagesSincePruning >= 64)
            {
                foreach (var key in SharedPixels.Where(entry => !entry.Value.TryGetTarget(out _)).Select(entry => entry.Key).ToArray())
                    SharedPixels.Remove(key);
                _imagesSincePruning = 0;
            }
            SharedPixels[pixels.ContentKey] = new(pixels);
            return pixels;
        }
    }

    private static List<(string Path, byte[] Bytes)> CompressImage(ImagePixels p)
    {
        var blocks = new List<(string, byte[])>();
        foreach (var encoded in (p.Compressed ?? CompressedRgba.Encode(p.Rgba)).Blocks)
            blocks.Add(("assets/" + OdlArchive.Hash(encoded) + ".rgz", encoded));
        return blocks;
    }

    internal static OdlSnapshot CaptureForSave(Document doc) => Capture(doc, streamRaw: true);

    internal static OdlSnapshot Capture(Document doc, bool captureBlobs = true, bool standaloneAtlas = false,
        OdlAttachment? atlasProfile = null, bool streamRaw = false)
    {
        var mapper = new DocumentNodeMapper(sharedRaster: true, captureRasterBytes: false);
        var nodes = new List<OdlNode>();
        var originalPaths = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var originalBlobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var seen = new HashSet<Guid>();
        // Preflight the entire live hierarchy before any mapper can inspect a linked source.
        var preflight = new HashSet<Guid>();
        var preflightPixels = new HashSet<string>(StringComparer.Ordinal);
        var rawBlocks = streamRaw ? new OdlRawBlocks() : null;
        long pixelCount = 0, scratch = 0;
        long pendingCompression = 0;
        void Check(IShape shape, int depth)
        {
            OdlArchive.Require(depth <= 32 && preflight.Add(shape.Id), "Hiérarchie invalide.");
            OdlArchive.Require(shape.GetType().Assembly == typeof(Document).Assembly && Supported.Contains(shape.GetType().Name), $"Type graphique non sérialisable : {shape.GetType().Name} ; sauvegarde refusée.");
            OdlArchive.Require(shape is not ImageShape { Link: not null }, "Image liée externe non autonome ; sauvegarde refusée sans perdre sa liaison.");
            if (shape is ImageShape { SourceName: { } source })
                OdlArchive.Require(!source.Contains('/') && !source.Contains('\\') && !Path.IsPathFullyQualified(source), "Le nom de l'image contient un chemin local ; sauvegarde refusée.");
            if (shape is ImageShape raster && preflightPixels.Add(raster.Pixels.ContentKey))
            {
                pixelCount = checked(pixelCount + (long)raster.Pixels.Width * raster.Pixels.Height);
                if (raster.Pixels.Compressed != null || doc.Livery is { TemplateLayers.Length: > 0 })
                    scratch = Math.Max(scratch, RasterMemoryBudget.PixelBytes(raster.Pixels.Width, raster.Pixels.Height));
                if (raster.Pixels.Compressed == null)
                    pendingCompression += RasterMemoryBudget.PixelBytes(raster.Pixels.Width, raster.Pixels.Height);
            }
            if (shape is IGroupShape g) foreach (var child in g.Children) Check(child, depth + 1);
        }
        foreach (var root in doc.Layers.SelectMany(l => l.Shapes)) Check(root, 0);
        doc.LayeredSource?.Validate();
        if (captureBlobs)
        {
            long rasterCost = doc.LayeredSource != null
                ? Math.Min(checked(pendingCompression * 2), LayeredArtwork.MaxCompressedBytes)
                : streamRaw ? checked(scratch * 2) : checked(pixelCount * 8);
            RasterMemoryBudget.Ensure(checked(rasterCost + preflight.Count * 4096L +
                doc.Layers.Count * 512L + RasterMemoryBudget.WorkspaceBytes));
        }
        void Visit(IShape shape, int depth)
        {
            OdlArchive.Require(depth <= 32 && seen.Add(shape.Id), "Hiérarchie cyclique, dupliquée ou trop profonde.");
            OdlArchive.Require(shape.GetType().Assembly == typeof(Document).Assembly && Supported.Contains(shape.GetType().Name),
                $"Type graphique non sérialisable : {shape.GetType().Name}. Sauvegarde refusée.");
            if (shape is ImageShape { Link: not null })
                throw new InvalidDataException("Image liée externe : sauvegarde refusée pour ne pas perdre la liaison. Incorporer explicitement l'image avant de sauvegarder.");
            if (shape is TextShape { OdlV1Box: not null } legacy)
                OdlArchive.Require(UnsupportedV1TextProperty(legacy) == null,
                    "Texte de compatibilité V1 : propriété " + UnsupportedV1TextProperty(legacy) + " incompatible ; sauvegarde refusée.");
            var data = mapper.ToData(shape);
            string? originalImage = null;
            if (shape is ImageShape imageShape && doc.OdlOriginalImageObjects.TryGetValue(shape.Id, out var originalRef) && originalRef.Pixels == imageShape.Pixels.ContentKey)
            {
                OdlArchive.Require(doc.OdlOriginalImages.TryGetValue(originalRef.Hash, out var encoded) && OdlArchive.Hash(encoded) == originalRef.Hash, "Original d'image V1 absent ou modifié.");
                originalImage = "assets/" + originalRef.Hash + OdlArchive.ImageExtension(encoded);
                if (captureBlobs) originalBlobs.TryAdd(originalImage, encoded.ToArray());
                if (!originalPaths.TryGetValue(originalRef.Pixels, out var paths)) originalPaths.Add(originalRef.Pixels, paths = new(StringComparer.Ordinal));
                paths.Add(originalImage);
            }
            string kind; object state;
            if (data.Group is { } g) { kind = "group"; state = new OdlGroup(g.Name, g.IsVisible, g.IsLocked, g.Array); }
            else if (data.VectorMaster != null) { kind = "master"; state = data.VectorMaster; }
            else if (data.Clone != null) { kind = "clone"; state = data.Clone; }
            else if (data.Image != null) { kind = "image"; state = data.Image; }
            else if (data.Text != null) { kind = "text"; state = data.Text; }
            else if (data.Path != null) { kind = "path"; state = data.Path; }
            else { kind = "shape"; state = data.Shape!; }
            nodes.Add(new OdlNode
            {
                Id = shape.Id, Kind = kind, State = JsonSerializer.SerializeToElement(state, state.GetType(), OdlArchive.Json),
                Children = shape is IGroupShape group ? group.Children.Select(c => c.Id).ToArray() : Array.Empty<Guid>(),
                Transform = shape.DocumentTransform, EditingLocks = shape.EditingLocks, Flattened = shape.IsFlattened,
                Pivot = data.AffineGroupPivot, Style = VisualStyleMapper.ToData(shape.VisualStyle),
                Stroke = CaptureStroke(shape.VisualStyle.Stroke),
                Reference = shape is ShapeBase ? new(shape.Reflection, shape.InitialWidth, shape.InitialHeight) : null,
                OwnedPaths = shape is VectorMasterShape master ? new[] { master.Geometry }.Concat(master.Appearance).Select(CaptureOwned).ToList()
                    : shape is CompoundPathShape compound ? compound.Contours.Select(CaptureOwned).ToList() : new(),
                VectorizationProfile = data.ExperimentalVectorizationProfile, ImportedColorIndex = data.LightBurnCutIndex,
                V1TextBox = (shape as TextShape)?.OdlV1Box, OriginalImage = originalImage,
                DdsSource = (shape as ImageShape)?.DdsOriginal?.Capture(captureBlobs ? originalBlobs : null)
            });
            if (shape is IGroupShape children) foreach (var child in children.Children) Visit(child, depth + 1);
        }
        foreach (var root in doc.Layers.SelectMany(l => l.Shapes)) Visit(root, 0);
        var blobs = originalBlobs;
        var resources = new List<OdlRaster>();
        foreach (var (key, p) in mapper.RasterSources)
        {
            var originals = originalPaths.TryGetValue(key, out var paths) ? paths.Order(StringComparer.Ordinal).ToArray() : Array.Empty<string>();
            var parts = new List<string>();
            string path;
            if (originals.Length > 0) path = originals[0];
            else if (doc.LayeredSource != null)
            {
                if (p.Compressed != null) rawBlocks?.RememberCompressed(p);
                foreach (var (block, encoded) in CompressedImages.GetValue(p, CompressImage))
                {
                    parts.Add(block);
                    if (captureBlobs) blobs.TryAdd(block, encoded);
                }
                path = parts[0]; parts.RemoveAt(0);
            }
            else if (doc.Livery is { TemplateLayers.Length: > 0 } && p.Width <= 4096 && p.Height <= 4096
                && LiveryTextures.EncodePng(p.Width, p.Height, p.Rgba) is { Length: <= OdlArchive.MaxAssetBytes } encoded)
            {
                path = "assets/" + OdlArchive.Hash(encoded) + ".png";
                if (captureBlobs) blobs.TryAdd(path, encoded);
            }
            else if ((rawBlocks != null || !captureBlobs) && p.Compressed == null)
            {
                parts.AddRange(rawBlocks?.Add(p) ?? OdlRawBlocks.Paths(p));
                path = parts[0]; parts.RemoveAt(0);
            }
            else
            {
                var bytes = p.Rgba;
                for (long offset = 0; offset < bytes.Length; offset += OdlArchive.MaxAssetBytes)
                {
                    var slice = bytes.Slice((int)offset, (int)Math.Min(OdlArchive.MaxAssetBytes, bytes.Length - offset));
                    var part = "assets/" + OdlArchive.Hash(slice) + ".rgba";
                    if (captureBlobs && !blobs.ContainsKey(part)) blobs.Add(part, slice.ToArray());
                    parts.Add(part);
                }
                path = parts[0]; parts.RemoveAt(0);
            }
            resources.Add(new(key, path, p.Width, p.Height, p.DpiX, p.DpiY, p.DpiOriginX, p.DpiOriginY, p.SourceOrientation,
                originals, parts.ToArray()));
        }
        return new(new OdlScene
        {
            Livery = doc.Livery,
            GlobalColors=LinkedInks.ForSave(doc),
            Finishes = doc.Finishes?.Active(doc),
#if ODL_INTEGRATION_007B
            Studio007B = standaloneAtlas ? null : doc.CaptureLinks(),
#endif
            PortableModel = standaloneAtlas ? null : doc.PortableModel?.Capture(captureBlobs ? blobs : null),
            BlenderLink = standaloneAtlas ? null : doc.BlenderLink,
            UvProfile = (standaloneAtlas ? atlasProfile : doc.EmbeddedUvProfile)?.Capture(captureBlobs ? blobs : null),
            Atlases = standaloneAtlas ? null : doc.StudioAtlases?.Capture(captureBlobs ? blobs : null),
            Presentation = standaloneAtlas || doc.Presentation == null ? null : OdlStoredStudio.Capture(doc.Presentation, captureBlobs ? blobs : null),
            LayeredSource = doc.LayeredSource,
            BrowserFolders = doc.BrowserFolders.Length == 0 ? null : doc.BrowserFolders,
            BrowserFolderSlots = doc.BrowserFolderSlots.Count == 0 ? null : doc.BrowserFolderSlots,
            TransformationLinks = doc.TransformationLinks.ForSave(doc),
            Id = doc.OdlId, Title = doc.Title, Author = doc.Author, Created = doc.Created, Modified = doc.Modified,
            Page = new(doc.PageBounds.MinX, doc.PageBounds.MinY, doc.WidthMm, doc.HeightMm), ActiveLayer = doc.ActiveLayerId,
            Layers = doc.Layers.Select(l => new OdlLayer(l.Id, l.Name, l.Color, l.IsVisible, l.IsLocked,
                l.Shapes.Select(s => s.Id).ToArray(), l.ExportVisibility, l.BrowserFolder, (l as Layer)?.Fill)).ToList(),
            Objects = nodes, Resources = resources,
            Guides = doc.Guides.Select(WorkspaceGuideData.FromGuide).ToList()
        }, blobs) { Raw = rawBlocks };
    }

    private static string? UnsupportedV1TextProperty(TextShape t)
    {
        if (t.PathBinding != null) return nameof(t.PathBinding);
        if (t.FontFamilyName != TextShape.DefaultFontFamily) return nameof(t.FontFamilyName);
        if (Math.Abs(TypographyUnits.PointsToMillimeters(t.FontSize) - 28) >= 1e-10) return nameof(t.FontSize);
        if (t.IsBold) return nameof(t.IsBold); if (t.IsItalic) return nameof(t.IsItalic);
        if (t.IsUnderline) return nameof(t.IsUnderline); if (t.IsOverlineEnabled) return nameof(t.IsOverlineEnabled);
        if (t.IsStrikethrough) return nameof(t.IsStrikethrough); if (t.IsHighlightEnabled) return nameof(t.IsHighlightEnabled);
        if (t.TrackingEm != 0) return nameof(t.TrackingEm); if (t.LineHeightFactor != 1) return nameof(t.LineHeightFactor);
        if (t.WordSpacingEm != 0) return nameof(t.WordSpacingEm); if (t.BaselineShiftEm != 0) return nameof(t.BaselineShiftEm);
        if (t.TextAlignment != TextHorizontalAlignment.Left) return nameof(t.TextAlignment);
        if (t.VisualStyle.FillGradient != null) return "VisualStyle.FillGradient";
        if (t.VisualStyle.StainedGlass != null) return "VisualStyle.StainedGlass";
        if (t.VisualStyle.Stroke.IsEnabled) return "VisualStyle.Stroke.IsEnabled";
        return null;
    }

    internal static Document Restore(OdlSnapshot snapshot)
    {
        var s = snapshot.Scene;
        s.LayeredSource?.Validate();
        OdlArchive.Require(s.Id != Guid.Empty && s.Page != null && s.Objects != null && s.Layers != null && s.Guides != null && s.Resources != null &&
            s.Layers.Count > 0, "Structure V2 invalide.");
        var pixels = new Dictionary<string, ImagePixels>(StringComparer.Ordinal);
        var originals = new Dictionary<string, byte[]>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        long originalPixels = 0;
        long decodedBytes = 0, directBytes = 0;
        long largestCompressed = 0;
        foreach (var resource in s.Resources)
        {
            OdlArchive.Require(resource != null && resource.Width > 0 && resource.Height > 0 && resource.Path != null, "Ressource invalide.");
            var bytes = RasterMemoryBudget.PixelBytes(resource.Width, resource.Height);
            OdlArchive.Require(bytes <= Array.MaxLength, "Ressource trop grande pour le tampon RGBA contigu.");
            if (resource.Path.EndsWith(".rgz", StringComparison.Ordinal))
            {
                if (snapshot.Raw?.Compressed(resource.Id) == null)
                    largestCompressed = Math.Max(largestCompressed, bytes);
            }
            else if (snapshot.Raw?.Has(resource.Path) != true) decodedBytes = checked(decodedBytes + bytes);
            else if (snapshot.Raw.FromArchive) directBytes = checked(directBytes + bytes);
        }
        using var memory = RasterMemoryBudget.Reserve(checked(directBytes + decodedBytes * 2 + largestCompressed * 2
            + s.Layers.Count * 512L + s.Objects.Count * 512L));
        foreach (var r in s.Resources)
        {
            if (snapshot.Raw?.Has(r.Path) == true)
            {
                var shared = snapshot.Raw.Resolve(r, used);
                OdlArchive.Require(shared.ContentKey == r.Id && pixels.TryAdd(r.Id, ShareVerifiedPixels(shared)),
                    "Identité de ressource RGBA incohérente ou dupliquée.");
                continue;
            }
            OdlArchive.Require(snapshot.Blobs.ContainsKey(r.Path) && r.Parts != null, "Pixels absents.");
            byte[] raw;
            CompressedRgba? compressed = null;
            if (r.Path.EndsWith(".rgz", StringComparison.Ordinal))
            {
                OdlArchive.Require(s.LayeredSource != null, "Bloc compressé hors d’un projet PSD/XCF.");
                var slices = new[] { r.Path }.Concat(r.Parts).ToArray();
                foreach (var path in slices)
                {
                    OdlArchive.Require(path.EndsWith(".rgz", StringComparison.Ordinal)
                        && snapshot.Blobs.ContainsKey(path), "Blocs compressés incohérents.");
                    used.Add(path);
                }
                if (snapshot.Raw?.Compressed(r.Id) is { } frozen)
                {
                    var blocks = frozen.Compressed!.Blocks;
                    OdlArchive.Require(slices.Length == blocks.Count && r.Originals is { Length: 0 }
                        && slices.Select((path, i) => snapshot.Blobs[path].AsSpan().SequenceEqual(blocks[i])).All(equal => equal)
                        && pixels.TryAdd(r.Id, frozen), "Blocs compressés modifiés pendant l’enregistrement.");
                    continue;
                }
                compressed = new(slices.Select(path => snapshot.Blobs[path]).ToArray());
                raw = compressed.Decode(checked(r.Width * r.Height * 4));
            }
            else if (r.Path.EndsWith(".rgba", StringComparison.Ordinal))
            {
                var slices = new[] { r.Path }.Concat(r.Parts).ToArray();
                OdlArchive.Require(slices.All(path => path.EndsWith(".rgba", StringComparison.Ordinal) && snapshot.Blobs.ContainsKey(path)) &&
                    slices.Sum(path => (long)snapshot.Blobs[path].Length) == (long)r.Width * r.Height * 4, "Blocs RGBA incohérents.");
                raw = new byte[checked(r.Width * r.Height * 4)]; var offset = 0;
                foreach (var path in slices) { snapshot.Blobs[path].CopyTo(raw, offset); offset += snapshot.Blobs[path].Length; used.Add(path); }
            }
            else
            {
                OdlArchive.Require(r.Parts.Length == 0, "Blocs inattendus pour une image encodée.");
                var decoded = OdlArchive.DecodeImage(snapshot.Blobs[r.Path],
                    s.Livery is { TemplateLayers.Length: > 0 } ? (r.Width, r.Height) : null);
                OdlArchive.Require(decoded.Width == r.Width && decoded.Height == r.Height, "Dimensions d'image encodée incohérentes.");
                raw = decoded.CopyRgba(); used.Add(r.Path);
            }
            OdlArchive.Require(raw.LongLength == (long)r.Width * r.Height * 4, "Longueur des pixels incohérente.");
            var p = ImagePixels.TakeRgba(r.Width, r.Height, raw, r.DpiX, r.DpiY, r.OriginX, r.OriginY, r.Orientation, compressed);
            if (compressed != null)
                CompressedImages.Add(p, new[] { r.Path }.Concat(r.Parts).Select(path => (path, snapshot.Blobs[path])).ToList());
            OdlArchive.Require(p.ContentKey == r.Id && pixels.TryAdd(r.Id, ShareVerifiedPixels(p)), "Identité de ressource incohérente/dupliquée.");
            OdlArchive.Require(r.Originals != null && r.Originals.Length <= 128, "Originaux invalides.");
            foreach (var path in r.Originals)
            {
                originalPixels = checked(originalPixels + (long)r.Width * r.Height);
                OdlArchive.Require(originalPixels <= 16000000 && originals.Count < 128, "Budget des originaux d'image dépassé.");
                OdlArchive.Require(snapshot.Blobs.ContainsKey(path), "Original d'image absent.");
                var bytes = snapshot.Blobs[path];
                var decoded = OdlArchive.DecodeImage(bytes);
                OdlArchive.Require(decoded.Width == r.Width && decoded.Height == r.Height && decoded.CopyRgba().AsSpan().SequenceEqual(raw), "Original d'image différent des pixels.");
                OdlArchive.Require(originals.TryAdd(OdlArchive.Hash(bytes), bytes), "Original d'image dupliqué."); used.Add(path);
            }
        }
        OdlArchive.Require(s.PortableModel == null || s.Livery?.Model is { UvSet: not null }, "Modèle incorporé sans association.");
        var portableModel = OdlAttachment.Restore(s.PortableModel, snapshot.Blobs, used);
        OdlArchive.Require(s.BlenderLink == null || s.BlenderLink.IsValid && portableModel != null
            && s.Livery?.Model is { Material: not null, UvSet: not null }, "Liaison Blender sans modèle incorporé compatible.");
        var uvProfile = OdlAttachment.Restore(s.UvProfile, snapshot.Blobs, used);
        var atlases = StudioAtlases.Restore(s.Atlases, s.Livery, snapshot.Blobs, used);
        OdlArchive.Require(s.Presentation == null || s.Livery?.Model is not null, "Studio photo sans association de modèle.");
        var presentation = s.Presentation?.Restore(snapshot.Blobs, used);
        if (uvProfile != null)
        {
            OdlArchive.Require(s.Livery != null, "Profil UV sans livrée.");
            var output = LiveryGames.Get(s.Livery).OutputSize(s.Livery);
            var dimensions = output.Width > 4096 || output.Height > 4096 ? output : (s.Livery.Width, s.Livery.Height);
            _ = WorkshopUvProfile.Read(new MemoryStream(uvProfile.Bytes, false), UvProfileKey.For(s.Livery, dimensions), decode: false);
        }
        var ddsSources = new Dictionary<string,OdlAttachment>(StringComparer.Ordinal);
        foreach (var node in s.Objects)
        {
            if (node?.DdsSource is not { } blocks) continue;
            OdlArchive.Require(node.Kind == "image" && blocks.Length > 0 && blocks.All(b=>b is {Length:75}), "Source DDS invalide.");
            var key = string.Join("/",blocks);
            if (ddsSources.ContainsKey(key)) continue;
            var original = OdlAttachment.Restore(blocks,snapshot.Blobs,used)!;
            _ = DdsTexture.Inspect(original.Bytes);
            ddsSources.Add(key,original);
        }
        OdlArchive.Require(used.Count == snapshot.Blobs.Count + (snapshot.Raw?.Count ?? 0), "Ressource non déclarée.");
        var table = new Dictionary<Guid, OdlNode>();
        foreach (var n in s.Objects)
            OdlArchive.Require(n != null && n.Id != Guid.Empty && table.TryAdd(n.Id, n) && n.Children != null && n.Style != null && n.Stroke != null && n.OwnedPaths != null, "Identité de nœud invalide/dupliquée.");
        var visited = new HashSet<Guid>();
        DocumentNodeData Expand(Guid id, int depth)
        {
            OdlArchive.Require(depth <= 32 && visited.Add(id) && table.ContainsKey(id), "Référence absente, partagée ou cyclique.");
            var n = table[id];
            n.Transform.Validate();
            var d = new DocumentNodeData { DocumentTransform = n.Transform, EditingLocks = n.EditingLocks,
                IsFlattened = n.Flattened, AffineGroupPivot = n.Pivot, ExperimentalVectorizationProfile = n.VectorizationProfile,
                LightBurnCutIndex = n.ImportedColorIndex };
            switch (n.Kind)
            {
                case "shape": d.Shape = State<ShapeData>(n); break;
                case "path": d.Path = State<PathShapeData>(n); break;
                case "text": d.Text = State<TextShapeData>(n); break;
                case "image":
                    d.Image = State<ImageShapeData>(n);
                    if (n.DdsSource != null) d.Image.DdsOriginal=ddsSources[string.Join("/",n.DdsSource)];
                    OdlArchive.Require(d.Image.Link == null && d.Image.RasterAssetId != null && d.Image.Rgba is not { Length: > 0 } && d.Image.PixelWidth == 0 && d.Image.PixelHeight == 0,
                        "Seules les ressources image incorporées V2 sont acceptées.");
                    break;
                case "clone": d.Clone = State<LinkedCloneData>(n); break;
                case "master": d.VectorMaster = State<VectorMasterData>(n); break;
                case "group":
                    var g = State<OdlGroup>(n);
                    d.Group = new() { Id = n.Id, Name = g.Name, IsVisible = g.IsVisible, IsLocked = g.IsLocked,
                        Opacity = n.Style.Opacity, Array = g.Array, Children = n.Children.Select(child => Expand(child, depth + 1)).ToList() };
                    break;
                default: throw new InvalidDataException("Type V2 inconnu.");
            }
            if (n.OriginalImage is { } original)
                OdlArchive.Require(d.Image != null && s.Resources.Single(r => r.Id == d.Image.RasterAssetId).Originals.Contains(original), "Référence d'original incohérente.");
            OdlArchive.Require(n.Kind == "group" || n.Children.Length == 0, "Enfants interdits sur une feuille.");
            var actual = d.Shape?.Id ?? d.Path?.Id ?? d.Text?.Id ?? d.Image?.Geometry?.Id ?? d.Clone?.Id ?? d.VectorMaster?.Geometry?.Id ?? d.Group?.Id;
            OdlArchive.Require(actual == id && (n.V1TextBox == null || n.Kind == "text"), "Identités/propriétés graphiques incohérentes.");
            // All styles, including those which the legacy group/clone adapter omits.
            var validatedStyle = new ShapeVisualStyle();
            VisualStyleMapper.Apply(n.Style, validatedStyle);
            return d;
        }
        var validation = new DocumentData { FormatVersion = DocumentData.LinkedImageFormatVersion, Title = s.Title, Author = s.Author,
            Created = s.Created, Modified = s.Modified, WidthMm = s.Page.Width, HeightMm = s.Page.Height,
            PageOriginXmm = s.Page.X, PageOriginYmm = s.Page.Y, ActiveLayerId = s.ActiveLayer, Guides = s.Guides,
            Layers = s.Layers.Select(l => new LayerData { Id = l.Id, Name = l.Name, Color = l.Color,
                IsVisible = l.Visible, IsLocked = l.Locked, ExportVisibility = l.ExportVisibility,
                BrowserFolder = l.BrowserFolder, Shapes = null!, Nodes = l.Children.Select(id => Expand(id, 0)).ToList() }).ToList() };
        OdlArchive.Require(visited.Count == table.Count && s.Layers.Any(l => l.Id == s.ActiveLayer), "Nœud orphelin ou calque actif absent.");
        PersistenceValidation.Validate(validation, validation.FormatVersion, pixels);
        // Linked text supports must exist and must themselves be graphical paths.
        foreach (var n in table.Values.Where(n => n.Kind == "text"))
        {
            var t = State<TextShapeData>(n);
            if (t.PathBinding is { InternalPath: null } b)
                OdlArchive.Require(table.TryGetValue(b.SupportId, out var support) && support.Id != n.Id && support.Kind is "shape" or "path" or "master", "Support du texte lié absent ou invalide.");
        }
        var reconstructed = new Dictionary<Guid, IShape>();
        var deferred = new List<(IShape Shape, DocumentAffine Transform)>();
        var mapper = new DocumentNodeMapper(id => reconstructed.GetValueOrDefault(id), (shape, transform) => deferred.Add((shape, transform))) { ReadRasterAssets = pixels };
        // Replace only the path construction adapter: the live shape classes and their canvas stay unchanged.
        IShape RestoreNode(DocumentNodeData data)
        {
            IShape root;
            var id = data.Shape?.Id ?? data.Path?.Id ?? data.Text?.Id ?? data.Image?.Geometry.Id ?? data.Clone?.Id ?? data.VectorMaster?.Geometry.Id ?? data.Group!.Id;
            var n = table[id];
            if (data.VectorMaster != null)
            {
                OdlArchive.Require(n.OwnedPaths.Count >= 1, "Géométrie du maître absente.");
                root = new VectorMasterShape(RestoreOwned(n.OwnedPaths[0]), n.OwnedPaths.Skip(1).Select(RestoreOwned));
                root.DocumentTransform = n.Transform;
                root.EditingLocks = n.EditingLocks; root.IsFlattened = n.Flattened;
                LightBurnGraphicMetadata.Set(root, n.ImportedColorIndex);
                if (n.VectorizationProfile is { } profile) ExperimentalVectorizationMetadata.MarkTree(root, profile);
            }
            else if (data.Group != null)
            {
                // Reuse the native group mapper, but substitute rich children after its recursive conversion.
                var children = data.Group.Children.Select(RestoreNode).ToArray();
                var g = data.Group;
                root = g.Array != null ? new DynamicArrayShape(children.Single(), g.Array, g.Id, g.Name, true)
                    : new GroupShape(children, g.Id, g.Name);
                root.IsVisible = g.IsVisible; root.IsLocked = g.IsLocked;
                deferred.Add((root, n.Transform));
                root.EditingLocks = n.EditingLocks; root.IsFlattened = n.Flattened;
                ((GroupShape)root).AffinePivot = n.Pivot is { } p ? new(p.X, p.Y) : null;
                LightBurnGraphicMetadata.Set(root, n.ImportedColorIndex);
                if (n.VectorizationProfile is { } profile) ExperimentalVectorizationMetadata.MarkTree(root, profile);
            }
            else
            {
                root = mapper.FromData(data);
                if (root is CompoundPathShape compound)
                    compound.RestoreOdlContours(n.OwnedPaths.Select(p => (PathShape)RestoreOwned(p)).ToArray());
                else OdlArchive.Require(n.OwnedPaths.Count == 0, "Géométrie interne inattendue.");
            }
            return root;
        }
        var doc = new Document { Title = s.Title, Author = s.Author };
        doc.Clear();
        var fills = s.Layers.ToDictionary(layer => layer.Id, layer => layer.Fill);
        foreach (var l in validation.Layers)
        {
            var layer = new Layer(l.Name, l.Color, l.Id)
            { Fill = fills[l.Id], IsVisible = l.IsVisible, IsLocked = l.IsLocked, ExportVisibility = l.ExportVisibility, BrowserFolder = l.BrowserFolder };
            foreach (var data in l.Nodes!)
            {
                var root = RestoreNode(data);
                foreach (var shape in GroupHierarchy.Nodes(root)) reconstructed.Add(shape.Id, shape);
                layer.Shapes.Add(root);
            }
            doc.AddLayer(layer);
        }
        foreach (var (shape, transform) in deferred) shape.DocumentTransform = transform;
        foreach (var shape in reconstructed.Values)
        {
            var n = table[shape.Id];
            // A clone inherits its source's style; assigning its computed style has no meaning.
            if (shape is not LinkedCloneShape and not VectorMasterShape)
            { VisualStyleMapper.Apply(n.Style, shape.VisualStyle); ApplyStroke(n.Stroke, shape.VisualStyle.Stroke); }
            if (shape is ShapeBase canonical && n.Reference is { } reference)
            {
                canonical.SetReflection(reference.Reflection);
                canonical.RestoreInitialSizeReference(reference.InitialWidth, reference.InitialHeight);
            }
            if (shape is TextShape text && n.V1TextBox is { } box) text.SetOdlV1Box(box);
        }
        doc.ActiveLayerId = s.ActiveLayer;
        doc.LayeredSource = s.LayeredSource;
        doc.BrowserFolders = s.BrowserFolders ?? [];
        doc.BrowserFolderSlots = s.BrowserFolderSlots ?? new(StringComparer.Ordinal);
        OdlArchive.Require(s.TransformationLinks is null or { IsValid: true }, "Liaisons de transformation invalides.");
        doc.TransformationLinks = s.TransformationLinks ?? TransformLinks.Empty;
        OdlArchive.Require(doc.BrowserFolderSlots.All(item => doc.BrowserFolders.Contains(item.Key) && item.Value >= 0),
            "Positions des groupes de calques invalides.");
        OdlArchive.Require(doc.BrowserFolders.All(name => !string.IsNullOrWhiteSpace(name) && !name.Contains('\0'))
            && doc.BrowserFolders.Distinct(StringComparer.Ordinal).Count() == doc.BrowserFolders.Length
            && doc.Layers.All(layer => layer.BrowserFolder?.Contains('\0') != true), "Dossiers de calques invalides.");
        doc.PageBounds = new ShapeBounds(s.Page.X, s.Page.Y, s.Page.X + s.Page.Width, s.Page.Y + s.Page.Height);
        foreach (var g in s.Guides) doc.Guides.Add(g.ToGuide());
        foreach (var (id, bytes) in originals) doc.OdlOriginalImages.Add(id, bytes);
        foreach (var n in table.Values.Where(n => n.OriginalImage != null))
            doc.OdlOriginalImageObjects.Add(n.Id, new(Path.GetFileNameWithoutExtension(n.OriginalImage!), State<ImageShapeData>(n).RasterAssetId!));
        foreach (var text in reconstructed.Values.OfType<TextShape>().Where(t => t.PathBinding is { InternalPath: null }))
            OdlArchive.Require(TextPathGeometry.TryCreate(text.ResolvePathSupport(), out _), "Le support du texte ne définit pas un contour utilisable.");
        doc.SetOdlMetadata(s.Id, s.Created, s.Modified);
        s.Livery?.Validate();
        doc.Livery = s.Livery;
        doc.Finishes = s.Finishes?.Checked();
        if(s.Finishes?.Areas is {} areas)
        {
            foreach(var area in areas)
            {
                using var reservation=RasterMemoryBudget.Reserve((long)area.Mask.Width*area.Mask.Height,area.Mask.Width,area.Mask.Height);
                area.Mask.Decode();
            }
        }
        LinkedInks.Restore(doc,s.GlobalColors);
#if ODL_INTEGRATION_007B
        doc.Links007B = s.Studio007B ?? [];
#endif
        doc.PortableModel = portableModel;
        doc.BlenderLink = s.BlenderLink;
        doc.EmbeddedUvProfile = uvProfile;
        doc.StudioAtlases = atlases;
        doc.Presentation = presentation;
        doc.History.Clear();
        var imageIds = doc.Layers.SelectMany(l => l.Shapes).SelectMany(GroupHierarchy.Nodes).OfType<ImageShape>().Select(i => i.Pixels.ContentKey).ToHashSet();
        OdlArchive.Require(imageIds.SetEquals(pixels.Keys), "Ressource incorporée inutilisée.");
        return doc;
    }
    private static T State<T>(OdlNode n) => n.State.Deserialize<T>(OdlArchive.Json) ?? throw new InvalidDataException("État graphique absent.");
    private static OdlOwnedPath CaptureOwned(ITypedPathShape path) => new(new DocumentNodeMapper().ToData(path).Path!,
        path.DocumentTransform, new(path.Reflection, path.InitialWidth, path.InitialHeight), path.EditingLocks, path.IsFlattened,
        VisualStyleMapper.ToData(path.VisualStyle), CaptureStroke(path.Stroke), path is CompoundPathShape c ? c.Contours.Select(CaptureOwned).ToList() : new());
    private static ITypedPathShape RestoreOwned(OdlOwnedPath p)
    {
        OdlArchive.Require(p != null && p.Geometry != null && p.Reference != null && p.Contours != null && p.Contours.Count <= 10000, "Géométrie interne invalide.");
        var layerId = Guid.NewGuid();
        var check = new DocumentData { FormatVersion = DocumentData.LinkedImageFormatVersion, Title = "", Author = "", ActiveLayerId = layerId,
            Layers = new() { new LayerData { Id = layerId, Name = "Validation", Color = "#000000", Shapes = null!, Nodes = new() { new() { Path = p.Geometry, DocumentTransform = p.Transform, EditingLocks = p.EditingLocks } } } } };
        PersistenceValidation.Validate(check, check.FormatVersion);
        var result = (ITypedPathShape)new DocumentNodeMapper().FromData(new() { Path = p.Geometry });
        if (result is CompoundPathShape compound)
            compound.RestoreOdlContours(p.Contours.Select(c => (PathShape)RestoreOwned(c)).ToArray());
        else OdlArchive.Require(p.Contours.Count == 0, "Sous-contours inattendus.");
        VisualStyleMapper.Apply(p.Style, result.VisualStyle); ApplyStroke(p.Stroke, result.VisualStyle.Stroke);
        ((ShapeBase)result).SetReflection(p.Reference.Reflection);
        ((ShapeBase)result).RestoreInitialSizeReference(p.Reference.InitialWidth, p.Reference.InitialHeight);
        result.DocumentTransform = p.Transform; result.EditingLocks = p.EditingLocks; result.IsFlattened = p.Flattened;
        return result;
    }
    internal static LineShapeData CaptureStroke(StrokeStyle s) => new() { Width = s.Width, Cap = s.Cap, DashStyle = s.DashStyle,
        DashPattern = s.DashPattern.ToArray(), DashOffset = s.DashOffset, StartMarker = s.StartMarker, EndMarker = s.EndMarker, MarkerSize = s.MarkerSize };
    internal static void ApplyStroke(LineShapeData d, StrokeStyle s)
    {
        s.Width = d.Width; s.Cap = d.Cap; s.DashStyle = d.DashStyle;
        OdlArchive.Require(d.DashPattern != null, "Motif de trait absent.");
        if (d.DashPattern.Length != 0) s.DashPattern = d.DashPattern;
        s.DashOffset = d.DashOffset; s.StartMarker = d.StartMarker; s.EndMarker = d.EndMarker; s.MarkerSize = d.MarkerSize;
        s.Validate();
    }
}
