// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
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
internal sealed record ModelPbrMap(int Image, int Uv, ModelTexturePlacement Placement, float Strength = 1);
internal sealed record ModelPbr(ModelPbrMap? MetalRoughness, ModelPbrMap? Normal, ModelPbrMap? Occlusion,
    ModelPbrMap? Emissive, Vector3 Emission, float Clearcoat, bool Unlit, float ClearcoatRoughness = .15f,
    bool ProceduralCarbon = false, ModelPbrMap? Coat = null, ModelPbrMap? CoatRoughness = null);
internal sealed record ModelMaterial(string Name, Vector4 Color, float Metallic, float Roughness,
    string Alpha, float Cutoff, int? Image, int TextureUv = 0, ModelTexturePlacement? Placement = null,
    int? OpacityImage = null, ModelPbr? Pbr = null);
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
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        var bytes = RasterMemoryBudget.PixelBytes(width, height);
        if (bytes > Array.MaxLength) throw new InvalidDataException("Cette texture dépasse la capacité du tampon RGBA contigu.");
        using var memory = RasterMemoryBudget.Reserve(checked(bytes * 2 + Bytes.LongLength), width, height);
        var rgba = new byte[(int)bytes];
        using var colors = SKColorSpace.CreateSrgb();
        if (codec.GetPixels(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul, colors), rgba) != SKCodecResult.Success)
            throw new InvalidDataException("Décodage de la texture 3D impossible.");
        return ImagePixels.TakeRgba(width, height, rgba, 96, 96, ImageDpiOrigin.Fallback,
            ImageDpiOrigin.Fallback, ImageOrientation.Normal);
    }
}
internal readonly record struct ModelCorner(int Position, int Normal, int[] Maps);
internal sealed record ModelTriangle(ModelCorner A, ModelCorner B, ModelCorner C, string Object, string Group, int Material,
    int GeneratedUv = -1, string? GeneratedRegion = null, VehicleAtlasPanel? GeneratedPanel = null,
    int[]? CoincidentUvSets = null)
{
    internal string Surface => Group.Length != 0 ? Group : Object;
    internal ModelCorner[] Corners => [A, B, C];
}
internal sealed partial class StudioModel
{
    private readonly string _resourceRoot;
    private readonly string? _physicalRoot;
    private readonly Dictionary<string, byte[]> _files;
    private Dictionary<string, byte[]>? _embeddedFiles;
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
    internal string? SourcePath { get; }
    internal string Sha256 { get; private set; } = "";
    internal string FileSha256 { get; private set; } = "";

