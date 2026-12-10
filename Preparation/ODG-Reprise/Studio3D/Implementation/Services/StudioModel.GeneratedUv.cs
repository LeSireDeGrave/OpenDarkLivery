// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record GeneratedVehicleAtlas(byte[] Glb, int UvSet, int Faces, int Skipped, int Islands, int Resolution,
    int Coincident, int Separated, int OverlapsExcluded, double UniqueSurfaceCoverage = 0, double CoincidentArea = 0,
    double UniqueArea = 0);

internal sealed partial class StudioModel
{
    internal GeneratedVehicleAtlas GenerateVehicleAtlas(IReadOnlySet<int>? materials, int resolution, VehicleAtlasOptions? options = null)
    {
        var pixelBytes = RasterMemoryBudget.PixelBytes(resolution, resolution);
        using var budget = RasterMemoryBudget.Reserve(checked(pixelBytes * 6 + _triangles.Count * 768L), resolution, resolution);
        if (!IsGltf)
            return VehicleAtlasInput().GenerateVehicleAtlas(materials, resolution, options);

        var selected = Enumerable.Range(0, _triangles.Count)
            .Where(i => materials == null || materials.Contains(_triangles[i].Material)).ToArray();
        if (selected.Length == 0) throw new InvalidDataException("Aucune surface à déplier.");
        var bounds = selected.SelectMany(i => _triangles[i].Corners.Select(c => _positions[c.Position]))
            .Aggregate((Min: new Vector3(float.MaxValue), Max: new Vector3(float.MinValue)),
                (box, p) => (Vector3.Min(box.Min, p), Vector3.Max(box.Max, p)));
        var span = bounds.Max - bounds.Min;
        var weld = Math.Max(span.X, Math.Max(span.Y, span.Z)) * 2e-7;
        if (weld <= 0) throw new InvalidDataException("Le modèle sélectionné n’a pas d’étendue spatiale.");
        var vertices = new Dictionary<(string Object, Vector3 Position), int>();
        var seen = new Dictionary<(string Object, int Material, int A, int B, int C), int>();
        var coincidentFaces = new Dictionary<int, int>();
        var positions = new List<float>();
        var indices = new List<int>();
        var faces = new List<PanelFitFace>();
        var coincident = 0;
        double coincidentArea = 0, uniqueArea = 0;
        foreach (var index in selected)
        {
            var face = _triangles[index];
            var a = _positions[face.A.Position];
            var b = _positions[face.B.Position];
            var c = _positions[face.C.Position];
            var cross = Vector3.Cross(b - a, c - a);
            if (cross.LengthSquared() <= 0) continue;
            var ia = Vertex(face.Object, a);
            var ib = Vertex(face.Object, b);
            var ic = Vertex(face.Object, c);
            var area = cross.Length() / 2;
            if (ia == ib || ib == ic || ic == ia) { uniqueArea += area; continue; }
            var low = Math.Min(ia, Math.Min(ib, ic));
            var high = Math.Max(ia, Math.Max(ib, ic));
            var key = (face.Object, face.Material, low, ia + ib + ic - low - high, high);
            if (!seen.TryAdd(key, index))
            {
                coincident++;
                coincidentArea += area;
                coincidentFaces.Add(index, seen[key]);
                continue;
            }
            indices.Add(ia);
            indices.Add(ib);
            indices.Add(ic);
            uniqueArea += area;
            faces.Add(new(index, ia, ib, ic, face.Object, face.Material, (a + b + c) / 3, cross / (2 * area), area,
                NamedAtlasRegion(face)));
        }
        if (faces.Count == 0) throw new InvalidDataException("Les surfaces sélectionnées sont dégénérées.");
        var pixels = new float[checked(indices.Count * 2)];
        var charts = new int[indices.Count];
        var extent = new float[3];
        var nativePositions = positions.ToArray();
        var nativeIndices = indices.ToArray();
        var settings = options ?? new();
        if (settings.Edits is { Count: > 0 } edits)
            settings = settings with { Edits = edits.Select(edit =>
                edit with { SourceFace = coincidentFaces.GetValueOrDefault(edit.SourceFace, edit.SourceFace) }).ToArray() };
        var plan = VehicleAtlasPanels.Plan(faces, bounds.Min, bounds.Max, settings);
        var nativePanels = plan.PackGroups;
        var lastPanel = nativePanels.Max() + 1;
        var mapped = MapCharts();
        var conflicts = Conflicts(mapped);
        var separated = conflicts.Count;
        if (separated > 0)
        {
            foreach (var face in conflicts) nativePanels[face] = checked(lastPanel + face);
            mapped = MapCharts();
            conflicts = Conflicts(mapped);
            foreach (var face in conflicts) mapped.Remove(face);
        }
        var coordinates = new Dictionary<int, AdaptedUvTriangle>();
        var regions = new Dictionary<int, VehicleAtlasPanel>();
        foreach (var chart in mapped.GroupBy(pair => pair.Value.Island))
        {
            var region = chart.GroupBy(pair => plan.Panels[pair.Key]).MaxBy(group => group.Sum(pair => faces[pair.Key].Area))!.Key;
            foreach (var (index, uv) in chart)
            {
                coordinates.Add(faces[index].Source, uv);
                var panel = plan.Panels[index];
                regions.Add(faces[index].Source, panel.Evidence == PanelEvidence.Estimated ? region : panel);
            }
        }
        var hiddenDuplicates = coincidentFaces.Where(pair => coordinates.ContainsKey(pair.Value)).Select(pair => pair.Key).ToHashSet();
        var (bytes, set) = ExportAdaptedUv(UvSets.FirstOrDefault(), coordinates, allowMissingOriginal: true,
            generatedRegions: regions, hiddenDuplicates: hiddenDuplicates);
        return new(bytes, set, mapped.Count, selected.Length - mapped.Count, mapped.Values.Select(face => face.Island).Distinct().Count(),
            resolution, coincident, separated, conflicts.Count, mapped.Keys.Sum(i => (double)faces[i].Area) / uniqueArea,
            coincidentArea, uniqueArea);

        Dictionary<int, AdaptedUvTriangle> MapCharts()
        {
            int status;
            try
            {
                status = XatlasNative.Generate(nativePositions, vertices.Count, nativeIndices, nativeIndices.Length,
                    nativePanels, resolution, pixels, charts, extent);
            }
            catch (DllNotFoundException error)
            {
                throw new InvalidOperationException("Le module natif xatlas est absent de cette installation d’ODL.", error);
            }
            if (status != 0 || !float.IsFinite(extent[0]) || extent[0] <= 0)
                throw new InvalidDataException($"xatlas n’a pas pu générer un atlas unique (code {status}).");
            var offset = new Vector2((extent[0] - extent[1]) / 2, (extent[0] - extent[2]) / 2);
            var result = new Dictionary<int, AdaptedUvTriangle>();
            for (var i = 0; i < faces.Count; i++)
            {
                var corner = 3 * i;
                if (charts[corner] < 0 || charts[corner] != charts[corner + 1] || charts[corner] != charts[corner + 2]) continue;
                var a = Uv(corner);
                var b = Uv(corner + 1);
                var c = Uv(corner + 2);
                if (Cross(a, b, c) > 1e-12f) result.Add(i, new(charts[corner], a, b, c));
            }
            return result;

            Vector2 Uv(int index) => (new Vector2(pixels[2 * index], pixels[2 * index + 1]) + offset) / extent[0];
        }

        List<int> Conflicts(Dictionary<int, AdaptedUvTriangle> map)
        {
            var side = Math.Clamp((int)Math.Sqrt(map.Count), 24, 256);
            var cells = new List<int>?[side * side];
            var examined = new int[faces.Count];
            var result = new List<int>();
            foreach (var (index, uv) in map.OrderByDescending(pair => faces[pair.Key].Area))
            {
                var left = Cell(Math.Min(uv.A.X, Math.Min(uv.B.X, uv.C.X)));
                var right = Cell(Math.Max(uv.A.X, Math.Max(uv.B.X, uv.C.X)));
                var top = Cell(Math.Min(uv.A.Y, Math.Min(uv.B.Y, uv.C.Y)));
                var bottom = Cell(Math.Max(uv.A.Y, Math.Max(uv.B.Y, uv.C.Y)));
                var overlaps = false;
                for (var y = top; y <= bottom && !overlaps; y++)
                for (var x = left; x <= right && !overlaps; x++)
                    if (cells[y * side + x] is { } entries)
                        foreach (var other in entries)
                        {
                            if (examined[other] == index + 1) continue;
                            examined[other] = index + 1;
                            var previous = map[other];
                            if (!StudioModelAtlas.UvOverlap((uv.A, uv.B, uv.C), (previous.A, previous.B, previous.C))) continue;
                            overlaps = true;
                            break;
                        }
                if (overlaps) result.Add(index);
                else
                    for (var y = top; y <= bottom; y++)
                    for (var x = left; x <= right; x++)
                        (cells[y * side + x] ??= []).Add(index);
            }
            return result;

            int Cell(float value) => Math.Clamp((int)(value * side), 0, side - 1);
        }

        int Vertex(string name, Vector3 point)
        {
            var location = point - bounds.Min;
            var key = (name, new Vector3((float)Math.Round(location.X / weld),
                (float)Math.Round(location.Y / weld), (float)Math.Round(location.Z / weld)));
            if (vertices.TryGetValue(key, out var id)) return id;
            vertices.Add(key, id = vertices.Count);
            positions.Add(point.X);
            positions.Add(point.Y);
            positions.Add(point.Z);
            return id;
        }
    }

