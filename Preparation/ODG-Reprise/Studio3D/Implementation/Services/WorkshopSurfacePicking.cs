// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;

namespace OpenDarkLivery.Candidate.Services;

internal readonly record struct WorkshopSurfaceHit(int Face, int Island, int Material, string Object, string Surface,
    Vector3 Barycentric, Vector3 Position, Vector2? Uv);

internal static class WorkshopSurfacePicking
{
    // The visibility buffer narrows the ray to the drawn face, including alpha masking.
    // Keeping the actual intersection independent of rendering also provides UV and seam data.
    internal static WorkshopSurfaceHit? At(LiveryObjMesh mesh, LiveryFrame frame, int x, int y)
    {
        if ((uint)x >= frame.Width || (uint)y >= frame.Height || frame.FaceIndices.Length == 0) return null;
        var index = frame.FaceIndices[y * frame.Width + x];
        if (index < 0) return null;
        var (origin, direction) = Ray(mesh, frame.Camera, frame.Width, frame.Height, x + .5f, y + .5f);
        var face = mesh.Faces[index];
        if (!Intersect(origin, direction, mesh.Positions[face.A.Position], mesh.Positions[face.B.Position],
            mesh.Positions[face.C.Position], out var barycentric, out var distance)) return null;
        return Hit(mesh, index, barycentric, origin + direction * distance);
    }

    internal static (Vector3 Origin, Vector3 Direction) Ray(LiveryObjMesh mesh, LiveryCamera camera, int width, int height,
        float x, float y)
    {
        var focal = LiveryPreviewRenderer.FocalLength(camera, width, height);
        var u = (x - width * (.5f + camera.Pan.X)) / focal;
        var v = (height * (.5f + camera.Pan.Y) - y) / focal;
        var inverse = Quaternion.Inverse(LiveryPreviewRenderer.Rotation(mesh, camera));
        var origin = camera.Orthographic ? new Vector3(u * camera.Distance, v * camera.Distance, -camera.Distance)
            : new Vector3(0, 0, -camera.Distance);
        origin += new Vector3(camera.Translation, 0);
        var direction = camera.Orthographic ? Vector3.UnitZ : new Vector3(u, v, 1);
        return (Vector3.Transform(origin, inverse), Vector3.Transform(direction, inverse));
    }

    internal static WorkshopSurfaceHit Hit(LiveryObjMesh mesh, int index, Vector3 barycentric, Vector3 position)
    {
        var face = mesh.Faces[index];
        var uv = face.ActiveUv ? Blend(mesh.Uvs[face.A.Uv], mesh.Uvs[face.B.Uv], mesh.Uvs[face.C.Uv], barycentric) : (Vector2?)null;
        return new(index, mesh.Islands[index], face.Material, SurfaceName(mesh, index), face.Surface, barycentric, position, uv);
    }

    internal static string SurfaceName(LiveryObjMesh mesh, int index)
    {
        var face = mesh.Faces[index];
        return (face.SourceTriangle >= 0 ? mesh.Source?.TriangleObject(face.SourceTriangle) : null) ?? face.Surface;
    }

    internal static Vector2 Blend(Vector2 a, Vector2 b, Vector2 c, Vector3 barycentric) =>
        a * barycentric.X + b * barycentric.Y + c * barycentric.Z;

    internal static bool Intersect(Vector3 rayOrigin, Vector3 rayDirection, Vector3 a, Vector3 b, Vector3 c,
        out Vector3 barycentric, out float distance)
    {
        barycentric = default;
        distance = 0;
        var ab = b - a;
        var ac = c - a;
        var perpendicular = Vector3.Cross(rayDirection, ac);
        var determinant = Vector3.Dot(ab, perpendicular);
        if (MathF.Abs(determinant) < 1e-10f) return false;
        var offset = rayOrigin - a;
        var u = Vector3.Dot(offset, perpendicular) / determinant;
        var cross = Vector3.Cross(offset, ab);
        var v = Vector3.Dot(rayDirection, cross) / determinant;
        distance = Vector3.Dot(ac, cross) / determinant;
        barycentric = new(1 - u - v, u, v);
        return distance >= 0 && u >= -.0005f && v >= -.0005f && u + v <= 1.0005f;
    }
}
