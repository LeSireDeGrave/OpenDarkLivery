// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>An autonomous master of existing Path geometry, published as a native path for node editing.
/// The owned path is not a document child and has no reference to its source.</summary>
internal sealed class VectorMasterShape : IShape
{
    internal ITypedPathShape Geometry { get; }
    internal IReadOnlyList<ITypedPathShape> Appearance { get; }
    internal bool IsComposed => Appearance.Count != 0;
    internal bool RequiresV31 => IsComposed || VisualStyle.StainedGlass != null;
    internal VectorMasterShape(ITypedPathShape ownedGeometry, IEnumerable<ITypedPathShape>? appearance = null)
    {
        if (ownedGeometry is not PathShape and not CompoundPathShape)
            throw new NotSupportedException("La Forme vectorielle accepte uniquement un chemin sans Vitrail.");
        Geometry = ownedGeometry;
        Appearance = Array.AsReadOnly((appearance ?? Array.Empty<ITypedPathShape>()).ToArray());
        if (Appearance.Any(p => !p.IsClosed || p.VisualStyle.StainedGlass != null))
            throw new ArgumentException("Apparence composée invalide.");
        Geometry.VisualStyle.FillColorAssigned += color =>
        {
            foreach (var region in Appearance) region.VisualStyle.FillColor = color;
        };
        DocumentTransform = ownedGeometry.DocumentTransform;
        ownedGeometry.DocumentTransform = DocumentAffine.Identity;
        IsFlattened = true;
    }

    internal static VectorMasterShape FromPath(ITypedPathShape source) => new(CopyPath(source));

    internal static ITypedPathShape CopyPath(ITypedPathShape source)
    {
        var copy = (ITypedPathShape)source.Clone();
        ((ShapeBase)copy).RestoreTransformState(((ShapeBase)source).CaptureTransformState());
        if (source is CompoundPathShape original && copy is CompoundPathShape compound)
            for (var i = 0; i < original.Contours.Count; i++)
                ((ShapeBase)compound.Contours[i]).RestoreTransformState(((ShapeBase)original.Contours[i]).CaptureTransformState());
        var style = source.VisualStyle.Clone();
        copy.VisualStyle.Stroke = style.Stroke;
        copy.VisualStyle.FillEnabled = style.FillEnabled;
        copy.VisualStyle.FillColor = style.FillColor;copy.VisualStyle.FillKey=style.FillKey;
        copy.VisualStyle.FillGradient = style.FillGradient;
        copy.VisualStyle.Opacity = style.Opacity;
        copy.VisualStyle.Shadow = style.Shadow;
        copy.VisualStyle.StainedGlass = style.StainedGlass;
        copy.Name = source.Name; copy.IsVisible = source.IsVisible; copy.IsLocked = source.IsLocked;
        copy.EditingLocks = source.EditingLocks; copy.IsSelected = source.IsSelected;
        copy.Tag = null;
        return copy;
    }

    internal ITypedPathShape ToPath()
    {
        if (IsComposed) throw new NotSupportedException("Une Forme vectorielle multirégion ne peut pas encore passer en chemin sans perdre ses couleurs.");
        return CopyGeometry();
    }

    // Publish ordinary vector nodes. The master is only an input value here;
    // no construction data or special editing contract survives in the result.
    internal IShape StandardGeometry(Guid? id = null)
    {
        if (!IsComposed)
            return LinkedCloneShape.WithIdentity(CopyGeometry(), id ?? Id);
        var regions = Appearance.Select(region =>
        {
            var path = CopyPath(region);
            path.VisualStyle.FillEnabled &= VisualStyle.FillEnabled;
            path.VisualStyle.StainedGlass = null;
            path.IsFlattened = true;
            return (IShape)path;
        }).ToArray();
        var outline = CopyPath(Geometry);
        outline.VisualStyle.FillEnabled = false;
        outline.VisualStyle.FillGradient = null;
        outline.VisualStyle.StainedGlass = null;
        outline.VisualStyle.Opacity = 1;
        outline.IsFlattened = true;
        var result = new GroupShape(regions.Append(outline), id ?? Id, Name)
        {
            DocumentTransform = DocumentTransform, IsVisible = IsVisible,
            IsLocked = IsLocked, EditingLocks = EditingLocks, IsFlattened = true,
            AffinePivot = RotationPivotMode == RotationPivotMode.Custom
                ? new Point(RotationPivotX, RotationPivotY) : null
        };
        result.VisualStyle.Opacity = VisualStyle.Opacity;
        LightBurnGraphicMetadata.Copy(this, result);
        return result;
    }

    internal ITypedPathShape CopyGeometry()
    {
        var copy = CopyPath(Geometry);
        copy.DocumentTransform = DocumentTransform;
        copy.IsFlattened = false;
        return copy;
    }

    // Detached projection uses the existing renderer, bounds and hit-test contracts.
    internal ITypedPathShape WorldProjection()
    {
        var copy = CopyGeometry();
        copy.DocumentTransform = AffineGeometry.EffectiveTransform(this);
        return copy;
    }