    private StudioModel(string path, Dictionary<string, byte[]>? embeddedFiles = null)
    {
        Name = Path.GetFileNameWithoutExtension(path);
        _resourceRoot = Path.GetDirectoryName(path)!;
        if(embeddedFiles==null)_physicalRoot=PhysicalPath(_resourceRoot);
        _files = new(OperatingSystem.IsWindows() || embeddedFiles != null ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        _embeddedFiles = embeddedFiles;
        SourcePath = embeddedFiles == null ? path : null;
    }

    internal static StudioModel Read(string path)
    {
        path = Path.GetFullPath(path);
        return ReadCore(path, new StudioModel(path));
    }

    private static StudioModel ReadCore(string path, StudioModel result, Action<StudioModel>? retain = null)
    {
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
        retain?.Invoke(result);
        result._files.Clear();
        result._embeddedFiles = null;
        return result;

        void Register(ModelCorner corner)
        {
            for (var i = 0; i < corner.Maps.Length; i++)
                sets[i] |= corner.Maps[i] != 0;
        }
    }

    internal LiveryObjMesh Mesh(int uvSet, int? material, bool enablePainting = true)
        => BuildMesh(uvSet,material,enablePainting,0);

    // Studio catalogue profiles address a repeated vertical tile in glTF coordinates.
    internal LiveryObjMesh CatalogMesh(int material,int tile) => BuildMesh(0,material,true,tile);

    private LiveryObjMesh BuildMesh(int uvSet,int? material,bool enablePainting,int tile)
    {
        var positions = new List<Vector3>();
        var byPosition = new Dictionary<(string, Vector3), int>();
        var uvIndices = new Dictionary<Vector2, int> { [Vector2.Zero] = 0 };
        var uvMapping = new int[_uvs.Count];
        for (var i = 1; i < _uvs.Count; i++)
        {
            var uv=_uvs[i]+new Vector2(0,tile);
            if (!uvIndices.TryGetValue(uv, out var mapped)) uvIndices.Add(uv, mapped = uvIndices.Count);
            uvMapping[i] = mapped;
        }
        var faces = new List<MeshFace>(_triangles.Count);
        for (var index = 0; index < _triangles.Count; index++)
        {
            var triangle = _triangles[index];
            // A covered coincident face competes for depth with the paint surface. Retain the
            // geometry for every original channel and omit it only for its generated atlas.
            if (triangle.CoincidentUvSets?.Contains(uvSet) == true) continue;
            var map = triangle.Material >= 0 ? _materials[triangle.Material].TextureUv : 0;
            var a = Corner(triangle.A);
            var b = Corner(triangle.B);
            var c = Corner(triangle.C);
            var active = enablePainting && (material == null || material == triangle.Material)
                && UsableUvTriangle(triangle, uvSet,tile);
            var surface = uvSet == triangle.GeneratedUv ? triangle.GeneratedRegion ?? triangle.Surface : triangle.Surface;
            faces.Add(new(a, b, c, surface, triangle.Material, active, index,
                active && uvSet == triangle.GeneratedUv ? triangle.GeneratedPanel : null));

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
        return LiveryObjMesh.Build(positions, uvIndices.Keys.ToArray(), faces, BindingHash(uvSet, material, enablePainting))
            with { Source = this, PaintMaterial = material };
    }

    internal string BindingHash(int uvSet, int? material, bool enabled)
    {
        var binding = FormattableString.Invariant($"{Sha256}/{uvSet}/{material}/{enabled}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(binding)));
    }

    internal bool HasUsableAtlas(int set, int material) =>
        _triangles.Any(triangle => triangle.Material == material && UsableUvTriangle(triangle, set));

    private bool UsableUvTriangle(ModelTriangle triangle, int uvSet,int tile=0)
    {
        var a = Map(triangle.A, uvSet);
        var b = Map(triangle.B, uvSet);
        var c = Map(triangle.C, uvSet);
        return a != 0 && b != 0 && c != 0 && InTile(_uvs[a]) && InTile(_uvs[b]) && InTile(_uvs[c])
            && Math.Abs(Cross(_uvs[a], _uvs[b], _uvs[c])) > 1e-12f;

        bool InTile(Vector2 uv) => uv.X is >= 0 and <= 1 && uv.Y+tile is >= 0 and <= 1;
    }

    internal Vector3 Normal(int index) => _normals[index];
    internal string TriangleObject(int index) => _triangles[index].Object;
    internal (Vector2 A, Vector2 B, Vector2 C)? TriangleUvs(int index, int set)
    {
        var face = _triangles[index];
        var a = Map(face.A, set);
        var b = Map(face.B, set);
        var c = Map(face.C, set);
        return a == 0 || b == 0 || c == 0 ? null : (_uvs[a], _uvs[b], _uvs[c]);
    }

    internal (Vector2 A, Vector2 B, Vector2 C)? PaintTriangleUvs(int index, int set) =>
        UsableUvTriangle(_triangles[index], set) ? TriangleUvs(index, set) : null;
    internal ImagePixels? PreviewImage(int index) => _previewImages.GetOrAdd(index, id => new(() =>
    {
        try
        {
            return _images[id].Decode();
        }
        catch (InvalidDataException) { return null; }
    })).Value;
    internal static int Map(ModelCorner corner, int uvSet) => (uint)uvSet < corner.Maps.Length ? corner.Maps[uvSet] : 0;
    internal static float Cross(Vector2 a, Vector2 b, Vector2 c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static string PhysicalPath(string path,int links=0)
    {
        var current=Path.GetPathRoot(path)!;
        foreach(var part in path[current.Length..].Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries))
        {
            current=Path.Combine(current,part);
            var attributes=File.GetAttributes(current);
            if(!attributes.HasFlag(FileAttributes.ReparsePoint))continue;
            FileSystemInfo info=attributes.HasFlag(FileAttributes.Directory)?new DirectoryInfo(current):new FileInfo(current);
            if(links>=40 || info.ResolveLinkTarget(false) is not {} destination)
                throw new InvalidDataException("Destination physique du modèle indéterminée.");
            current=PhysicalPath(destination.FullName,links+1);
        }
        return current;
    }

    private byte[] ReadFile(string path)
    {
        if (_files.TryGetValue(path, out var known)) return known;
        if (_embeddedFiles != null)
        {
            var relative = BundlePath(Path.GetRelativePath(_resourceRoot, path).Replace('\\', '/'));
            if (!_embeddedFiles.TryGetValue(relative, out var content))
                throw new InvalidDataException("Ressource incorporée introuvable · " + relative);
            _files.Add(path, content);
            return content;
        }
        var physical=PhysicalPath(path);
        var relativePath=Path.GetRelativePath(_physicalRoot!,physical);
        if(Path.IsPathRooted(relativePath)||relativePath==".."||relativePath.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal))
            throw new InvalidDataException("Ressource extérieure au dossier physique du modèle.");
        using var file = File.OpenRead(physical);
        if (file.Length > System.Array.MaxLength)
            throw new InvalidDataException("Ce fichier de modèle dépasse la capacité du tampon contigu du lecteur.");
        using var memory = RasterMemoryBudget.Reserve(file.Length);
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
        if (_embeddedFiles != null) relative = relative.Replace('\\', '/');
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
        if (_triangles.Count == _triangles.Capacity)
            RasterMemoryBudget.Ensure(Math.Max(4L, 2L * _triangles.Count) * 512);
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

    private ModelMaterial GetMaterial(int index) => index >= 0 ? _materials[index]
        : new("", new(.65f, .68f, .73f, 1), 0, .6f, "OPAQUE", .5f, null);
    internal ModelMaterial Material(int index) => GetMaterial(index);

    private static JsonArray EnsureArray(JsonObject node, string key)
    {
        if (node[key] is JsonArray array) return array;
        var created = new JsonArray();
        node[key] = created;
        return created;
    }
}
