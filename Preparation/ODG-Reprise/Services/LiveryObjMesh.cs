// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal readonly record struct MeshCorner(int Position, int Uv, int Normal = -1, int MaterialUv = -1);
internal readonly record struct MeshFace(MeshCorner A, MeshCorner B, MeshCorner C, string Surface,
    int Material = -1, bool ActiveUv = true, int SourceTriangle = -1, VehicleAtlasPanel? Panel = null);
internal sealed record LiveryObjMesh(Vector3[] Positions, Vector2[] Uvs, MeshFace[] Faces, int[] Islands, string Sha256)
{
    internal StudioModel? Source { get; init; }
    internal LibreCorsaFace?[]? LibreCorsaFaces { get; init; }
    internal Vector4 ModelSpace { get; init; } = new(0, 0, 0, 1);
    internal IReadOnlyDictionary<int, ModelMaterial>? SceneryMaterials { get; init; }
    internal SceneryContact? ContactShadow { get; init; }
    internal bool IsScenery(int material) => SceneryMaterials?.ContainsKey(material) == true;
    internal ModelMaterial? Material(int index) =>
        SceneryMaterials?.TryGetValue(index, out var material) == true ? material : Source?.Material(index);
    internal int? PaintMaterial { get; init; }
    internal bool HasActiveUvs => Faces.Any(face => face.ActiveUv);
    internal static LiveryObjMesh Read(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = Convert.ToHexString(SHA256.HashData(input));
        input.Position = 0;
        using var reader = new StreamReader(input, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        var positions = new List<Vector3>();
        var uv = new List<Vector2>();
        var faces = new List<MeshFace>();
        var surface = "";
        for (var lineNumber = 1; reader.ReadLine() is { } line; lineNumber++)
        {
            try
            {
                var comment = line.IndexOf('#');
                var parts = (comment < 0 ? line : line[..comment]).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                switch (parts[0])
                {
                    case "v" when parts.Length == 4:
                        positions.Add(new(Number(parts[1]), Number(parts[2]), Number(parts[3])));
                        break;
                    case "vt" when parts.Length is 3 or 4:
                        var u = Number(parts[1]);
                        var v = Number(parts[2]);
                        if (u is < 0 or > 1 || v is < 0 or > 1)
                            throw new InvalidDataException("Coordonnées UV hors de l’atlas [0, 1].");
                        uv.Add(new(u, 1 - v));
                        break;
                    case "o" or "g":
                        surface = string.Join(" ", parts.Skip(1));
                        if (surface.Length > 256) throw new InvalidDataException("Nom de surface trop long.");
                        break;
                    case "f" when parts.Length == 4:
                        faces.Add(new(Corner(parts[1]), Corner(parts[2]), Corner(parts[3]), surface));
                        break;
                    case "v" or "vt" or "f":
                        throw new InvalidDataException("Exportez en OBJ triangulé avec des UV pour chaque sommet.");
                }
                if ((lineNumber & 4095) == 0) CheckMeshMemory();
            }
            catch (InvalidDataException ex) { throw new InvalidDataException($"OBJ ligne {lineNumber} — {ex.Message}", ex); }
        }
        if (positions.Count == 0 || uv.Count == 0 || faces.Count == 0)
            throw new InvalidDataException("Le modèle ne contient aucune surface triangulée avec UV.");
        CheckMeshMemory();
        return Build(positions, uv.ToArray(), faces, hash);

        void CheckMeshMemory() => RasterMemoryBudget.Ensure(48L * positions.Count + 32L * uv.Count + 512L * faces.Count);

        MeshCorner Corner(string token)
        {
            var items = token.Split('/');
            if (items.Length is < 2 or > 3) throw new InvalidDataException("Sommet sans indice UV.");
            return new(Index(items[0], positions.Count), Index(items[1], uv.Count));
        }
    }

    internal static LiveryObjMesh Build(IReadOnlyList<Vector3> positions, Vector2[] uv,
        IReadOnlyList<MeshFace> faces, string hash)
    {
        var used = faces.SelectMany(f => new[] { f.A.Position, f.B.Position, f.C.Position }).Distinct().ToArray();
        if (used.Length == 0) throw new InvalidDataException("Aucune face dans le modèle.");
        var min = positions[used[0]];
        var max = min;
        foreach (var i in used)
        {
            min = Vector3.Min(min, positions[i]);
            max = Vector3.Max(max, positions[i]);
        }
        var center = (min + max) / 2;
        var radius = (max - min).Length() / 2;
        if (!(radius > 1e-12f)) throw new InvalidDataException("Maillage de dimension nulle.");
        var normalized = positions.Select(p => (p - center) / radius).ToArray();
        var triangles = faces.Where(f => Vector3.Cross(normalized[f.B.Position] - normalized[f.A.Position],
            normalized[f.C.Position] - normalized[f.A.Position]).LengthSquared() > 1e-18f).ToArray();
        if (triangles.Length == 0) throw new InvalidDataException("Aucune face de surface non nulle.");
        return new(normalized, uv, triangles, IdentifyIslands(triangles), hash)
        {
            ModelSpace = new(center, radius)
        };
    }

    internal static int[] IdentifyIslands(MeshFace[] faces)
    {
        var parents = Enumerable.Range(0, faces.Length).ToArray();
        var ranks = new byte[faces.Length];
        var edges = new Dictionary<(MeshCorner, MeshCorner), int>();
        for (var i = 0; i < faces.Length; i++)
        {
            var face = faces[i];
            if (!face.ActiveUv) continue;
            Join(face.A, face.B, i);
            Join(face.B, face.C, i);
            Join(face.C, face.A, i);
        }
        var labels = new Dictionary<int, int>();
        var islands = new int[faces.Length];
        for (var i = 0; i < faces.Length; i++)
        {
            if (!faces[i].ActiveUv) { islands[i] = -1; continue; }
            var root = Find(i);
            if (!labels.TryGetValue(root, out var label)) labels.Add(root, label = labels.Count);
            islands[i] = label;
        }
        return islands;

        int Find(int id)
        {
            while (parents[id] != id)
            {
                parents[id] = parents[parents[id]];
                id = parents[id];
            }
            return id;
        }
        void Join(MeshCorner a, MeshCorner b, int face)
        {
            a = new(a.Position, a.Uv);
            b = new(b.Position, b.Uv);
            var edge = a.Position < b.Position ? (a, b) : (b, a);
            if (edges.TryAdd(edge, face)) return;
            var x = Find(face);
            var y = Find(edges[edge]);
            if (x == y) return;
            if (ranks[x] < ranks[y]) (x, y) = (y, x);
            parents[y] = x;
            if (ranks[x] == ranks[y]) ranks[x]++;
        }
    }

    internal static float Number(string value)
    {
        if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            || !float.IsFinite(number) || Math.Abs(number) > 1e9)
            throw new InvalidDataException("Coordonnée invalide.");
        return number;
    }

    internal static int Index(string token, int count)
    {
        if (!int.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var index)
            || index == 0 || index > count || index < -count)
            throw new InvalidDataException("Indice OBJ invalide.");
        return index < 0 ? count + index : index - 1;
    }
}
