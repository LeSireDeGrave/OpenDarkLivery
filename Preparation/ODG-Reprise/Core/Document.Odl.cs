// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

public sealed partial class Document
{
    internal Guid OdlId { get; private set; } = Guid.NewGuid();
    internal LiveryProject? Livery { get; set; }
    internal LayeredSource? LayeredSource { get; set; }
    internal Dictionary<string, byte[]> OdlOriginalImages { get; private set; } = new();
    internal Dictionary<Guid, OdlOriginalImage> OdlOriginalImageObjects { get; private set; } = new();

    // Called only after the detached graph and every resource have been validated.
    internal void AdoptOdl(Document prepared, string? path)
    {
        using var batch = DeferStateChanges();
        NewFromImport(prepared);
        foreach (var guide in prepared.Guides)
            Guides.Add(new WorkspaceGuide(guide.Orientation, guide.PositionMm, guide.Id)
                { IsLocked = guide.IsLocked, IsVisible = guide.IsVisible });
        Created = prepared.Created;
        _modified = prepared.Modified;
        OdlId = prepared.OdlId;
        Livery = prepared.Livery;
        LayeredSource = prepared.LayeredSource;
        OdlOriginalImages = prepared.OdlOriginalImages;
        OdlOriginalImageObjects = prepared.OdlOriginalImageObjects;
        _filePath = path;
        History.Clear();
        IsModified = false;
        PublishStateChanged();
    }
    internal void SetOdlMetadata(Guid id, DateTime created, DateTime modified)
    { OdlId = id; Created = created; _modified = modified; }
    internal void CompleteOdlSave(string path, long state, DateTime modified, bool unrecordedChange = false)
    {
        _filePath = path;
        if (((History)History).OdlState == state && !unrecordedChange) _modified = modified;
        if (unrecordedChange) History.InvalidateSavePoint();
        else ((History)History).MarkSavePoint(state);
        PublishStateChanged();
    }
}

public sealed partial class History
{
    internal long? OdlPendingSave { get; set; }
    internal long OdlState => _currentStateId;
    internal void MarkSavePoint(long state)
    {
        EnsureNoContractMutation();
        _saveStateId = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
