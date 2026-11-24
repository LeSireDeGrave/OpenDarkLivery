// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core.Persistence;

// Read-only compatibility DTOs; no second editable document or bootstrap canvas.
internal static class OdlV1Reader
{
    private sealed record V1Document(Guid Id, double PageWidth, double PageHeight, List<V1Object> Objects, List<V1Asset> Assets);
    private sealed record V1Object(Guid Id, string Type, double Width, double Height, V1Matrix Matrix, V1Style Appearance, string Text, string? Asset);
    private sealed record V1Matrix(double A, double B, double C, double D, double E, double F);
    private sealed record V1Style(uint FillArgb, uint StrokeArgb, double StrokeWidth, double Opacity);
    private sealed record V1Asset(string Path, string Sha256, int PixelWidth, int PixelHeight);

    internal static Document Read(byte[] json, Guid identity, Dictionary<string, byte[]> blobs)
    {
        var data = OdlArchive.Parse<V1Document>(json);
        OdlArchive.Require(data.Id == identity && data.Objects != null && data.Assets != null && data.Objects.Count <= 10000 && data.Assets.Count <= 128 &&
            Dimension(data.PageWidth) && Dimension(data.PageHeight), "Structure V1 invalide.");
        var assets = new Dictionary<string, ImagePixels>(StringComparer.Ordinal);
        var originals = new Dictionary<string, byte[]>();
        long pixels = 0;
        foreach (var asset in data.Assets)
        {
            OdlArchive.Require(asset != null && blobs.TryGetValue(asset.Path, out var bytes) &&
                asset.Sha256 == Path.GetFileNameWithoutExtension(asset.Path) && !asset.Path.EndsWith(".rgba", StringComparison.Ordinal), "Ressource V1 invalide.");
            bytes = blobs[asset.Path];
            OdlArchive.Require(asset.Path.EndsWith(OdlArchive.ImageExtension(bytes), StringComparison.Ordinal), "Extension image V1 incohérente.");
            // Admit aggregate dimensions before any full decode.
            OdlArchive.Require(asset.PixelWidth > 0 && asset.PixelHeight > 0, "Dimensions image V1 invalides.");
            pixels = checked(pixels + (long)asset.PixelWidth * asset.PixelHeight);
            OdlArchive.Require(pixels <= 16000000, "Budget pixels V1 dépassé.");
            var image = OdlArchive.DecodeImage(bytes);
            OdlArchive.Require(image.Width == asset.PixelWidth && image.Height == asset.PixelHeight && assets.TryAdd(asset.Path, image), "Dimensions ou identité image V1 incohérentes.");
            originals.Add(asset.Sha256, bytes);
        }
        OdlArchive.Require(assets.Count == blobs.Count, "Entrée V1 inutile.");
        var document = new Document { Title = "Projet ODL V1", Author = "" };
        document.Clear();
        var layer = new Layer("Compatibilité ODL V1");
        var ids = new HashSet<Guid>(); var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in data.Objects)
        {
            OdlArchive.Require(item != null && item.Id != Guid.Empty && ids.Add(item.Id) && Dimension(item.Width) && Dimension(item.Height) &&
                item.Text != null && item.Text.Length <= 10000 && item.Appearance != null, "Objet V1 invalide.");
            OdlArchive.Require(item.Matrix != null, "Matrice V1 absente.");
            var matrix = new DocumentAffine(item.Matrix.A, item.Matrix.B, item.Matrix.C, item.Matrix.D, item.Matrix.E, item.Matrix.F);
            matrix.Validate();
            var s = item.Appearance;
            OdlArchive.Require(double.IsFinite(s.StrokeWidth) && s.StrokeWidth is >= 0 and <= 1000 && double.IsFinite(s.Opacity) && s.Opacity is >= 0 and <= 1, "Style V1 invalide.");
            var center = new Point(item.Width / 2, item.Height / 2);
            IShape shape;
            switch (item.Type)
            {
                case "rectangle": shape = new RectangleShape(center, item.Width, item.Height, item.Id); break;
                case "ellipse": shape = new EllipseShape(ShapeType.Ellipse, center, item.Width, item.Height, item.Id); break;
                case "text":
                    var text = new TextShape(center, item.Text, TextShape.DefaultFontFamily, 28 * 72 / 25.4, id: item.Id);
                    text.SetOdlV1Box(new(item.Width, item.Height));
                    shape = text; break;
                case "image":
                    OdlArchive.Require(item.Asset != null && assets.ContainsKey(item.Asset), "Image V1 absente.");
                    var image = new ImageShape(assets[item.Asset!], center, item.Id);
                    image.Resize(item.Width, item.Height); shape = image; used.Add(item.Asset!);
                    document.OdlOriginalImageObjects.Add(item.Id, new(Path.GetFileNameWithoutExtension(item.Asset!), image.Pixels.ContentKey));
                    break;
                default: throw new InvalidDataException("Type V1 inconnu.");
            }
            OdlArchive.Require(item.Type == "text" || item.Text.Length == 0, "Texte V1 inattendu.");
            OdlArchive.Require(item.Type == "image" || item.Asset == null, "Ressource V1 inattendue.");
            shape.DocumentTransform = matrix;
            shape.VisualStyle.FillEnabled = item.Type != "image";
            shape.VisualStyle.FillColor = Color(s.FillArgb);
            shape.VisualStyle.Stroke.IsEnabled = item.Type is "rectangle" or "ellipse";
            shape.VisualStyle.Stroke.Color = Color(s.StrokeArgb);
            shape.VisualStyle.Stroke.Width = s.StrokeWidth;
            shape.VisualStyle.Opacity = s.Opacity;
            layer.Shapes.Add(shape);
        }
        OdlArchive.Require(used.Count == assets.Count, "Image V1 inutilisée.");
        document.AddLayer(layer);
        document.PageBounds = new ShapeBounds(0, 0, data.PageWidth, data.PageHeight);
        document.SetOdlMetadata(data.Id, DateTime.UnixEpoch, DateTime.UnixEpoch);
        foreach (var (key, value) in originals) document.OdlOriginalImages.Add(key, value);
        document.History.Clear();
        // Validate representability now, before publishing or permitting a V2 write.
        var snapshot = OdlGraphMapper.Capture(document);
        _ = OdlGraphMapper.Restore(snapshot);
        return document;
    }
    private static bool Dimension(double v) => double.IsFinite(v) && v is > 0 and <= 10000;
    private static VectorColor Color(uint argb) => VectorColor.Parse("#" + argb.ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
}
