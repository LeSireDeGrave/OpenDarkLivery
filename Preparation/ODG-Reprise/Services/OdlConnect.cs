// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record BlenderLink(Guid Channel, string SourceSha256)
{
    internal bool IsValid => Channel != Guid.Empty && OdlConnect.IsDigest(SourceSha256);
}

internal sealed record ConnectUv(int Index, string Name, bool Preferred);
internal sealed record ConnectMaterial(int Index, Guid Id, string Name, ConnectUv[] Uvs);
internal sealed record ConnectOffer(int Version, Guid Channel, string Model, string ModelSha256,
    string Name, int Width, int Height, ConnectMaterial[] Materials);
internal sealed record ConnectBinding(ConnectMaterial Material, ConnectUv Uv)
{
    public override string ToString() => $"{Material.Name} · {Uv.Name} (UV {Uv.Index})";
}

internal sealed record ConnectTexture(ConnectBinding Binding, int Width, int Height, byte[] Png);

internal sealed class OdlConnect
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private readonly string _directory;
    private readonly ConnectOffer _offer;
    private readonly StudioModel _model;
    internal BlenderLink Link => new(_offer.Channel, _offer.ModelSha256);
    internal string ModelPath => Path.Combine(_directory, _offer.Model);
    internal int Width => _offer.Width;
    internal int Height => _offer.Height;
    internal ConnectBinding[] Bindings { get; }
    internal ConnectBinding DefaultBinding { get; }

    private OdlConnect(string directory, ConnectOffer offer, StudioModel model)
    {
        _directory = directory;
        _offer = offer;
        _model = model;
        Bindings = offer.Materials.SelectMany(material => material.Uvs
            .Where(uv => model.HasUsableAtlas(uv.Index, material.Index))
            .Select(uv => new ConnectBinding(material, uv))).ToArray();
        if (Bindings.Length == 0) throw new InvalidDataException("Aucune correspondance fiable entre les matériaux Blender et les UV du GLB.");
        var body = model.PreferredBodyMaterial();
        DefaultBinding = Bindings.OrderByDescending(binding => binding.Material.Index == body)
            .ThenByDescending(binding => binding.Uv.Preferred)
            .ThenByDescending(binding => binding.Uv.Index == model.Material(binding.Material.Index).TextureUv)
            .First();
    }

    internal static OdlConnect Open(string directory)
    {
        directory = Path.GetFullPath(directory);
        if (OperatingSystem.IsWindows() && directory.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidDataException("Sélectionnez un dossier d’échange sur un disque local.");
        var offer = ReadOffer(directory);
        var path = Path.Combine(directory, offer.Model);
        using (var stream = File.OpenRead(LocalFile(path)))
        using (var reader = new BinaryReader(stream))
        {
            if (reader.ReadUInt32() != 0x46546C67 || reader.ReadUInt32() != 2 || reader.ReadUInt32() != stream.Length)
                throw new InvalidDataException("Le modèle Blender doit être un GLB 2.0 autonome.");
            var size = reader.ReadInt32();
            if (reader.ReadUInt32() != 0x4E4F534A || size <= 0 || size > stream.Length - stream.Position)
                throw new InvalidDataException("En-tête JSON du GLB invalide.");
            using var json = JsonDocument.Parse(reader.ReadBytes(size));
            foreach (var group in new[] { "images", "buffers" })
                if (json.RootElement.TryGetProperty(group, out var assets))
                    foreach (var asset in assets.EnumerateArray())
                        if (asset.TryGetProperty("uri", out var uri)
                            && !(uri.GetString()?.StartsWith("data:", StringComparison.Ordinal) ?? false))
                            throw new InvalidDataException("Le dossier d’échange exige un GLB sans ressources externes.");
        }
        var model = StudioModel.Read(path);
        if (!string.Equals(model.FileSha256, offer.ModelSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Le GLB Blender a changé ou son empreinte est incorrecte.");
        if (offer.Materials.Any(material => material.Index >= model.Materials.Count))
            throw new InvalidDataException("Index de matériau absent du GLB Blender.");
        return new(directory, offer, model);
    }

    internal (Document Document, LiveryObjMesh Mesh) Create(IReadOnlyList<ConnectBinding> bindings)
    {
        if (bindings.Count == 0 || bindings.Any(binding => !Bindings.Contains(binding))
            || bindings.Select(binding => binding.Material.Id).Distinct().Count() != bindings.Count)
            throw new InvalidDataException("Choisissez une carte UV par matériau Blender.");
        var (document, mesh) = Build(bindings[0]);
        var others = bindings.Skip(1).Select(binding => StudioAtlas.Capture(Build(binding).Document, Guid.NewGuid(), null)).ToArray();
        if (others.Length != 0) document.StudioAtlases = new(Guid.NewGuid(), others);
        document.Title = string.IsNullOrWhiteSpace(_offer.Name) ? "Projet Blender" : _offer.Name[..Math.Min(240, _offer.Name.Length)];
        document.PortableModel = _model.Package();
        document.BlenderLink = Link;
        return (document, mesh);

        (Document Document, LiveryObjMesh Mesh) Build(ConnectBinding binding)
        {
            var index = binding.Material.Index;
            var uv = binding.Uv.Index;
            var preview = _model.Mesh(uv, index);
            var metadata = new LiveryModel(_offer.Model, preview.Sha256, true, uv, index);
            var design = MainWindow.BuildStudioModelDocument(preview, metadata, Width, Height);
            design.Livery = design.Livery! with { BaseColor = SourceColor(binding) };
            return (design, preview);
        }
    }

    internal ConnectBinding Resolve(LiveryModel? model)
    {
        if (model is not { Material: int material, UvSet: int uv, UvConfirmed: true }
            || _model.BindingHash(uv, material, true) != model.Sha256)
            throw new InvalidDataException("L’atlas ne correspond pas au modèle et aux UV transmis par Blender.");
        return Bindings.FirstOrDefault(b => b.Material.Index == material && b.Uv.Index == uv)
            ?? throw new InvalidDataException("Aucune correspondance fiable avec le matériau et les UV Blender de cet atlas.");
    }

    internal void ValidateProject(Document document)
    {
        if (document.PortableModel == null || document.Livery?.Model == null
            || !string.Equals(StudioModel.ReadBundle(document.PortableModel).FileSha256, _offer.ModelSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Le projet doit incorporer le GLB précis envoyé par Blender.");
        if (document.BlenderLink is { } existing && existing != Link)
            throw new InvalidDataException("Le projet est associé à une autre liaison ou révision Blender.");
        var bindings = new[] { Resolve(document.Livery.Model) }
            .Concat((document.StudioAtlases?.Others ?? []).Select(atlas => Resolve(atlas.Model))).ToArray();
        if (bindings.Select(binding => binding.Material.Id).Distinct().Count() != bindings.Length)
            throw new InvalidDataException("Plusieurs atlas visent le même matériau Blender.");
    }

    internal int Publish(Guid project, ConnectTexture[] textures, ModelPaint[]? decorated)
    {
        var resultPath = Path.Combine(_directory, "result.json");
        var before = File.Exists(resultPath) ? Read<Result>(resultPath) : null;
        if (before != null && (before.Version != 1 || before.Channel != Link.Channel || before.Project != project
            || before.Atlases == null))
            throw new InvalidDataException("Un résultat d’une autre liaison ou d’un autre projet est présent dans ce dossier.");
        var files = textures.OrderBy(texture => texture.Binding.Material.Index).Select(texture =>
        {
            var asset = WriteAsset("texture", "png", texture.Png);
            return new ResultAtlas(texture.Binding.Material.Index, texture.Binding.Material.Id, texture.Binding.Uv.Index,
                texture.Width, texture.Height, asset.File, asset.Sha256);
        }).ToArray();
        var sameProject = before != null && before.SourceSha256 == Link.SourceSha256;
        var sameTextures = sameProject && before!.Atlases.SequenceEqual(files);
        var modelAsset = decorated == null ? sameTextures ? before!.Decorated : null
            : WriteAsset("decorated", "glb", _model.Export("decorated.glb", decorated)["decorated.glb"]);
        var latest = ReadOffer(_directory);
        if (latest.Channel != Link.Channel || latest.ModelSha256 != Link.SourceSha256)
            throw new InvalidDataException("Blender a changé de référence pendant la préparation de la livrée.");
        if (!sameTextures || before!.Decorated != modelAsset)
            AtomicWrite(resultPath, JsonSerializer.SerializeToUtf8Bytes(
                new Result(1, Link.Channel, Guid.NewGuid(), Link.SourceSha256, project, files, modelAsset), Json), replace: true);
        return files.Count(file => !sameProject || !before!.Atlases.Contains(file));
    }

    internal ModelPaint Decorated(ConnectBinding binding, int width, int height, byte[] artwork)
    {
        var material = _model.Material(binding.Material.Index);
        ImagePixels? texture = null;
        if (material.Image is { } imageIndex)
        {
            if (material.TextureUv != binding.Uv.Index)
                throw new InvalidDataException($"{binding.Material.Name} · les UV de la texture d’origine et de la livrée diffèrent. "
                    + "Utilisez « Actualiser les textures Blender » pour conserver les deux cartes UV.");
            texture = _model.Images[imageIndex].Decode();
        }
        var outputWidth = Math.Max(width, texture?.Width ?? 0);
        var outputHeight = Math.Max(height, texture?.Height ?? 0);
        using var reserved = RasterMemoryBudget.Reserve(RasterMemoryBudget.PixelBytes(outputWidth, outputHeight), outputWidth, outputHeight);
        var output = new byte[checked(outputWidth * outputHeight * 4)];
        var background = texture == null ? ReadOnlySpan<byte>.Empty : texture.Rgba;
        var placement = material.Placement ?? ModelTexturePlacement.Default;
        for (var y = 0; y < outputHeight; y++)
        for (var x = 0; x < outputWidth; x++)
        {
            var paintIndex = (int)(((long)y * height / outputHeight * width + (long)x * width / outputWidth) * 4);
            var at = (y * outputWidth + x) * 4;
            var baseIndex = 0;
            if (texture != null)
            {
                var coord = placement.Map(new Vector2((x + .5f) / outputWidth, (y + .5f) / outputHeight));
                baseIndex = (Math.Min((int)(coord.Y * texture.Height), texture.Height - 1) * texture.Width
                    + Math.Min((int)(coord.X * texture.Width), texture.Width - 1)) * 4;
            }
            var alpha = artwork[paintIndex + 3] / 255f;
            var baseAlpha = material.Alpha == "OPAQUE" || texture == null ? 1f : background[baseIndex + 3] / 255f;
            var combined = alpha + baseAlpha * (1 - alpha);
            var color = material.Color;
            for (var channel = 0; channel < 3; channel++)
            {
                var source = background.IsEmpty ? 1 : Linear(background[baseIndex + channel]);
                var baseColor = channel == 0 ? color.X : channel == 1 ? color.Y : color.Z;
                output[at + channel] = combined == 0 ? (byte)0 : Srgb(
                    (Linear(artwork[paintIndex + channel]) * alpha + source * baseColor * baseAlpha * (1 - alpha)) / combined);
            }
            output[at + 3] = (byte)Math.Round(combined * 255);
        }
        return new(binding.Uv.Index, binding.Material.Index, LiveryTextures.EncodePng(outputWidth, outputHeight, output));
    }

    internal string SourceColor(ConnectBinding binding)
    {
        var color = _model.Material(binding.Material.Index).Color;
        return $"#{Srgb(color.X):X2}{Srgb(color.Y):X2}{Srgb(color.Z):X2}";
    }

    private static float Linear(byte component)
    {
        var value = component / 255f;
        return value <= .04045f ? value / 12.92f : MathF.Pow((value + .055f) / 1.055f, 2.4f);
    }

    private static byte Srgb(float value) => (byte)Math.Round(255 * Math.Clamp(
        value <= .0031308f ? value * 12.92f : 1.055f * MathF.Pow(value, 1 / 2.4f) - .055f, 0, 1));

    private ResultAsset WriteAsset(string family, string extension, byte[] bytes)
    {
        var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var name = $"{family}-{digest}.{extension}";
        var path = Path.Combine(_directory, name);
        if (!File.Exists(path)) AtomicWrite(path, bytes, replace: false);
        using var stream = File.OpenRead(LocalFile(path));
        if (!SHA256.HashData(stream).AsSpan().SequenceEqual(Convert.FromHexString(digest)))
            throw new InvalidDataException($"Ressource existante altérée · {name}");
        return new(name, digest);
    }

    private static void AtomicWrite(string path, byte[] bytes, bool replace)
    {
        var pending = Path.Combine(Path.GetDirectoryName(path)!, $".odl-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            try { File.Move(pending, path, overwrite: replace); }
            catch (IOException) when (!replace && File.Exists(path)) { }
        }
        finally { File.Delete(pending); }
    }

    private static ConnectOffer ReadOffer(string directory)
    {
        var offer = Read<ConnectOffer>(Path.Combine(directory, "source.json"));
        if (offer.Version != 1 || offer.Channel == Guid.Empty || !IsDigest(offer.ModelSha256)
            || offer.Model != $"model-{offer.ModelSha256}.glb" || offer.Width <= 0 || offer.Height <= 0
            || offer.Name == null || offer.Materials == null
            || offer.Materials.Any(m => m == null || m.Index < 0 || m.Id == Guid.Empty
                || string.IsNullOrWhiteSpace(m.Name) || m.Uvs == null
                || m.Uvs.Any(uv => uv == null || uv.Index < 0 || string.IsNullOrWhiteSpace(uv.Name))
                || m.Uvs.Select(uv => uv.Index).Distinct().Count() != m.Uvs.Length)
            || offer.Materials.Select(m => m.Index).Distinct().Count() != offer.Materials.Length)
            throw new InvalidDataException("Manifeste source ODL Connect invalide ou incompatible.");
        return offer;
    }

    private static T Read<T>(string path) where T : class
    {
        using var stream = new FileStream(LocalFile(path), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return JsonSerializer.Deserialize<T>(stream, Json) ?? throw new InvalidDataException("Manifeste JSON vide.");
    }

    private static string LocalFile(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Les liens vers des ressources externes sont refusés.");
        return path;
    }

    internal static bool IsDigest(string? value) => value is { Length: 64 }
        && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private sealed record ResultAsset(string File, string Sha256);
    private sealed record ResultAtlas(int MaterialIndex, Guid MaterialId, int UvIndex, int Width, int Height, string File, string Sha256);
    private sealed record Result(int Version, Guid Channel, Guid Revision, string SourceSha256, Guid Project,
        ResultAtlas[] Atlases, ResultAsset? Decorated);
}
