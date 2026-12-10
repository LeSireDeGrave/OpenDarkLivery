// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class AutoMeshPanelTopology
{
    // Split the constrained triangulation in UV space. Sharing each edge midpoint
    // between adjacent faces keeps both the wire and the interior conforming.
    internal static AutoMeshRasterWire Refine(AutoMeshRasterWire wire, float pitch, CancellationToken token)
    {
        var points = wire.Vertices.ToList();
        var faces = wire.Faces;
        var threshold = pitch * pitch;
        var existingTriangles = faces.Sum(f => f.Triangles.LongLength / 3);
        var estimatedTriangles = existingTriangles + (long)Math.Ceiling(faces.Sum(f => Area(f.Triangles)) / threshold * 12);
        using var budget = RasterMemoryBudget.Reserve(checked(estimatedTriangles * 160 + points.Count * 32L));
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var midpoints = new Dictionary<(int,int),int>();
            foreach (var face in faces)
            for (var i = 0; i < face.Triangles.Length; i += 3)
            {
                var (a,b,c) = (face.Triangles[i],face.Triangles[i+1],face.Triangles[i+2]);
                Mark(a,b);
                Mark(b,c);
                Mark(c,a);
            }
            if (midpoints.Count == 0) break;
            faces = faces.Select(Subdivide).ToArray();

            void Mark(int a,int b)
            {
                if (Vector2.DistanceSquared(points[a],points[b]) <= threshold) return;
                if (!midpoints.TryAdd(Key(a,b),points.Count)) return;
                points.Add((points[a]+points[b])*.5f);
            }

            AutoMeshWireFace Subdivide(AutoMeshWireFace face)
            {
                token.ThrowIfCancellationRequested();
                var triangles = new List<int>(face.Triangles.Length);
                for (var i = 0; i < face.Triangles.Length; i += 3)
                {
                    var (a,b,c) = (face.Triangles[i],face.Triangles[i+1],face.Triangles[i+2]);
                    var ab = midpoints.GetValueOrDefault(Key(a,b),-1);
                    var bc = midpoints.GetValueOrDefault(Key(b,c),-1);
                    var ca = midpoints.GetValueOrDefault(Key(c,a),-1);
                    var count = (ab >= 0 ? 1 : 0)+(bc >= 0 ? 1 : 0)+(ca >= 0 ? 1 : 0);
                    if (count == 3)
                    {
                        Add(a,ab,ca); Add(ab,b,bc); Add(ca,bc,c); Add(ab,bc,ca);
                    }
                    else if (count == 2)
                    {
                        if (ab < 0) (a,b,c,ab,bc,ca) = (b,c,a,bc,ca,ab);
                        else if (bc < 0) (a,b,c,ab,bc,ca) = (c,a,b,ca,ab,bc);
                        Add(a,ab,c); Add(ab,bc,c); Add(ab,b,bc);
                    }
                    else if (count == 1)
                    {
                        if (bc >= 0) (a,b,c,ab) = (b,c,a,bc);
                        else if (ca >= 0) (a,b,c,ab) = (c,a,b,ca);
                        Add(a,ab,c); Add(ab,b,c);
                    }
                    else Add(a,b,c);
                }
                var boundary = new List<int>(face.Boundary.Length);
                for (var i = 0; i < face.Boundary.Length; i++)
                {
                    var a = face.Boundary[i];
                    boundary.Add(a);
                    if (midpoints.TryGetValue(Key(a,face.Boundary[(i+1)%face.Boundary.Length]),out var m)) boundary.Add(m);
                }
                return face with { Boundary = boundary.ToArray(), Triangles = triangles.ToArray() };

                void Add(int a,int b,int c)
                {
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                }
            }
        }
        return wire with { Vertices = points.ToArray(), Faces = faces };

        static (int,int) Key(int a,int b) => a < b ? (a,b) : (b,a);
        double Area(int[] triangles)
        {
            var area = 0d;
            for (var i = 0; i < triangles.Length; i += 3)
                area += Math.Abs(StudioModel.Cross(points[triangles[i]],points[triangles[i+1]],points[triangles[i+2]]))*.5;
            return area;
        }
    }
}
