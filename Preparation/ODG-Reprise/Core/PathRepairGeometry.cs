// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum RepairClosure { None, Connect, Merge }
public enum RepairAnomalyKind { OpenPath, MicroGap, DuplicateNode, TinySegment, InconsistentTopology }
public sealed record RepairAnomaly(RepairAnomalyKind Kind, int Contour, Point Location, string Description, bool CanCorrect);
public sealed record RepairOptions(double ToleranceMm = .05, RepairClosure Closure = RepairClosure.None, bool RemoveTinySegments = true)
{
    public void Validate()
    {
        if (!double.IsFinite(ToleranceMm) || ToleranceMm < .000001 || ToleranceMm > 1 || !Enum.IsDefined(Closure))
            throw new ContourToolException("La tolérance de réparation doit être comprise entre 0,000001 et 1 mm.");
    }
}
public sealed record RepairResult(IShape Shape, IReadOnlyList<RepairAnomaly> Anomalies, int Corrections, string Message)
{
    public bool CanApply => Corrections > 0;
}

/// <summary>Explicit local corrections. No offsets, symmetry, or automatic closure.</summary>
public static class PathRepairGeometry
{
    public static IReadOnlyList<RepairAnomaly> Analyze(ITypedPathShape source, RepairOptions options)
    {
        options.Validate(); var anomalies = new List<RepairAnomaly>(); var index = 0;
        foreach (var path in ContourGeometry.Contours(source))
        {
            var nodes = path.Nodes;
            if (nodes.Count < 2 || path.Segments.Count != nodes.Count - (path.IsClosed ? 0 : 1))
            { anomalies.Add(new(RepairAnomalyKind.InconsistentTopology, index++, default, "Chaîne de segments incohérente : correction automatique indisponible.", false)); continue; }
            if (!path.IsClosed)
            {
                var distance = nodes[0].Position.DistanceTo(nodes[^1].Position);
                anomalies.Add(new(RepairAnomalyKind.OpenPath, index, nodes[^1].Position,
                    $"Chemin ouvert : extrémités séparées de {distance:0.######} mm. Relier directement ou fusionner si proches.", true));
                if (distance <= options.ToleranceMm)
                    anomalies.Add(new(RepairAnomalyKind.MicroGap, index, nodes[0].Position,
                        $"Micro-gap de {distance:0.######} mm : fusion possible dans la tolérance.", nodes.Count > 2));
            }
            for (var i = 0; i < path.Segments.Count; i++)
            {
                var next = (i + 1) % nodes.Count;
                if (path.Segments[i].StartNodeId != nodes[i].Id || path.Segments[i].EndNodeId != nodes[next].Id)
                { anomalies.Add(new(RepairAnomalyKind.InconsistentTopology,index,nodes[i].Position,"Ordre des segments incohérent.",false)); continue; }
                var length = LengthUpperBound(nodes[i].Position, nodes[next].Position, path.Segments[i]);
                var duplicate = nodes[i].Position.Equals(nodes[next].Position);
                if (duplicate) anomalies.Add(new(RepairAnomalyKind.DuplicateNode,index,nodes[next].Position,
                    "Nœuds consécutifs superposés." + (length > options.ToleranceMm ? " La courbe forme une boucle : elle sera conservée." : " Fusion proposée."), length <= options.ToleranceMm));
                if (length <= options.ToleranceMm)
                    anomalies.Add(new(RepairAnomalyKind.TinySegment,index,nodes[i].Position,
                        $"Segment quasi nul (longueur majorée par {length:0.######} mm) : supprimer et fusionner ses nœuds.", nodes.Count > (path.IsClosed ? 3 : 2)));
            }
            // Non-consecutive coincident nodes are diagnosed, but never collapsed
            // across a non-zero chain (which could destroy an entire loop).
            foreach (var group in nodes.Select((n,i)=>(Node:n,Index:i)).GroupBy(n=>n.Node.Position).Where(g=>g.Count()>1))
            {
                var positions = group.Select(n=>n.Index).ToArray();
                if (positions.Zip(positions.Skip(1)).Any(p=>p.Second-p.First>1 && !(p.First==0 && p.Second==nodes.Count-1)))
                    anomalies.Add(new(RepairAnomalyKind.DuplicateNode,index,group.Key,"Nœuds non consécutifs superposés : vérifier la boucle manuellement.",false));
            }
            index++;
        }
        return anomalies;
    }

