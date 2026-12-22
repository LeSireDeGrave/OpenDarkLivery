// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private OdlProjectSession? _odlSession;
    private bool _odlIoBusy;
    private OdlProjectSession OdlSession => _odlSession ??= new((Document)_viewModel!.Document);
    internal Func<bool, string?, Task<string?>>? OdlPathPickerForTests { get; set; }
    internal Func<string, string, Task<bool>>? OdlConfirmForTests { get; set; }
    internal Func<string, string, Task>? OdlMessageForTests { get; set; }
    internal Task OdlLastOperation { get; private set; } = Task.CompletedTask;
    private void RunOdlSave(bool saveAs) => OdlLastOperation = SaveDocumentAsync(saveAs);
    private void SetOdlBusy(bool busy)
    {
        _odlIoBusy = busy; IsEnabled = !busy;
        if(!busy)_workshops.Frame?.ResumeClose();
        foreach (var descriptor in UiCommands.Commands)
            if (descriptor.Command is ViewModels.UiCommand command) command.RaiseCanExecuteChanged();
        UpdateWindowTitle();
    }
    private Task OdlMessage(string title, string text) => OdlMessageForTests?.Invoke(title, text) ?? (_workshops.Active??this).ShowMessage(title, text);
    private static readonly FilePickerFileType OdlFiles = new("Projet OpenDarkLivery (.odl)") { Patterns = new[] { "*.odl" } };
    private static readonly FilePickerFileType LayeredFiles = new("Photoshop PSD / GIMP XCF") { Patterns = ["*.psd", "*.xcf"] };

    private async Task<string?> PickOdlPathAsync(bool save, string? current, bool includeArtwork = false)
    {
        if (OdlPathPickerForTests != null) return await OdlPathPickerForTests(save, current);
        if (save)
        {
            var file = await (_workshops.Active ?? this).StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = OdlSession.SourceV1 != null ? "Conversion V1 → V2 : choisir un autre fichier (V2 illisible par l'application V1)"
                    : _viewModel?.Document is Document { LayeredSource: not null } ? "Enregistrer le projet ODL V4"
                    : _viewModel?.Document is Document { Livery: not null } ? "Enregistrer la livrée ODL" : "Enregistrer le projet ODL V2",
                SuggestedFileName = current == null ? "projet.odl" : Path.GetFileNameWithoutExtension(current) + (OdlSession.RecoverySource != null ? "-repare" : OdlSession.SourceV1 == null ? "" : "-v2") + ".odl",
                FileTypeChoices = new[] { OdlFiles }, DefaultExtension = "odl", ShowOverwritePrompt = false
            });
            return file?.TryGetLocalPath();
        }
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = includeArtwork ? "Ouvrir un projet ODL, DDS, PSD ou XCF" : "Ouvrir un projet ODL",
            FileTypeFilter = includeArtwork ? [new FilePickerFileType("Projets ODL, DDS, PSD, XCF") { Patterns = ["*.odl", "*.dds", "*.psd", "*.xcf"] },
                OdlFiles, LayeredFiles] : [OdlFiles],
            AllowMultiple = false
        });
        return files.Count == 1 ? files[0].TryGetLocalPath() : null;
    }
    private async Task<bool> ConfirmOdlOverwrite(string path)
    {
        var message = $"Ce fichier existe déjà.\nVoulez-vous le remplacer ?\n{Path.GetFileName(path)}";
        if (OdlConfirmForTests != null) return await OdlConfirmForTests("Remplacer le projet", message);
        var accepted = false;
        var dialog = new Window { Title = "Remplacer le fichier", Width = 520, Height = 240, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var yes = new Button { Content = "Oui", Name = "OdlOverwriteAccept" };
        var no = new Button { Content = "Non", Name = "OdlOverwriteCancel" };
        yes.Click += (_, _) => { accepted = true; dialog.Close(); };
        no.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 12,
            Children = { new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, yes, no } };
        dialog.Opened += (_, _) => no.Focus();
        await dialog.ShowDialog(_workshops.Active ?? this);
        return accepted;
    }

    private async Task OpenOdlProjectAsync(string path)
    {
        var opening=WorkshopTiming.Begin("open-project");
        if (_workshopEditorOpened && IsVisible)
        {
            await NewWorkshopTab().OpenOdlProjectAsync(path);
            return;
        }
        try
        {
            OdlLoadedFile prepared;
            SetOdlBusy(true);
            try
            {
                await _recoveryWrite;
                prepared = await OdlSession.PrepareOpenAsync(path);
                opening?.Mark("archive");
            }
            finally { SetOdlBusy(false); }
            if (!await ConfirmDiscardChangesAsync()) return;
            // Saving from the confirmation may have changed the selected file.
            SetOdlBusy(true);
            try
            {
                if (await OdlSession.FingerprintAsync(path) != prepared.Fingerprint)
                {
                    prepared = null!;
                    prepared = await OdlSession.PrepareOpenAsync(path);
                }
#if ODL_STUDIO_PRODUCT
                if(prepared.Project.Document.Livery is {Game:"studio3d",Vehicle:var key})
                {
                    _prepared007=null;
                    _unavailable007=null;
                    try { _prepared007=await Task.Run(()=>new StudioProfile(key,opening)); }
                    catch(Exception e) when(e is not OutOfMemoryException)
                    {
                        _unavailable007=(key,e.Message);
                        System.Diagnostics.Trace.TraceWarning("Profil Studio indisponible. {0}",e.Message);
                    }
                }
#endif
            }
            finally { SetOdlBusy(false); }
            OdlSession.AcceptOpen(path, prepared);
#if ODL_STUDIO_3D
            _preferBodyAtlasOnOpen = true;
#endif
            RefreshOpenedDocument();
            opening?.Mark("editor");
            CanvasViewport.CancelPendingImportedFit();
            RefreshDocumentBackground();
#if ODL_STUDIO_PRODUCT
            if(_studio007==null)
#endif
                Avalonia.Threading.Dispatcher.UIThread.Post(()=>opening?.Complete(new { view="2D" }),
                    Avalonia.Threading.DispatcherPriority.Background);
            _recentFiles.RecordUsed(path);
            if (_viewModel?.Document is Document { Livery: { } project } document)
            {
                try { await VerifyInstallationTemplate(document, project, LiveryGames.Get(project, Studio3dEnabled)); }
                catch (Exception error) { CreationHint(error.Message); }
            }
            if (OdlSession.Warning is { } warning) await OdlMessage("Compatibilité ODL", warning);
        }
        catch (Exception ex) { await OdlMessage("Ouverture ODL refusée", ex.Message); }
    }
}
