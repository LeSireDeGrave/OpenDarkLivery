// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class AutoMeshVisualHull
{
    internal static AutoMeshPart Reconstruct(Vector3 minimum, Vector3 maximum, float spacing, Func<Vector3,bool> inside,
        CancellationToken stop, bool manifoldContour = false, bool refineEdges = false)
    {
        if (!float.IsFinite(minimum.LengthSquared()) || !float.IsFinite(maximum.LengthSquared())
            || minDimension(maximum-minimum) <= 0 || !float.IsFinite(spacing) || spacing <= 0)
            throw new InvalidDataException("Le volume borné ou le pas du maillage multivue est invalide.");
        var span = (maximum-minimum)/spacing;
        var width = checked((int)MathF.Ceiling(span.X)+3);
        var height = checked((int)MathF.Ceiling(span.Y)+3);
        var depth = checked((int)MathF.Ceiling(span.Z)+3);
        var count = checked(width*height*depth);
        using var budget = RasterMemoryBudget.Reserve(checked(count*60L));
        var volume = new bool[count];
        var vertices = new int[count];
        Array.Fill(vertices,-1);
        var positions = new List<Vector3>();
        var indices = new List<uint>();
        var origin = minimum-new Vector3(spacing);
        for (var z=1;z<depth-1;z++)
        {
            stop.ThrowIfCancellationRequested();
            for (var y=1;y<height-1;y++)
            for (var x=1;x<width-1;x++)
                volume[Grid(x,y,z)] = inside(origin + spacing*new Vector3(x,y,z));
        }
        var offsets = new[] { 0,1,width,width+1,width*height,width*height+1,width*(height+1),width*(height+1)+1 };
        var corners = Enumerable.Range(0,8).Select(i => new Vector3(i&1,(i>>1)&1,(i>>2)&1)).ToArray();
        if (manifoldContour) return TetrahedralContour();
        for (var z=0;z<depth-1;z++)
        {
            stop.ThrowIfCancellationRequested();
            for (var y=0;y<height-1;y++)
            for (var x=0;x<width-1;x++)
            {
                var cell = Grid(x,y,z);
                var midpoint = Vector3.Zero;
                var crossings = 0;
                for (var i=0;i<8;i++)
                for (var axis=1;axis<=4;axis*=2)
                {
                    if ((i&axis)!=0 || volume[cell+offsets[i]]==volume[cell+offsets[i|axis]]) continue;
                    midpoint += .5f*(corners[i]+corners[i|axis]);
                    crossings++;
                }
                if (crossings == 0) continue;
                vertices[cell] = positions.Count;
                positions.Add(origin + spacing*(new Vector3(x,y,z)+midpoint/crossings));
                // Dual faces wrap each crossed edge. Their winding points from solid to air.
                if (y>0 && z>0 && volume[cell]!=volume[cell+1])
                    Quad(cell,cell-width,cell-width-width*height,cell-width*height);
                if (x>0 && z>0 && volume[cell]!=volume[cell+width])
                    Quad(cell,cell-width*height,cell-width*height-1,cell-1);
                if (x>0 && y>0 && volume[cell]!=volume[cell+width*height])
                    Quad(cell,cell-1,cell-1-width,cell-width);
            }
        }
        if (indices.Count == 0)
            throw new InvalidDataException("Les silhouettes d’ajustement ne délimitent aucun volume commun. Vérifiez leur échelle et leur alignement.");
        var normals = new Vector3[positions.Count];
        for (var i=0;i<indices.Count;i+=3)
        {
            var a=(int)indices[i];
            var b=(int)indices[i+1];
            var c=(int)indices[i+2];
            var normal=Vector3.Cross(positions[b]-positions[a],positions[c]-positions[a]);
            normals[a]+=normal;
            normals[b]+=normal;
            normals[c]+=normal;
        }
        for (var i=0;i<normals.Length;i++)
            normals[i]=normals[i].LengthSquared()>1e-16f ? Vector3.Normalize(normals[i]) : Vector3.UnitY;
        return new("Enveloppe issue des silhouettes",0,positions.ToArray(),normals,null,indices.ToArray());

        int Grid(int x,int y,int z) => (z*height+y)*width+x;
        static float minDimension(Vector3 size) => Math.Min(size.X,Math.Min(size.Y,size.Z));
        AutoMeshPart TetrahedralContour()
        {
            // Every cube uses the same face diagonals, including across chunk boundaries.
            ReadOnlySpan<int> tetrahedra = [0,1,3,7, 0,1,5,7, 0,2,3,7, 0,2,6,7, 0,4,5,7, 0,4,6,7];
            var intersections = new Dictionary<(int, int), uint>();
            Span<int> solid = stackalloc int[4];
            Span<int> air = stackalloc int[4];
            for (var z = 0; z < depth - 1; z++)
            {
                stop.ThrowIfCancellationRequested();
                for (var y = 0; y < height - 1; y++)
                for (var x = 0; x < width - 1; x++)
                {
                    var cell = Grid(x, y, z);
                    var count = 0;
                    foreach (var offset in offsets) if (volume[cell + offset]) count++;
                    if (count is 0 or 8) continue;
                    var basePoint = new Vector3(x, y, z);
                    for (var i = 0; i < tetrahedra.Length; i += 4)
                    {
                        var n = 0;
                        var m = 0;
                        for (var j = 0; j < 4; j++)
                        {
                            var k = tetrahedra[i + j];
                            if (volume[cell + offsets[k]]) solid[n++] = k;
                            else air[m++] = k;
                        }
                        if (n is 0 or 4) continue;
                        var outside = corners[air[0]] - corners[solid[0]];
                        if (n == 1) Face(Cross(solid[0], air[0]), Cross(solid[0], air[1]), Cross(solid[0], air[2]), outside);
                        else if (n == 3) Face(Cross(solid[0], air[0]), Cross(solid[1], air[0]), Cross(solid[2], air[0]), outside);
                        else
                        {
                            var a = Cross(solid[0], air[0]); var b = Cross(solid[0], air[1]);
                            var c = Cross(solid[1], air[1]); var d = Cross(solid[1], air[0]);
                            Face(a, b, c, outside); Face(a, c, d, outside);
                        }
                    }

                    uint Cross(int a, int b)
                    {
                        var first = cell + offsets[a];
                        var second = cell + offsets[b];
                        var key = first < second ? (first, second) : (second, first);
                        if (intersections.TryGetValue(key, out var index)) return index;
                        index = (uint)positions.Count;
                        intersections.Add(key, index);
                        if (!refineEdges)
                        {
                            positions.Add(origin + spacing * (basePoint + (corners[a] + corners[b]) * .5f));
                            return index;
                        }
                        var from = origin + spacing * (basePoint + corners[a]);
                        var to = origin + spacing * (basePoint + corners[b]);
                        for (var step = 0; step < 5; step++)
                        {
                            var mid = (from + to) / 2;
                            if (inside(mid)) from = mid;
                            else to = mid;
                        }
                        positions.Add((from + to) / 2);
                        return index;
                    }
                }
            }
            if (indices.Count == 0) throw new InvalidDataException("Les silhouettes d’ajustement ne délimitent aucun volume commun.");
            var smooth = positions.ToArray();
            var neighbours = new Vector3[smooth.Length];
            var incidence = new int[smooth.Length];
            for (var i = 0; i < indices.Count; i += 3)
            {
                var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
                neighbours[a] += smooth[b] + smooth[c]; incidence[a] += 2;
                neighbours[b] += smooth[a] + smooth[c]; incidence[b] += 2;
                neighbours[c] += smooth[a] + smooth[b]; incidence[c] += 2;
            }
            for (var i = 0; i < smooth.Length; i++)
            {
                if (incidence[i] == 0) continue;
                var movement = .36f * (neighbours[i] / incidence[i] - smooth[i]);
                var length = movement.Length();
                if (length > spacing * .14f) movement *= spacing * .14f / length;
                smooth[i] += movement;
            }
            var normals = new Vector3[smooth.Length];
            for (var i = 0; i < indices.Count; i += 3)
            {
                var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
                var normal = Vector3.Cross(smooth[b] - smooth[a], smooth[c] - smooth[a]);
                normals[a] += normal; normals[b] += normal; normals[c] += normal;
            }
            return new("Enveloppe issue des silhouettes", 0, smooth,
                normals.Select(normal => normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitY).ToArray(),
                null, indices.ToArray());

            void Face(uint a, uint b, uint c, Vector3 outside)
            {
                var normal = Vector3.Cross(positions[(int)b] - positions[(int)a], positions[(int)c] - positions[(int)a]);
                if (Vector3.Dot(normal, outside) < 0) (b, c) = (c, b);
                indices.Add(a); indices.Add(b); indices.Add(c);
            }
        }
        void Quad(int a,int b,int c,int d)
        {
            if (vertices[b]<0 || vertices[c]<0 || vertices[d]<0) return;
            if (!volume[a]) (b,d)=(d,b);
            var (i,j,k,l)=((uint)vertices[a],(uint)vertices[b],(uint)vertices[c],(uint)vertices[d]);
            indices.Add(i); indices.Add(j); indices.Add(k);
            indices.Add(i); indices.Add(k); indices.Add(l);
        }
    }
}
