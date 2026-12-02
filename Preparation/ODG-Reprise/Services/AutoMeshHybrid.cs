// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshHybridReport(string? ModelSha256, AutoMeshDepthCheck[] Views, int ColmapPoints,
    int WireTriangles, int ProtectedVertices, int CloudProposals, int AiProposals, int WireAgreement,
    int RejectedForContinuity, int CloudVertices, int AiVertices, int CloudTriangles, int AiTriangles,
    AutoMeshContinuity Before, AutoMeshContinuity After);
internal sealed record AutoMeshHybridResult(AutoMeshPart[] Parts, IReadOnlyDictionary<string,AutoMeshSurfaceInfo> Provenance, AutoMeshHybridReport Report);

internal static class AutoMeshHybrid
{
    private enum Evidence : byte { None, Cloud, Ai }
    private readonly record struct Link(int A,int B,int C);
    private readonly record struct Shift(float Value,Vector3 Look);
    private readonly record struct Region(AutoMeshDepthField Field,AutoMeshDepthWindow Bounds,float ErrorMetres);
    private sealed record ModelView(AutoMeshDepthFusion.DepthView Raw, AutoMeshDepthField? Global, float GlobalError,
        Region[] Regions)
    {
        internal (float Depth,float Error) Predict(Vector2 pixel,float value)
        {
            double total = 0, inverse = 0, uncertainty = 0;
            foreach (var region in Regions)
            {
                var b = region.Bounds;
                if (!b.Contains(pixel.X,pixel.Y)) continue;
                var estimate = region.Field.Predict(pixel.X,pixel.Y,value);
                if (estimate <= 0) continue;
                var wx = Math.Max(0,1-2*Math.Abs((pixel.X-b.X)/b.Width-.5));
                var wy = Math.Max(0,1-2*Math.Abs((pixel.Y-b.Y)/b.Height-.5));
                var w = wx*wy / Math.Max(.006,region.ErrorMetres);
                total += w;
                inverse += w/estimate;
                uncertainty += w*region.ErrorMetres;
            }
            if (total > .01 && inverse > 0) return ((float)(total/inverse),(float)(uncertainty/total));
            return (Global?.Predict(pixel.X,pixel.Y,value) ?? 0,GlobalError);
        }
    }
    private readonly record struct Part(AutoMeshPart Mesh, AutoMeshSurfaceInfo Info, int[] Map);

