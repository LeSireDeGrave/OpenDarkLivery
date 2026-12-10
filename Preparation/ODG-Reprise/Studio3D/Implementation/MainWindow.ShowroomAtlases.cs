// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record AtlasEditorState(Document.AtlasEditor Editor, PixelSelection? Pixels, UvIslandCandidate[] Islands,
        string? Atlas, UvEntryOrigin Origin, RasterPaintScope Scope, IShape[] Vectors);

    private readonly ConditionalWeakTable<OdlAttachment, AtlasEditorState> _atlasEditors = new();
    private sealed record AtlasPreviewSize(int Width, int Height, WeakReference<StudioAtlasTexture> Texture);
    private readonly ConditionalWeakTable<OdlAttachment, AtlasPreviewSize> _atlasPreviews = new();
    private readonly ConditionalWeakTable<StudioModel, Dictionary<string, WeakReference<LiveryObjMesh>>> _atlasMeshes = new();

    private sealed record AtlasChoice(Guid? Id, string Label)
    {
        public override string ToString() => Label;
    }

    private Control StudioAtlasControls(Document document, LiveryProject project, StudioModel source)
    {
        var atlases = document.StudioAtlases;
        var choices = new[] { new AtlasChoice(null, AtlasName(project.Model!)) }
            .Concat(atlases?.Others.Select(atlas => new AtlasChoice(atlas.Id, AtlasName(atlas.Model))) ?? []).ToArray();
        var selector = new ComboBox { ItemsSource = choices, SelectedIndex = 0, MinWidth = 160 };
        ToolTip.SetTip(selector, "Chaque atlas retrouve sa sélection et son historique d’édition pendant cette session.");
        selector.SelectionChanged += async (_, _) =>
        {
            if (selector.SelectedItem is AtlasChoice { Id: { } id }
                && document.Livery is { } active && active.Model == project.Model
                && document.StudioAtlases?.Others.SingleOrDefault(a => a.Id == id) is { } next)
            {
                selector.SelectedIndex = 0;
                await ChangeStudioAtlas(document, active, source, next);
            }
        };
        var add = LiveryButton("Ajouter un atlas…", async () =>
        {
            if (document.Livery is { } active && active.Model == project.Model
                && await PickStudioAtlas(active, source, document.StudioAtlases) is { } choice)
                await ChangeStudioAtlas(document, active, source, newAtlas: choice);
        });
        add.IsEnabled = project.Model is { Material: not null, UvConfirmed: true };
        if (!add.IsEnabled) ToolTip.SetTip(add, "Sélectionnez un matériau précis et une carte UV valide.");
        return LiveryRow(LiveryLabel("Atlas actif"), selector, add);

        string AtlasName(LiveryModel model)
        {
            var name = model.Material is { } index ? source.AtlasMaterialLabel(index) : "Tous les matériaux";
            return $"{name} · TEXCOORD_{model.UvSet}";
        }
    }

    private async Task<(int Material, int Uv, int Width, int Height, bool OriginalTexture)?> PickStudioAtlas(LiveryProject project,
        StudioModel source, StudioAtlases? atlases)
    {
        var used = atlases?.Others.Select(a => a.Model.Material).Append(project.Model?.Material).ToHashSet()
            ?? [project.Model?.Material];
        var materials = Enumerable.Range(0, source.Materials.Count).Where(i => !used.Contains(i)
            && source.UvSets.Any(set => source.HasUsableAtlas(set, i))).ToArray();
        if (materials.Length == 0)
        {
            await OdlMessage("Ajouter un atlas", "Aucun autre matériau du modèle ne possède une carte UV exploitable.");
            return null;
        }
        var material = new ComboBox { ItemsSource = materials.Select(i => $"{i} · {source.AtlasMaterialLabel(i)}").ToArray(), SelectedIndex = 0 };
        var uv = new ComboBox();
        int[] maps = [];
        void SetMaps()
        {
            if (material.SelectedIndex < 0) return;
            maps = source.UvSets.Where(set => source.HasUsableAtlas(set, materials[material.SelectedIndex])).ToArray();
            uv.ItemsSource = maps.Select(map => $"TEXCOORD_{map}").ToArray();
            uv.SelectedIndex = Array.IndexOf(maps, source.Material(materials[material.SelectedIndex]).TextureUv);
            if (uv.SelectedIndex < 0) uv.SelectedIndex = 0;
        }
        SetMaps();
        material.SelectionChanged += (_, _) => SetMaps();
        var width = new NumericUpDown { Minimum = 1, Maximum = int.MaxValue, Increment = 64, Value = project.Width };
        var height = new NumericUpDown { Minimum = 1, Maximum = int.MaxValue, Increment = 64, Value = project.Height };
        var texture = new CheckBox { Content = "Conserver la texture d’origine sur un calque" };
        var dialog = new Window
        {
            Title = "Ajouter un atlas", Width = 480, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        (int Material, int Uv, int Width, int Height, bool OriginalTexture)? result = null;
        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(16), Spacing = 8, Children =
            {
                LiveryLabel("Matériau"), material, LiveryLabel("Carte UV"), uv, texture,
                LiveryRow(LiveryLabel("Largeur px"), width, LiveryLabel("Hauteur px"), height),
                LiveryRow(LiveryButton("Annuler", dialog.Close), LiveryButton("Créer et ouvrir l’atlas", () =>
                {
                    if (material.SelectedIndex < 0 || uv.SelectedIndex < 0) return;
                    result = (materials[material.SelectedIndex], maps[uv.SelectedIndex],
                        (int)(width.Value ?? project.Width), (int)(height.Value ?? project.Height), texture.IsChecked == true);
                    dialog.Close();
                }))
            }
        };
        await dialog.ShowDialog(this);
        return result;
    }

    private async Task ChangeStudioAtlas(Document document, LiveryProject project, StudioModel source,
        StudioAtlas? target = null, (int Material, int Uv, int Width, int Height, bool OriginalTexture)? newAtlas = null,
        bool initialPresentation = false)
    {
        if (_odlIoBusy || document.Livery != project || project.Model is not { } current) return;
        try
        {
            StopRasterTool();
            SetOdlBusy(true);
            var state = document.StudioAtlases;
            var activeId = state?.ActiveId ?? Guid.NewGuid();
            var profile = CurrentUvProfile(document, project);
            if (profile == null && _uvProfileError != null) throw new InvalidDataException(_uvProfileError);
            var payload = document.EmbeddedUvProfile ?? (profile == null ? null : new OdlAttachment(profile.Encode()));
            var held = new AtlasEditorState(document.HoldAtlasEditor(), _pixelSelection, _chosenUvIslands,
                _chosenUvAtlas, _uvSelectionOrigin, _rasterScope, _selectionService.GetSelectedShapes().ToArray());
            AtlasEditorState? resume = null;
            if (target != null) _atlasEditors.TryGetValue(target.Content, out resume);
            var meshes = _atlasMeshes.GetOrCreateValue(source);
            if (_liveryMesh is { } currentMesh) meshes[currentMesh.Sha256] = new(currentMesh);
            var (next, mesh, saved, id, asset) = await Task.Run(() =>
            {
                var previous = StudioAtlas.Capture(document, activeId, payload);
                var model = target?.Model ?? current with
                {
                    Material = newAtlas!.Value.Material, UvSet = newAtlas.Value.Uv, UseSourceTexture = newAtlas.Value.OriginalTexture
                };
                var fingerprint = source.BindingHash(model.UvSet!.Value, model.Material, true);
                var bound = meshes.TryGetValue(fingerprint, out var cached) && cached.TryGetTarget(out var existingMesh)
                    ? existingMesh : source.Mesh(model.UvSet.Value, model.Material);
                if (!bound.HasActiveUvs || target != null && target.Model.Sha256 != bound.Sha256)
                    throw new InvalidDataException("La carte UV ne correspond plus au modèle.");
                var metadata = model with { Sha256 = bound.Sha256, Path = current.Path };
                var prepared = resume != null ? Document.StageAtlasEditor(resume.Editor)
                    : target?.Open() ?? BuildStudioModelDocument(bound, metadata, newAtlas!.Value.Width, newAtlas.Value.Height);
                prepared.Livery = prepared.Livery! with { Model = metadata };
                if (resume != null) prepared.EmbeddedUvProfile = target!.Open().EmbeddedUvProfile;
                if (target == null)
                {
                    var key = UvProfileKey.For(prepared.Livery, RasterSize(prepared.Livery));
                    prepared.EmbeddedUvProfile = new OdlAttachment(new WorkshopUvProfile(1, key, []).Encode());
                }
                var linked = source.SourcePath != null ? WorkshopAsset.Read(source.SourcePath, "Atlas du modèle associé") : null;
                if (linked != null && linked.Sha256 != source.FileSha256)
                    throw new IOException("Le modèle a changé pendant le changement d’atlas.");
                return (prepared, bound, previous, target?.Id ?? Guid.NewGuid(), linked);
            });
            if (document.Livery != project) return;
            next.Title = document.Title;
            next.Author = document.Author;
            next.SetOdlMetadata(document.OdlId, document.Created, document.Modified);
            next.PortableModel = document.PortableModel;
            next.Presentation = document.Presentation;
            next.BlenderLink = document.BlenderLink;
            next.StudioAtlases = new(id, (state?.Others ?? []).Where(atlas => atlas.Id != id).Append(saved).ToArray());
            if (asset != null) _workshopCatalog.SaveModel(next.Livery!, asset);
            var rememberedLayout = _workshopLayout;
            var maximized = _workshopMaximizedPane;
            var camera = _activeWorkshop3d?.Camera;
            _atlasEditors.Add(saved.Content, held);
            meshes[mesh.Sha256] = new(mesh);
            DetachWorkshopPreview();
            document.AdoptOdl(next, document.FilePath, keepGuides: resume != null);
            if (!initialPresentation)
            {
                document.History.InvalidateSavePoint();
                document.NotifyModified();
            }
            _liveryMesh = mesh;
            _liveryMeshDocument = document.OdlId;
            SetLoadedUvProfile(null, null);
            RefreshOpenedDocument();
            if (camera is { } view) _activeWorkshop3d?.RestoreCamera(view);
            if (resume != null)
            {
                ((History)document.History).RestoreAtlasState(resume.Editor.History);
                SetPixelSelection(resume.Pixels);
                _chosenUvIslands = resume.Islands;
                _chosenUvAtlas = resume.Atlas;
                _uvSelectionOrigin = resume.Origin;
                _rasterScope = resume.Scope;
                _selectionService.ReplaceSelection(resume.Vectors);
                _refreshWorkshopUvSelection?.Invoke();
            }
            SetWorkshopLayout(rememberedLayout);
            if (rememberedLayout == 2 && maximized != null)
            {
                _workshopMaximizedPane = maximized;
                UpdateWorkshopLayout();
            }
        }
        catch (Exception error) { await OdlMessage("Atlas UV", error.Message); }
        finally { SetOdlBusy(false); }
    }

    private async Task PreferBodyAtlasOnOpen(Document document, LiveryProject project, LiveryObjMesh mesh)
    {
        if (project.Game != "studio3d" || mesh.Source is not { } source || document.StudioAtlases is not { } atlases
            || source.PreferredBodyMaterial() is not { } body || body == project.Model?.Material) return;
        if (atlases.Others.SingleOrDefault(atlas => atlas.Model.Material == body) is { } target)
            await ChangeStudioAtlas(document, project, source, target, initialPresentation: true);
    }

    private StudioAtlasTexture[] CaptureOtherStudioAtlases(Document document, StudioModel source,
        Views.LiveryPreviewControl? preview = null, Action<string>? notice = null)
    {
        var skins = new List<StudioAtlasTexture>();
        foreach (var atlas in document.StudioAtlases?.Others ?? [])
        {
            var model = atlas.Model;
            if (source.BindingHash(model.UvSet!.Value, model.Material, true) != model.Sha256)
                throw new InvalidDataException("Un atlas n’appartient pas au modèle associé.");
            var cached = preview == null ? null : _atlasPreviews.TryGetValue(atlas.Content, out var value) ? value : null;
            var other = cached == null ? atlas.Open() : null;
            var originalWidth = cached?.Width ?? other!.Livery!.Width;
            var originalHeight = cached?.Height ?? other!.Livery!.Height;
            if (preview == null)
            {
                skins.Add(Compose(other!, originalWidth, originalHeight));
                continue;
            }
            var size = preview.Quality.Texture(originalWidth, originalHeight, preview.RenderArea, preview.ScreenDensity,
                RasterMemoryBudget.CurrentBudget(), out var reduced);
            if (reduced) notice?.Invoke($"Mémoire disponible limitée · {source.AtlasMaterialLabel(model.Material!.Value)} affiché en {size.Width} × {size.Height}.");
            if (cached?.Texture.TryGetTarget(out var existing) == true && (existing.Width, existing.Height) == (size.Width, size.Height))
            {
                skins.Add(existing);
                continue;
            }
            var captured = Compose(other ?? atlas.Open(), size.Width, size.Height);
            _atlasPreviews.Remove(atlas.Content);
            _atlasPreviews.Add(atlas.Content, new(originalWidth, originalHeight, new(captured)));
            skins.Add(captured);

            StudioAtlasTexture Compose(Document materialDocument, int width, int height)
            {
                var project = materialDocument.Livery!;
                var material = model.Material!.Value;
                var alpha = source.Material(material).Alpha is "BLEND" or "MASK";
                var pixels = CaptureLiveryPaint(materialDocument, project,
                    LiveryTextures.TechnicalImage(materialDocument, project.ProtectedLayer, project.ProtectedHash),
                    width, height, null, preserveAlpha: alpha, applyUvPadding: preview == null,
                    previewArea: preview != null ? new Avalonia.PixelRect(0, 0, width, height) : null);
                return new(material, model.UvSet!.Value, width, height, pixels,
                    Channels: preview == null ? CaptureStudioChannels(materialDocument, project, width, height) : null);
            }
        }
        return skins.ToArray();
    }
}
