// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace OpenDarkLivery.Candidate.Services;

internal sealed partial class StudioModel
{
    private readonly Dictionary<int, Dictionary<string, int>> _objMaps = [];

    private void ReadObj(string path, byte[] bytes)
    {
        var lines = Lines(bytes).ToArray();
        foreach (var line in lines.Where(line => Keyword(line).Key == "mtllib"))
        {
            var value = Keyword(line).Value;
            if (File.Exists(Path.Combine(Path.GetDirectoryName(path)!, value))) ReadLibrary(value);
            else foreach (var file in Words(value)) ReadLibrary(file);
        }
        var materials = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < _materials.Count; i++) materials[_materials[i].Name] = i;
        var obj = "";
        var group = "";
        var material = -1;
        foreach (var line in lines)
        {
            var (key, value) = Keyword(line);
            switch (key)
            {
                case "v":
                    var coordinates = Words(value);
                    var point = ReadVector(coordinates);
                    if (coordinates.Length == 4 && LiveryObjMesh.Number(coordinates[3]) is var w && w != 0) point /= w;
                    _positions.Add(point);
                    break;
                case "vn": _normals.Add(ReadVector(Words(value))); break;
                case "vt":
                    var uv = Words(value);
                    if (uv.Length < 2) throw new InvalidDataException("Coordonnée vt incomplète.");
                    _uvs.Add(new(LiveryObjMesh.Number(uv[0]), 1 - LiveryObjMesh.Number(uv[1])));
                    break;
                case "o": obj = value; group = ""; break;
                case "g": group = value; break;
                case "usemtl":
                    if (!materials.TryGetValue(value, out material))
                    {
                        material = _materials.Count;
                        materials.Add(value, material);
                        _materials.Add(new(value, Vector4.One, 0, .6f, "OPAQUE", .5f, null));
                        _warnings.Add($"Matériau OBJ sans définition MTL · {value}");
                    }
                    break;
                case "f":
                    var polygon = Words(value).Select(Corner).ToArray();
                    if (polygon.Length is < 3 or > 4096) throw new InvalidDataException("Face OBJ invalide.");
                    foreach (var (a, b, c) in Triangulate(polygon))
                        AddTriangle(new(polygon[a], polygon[b], polygon[c], obj, group, material));
                    break;
            }
            if (_positions.Count + _normals.Count + _uvs.Count > 1_800_000)
                throw new InvalidDataException("Trop d’attributs de sommets OBJ.");
        }
        return;

        void ReadLibrary(string name)
        {
            try
            {
                var data = ReadReference(path, name);
                ReadMtl(Path.GetFullPath(name, Path.GetDirectoryName(path)!), data);
            }
            catch (FileNotFoundException) { _warnings.Add($"Bibliothèque MTL manquante · {name}"); }
            catch (DirectoryNotFoundException) { _warnings.Add($"Bibliothèque MTL manquante · {name}"); }
        }

