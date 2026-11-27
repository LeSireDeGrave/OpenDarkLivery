// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

// Layout and compression are specified in https://developer.gimp.org/core/standards/xcf/
internal sealed class XcfArtworkReader(Stream input)
{
    private sealed class Entry
    {
        internal string Name = "";
        internal int Width, Height, Type, X, Y, Mode, CompositeSpace, CompositeMode;
        internal bool Group, Visible = true, Locked, ApplyMask = true;
        internal double Opacity = 1;
        internal long Hierarchy, Mask;
        internal int[] Path = [];
        internal List<long> Effects = [];
        internal List<string> Notes = [];
    }

    private int _version, _compression, _width, _height;
    private byte[]? _icc, _palette;
    private int _pathKnotsRemaining = 4096;

    internal static LayeredArtwork Read(Stream input) => new XcfArtworkReader(input).ReadDocument();

    private LayeredArtwork ReadDocument()
    {
        var header = ReadBytes(14);
        if (!header.AsSpan(0, 9).SequenceEqual("gimp xcf "u8) || header[13] != 0)
            throw new InvalidDataException("En-tête GIMP XCF introuvable.");
        var version = Encoding.ASCII.GetString(header, 9, 4);
        if (version != "file" && (version[0] != 'v' || !int.TryParse(version.AsSpan(1), out _version)
            || _version is < 1 or > 26))
            throw new InvalidDataException($"Version XCF {version} non prise en charge.");
        var width = _width = Int();
        var height = _height = Int();
        CheckSize(width, height);
        var mode = Int();
        var precision = _version >= 4 ? Int() : 150;
        if (mode is < 0 or > 2 || (precision != 150 && !(_version == 4 && precision == 0)))
            throw new InvalidDataException($"XCF couleur {mode}, précision {precision} non pris en charge (8 bits gamma requis).");

        var diagnostics = new List<string>();
        var paths = new List<ArtworkVector>();
        Properties((type, size, end) =>
        {
            switch (type)
            {
                case 1 when mode == 2:
                    var colors = Int();
                    if (colors is < 1 or > 256 || size < 4 + colors * 3)
                        throw new InvalidDataException("Palette XCF invalide.");
                    _palette = ReadBytes(colors * 3);
                    break;
                case 17 when size == 1: _compression = Byte(); break;
                case 21:
                    ReadParasites(end, (name, count) =>
                    {
                        if (name == "icc-profile")
                        {
                            if (count is <= 0 or > 1_048_576) throw new InvalidDataException("Profil ICC XCF hors budget.");
                            _icc = ReadBytes(count);
                        }
                    });
                    break;
                case 23: diagnostics.Add("Chemins GIMP anciens (PROP_PATHS) non transposés."); break;
                case 25:
                    try { ReadOldVectors(paths, end); }
                    catch (InvalidDataException failure) { diagnostics.Add($"Chemins GIMP classiques · {failure.Message}."); }
                    break;
                case 24:
                    Int(); Int();
                    for (var i = 0; i < (_version >= 21 ? 3 : 5); i++) String();
                    return true;
            }
            return false;
        });
        if (_compression is < 0 or > 2) throw new InvalidDataException($"Compression XCF {_compression} non prise en charge.");
        if (_icc != null && mode == 1)
            throw new InvalidDataException("XCF gris avec profil ICC personnalisé non pris en charge.");
        if (_icc != null) diagnostics.Add("Profil ICC converti en sRGB.");

        var positions = Pointers();
        if (Pointers().Count > 0) diagnostics.Add("Canaux et sélections enregistrées non transposés.");
        if (_version >= 18)
        {
            foreach (var pointer in Pointers())
            {
                input.Position = pointer;
                var name = "Tracé GIMP";
                try
                {
                    if (paths.Count >= 64) throw new InvalidDataException("nombre de tracés hors budget");
                    name = PathName();
                    var length = Int();
                    var limit = End(length, input.Length);
                    Properties((_, _, _) => false, limit);
                    if (limit - input.Position < 8 || Int() != 1) throw new InvalidDataException("version du tracé inconnue");
                    var vector = ReadStrokes(name, Int(), limit);
                    if (input.Position != limit) throw new InvalidDataException("longueur du tracé incohérente");
                    if (vector.Contours.Count > 0) paths.Add(vector);
                }
                catch (InvalidDataException failure) { diagnostics.Add($"{name} · tracé non transposé ({failure.Message})."); }
            }
        }
        if (positions.Distinct().Count() != positions.Count) throw new InvalidDataException("Pointeurs de calques XCF dupliqués.");
        var entries = positions.Select(ReadLayer).ToArray();
        using var memory = LayeredArtwork.ReserveDecode(entries.Where(l => !l.Group && l.Hierarchy != 0).Select(l => (long)l.Width * l.Height));

        var roots = new List<ArtworkLayer>();
        var groups = new Dictionary<string, List<ArtworkLayer>>();
        long compressedBytes = 0;
        foreach (var entry in entries)
        {
            var path = entry.Path.Length == 0 ? [roots.Count] : entry.Path;
            var parent = path.Length == 1 ? roots
                : groups.GetValueOrDefault(string.Join('/', path.AsSpan(0, path.Length - 1).ToArray()))
                    ?? throw new InvalidDataException($"Groupe parent XCF manquant pour « {entry.Name} ».");
            if (path[^1] != parent.Count) throw new InvalidDataException($"Ordre XCF incohérent pour « {entry.Name} ».");
            var children = entry.Group ? new List<ArtworkLayer>() : null;
            if (children != null) groups.Add(string.Join('/', path), children);
            var pixels = entry.Group || entry.Hierarchy == 0 ? null : DecodeLayer(entry);
            compressedBytes = LayeredArtwork.TrackCompressed(compressedBytes, pixels);
            if (entry.Mask != 0 && entry.Group) entry.Notes.Add("masque de groupe non transposé.");
            var blend = entry.Mode == 28 && !entry.Group && entry.CompositeSpace is 1 or -1 && entry.CompositeMode is 0 or 1 or -1
                ? ArtworkBlending.LinearNormal : entry.Mode.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!ArtworkBlending.CanRender(blend, entry.Group)) entry.Notes.Add($"fusion GIMP {entry.Mode} affichée en mode Normal.");
            else if (entry.Mode is not (0 or 28 or 61)) entry.Notes.Add($"fusion GIMP {entry.Mode} transposée dans le canevas par Skia.");
            if (entry.Mode == 61 && entry.Opacity != 1) entry.Notes.Add("groupe traversant isolé pour l’opacité.");
            diagnostics.AddRange(entry.Notes.Select(note => $"{entry.Name} · {note}"));
            parent.Add(new(entry.Name, entry.X, entry.Y, entry.Visible, entry.Locked, entry.Opacity,
                blend, pixels, children, pixels != null && entry.Mask != 0 && entry.ApplyMask));
        }
        roots.Reverse();
        foreach (var group in groups.Values) group.Reverse();
        return new(width, height, entries.Length, $"XCF v{_version:000}", roots, diagnostics.Distinct().ToList()) { Paths = paths };
    }

    private void ReadOldVectors(List<ArtworkVector> paths, long limit)
    {
        if (limit - input.Position < 12 || Int() != 1) throw new InvalidDataException("version des chemins inconnue");
        Int(); // Active path.
        var count = Int();
        if (count is < 0 or > 64) throw new InvalidDataException("nombre de tracés hors budget");
        for (var i = 0; i < count; i++)
        {
            var name = PathName();
            if (limit - input.Position < 20) throw new InvalidDataException("chemin tronqué");
            Int(); Int(); Int(); // Tattoo, visible, linked.
            var parasites = Int();
            var strokes = Int();
            if (parasites is < 0 or > 128) throw new InvalidDataException("trop de métadonnées de chemin");
            for (var j = 0; j < parasites; j++)
            {
                String();
                Int();
                input.Position = End(Int(), limit);
            }
            var vector = ReadStrokes(name, strokes, limit);
            if (vector.Contours.Count > 0) paths.Add(vector);
        }
    }

    private ArtworkVector ReadStrokes(string name, int strokes, long limit)
    {
        if (strokes is < 0 or > 512) throw new InvalidDataException("nombre de contours hors budget");
        var paths = new ArtworkVector(name, []);
        for (var i = 0; i < strokes; i++)
        {
            if (limit - input.Position < 16) throw new InvalidDataException("contour tronqué");
            var type = Int();
            var closed = Int();
            var axes = Int();
            var points = Int();
            if (type != 1 || closed is not (0 or 1) || axes is < 2 or > 6 || points < 0 || points % 3 != 0)
                throw new InvalidDataException("contour Bézier non reconnu");
            if (points / 3 > _pathKnotsRemaining || points * (axes + 1L) * 4 > limit - input.Position)
                throw new InvalidDataException("nombre de points hors budget");

            _pathKnotsRemaining -= points / 3;
            var knots = new ArtworkKnot[points / 3];
            for (var j = 0; j < knots.Length; j++) knots[j] = new(ReadPoint(), ReadPoint(), ReadPoint());
            if (knots.Length > 0) paths.Contours.Add(new(knots, closed == 1));

            Point ReadPoint()
            {
                Int(); // Anchor role is determined by its position in the triplet.
                var point = new Point(BitConverter.Int32BitsToSingle(Int()), BitConverter.Int32BitsToSingle(Int()));
                for (var axis = 2; axis < axes; axis++) Int();
                return point;
            }
        }
        return paths;
    }

    private Entry ReadLayer(long position)
    {
        input.Position = position;
        var entry = new Entry { Width = Int(), Height = Int(), Type = Int(), Name = String() };
        Properties((type, size, end) =>
        {
            switch (type)
            {
                case 5: entry.Notes.Add("sélection flottante importée comme calque indépendant."); break;
                case 6 when size == 4: entry.Opacity = Int() / 255d; break;
                case 7 when size == 4: entry.Mode = Int(); break;
                case 8 when size == 4: entry.Visible = Int() != 0; break;
                case 11 when size == 4: entry.ApplyMask = Int() != 0; break;
                case 13 when size == 4 && Int() != 0: entry.Notes.Add("aperçu du masque seul ignoré."); break;
                case 15 when size == 8: entry.X = Int(); entry.Y = Int(); break;
                case 21:
                    ReadParasites(end, (name, _) =>
                    {
                        if (name is "gimp-text-layer" or "gimp-text-layer-v2")
                            entry.Notes.Add("texte importé sous forme raster.");
                    });
                    break;
                case 26: entry.Notes.Add("texte importé sous forme raster."); break;
                case 28 or 32 when size == 4: entry.Locked |= Int() != 0; break;
                case 29 when size == 0: entry.Group = true; break;
                case 30 when size is >= 4 and <= 116 && size % 4 == 0:
                    entry.Path = new int[size / 4];
                    for (var i = 0; i < entry.Path.Length; i++) entry.Path[i] = Int();
                    break;
                case 30: throw new InvalidDataException("Chemin de groupe XCF invalide ou trop profond.");
                case 33 when size == 4: entry.Opacity = BitConverter.Int32BitsToSingle(Int()); break;
                case 35 when size == 4:
                    entry.CompositeMode = Int();
                    if (entry.CompositeMode is not (0 or 1 or -1)) entry.Notes.Add("mode de composition spécial non transposé.");
                    break;
                case 36 when size == 4: entry.CompositeSpace = Int(); break;
                case 37 when size == 4:
                    if (Int() is not (0 or 2 or -2 or 4 or -4)) entry.Notes.Add("espace de fusion GIMP transposé en sRGB.");
                    break;
                case 47: entry.Notes.Add("calque vectoriel importé sous forme raster."); break;
                case 48: entry.Notes.Add("lien externe ignoré, seuls les pixels internes sont lus."); break;
                case 49: entry.Notes.Add("transformation non destructive non transposée."); break;
            }
            return false;
        });
        if (!double.IsFinite(entry.Opacity) || entry.Opacity is < 0 or > 1)
            throw new InvalidDataException($"Opacité XCF invalide pour « {entry.Name} ».");
        entry.Hierarchy = Pointer();
        entry.Mask = Pointer();
        if (!entry.Group) CheckSize(entry.Width, entry.Height);
        if (entry.CompositeSpace is not (0 or 2 or -2 or 4 or -4)
            && !(entry.Mode == 28 && !entry.Group && entry.CompositeSpace is 1 or -1 && entry.CompositeMode is 0 or 1 or -1))
            entry.Notes.Add("espace de composition GIMP transposé en sRGB.");
        if (_version >= 20)
        {
            while (Pointer() is var effect && effect != 0)
            {
                if (entry.Effects.Count == 32) throw new InvalidDataException("Trop d’effets sur un calque XCF.");
                entry.Effects.Add(effect);
            }
            if (entry.Effects.Count != 0 && (entry.Group || entry.Hierarchy == 0))
                entry.Notes.Add("effets GEGL sans calque raster non transposés.");
        }
        if (!entry.Group && entry.Hierarchy == 0) entry.Notes.Add("calque sans pixels exploitables.");
        return entry;
    }

    private ImagePixels DecodeLayer(Entry entry)
    {
        var bpp = entry.Type switch
        {
            0 => 3, 1 => 4, 2 or 4 => 1, 3 or 5 => 2,
            _ => throw new InvalidDataException($"Type de calque XCF {entry.Type} inconnu.")
        };
        var rgba = new byte[entry.Width * entry.Height * 4];
        Decode(entry.Hierarchy, entry.Width, entry.Height, bpp, rgba, entry.Type);
        for (var i = entry.Effects.Count - 1; i >= 0; i--) ApplyEffect(entry, entry.Effects[i], rgba);
        if (entry.Mask != 0)
        {
            if (entry.ApplyMask)
            {
                input.Position = entry.Mask;
                var width = Int();
                var height = Int();
                CheckSize(width, height);
                String();
                Properties((_, _, _) => false);
                var plane = new byte[width * height];
                Decode(Pointer(), width, height, 1, plane, -1);
                LayeredArtwork.ApplyMask(rgba, entry.Width, entry.Height, plane, width, height, 0, 0, 0, false);
                entry.Notes.Add("masque raster intégré à la transparence.");
            }
            else entry.Notes.Add("masque désactivé, non importé.");
        }
        return LayeredArtwork.Pixels(entry.Width, entry.Height, rgba, _icc);
    }

    private void ApplyEffect(Entry entry, long pointer, byte[] rgba)
    {
        input.Position = pointer;
        var name = String();
        String(); // Icon.
        var operation = String();
        var version = _version >= 22 ? String() : "";
        var supported = operation == "gegl:color-overlay" && version is "" or "0:0" && _icc == null;
        var visible = true;
        var opacity = 1f;
        ArtworkColorOverlay? color = null;
        Properties((type, size, end) =>
        {
            switch (type)
            {
                case 8 when size == 4: visible = Int() != 0; break;
                case 33 when size == 4: opacity = BitConverter.Int32BitsToSingle(Int()); break;
                case 7 when size == 4: supported &= Int() is 0 or 28; break;
                case 45 when supported && size <= 256:
                    var argument = String();
                    var valueType = Int();
                    if (argument == "srgb" && valueType == 2 && end - input.Position == 4)
                        supported &= Int() == 0;
                    else if (argument == "value" && valueType == 8 && String() == "R'G'B' u16"
                        && Int() == 6 && end - input.Position == 10)
                    {
                        var rgb = ReadBytes(6);
                        if (Int() != 0) supported = false; // Embedded profile.
                        byte Component(int offset) => (byte)Math.Round(BinaryPrimitives.ReadUInt16LittleEndian(rgb.AsSpan(offset, 2)) / 257d);
                        color = new(Component(0), Component(2), Component(4), 1);
                    }
                    else supported = false;
                    break;
            }
            return false;
        });
        var maskPointer = Pointer();
        if (!visible) return;
        if (!supported || color == null || opacity is not (>= 0 and <= 1))
        {
            entry.Notes.Add($"effet GEGL « {name} » non transposé.");
            return;
        }
        if (maskPointer != 0)
        {
            input.Position = maskPointer;
            var width = Int();
            var height = Int();
            if (width != _width || height != _height)
            {
                entry.Notes.Add($"masque d’effet GEGL « {name} » non transposé.");
                return;
            }
            String();
            Properties((_, _, _) => false);
            var mask = new byte[width * height];
            Decode(Pointer(), width, height, 1, mask, -1);
            if (mask.AsSpan().IndexOfAnyExcept((byte)0) >= 0)
            {
                var selection = new byte[entry.Width * entry.Height];
                var left = Math.Max(0L, -(long)entry.X);
                var right = Math.Min(entry.Width, (long)width - entry.X);
                for (var y = (int)Math.Min(entry.Height, Math.Max(0L, -(long)entry.Y)); y < entry.Height && (long)y + entry.Y < height; y++)
                    if (right > left)
                        mask.AsSpan((y + entry.Y) * width + (int)(left + entry.X), (int)(right - left))
                            .CopyTo(selection.AsSpan(y * entry.Width + (int)left));
                (color.Value with { Opacity = opacity }).Apply(rgba, selection);
                entry.Notes.Add("incrustation GEGL intégrée aux pixels du calque.");
                return;
            }
        }
        (color.Value with { Opacity = opacity }).Apply(rgba);
        entry.Notes.Add("incrustation GEGL intégrée aux pixels du calque.");
    }

    private void Decode(long hierarchy, int width, int height, int bpp, byte[] output, int type)
    {
        if (hierarchy == 0) throw new InvalidDataException("Hiérarchie XCF absente.");
        input.Position = hierarchy;
        if (Int() != width || Int() != height || Int() != bpp) throw new InvalidDataException("Hiérarchie XCF incohérente.");
        var level = Pointer();
        if (level == 0) throw new InvalidDataException("Niveau XCF absent.");
        input.Position = level;
        if (Int() != width || Int() != height) throw new InvalidDataException("Dimensions de tuiles XCF incohérentes.");
        var columns = (width + 63) / 64;
        var count = columns * ((height + 63) / 64);
        var pointers = new long[count + 1];
        for (var i = 0; i < pointers.Length; i++) pointers[i] = Pointer();
        if (pointers[^1] != 0 || pointers[0] < input.Position) throw new InvalidDataException("Index de tuiles XCF invalide.");
        Span<byte> tile = stackalloc byte[64 * 64 * 4];
        for (var i = 0; i < count; i++)
        {
            var x = i % columns * 64;
            var y = i / columns * 64;
            var w = Math.Min(64, width - x);
            var h = Math.Min(64, height - y);
            var start = pointers[i];
            var end = i + 1 < count ? pointers[i + 1] : Math.Min(input.Length, start + 65536);
            if (start == 0 || end <= start || end - start > 65536) throw new InvalidDataException("Position de tuile XCF invalide.");
            input.Position = start;
            var buffer = tile[..(w * h * bpp)];
            using var bounded = new BoundedArtworkStream(input, end);
            switch (_compression)
            {
                case 0: bounded.ReadExactly(buffer); break;
                case 1: Unpack(bounded, buffer, w * h, bpp); break;
                case 2:
                    using (var zip = new ZLibStream(bounded, CompressionMode.Decompress))
                    {
                        zip.ReadExactly(buffer);
                        if (zip.ReadByte() != -1) throw new InvalidDataException("Tuile zlib XCF de taille incorrecte.");
                    }
                    break;
            }
            for (var row = 0; row < h; row++)
            for (var col = 0; col < w; col++)
            {
                var source = (row * w + col) * bpp;
                var dest = (y + row) * width + x + col;
                if (type == -1) { output[dest] = tile[source]; continue; }
                var first = tile[source];
                dest *= 4;
                if (type is 0 or 1) tile.Slice(source, 3).CopyTo(output.AsSpan(dest, 3));
                else if (type is 2 or 3) output.AsSpan(dest, 3).Fill(first);
                else
                {
                    if (_palette == null || first * 3 + 3 > _palette.Length) throw new InvalidDataException("Index de palette XCF invalide.");
                    _palette.AsSpan(first * 3, 3).CopyTo(output.AsSpan(dest, 3));
                }
                output[dest + 3] = (type & 1) == 1 ? tile[source + bpp - 1] : (byte)255;
            }
        }
    }

    private static void Unpack(Stream data, Span<byte> tile, int pixels, int bpp)
    {
        for (var channel = 0; channel < bpp; channel++)
        {
            var offset = 0;
            while (offset < pixels)
            {
                var code = ReadByte(data);
                var count = code switch
                {
                    127 or 128 => ReadByte(data) * 256 + ReadByte(data),
                    < 127 => code + 1,
                    _ => 256 - code
                };
                if (count <= 0 || count > pixels - offset) throw new InvalidDataException("Série RLE XCF invalide.");
                var value = code < 128 ? ReadByte(data) : 0;
                for (var i = 0; i < count; i++)
                    tile[(offset + i) * bpp + channel] = (byte)(code < 128 ? value : ReadByte(data));
                offset += count;
            }
        }
    }

    private void Properties(Func<int, int, long, bool> read, long? limit = null)
    {
        for (var i = 0; i < 4096; i++)
        {
            if ((limit ?? input.Length) - input.Position < 8) throw new InvalidDataException("Propriété XCF tronquée.");
            var type = Int();
            var size = Int();
            if (type == 0 && size == 0) return;
            var end = End(size, limit ?? input.Length);
            if (read(type, size, end)) continue;
            if (input.Position > end) throw new InvalidDataException("Propriété XCF tronquée.");
            input.Position = end;
        }
        throw new InvalidDataException("Trop de propriétés XCF.");
    }

    private void ReadParasites(long limit, Action<string, int> read)
    {
        while (input.Position < limit)
        {
            var name = String();
            Int();
            var size = Int();
            var end = End(size, limit);
            read(name, size);
            input.Position = end;
        }
    }

    private List<long> Pointers()
    {
        var items = new List<long>();
        while (Pointer() is var pointer && pointer != 0)
        {
            if (items.Count == 254) throw new InvalidDataException("Le XCF contient trop de calques ou canaux.");
            items.Add(pointer);
        }
        return items;
    }
    private long Pointer()
    {
        Span<byte> word = stackalloc byte[8];
        input.ReadExactly(word[..(_version >= 11 ? 8 : 4)]);
        var value = _version >= 11 ? BinaryPrimitives.ReadUInt64BigEndian(word) : BinaryPrimitives.ReadUInt32BigEndian(word);
        if (value >= (ulong)input.Length) throw new InvalidDataException("Pointeur XCF hors fichier.");
        return (long)value;
    }
    private int Int()
    {
        Span<byte> word = stackalloc byte[4];
        input.ReadExactly(word);
        return BinaryPrimitives.ReadInt32BigEndian(word);
    }
    private int Byte() => ReadByte(input);
    private static int ReadByte(Stream stream) => stream.ReadByte() is var value && value >= 0 ? value : throw new EndOfStreamException("Données XCF tronquées.");
    private byte[] ReadBytes(int count) { var data = new byte[count]; input.ReadExactly(data); return data; }
    private string String()
    {
        var count = Int();
        if (count == 0) return "";
        if (count is < 0 or > 65536) throw new InvalidDataException("Chaîne XCF hors budget.");
        var bytes = ReadBytes(count);
        if (bytes[^1] != 0) throw new InvalidDataException("Chaîne XCF non terminée.");
        return Encoding.UTF8.GetString(bytes.AsSpan(0, count - 1));
    }
    private string PathName()
    {
        var name = String();
        if (name.Length > GeometryConstants.MaxShapeNameLength) throw new InvalidDataException("nom de tracé trop long");
        return string.IsNullOrWhiteSpace(name) ? "Tracé GIMP" : name;
    }
    private long End(int count, long limit) =>
        count >= 0 && count <= limit - input.Position ? input.Position + count : throw new InvalidDataException("Bloc XCF hors fichier.");
    private static void CheckSize(int width, int height)
    {
        if (width is < 1 or > 8192 || height is < 1 or > 8192 || (long)width * height > 4096L * 6144)
            throw new InvalidDataException("Dimensions XCF hors budget.");
    }
}
