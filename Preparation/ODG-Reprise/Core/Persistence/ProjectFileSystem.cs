using System;
using System.IO;
using System.Text;

namespace OpenDarkLivery.Candidate.Core.Persistence;

/// <summary>
/// Abstraction minimale des opérations nécessaires à la sauvegarde atomique.
/// </summary>
public interface IProjectFileSystem
{
    string CreateTemporaryPath(string destinationPath);
    void WriteAllTextAndFlush(string path, string content);
    bool FileExists(string path);
    void MoveFile(string sourcePath, string destinationPath, bool overwrite);
    void DeleteFile(string path);
}

/// <summary>
/// Implémentation portable fondée sur les API System.IO de .NET.
/// </summary>
public sealed class ProjectFileSystem : IProjectFileSystem
{
    public string CreateTemporaryPath(string destinationPath)
    {
        var fullDestinationPath = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(fullDestinationPath)
            ?? throw new IOException("Le répertoire de destination est introuvable.");
        var fileName = Path.GetFileName(fullDestinationPath);
        return Path.Combine(directory, $"{fileName}.tmp-{Guid.NewGuid():N}");
    }

    public void WriteAllTextAndFlush(string path, string content)
    {
        using var timing = InteractionPerformance.Measure("Save.WriteAndFlush");
        InteractionPerformance.Mark("Save.FileWrite.Begin");
        using var stream = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            // Buffer the small UTF-8 writes, then make the complete temporary
            // durable with Flush(true) below, before Document.Save renames it.
            FileOptions.None);
        using (var writer = new StreamWriter(
            stream,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            bufferSize: 4096,
            leaveOpen: true))
        {
            writer.Write(content);
            writer.Flush();
        }

        InteractionPerformance.Mark("Save.FileWrite.End");
        using (InteractionPerformance.Measure("Save.FinalFlush")) stream.Flush(flushToDisk: true);
        InteractionPerformance.Mark("Save.FinalFlush.End");
    }

    public bool FileExists(string path) => File.Exists(path);

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Move(sourcePath, destinationPath, overwrite);

    public void DeleteFile(string path) => File.Delete(path);
}
