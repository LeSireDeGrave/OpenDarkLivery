// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private enum GuidedRepair { Cancel, Retry, Manual }

    private static string SaveGuidedChoice(Document document, LiveryProject project, GuidedDeliveryChoice choice)
    {
        try { LiveryGuideJournal.SaveDeliveryChoice(document.OdlId, project, choice); return ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "\nLa destination n'a pas pu être mémorisée : " + ex.Message; }
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Document, ResourceRecovery> _resourceRecovery = new();

    private List<string> GuidedResourceIssues(Document document, LiveryProject project, LiveryGameProfile profile)
    {
        var (resourceProject, resourceProfile) = GuidedInstallationPolicy.ResourceTarget(project, profile);
        var issues = CheckLivery(document, resourceProject, resourceProfile, out _, out _);
        if (_resourceRecovery.TryGetValue(document, out var recovery) && recovery.Project == project &&
            recovery.State == ResourceRecoveryState.Incompatible && recovery.Issue is { } issue)
            issues.Add(issue);
        return issues;
    }

    private async Task<GuidedRepair> OfferGuidedRepair(Document document, LiveryProject project,
        LiveryGameProfile profile, IReadOnlyList<string> issues)
    {
        var vehicle = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
        var page = new Ams2Page(this, vehicle.Label, profile.Name);
        page.Step(0);
        page.Back.IsVisible = false;
        page.Content.Children.Add(WorkshopHeading("Vérifier la livrée", 18));
        foreach (var issue in issues) page.Content.Children.Add(Ams2Page.Line("warning", LiveryLabel(issue)));
        page.Content.Children.Add(LiveryLabel("Renseignez les ressources signalées. L'assistant reprendra automatiquement la vérification."));
        page.Next.Content = "Vérifier le gabarit et les ressources";
        var result = GuidedRepair.Cancel;
        page.Next.Click += (_, _) => { result = GuidedRepair.Retry; page.Dialog.Close(true); };
        page.Manual = () => { result = GuidedRepair.Manual; page.Dialog.Close(true); };
        await page.Dialog.ShowDialog<bool>(this);
        if (result == GuidedRepair.Retry && ReferenceEquals(document, DeliveryDocument))
        {
            await EditLiveryMaterialsAsync(guidedRepair: true);
            if (ReferenceEquals(document.Livery, project)) return GuidedRepair.Cancel;
        }
        return result;
    }

    private async Task<LiveryProject> VerifyInstallationTemplate(Document document, LiveryProject project, LiveryGameProfile profile)
    {
        if (GuidedInstallationPolicy.Route(profile) == GuidedInstallRoute.None) return project;
        _resourceRecovery.Remove(document);
        var structural = CheckLivery(document, project, profile, out var regions, out var protection, checkNative: false);
        var (verificationProject, verificationProfile) = GuidedInstallationPolicy.ResourceTarget(project, profile);
        var nativeIssues = new List<string>();
        verificationProfile.Check(verificationProject, regions, protection, nativeIssues);
        if (structural.Count == 0 && project.LevelsPrepared && nativeIssues.Count == 0 &&
            (profile is not LeMansUltimateProfile || project.OfficialTemplateHash != null)) return project;
        ImagePixels? Embedded(Guid? id) => document.Layers.FirstOrDefault(layer => layer.Id == id) is { Shapes.Count: 1 } layer &&
            layer.Shapes[0] is ImageShape { AvailablePixels: { } pixels, Link: null, Clip: null } ? pixels : null;
        var guide = Embedded(project.GuideLayer);
        regions ??= Embedded(project.RegionLayer);
        protection ??= Embedded(project.ProtectedLayer);
        var car = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
        var registered = _workshopCatalog.Find(car);
        var recovery = await RunLiveryIo(() =>
        {
            ResourceRecovery result = new(ResourceRecoveryState.Unverified, project);
            ResourceRecovery? Try(ResourceReference? reference)
            {
                if (reference == null) return null;
                var candidate = ResourceRecovery.Resolve(project, profile, reference, guide, regions, protection);
                if (candidate.State == ResourceRecoveryState.Recoverable) return candidate;
                // A custom guide is not inherently incompatible. A matching guide with
                // conflicting mandatory resources is a demonstrated incompatibility.
                if (guide != null && ResourceRecovery.SamePixels(guide, reference.Guide)) result = candidate;
                return null;
            }
            try
            {
                if (Try(ResourceRecovery.Registered(registered, profile)) is { } known) return known;
                if (guide != null && structural.Count == 0 && profile is not LeMansUltimateProfile &&
                    LiveryInstallationPreflight.FromRegisteredResources(verificationProject, verificationProfile, registered, guide, regions, protection) is { } prior)
                    return new ResourceRecovery(ResourceRecoveryState.Recoverable, prior with { AceEvo = project.AceEvo }, guide, regions, protection);
                var candidates = new List<string>();
                if (registered?.Template?.Path is { } path) candidates.Add(path);
                if (profile is Automobilista2Profile { Car: { OfficialPsdHash: { } hash } ams2 })
                    candidates.Add(Path.Combine(CandidatePaths.DataDirectory, "reiza-templates", hash, ams2.Template + ".psd"));
                candidates.AddRange(WorkshopCatalog.Discover(car, WorkshopCatalog.InstalledRoot(profile), _workshopCatalog.SearchDirectory));
                foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        if (Try(ResourceRecovery.Official(project, profile, car, candidate, registered)) is { } native)
                            return native;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            { /* The installation dialog retains the actual preflight errors and provides the repair command. */ }
            return result;
        });
        if (!ReferenceEquals(document.Livery, project) || !ReferenceEquals(DeliveryDocument, document))
            return project;
        if (recovery.State != ResourceRecoveryState.Recoverable)
        {
            _resourceRecovery.Add(document, recovery);
            return project;
        }
        var changes = new List<(ILayer Layer, ImageShape Image, IShape[] Before, bool New, bool WasLocked)>();
        Guid? Stage(Guid? id, string? hash, string name, bool visible, ImagePixels? pixels)
        {
            if (pixels == null) return id;
            if (LiveryTextures.TechnicalImage(document, id, hash) is { } current && current.ContentKey == pixels.ContentKey) return id;
            var layer = document.Layers.FirstOrDefault(layer => layer.Id == id);
            if (layer != null && (layer.Shapes.Count > 1 || layer.Shapes.Count == 1 && layer.Shapes[0] is not ImageShape { Link: null, Clip: null }))
                throw new InvalidDataException("Le calque technique contient des objets à préserver : " + name);
            var staged = StageTechnicalLayer(document, id, name, visible, pixels, changes, repairLock: true);
            changes[^1].Image.Resize(document.PageBounds.Width, document.PageBounds.Height);
            return staged;
        }
        var verified = recovery.Project with
        {
            GuideLayer = Stage(project.GuideLayer, project.GuideHash, "Guide UV", true, recovery.Guide) ?? project.GuideLayer,
            RegionLayer = Stage(project.RegionLayer, project.RegionHash, "Régions matériaux", false, recovery.Regions),
            ProtectedLayer = Stage(project.ProtectedLayer, project.ProtectedHash, "Éléments protégés", true, recovery.Protection)
        };
        LiveryBasePaint? Rebind(LiveryBasePaint? paint) =>
            paint != null && paint.ProtectionHash == project.ProtectedHash && paint.GuideHash == project.GuideHash &&
            BasePaint.Pixels(document, project with { Paint = paint }) != null
                ? paint with { ProtectionHash = verified.ProtectedHash } : paint;
        if (verified.ProtectedHash != project.ProtectedHash)
            verified = verified with { Paint = Rebind(project.Paint), PaintCopies = project.PaintCopies?.Select(paint => Rebind(paint)!).ToArray() };
        verified.Validate();
        if (verified == project && changes.Count == 0) return project;
        void Apply(bool forward)
        {
            using var batch = document.DeferStateChanges();
            foreach (var change in changes)
            {
                if (forward && change.New) document.AddLayer(change.Layer);
                change.Layer.IsLocked = forward || change.WasLocked;
                change.Layer.Shapes.Clear();
                if (forward) change.Layer.Shapes.Add(change.Image);
                else foreach (var shape in change.Before) change.Layer.Shapes.Add(shape);
                if (!forward && change.New) document.RemoveLayer(change.Layer);
            }
            document.Livery = forward ? verified : project;
        }
        document.History.Push(new LiveryEdit("Récupération automatique des ressources", () => Apply(true), () => Apply(false)));
        OdlSession.PreserveRecoverySource();
        RedrawShapes();
        return verified;
    }
}