    public static RepairResult Calculate(ITypedPathShape source, RepairOptions options)
    {
        var anomalies = Analyze(source, options);
        if (anomalies.Any(a=>a.Kind==RepairAnomalyKind.InconsistentTopology))
            throw new ContourToolException("La topologie est incohérente. Une reconstruction manuelle est nécessaire.");
        var copies = new List<ITypedPathShape>(); var corrected = 0;
        foreach (var path in ContourGeometry.Contours(source))
        {
            var nodes = path.Nodes.Select(n => new PathNode(n.Position,n.Id,n.CornerRadius,n.CornerProfile,n.NodeType)).ToList();
            var segments = path.Segments.ToList(); var closed = path.IsClosed;
            if (options.RemoveTinySegments)
            {
                for (var i = segments.Count - 1; i >= 0; i--)
                {
                    var next = (i + 1) % nodes.Count;
                    if (LengthUpperBound(nodes[i].Position,nodes[next].Position,segments[i]) > options.ToleranceMm) continue;
                    if (nodes.Count <= (closed ? 3 : 2)) continue;
                    if (nodes[i].CornerRadius > 0 || nodes[next].CornerRadius > 0) continue;
                    if (next == 0)
                    {
                        var removed = nodes[^1]; var target = nodes[0];
                        segments[i - 1] = EndAt(segments[i - 1],target.Id,Delta(removed.Position,target.Position));
                        segments.RemoveAt(i); nodes.RemoveAt(nodes.Count-1);
                    }
                    else
                    {
                        var removed = nodes[next]; var target = nodes[i];
                        if (next < segments.Count) segments[next] = StartAt(segments[next],target.Id,Delta(removed.Position,target.Position));
                        segments.RemoveAt(i); nodes.RemoveAt(next);
                    }
                    corrected++;
                }
            }
            if (!closed && options.Closure != RepairClosure.None)
            {
                if (options.Closure == RepairClosure.Merge)
                {
                    if (nodes[^1].Position.DistanceTo(nodes[0].Position) > options.ToleranceMm)
                        throw new ContourToolException("Les extrémités sont au-delà de la tolérance. Choisissez Relier directement ou ajustez la tolérance.");
                    if (nodes.Count < 3 || nodes[0].CornerRadius > 0 || nodes[^1].CornerRadius > 0)
                        throw new ContourToolException("Ces extrémités ne peuvent pas être fusionnées sans perdre la géométrie.");
                    segments[^1] = EndAt(segments[^1],nodes[0].Id,Delta(nodes[^1].Position,nodes[0].Position));
                    nodes.RemoveAt(nodes.Count-1);
                }
                else
                {
                    if (nodes[^1].Position.Equals(nodes[0].Position))
                        throw new ContourToolException("Les extrémités sont superposées. Choisissez Fusionner les extrémités.");
                    segments.Add(new PathLineSegment(Guid.NewGuid(),nodes[^1].Id,nodes[0].Id));
                }
                closed = true; corrected++;
                if (nodes.Count < 3 && segments.All(s => s is PathLineSegment))
                    throw new ContourToolException("La fermeture produirait un contour linéaire dégénéré. Ajoutez un nœud ou une courbe avant de fermer.");
            }
            copies.Add(new PathShape(nodes,segments,closed,path.Stroke.Clone()));
        }
        IShape result = source is CompoundPathShape ? new CompoundPathShape(copies) : (IShape)copies[0];
        ContourGeometry.CopyStyle((IShape)source,result);
        var summary = anomalies.Count == 0 ? "Aucune anomalie détectée dans les contrôles disponibles."
            : string.Join(" · ",anomalies.GroupBy(a=>a.Kind).Select(g=>$"{g.Count()} {Label(g.Key)}"));
        return new(result,anomalies,corrected,summary + (corrected > 0 ? $" — {corrected} correction(s) proposées. Appliquer pour valider."
            : " — Aucune correction sélectionnée ou applicable. La source reste intacte."));
    }
    public static string Label(RepairAnomalyKind kind) => kind switch
    {
        RepairAnomalyKind.OpenPath => "chemin(s) ouvert(s)", RepairAnomalyKind.MicroGap => "micro-gap(s)",
        RepairAnomalyKind.DuplicateNode => "nœud(s) dupliqué(s)", RepairAnomalyKind.TinySegment => "micro-segment(s)", _ => "incohérence(s)"
    };
    internal static double LengthUpperBound(Point a, Point b, IPathSegment segment) => segment is PathCubicBezierSegment c
        ? a.DistanceTo(c.Control1)+c.Control1.DistanceTo(c.Control2)+c.Control2.DistanceTo(b) : a.DistanceTo(b);
    private static Point Delta(Point a, Point b) => new(b.X-a.X,b.Y-a.Y);
    private static Point Add(Point a, Point b) => new(a.X+b.X,a.Y+b.Y);
    private static IPathSegment StartAt(IPathSegment s, Guid id, Point delta) => s is PathCubicBezierSegment c
        ? c with { StartNodeId=id,Control1=Add(c.Control1,delta) } : ((PathLineSegment)s) with { StartNodeId=id };
    private static IPathSegment EndAt(IPathSegment s, Guid id, Point delta) => s is PathCubicBezierSegment c
        ? c with { EndNodeId=id,Control2=Add(c.Control2,delta) } : ((PathLineSegment)s) with { EndNodeId=id };
}