    internal static AutoMeshHybridResult Build(AutoMeshFusionResult baseline,DenseFit fit,
        IReadOnlyList<DenseCapture> captures,IReadOnlyDictionary<string,DenseCamera> cameras,
        AutoMeshDepthInference? inference,string? stereo,string? cloudPath,AutoMeshPart? wire, CancellationToken token)
    {
        var training = captures.Where(c => !c.Holdout && cameras.ContainsKey(c.Name))
            .ToDictionary(c => c.Name,StringComparer.OrdinalIgnoreCase);
        var inputs = inference?.Views.Where(v => training.ContainsKey(v.Name)).ToArray() ?? [];
        string MapPath(AutoMeshDepthInput v) => Path.Combine(inference!.Directory,$"map-{v.Id}.bin");
        using var budget = RasterMemoryBudget.Reserve(inputs.Sum(v => new FileInfo(MapPath(v)).Length));
        var calibrated = new List<ModelView>();
        var diagnostics = new List<AutoMeshDepthCheck>();
        foreach (var input in inputs)
        {
            token.ThrowIfCancellationRequested();
            var camera = cameras[input.Name];
            var map = AutoMeshDepthFusion.Read(MapPath(input),camera,fit.Frame);
            var reference = stereo == null ? null : Path.Combine(stereo,input.Name + ".png.geometric.bin");
            var known = reference != null && File.Exists(reference) ? AutoMeshDepthFusion.Read(reference,camera,fit.Frame) : null;
            var (field,report) = AutoMeshDepthCalibration.Fit(map,known,training[input.Name],fit,token);
            var regions = new List<Region>();
            var tested = 0;
            if (field == null && report.TrainingAnchors >= 160)
            {
                var tile = Math.Max(64,Math.Min(camera.Width,camera.Height)/6);
                for (var y = 0; y < camera.Height; y += tile)
                for (var x = 0; x < camera.Width; x += tile)
                {
                    var left = Math.Max(0,x-tile/2);
                    var top = Math.Max(0,y-tile/2);
                    var bounds = new AutoMeshDepthWindow(left,top,Math.Min(camera.Width,x+tile+tile/2)-left,
                        Math.Min(camera.Height,y+tile+tile/2)-top);
                    var (local,check) = AutoMeshDepthCalibration.Fit(map,known,training[input.Name],fit,token,bounds);
                    if (check.ControlAnchors >= 12) tested++;
                    if (local != null) regions.Add(new(local,bounds,(float)Error(check)/1000));
                }
            }
            diagnostics.Add(report with { QualifiedRegions = regions.Count, TestedRegions = tested,
                RegionalP75Mm = regions.Count == 0 ? null : regions.Select(r => r.ErrorMetres*1000d).Order().ElementAt(regions.Count/2) });
            if (field != null || regions.Count > 0)
                calibrated.Add(new(map,field,field == null ? 0 : (float)Error(report)/1000,regions.ToArray()));
        }
        var cloud = cloudPath != null ? new Cloud(AutoMeshPly.Read(cloudPath,token),fit.Frame) : null;
        var wireIndex = wire != null && wire.Indices.Length > 0 ? new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(wire)) : null;
        var measured = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(fit.Surface));
        var points = new List<Vector3>();
        var lookup = new Dictionary<Vector3,int>();
        var parts = baseline.Parts.Select(mesh => new Part(mesh,baseline.Report.Surfaces[mesh.Name],mesh.Points.Select(Index).ToArray())).ToArray();
        var locked = new bool[points.Count];
        var normals = new Vector3[points.Count];
        var faces = new List<Link>();
        foreach (var part in parts)
        {
            for (var i = 0; i < part.Mesh.Indices.Length; i++)
            {
                var vertex = part.Mesh.Indices[i];
                var slot = part.Map[vertex];
                if (!Approximate(part.Info)) locked[slot] = true;
                else normals[slot] += part.Mesh.Normals[vertex];
            }
            if (!Approximate(part.Info)) continue;
            for (var i = 0; i < part.Mesh.Indices.Length; i += 3)
                faces.Add(new(part.Map[part.Mesh.Indices[i]],part.Map[part.Mesh.Indices[i+1]],part.Map[part.Mesh.Indices[i+2]]));
        }
        var positions = points.ToArray();
        var shifts = new float[points.Count];
        var evidence = new Evidence[points.Count];
        var cloudProposals = 0;
        var aiProposals = 0;
        var wireAgreement = 0;
        var pitch = (float)baseline.Report.VoxelMetres;
        if (pitch <= 0) pitch = .025f;
        using var visibility = AutoMeshMeasuredVisibility.Raster(fit,training.Values.ToArray(),cameras,token);
        if (calibrated.Count >= 3 || cloud != null)
            Parallel.For(0,points.Count,new ParallelOptions { CancellationToken = token },() => new List<Shift>(calibrated.Count),
                (i,_,votes) =>
                {
                    if (locked[i] || normals[i].LengthSquared() < .001f) return votes;
                    var n = normals[i] = Vector3.Normalize(normals[i]);
                    var p = positions[i];
                    if (measured.Nearest(p, .028f,n,.45f) != null) return votes;
                    var physical = cloud?.Estimate(p,n);
                    var chosen = physical;
                    var kind = Evidence.Cloud;
                    if (physical == null)
                    {
                        votes.Clear();
                        foreach (var view in calibrated)
                            if (Project(view,fit.Frame,p,n) is { } sample) votes.Add(sample);
                        var best = Consensus(votes);
                        if (best.HasValue)
                        {
                            chosen = best.Value * .65f; // shrink extrapolation outside the calibration anchors
                            kind = Evidence.Ai;
                        }
                    }
                    if (chosen is not { } delta || Math.Abs(delta) < .004f) return votes;
                    var suggested = p + n*delta;
                    if (measured.Nearest(suggested, .020f,n,.25f) != null
                        || visibility.Conflicts(suggested,n,pitch,protectPaint:true)) return votes;
                    if (wireIndex?.Nearest(suggested,.012f,n,.7f) is { } boundary
                        && Math.Abs(Vector3.Dot(n,boundary.Point-p)-delta) < .012f)
                    {
                        if (kind == Evidence.Ai) delta = float.Lerp(delta,Vector3.Dot(n,boundary.Point-p),.22f);
                        Interlocked.Increment(ref wireAgreement);
                    }
                    shifts[i] = delta;
                    evidence[i] = kind;
                    if (kind == Evidence.Cloud) Interlocked.Increment(ref cloudProposals);
                    else Interlocked.Increment(ref aiProposals);
                    return votes;
                },_ => { });
        var moved = (Vector3[])positions.Clone();
        var sums = new float[positions.Length];
        var weights = new int[positions.Length];
        foreach (var t in faces) { Edge(t.A,t.B); Edge(t.B,t.C); Edge(t.C,t.A); }
        for (var i = 0; i < positions.Length; i++)
        {
            if (evidence[i] == Evidence.None || weights[i] < 2) { evidence[i] = Evidence.None; continue; }
            moved[i] += normals[i] * float.Lerp(shifts[i],sums[i]/weights[i],.42f);
        }
        var incidents = new List<int>?[positions.Length];
        var validate = new Queue<int>();
        for (var i = 0; i < faces.Count; i++)
        {
            var t = faces[i];
            (incidents[t.A] ??= []).Add(i); (incidents[t.B] ??= []).Add(i); (incidents[t.C] ??= []).Add(i);
            if (Changed(t)) validate.Enqueue(i);
        }
        var rejected = 0;
        while (validate.TryDequeue(out var i))
        {
            token.ThrowIfCancellationRequested();
            var t = faces[i];
            if (!Changed(t)) continue;
            var before = Vector3.Cross(positions[t.B]-positions[t.A],positions[t.C]-positions[t.A]);
            var after = Vector3.Cross(moved[t.B]-moved[t.A],moved[t.C]-moved[t.A]);
            if (Vector3.Dot(after,before) > .27f*before.LengthSquared()
                && Ok(t.A,t.B) && Ok(t.B,t.C) && Ok(t.C,t.A)
                && !measured.Crosses(new(moved[t.A],moved[t.B],moved[t.C]))) continue;
            var a = t.A;
            if (Vector3.DistanceSquared(positions[t.B],moved[t.B]) > Vector3.DistanceSquared(positions[a],moved[a])) a = t.B;
            if (Vector3.DistanceSquared(positions[t.C],moved[t.C]) > Vector3.DistanceSquared(positions[a],moved[a])) a = t.C;
            if (evidence[a] == Evidence.None) continue;
            evidence[a] = Evidence.None;
            moved[a] = positions[a];
            rejected++;
            foreach (var f in incidents[a]!) validate.Enqueue(f);
        }
        var corners = new Vector3[positions.Length];
        foreach (var t in faces)
        {
            var n = Vector3.Cross(moved[t.B]-moved[t.A],moved[t.C]-moved[t.A]);
            corners[t.A]+=n; corners[t.B]+=n; corners[t.C]+=n;
        }
        var results = new List<AutoMeshPart>();
        var info = new Dictionary<string,AutoMeshSurfaceInfo>(StringComparer.Ordinal);
        var cloudTriangles = 0;
        var aiTriangles = 0;
        foreach (var part in parts)
        {
            if (!Approximate(part.Info) || !part.Map.Any(i => evidence[i] != Evidence.None))
            {
                results.Add(part.Mesh); info.Add(part.Mesh.Name,part.Info); continue;
            }
            var groups = new[] { new List<uint>(),new List<uint>(),new List<uint>() };
            for (var i = 0; i < part.Mesh.Indices.Length; i += 3)
            {
                var (a,b,c) = (part.Mesh.Indices[i],part.Mesh.Indices[i+1],part.Mesh.Indices[i+2]);
                var how = Math.Max((int)evidence[part.Map[a]],Math.Max((int)evidence[part.Map[b]],(int)evidence[part.Map[c]]));
                groups[how].Add(a); groups[how].Add(b); groups[how].Add(c);
            }
            var vertices = part.Map.Select(i => moved[i]).ToArray();
            var oriented = part.Map.Select((i,j) => evidence[i] != Evidence.None && corners[i].LengthSquared() > 0
                ? Vector3.Normalize(corners[i]) : part.Mesh.Normals[j]).ToArray();
            for (var k = 0; k < groups.Length; k++)
            {
                if (groups[k].Count == 0) continue;
                var source = k == (int)Evidence.Ai ? AutoMeshEvidence.EstimatedAi : k == (int)Evidence.Cloud
                    ? AutoMeshEvidence.ColmapComplement : part.Info.Evidence;
                var method = source == AutoMeshEvidence.EstimatedAi ? "Profondeurs IA concordantes"
                    : source == AutoMeshEvidence.ColmapComplement ? "Nuage COLMAP local" : part.Info.Indicator;
                var name = k == 0 ? part.Mesh.Name : part.Mesh.Name + " · " + method;
                results.Add(part.Mesh with { Name = name, Points = vertices, Normals = oriented, Indices = groups[k].ToArray() });
                info.Add(name,part.Info with { Evidence = source, Indicator = method, VerifiedUv = false, VerifiedMaterial = false });
                if (k == (int)Evidence.Ai) aiTriangles += groups[k].Count / 3;
                else if (k == (int)Evidence.Cloud) cloudTriangles += groups[k].Count / 3;
            }
        }
        return new(results.ToArray(),info,new(inference?.ModelSha256,diagnostics.ToArray(),cloud?.Count ?? 0,wire?.Indices.Length/3 ?? 0,
            locked.Count(p => p),cloudProposals,aiProposals,wireAgreement,rejected,evidence.Count(e => e == Evidence.Cloud),
            evidence.Count(e => e == Evidence.Ai),cloudTriangles,aiTriangles,baseline.Report.FusedContinuity,
            AutoMeshFusion.Continuity(results)));

        int Index(Vector3 p)
        {
            if (lookup.TryGetValue(p,out var index)) return index;
            lookup.Add(p,index = points.Count); points.Add(p); return index;
        }
        void Edge(int a,int b)
        {
            if (evidence[a] == Evidence.None || evidence[b] == Evidence.None || Math.Abs(shifts[a]-shifts[b]) > .024f) return;
            sums[a]+=shifts[b]; sums[b]+=shifts[a]; weights[a]++; weights[b]++;
        }
        bool Changed(Link t) => evidence[t.A] != Evidence.None || evidence[t.B] != Evidence.None || evidence[t.C] != Evidence.None;
        bool Ok(int a,int b) => Vector3.Distance(moved[a],moved[b]) <= 1.28f*Vector3.Distance(positions[a],positions[b]) + .002f;
    }

    private static bool Approximate(AutoMeshSurfaceInfo info) => !info.VerifiedUv && info.Evidence == AutoMeshEvidence.ApproximateEnvelope;

    private static Shift? Project(ModelView view,DenseFrame frame,Vector3 p,Vector3 normal)
    {
        var camera = view.Raw.Camera;
        var eye = view.Raw.Center;
        var direction = Vector3.Normalize(eye-p);
        var facing = Vector3.Dot(direction,normal);
        if (facing < .62f) return null;
        var world = frame.Source(p);
        if (camera.Project(world) is not { } pixel) return null;
        var sample = view.Raw.Depth(pixel.X,pixel.Y,float.PositiveInfinity);
        if (!(sample > 0)) return null;
        var (estimated,error) = view.Predict(pixel,sample);
        var z = (Vector3.Transform(world,camera.Rotation)+camera.Translation).Z;
        var slope = Vector3.Transform(frame.Source(p+normal)-world,camera.Rotation).Z;
        if (!(estimated > 0) || Math.Abs(slope*frame.Scale) < .52f) return null;
        var shift = (estimated-z)/slope;
        return shift is >= -.088f and <= .012f && Math.Abs(shift) <= Math.Max(.04f,error) ? new(shift,direction) : null;
    }

    private static double Error(AutoMeshDepthCheck check) => check.Residuals.Single(r => r.Method == check.Decision).P75Mm;

    private static float? Consensus(List<Shift> source)
    {
        if (source.Count < 3) return null;
        source.Sort((a,b) => a.Value.CompareTo(b.Value));
        var best = 0;
        var selected = 0f;
        for (var a = 0; a+2 < source.Count; a++)
        {
            var b = a+1;
            while (b < source.Count && source[b].Value-source[a].Value < .022f) b++;
            if (b-a <= best || b-a < 3) continue;
            if (!HasAngularCoverage(source,a,b)) continue;
            best = b-a;
            selected = source[a+(b-a)/2].Value;
        }
        return best >= 3 && best*2 >= source.Count ? selected : null;
    }

    private static bool HasAngularCoverage(List<Shift> source,int first,int end)
    {
        for (var a = first; a < end-2; a++)
        for (var b = a+1; b < end-1; b++)
        {
            var ab = Vector3.Dot(source[a].Look,source[b].Look);
            if (ab >= .995f) continue;
            for (var c = b+1; c < end; c++)
            {
                var ac = Vector3.Dot(source[a].Look,source[c].Look);
                var bc = Vector3.Dot(source[b].Look,source[c].Look);
                if (ac < .995f && bc < .995f && Math.Min(ab,Math.Min(ac,bc)) < .96f) return true;
            }
        }
        return false;
    }

    private sealed class Cloud
    {
        private readonly record struct Sample(Vector3 Position,Vector3 Normal);
        private const float Step = .03f;
        private readonly Dictionary<(int,int,int),List<Sample>> _tiles = [];
        internal int Count { get; }
        internal Cloud(AutoMeshPlyData source,DenseFrame frame)
        {
            Count = source.Positions.Length;
            for (var i = 0; i < Count; i++)
            {
                var p = frame.Convert(source.Positions[i]);
                var world = source.Normals[i];
                if (!float.IsFinite(world.LengthSquared()) || world.LengthSquared() < .01f) continue;
                var n = Vector3.Normalize(new(Vector3.Dot(frame.Lateral,world),Vector3.Dot(frame.Up,world),Vector3.Dot(frame.Front,world)));
                var key = Key(p);
                if (!_tiles.TryGetValue(key,out var bucket)) _tiles.Add(key,bucket = []);
                bucket.Add(new(p,n));
            }
        }
        internal float? Estimate(Vector3 p,Vector3 normal)
        {
            var (a,b,c) = Key(p);
            var shifts = new List<float>();
            for (var x = a-3; x <= a+3; x++)
            for (var y = b-3; y <= b+3; y++)
            for (var z = c-3; z <= c+3; z++)
            {
                if (!_tiles.TryGetValue((x,y,z),out var values)) continue;
                foreach (var v in values)
                {
                    if (Vector3.Dot(v.Normal,normal) < .72f) continue;
                    var offset = v.Position-p;
                    var d = Vector3.Dot(offset,normal);
                    if (d is < -.075f or > .010f || (offset-d*normal).LengthSquared() > .00029f) continue;
                    shifts.Add(d);
                }
            }
            if (shifts.Count < 6) return null;
            shifts.Sort();
            if (shifts[3*shifts.Count/4]-shifts[shifts.Count/4] > .014f) return null;
            return shifts[shifts.Count/2];
        }
        private static (int,int,int) Key(Vector3 p) => ((int)MathF.Floor(p.X/Step),(int)MathF.Floor(p.Y/Step),(int)MathF.Floor(p.Z/Step));
    }
}
