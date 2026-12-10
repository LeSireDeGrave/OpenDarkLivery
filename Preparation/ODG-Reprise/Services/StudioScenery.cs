// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record SceneryContact(Vector2 Center, Vector2 Radius, float Ground)
{
    internal float At(Vector3 point)
    {
        var planar = (new Vector2(point.X, point.Z) - Center) / Radius;
        var footprint = 1 - Smooth(.64f, 1.28f, planar.Length());
        var height = 1 - Smooth(.006f, .09f, MathF.Abs(point.Y - Ground));
        return 1 - .63f * footprint * height;

        static float Smooth(float first, float last, float x)
        {
            var t = Math.Clamp((x - first) / (last - first), 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}

#if ODL_STUDIO_3D
internal static class StudioScenery
{
    internal static LiveryObjMesh ClipForSoftware(LiveryObjMesh mesh, LiveryCamera camera)
    {
        if (mesh.SceneryMaterials == null || camera.Orthographic) return mesh;
        var rotation = LiveryPreviewRenderer.Rotation(mesh, camera);
        const float near = .05f;
        var depths = Array.ConvertAll(mesh.Positions, p => camera.Distance + Vector3.Transform(p, rotation).Z - near);
        var points = new List<Vector3>(mesh.Positions);
        var faces = new List<MeshFace>(mesh.Faces.Length);
        var islands = new List<int>(mesh.Faces.Length);
        Span<int> input = stackalloc int[3];
        Span<int> clipped = stackalloc int[4];
        for (var i = 0; i < mesh.Faces.Length; i++)
        {
            var face = mesh.Faces[i];
            if (!mesh.IsScenery(face.Material))
            {
                faces.Add(face);
                islands.Add(mesh.Islands[i]);
                continue;
            }
            input[0] = face.A.Position; input[1] = face.B.Position; input[2] = face.C.Position;
            var old = input[2];
            var length = 0;
            foreach (var vertex in input)
            {
                var (a, b) = (depths[old], depths[vertex]);
                if ((a < 0) != (b < 0) && a != 0 && b != 0)
                {
                    clipped[length++] = points.Count;
                    points.Add(Vector3.Lerp(mesh.Positions[old], mesh.Positions[vertex], a / (a - b)));
                }
                if (b >= 0) clipped[length++] = vertex;
                old = vertex;
            }
            for (var j = 1; j + 1 < length; j++)
            {
                faces.Add(face with { A = new(clipped[0], 0), B = new(clipped[j], 0), C = new(clipped[j + 1], 0) });
                islands.Add(-1);
            }
        }
        return mesh with { Positions = points.ToArray(), Faces = faces.ToArray(), Islands = islands.ToArray() };
    }

    internal static LiveryObjMesh For(LiveryObjMesh vehicle, StudioBackdrop backdrop, StudioModel? imported = null)
    {
        if (backdrop is not (StudioBackdrop.Garage or StudioBackdrop.Outdoor or StudioBackdrop.Circuit or StudioBackdrop.Model))
            return vehicle;

        var points = new List<Vector3>(vehicle.Positions);
        var faces = new List<MeshFace>(vehicle.Faces);
        var materials = new Dictionary<int, ModelMaterial>();
        var ground = vehicle.Positions.Min(p => p.Y) - .014f;
        if (backdrop == StudioBackdrop.Model)
        {
            if (imported == null) throw new InvalidOperationException("Importez un environnement 3D autorisé.");
            var environment = imported.Mesh(imported.UvSets.FirstOrDefault(), null, enablePainting: false);
            RasterMemoryBudget.Ensure(128L * (vehicle.Faces.LongLength + environment.Faces.LongLength));
            var index = points.Count;
            var bottom = environment.Positions.Min(p => p.Y);
            points.AddRange(environment.Positions.Select(p => new Vector3(p.X * 5, (p.Y - bottom) * 5 + ground, p.Z * 5)));
            var translated = new Dictionary<int, int>();
            foreach (var face in environment.Faces)
            {
                if (!translated.TryGetValue(face.Material, out var material))
                {
                    var observed = imported.Material(face.Material);
                    material = Add(observed.Color, observed.Name);
                    translated.Add(face.Material, material);
                }
                Face(face.A.Position + index, face.B.Position + index, face.C.Position + index, material);
            }
        }
        else
        {
            var cement = Add(new(.23f, .25f, .28f, 1), "Sol");
            var blacktop = Add(new(.11f, .12f, .13f, 1), "Asphalte");
            var grass = Add(new(.13f, .22f, .10f, 1), "Talus");
            var white = Add(new(.85f, .86f, .84f, 1), "Marquage");
            var red = Add(new(.67f, .055f, .033f, 1), "Vibreur");
            var steel = Add(new(.32f, .35f, .41f, 1), "Parois");
            if (backdrop == StudioBackdrop.Garage)
            {
                Floor(-4, 4, -4, 4, ground, cement);
                Quad(new(-4, ground, 4), new(4, ground, 4), new(4, ground + 2.4f, 4), new(-4, ground + 2.4f, 4), steel);
                Quad(new(-4, ground, -4), new(-4, ground, 4), new(-4, ground + 2.4f, 4), new(-4, ground + 2.4f, -4), steel);
                Quad(new(4, ground, 4), new(4, ground, -4), new(4, ground + 2.4f, -4), new(4, ground + 2.4f, 4), steel);
                for (var x = -3; x <= 3; x += 2)
                    Floor(x, x + .036f, -3.4f, 2.5f, ground + .002f, white);
            }
            else
            {
                Floor(-8, 8, -8, 8, ground - .006f, grass);
                Floor(-2.2f, 2.2f, -8, 8, ground, blacktop);
                Floor(-2, -1.96f, -8, 8, ground + .003f, white);
                Floor(1.96f, 2, -8, 8, ground + .003f, white);
                if (backdrop == StudioBackdrop.Circuit)
                {
                    for (var i = -16; i < 16; i++)
                    {
                        Floor(-2.4f, -2.0f, i * .5f, (i + 1) * .5f, ground + .01f, i % 2 == 0 ? white : red);
                        Floor(2.0f, 2.4f, i * .5f, (i + 1) * .5f, ground + .01f, i % 2 == 0 ? white : red);
                    }
                    for (var x = -4; x <= 4; x += 8)
                        Quad(new(x, ground, -8), new(x, ground, 8), new(x, ground + .32f, 8), new(x, ground + .32f, -8), steel);
                }
            }
        }
        var islands = new int[faces.Count];
        Array.Fill(islands, -1);
        vehicle.Islands.CopyTo(islands, 0);
        var low = new Vector2(vehicle.Positions.Min(p => p.X), vehicle.Positions.Min(p => p.Z));
        var high = new Vector2(vehicle.Positions.Max(p => p.X), vehicle.Positions.Max(p => p.Z));
        var contact = new SceneryContact((low + high) / 2, Vector2.Max((high - low) * .55f, new Vector2(.001f)), ground);
        return vehicle with { Positions = points.ToArray(), Faces = faces.ToArray(), Islands = islands,
            SceneryMaterials = materials, ContactShadow = contact };

        int Add(Vector4 color, string name)
        {
            var id = -2 - materials.Count;
            materials.Add(id, new(name, color with { W = 1 }, .05f, .83f, "OPAQUE", .5f, null));
            return id;
        }

        void Face(int a, int b, int c, int material) =>
            faces.Add(new(new(a, 0), new(b, 0), new(c, 0), "Décor 3D", material, false));

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int material)
        {
            var start = points.Count;
            points.Add(a); points.Add(b); points.Add(c); points.Add(d);
            Face(start, start + 1, start + 2, material);
            Face(start, start + 2, start + 3, material);
        }

        void Floor(float left, float right, float near, float far, float y, int material)
        {
            for (var z = near; z < far; z += .5f)
            for (var x = left; x < right; x += .5f)
            {
                var endX = Math.Min(x + .5f, right);
                var endZ = Math.Min(z + .5f, far);
                Quad(new(x, y, z), new(endX, y, z), new(endX, y, endZ), new(x, y, endZ), material);
            }
        }
    }
}
#endif
