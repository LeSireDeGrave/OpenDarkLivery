// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static readonly FilePickerFileType UvProfileFiles = new("Profil UV OpenDarkLivery") { Patterns = ["*.odluv"] };
    private WorkshopUvProfile? _uvProfile;
    private UvProfileKey? _uvProfileKey;
    private string? _uvProfileProjectPath;
    private Core.Persistence.OdlAttachment? _uvProfileEmbedded;
    private string? _uvProfileError;
    private readonly Dictionary<Guid, byte[]> _uvEntryPixels = new();
    private PixelSelection? _uvProfileIslands, _uvProfilePaintable;
    private bool _uvProfileCoverageComputed;
    private (RasterUvCoverage Resource, WorkshopUvProfile? Profile, PixelSelection Selection)? _uvPaintableFromMask;
    private (ImagePixels Source, int Width, int Height, RasterUvCoverage? Coverage)? _uvStandaloneMask;
    private (PixelSelection Source, ImagePixels Protection, PixelSelection Result)? _uvPaintableWithoutProtection;
    private (byte[]? Scope, byte[] Paintable, byte[] Result)? _uvCombinedLimit;
    private (byte[] Scope, WorkshopUvProfile? Profile, ImagePixels? Protection, byte[] Result)? _uvProtectedScope;
    private Guid? _lastUvProfileEntry;
    private PixelSelection? _lastUvProfileSelection;
    private UvEntryOrigin _uvSelectionOrigin;
    private bool _limitToPaintable;

    private WorkshopUvProfile? CurrentUvProfile(Document document, LiveryProject project)
    {
        var key = UvProfileKey.For(project, RasterSize(project));
        if (LiveryTextures.ArtworkGuide(document, project) == null) return null;
        if (_uvProfileKey == key && _uvProfileProjectPath == document.FilePath && _uvProfileEmbedded == document.EmbeddedUvProfile) return _uvProfile;
        _uvProfileError = null;
        try
        {
            if (document.EmbeddedUvProfile is { } embedded)
            {
                using var profile = new MemoryStream(embedded.Bytes, writable: false);
                SetLoadedUvProfile(key, WorkshopUvProfile.Read(profile, key));
            }
            else
            {
                var path = WorkshopUvProfile.LibraryPath(CandidatePaths.DataDirectory, key);
                if (!File.Exists(path)) path = FindCompanionUvProfile(document.FilePath, key);
                SetLoadedUvProfile(key, path != null ? WorkshopUvProfile.Read(path, key) : new(1, key, []));
            }
        }
        catch (Exception error) when (IsUvProfileError(error))
        {
            SetLoadedUvProfile(key, null);
            _uvProfileError = "Lecture du profil UV · " + error.Message;
        }
        _uvProfileProjectPath = document.FilePath;
        _uvProfileEmbedded = document.EmbeddedUvProfile;
        return _uvProfile;
    }

    private static string? FindCompanionUvProfile(string? projectPath, UvProfileKey key)
    {
        if (projectPath == null) return null;
        var exact = Path.ChangeExtension(projectPath, ".odluv");
        if (File.Exists(exact)) return exact;
        var directory = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        if (!Directory.Exists(directory)) return null;
        var candidates = Directory.EnumerateFiles(directory, "*.odluv").Take(17).ToArray();
        if (candidates.Length > 16)
            throw new InvalidDataException("Plus de 16 profils voisins. Importez le profil voulu ou donnez-lui le nom du projet.");
        var compatible = candidates.Where(path =>
        {
            try { return WorkshopUvProfile.ReadKey(path)?.Matches(key) == true; }
            catch (Exception error) when (IsUvProfileError(error)) { return false; }
        }).Take(2).ToArray();
        if (compatible.Length > 1)
            throw new InvalidDataException("Plusieurs profils voisins correspondent au projet. Importez celui à utiliser.");
        return compatible.SingleOrDefault();
    }

    private void SetLoadedUvProfile(UvProfileKey? key, WorkshopUvProfile? profile)
    {
        _uvProfileKey = key;
        _uvProfileProjectPath = (_viewModel?.Document as Document)?.FilePath;
        _uvProfile = profile;
        _uvEntryPixels.Clear();
        _uvProfileIslands = _uvProfilePaintable = _lastUvProfileSelection = null;
        _uvProfileCoverageComputed = false;
        _uvPaintableFromMask = null;
        _uvStandaloneMask = null;
        _uvPaintableWithoutProtection = null;
        _uvCombinedLimit = null;
        _uvProtectedScope = null;
        _lastUvProfileEntry = null;
        ClearUvHover();
    }

    private static bool IsUvProfileError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException;

    private byte[] EntryPixels(UvProfileEntry entry)
    {
        if (!_uvEntryPixels.TryGetValue(entry.Id, out var pixels))
            _uvEntryPixels[entry.Id] = pixels = entry.Mask.Decode();
        return pixels;
    }

    private PixelSelection ExpandUvEntry(WorkshopUvProfile profile, UvProfileEntry entry)
    {
        if (_lastUvProfileEntry == entry.Id && _lastUvProfileSelection != null) return _lastUvProfileSelection;
        var key = profile.Key;
        var coverage = new byte[checked(key.Width * key.Height)];
        entry.Mask.Apply(coverage, key.Width, EntryPixels(entry));
        _lastUvProfileEntry = entry.Id;
        return _lastUvProfileSelection = new(key.Width, key.Height, coverage);
    }

    private void StoreUvSelection(Document document, LiveryProject project, string name, UvEntryRole role)
    {
        if (_pixelSelection is not { } selection || selection.IsEmpty)
            throw new InvalidDataException("Sélectionnez une zone avant de la mémoriser.");
        var key = UvProfileKey.For(project, RasterSize(project));
        var profile = CurrentUvProfile(document, project) ?? throw new InvalidDataException(_uvProfileError ?? "Guide UV aligné requis.");
        if ((selection.Width, selection.Height) != (key.Width, key.Height))
            throw new InvalidDataException("La sélection appartient à une autre grille.");
        name = name.Trim();
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("Saisissez un nom pour cette zone.");
        var prior = profile.Entries.FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));
        var counterpart = role == UvEntryRole.Selection ? null : prior?.Counterpart;
        if (!ActiveUvIslandsMatch(document, project))
            throw new InvalidDataException("La carte UV ou le matériau a changé. Recréez la sélection.");
        var binding = role == UvEntryRole.Selection && _chosenUvIslands.Length != 0
            ? new UvIslandBinding(UvIslandAtlasBinding(document, project, profile), _chosenUvIslands.Select(item => item.Id).ToArray())
            : null;
        var entry = new UvProfileEntry(prior?.Id ?? Guid.NewGuid(), name, role, _uvSelectionOrigin,
            role == UvEntryRole.Selection ? UvEntryReview.Draft : UvEntryReview.LocallyReviewed,
            UvProfileMask.From(selection), counterpart, binding);
        var kept = profile.Entries.Where(item => item.Id != entry.Id)
            .Select(item => counterpart == null && item.Counterpart == entry.Id ? item with { Counterpart = null } : item);
        PersistUvProfile(profile with { Version = binding != null ? 2 : profile.Version, Entries = [.. kept, entry] });
    }

    private void RecallUvEntry(Document document, LiveryProject project, WorkshopUvProfile profile, UvProfileEntry entry)
    {
        var islands = entry.Islands == null ? [] : RestoreUvIslands(document, project, profile, entry.Islands);
        var stored = ExpandUvEntry(profile, entry);
        if (islands.Length != 0 && (UnionUvIslands(islands) is not { } rebuilt
            || !rebuilt.Coverage.AsSpan().SequenceEqual(stored.Coverage)))
            throw new InvalidDataException("Le masque enregistré ne correspond pas aux îlots identifiés.");
        SetPixelSelection(stored);
        _chosenUvIslands = islands;
        _chosenUvAtlas = entry.Islands?.Atlas;
        _uvSelectionOrigin = UvEntryOrigin.ProfileSelection;
        UseUvSelectionScope();
#if ODL_STUDIO_3D
        _refreshWorkshopUvSelection?.Invoke();
#endif
    }

    private byte[] ProtectRasterScope(Document document, LiveryProject project, (int Width, int Height) size, byte[] scope)
    {
        var profile = CurrentUvProfile(document, project);
        var protection = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
        if (protection == null && profile?.Entries.Any(entry => entry.Role == UvEntryRole.Protected) != true) return scope;
        if (_uvProtectedScope is { } known && ReferenceEquals(scope, known.Scope)
            && ReferenceEquals(profile, known.Profile) && ReferenceEquals(protection, known.Protection))
            return known.Result;
        var pixels = (byte[])scope.Clone();
        foreach (var entry in (profile?.Entries ?? []).Where(entry => entry.Role == UvEntryRole.Protected
            && entry.Review == UvEntryReview.LocallyReviewed))
        {
            var mask = entry.Mask;
            var decoded = EntryPixels(entry);
            for (var y = 0; y < mask.Height; y++)
            for (var x = 0; x < mask.Width; x++)
                if (decoded[y * mask.Width + x] != 0) pixels[(mask.Y + y) * size.Width + mask.X + x] = 0;
        }
        if (protection != null)
        {
            var alpha = RasterUvCoverage.ResizeAlpha(protection, size.Width, size.Height);
            for (var i = 0; i < pixels.Length; i++)
                if (alpha[i] != 0) pixels[i] = 0;
        }
        _uvProtectedScope = (scope, profile, protection, pixels);
        return pixels;
    }

    private void PersistUvProfile(WorkshopUvProfile profile)
    {
        profile.Write(WorkshopUvProfile.LibraryPath(CandidatePaths.DataDirectory, profile.Key));
        if (_viewModel?.Document is Document { Livery: { } project } document
            && (document.PortableModel != null || document.EmbeddedUvProfile != null)
            && profile.Key.Matches(UvProfileKey.For(project, RasterSize(project))))
        {
            var previous = document.EmbeddedUvProfile;
            var attachment = new Core.Persistence.OdlAttachment(profile.Encode());
            document.History.Push(new LiveryEdit("Enregistrer le profil UV dans le projet",
                () => document.EmbeddedUvProfile = attachment, () => document.EmbeddedUvProfile = previous));
        }
        SetLoadedUvProfile(profile.Key, profile);
        _uvProfileEmbedded = (_viewModel?.Document as Document)?.EmbeddedUvProfile;
        _uvProfileError = null;
    }

    private void PairUvEntries(WorkshopUvProfile profile, UvProfileEntry first, UvProfileEntry second)
    {
        if (first.Id == second.Id || first.Role == UvEntryRole.Selection || second.Role == UvEntryRole.Selection)
            throw new InvalidDataException("Choisissez deux repères de surface différents.");
        var entries = profile.Entries.Select(item =>
        {
            if (item.Id == first.Id) return item with { Counterpart = second.Id };
            if (item.Id == second.Id) return item with { Counterpart = first.Id };
            if (item.Counterpart == first.Id || item.Counterpart == second.Id) return item with { Counterpart = null };
            return item;
        }).ToArray();
        PersistUvProfile(profile with { Entries = entries });
    }

    private (PixelSelection? Islands, PixelSelection? Paintable) UvProfileCoverage(Document document, LiveryProject project)
    {
        if (CurrentUvProfile(document, project) is not { Entries.Length: > 0 } profile) return default;
        if (_uvProfileCoverageComputed) return (_uvProfileIslands, _uvProfilePaintable);
        _uvProfileIslands = Union(profile, entry => entry.Role is UvEntryRole.Island or UvEntryRole.Paintable);
        _uvProfilePaintable = Union(profile, entry => entry.Role == UvEntryRole.Paintable);
        _uvProfileCoverageComputed = true;
        return (_uvProfileIslands, _uvProfilePaintable);

        PixelSelection? Union(WorkshopUvProfile source, Func<UvProfileEntry, bool> include)
        {
            var areas = source.Entries.Where(entry => entry.Review == UvEntryReview.LocallyReviewed && include(entry)).ToArray();
            if (areas.Length == 0) return null;
            var key = source.Key;
            var selection = new byte[checked(key.Width * key.Height)];
            foreach (var area in areas) area.Mask.Apply(selection, key.Width, EntryPixels(area));
            ExcludeProfileProtection(source, selection);
            return new(key.Width, key.Height, selection);
        }
    }

    private void ExcludeProfileProtection(WorkshopUvProfile profile, byte[] coverage)
    {
        foreach (var area in profile.Entries.Where(entry => entry.Role == UvEntryRole.Protected && entry.Review == UvEntryReview.LocallyReviewed))
            area.Mask.Apply(coverage, profile.Key.Width, EntryPixels(area), subtract: true);
    }

    private PixelSelection? KnownPaintableSurfaces(Document document, LiveryProject project)
    {
        var fromProfile = UvProfileCoverage(document, project).Paintable;
        if (fromProfile != null) return WithoutSimulatorProtection(document, project, fromProfile);
        var size = RasterSize(project);
        var resource = GetUvCoverage(document, project, size);
        if (resource?.UsesMesh == true && RasterUvCoverage.CoverageResource(document, project).Resource is { } source)
        {
            if (_uvStandaloneMask is not { } standalone || !ReferenceEquals(standalone.Source, source)
                || (standalone.Width, standalone.Height) != size)
                _uvStandaloneMask = standalone = (source, size.Width, size.Height,
                    RasterUvCoverage.Load(document, project, null, size.Width, size.Height));
            resource = standalone.Coverage;
        }
        if (resource == null || resource.UsesMesh) return null;
        if (_uvPaintableFromMask is { } known && ReferenceEquals(known.Resource, resource) && ReferenceEquals(known.Profile, _uvProfile))
            return WithoutSimulatorProtection(document, project, known.Selection);
        var pixels = (byte[])resource.Pixels.Clone();
        if (_uvProfile is { } profile) ExcludeProfileProtection(profile, pixels);
        var result = new PixelSelection(size.Width, size.Height, pixels);
        _uvPaintableFromMask = (resource, _uvProfile, result);
        return WithoutSimulatorProtection(document, project, result);
    }

    private PixelSelection WithoutSimulatorProtection(Document document, LiveryProject project, PixelSelection candidate)
    {
        var protection = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
        if (protection == null) return candidate;
        if (_uvPaintableWithoutProtection is { } known && ReferenceEquals(known.Source, candidate)
            && ReferenceEquals(known.Protection, protection)) return known.Result;
        var protectedPixels = RasterUvCoverage.ResizeAlpha(protection, candidate.Width, candidate.Height);
        var result = (byte[])candidate.Coverage.Clone();
        for (var index = 0; index < result.Length; index++)
            if (protectedPixels[index] > 0) result[index] = 0;
        var selection = new PixelSelection(candidate.Width, candidate.Height, result);
        _uvPaintableWithoutProtection = (candidate, protection, selection);
        return selection;
    }

    private byte[] PaintableIntersection(byte[]? scope, PixelSelection paintable)
    {
        if (scope == null || ReferenceEquals(scope, paintable.Coverage)) return paintable.Coverage;
        if (_uvCombinedLimit is { } cached && ReferenceEquals(cached.Scope, scope)
            && ReferenceEquals(cached.Paintable, paintable.Coverage)) return cached.Result;
        var pixels = new byte[scope.Length];
        for (var index = 0; index < pixels.Length; index++) pixels[index] = Math.Min(scope[index], paintable.Coverage[index]);
        _uvCombinedLimit = (scope, paintable.Coverage, pixels);
        return pixels;
    }

    private void SelectPaintableSurfaces()
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document) return;
        if (KnownPaintableSurfaces(document, project) is not { } surface || surface.IsEmpty)
        { RasterStatus("Surfaces peinturables non vérifiées."); return; }
        MergePixelSelection(surface, Avalonia.Input.KeyModifiers.None, UvEntryOrigin.ProfileSelection);
        UseUvSelectionScope();
        RasterStatus("Surfaces peinturables sélectionnées.");
    }

    private void UseUvSelectionScope()
    {
        _rasterScope = RasterPaintScope.Selection;
        if (!RasterSelectionTool && _rasterScopeChoice != null)
            _rasterScopeChoice.SelectedIndex = (int)RasterPaintScope.Selection;
    }

    private Button CreateUvProfileButton()
    {
        var entries = new ComboBox { PlaceholderText = "Sélection ou surface mémorisée", MaxWidth = 350 };
        var partner = new ComboBox { PlaceholderText = "Surface correspondante", MaxWidth = 350 };
        var name = new TextBox { PlaceholderText = "Nom de la sélection", MaxLength = 90 };
        AutomationProperties.SetName(name, "Nom de la sélection UV");
        var role = new ComboBox { SelectedIndex = 0, ItemsSource = new[]
        {
            "Sélection personnalisée", "Îlot relu localement", "Surface peinturable vérifiée", "Zone protégée vérifiée"
        } };
        var status = WorkshopSecondary("");
        var save = new Button { Content = "Mémoriser la sélection" };
        var details = WorkshopSecondary("");
        var recall = WorkshopButton("Rappeler", () => Run((document, project, profile) =>
        {
            if (entries.SelectedItem is not UvProfileEntry entry) return;
            RecallUvEntry(document, project, profile, entry);
            status.Text = "Sélection rappelée.";
        }));
        var manage=LiveryRow(WorkshopButton("Renommer",()=>Run((_,_,profile)=>
        {
            if(entries.SelectedItem is not UvProfileEntry {Role:UvEntryRole.Selection} item)return;
            var next=name.Text?.Trim();
            if(string.IsNullOrEmpty(next)||profile.Entries.Any(e=>e.Id!=item.Id&&string.Equals(e.Name,next,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Choisissez un nom unique.");
            PersistUvProfile(profile with {Entries=profile.Entries.Select(e=>e.Id==item.Id?e with {Name=next}:e).ToArray()});
            RefreshEntries();
        })),WorkshopButton("Supprimer",()=>Run((_,_,profile)=>
        {
            if(entries.SelectedItem is not UvProfileEntry {Role:UvEntryRole.Selection} item)return;
            PersistUvProfile(profile with {Entries=profile.Entries.Where(e=>e.Id!=item.Id).ToArray()});
            RefreshEntries();
        })));
        var combine=LiveryRow(new[]{"Ajouter","Soustraire","Intersection"}.Select((label,index)=>
            WorkshopButton(label,()=>Run((_,_,profile)=>
            {
                if(entries.SelectedItem is UvProfileEntry item && _pixelSelection is {} current)
                    SetPixelSelection(current.Combine(ExpandUvEntry(profile,item),(PixelSelectionOperation)(index+1)));
            }))).ToArray());
        var pair = WorkshopButton("Associer les deux repères", () => Run((_, _, profile) =>
        {
            if (entries.SelectedItem is not UvProfileEntry first || partner.SelectedItem is not UvProfileEntry second) return;
            PairUvEntries(profile, first, second);
            RefreshEntries();
            status.Text = "Correspondance mémorisée.";
        }));
        save.Click += (_, _) => Run((document, project, _) =>
        {
            StoreUvSelection(document, project, name.Text ?? "", (UvEntryRole)Math.Max(0, role.SelectedIndex));
            RefreshEntries();
            status.Text = "Sélection enregistrée dans la bibliothèque.";
        });
        role.SelectionChanged += (_, _) => save.Content = role.SelectedIndex <= 0 ? "Mémoriser la sélection" : "Confirmer la zone et mémoriser";
        entries.SelectionChanged += (_, _) =>
        {
            if (entries.SelectedItem is not UvProfileEntry entry) return;
            name.Text = entry.Name;
            role.SelectedIndex = (int)entry.Role;
            partner.SelectedItem = _uvProfile?.Entries.FirstOrDefault(item => item.Id == entry.Counterpart);
            details.Text = $"{EntryOriginLabel(entry.Origin)} · {(entry.Review == UvEntryReview.LocallyReviewed ? "Revue locale" : "Sélection de travail")}";
        };
        var content = new StackPanel { Width = 370, Spacing = 6, Children =
        {
            WorkshopHeading("Profil UV du véhicule", 15),
            entries, details, recall, combine, name, role, save, manage, partner, pair,
            LiveryRow(WorkshopButton("Importer et remplacer…", () => _ = TransferUvProfile(false, status, RefreshEntries)),
                WorkshopButton("Exporter…", () => _ = TransferUvProfile(true, status, RefreshEntries))),
            status
        } };
        var flyout = new Flyout { Content = content };
        flyout.Opening += (_, _) => { status.Text = ""; RefreshEntries(); };
        return new Button { Content = "Profil UV", Flyout = flyout, Margin = new Thickness(0, 0, 6, 4) };

        void RefreshEntries()
        {
            if (_viewModel?.Document is not Document { Livery: { } project } document) return;
            var current = CurrentUvProfile(document, project);
            var items = (current?.Entries ?? []).OrderBy(entry => entry.Name).ToArray();
            var previousId = (entries.SelectedItem as UvProfileEntry)?.Id;
            entries.ItemsSource = items;
            partner.ItemsSource = items.Where(entry => entry.Role != UvEntryRole.Selection).ToArray();
            entries.ItemTemplate = partner.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<UvProfileEntry>(
                (entry, _) => LiveryLabel(entry?.Name ?? ""));
            entries.SelectedItem = items.FirstOrDefault(entry => entry.Id == previousId);
            if (_uvProfileError != null) status.Text = _uvProfileError;
        }

        void Run(Action<Document, LiveryProject, WorkshopUvProfile> act)
        {
            if (_viewModel?.Document is not Document { Livery: { } project } document) return;
            try
            {
                var profile = CurrentUvProfile(document, project) ?? throw new InvalidDataException(_uvProfileError ?? "Guide UV aligné requis.");
                act(document, project, profile);
            }
            catch (Exception error) when (IsUvProfileError(error)) { status.Text = error.Message; }
        }
    }

    private async Task TransferUvProfile(bool export, TextBlock status, Action refresh)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document) return;
        var key = UvProfileKey.For(project, RasterSize(project));
        try
        {
            if (export)
            {
                var profile = CurrentUvProfile(document, project);
                if (profile is not { Entries.Length: > 0 }) { status.Text = "Mémorisez une sélection avant l’export."; return; }
                var output = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Exporter le profil UV indépendant", SuggestedFileName = "Profil-UV", DefaultExtension = "odluv",
                    FileTypeChoices = [UvProfileFiles]
                });
                if (output?.TryGetLocalPath() is not { } path) return;
                await Task.Run(() => profile.Write(path));
                status.Text = "Profil UV exporté.";
            }
            else
            {
                var input = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Importer et remplacer le profil UV de ce véhicule", FileTypeFilter = [UvProfileFiles]
                });
                if (input.SingleOrDefault()?.TryGetLocalPath() is not { } path) return;
                var profile = await Task.Run(() => WorkshopUvProfile.Read(path, key));
                if (document.Livery == null || !key.Matches(UvProfileKey.For(document.Livery, RasterSize(document.Livery)))) return;
                PersistUvProfile(profile with { Key = key });
                refresh();
                if (RasterActive && _rasterScope == RasterPaintScope.Uv) RefreshRasterScopeStatus();
                status.Text = "Profil UV importé pour ce véhicule.";
            }
        }
        catch (Exception error) when (IsUvProfileError(error)) { status.Text = error.Message; }
    }

    private static string EntryOriginLabel(UvEntryOrigin origin) => origin switch
    {
        UvEntryOrigin.WireframeAssisted => "Tracé assisté sur filaire",
        UvEntryOrigin.ConfirmedMesh => "Maillage UV confirmé",
        UvEntryOrigin.CoverageMask => "Masque de couverture",
        UvEntryOrigin.ProfileSelection => "Sélection issue du profil",
        _ => "Sélection manuelle"
    };
}
