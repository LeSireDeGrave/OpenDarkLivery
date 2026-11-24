// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Input.Platform;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal interface IObjectClipboardTransport
{
    Task<IAsyncDataTransfer?> TryGetDataAsync();
    Task SetDataAsync(IAsyncDataTransfer data);
    Task FlushAsync();
    async Task<DataFormat[]> GetFormatsAsync()
    {
        using var data = await TryGetDataAsync();
        return data?.Formats.ToArray() ?? Array.Empty<DataFormat>();
    }
}

internal sealed class AvaloniaObjectClipboardTransport(IClipboard clipboard) : IObjectClipboardTransport
{
    public Task<IAsyncDataTransfer?> TryGetDataAsync() => clipboard.TryGetDataAsync();
    public Task SetDataAsync(IAsyncDataTransfer data) => clipboard.SetDataAsync(data);
    public Task FlushAsync() => clipboard.FlushAsync();
    public async Task<DataFormat[]> GetFormatsAsync() => (await clipboard.GetDataFormatsAsync()).ToArray();
}

/// <summary>Shared clipboard reception with platform publication adaptations.</summary>
internal sealed class SystemObjectClipboard
{
    internal static readonly DataFormat<byte[]> NativeFormat = DataFormat.CreateBytesApplicationFormat("org.opendarkgrave.selection.v1");
    // Keep the validated MIME/UTI aliases; Linux projection uses existing path geometry.
    // Exact MIME-tag UTI observed on the native Inkscape pasteboard. Avalonia's
    // fallback conversion of the MIME name advertises a different dynamic UTI.
    internal const string InkscapeSvgMimeUti = "dyn.ah62d4rv4gu80w5pbq7ww8650q6z1u5pq";
    internal static readonly string[] SvgNames = { "image/svg+xml", "image/x-inkscape-svg", "public.svg-image", "SVG", InkscapeSvgMimeUti };
    // Read Inkscape's private representation, but never label generic ODG SVG as it.
    private static readonly string[] SvgReadNames = SvgNames.Concat(new[] { "org.inkscape.svg" }).ToArray();
    private static readonly string[] PngNames = { "image/png", "public.png", "PNG" };
    private string? _lastFingerprint;
    private int _occurrence;
    private IDocument? _lastDocument;
    internal sealed record ReadResult(IShape[] Shapes, string Fingerprint);
    private static ReadResult Result(IShape[] shapes, byte[] bytes) => new(shapes, Convert.ToHexString(SHA256.HashData(bytes)));

    internal static DataTransfer CreateData(IShape[] shapes, bool? linux = null)
    {
        if (shapes.Length == 0) throw new InvalidDataException("Aucun objet à copier.");
        var item = new DataTransferItem();
        item.Set(NativeFormat, ClipboardContent.Encode(shapes));
        // Reuse the published exporter without changing its file pipeline or rendering rules.
        var path = Path.Combine(Path.GetTempPath(), "odg-clipboard-" + Guid.NewGuid().ToString("N") + ".svg");
        string? svg = null;
        try
        {
            var document = new Document();
            foreach (var shape in shapes) document.ActiveLayer.AddShape(ExportCopy(shape, linux ?? OperatingSystem.IsLinux()));
            new SvgExporter().Export(document, path, new SvgExportOptions { Scope = SvgExportScope.Selection, Selection = document.ActiveLayer.Shapes.ToArray() });
            svg = File.ReadAllText(path);
        }
        catch (NotSupportedException) { /* Native ODG remains lossless when SVG cannot represent an effect. */ }
        finally { if (File.Exists(path)) File.Delete(path); }
        if (svg != null)
            foreach (var name in SvgNames) item.Set(DataFormat.CreateBytesPlatformFormat(name), Encoding.UTF8.GetBytes(svg));
        var textOnly = shapes.All(s => s is ITextShape);
        // Linux consumers may prefer a text target. For graphical selections offer
        // only the vector representation, never object labels as pasted artwork.
        // Preserve literal text and the validated Windows/macOS publication policy.
        if (textOnly || !(linux ?? OperatingSystem.IsLinux()))
            item.SetText(textOnly ? string.Join(Environment.NewLine, shapes.Cast<ITextShape>().Select(t => t.Content)) : svg ?? string.Join(Environment.NewLine, shapes.Select(s => s.Name)));
        var data = new DataTransfer(); data.Add(item); return data;
    }

    private static IShape ExportCopy(IShape source, bool linux)
    {
        var copy = ObjectClipboard.DetachedCopy(source);
        if (!linux) return copy;
        if (copy is VectorMasterShape { IsComposed: false } master)
            return master.ToPath();
        if (copy is IGroupShape group)
        {
            var children = group.Children.ToArray();
            foreach (var child in children) group.RemoveChild(child);
            foreach (var child in children) group.AddChild(ExportCopy(child, linux));
        }
        return copy;
    }

    internal static bool HasSupportedFormat(System.Collections.Generic.IEnumerable<DataFormat> formats) => formats.Any(f =>
        f == NativeFormat || f == DataFormat.Text || f == DataFormat.Bitmap ||
        (f is DataFormat<byte[]> || f is DataFormat<string>) &&
        SvgReadNames.Concat(PngNames).Contains(f.Identifier, StringComparer.OrdinalIgnoreCase));

