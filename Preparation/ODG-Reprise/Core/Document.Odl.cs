// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Core;

public sealed partial class Document
{
    internal Guid OdlId { get; private set; } = Guid.NewGuid();
    internal LiveryProject? Livery { get; set; }
    internal FinishSet? Finishes { get; set; }
    internal string LiveryName => string.IsNullOrWhiteSpace(Livery?.Identity?.Name) ? Title : Livery.Identity.Name.Trim();
    internal OdlAttachment? PortableModel { get; set; }
    internal OdlAttachment? EmbeddedUvProfile { get; set; }
    internal StudioAtlases? StudioAtlases { get; set; }
    internal StudioPresentation? Presentation { get; set; }
    internal BlenderLink? BlenderLink { get; set; }
    internal ShapeBounds? RasterChangeBounds { get; set; }
    internal bool PresentationOnlyChange { get; set; }
    internal LayeredSource? LayeredSource { get; set; }
    internal string[] BrowserFolders { get; set; } = [];
    internal Dictionary<string, int> BrowserFolderSlots { get; set; } = new(StringComparer.Ordinal);
    internal TransformLinks TransformationLinks { get; set; } = TransformLinks.Empty;
    internal Dictionary<string, byte[]> OdlOriginalImages { get; private set; } = new();
    internal Dictionary<Guid, OdlOriginalImage> OdlOriginalImageObjects { get; private set; } = new();

    // Called only after the detached graph and every resource have been validated.
    internal void AdoptOdl(Document prepared, string? path, bool keepGuides = false)
    {
        using var batch = DeferStateChanges();
        NewFromImport(prepared);
        foreach (var guide in prepared.Guides)
        {
            if (keepGuides) guide.Changed -= prepared.OnGuideChanged;
            Guides.Add(keepGuides ? guide : WorkspaceGuideData.FromGuide(guide).ToGuide());
        }
        Created = prepared.Created;
        _modified = prepared.Modified;
        OdlId = prepared.OdlId;
        Livery = prepared.Livery;
        Finishes = prepared.Finishes; GlobalColors=prepared.GlobalColors; InkWarning=prepared.InkWarning;
#if ODL_INTEGRATION_007B
        Links007B = prepared.Links007B;
#endif
        PortableModel = prepared.PortableModel;
        EmbeddedUvProfile = prepared.EmbeddedUvProfile;
        StudioAtlases = prepared.StudioAtlases;
        Presentation = prepared.Presentation;
        BlenderLink = prepared.BlenderLink;
        LayeredSource = prepared.LayeredSource;
        BrowserFolders = prepared.BrowserFolders;
        BrowserFolderSlots = prepared.BrowserFolderSlots;
        TransformationLinks = prepared.TransformationLinks;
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
    internal sealed record AtlasState(Entry[] Undo, Entry[] Redo, long Current);

    internal AtlasState CaptureAtlasState() => new(_undoStack.ToArray(), _redoStack.ToArray(), _currentStateId);

    internal void RestoreAtlasState(AtlasState state)
    {
        _undoStack.Clear();
        _undoStack.AddRange(state.Undo);
        _redoStack.Clear();
        _redoStack.AddRange(state.Redo);
        _currentStateId = state.Current;
        _saveStateId = -1;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal long? OdlPendingSave { get; set; }
    internal long OdlState => _currentStateId;
    internal void MarkSavePoint(long state)
    {
        EnsureNoContractMutation();
        _saveStateId = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
