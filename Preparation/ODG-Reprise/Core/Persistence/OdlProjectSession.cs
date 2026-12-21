// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using System.Text.Json;

namespace OpenDarkLivery.Candidate.Core.Persistence;

internal sealed class OdlProjectSession(Document document, OdlFileStore? store = null)
{
    private readonly OdlFileStore _store = store ?? new();
    private OdlFingerprint? _fingerprint;
    internal bool Busy { get; private set; }
    internal string? SourceV1 { get; private set; }
    internal string? RecoverySource { get; private set; }
    internal void PreserveRecoverySource() => RecoverySource = CurrentPath;
    internal string? CurrentPath { get; private set; }
    internal string? Warning { get; private set; }
    internal Task<OdlLoadedFile> PrepareOpenAsync(string path) => _store.LoadAsync(path);
    internal void AcceptOpen(string path, OdlLoadedFile prepared)
    {
        if (Busy) throw new InvalidOperationException("Opération projet en cours.");
        path = Path.GetFullPath(path);
        document.AdoptOdl(prepared.Project.Document, path);
        RecoverySource = null;
        CurrentPath = path; _fingerprint = prepared.Fingerprint;
        SourceV1 = prepared.Project.SchemaVersion == 1 ? path : null;
        Warning = SourceV1 == null ? null : "Projet V1 ouvert sans réécriture. Enregistrer sous un autre nom au format V2 ; l'application V1 ne peut pas lire V2.";
    }
    internal void Reset()
    { RecoverySource = SourceV1 = CurrentPath = Warning = null; _fingerprint = null; }

    internal async Task SaveAsync(string path, OdlFingerprint? expectedForSaveAs)
    {
        if (Busy) throw new InvalidOperationException("Opération projet en cours.");
        path = Path.GetFullPath(path);
        if (RecoverySource != null && SamePath(path, RecoverySource))
            throw new IOException("Enregistrez la livrée réparée sous un autre nom pour conserver son archive originale.");
        if (SourceV1 != null && SamePath(path, SourceV1))
            throw new IOException("Le projet V1 d'origine est protégé. Choisissez un autre nom pour enregistrer explicitement en V2.");
        Busy = true;
        var history = (History)document.History;
        var state = history.OdlState;
        history.OdlPendingSave = state;
        try
        {
            var snapshot = OdlGraphMapper.CaptureForSave(document);
            var expected = CurrentPath != null && SamePath(CurrentPath, path) ? _fingerprint : expectedForSaveAs;
            var saved = await _store.SaveAsync(path, snapshot, expected);
            var unrecordedChange = history.OdlState == state && !OdlArchive.Equivalent(
                JsonSerializer.SerializeToElement(snapshot.Scene, OdlArchive.Json),
                JsonSerializer.SerializeToElement(OdlGraphMapper.Capture(document, captureBlobs: false).Scene, OdlArchive.Json));
            document.CompleteOdlSave(path, state, snapshot.Scene.Modified, unrecordedChange);
            CurrentPath = path; RecoverySource = SourceV1 = null; _fingerprint = saved.Fingerprint; Warning = saved.Warning;
        }
        finally { history.OdlPendingSave = null; Busy = false; }
    }
    internal Task<OdlFingerprint?> FingerprintAsync(string path) => _store.GetFingerprintAsync(path);
    internal static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