    internal StudioModel VehicleAtlasInput()
    {
        if (IsGltf) return this;
        const string converted = "modele-source.glb";
        return ReadAdaptation(Export(converted, [])[converted]);
    }

    private string? NamedAtlasRegion(ModelTriangle face)
    {
        var label = (face.Object + " " + face.Group + " " + Material(face.Material).Name).ToLowerInvariant();
        if (label.Contains("endplate") || label.Contains("dérive") || label.Contains("fin_")) return "Dérive";
        if (label.Contains("spoiler") || label.Contains("wing_rear") || label.Contains("rear_wing") || label.Contains("aileron")) return "Aileron";
        if (label.Contains("hood") || label.Contains("bonnet") || label.Contains("capot")) return "Capot";
        if (label.Contains("roof") || label.Contains("pavillon")) return "Pavillon";
        if (label.Contains("doorl") || label.Contains("door_left") || label.Contains("porte gauche")) return "Porte gauche";
        if (label.Contains("doorr") || label.Contains("door_right") || label.Contains("porte droite")) return "Porte droite";
        if (label.Contains("bumper") || label.Contains("pare-choc")) return Axle("Pare-chocs");
        if (label.Contains("fender") || label.Contains("wheelarch")) return Axle("Aile");
        if (label.Contains("splitter")) return "Splitter";
        if (label.Contains("diffuser") || label.Contains("diffuseur")) return "Diffuseur";
        if (label.Contains("side_skirt") || label.Contains("sideskirt")) return "Bas de caisse";
        return null;

        string Axle(string name) => label.Contains("front") || label.Contains("avant") ? name + " avant"
            : label.Contains("rear") || label.Contains("arrière") ? name + " arrière" : name;
    }

