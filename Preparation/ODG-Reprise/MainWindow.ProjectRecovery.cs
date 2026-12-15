// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static string ProjectRecoveryDirectory => Path.Combine(CandidatePaths.DataDirectory, "project-recovery");
    private DispatcherTimer? _recoveryTimer;
    private OdlRecoveryCheckpoint? _recoveryCheckpoint;
    private Guid? _recoveryDocument;
    private bool _recoveryWriting;
    private Task _recoveryWrite = Task.CompletedTask;
    private bool _recoveryPrompt;
    private string? _recoveryError;
    private long _recoveryRevision;

    private void TrimRasterCaches()
    {
        _uvPaintCache = null;
        Views.DocumentImageControl.TrimCache();
        Views.RasterPaintLayerControl.TrimCache();
        SkiaSharp.SKGraphics.PurgeAllCaches();
    }

    private void TrackProjectRecovery(Document document)
    {
        if (!IsVisible && !_workshopShown) return;
        if (!document.IsModified || _recoveryDocument != document.OdlId) RetireProjectRecovery();
        if (!document.IsModified) return;
        _recoveryDocument = document.OdlId;
        _recoveryRevision++;
        ScheduleProjectRecovery();
    }

    private void ScheduleProjectRecovery(bool memoryRetry = false)
    {
        if (_recoveryTimer == null)
        {
            _recoveryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _recoveryTimer.Tick += (_, _) =>
            {
                _recoveryTimer.Stop();
                if (_recoveryWriting) ScheduleProjectRecovery();
                else _recoveryWrite = WriteProjectRecoveryAsync();
            };
        }
        _recoveryTimer.Interval = TimeSpan.FromSeconds(memoryRetry ? 30 : 2);
        if (!_recoveryTimer.IsEnabled) _recoveryTimer.Start();
    }

    private async Task WriteProjectRecoveryAsync()
    {
        if ((!IsVisible && !_workshopShown) || _viewModel?.Document is not Document { IsModified: true } document) return;
        if (_odlIoBusy)
        {
            ScheduleProjectRecovery();
            return;
        }
        var revision = _recoveryRevision;
        _recoveryWriting = true;
        var checkpoint = _recoveryCheckpoint;
        try
        {
            checkpoint = _recoveryCheckpoint ??= OdlRecoveryCheckpoint.Create(ProjectRecoveryDirectory);
            var snapshot = OdlGraphMapper.CaptureForSave(document);
            await checkpoint.WriteAsync(snapshot);
            if (_recoveryCheckpoint == checkpoint) SetProjectRecoveryError(null);
        }
        catch (Exception error) when (IsRecoveryError(error))
        {
            if (_recoveryCheckpoint == checkpoint) SetProjectRecoveryError(error.Message);
            if (error is RasterImportException { Kind: RasterImportFailure.Limit } && _recoveryDocument == document.OdlId)
            {
                TrimRasterCaches();
                ScheduleProjectRecovery(memoryRetry: true);
            }
        }
        finally
        {
            _recoveryWriting = false;
            if (_recoveryRevision != revision && _recoveryDocument == document.OdlId && document.IsModified) ScheduleProjectRecovery();
        }
    }

    private void RetireProjectRecovery()
    {
        _recoveryTimer?.Stop();
        var checkpoint = _recoveryCheckpoint;
        _recoveryCheckpoint = null;
        _recoveryDocument = null;
        if (checkpoint == null) return;
        try
        {
            checkpoint.Retire();
            SetProjectRecoveryError(null);
        }
        catch (Exception error) when (IsRecoveryError(error)) { SetProjectRecoveryError(error.Message); }
    }

    private void SetProjectRecoveryError(string? error)
    {
        _recoveryError = error;
        RecoverProjectMenu.Header = error == null ? "Récupérer un projet…" : "Récupération de projet interrompue…";
        ToolTip.SetTip(RecoverProjectMenu, error);
        if (error != null) Trace.TraceWarning("ODL project recovery: {0}", error);
    }

    private async Task OfferProjectRecoveryAsync(bool automatic)
    {
        if (_recoveryPrompt || _odlIoBusy || _viewModel?.Document is not Document document) return;
        _recoveryPrompt = true;
        try
        {
            string? error = null;
            foreach (var candidate in OdlRecoveryCheckpoint.Candidates(ProjectRecoveryDirectory))
            {
                var claim = OdlRecoveryCheckpoint.TryClaim(candidate.FullName);
                if (claim == null) continue;
                try
                {
                    OdlLoadedFile prepared;
                    try
                    {
                        SetOdlBusy(true);
                        await _recoveryWrite;
                        prepared = await OdlSession.PrepareOpenAsync(claim.Path);
                    }
                    catch (Exception failure) when (IsRecoveryError(failure)) { error = failure.Message; continue; }
                    finally { SetOdlBusy(false); }

                    if (!await ConfirmProjectRecoveryAsync(prepared.Project.Document.Title, candidate.LastWriteTime)) return;
                    if (!await ConfirmDiscardChangesAsync()) return;
                    RetireProjectRecovery();
                    OdlSession.Reset();
                    document.AdoptOdl(prepared.Project.Document, null);
                    // Keep the archived copy exclusively owned until save or discard.
                    _recoveryCheckpoint = claim;
                    claim = null;
                    _recoveryDocument = document.OdlId;
                    document.History.InvalidateSavePoint();
                    document.NotifyModified();
                    RefreshOpenedDocument();
                    RefreshDocumentBackground();
                    return;
                }
                finally { claim?.Dispose(); }
            }
            if (!automatic || error != null)
                await OdlMessage("Récupération de projet", error ?? _recoveryError ?? "Aucune copie de récupération disponible.");
        }
        catch (Exception error) when (IsRecoveryError(error)) { await OdlMessage("Récupération de projet", error.Message); }
        finally { _recoveryPrompt = false; }
    }

    private Task<bool> ConfirmProjectRecoveryAsync(string title, DateTime time)
    {
        var dialog = new Window
        {
            Name = "OdlRecoveryDialog", Title = "Récupérer un projet", Width = 480,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var resume = new Button { Name = "OdlRecoveryResume", Content = "Récupérer" };
        var later = new Button { Name = "OdlRecoveryLater", Content = "Plus tard", IsCancel = true };
        resume.Click += (_, _) => dialog.Close(true);
        later.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 14,
            Children =
            {
                WorkshopHeading(title, 18),
                new TextBlock
                {
                    Text = $"Copie automatique du {time:g}. Enregistrez le projet récupéré sous le nom de votre choix.",
                    TextWrapping = TextWrapping.Wrap
                },
                LiveryRow(resume, later)
            }
        };
        return dialog.ShowDialog<bool>(this);
    }

    private static bool IsRecoveryError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException or RasterImportException;
}
