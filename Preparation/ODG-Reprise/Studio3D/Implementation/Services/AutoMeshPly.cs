// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshPlyData(Vector3[] Positions, Vector3[] Normals, uint[] Triangles)
{
    internal AutoMeshPart Surface(string name, DenseFrame frame)
    {
        if (Triangles.Length == 0) throw new InvalidDataException("Le PLY ne contient aucune face.");
        var points = Positions.Select(frame.Convert).ToArray();
        var normals = new Vector3[points.Length];
        var indices = new List<uint>(Triangles.Length);
        for (var i = 0; i < Triangles.Length; i += 3)
        {
            var (a, b, c) = (Triangles[i], Triangles[i + 1], Triangles[i + 2]);
            var cross = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            if (!(cross.LengthSquared() > 0) || !float.IsFinite(cross.LengthSquared())) continue;
            indices.Add(a); indices.Add(b); indices.Add(c);
            normals[a] += cross; normals[b] += cross; normals[c] += cross;
        }
        if (indices.Count == 0) throw new InvalidDataException("Toutes les faces du PLY sont dégénérées.");
        for (var i = 0; i < normals.Length; i++)
            normals[i] = normals[i].LengthSquared() > 0 ? Vector3.Normalize(normals[i]) : Vector3.UnitY;
        return new(name, 8, points, normals, null, indices.ToArray());
    }
}

internal static class AutoMeshPly
{
    private enum Number { I8, U8, I16, U16, I32, U32, F32, F64 }
    private sealed record Property(string Name, Number Value, Number? ListCount = null);
    private sealed record Element(string Name, int Count, List<Property> Properties);

    internal static AutoMeshPlyData Read(string path, CancellationToken token)
    {
        using var file = File.OpenRead(path);
        using var memory = RasterMemoryBudget.Reserve(checked(file.Length * 4));
        using var input = new BufferedStream(file, 64 * 1024);
        if (Line(input) != "ply") throw new InvalidDataException("En-tête PLY invalide.");
        var format = Fields(Line(input));
        if (format is not ["format", "ascii" or "binary_little_endian", "1.0"])
            throw new InvalidDataException("Format PLY 1.0 ASCII ou little endian attendu.");
        var ascii = format[1] == "ascii";
        var elements = new List<Element>();
        for (;;)
        {
            var row = Fields(Line(input));
            if (row is ["end_header"]) break;
            if (row is ["element", var name, var count] && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var length)
                && length >= 0 && length <= Array.MaxLength)
                elements.Add(new(name, length, []));
            else if (row is ["property", "list", var number, var item, var list] && elements.Count > 0)
                elements[^1].Properties.Add(new(list, Kind(item), Kind(number)));
            else if (row is ["property", var type, var property] && elements.Count > 0)
                elements[^1].Properties.Add(new(property, Kind(type)));
            else if (row.FirstOrDefault() is not ("comment" or "obj_info"))
                throw new InvalidDataException("Description des champs PLY invalide.");
        }
        if (elements.Count(e => e.Name == "vertex") != 1 || elements.Count(e => e.Name == "face") > 1)
            throw new InvalidDataException("Le PLY doit déclarer une table de sommets unique.");
        var vertex = elements.Single(e => e.Name == "vertex");
        if (!new[] { "x", "y", "z" }.All(name => vertex.Properties.Any(p => p.Name == name && p.ListCount == null)))
            throw new InvalidDataException("Positions XYZ manquantes dans le PLY.");
        if (vertex.Count == 0) throw new InvalidDataException("Nuage PLY vide.");
        using var reserve = RasterMemoryBudget.Reserve(checked(24L * vertex.Count));
        var points = new Vector3[vertex.Count];
        var normals = new Vector3[vertex.Count];
        var faces = new List<uint>();
        using var binary = new BinaryReader(input, Encoding.ASCII, leaveOpen: true);
        using var text = ascii ? new StreamReader(input, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, leaveOpen: true) : null;
        foreach (var element in elements)
        for (var i = 0; i < element.Count; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            var cells = ascii ? Fields(text!.ReadLine() ?? throw new EndOfStreamException()) : null;
            var at = 0;
            foreach (var property in element.Properties)
            {
                if (property.ListCount is { } size)
                {
                    var count = Integer(Value(size), Array.MaxLength);
                    if (cells != null && count > cells.Length - at)
                        throw new InvalidDataException("Liste PLY tronquée.");
                    if (element.Name == "face" && property.Name is "vertex_indices" or "vertex_index")
                    {
                        if (count != 3) throw new InvalidDataException("Les reconstructions PLY doivent être triangulées.");
                        for (var j = 0; j < count; j++) faces.Add((uint)Integer(Value(property.Value), points.Length - 1));
                    }
                    else
                        for (var j = 0; j < count; j++) _ = Value(property.Value);
                    continue;
                }
                var value = (float)Value(property.Value);
                if (element.Name != "vertex") continue;
                switch (property.Name)
                {
                    case "x": points[i].X = value; break;
                    case "y": points[i].Y = value; break;
                    case "z": points[i].Z = value; break;
                    case "nx": normals[i].X = value; break;
                    case "ny": normals[i].Y = value; break;
                    case "nz": normals[i].Z = value; break;
                }
            }
            if (cells != null && at != cells.Length) throw new InvalidDataException("Ligne PLY incohérente.");

            double Value(Number kind)
            {
                if (cells != null)
                {
                    if (at >= cells.Length || !double.TryParse(cells[at++], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                        throw new InvalidDataException("Valeur PLY non numérique.");
                    return value;
                }
                return kind switch
                {
                    Number.I8 => binary.ReadSByte(), Number.U8 => binary.ReadByte(), Number.I16 => binary.ReadInt16(),
                    Number.U16 => binary.ReadUInt16(), Number.I32 => binary.ReadInt32(), Number.U32 => binary.ReadUInt32(),
                    Number.F32 => binary.ReadSingle(), Number.F64 => binary.ReadDouble(), _ => throw new InvalidDataException()
                };
            }
        }
        if (points.Any(p => !float.IsFinite(p.LengthSquared())))
            throw new InvalidDataException("Position PLY non finie.");
        return new(points, normals, faces.ToArray());
    }

    private static string[] Fields(string line) => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    private static int Integer(double n, int upper) => n >= 0 && n <= upper && n == Math.Truncate(n) ? (int)n
        : throw new InvalidDataException("Indice ou taille PLY hors limites.");
    private static string Line(Stream stream)
    {
        var chars = new StringBuilder();
        while (stream.ReadByte() is var b && b != -1)
        {
            if (b == '\n') return chars.ToString().TrimEnd('\r');
            chars.Append((char)b);
        }
        throw new EndOfStreamException("En-tête PLY incomplet.");
    }
    private static Number Kind(string value) => value switch
    {
        "char" or "int8" => Number.I8, "uchar" or "uint8" => Number.U8,
        "short" or "int16" => Number.I16, "ushort" or "uint16" => Number.U16,
        "int" or "int32" => Number.I32, "uint" or "uint32" => Number.U32,
        "float" or "float32" => Number.F32, "double" or "float64" => Number.F64,
        _ => throw new InvalidDataException("Type de champ PLY inconnu.")
    };
}