    internal byte[] ReviseVehiclePanelName(int set, int id, string name)
    {
        if (_gltf == null || string.IsNullOrWhiteSpace(name) || name.Length > 90 || name.Any(char.IsControl))
            throw new InvalidDataException("Le nom de panneau est invalide.");
        var root = _gltf.DeepClone().AsObject();
        var found = false;
        foreach (var mesh in Array(root, "meshes"))
        foreach (var primitive in Array(mesh, "primitives"))
        {
            if (primitive?["extras"] is not System.Text.Json.Nodes.JsonObject extras
                || I(extras["odlGeneratedUvSet"], -1) != set || I(extras["odlVehiclePanelId"], -1) != id) continue;
            extras["odlGeneratedUvRegion"] = name;
            extras["odlVehiclePanelEvidence"] = PanelEvidence.Confirmed.ToString();
            found = true;
        }
        if (!found) throw new InvalidDataException("Ce panneau ne fait plus partie de l’atlas.");
        const string filename = "panneau-confirme.glb";
        return ExportGltf(filename, [], binary: true, root, _buffers)[filename];
    }
}

internal static partial class XatlasNative
{
    private const string Library = "runtimes/win-x64/native/Studio3D/OdlXatlas.dll";

    [LibraryImport(Library, EntryPoint = "OdlGenerateAtlas")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static partial int Generate([In] float[] positions, int vertexCount, [In] int[] indices, int indexCount,
        [In] int[] panels, int resolution, [Out] float[] uv, [Out] int[] charts, [Out] float[] extent);
}
