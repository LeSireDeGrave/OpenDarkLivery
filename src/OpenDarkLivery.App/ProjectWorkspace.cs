// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using OpenDarkLivery.Core;
using OpenDarkLivery.Core.Persistence;

namespace OpenDarkLivery.App;

public enum UnsavedChoice { Save, Discard, Cancel }
public interface IProjectDialogs
{
    Task<string?> PickOpenAsync();
    Task<string?> PickSaveAsync(string suggestedName);
    Task<UnsavedChoice> ConfirmUnsavedAsync(string name);
    Task<bool> ConfirmOverwriteAsync(string path);
    Task ShowErrorAsync(string message);
}

public sealed class ProjectWorkspace
{
    private readonly ProjectFileStore _store;
    private readonly IProjectDialogs _dialogs;
    private ProjectFingerprint? _fingerprint;
    public LiveryDocument Document { get; private set; }
    public string? FilePath { get; private set; }
    public string DisplayName => FilePath == null ? "Sans titre" : Path.GetFileName(FilePath);
    public bool IsModified => !Document.History.IsAtSavePoint;
    public bool IsBusy { get; private set; }
    public string Message { get; private set; } = "Nouveau projet en mémoire.";
    public event EventHandler? Changed;
    public ProjectWorkspace(LiveryDocument document, ProjectFileStore store, IProjectDialogs dialogs)
    {
        Document = document; _store = store; _dialogs = dialogs;
        Document.Changed += OnDocumentChanged;
    }
    private void OnDocumentChanged(object? sender, EventArgs args) => Publish();
    private void Publish() => Changed?.Invoke(this, EventArgs.Empty);
    public Task<bool> NewAsync() => RunAsync("Nouveau projet…", async () =>
    {
        if (!await ConfirmReplacementAsync()) return false;
        Replace(new LiveryDocument(), null, null); Message = "Nouveau projet créé."; return true;
    });
    public Task<bool> OpenAsync() => RunAsync("Ouverture du projet…", async () =>
    {
        var path = await _dialogs.PickOpenAsync();
        if (path == null) return false;
        // Fully validate a separate candidate before touching the active document or save point.
        var loaded = await _store.LoadAsync(path);
        var candidate = LiveryDocument.FromSnapshot(loaded.Snapshot);
        if (!await ConfirmReplacementAsync()) return false;
        // Saving the active project in the confirmation may have updated this very file.
        if (await _store.GetFingerprintAsync(path) != loaded.Fingerprint)
        {
            loaded = await _store.LoadAsync(path);
            candidate = LiveryDocument.FromSnapshot(loaded.Snapshot);
        }
        Replace(candidate, Path.GetFullPath(path), loaded.Fingerprint);
        Message = "Projet ouvert : " + DisplayName; return true;
    });
    public Task<bool> SaveAsync(bool saveAs = false) => RunAsync("Enregistrement du projet…", () => SaveCoreAsync(saveAs));
    public Task<bool> ConfirmCloseAsync() => RunAsync("Vérification avant fermeture…", ConfirmReplacementAsync);

    private async Task<bool> ConfirmReplacementAsync()
    {
        if (!IsModified) return true;
        return await _dialogs.ConfirmUnsavedAsync(DisplayName) switch
        {
            UnsavedChoice.Discard => true,
            UnsavedChoice.Save => await SaveCoreAsync(false),
            _ => false
        };
    }
    private async Task<bool> SaveCoreAsync(bool saveAs)
    {
        var path = FilePath;
        var expected = _fingerprint;
        if (saveAs || path == null)
        {
            path = await _dialogs.PickSaveAsync(FilePath == null ? "Sans titre.odl" : Path.GetFileName(FilePath));
            if (path == null) return false;
            path = Path.GetFullPath(path);
            expected = await _store.GetFingerprintAsync(path);
            if (expected != null && !await _dialogs.ConfirmOverwriteAsync(path)) return false;
        }
        var document = Document;
        var snapshot = document.CaptureSnapshot();
        var state = document.History.CurrentStateId;
        var saved = await _store.SaveAsync(path, snapshot, expected);
        if (!ReferenceEquals(document, Document)) throw new InvalidOperationException("Le document actif a changé pendant la sauvegarde.");
        FilePath = path; _fingerprint = saved.Fingerprint;
        document.History.MarkSavePoint(state);
        Message = saved.Warning ?? "Projet enregistré : " + DisplayName;
        return true;
    }
    private void Replace(LiveryDocument document, string? path, ProjectFingerprint? fingerprint)
    {
        Document.Changed -= OnDocumentChanged;
        Document = document; FilePath = path; _fingerprint = fingerprint;
        Document.Changed += OnDocumentChanged;
    }
    private async Task<bool> RunAsync(string progress, Func<Task<bool>> operation)
    {
        if (IsBusy) return false;
        IsBusy = true; var previousMessage = Message; Message = progress; Publish();
        try
        {
            var success = await operation();
            if (!success) Message = previousMessage;
            return success;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            Message = ex.Message;
            await _dialogs.ShowErrorAsync(ex.Message);
            return false;
        }
        finally { IsBusy = false; Publish(); }
    }
}
