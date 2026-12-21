// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace OpenDarkLivery.Candidate.Core;

public enum GuideOrientation { Horizontal, Vertical, Inclined }
public enum SymmetryContentOrientation { Preserve, Mirror, Rotate180, Readable, SameOrientation }
public enum SymmetrySourceSide { Negative, Positive }

public sealed record GuideSymmetry(
    SymmetrySourceSide SourceSide = SymmetrySourceSide.Negative,
    SymmetryContentOrientation ContentOrientation = SymmetryContentOrientation.Preserve,
    bool IsLive = false);

public sealed class WorkspaceGuide
{
    private double _positionMm;
    private bool _isLocked;
    private bool _isVisible = true;
    private string? _name;
    private GuideSymmetry? _symmetry;

    public WorkspaceGuide(GuideOrientation orientation, double positionMm, Guid? id = null)
    {
        if (!Enum.IsDefined(orientation)) throw new ArgumentOutOfRangeException(nameof(orientation));
        Id = !id.HasValue || id.Value == Guid.Empty ? Guid.NewGuid() : id.Value;
        Orientation = orientation;
        PositionMm = positionMm;
    }

    public Guid Id { get; }
    public GuideOrientation Orientation { get; private set; }
    public double Angle { get; private set; }
    private bool _active;
    public bool IsActive
    {
        get => _active;
        internal set { if (_active == value) return; _active = value; Changed?.Invoke(this, EventArgs.Empty); }
    }

    internal void SetGeometry(GuideOrientation orientation, double position, double angle)
    {
        if (!Enum.IsDefined(orientation) || !double.IsFinite(angle) || Math.Abs(angle) > 360 ||
            !double.IsFinite(position) || Math.Abs(position) > GeometryConstants.MaxCoordinate)
            throw new ArgumentOutOfRangeException(nameof(position));
        Orientation = orientation;
        Angle = orientation == GuideOrientation.Inclined ? angle : 0;
        _positionMm = position;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal ReflectionAxis Line => Geometry(Orientation, PositionMm, Angle);
    internal static ReflectionAxis Geometry(GuideOrientation direction, double position, double angle)
    {
        if (direction == GuideOrientation.Vertical) return ReflectionAxis.Vertical(position);
        if (direction == GuideOrientation.Horizontal) return ReflectionAxis.Horizontal(position);
        var r = angle * Math.PI / 180;
        var (sin, cos) = Math.SinCos(r);
        return new(new(-position * sin, position * cos), new(cos, sin));
    }

    internal double Coordinate(double x, double y) => Orientation switch
    {
        GuideOrientation.Horizontal => y,
        GuideOrientation.Vertical => x,
        _ => PositionMm + Line.SignedDistance(new(x, y))
    };
    public string? Name
    {
        get => _name;
        set { if (_name == value) return; _name = value; Changed?.Invoke(this, EventArgs.Empty); }
    }
    public GuideSymmetry? Symmetry
    {
        get => _symmetry;
        set { if (_symmetry == value) return; _symmetry = value; Changed?.Invoke(this, EventArgs.Empty); }
    }
    public string DisplayName => Name ?? (Symmetry != null ? "Axe" : Orientation == GuideOrientation.Horizontal ? "Guide horizontal" : "Guide vertical");
    public double PositionMm
    {
        get => _positionMm;
        set
        {
            if (!double.IsFinite(value) || Math.Abs(value) > GeometryConstants.MaxCoordinate)
                throw new ArgumentOutOfRangeException(nameof(value));
            if (_positionMm == value) return;
            _positionMm = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
    public bool IsLocked
    {
        get => _isLocked;
        set { if (_isLocked == value) return; _isLocked = value; Changed?.Invoke(this, EventArgs.Empty); }
    }
    public bool IsVisible
    {
        get => _isVisible;
        set { if (_isVisible == value) return; _isVisible = value; Changed?.Invoke(this, EventArgs.Empty); }
    }

    public event EventHandler? Changed;
}
