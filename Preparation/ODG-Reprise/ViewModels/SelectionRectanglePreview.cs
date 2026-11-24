using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed class SelectionRectanglePreview
{
    private readonly List<IShape> _candidates = new();
    private readonly HashSet<IShape> _candidateSet = new();

    public IReadOnlyCollection<IShape> Candidates => _candidates;

    public bool Contains(IShape shape) => shape != null && _candidateSet.Contains(shape);

    public void Update(
        IEnumerable<IShape> shapes,
        double x,
        double y,
        double width,
        double height,
        double shapeMargin = 5)
    {
        if (shapes == null)
            throw new ArgumentNullException(nameof(shapes));

        _candidates.Clear();
        _candidateSet.Clear();
        var right = x + width;
        var bottom = y + height;

        foreach (var shape in shapes)
        {
            if (shape == null)
                continue;
            var bounds = shape.GetWorldBounds();
            if (shape is IGroupShape)
            {
                // Marquee selection uses visible geometry, not the structural
                // transform extent (which also includes hidden descendants).
                var visible = GroupHierarchy.VisibleLeaves(shape).Select(leaf => leaf.GetWorldBounds()).ToArray();
                if (visible.Length == 0) continue;
                bounds = new ShapeBounds(visible.Min(b => b.MinX), visible.Min(b => b.MinY),
                    visible.Max(b => b.MaxX), visible.Max(b => b.MaxY));
            }
            var minX = bounds.MinX;
            var minY = bounds.MinY;
            var maxX = bounds.MaxX;
            var maxY = bounds.MaxY;

            if (maxX + shapeMargin < x || minX - shapeMargin > right ||
                maxY + shapeMargin < y || minY - shapeMargin > bottom)
            {
                continue;
            }

            _candidates.Add(shape);
            _candidateSet.Add(shape);
            foreach (var leaf in GroupHierarchy.VisibleLeaves(shape)) _candidateSet.Add(leaf);
        }
    }

    public void Apply(ISelectionService selectionService, bool additive)
    {
        if (selectionService == null)
            throw new ArgumentNullException(nameof(selectionService));

        selectionService.ReplaceSelection(additive
            ? selectionService.GetSelectedShapes().Concat(_candidates)
            : _candidates);
        Clear();
    }

    internal void SetCandidates(IEnumerable<IShape> shapes)
    {
        Clear();
        foreach (var shape in shapes)
        {
            _candidates.Add(shape);
            foreach (var leaf in GroupHierarchy.VisibleLeaves(shape)) _candidateSet.Add(leaf);
            _candidateSet.Add(shape);
        }
    }

    public void Clear()
    {
        _candidates.Clear();
        _candidateSet.Clear();
    }
}
