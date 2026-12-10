// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace OpenDarkLivery.Candidate.Services;

internal enum LibreCorsaView { Top, Left, Right, Rear, Front }

internal readonly record struct LibreCorsaProjection(Vector3 Position, Vector3 Normal)
{
    internal Vector3 Weights
    {
        get
        {
            var n = Normal.LengthSquared() > 0 ? Vector3.Normalize(Normal) : Vector3.UnitY;
            var weights = new Vector3(Fourth(n.X), Fourth(n.Y < 0 ? n.Y * .3f : n.Y), Fourth(n.Z) * Math.Abs(n.Z));
            if (Position.Y > .4f && Position.Z > 1.25f && n.Y > .42f) weights.Y *= 2.6f;
            if (Position.Y > .85f && Position.Z < -1.94f)
            {
                if (Math.Abs(Position.X) >= .86f) weights.X = Math.Max(weights.X, 4);
                else if (n.Z < -.35f) weights.Z = Math.Max(weights.Z, 3.5f);
                else weights.Y = Math.Max(weights.Y, 3.5f);
            }
            return weights / (weights.X + weights.Y + weights.Z);
        }
    }

    internal LibreCorsaView Side => Normal.X < 0 ? LibreCorsaView.Right : LibreCorsaView.Left;
    internal LibreCorsaView End => Normal.Z < 0 ? LibreCorsaView.Rear : LibreCorsaView.Front;
    internal LibreCorsaView Dominant
    {
        get
        {
            var weight = Weights;
            return weight.Y >= weight.X && weight.Y >= weight.Z ? LibreCorsaView.Top
                : weight.X >= weight.Z ? Side : End;
        }
    }

    internal Vector2 Atlas(LibreCorsaView view)
    {
        var x = Math.Clamp((Position.X + 1.01f) / 2.02f, 0, 1);
        var y = Math.Clamp((1.16f - Position.Y) / .96f, 0, 1);
        var z = Math.Clamp((Position.Z + 2.41f) / 5.10f, 0, 1);
        var pixel = view switch
        {
            LibreCorsaView.Top => new Vector2(2 + 2044 * z, 2 + 828 * (1 - x)),
            LibreCorsaView.Left => new Vector2(2 + 2044 * (1 - z), 834 + 444 * y),
            LibreCorsaView.Right => new Vector2(2 + 2044 * z, 1282 + 444 * y),
            LibreCorsaView.Rear => new Vector2(2 + 1020 * (1 - x), 1730 + 316 * y),
            _ => new Vector2(1026 + 1020 * x, 1730 + 316 * y)
        };
        return pixel / LibreCorsaProfile.AtlasSize;
    }

    private static float Fourth(float x) { var square = x * x; return square * square; }
}

internal readonly record struct LibreCorsaFace(Vector3 A, Vector3 B, Vector3 C, Vector3 Na, Vector3 Nb, Vector3 Nc)
{
    internal LibreCorsaProjection At(Vector3 weight, bool frontFacing = true) => new(
        weight.X * A + weight.Y * B + weight.Z * C,
        (frontFacing ? 1 : -1) * (weight.X * Na + weight.Y * Nb + weight.Z * Nc));
}

internal sealed partial class StudioModel
{
    internal bool IsLibreCorsaLmdh => FileSha256 is
        "C755092796B7308F6D6DFD7FF112D985237BAACF45765A7081722E90B596091D"
        or "E85FC8B6D1698F1D7F7E13D483943D5FD877488E36E05052F1F6CF4F3C2213E5";

    internal LiveryObjMesh LibreCorsaMesh()
    {
        if (!IsLibreCorsaLmdh) throw new InvalidDataException("Le modèle doit correspondre au LC-LMDH LibreCorsa reconnu.");
        var mesh = Mesh(0, null);
        var uv = mesh.Uvs.ToList();
        var uvIndices = uv.Select((coordinate, i) => (coordinate, i)).ToDictionary(item => item.coordinate, item => item.i);
        var faces = new MeshFace[mesh.Faces.Length];
        var projection = new LibreCorsaFace?[faces.Length];
        for (var i = 0; i < faces.Length; i++)
        {
            var face = mesh.Faces[i];
            faces[i] = face with { ActiveUv = false };
            if (Material(face.Material).Name is not ("paint_primary" or "paint_accent" or "paint_secondary")) continue;
            var triangle = _triangles[face.SourceTriangle];
            var sample = new LibreCorsaFace(_positions[triangle.A.Position], _positions[triangle.B.Position], _positions[triangle.C.Position],
                Normal(triangle.A.Normal), Normal(triangle.B.Normal), Normal(triangle.C.Normal));
            projection[i] = sample;
            var view = sample.At(new(1f / 3)).Dominant;
            var a = sample.At(Vector3.UnitX).Atlas(view);
            var b = sample.At(Vector3.UnitY).Atlas(view);
            var c = sample.At(Vector3.UnitZ).Atlas(view);
            if (Math.Abs(Cross(a, b, c)) <= 1e-12f) continue;
            faces[i] = face with { A = face.A with { Uv = Index(a) }, B = face.B with { Uv = Index(b) },
                C = face.C with { Uv = Index(c) }, ActiveUv = true };
        }
        return mesh with
        {
            Faces = faces, Uvs = uv.ToArray(), Islands = LiveryObjMesh.IdentifyIslands(faces),
            LibreCorsaFaces = projection,
            Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("librecorsa/lc-lmdh/v1/" + Sha256)))
        };

        int Index(Vector2 value)
        {
            if (uvIndices.TryGetValue(value, out var index)) return index;
            uvIndices.Add(value, index = uv.Count);
            uv.Add(value);
            return index;
        }
    }
}