        ModelCorner Corner(string token)
        {
            var items = token.Split('/');
            if (items.Length > 3) throw new InvalidDataException("Indice de face OBJ invalide.");
            return new(LiveryObjMesh.Index(items[0], _positions.Count),
                items.Length > 2 && items[2].Length != 0 ? LiveryObjMesh.Index(items[2], _normals.Count) : -1,
                items.Length > 1 && items[1].Length != 0 ? [1 + LiveryObjMesh.Index(items[1], _uvs.Count - 1)] : []);
        }
    }

    private IEnumerable<(int A, int B, int C)> Triangulate(ModelCorner[] polygon)
    {
        if (polygon.Length == 3) { yield return (0, 1, 2); yield break; }
        var axis = Vector3.Zero;
        for (var i = 0; i < polygon.Length; i++)
            axis += Vector3.Cross(_positions[polygon[i].Position], _positions[polygon[(i + 1) % polygon.Length].Position]);
        var absolute = Vector3.Abs(axis);
        var points = polygon.Select(c =>
        {
            var p = _positions[c.Position];
            if (absolute.X >= absolute.Y && absolute.X >= absolute.Z) return new Vector2(p.Y, p.Z);
            return absolute.Y >= absolute.Z ? new(p.Z, p.X) : new(p.X, p.Y);
        }).ToArray();
        var sign = Math.Sign(absolute.X >= absolute.Y && absolute.X >= absolute.Z ? axis.X
            : absolute.Y >= absolute.Z ? axis.Y : axis.Z);
        var remaining = Enumerable.Range(0, polygon.Length).ToList();
        while (remaining.Count > 3)
        {
            var clipped = false;
            for (var i = 0; i < remaining.Count; i++)
            {
                var a = remaining[(i + remaining.Count - 1) % remaining.Count];
                var b = remaining[i];
                var c = remaining[(i + 1) % remaining.Count];
                if (sign * Cross(points[a], points[b], points[c]) <= 0) continue;
                if (remaining.Any(p => p != a && p != b && p != c
                    && sign * Cross(points[a], points[b], points[p]) >= 0
                    && sign * Cross(points[b], points[c], points[p]) >= 0
                    && sign * Cross(points[c], points[a], points[p]) >= 0)) continue;
                remaining.RemoveAt(i);
                yield return (a, b, c);
                clipped = true;
                break;
            }
            if (!clipped) throw new InvalidDataException("Polygone OBJ dégénéré ou auto-intersecté. Triangulez-le dans Blender.");
        }
        yield return (remaining[0], remaining[1], remaining[2]);
    }

    private void ReadMtl(string path, byte[] bytes)
    {
        var index = -1;
        foreach (var line in Lines(bytes))
        {
            var (key, value) = Keyword(line);
            if (key == "newmtl")
            {
                index = _materials.Count;
                _materials.Add(new(value, Vector4.One, 0, .6f, "OPAQUE", .5f, null));
                continue;
            }
            if (index < 0) continue;
            var material = _materials[index];
            switch (key)
            {
                case "Kd": material = material with { Color = new(Vector3.Clamp(ReadVector(Words(value)), Vector3.Zero, Vector3.One), material.Color.W) }; break;
                case "d":
                case "Tr":
                    var opacity = Unit(value);
                    if (key == "Tr") opacity = 1 - opacity;
                    material = material with { Color = material.Color with { W = opacity }, Alpha = opacity < 1 ? "BLEND" : material.Alpha };
                    break;
                case "Pm": material = material with { Metallic = Unit(value) }; break;
                case "Pr": material = material with { Roughness = Unit(value) }; break;
                case "Ns": material = material with { Roughness = MathF.Sqrt(2 / (2 + Math.Max(0, LiveryObjMesh.Number(value)))) }; break;
                case "map_Kd": case "map_d": case "map_Pr": case "map_Pm":
                case "map_Bump": case "bump": case "norm": case "map_Ke": case "map_Ks": case "map_Ka":
                    if (value.StartsWith('-'))
                    {
                        _warnings.Add($"Options de texture MTL non prises en charge · {key}");
                        break;
                    }
                    try
                    {
                        var image = AddImage(ReadReference(path, value.Trim('"')));
                        if (!_objMaps.TryGetValue(index, out var maps)) _objMaps.Add(index, maps = []);
                        maps[key] = image;
                        if (key == "map_Kd") material = material with { Image = image };
                        if (key == "map_d") material = material with { Alpha = "BLEND", OpacityImage = image };
                    }
                    catch (IOException) { _warnings.Add($"Texture MTL manquante · {value}"); }
                    break;
            }
            _materials[index] = material;
        }
    }

    private static float Unit(string value) => Math.Clamp(LiveryObjMesh.Number(value), 0, 1);
    private static Vector3 ReadVector(string[] parts) => parts.Length >= 3
        ? new(LiveryObjMesh.Number(parts[0]), LiveryObjMesh.Number(parts[1]), LiveryObjMesh.Number(parts[2]))
        : throw new InvalidDataException("Coordonnée 3D incomplète.");
    private static string[] Words(string value) => value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    private static (string Key, string Value) Keyword(string line)
    {
        var at = line.IndexOfAny([' ', '\t']);
        return at < 0 ? (line, "") : (line[..at], line[(at + 1)..].Trim());
    }
}
