using System.IO.Compression;
using System.Text.Json.Nodes;
using OpenDarkLivery.App;
using OpenDarkLivery.Core;
using OpenDarkLivery.Core.Persistence;
using SkiaSharp;

namespace OpenDarkLivery.Tests;

internal static class ProjectTestData
{
    private static readonly string Run = Guid.NewGuid().ToString("N");
    public static ProjectArchive Archive() => new(bytes => ImageImport.Inspect(bytes).Asset);
    public static ProjectFileStore Store(IProjectFileCommitter? committer = null) => new(Archive(), committer);
    public static string FilePath(string name)
    {
        var root = Environment.GetEnvironmentVariable("ODL_TEST_OUTPUT") ?? Path.GetTempPath();
        var folder = Path.Combine(root, "project-tests", Run);
        Directory.CreateDirectory(folder); return Path.Combine(folder, name);
    }
    public static ImageAsset Image(bool jpeg = false)
    {
        using var bitmap = new SKBitmap(4, 3);
        bitmap.Erase(new SKColor(20, 150, 70, jpeg ? (byte)255 : (byte)80));
        using var bytes = bitmap.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 90);
        return ImageImport.Inspect(bytes.ToArray()).Asset;
    }
    public static byte[] Encode(ProjectSnapshot snapshot)
    { using var memory = new MemoryStream(); Archive().Write(memory, snapshot); return memory.ToArray(); }
    public static ProjectSnapshot Decode(byte[] bytes)
    { using var memory = new MemoryStream(bytes); return Archive().Read(memory); }
    public static byte[] Rewrite(byte[] bytes, Action<JsonObject, JsonObject, Dictionary<string, byte[]>> edit)
    {
        var files = new Dictionary<string, byte[]>();
        using (var source = new MemoryStream(bytes))
        using (var zip = new ZipArchive(source, ZipArchiveMode.Read))
            foreach (var entry in zip.Entries)
            { using var input = entry.Open(); using var output = new MemoryStream(); input.CopyTo(output); files.Add(entry.FullName, output.ToArray()); }
        var manifest = JsonNode.Parse(files["manifest.json"])!.AsObject();
        var document = JsonNode.Parse(files["document.json"])!.AsObject();
        edit(manifest, document, files);
        files["document.json"] = System.Text.Encoding.UTF8.GetBytes(document.ToJsonString());
        manifest["documentSha256"] = ProjectArchive.Hash(files["document.json"]);
        files["manifest.json"] = System.Text.Encoding.UTF8.GetBytes(manifest.ToJsonString());
        return Zip(files.Select(p => (p.Key, p.Value)));
    }
    public static byte[] Zip(IEnumerable<(string Path, byte[] Bytes)> files)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
            foreach (var (path, bytes) in files)
            { using var stream = zip.CreateEntry(path).Open(); stream.Write(bytes); }
        return memory.ToArray();
    }
}

internal sealed class ProjectDialogsFake : IProjectDialogs
{
    public string? OpenPath { get; set; }
    public Queue<string?> SavePaths { get; } = new();
    public UnsavedChoice Choice { get; set; } = UnsavedChoice.Cancel;
    public bool Overwrite { get; set; }
    public int UnsavedPrompts { get; private set; }
    public List<string> Errors { get; } = new();
    public Task<string?> PickOpenAsync() => Task.FromResult(OpenPath);
    public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult(SavePaths.Count == 0 ? null : SavePaths.Dequeue());
    public Task<UnsavedChoice> ConfirmUnsavedAsync(string name) { UnsavedPrompts++; return Task.FromResult(Choice); }
    public Task<bool> ConfirmOverwriteAsync(string path) => Task.FromResult(Overwrite);
    public Task ShowErrorAsync(string message) { Errors.Add(message); return Task.CompletedTask; }
}
