// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace OpenDarkLivery.Candidate.Core;

public enum DocumentFormat { Unknown, Odg, Svg, Pdf, AiPdf, AiProbable, PostScript, Png, Jpeg, Bmp, Tiff, WebP, Heic, Heif, Dxf, Cdr, LightBurn, Dds }

public readonly record struct DocumentFormatDetection(DocumentFormat Format, bool IsInvalid = false, ImportDiagnostic? Diagnostic = null)
{
    public string Name => Format switch
    {
        DocumentFormat.LightBurn => "LightBurn", DocumentFormat.Cdr => "CDR", DocumentFormat.Odg => "ODG", DocumentFormat.Svg => "SVG", DocumentFormat.Pdf => "PDF", DocumentFormat.Dxf => "DXF",
        DocumentFormat.AiPdf => "AI (PDF compatible)", DocumentFormat.AiProbable => "AI probable",
        DocumentFormat.PostScript => "EPS/PostScript", DocumentFormat.Png => "PNG", DocumentFormat.Jpeg => "JPEG",
        DocumentFormat.Dds => "DDS", DocumentFormat.Bmp => "BMP", DocumentFormat.Tiff => "TIFF", DocumentFormat.WebP => "WebP",
        DocumentFormat.Heic => "HEIC", DocumentFormat.Heif => "HEIF", _ => "inconnu"
    };
    public string? ErrorMessage => Diagnostic?.Message ?? (IsInvalid ? Format switch
        {
            DocumentFormat.AiPdf or DocumentFormat.AiProbable => "Le fichier Illustrator est invalide, endommagé ou son contenu ne correspond pas à un dessin Illustrator pris en charge.",
            DocumentFormat.PostScript => "Le fichier EPS/PostScript est invalide ou son contenu ne correspond pas à ce format.",
            _ => $"Fichier {Name} invalide ou endommagé."
        } :
        Format == DocumentFormat.Unknown ? "Format non pris en charge." :
        Format == DocumentFormat.AiProbable ? "Ce fichier Illustrator ancien utilise PostScript. Son import n'est pas encore pris en charge. Aucun contenu n'a été ajouté." :
        Format == DocumentFormat.PostScript ? "L'import des fichiers EPS/PostScript n'est pas encore pris en charge. Aucun contenu n'a été ajouté." :
        Format is DocumentFormat.Tiff or DocumentFormat.Heic or DocumentFormat.Heif ? RasterImporter.UnsupportedFormatError :
        ImportExportService.CanOpen(Format) ? null : $"Le format {Name} est reconnu mais son import n'est pas encore disponible.");
}

/// <summary>64 KiB identification probe; LightBurn additionally validates its bounded complete XML. No external resolution or execution.</summary>
public static class DocumentFormatDetector
{
    public const int MaxProbeBytes = 64 * 1024;

    public static DocumentFormatDetection Detect(string path)
    {
        using var stream = File.OpenRead(path);
        return Detect(stream, path);
    }

    internal static DocumentFormatDetection Detect(Stream stream, string path)
    {
        if (stream.CanSeek && stream.Length == 0) return new(DocumentFormat.Unknown, true, new(ImportDiagnosticKind.Invalid, "Fichier vide ou endommagé."));
        var detection = DetectContent(stream, path);
        var lightBurnExtension = Path.GetExtension(path);
        if (lightBurnExtension.Equals(".lbrn", StringComparison.OrdinalIgnoreCase) || lightBurnExtension.Equals(".lbrn2", StringComparison.OrdinalIgnoreCase))
            return detection.Format == DocumentFormat.LightBurn ? detection : new(DocumentFormat.LightBurn, IsInvalid: true);
        // A named Illustrator/EPS input must contain its documented payload. Never
        // route a disguised image, SVG or native project through an unrelated importer.
        var extension = Path.GetExtension(path);
        if (extension.Equals(".ai", StringComparison.OrdinalIgnoreCase))
            return detection.Format switch
            {
                DocumentFormat.AiPdf or DocumentFormat.AiProbable => detection,
                DocumentFormat.PostScript => new(DocumentFormat.AiProbable, detection.IsInvalid),
                _ => new(DocumentFormat.AiProbable, IsInvalid: true)
            };
        if (extension.Equals(".eps", StringComparison.OrdinalIgnoreCase))
            return detection.Format is DocumentFormat.PostScript or DocumentFormat.AiProbable
                ? new(DocumentFormat.PostScript, detection.IsInvalid) : new(DocumentFormat.PostScript, IsInvalid: true);
        return detection;
    }

