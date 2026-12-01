// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task MakeStudioProjectPortable(Document document, LiveryProject project)
    {
        try
        {
            if (document.PortableModel != null || _liveryMesh?.Source is not { } source) return;
            if (!await ConfirmAsync("Rendre le projet autonome",
                "Confirmez que vous avez le droit d’incorporer le modèle, ses matériaux et ses textures au projet.",
                "Incorporer les ressources", 235) || document.Livery != project) return;
            var profile = CurrentUvProfile(document, project);
            if (profile == null && _uvProfileError != null) throw new InvalidDataException(_uvProfileError);
            var bundle = await Task.Run(source.Package);
            if (document.Livery != project || document.PortableModel != null) return;
            var embedded = profile == null ? null : new OdlAttachment(profile.Encode());
            var previous = document.EmbeddedUvProfile;
            document.History.Push(new LiveryEdit("Incorporer le modèle et ses ressources",
                () => { document.PortableModel = bundle; document.EmbeddedUvProfile = embedded; },
                () => { document.PortableModel = null; document.EmbeddedUvProfile = previous; }));
            ShowWorkshopToolbar(project);
        }
        catch (Exception error) { await OdlMessage("Projet autonome", error.Message); }
    }

    private async Task RelinkStudioProject(Document document, LiveryProject project)
    {
        try
        {
            if (project.Model is not { UvSet: { } set } model
                || await PickWorkshopFile("Retrouver le modèle et ses ressources", StudioModelFiles) is not { } path
                || document.Livery != project) return;
            var (mesh, asset) = await Task.Run(() =>
            {
                var source = StudioModel.Read(path);
                var candidate = source.Mesh(set, model.Material, model.UvConfirmed);
                if (candidate.Sha256 != model.Sha256) throw new InvalidDataException("Le modèle ou ses textures ne correspondent pas à l’empreinte du projet.");
                var file = WorkshopAsset.Read(path, "Modèle réassocié par son empreinte");
                if (file.Sha256 != source.FileSha256) throw new IOException("Le fichier a changé pendant sa lecture.");
                return (candidate, file);
            });
            if (document.Livery != project) return;
            var name = Path.GetFileName(path);
            if (document.FilePath is { } projectPath)
            {
                var relative = Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, Path.GetFullPath(path));
                if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    name = relative.Replace('\\', '/');
            }
            var updated = project with { Model = model with { Path = name } };
            _workshopCatalog.SaveModel(updated, asset);
            var bundle = document.PortableModel;
            var link = document.BlenderLink;
            document.History.Push(new LiveryEdit("Lier le modèle externe",
                () => { document.Livery = updated; document.PortableModel = null; document.BlenderLink = null; },
                () => { document.Livery = project; document.PortableModel = bundle; document.BlenderLink = link; }));
            _liveryMesh = mesh;
            _liveryMeshDocument = document.OdlId;
            _workshopRecovery = null;
            OpenWorkshopPreview(document, updated, mesh, 1);
        }
        catch (Exception error) { await OdlMessage("Réassociation du modèle", error.Message); }
    }

    private static string? LinkedStudioModelPath(string? projectPath, string modelPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath)) return null;
        var root = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var parts = modelPath.Replace('\\', '/').Split('/');
        if (parts.Length > 0 && parts.All(part => part.Length > 0 && part is not ("." or "..") && !part.Contains(':')))
        {
            var relative = Path.Combine(root, Path.Combine(parts));
            if (File.Exists(relative)) return relative;
        }
        return parts[^1] is "" or "." or ".." || parts[^1].Contains(':') ? null : Path.Combine(root, parts[^1]);
    }
}