    internal static async Task<ReadResult> ReadAsync(IAsyncDataTransfer data)
    {
        if (await data.TryGetValueAsync(NativeFormat) is { } native) return Result(ClipboardContent.Decode(native), native);
        Exception? vectorFailure = null;
        foreach (var name in SvgReadNames)
        {
            var text = await ReadTextFormat(data, name);
            if (text == null) continue;
            try
            {
                var shapes = ParseSvg(text);
                if (shapes.Length > 0) return Result(shapes, Encoding.UTF8.GetBytes(text));
            }
            catch (Exception error) when (IsRepresentationError(error)) { vectorFailure = error; }
        }
        // SVG offered as plain XML by an application also takes precedence over pixels.
        var plain = await data.TryGetTextAsync();
        if (plain?.TrimStart().StartsWith("<", StringComparison.Ordinal) == true && plain.Contains("<svg", StringComparison.Ordinal))
        {
            try
            {
                var shapes = ParseSvg(plain);
                if (shapes.Length > 0) return Result(shapes, Encoding.UTF8.GetBytes(plain));
            }
            catch (Exception error) when (IsRepresentationError(error)) { vectorFailure = error; }
            plain = null;
        }
        foreach (var name in PngNames)
            if (await ReadBytesFormat(data, name) is { } png) return Result(DecodePng(png), png);
        if (await data.TryGetBitmapAsync() is { } bitmap)
        {
            // Bitmap is owned by the transfer; consume it before disposing the transfer.
            using var stream = new MemoryStream(); bitmap.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); var png = stream.ToArray(); return Result(DecodePng(png), png);
        }
        if (!string.IsNullOrWhiteSpace(plain))
        {
            if (plain.Length > TextShape.MaxContentLength) throw new InvalidDataException("Texte trop long pour ODG.");
            return Result(new IShape[] { new TextShape(new Point(20, 20), plain) }, Encoding.UTF8.GetBytes(plain));
        }
        if (vectorFailure != null) throw new InvalidDataException("Aucune représentation SVG exploitable dans le presse-papiers.", vectorFailure);
        return Result(Array.Empty<IShape>(), Array.Empty<byte>());
    }

    private static bool IsRepresentationError(Exception error) => error is IOException or ArgumentException or
        NotSupportedException or System.Xml.XmlException or FormatException or OverflowException;

    private static IShape[] ParseSvg(string svg)
    {
        if (Encoding.UTF8.GetByteCount(svg) > ProjectPersistenceLimits.MaxFileSizeBytes) throw new InvalidDataException("SVG trop volumineux.");
        var xml = SvgXml.Load(svg);
        if (xml.DocumentElement is not { LocalName: "svg" } root || root.NamespaceURI is not ("" or "http://www.w3.org/2000/svg"))
            throw new InvalidDataException("SVG du presse-papiers invalide.");
        return SvgParser.ParseHierarchy(xml.OuterXml, new GeometryService()).ToArray();
    }

    private static async Task<byte[]?> ReadBytesFormat(IAsyncDataTransfer data, string name)
    {
        var format = data.Formats.OfType<DataFormat<byte[]>>().FirstOrDefault(f => f.Identifier.Equals(name, StringComparison.OrdinalIgnoreCase));
        return format == null ? null : await data.TryGetValueAsync(format);
    }

    private static async Task<string?> ReadTextFormat(IAsyncDataTransfer data, string name)
    {
        var bytes = await ReadBytesFormat(data, name);
        if (bytes != null)
        {
            if (bytes.Length > ProjectPersistenceLimits.MaxFileSizeBytes) throw new InvalidDataException("Presse-papiers trop volumineux.");
            return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').TrimEnd('\0');
        }
        var format = data.Formats.OfType<DataFormat<string>>().FirstOrDefault(f => f.Identifier.Equals(name, StringComparison.OrdinalIgnoreCase));
        return format == null ? null : await data.TryGetValueAsync(format);
    }

    private static IShape[] DecodePng(byte[] bytes)
    {
        if (bytes.Length > ProjectPersistenceLimits.MaxFileSizeBytes) throw new InvalidDataException("PNG trop volumineux.");
        using var encoded = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(encoded) ?? throw new InvalidDataException("PNG invalide.");
        if (codec.EncodedFormat != SKEncodedImageFormat.Png || codec.FrameCount > 1) throw new InvalidDataException("PNG non pris en charge.");
        var width = codec.Info.Width; var height = codec.Info.Height;
        var size = checked((long)width * height * 4);
        if (width <= 0 || height <= 0 || size > ImagePixels.LegacyPixelBytes) throw new InvalidDataException("Image trop volumineuse.");
        var rgba = new byte[(int)size];
        using var colorSpace = SKColorSpace.CreateSrgb();
        if (codec.GetPixels(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul, colorSpace), rgba) != SKCodecResult.Success)
            throw new InvalidDataException("PNG endommagé.");
        return new IShape[] { new ImageShape(ImagePixels.FromRgba(width, height, rgba), new Point(20, 20)) };
    }

    internal IShape[] Paste(IDocument document, ReadResult content, System.Collections.Generic.IReadOnlyList<IShape> selection,
        Action<System.Collections.Generic.IReadOnlyList<IShape>> select)
    {
        if (content.Shapes.Length == 0) return content.Shapes;
        var occurrence = content.Fingerprint == _lastFingerprint && ReferenceEquals(document, _lastDocument) ? _occurrence + 1 : 1;
        var copies = ClipboardContent.Paste(document, content.Shapes, occurrence, selection, select);
        if (copies.Length > 0) { _lastFingerprint = content.Fingerprint; _lastDocument = document; _occurrence = occurrence; }
        return copies;
    }
}
