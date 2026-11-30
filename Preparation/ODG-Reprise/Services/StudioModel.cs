// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record ModelTexturePlacement(Vector2 Offset, Vector2 Scale, float Rotation, int WrapS, int WrapT)
{
    internal static ModelTexturePlacement Default { get; } = new(Vector2.Zero, Vector2.One, 0, 10497, 10497);

    internal Vector2 Map(Vector2 uv)
    {
        uv *= Scale;
        if (Rotation != 0)
        {
            var (sine, cosine) = MathF.SinCos(Rotation);
            uv = new(cosine * uv.X - sine * uv.Y, sine * uv.X + cosine * uv.Y);
        }
        uv += Offset;
        return new(Wrap(uv.X, WrapS), Wrap(uv.Y, WrapT));
    }

    private static float Wrap(float uv, int mode)
    {
        if (mode == 33071) return Math.Clamp(uv, 0, 1);
        if (mode == 33648) return 1 - MathF.Abs(uv - 2 * MathF.Floor(uv / 2) - 1);
        return uv - MathF.Floor(uv);
    }
}
internal sealed record ModelMaterial(string Name, Vector4 Color, float Metallic, float Roughness,
    string Alpha, float Cutoff, int? Image, int TextureUv = 0, ModelTexturePlacement? Placement = null, int? OpacityImage = null);
internal sealed record ModelImage(string Mime, byte[] Bytes)
{
    internal (int Width, int Height)? Dimensions()
    {
        using var data = SKData.CreateCopy(Bytes);
        using var codec = SKCodec.Create(data);
        return codec == null ? null : (codec.Info.Width, codec.Info.Height);
    }

    internal ImagePixels Decode()
    {
        using var data = SKData.CreateCopy(Bytes);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("Texture 3D illisible.");
        if (codec.Info.Width is < 1 or > 4096 || codec.Info.Height is < 1 or > 4096)
            throw new InvalidDataException("Texture 3D limitée à 4096 pixels par côté dans le Studio.");
        using var bitmap = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height,
            SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new InvalidDataException("Décodage de la texture 3D impossible.");
        return ImagePixels.FromRgba(bitmap.Width, bitmap.Height, bitmap.GetPixelSpan());
    }
}
internal readonly record struct ModelCorner(int Position, int Normal, int[] Maps);
internal sealed record ModelTriangle(ModelCorner A, ModelCorner B, ModelCorner C, string Object, string Group, int Material)
{
    internal string Surface => Group.Length != 0 ? Group : Object;
    internal ModelCorner[] Corners => [A, B, C];
}
internal sealed partial class StudioModel
{
    private const int MaxResource = 128 * 1024 * 1024;
    private readonly string _resourceRoot;
    private readonly Dictionary<string, byte[]> _files;
    private readonly List<Vector3> _positions = [];
    private readonly List<Vector3> _normals = [];
    private readonly List<Vector2> _uvs = [Vector2.Zero];
    private readonly List<ModelTriangle> _triangles = [];
    private readonly List<ModelMaterial> _materials = [];
    private readonly List<ModelImage> _images = [];
    private readonly ConcurrentDictionary<int, Lazy<ImagePixels?>> _previewImages = new();
    private readonly HashSet<string> _warnings = [];
    internal IReadOnlyList<ModelMaterial> Materials => _materials;
    internal IReadOnlyList<ModelImage> Images => _images;
    internal bool IsGltf => _gltf != null;
    internal bool HasUnassignedMaterial => _triangles.Any(t => t.Material < 0);
    internal IReadOnlyCollection<string> Warnings => _warnings;
    internal int[] UvSets { get; private set; } = [];
    internal string Name { get; }
    internal string Sha256 { get; private set; } = "";
    internal string FileSha256 { get; private set; } = "";

