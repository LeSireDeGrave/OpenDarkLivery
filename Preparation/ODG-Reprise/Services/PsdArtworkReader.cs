// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class PsdArtworkReader
{
    internal static LayeredArtwork Read(Stream input)
    {
        var psd = PsdTemplateIndex.Read(input);
        var diagnostics = new List<string>();
        if (psd.Icc != null) diagnostics.Add("Profil ICC converti en sRGB.");
        diagnostics.AddRange(psd.PathDiagnostics);
        using var memory = LayeredArtwork.ReserveDecode(psd.Layers.Where(HasPixels).Select(l => (long)l.Width * l.Height));
        var result = new LayeredArtwork(psd.Width, psd.Height, psd.Layers.Length, "PSD", [], diagnostics) { Paths = psd.Paths };
        var stack = new Stack<List<ArtworkLayer>>();
        long compressedBytes = 0;
        stack.Push(result.Layers);
        foreach (var source in psd.Layers)
        {
            if (source.GroupKind == 3)
            {
                if (stack.Count >= 30) throw new InvalidDataException("Imbrication des groupes PSD trop profonde.");
                stack.Push([]);
                continue;
            }
            if (source.GroupKind is 1 or 2 && stack.Count == 1)
                throw new InvalidDataException("Marqueurs de groupe PSD incohérents.");

            void Note(string message) => diagnostics.Add($"{source.Name} · {message}");
            var hasPixels = HasPixels(source);
            foreach (var feature in source.Features)
                Note(feature switch
                {
                    "TySh" or "tySh" => hasPixels ? "texte rasterisé à partir des pixels du calque." : "texte sans pixels, non importé.",
                    "SoLd" or "SoLE" or "PlLd" => hasPixels ? "objet dynamique importé comme image." : "objet dynamique sans pixels, non importé.",
                    _ => $"fonction Photoshop non transposée ({feature})."
                });
            if (source.Levels != null) Note("réglage Niveaux non appliqué dans le document libre.");
            if (source.Clipped) Note("écrêtage Photoshop non appliqué.");
            if (!ArtworkBlending.CanRender(source.Blend, source.GroupKind is 1 or 2)) Note($"fusion {source.Blend} affichée en mode Normal.");
            else if (source.Blend is not ("norm" or "pass")) Note($"fusion {source.Blend} transposée dans le canevas par Skia.");
            if (source.Blend == "pass" && source.Opacity != 255) Note("groupe traversant traité comme un groupe isolé pour l’opacité.");

            var children = source.GroupKind is 1 or 2 ? stack.Pop() : null;
            ImagePixels? pixels = null;
            if (hasPixels)
            {
                pixels = DecodeRaster(input, source, psd.Icc, compact: true, Note);
                compressedBytes = LayeredArtwork.TrackCompressed(compressedBytes, pixels);
            }
            else if (source.Mask) Note("masque de groupe ou sans pixels non transposé.");
            stack.Peek().Add(new(source.Name, source.Left, source.Top, source.Visible, false,
                source.Opacity / 255d, source.Blend, pixels, children,
                hasPixels && source.RasterMask is { } mask && (mask.Flags & 2) == 0 && source.Channels.Any(c => c.Id == -2)));
        }
        if (stack.Count != 1) throw new InvalidDataException("Groupe PSD sans fermeture.");
        return result;
    }

    internal static bool HasPixels(PsdTemplateLayer layer) =>
        layer.IsRaster && layer.Channels.Any(c => c.Id is 0 or 1 or 2 && c.Length > 2);

    internal static ImagePixels DecodeRaster(Stream input, PsdTemplateLayer source, byte[]? icc, bool compact, Action<string>? note = null)
    {
        if (!HasPixels(source)) throw new InvalidDataException($"Le calque PSD « {source.Name} » ne contient pas de pixels.");
        var rgba = new byte[checked(source.Width * source.Height * 4)];
        rgba.AsSpan().Fill(255);
        foreach (var channel in source.Channels.Where(c => c.Id is -1 or 0 or 1 or 2))
        {
            var component = channel.Id == -1 ? 3 : channel.Id;
            ReadPlane(input, channel, source.Width, source.Height, rgba, 4, component);
        }
        if (source.ColorOverlay is { } overlay)
        {
            overlay.Apply(rgba);
            note?.Invoke("incrustation de couleur intégrée aux pixels du calque.");
        }
        if (source.RasterMask is { } mask && source.Channels.FirstOrDefault(c => c.Id == -2) is { } data)
        {
            if ((mask.Flags & 2) == 0)
            {
                var plane = new byte[mask.Width * mask.Height];
                if (plane.Length > 0) ReadPlane(input, data, mask.Width, mask.Height, plane, 1, 0);
                var relative = (mask.Flags & 1) != 0;
                LayeredArtwork.ApplyMask(rgba, source.Width, source.Height, plane, mask.Width, mask.Height,
                    (long)mask.Left - (relative ? 0 : source.Left), (long)mask.Top - (relative ? 0 : source.Top),
                    mask.Outside, (mask.Flags & 4) != 0);
                note?.Invoke("masque de pixels intégré à la transparence.");
            }
            else note?.Invoke("masque de pixels désactivé, non importé.");
            if ((mask.Flags & 16) != 0) note?.Invoke("densité et contour progressif du masque non transposés.");
        }
        else if (source.Mask) note?.Invoke("masque sans canal de pixels non transposé.");
        if (source.Channels.Any(c => c.Id == -3)) note?.Invoke("masque utilisateur secondaire non transposé.");
        return LayeredArtwork.Pixels(source.Width, source.Height, rgba, icc, compact);
    }

    private static void ReadPlane(Stream input, PsdChannel channel, int width, int height, byte[] output, int step, int component)
    {
        input.Position = channel.Offset;
        var end = channel.Offset + channel.Length;
        if (channel.Length < 2) throw new InvalidDataException("Canal PSD sans compression indiquée.");
        Span<byte> word = stackalloc byte[2];
        input.ReadExactly(word);
        var compression = BinaryPrimitives.ReadUInt16BigEndian(word);
        if (compression > 3) throw new InvalidDataException($"Compression PSD {compression} inconnue.");
        int[]? lengths = null;
        if (compression == 1)
        {
            if (input.Position + height * 2L > end) throw new InvalidDataException("Index RLE PSD tronqué.");
            lengths = new int[height];
            for (var y = 0; y < height; y++)
            {
                input.ReadExactly(word);
                lengths[y] = BinaryPrimitives.ReadUInt16BigEndian(word);
            }
        }
        // ZIP channel input is bounded to its own section, including the final row.
        using var zip = compression >= 2 ? new ZLibStream(new BoundedArtworkStream(input, end), CompressionMode.Decompress) : null;
        var row = ArrayPool<byte>.Shared.Rent(width);
        var packed = lengths == null ? null : ArrayPool<byte>.Shared.Rent(lengths.Max());
        try
        {
            for (var y = 0; y < height; y++)
            {
                var scan = row.AsSpan(0, width);
                if (lengths != null)
                {
                    var bytes = packed.AsSpan(0, lengths[y]);
                    if (input.Position + bytes.Length > end) throw new InvalidDataException("Ligne RLE PSD tronquée.");
                    input.ReadExactly(bytes);
                    Unpack(bytes, scan);
                }
                else
                {
                    if (zip == null && input.Position + width > end) throw new InvalidDataException("Ligne PSD tronquée.");
                    ((Stream?)zip ?? input).ReadExactly(scan);
                    if (compression == 3)
                        for (var x = 1; x < width; x++) scan[x] = unchecked((byte)(scan[x] + scan[x - 1]));
                }
                var offset = y * width * step + component;
                for (var x = 0; x < width; x++) output[offset + x * step] = scan[x];
            }
            if (zip != null && zip.ReadByte() != -1) throw new InvalidDataException("Canal ZIP PSD plus grand que ses dimensions.");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(row);
            if (packed != null) ArrayPool<byte>.Shared.Return(packed);
        }
    }

    private static void Unpack(ReadOnlySpan<byte> input, Span<byte> output)
    {
        while (!input.IsEmpty)
        {
            var code = unchecked((sbyte)input[0]);
            input = input[1..];
            if (code == -128) continue;
            var count = 1 + Math.Abs(code);
            var size = code < 0 ? 1 : count;
            if (count > output.Length || size > input.Length) throw new InvalidDataException("Série PackBits PSD invalide.");
            if (code < 0) output[..count].Fill(input[0]);
            else input[..count].CopyTo(output);
            input = input[size..];
            output = output[count..];
        }
        if (!output.IsEmpty) throw new InvalidDataException("Ligne PackBits PSD incomplète.");
    }
}

internal sealed class BoundedArtworkStream(Stream input, long end) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer) => input.Read(buffer[..(int)Math.Min(buffer.Length, end - input.Position)]);
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
