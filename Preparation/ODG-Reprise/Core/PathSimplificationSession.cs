// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Existing document/Path snapshots and one history command; calculation never owns the live document.</summary>
public sealed class PathSimplificationSession
{
    private readonly IDocument document;
    private readonly ITypedPathShape path;
    private readonly IShapeStateSnapshot before;
    private readonly DocumentNodeLocation location;
    private readonly DocumentAffine matrix;
    private readonly PathCanonicalState canonical;
    private readonly ITypedPathShape copy;
    private readonly Guid[] protectedNodes;
    private readonly object gate = new();
    private PathSimplificationResult? latest;
    private volatile bool finished;
    public IShape Source => (IShape)path;

    public static string? UnavailableReason(IDocument document, IShape source)
    {
        if (source is LinkedCloneShape) return "Clone lié protégé : rompre le lien avant de simplifier.";
        if (source.VisualStyle.StainedGlass != null) return "Vitrail vivant protégé : la simplification exige un chemin natif autonome.";
        if (source is not PathShape and not CompoundPathShape) return "Sélectionnez un seul chemin natif (ou un chemin dans un groupe).";
        try
        {
            var location = ContourGeometry.ValidateSource(document, source);
            if (location.Ancestors.Any(g => g is DynamicArrayShape || g is GroupShape { IsFlattened: true } || g.VisualStyle.StainedGlass != null))
                return "Réseau ou composition finalisée protégé : sélectionner un chemin autonome.";
            if (document.Layers.SelectMany(l => l.Shapes).SelectMany(GroupHierarchy.Leaves)
                .OfType<ITextShape>().Any(t => t.PathBinding?.SupportId == source.Id))
                return "Ce chemin porte un texte lié : simplification refusée pour préserver cet autre objet.";
            return null;
        }
        catch (ContourToolException e) { return e.Message; }
    }
    public PathSimplificationSession(IDocument document, IShape source, IEnumerable<Guid>? protectedNodeIds = null)
    {
        if (UnavailableReason(document, source) is { } reason) throw new PathSimplificationException(reason);
        this.document = document; path = (ITypedPathShape)source;
        location = DocumentHierarchyLocator.Find(document, source)!;
        matrix = AffineGeometry.EffectiveTransform(source); matrix.Validate();
        before = ShapeStateCapture.Capture(source); canonical = PathCanonicalState.Capture(path);
        copy = (ITypedPathShape)source.Clone(); PathCanonicalState.Restore(copy, canonical);
        protectedNodes = protectedNodeIds?.Distinct().ToArray() ?? Array.Empty<Guid>();
    }
    public bool IsCurrent()
    {
        if (finished || UnavailableReason(document, Source) != null) return false;
        var current = DocumentHierarchyLocator.Find(document, Source);
        return current != null && ReferenceEquals(current.Layer, location.Layer) && ReferenceEquals(current.ParentGroup, location.ParentGroup) &&
            current.Index == location.Index && current.Ancestors.SequenceEqual(location.Ancestors) &&
            matrix == AffineGeometry.EffectiveTransform(Source) && before.StateEquals(ShapeStateCapture.Capture(Source)) &&
            canonical.Contours.Select(c => c.Transform).SequenceEqual(PathCanonicalState.Capture(path).Contours.Select(c => c.Transform));
    }
    public PathSimplificationResult Calculate(PathSimplificationOptions options, CancellationToken token = default)
    {
        lock (gate)
        {
            if (finished) throw new PathSimplificationException("Session annulée.");
            var result = PathSimplification.Calculate(copy, options, matrix, protectedNodes, token);
            token.ThrowIfCancellationRequested();
            return latest = result;
        }
    }
    public IShape Preview(PathSimplificationResult result, bool simplified)
    {
        if (!ReferenceEquals(result, latest) || finished) throw new PathSimplificationException("Aperçu périmé.");
        var preview = ((IShape)copy).Clone();
        PathCanonicalState.Restore((ITypedPathShape)preview, simplified ? result.State : canonical);
        preview.DocumentTransform = matrix;
        return preview;
    }
    public void Cancel() => finished = true;
    public void Apply(PathSimplificationResult result, Action<IReadOnlyList<IShape>>? select = null)
    {
        if (!ReferenceEquals(result, latest) || !result.CanApply || !IsCurrent())
            throw new PathSimplificationException("Aperçu périmé ou aucune réduction certifiée. Aucun changement appliqué.");
        // Validate the entire canonical result on a detached object before the one live mutation.
        var validation = (ITypedPathShape)Source.Clone(); PathCanonicalState.Restore(validation, result.State);
        finished = true;
        void Set(PathCanonicalState state)
        {
            PathCanonicalState.Restore(path, state);
            select?.Invoke(new[] { Source }); document.NotifyModified();
        }
        document.History.Push(new UndoableAction("Simplifier le chemin", () => Set(canonical), () => Set(result.State)));
    }
}
