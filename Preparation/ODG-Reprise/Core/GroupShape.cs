// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public class GroupShape : IGroupShape
{
    private static long _nameCounter;
    private readonly ObservableCollection<IShape> _children = new();
    private readonly List<Point> _noGeometry = new();
    private string _name;
    private bool _isSelected;
    private readonly ShapeVisualStyle _visualStyle = ShapeVisualStyle.HistoricalDefault(ShapeType.Group);
    private Func<bool>? _isCloneSource;
    internal void AttachCloneSourceGuard(Func<bool> isSource) => _isCloneSource = isSource;

    public GroupShape(IEnumerable<IShape> children, Guid? id = null, string? name = null)
    {
        Id = id ?? Guid.NewGuid();
        _name = string.IsNullOrWhiteSpace(name) ? $"Groupe {System.Threading.Interlocked.Increment(ref _nameCounter)}" : ValidateName(name);
        foreach (var child in children ?? throw new ArgumentNullException(nameof(children))) AddChild(child);
    }

    public DocumentAffine DocumentTransform { get => AffineGeometry.GetTransform(this); set => AffineGeometry.SetTransform(this, value); }
    // Native-coordinate pivot for the documentary affine canvas mode.
    public Point? AffinePivot { get; set; }
    public Guid Id { get; }
    public ShapeVisualStyle VisualStyle => _visualStyle;
    public string Name { get => _name; set => _name = ValidateName(value); }
    public ShapeType Type => ShapeType.Group;
    public IReadOnlyList<IShape> Children => _children;
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }
    public ShapeEditingLocks EditingLocks { get; set; }
    public bool IsFlattened { get; set; }
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            _isSelected = value;
            foreach (var leaf in _children.SelectMany(GroupHierarchy.Leaves)) leaf.IsSelected = value;
        }
    }
    public object? Tag { get; set; }
    public List<Point> Points => _noGeometry;
    public double PositionX { get => GetWorldBounds().CenterX; set => MoveTo(value, PositionY); }
    public double PositionY { get => GetWorldBounds().CenterY; set => MoveTo(PositionX, value); }
    public virtual double Width { get => GetWorldBounds().Width; set => throw new NotSupportedException("Utilisez l'interaction de resize hiérarchique."); }
    public virtual double Height { get => GetWorldBounds().Height; set => throw new NotSupportedException("Utilisez l'interaction de resize hiérarchique."); }
    public double RotationDegrees { get => 0; set => throw new NotSupportedException("La rotation d'un groupe est une transformation de ses descendants."); }

    public virtual ShapeBounds GetWorldBounds()
    {
        // Documentary/transform bounds must not depend on rendering visibility.
        // Visual effects are measured separately by the view, like leaf shadows.
        var bounds = _children.Select(shape => shape.GetWorldBounds()).ToArray();
        if (bounds.Length == 0) return default;
        return new ShapeBounds(bounds.Min(item => item.MinX), bounds.Min(item => item.MinY),
            bounds.Max(item => item.MaxX), bounds.Max(item => item.MaxY));
    }

    public void MoveTo(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) throw new ArgumentOutOfRangeException(nameof(x));
        Translate(x - PositionX, y - PositionY);
    }

    public virtual void Translate(double deltaX, double deltaY)
    {
        if (IsLocked) return;
        foreach (var child in _children) child.Translate(deltaX, deltaY);
    }

    public void Resize(double width, double height) =>
        throw new NotSupportedException("Utilisez GroupResizeInteraction sur les descendants du groupe.");
    public void Rotate(double deltaDegrees) =>
        throw new NotSupportedException("Utilisez GroupRotationInteraction sur les descendants du groupe.");
    public void SetRotationPivot(Point pivot) => throw new NotSupportedException("Le pivot collectif est temporaire.");
    public void ResetRotationPivot() { }

    public void AddChild(IShape child) => InsertChild(_children.Count, child);
    public void InsertChild(int index, IShape child)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (ReferenceEquals(child, this) || child is IGroupShape group && GroupHierarchy.Contains(group, this))
            throw new InvalidOperationException("Un groupe ne peut pas contenir un cycle.");
        if (_children.Contains(child)) throw new InvalidOperationException("Un enfant ne peut apparaître qu'une fois dans un groupe.");
        for (IGroupShape? owner = this; owner != null; owner = AffineGeometry.Parent(owner))
        {
            if (owner is GroupShape linkedGroup && linkedGroup._isCloneSource?.Invoke() == true &&
                !LinkedCloneService.SupportsSource(child))
                throw new InvalidOperationException("Une source de clone groupée ne peut pas contenir de clone ou de répétition.");
            if (owner is not DynamicArrayShape array) continue;
            if (ReferenceEquals(array, this))
            {
                if (_children.Count != 0) throw new InvalidOperationException("A dynamic array owns exactly one source.");
                DynamicArrayPolicy.Require(child, array.Parameters);
            }
            else DynamicArrayPolicy.Require(array.Source, array.Parameters, child);
        }
        if (GroupHierarchy.Depth(child) + 1 > IGroupShape.MaxNestingDepth)
            throw new InvalidOperationException($"La profondeur maximale est {IGroupShape.MaxNestingDepth}.");
        _children.Insert(index, child);
        AffineGeometry.SetParent(child, this);
    }
    public bool RemoveChild(IShape child)
    {
        if (!_children.Remove(child)) return false;
        if (ReferenceEquals(AffineGeometry.Parent(child), this)) AffineGeometry.SetParent(child, null);
        LinkedCloneShape.ReleaseProjections([child]);
        return true;
    }

    public virtual IShape Clone() => CloneWithIdentity(null);

    internal GroupShape CloneWithIdentity(Guid? id)
    {
        var copy = new GroupShape(_children.Select(child => child.Clone()), id, Name)
        { IsVisible = IsVisible, IsLocked = IsLocked, EditingLocks = EditingLocks, IsFlattened = IsFlattened, DocumentTransform = DocumentTransform, AffinePivot = AffinePivot };
        copy.VisualStyle.Opacity = VisualStyle.Opacity;
        TextPathService.RemapCopies(new[] { ((IShape)this, (IShape)copy) });
        LightBurnGraphicMetadata.Copy(this, copy);
        ExperimentalVectorizationMetadata.Copy(this, copy);
        return copy;
    }

    private static string ValidateName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Le nom du groupe est obligatoire.", nameof(value));
        if (value.Length > GeometryConstants.MaxShapeNameLength) throw new ArgumentOutOfRangeException(nameof(value));
        return value.Trim();
    }
}

