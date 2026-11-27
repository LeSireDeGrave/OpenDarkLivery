// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record PsdTemplateLayer(int Scene, string Name, int Left, int Top, int Width, int Height,
    string Blend, int Opacity, bool Clipped, bool Visible, bool Mask, int GroupKind, LiveryLevels? Levels,
    string[] Features, PsdChannel[] Channels, PsdMask? RasterMask)
{
    internal bool IsRaster => GroupKind == 0 && Width > 0 && Height > 0;
    internal ArtworkColorOverlay? ColorOverlay { get; init; }
}

internal sealed record PsdChannel(short Id, long Offset, uint Length);
internal sealed record PsdMask(int Left, int Top, int Width, int Height, byte Outside, byte Flags);

internal sealed record PsdTemplateIndex(int Width, int Height, byte[]? Icc, PsdTemplateLayer[] Layers,
    List<ArtworkVector> Paths, List<string> PathDiagnostics)
{
    internal static PsdTemplateIndex Read(string path)
    {
        using var input = File.OpenRead(path);
        return Read(input);
    }

    internal static PsdTemplateIndex Read(Stream input)
    {
        using var reader = new IndexReader(input);
        if (input.Length > 512L * 1024 * 1024) throw new InvalidDataException("PSD hors du budget de lecture (512 Mio).");
        if (reader.Tag() != "8BPS") throw new InvalidDataException("En-tête Photoshop introuvable.");
        var version = reader.U16();
        if (version != 1) throw new InvalidDataException(version == 2
            ? "Le format PSB est identifié. Son import reste à qualifier." : "Version PSD inconnue.");
        reader.Skip(6);
        var channels = reader.U16();
        var height = reader.I32();
        var width = reader.I32();
        var depth = reader.U16();
        var colorMode = reader.U16();
        if (width is < 1 or > 4096 || height is < 1 or > 6144 || (long)width * height > 4096L * 6144)
            throw new InvalidDataException("Dimensions PSD hors du budget du template.");
        if (channels is < 3 or > 8 || depth != 8 || colorMode != 3)
            throw new InvalidDataException("L’import de templates prend en charge les PSD RVB 8 bits par canal.");
        reader.Skip(reader.U32());

        byte[]? icc = null;
        var paths = new List<ArtworkVector>();
        var pathDiagnostics = new List<string>();
        var remainingKnots = 4096;
        var resourcesEnd = reader.Section(reader.U32(), input.Length);
        while (input.Position + 12 <= resourcesEnd)
        {
            if (reader.Tag() != "8BIM") throw new InvalidDataException("Ressource Photoshop inconnue.");
            var id = reader.U16();
            var nameBytes = reader.Byte() + 1;
            var resourceName = Encoding.Latin1.GetString(reader.Bytes(nameBytes - 1));
            reader.Skip(nameBytes & 1);
            var length = reader.U32();
            var end = reader.Section(length + (length & 1L), resourcesEnd);
            if (id == 1039 && length is > 0 and <= 1_048_576) icc = reader.Bytes((int)length);
            if (id is 1025 or >= 2000 and <= 2998)
            {
                var name = string.IsNullOrWhiteSpace(resourceName) ? $"Tracé Photoshop {id}" : resourceName;
                try
                {
                    if (paths.Count == 64 || length % 26 != 0 || length > 26 * 8192)
                        throw new InvalidDataException("taille ou nombre de tracés hors budget");
                    var path = ReadPath(reader, name, width, height, input.Position + length, ref remainingKnots);
                    if (path.Contours.Count > 0) paths.Add(path);
                }
                catch (InvalidDataException failure) { pathDiagnostics.Add($"{name} · tracé non transposé ({failure.Message})."); }
            }
            input.Position = end;
        }
        input.Position = resourcesEnd;
        var maskEnd = reader.Section(reader.U32(), input.Length);
        if (input.Position == maskEnd) return new(width, height, icc, [], paths, pathDiagnostics);
        var layersEnd = reader.Section(reader.U32(), maskEnd);
        if (input.Position == layersEnd) return new(width, height, icc, [], paths, pathDiagnostics);
        var count = Math.Abs((int)reader.I16());
        if (count > 512) throw new InvalidDataException("Ce PSD contient plus de 512 entrées de calques.");
        var layers = new PsdTemplateLayer[count];
        long channelSum = 0;
        for (var i = 0; i < count; i++)
        {
            var top = reader.I32();
            var left = reader.I32();
            var bottom = reader.I32();
            var right = reader.I32();
            var layerWidth = (long)right - left;
            var layerHeight = (long)bottom - top;
            if (layerWidth is < 0 or > 8192 || layerHeight is < 0 or > 8192 || layerWidth * layerHeight > 4096L * 6144)
                throw new InvalidDataException("Surface d’un calque PSD hors du budget.");
            var layerChannels = reader.U16();
            if (layerChannels > 12) throw new InvalidDataException("Nombre de canaux d’un calque PSD non pris en charge.");
            var channelsAt = new PsdChannel[layerChannels];
            for (var j = 0; j < layerChannels; j++)
            {
                var id = reader.I16();
                var length = reader.U32();
                channelsAt[j] = new(id, channelSum, length);
                channelSum += length;
            }
            if (reader.Tag() != "8BIM") throw new InvalidDataException("Signature de fusion PSD invalide.");
            var blend = reader.Tag();
            var opacity = reader.Byte();
            var clipped = reader.Byte() != 0;
            var visible = (reader.Byte() & 2) == 0;
            reader.Skip(1);
            var extraEnd = reader.Section(reader.U32(), layersEnd);
            var maskLength = reader.U32();
            var rasterMaskEnd = reader.Section(maskLength, extraEnd);
            PsdMask? rasterMask = null;
            if (maskLength >= 18)
            {
                var y = reader.I32();
                var x = reader.I32();
                var h = (long)reader.I32() - y;
                var w = (long)reader.I32() - x;
                if (w is < 0 or > 8192 || h is < 0 or > 8192 || w * h > 4096L * 6144)
                    throw new InvalidDataException("Dimensions du masque PSD hors budget.");
                rasterMask = new(x, y, (int)w, (int)h, (byte)reader.Byte(), (byte)reader.Byte());
            }
            input.Position = rasterMaskEnd;
            var ranges = reader.U32();
            var rangesEnd = reader.Section(ranges, extraEnd);
            var customRanges = ranges > 512 || ranges % 8 != 0;
            while (!customRanges && input.Position < rangesEnd) customRanges = reader.U32() != 0x0000ffff;
            input.Position = rangesEnd;
            var nameLength = reader.Byte();
            var name = Encoding.Latin1.GetString(reader.Bytes(nameLength));
            reader.Skip((4 - ((1 + nameLength) & 3)) & 3);
            var group = 0;
            LiveryLevels? levels = null;
            ArtworkColorOverlay? colorOverlay = null;
            var legacyEffects = false;
            var hasModernEffects = false;
            var features = new List<string>();
            if (customRanges) features.Add("plages de fusion personnalisées");
            while (input.Position + 12 <= extraEnd)
            {
                var signature = reader.Tag();
                if (signature is not ("8BIM" or "8B64")) break;
                var key = reader.Tag();
                var length = reader.U32();
                var end = reader.Section(length + (length & 1L), extraEnd);
                if (key == "luni" && length >= 4)
                {
                    var chars = reader.U32();
                    if (chars <= 512 && 4 + chars * 2 <= length)
                        name = Encoding.BigEndianUnicode.GetString(reader.Bytes((int)chars * 2)).TrimEnd('\0');
                }
                else if (key is "lsct" or "lsdk" && length >= 4)
                {
                    group = reader.I32();
                    if (length >= 12 && reader.Tag() == "8BIM") blend = reader.Tag();
                }
                else if (key == "levl" && length >= 42)
                {
                    var versionLevels = reader.U16();
                    var main = ReadLevels(reader);
                    var component = Enumerable.Range(0, 3).Select(_ => ReadLevels(reader)).ToArray();
                    if (versionLevels == 2 && main.IsValid && component.All(l => l == LiveryLevels.Neutral)) levels = main;
                    else features.Add("niveaux par canal non transposés");
                }
                else if (key == "lfx2")
                {
                    hasModernEffects = true;
                    if (length > 65536 || !PsdLayerEffects.TryRead(reader.Bytes((int)length), out colorOverlay, out var omitted) || omitted)
                        features.Add("effets de calque non pris en charge");
                }
                else if (key == "lrFX") legacyEffects = true;
                else if (key == "iOpa" && length >= 1 && reader.Byte() != 255) features.Add("opacité de fond distincte");
                else if (key is "SoLd" or "SoLE" or "PlLd" or "TySh" or "tySh" or "vmsk" or "vsms"
                    or "curv" or "hue2" or "brit" or "blnc" or "selc" or "SoCo" or "GdFl" or "PtFl" or "lfxs")
                    features.Add(key);
                input.Position = end;
            }
            input.Position = extraEnd;
            if (legacyEffects && !hasModernEffects) features.Add("effets de calque anciens");
            layers[i] = new(i + 1, name, left, top, (int)layerWidth, (int)layerHeight, blend, opacity,
                clipped, visible, maskLength != 0, group, levels, features.Distinct().ToArray(), channelsAt, rasterMask)
                { ColorOverlay = colorOverlay };
        }
        if (input.Position + channelSum > layersEnd) throw new InvalidDataException("Canaux PSD tronqués.");
        var pixelsStart = input.Position;
        foreach (var layer in layers)
            for (var i = 0; i < layer.Channels.Length; i++)
                layer.Channels[i] = layer.Channels[i] with { Offset = pixelsStart + layer.Channels[i].Offset };
        return new(width, height, icc, layers, paths, pathDiagnostics);
    }

    private static ArtworkVector ReadPath(IndexReader reader, string name, int width, int height, long end, ref int remaining)
    {
        var path = new ArtworkVector(name, []);
        while (reader.BaseStream.Position < end)
        {
            var selector = reader.U16();
            if (selector is 6 or 7 or 8) { reader.Skip(24); continue; }
            if (selector is not (0 or 3)) throw new InvalidDataException("type de sous-tracé inconnu");
            var count = reader.U16();
            reader.Skip(22);
            if (count > remaining || count * 26L > end - reader.BaseStream.Position)
                throw new InvalidDataException("nombre de nœuds hors budget");
            remaining -= count;
            var knots = new ArtworkKnot[count];
            for (var i = 0; i < count; i++)
            {
                var type = reader.U16();
                if (selector == 0 ? type is not (1 or 2) : type is not (4 or 5))
                    throw new InvalidDataException("ancre Bézier incohérente");
                knots[i] = new(ReadPoint(), ReadPoint(), ReadPoint());
            }
            if (count > 0) path.Contours.Add(new(knots, selector == 0));
        }
        return path;

        Point ReadPoint()
        {
            const double scale = 1 << 24;
            var y = reader.I32();
            return new(reader.I32() / scale * width, y / scale * height);
        }
    }

    private static LiveryLevels ReadLevels(IndexReader reader)
    {
        var inputBlack = reader.U16();
        var inputWhite = reader.U16();
        var outputBlack = reader.U16();
        var outputWhite = reader.U16();
        return new(inputBlack, inputWhite, reader.U16() / 100.0, outputBlack, outputWhite);
    }

    private sealed class IndexReader(Stream stream) : BinaryReader(stream, Encoding.UTF8, leaveOpen: true)
    {
        internal int Byte() => ReadByte();
        internal string Tag() => Encoding.ASCII.GetString(Bytes(4));
        internal byte[] Bytes(int length)
        {
            var bytes = ReadBytes(length);
            return bytes.Length == length ? bytes : throw new EndOfStreamException("Bloc PSD tronqué.");
        }
        internal ushort U16() => BinaryPrimitives.ReverseEndianness(ReadUInt16());
        internal short I16() => BinaryPrimitives.ReverseEndianness(ReadInt16());
        internal int I32() => BinaryPrimitives.ReverseEndianness(ReadInt32());
        internal uint U32() => BinaryPrimitives.ReverseEndianness(ReadUInt32());
        internal long Section(long length, long limit) =>
            length >= 0 && length <= limit - BaseStream.Position ? BaseStream.Position + length
                : throw new InvalidDataException("Longueur de bloc PSD invalide.");
        internal void Skip(long length) => BaseStream.Position = Section(length, BaseStream.Length);
    }
}