    private StudioModel(string path)
    {
        Name = Path.GetFileNameWithoutExtension(path);
        _resourceRoot = Path.GetDirectoryName(path)!;
        _files = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    internal static StudioModel Read(string path)
    {
        path = Path.GetFullPath(path);
        var result = new StudioModel(path);
        var root = result.ReadFile(path);
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".obj": result.ReadObj(path, root); break;
            case ".glb":
            case ".gltf": result.ReadGltf(path, root); break;
            default: throw new InvalidDataException("Choisissez un fichier OBJ, GLB ou glTF 2.0.");
        }
        if (result._triangles.Count == 0) throw new InvalidDataException("La scène ne contient aucun triangle.");
        var sets = new bool[16];
        foreach (var t in result._triangles)
        {
            Register(t.A);
            Register(t.B);
            Register(t.C);
        }
        result.UvSets = Enumerable.Range(0, sets.Length).Where(i => sets[i]).ToArray();
        if (result._triangles.Any(t => t.A.Normal < 0 || t.B.Normal < 0 || t.C.Normal < 0))
            result._warnings.Add("Normales absentes sur certaines faces. L’aperçu calcule une normale de face.");
        if (result.UvSets.Length == 0)
            result._warnings.Add("Aucune carte UV. Dépliez le modèle dans Blender pour générer un atlas de peinture.");
        if (result._uvs.Any(uv => uv.X < 0 || uv.X > 1 || uv.Y < 0 || uv.Y > 1))
            result._warnings.Add("Des UV sortent de la tuile 0–1. Ils sont conservés à l’export et exclus de la couverture de peinture.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        result.FileSha256 = Convert.ToHexString(SHA256.HashData(root));
        foreach (var bytes in result._files.Values)
        {
            hash.AppendData(SHA256.HashData(bytes));
        }
        result.Sha256 = Convert.ToHexString(hash.GetHashAndReset());
        result._files.Clear();
        return result;

        void Register(ModelCorner corner)
        {
            for (var i = 0; i < corner.Maps.Length; i++)
                sets[i] |= corner.Maps[i] != 0;
        }
    }

    internal LiveryObjMesh Mesh(int uvSet, int? material, bool enablePainting = true)
    {
        var positions = new List<Vector3>();
        var byPosition = new Dictionary<(string, Vector3), int>();
        var uvIndices = new Dictionary<Vector2, int> { [Vector2.Zero] = 0 };
        var uvMapping = new int[_uvs.Count];
        for (var i = 1; i < _uvs.Count; i++)
        {
            if (!uvIndices.TryGetValue(_uvs[i], out var mapped)) uvIndices.Add(_uvs[i], mapped = uvIndices.Count);
            uvMapping[i] = mapped;
        }
        var faces = new List<MeshFace>(_triangles.Count);
        foreach (var triangle in _triangles)
        {
            var map = triangle.Material >= 0 ? _materials[triangle.Material].TextureUv : 0;
            var a = Corner(triangle.A);
            var b = Corner(triangle.B);
            var c = Corner(triangle.C);
            var active = enablePainting && (material == null || material == triangle.Material)
                && UsableUvTriangle(triangle, uvSet);
            faces.Add(new(a, b, c, triangle.Surface, triangle.Material, active));

            MeshCorner Corner(ModelCorner corner)
            {
                var point = _positions[corner.Position];
                var key = (triangle.Object, point);
                if (!byPosition.TryGetValue(key, out var index))
                {
                    byPosition.Add(key, index = positions.Count);
                    positions.Add(point);
                }
                return new(index, uvMapping[Map(corner, uvSet)], corner.Normal, uvMapping[Map(corner, map)]);
            }
        }
        var binding = FormattableString.Invariant($"{Sha256}/{uvSet}/{material}/{enablePainting}");
        return LiveryObjMesh.Build(positions, uvIndices.Keys.ToArray(), faces,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(binding))))
            with { Source = this, PaintMaterial = material };
    }

    private bool UsableUvTriangle(ModelTriangle triangle, int uvSet)
    {
        var a = Map(triangle.A, uvSet);
        var b = Map(triangle.B, uvSet);
        var c = Map(triangle.C, uvSet);
        return a != 0 && b != 0 && c != 0 && InTile(_uvs[a]) && InTile(_uvs[b]) && InTile(_uvs[c])
            && Math.Abs(Cross(_uvs[a], _uvs[b], _uvs[c])) > 1e-12f;

        static bool InTile(Vector2 uv) => uv.X is >= 0 and <= 1 && uv.Y is >= 0 and <= 1;
    }

    internal Vector3 Normal(int index) => _normals[index];
    internal ImagePixels? PreviewImage(int index) => _previewImages.GetOrAdd(index, id => new(() =>
    {
        try
        {
            var image = _images[id].Decode();
            var factor = Math.Min(1, 768d / Math.Max(image.Width, image.Height));
            return factor == 1 ? image : LiveryTextures.Reduce(image, Math.Max(1, (int)(factor * image.Width)),
                Math.Max(1, (int)(factor * image.Height)));
        }
        catch (InvalidDataException) { return null; }
    })).Value;
    internal static int Map(ModelCorner corner, int uvSet) => (uint)uvSet < corner.Maps.Length ? corner.Maps[uvSet] : 0;
    internal static float Cross(Vector2 a, Vector2 b, Vector2 c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private byte[] ReadFile(string path)
    {
        if (_files.TryGetValue(path, out var known)) return known;
        using var file = File.OpenRead(path);
        if (file.Length > MaxResource - _files.Values.Sum(bytes => bytes.LongLength))
            throw new InvalidDataException("Modèle et ressources limités à 128 Mio.");
        var bytes = new byte[checked((int)file.Length)];
        file.ReadExactly(bytes);
        _files.Add(path, bytes);
        return bytes;
    }

    private byte[] ReadReference(string owner, string reference)
    {
        if (reference.StartsWith("data:", StringComparison.Ordinal))
        {
            var comma = reference.IndexOf(',');
            if (comma < 0 || !reference[..comma].EndsWith(";base64", StringComparison.Ordinal))
                throw new InvalidDataException("URI de données 3D non prise en charge.");
            return Convert.FromBase64String(reference[(comma + 1)..]);
        }
        var relative = Uri.UnescapeDataString(reference);
        if (Path.IsPathRooted(relative) || relative.Contains(':') || relative.Contains('?') || relative.Contains('#'))
            throw new InvalidDataException("Les ressources du modèle doivent être des fichiers locaux relatifs.");
        var file = Path.GetFullPath(relative, Path.GetDirectoryName(owner)!);
        var withinModel = Path.GetRelativePath(_resourceRoot, file);
        if (withinModel == ".." || withinModel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("Placez les ressources dans le dossier du modèle ou dans ses sous-dossiers.");
        return ReadFile(file);
    }

    private void AddTriangle(ModelTriangle triangle)
    {
        if (_triangles.Count >= LiverySurfaceAnchor.MaximumTriangles)
            throw new InvalidDataException("L’aperçu accepte jusqu’à 350 000 triangles.");
        _triangles.Add(triangle);
    }

    private int AddImage(byte[] bytes)
    {
        var mime = bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ? "image/png"
            : bytes.AsSpan().StartsWith(new byte[] { 255, 216, 255 }) ? "image/jpeg"
            : bytes.AsSpan().StartsWith(new byte[] { 171, 75, 84, 88, 32, 50, 48, 187, 13, 10, 26, 10 }) ? "image/ktx2"
            : bytes.Length >= 12 && bytes.AsSpan().StartsWith("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8)
                ? "image/webp" : "";
        var index = _images.Count;
        _images.Add(new(mime, bytes));
        return index;
    }

    private static IEnumerable<string> Lines(byte[] bytes) =>
        new UTF8Encoding(false, true).GetString(bytes).TrimStart('\ufeff').Split('\n')
            .Select(line => line.Split('#', 2)[0].Trim()).Where(line => line.Length != 0);
}