    private static DocumentFormatDetection DetectContent(Stream stream, string path)
    {
        var buffer = new byte[MaxProbeBytes];
        var length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        var bytes = buffer.AsSpan(0, length);
        if (length >= 12 && bytes.StartsWith("RIFF"u8) && bytes.Slice(8, 3).SequenceEqual("CDR"u8))
            return new(DocumentFormat.Cdr, BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4)) < 4 ||
                stream.CanSeek && (ulong)BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4)) + 8 > (ulong)stream.Length);
        // Corel ZIP containers begin with an uncompressed mimetype entry. Stay within the bounded probe.
        if (length >= 38 && bytes.StartsWith("PK\x03\x04"u8) &&
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(8)) == 0 &&
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(26)) == 8 && bytes.Slice(30, 8).SequenceEqual("mimetype"u8))
        {
            var start = 38 + BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(28));
            if (start < length && (bytes.Slice(start).StartsWith("application/x-vnd.corel.draw.document+zip"u8) ||
                bytes.Slice(start).StartsWith("application/x-vnd.corel.zcf.draw.document+zip"u8))) return new(DocumentFormat.Cdr);
        }
        if (bytes.StartsWith("AutoCAD Binary DXF\r\n\u001a\0"u8)) return new(DocumentFormat.Dxf);
        if (bytes.StartsWith("%PDF-"u8))
        {
            var ai = Path.GetExtension(path).Equals(".ai", StringComparison.OrdinalIgnoreCase) ||
                (!Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase) &&
                 Encoding.ASCII.GetString(bytes).Contains("Adobe Illustrator", StringComparison.Ordinal));
            return new(ai ? DocumentFormat.AiPdf : DocumentFormat.Pdf,
                length < 9 || bytes[5] is < (byte)'1' or > (byte)'2' || bytes[6] != '.' ||
                bytes[7] is < (byte)'0' or > (byte)'9' || bytes[8] is not (10 or 13 or 32));
        }
        if (bytes.StartsWith("%!PS"u8))
            return new(Encoding.ASCII.GetString(bytes).Contains("Adobe Illustrator", StringComparison.Ordinal) ?
                DocumentFormat.AiProbable : DocumentFormat.PostScript);
        if (bytes.StartsWith(new byte[] { 0xc5, 0xd0, 0xd3, 0xc6 })) return new(DocumentFormat.PostScript);
        if (bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return new(DocumentFormat.Png);
        if (bytes.StartsWith(new byte[] { 0xff, 0xd8, 0xff })) return new(DocumentFormat.Jpeg);
        if (bytes.StartsWith("DDS "u8)) return new(DocumentFormat.Dds, length < 128);
        if (bytes.StartsWith("BM"u8)) return new(DocumentFormat.Bmp, length < 14);
        if (bytes.StartsWith(new byte[] { 73, 73, 42, 0 }) || bytes.StartsWith(new byte[] { 77, 77, 0, 42 }) ||
            bytes.StartsWith(new byte[] { 73, 73, 43, 0 }) || bytes.StartsWith(new byte[] { 77, 77, 0, 43 }))
            return new(DocumentFormat.Tiff);
        if (length >= 12 && bytes.StartsWith("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
            return new(DocumentFormat.WebP);
        if (length >= 16 && bytes.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            ulong size = BinaryPrimitives.ReadUInt32BigEndian(bytes);
            var start = 8;
            if (size == 1)
            {
                size = BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(8)); start = 16;
            }
            var end = (int)Math.Min(size == 0 ? (ulong)length : size, (ulong)length);
            var format = DocumentFormat.Unknown;
            for (var offset = start; offset + 4 <= end; offset += 4)
            {
                if (offset == start + 4) continue; // minor version, not a brand
                var brand = Encoding.ASCII.GetString(bytes.Slice(offset, 4));
                if (brand is "heic" or "heix" or "hevc" or "hevx" or "heim" or "heis" or "hevm" or "hevs")
                    format = DocumentFormat.Heic;
                else if (format == DocumentFormat.Unknown && brand is "mif1" or "msf1") format = DocumentFormat.Heif;
            }
            if (format != DocumentFormat.Unknown)
                return new(format, size != 0 && (size < (ulong)(start + 8) || (size - (ulong)start) % 4 != 0 ||
                    stream.CanSeek && size > (ulong)stream.Length));
        }

        // StreamReader handles UTF BOMs consistently with Document.Load and SvgImporter.
        using var prefix = new MemoryStream(buffer, 0, length, writable: false);
        using var reader = new StreamReader(prefix, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd().TrimStart();
        // DXF text uses code/value pairs. Recognition stays inside the 64 KiB probe;
        // ACadSharp, not this detector, parses the document.
        using (var dxf = new StringReader(text))
        {
            string? code;
            while ((code = dxf.ReadLine()) != null)
            {
                var value = dxf.ReadLine();
                if (code.Trim() == "999") continue;
                if (code.Trim() == "0" && value?.Trim() == "SECTION" && dxf.ReadLine()?.Trim() == "2" &&
                    dxf.ReadLine()?.Trim() is "HEADER" or "ENTITIES" or "TABLES" or "CLASSES" or "BLOCKS") return new(DocumentFormat.Dxf);
                break;
            }
        }
        if (text.StartsWith('{')) return DetectOdg(Encoding.UTF8.GetBytes(text));
        if (text.StartsWith('<'))
        {
            try
            {
                using var xml = XmlReader.Create(new StringReader(text), new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = MaxProbeBytes
                });
                if (xml.MoveToContent() == XmlNodeType.Element)
                {
                    if (xml.LocalName == "svg" && xml.NamespaceURI is "" or "http://www.w3.org/2000/svg") return new(DocumentFormat.Svg);
                    if (xml.LocalName == "LightBurnProject" && xml.NamespaceURI == "")
                    {
                        try
                        {
                            // Recognition of this new format also validates the complete bounded XML.
                            LightBurnImporter.ValidateEnvelope(LightBurnImporter.ReadXml(stream).Root, path);
                            return new(DocumentFormat.LightBurn);
                        }
                        catch (Exception ex) when (ex is IOException or XmlException or ArgumentException)
                        { var diagnostic = ImportDiagnostics.Read(ex); return new(DocumentFormat.LightBurn, diagnostic.Kind == ImportDiagnosticKind.Invalid, diagnostic); }
                    }
                }
            }
            catch (XmlException) { /* No proven SVG root: do not guess from the extension. */ }
        }
        return Path.GetExtension(path).Equals(".cdr", StringComparison.OrdinalIgnoreCase)
            ? new(DocumentFormat.Cdr, IsInvalid: true) : new(DocumentFormat.Unknown);
    }

    private static DocumentFormatDetection DetectOdg(ReadOnlySpan<byte> bytes)
    {
        var version = false; var title = false; var author = false; var layers = false; var layerContent = false;
        var width = false; var height = false; var guides = false;
        var rasterAssets = false; var rasterKey = false; var rasterWidth = false; var rasterHeight = false;
        try
        {
            var reader = new Utf8JsonReader(bytes, isFinalBlock: false, new JsonReaderState(new JsonReaderOptions
            { MaxDepth = Persistence.ProjectPersistenceLimits.MaxJsonDepth }));
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                var depth = reader.CurrentDepth;
                var name = reader.GetString();
                if (!reader.Read()) break;
                if (depth == 1)
                {
                    if (name == "FormatVersion" && reader.TokenType == JsonTokenType.Number) version = true;
                    if (name == "Title" && reader.TokenType == JsonTokenType.String) title = true;
                    if (name == "Author" && reader.TokenType == JsonTokenType.String) author = true;
                    if (name == "Layers" && reader.TokenType == JsonTokenType.StartArray) layers = true;
                    if (name == "WidthMm" && reader.TokenType == JsonTokenType.Number) width = true;
                    if (name == "HeightMm" && reader.TokenType == JsonTokenType.Number) height = true;
                    if (name == "Guides" && reader.TokenType == JsonTokenType.StartArray) guides = true;
                }
                // Early v34 writers placed the asset table before the native header.
                // Recognize its fingerprint and dimensions within the same bounded probe;
                // Document.Load still validates the entire resource table and version.
                if (depth == 1 && name == "RasterAssets" && reader.TokenType == JsonTokenType.StartObject)
                    rasterAssets = true;
                if (rasterAssets && depth == 2)
                {
                    rasterKey = name?.Length == 64 && name.All(Uri.IsHexDigit) && reader.TokenType == JsonTokenType.StartObject;
                    rasterWidth = rasterHeight = false;
                }
                if (rasterKey && depth == 3 && reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var dimension) && dimension > 0)
                {
                    if (name == "PixelWidth") rasterWidth = true;
                    if (name == "PixelHeight") rasterHeight = true;
                    if (rasterWidth && rasterHeight) return new(DocumentFormat.Odg);
                }
                if (layers && depth == 3 && (name is "Shapes" or "Nodes" && reader.TokenType == JsonTokenType.StartArray ||
                    name == "ShapeCount" && reader.TokenType == JsonTokenType.Number)) layerContent = true;
                // Versions 0..4 include legacy files without FormatVersion.
                if (layers && (version || title && (author || layerContent))) return new(DocumentFormat.Odg);
                // Native serialization puts Guides before Layers, and that array can exceed the probe.
                if (version && title && author && width && height && guides) return new(DocumentFormat.Odg);
            }
        }
        catch (JsonException) { }
        return new(DocumentFormat.Unknown);
    }
}