    public ShapeType Type => ShapeType.VectorMaster;
    public Guid Id => Geometry.Id;
    public ShapeVisualStyle VisualStyle => Geometry.VisualStyle;
    public DocumentAffine DocumentTransform { get => AffineGeometry.GetTransform(this); set => AffineGeometry.SetTransform(this, value); }
    public ReflectionState Reflection => Geometry.Reflection;
    public string Name { get => Geometry.Name; set => Geometry.Name = value; }
    public bool IsVisible { get => Geometry.IsVisible; set => Geometry.IsVisible = value; }
    public bool IsLocked { get => Geometry.IsLocked; set => Geometry.IsLocked = value; }
    public ShapeEditingLocks EditingLocks { get => Geometry.EditingLocks; set => Geometry.EditingLocks = value; }
    public bool IsFlattened { get => Geometry.IsFlattened; set => Geometry.IsFlattened = value; }
    public bool IsSelected { get => Geometry.IsSelected; set => Geometry.IsSelected = value; }
    public object? Tag { get; set; }
    public List<Point> Points => new(Geometry.Points);
    public double PositionX { get => Geometry.PositionX; set => ChangeGeometry(() => Geometry.PositionX = value); }
    public double PositionY { get => Geometry.PositionY; set => ChangeGeometry(() => Geometry.PositionY = value); }
    public double Width { get => Geometry.Width; set => Resize(value, Height); }
    public double Height { get => Geometry.Height; set => Resize(Width, value); }
    public double RotationDegrees { get => Geometry.RotationDegrees; set => ChangeGeometry(() => Geometry.RotationDegrees = value); }
    public RotationPivotMode RotationPivotMode => Geometry.RotationPivotMode;
    public double RotationPivotX => Geometry.RotationPivotX;
    public double RotationPivotY => Geometry.RotationPivotY;
    public double InitialWidth => Geometry.InitialWidth;
    public double InitialHeight => Geometry.InitialHeight;
    public void SetRotationPivot(Point pivot) => Geometry.SetRotationPivot(pivot);
    public void ResetRotationPivot() => Geometry.ResetRotationPivot();
    public void MoveTo(double x, double y) => ChangeGeometry(() => Geometry.MoveTo(x, y));
    public void Translate(double dx, double dy) => ChangeGeometry(() => Geometry.Translate(dx, dy));
    public void Resize(double width, double height)
    {
        if (!IsComposed) { Geometry.Resize(width, height); return; }
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0 ||
            width > GeometryConstants.MaxCoordinate * 2 || height > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(nameof(width), "Dimensions de Forme vectorielle composée invalides.");
        // One affine resize for the silhouette and every painted region, including holes.
        var matrix = DocumentAffine.Around(new Point(PositionX, PositionY), DocumentAffine.Scale(width / Width, height / Height));
        matrix.Validate();
        foreach (var point in Appearance.Prepend(Geometry).SelectMany(p => p.Nodes.Select(n=>n.Position)
            .Concat(p.Segments.OfType<PathCubicBezierSegment>().SelectMany(c=>new[]{c.Control1,c.Control2}))))
        {
            var target=matrix.Apply(point);
            if (!double.IsFinite(target.X) || !double.IsFinite(target.Y) || Math.Abs(target.X)>GeometryConstants.MaxCoordinate || Math.Abs(target.Y)>GeometryConstants.MaxCoordinate)
                throw new ArgumentOutOfRangeException(nameof(width), "Redimensionnement hors du domaine des coordonnées.");
        }
        ReflectionGeometry.TransformPath(Geometry,matrix.Apply);
        foreach (var region in Appearance) ReflectionGeometry.TransformPath(region,matrix.Apply);
    }
    public void Rotate(double degrees) => ChangeGeometry(() => Geometry.Rotate(degrees));
    public ShapeBounds GetWorldBounds() => WorldProjection().GetWorldBounds();
    public IShape Clone() => new VectorMasterShape(CopyGeometry(), Appearance.Select(CopyPath));

    internal void ChangeGeometry(Action change)
    {
        if (!IsComposed) { change(); return; }
        var points = Geometry.Points.ToArray();
        var b = Enumerable.Range(1, points.Length - 1).MaxBy(i => points[0].DistanceTo(points[i]));
        double Area(int i) => (points[b].X-points[0].X)*(points[i].Y-points[0].Y)-(points[b].Y-points[0].Y)*(points[i].X-points[0].X);
        var c = Enumerable.Range(0, points.Length).MaxBy(i => Math.Abs(Area(i)));
        if (Math.Abs(Area(c)) < 1e-12) throw new InvalidOperationException("Apparence composée sans aire transformable.");
        var before = new DocumentAffine(points[b].X-points[0].X, points[b].Y-points[0].Y,
            points[c].X-points[0].X, points[c].Y-points[0].Y, points[0].X, points[0].Y);
        var inverse = before.Inverse();
        change();
        var after = Geometry.Points;
        var matrix = new DocumentAffine(after[b].X-after[0].X, after[b].Y-after[0].Y,
            after[c].X-after[0].X, after[c].Y-after[0].Y, after[0].X, after[0].Y) * inverse;
        foreach (var region in Appearance) ReflectionGeometry.TransformPath(region, matrix.Apply);
    }
}
