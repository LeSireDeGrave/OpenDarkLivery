// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace OpenDarkLivery.Candidate.Services;

internal enum VehicleAtlasFront { Automatic, PositiveZ, NegativeZ, PositiveX, NegativeX }

internal sealed record VehiclePanelEdit(int SourceFace, string? Name, Vector3? CutAxis = null, Vector3? CutPoint = null);

internal sealed record VehicleAtlasOptions(VehicleAtlasFront Front = VehicleAtlasFront.Automatic,
    IReadOnlyList<VehiclePanelEdit>? Edits = null);

internal readonly record struct PanelFitFace(int Source, int A, int B, int C, string Object, int Material,
    Vector3 Center, Vector3 Normal, float Area, string? Name);

internal sealed record VehiclePanelPlan(int[] PackGroups, VehicleAtlasPanel[] Panels);

internal static class VehicleAtlasPanels
{
    internal static VehiclePanelPlan Plan(IReadOnlyList<PanelFitFace> faces, Vector3 min, Vector3 max, VehicleAtlasOptions options)
    {
        var span = max - min;
        var front = options.Front switch
        {
            VehicleAtlasFront.PositiveX => Vector3.UnitX,
            VehicleAtlasFront.NegativeX => -Vector3.UnitX,
            VehicleAtlasFront.NegativeZ => -Vector3.UnitZ,
            VehicleAtlasFront.PositiveZ => Vector3.UnitZ,
            _ => span.Z >= span.X ? Vector3.UnitZ : Vector3.UnitX
        };
        var lateral = Vector3.Cross(Vector3.UnitY, front);
        var length = Math.Abs(Vector3.Dot(span, front));
        var width = Math.Abs(Vector3.Dot(span, lateral));
        var center = (max + min) / 2;
        var parent = Enumerable.Range(0, faces.Count).ToArray();
        var ranks = new byte[faces.Count];
        var edges = new Dictionary<(int A, int B), (int First, int Last, int Count)>();
        for (var i = 0; i < faces.Count; i++)
        {
            var face = faces[i];
            Link(face.A, face.B, i);
            Link(face.B, face.C, i);
            Link(face.C, face.A, i);
        }
        foreach (var edge in edges.Values)
        {
            if (edge.Count != 2) continue;
            var a = faces[edge.First];
            var b = faces[edge.Last];
            // A sharp crease belongs to the panel boundary. Smooth transitions keep their connectivity.
            if (a.Material == b.Material && a.Name == b.Name && Vector3.Dot(a.Normal, b.Normal) > .67f)
                Join(edge.First, edge.Last);
        }

        var assemblyArea = faces.Sum(face => (double)face.Area);
        var componentAreas = new Dictionary<int, double>();
        var hints = new string[faces.Count];
        var votes = new Dictionary<(int Root, string Name), double>();
        for (var i = 0; i < faces.Count; i++)
        {
            var face = faces[i];
            var root = Root(i);
            hints[i] = face.Name ?? Estimate(face);
            componentAreas[root] = componentAreas.GetValueOrDefault(root) + face.Area;
            votes[(root, hints[i])] = votes.GetValueOrDefault((root, hints[i])) + face.Area;
        }
        var winners = votes.GroupBy(item => item.Key.Root).ToDictionary(group => group.Key, group => group.MaxBy(item => item.Value));
        var panels = new VehicleAtlasPanel[faces.Count];
        var packs = new int[faces.Count];
        var panelIds = new Dictionary<(string Object, string Name, PanelEvidence Evidence, int Region), VehicleAtlasPanel>();
        var packIds = new Dictionary<(string Object, int Material, string? Name), int>();
        for (var i = 0; i < faces.Count; i++)
        {
            var face = faces[i];
            var root = Root(i);
            var area = componentAreas[root];
            var main = winners[root];
            var cohesive = main.Value >= .72 * area;
            var region = area >= assemblyArea * .001 && cohesive ? root : -1;
            var title = cohesive ? main.Key.Name : hints[i];
            var key = (face.Object, title, face.Name == null ? PanelEvidence.Estimated : PanelEvidence.Named, region);
            if (!panelIds.TryGetValue(key, out var panel))
                panelIds.Add(key, panel = new(panelIds.Count, title, key.Item3));
            panels[i] = panel;
            var packKey = (face.Object, face.Material, face.Name);
            if (!packIds.TryGetValue(packKey, out var pack)) packIds.Add(packKey, pack = packIds.Count);
            packs[i] = pack;
        }

        var bySource = faces.Select((face, i) => (face.Source, i)).ToDictionary(item => item.Source, item => item.i);
        var nextPanel = panelIds.Count;
        var nextPack = packIds.Count;
        foreach (var edit in options.Edits ?? [])
        {
            if (!bySource.TryGetValue(edit.SourceFace, out var seed))
                throw new InvalidDataException("La face choisie pour la correction ne fait pas partie des matériaux à déplier.");
            var selected = panels[seed];
            var region = Enumerable.Range(0, faces.Count).Where(i => panels[i].Id == selected.Id).ToArray();
            var label = string.IsNullOrWhiteSpace(edit.Name) ? selected.Name : edit.Name.Trim();
            if (label.Length > 90 || label.Any(char.IsControl)) throw new InvalidDataException("Nom de panneau invalide.");
            if (edit.CutAxis is not { } axis || edit.CutPoint is not { } point)
            {
                foreach (var i in region) panels[i] = selected with { Name = label, Evidence = PanelEvidence.Confirmed };
                continue;
            }
            var a = region.Where(i => Vector3.Dot(faces[i].Center - point, axis) < 0).ToArray();
            var b = region.Except(a).ToArray();
            if (a.Length == 0 || b.Length == 0)
                throw new InvalidDataException("La couture ne sépare aucune face du panneau sur l’axe choisi.");
            Assign(a, selected.Id, label + " · A");
            Assign(b, nextPanel++, label + " · B");
        }
        return new(packs, panels);

        void Assign(int[] region, int id, string label)
        {
            var groups = new Dictionary<int, int>();
            foreach (var i in region)
            {
                if (!groups.TryGetValue(packs[i], out var pack)) groups.Add(packs[i], pack = nextPack++);
                packs[i] = pack;
                panels[i] = new(id, label, PanelEvidence.Confirmed);
            }
        }

        string Estimate(PanelFitFace face)
        {
            var relative = face.Center - center;
            var f = length > 0 ? .5f + Vector3.Dot(relative, front) / length : .5f;
            var s = width > 0 ? Vector3.Dot(relative, lateral) / width : 0;
            var t = span.Y > 0 ? (face.Center.Y - min.Y) / span.Y : .5f;
            var side = s >= 0 ? "gauche" : "droit";
            var lateralNormal = Math.Abs(Vector3.Dot(face.Normal, lateral));
            var forwardNormal = Math.Abs(Vector3.Dot(face.Normal, front));
            if (f < .22f && t > .8f)
            {
                if (lateralNormal > .7f) return "Dérive";
                if (Math.Abs(face.Normal.Y) > .6f) return "Aileron";
            }
            if (f is < .11f or > .89f && t < .32f && forwardNormal > .52f)
                return f > .5f ? "Pare-chocs avant" : "Pare-chocs arrière";
            if (t < .18f && Math.Abs(face.Normal.Y) > .6f) return "Éléments aérodynamiques bas";
            if (face.Normal.Y > .56f)
            {
                if (t > .68f && f is > .28f and < .75f && Math.Abs(s) < .33f) return "Pavillon";
                if (f > .57f && Math.Abs(s) < .30f) return "Capot";
            }
            if (Math.Abs(s) > .31f && (lateralNormal > .48f || face.Normal.Y > .48f))
            {
                if (f > .66f) return $"Aile avant · {side}";
                if (f < .32f) return $"Aile arrière · {side}";
                return $"Flanc {side}";
            }
            return "Carrosserie";
        }

        void Link(int a, int b, int index)
        {
            var key = (Math.Min(a, b), Math.Max(a, b));
            if (edges.TryGetValue(key, out var edge)) edges[key] = (edge.First, index, edge.Count + 1);
            else edges.Add(key, (index, index, 1));
        }

        int Root(int node)
        {
            while (parent[node] != node)
            {
                parent[node] = parent[parent[node]];
                node = parent[node];
            }
            return node;
        }

        void Join(int a, int b)
        {
            a = Root(a);
            b = Root(b);
            if (a == b) return;
            if (ranks[a] < ranks[b]) (a, b) = (b, a);
            parent[b] = a;
            if (ranks[a] == ranks[b]) ranks[a]++;
        }
    }
}
