// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshDepthRequest(string Model, string? Config, string Backend, bool Profile, AutoMeshDepthInput[] Views);
internal sealed record AutoMeshDepthInput(int Id, string Name, string Image);
internal sealed record AutoMeshDepthInference(string Directory, string ModelSha256, AutoMeshDepthInput[] Views, AutoMeshMeshingStage Process);
internal sealed record AutoMeshLocalDepth(string Python, string Script, string? Packages, string Model, string? Config)
{
    internal static AutoMeshLocalDepth? Find()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "tools", "AutoMeshAI");
        var python = Environment.GetEnvironmentVariable("ODL_AUTOMESH_AI_PYTHON")
            ?? Path.Combine(root, OperatingSystem.IsWindows() ? "python.exe" : "python3");
        var script = Environment.GetEnvironmentVariable("ODL_AUTOMESH_AI_SCRIPT") ?? Path.Combine(root, "automesh_local_depth.py");
        var model = Environment.GetEnvironmentVariable("ODL_AUTOMESH_AI_MODEL") ?? Path.Combine(root, "model", "model.onnx");
        var config = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(model))!, "preprocessor_config.json");
        var packages = Directory.Exists(Path.Combine(root,"packages")) ? Path.Combine(root,"packages") : null;
        if (!File.Exists(script) || !File.Exists(model) || Path.IsPathRooted(python) && !File.Exists(python)) return null;
        return new(python,script,packages,model,File.Exists(config) ? config : null);
    }

    internal async Task<AutoMeshDepthInference> Run(string folder, DenseCapture[] captures,
        IReadOnlyDictionary<string,DenseCamera> cameras, CancellationToken token, bool cpu = false, bool profile = false)
    {
        Directory.CreateDirectory(folder);
        var views = captures.Where(c => !c.Holdout && cameras.ContainsKey(c.Name))
            .Select(c => (c.Name, Image:Path.Combine(Path.GetDirectoryName(c.AnchorPath)!,AutoMeshColorStudy.FileName)))
            .Where(c => File.Exists(c.Image)).OrderBy(c => c.Name,StringComparer.Ordinal)
            .Select((c,i) => new AutoMeshDepthInput(i,c.Name,Path.GetFullPath(c.Image))).ToArray();
        if (views.Length < 2) throw new InvalidDataException("La profondeur locale exige plusieurs références couleur calibrées.");
        var path = Path.Combine(folder,"request.json");
        File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(new AutoMeshDepthRequest(Path.GetFullPath(Model),
            Config == null ? null : Path.GetFullPath(Config),cpu ? "cpu" : "auto",profile,views)));
        var receipt = await AutoMeshSurfaceReconstruction.Run(Python, folder, "Inference-locale", Path.Combine(folder,"inference.json"),
            token, ["-B",Path.GetFullPath(Script),Path.GetFullPath(path), .. Packages is { } p ? new[] { "--packages",Path.GetFullPath(p) } : []]);
        var digest = Digest(Model);
        return new(folder,digest,views,receipt);
    }

    internal static AutoMeshDepthInference Open(string folder)
    {
        var manifest = JsonSerializer.Deserialize<AutoMeshDepthRequest>(File.ReadAllText(Path.Combine(folder,"request.json")))
            ?? throw new InvalidDataException("Requête IA introuvable.");
        var run = Path.Combine(folder,"inference.json");
        using var report = JsonDocument.Parse(File.ReadAllBytes(run));
        return new(folder,Digest(manifest.Model),manifest.Views,
            new("Inference locale",run,report.RootElement.GetProperty("Seconds").GetDouble(),0));
    }

    private static string Digest(string model)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        foreach (var file in new[] { model,model + "_data" }.Where(File.Exists))
        {
            using var stream = File.OpenRead(file);
            int count;
            while ((count = stream.Read(buffer)) > 0) hash.AppendData(buffer.AsSpan(0,count));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