public static class GroupHierarchy
{
    public static IEnumerable<IShape> Nodes(IShape node)
    {
        yield return node;
        if (node is IGroupShape group)
            foreach (var child in group.Children)
                foreach (var descendant in Nodes(child)) yield return descendant;
    }
    // Scene nodes keep arrays logical; canonical Leaves still exposes their single owned source.
    public static IEnumerable<IShape> LogicalLeaves(IShape node)
    {
        if (node is DynamicArrayShape || node is not IGroupShape) { yield return node; yield break; }
        foreach (var child in ((IGroupShape)node).Children)
            foreach (var leaf in LogicalLeaves(child)) yield return leaf;
    }
    public static IEnumerable<IShape> RenderLeaves(IShape node)
    {
        if (!node.IsVisible) yield break;
        if (node is DynamicArrayShape || node is not IGroupShape) { yield return node; yield break; }
        foreach (var child in ((IGroupShape)node).Children)
            foreach (var leaf in RenderLeaves(child)) yield return leaf;
    }
    public static IEnumerable<IShape> EnumerateLeafShapes(IShape node) => Leaves(node);

    public static IEnumerable<IShape> Leaves(IShape node)
    {
        if (node is not IGroupShape group) { yield return node; yield break; }
        foreach (var child in group.Children)
            foreach (var leaf in Leaves(child)) yield return leaf;
    }

    public static IEnumerable<IShape> VisibleLeaves(IShape node, bool ancestorsVisible = true)
    {
        if (!ancestorsVisible || !node.IsVisible) yield break;
        if (node is not IGroupShape group) { yield return node; yield break; }
        foreach (var child in group.Children)
            foreach (var leaf in VisibleLeaves(child, true)) yield return leaf;
    }

    public static bool IsEffectivelyLocked(IShape node, IEnumerable<IGroupShape> ancestors) =>
        node.IsLocked || ancestors.Any(group => group.IsLocked);

    public static bool Contains(IGroupShape parent, IShape candidate) =>
        parent.Children.Any(child => ReferenceEquals(child, candidate) || child is IGroupShape nested && Contains(nested, candidate));
    public static int Depth(IShape node) => node is IGroupShape group && group.Children.Count > 0
        ? 1 + group.Children.Max(Depth) : 0;
}
