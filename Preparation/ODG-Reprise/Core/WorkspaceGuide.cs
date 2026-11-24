// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace OpenDarkLivery.Candidate.Core;

public enum GuideOrientation { Horizontal, Vertical }

public sealed class WorkspaceGuide
{
    private double _positionMm;
    private bool _isLocked;
    private bool _isVisible = true;

    public WorkspaceGuide(GuideOrientation orientation, double positionMm, Guid? id = null)
    {
        if (!Enum.IsDefined(orientation)) throw new ArgumentOutOfRangeException(nameof(orientation));
        Id = !id.HasValue || id.Value == Guid.Empty ? Guid.NewGuid() : id.Value;
        Orientation = orientation;
        PositionMm = positionMm;
    }

    public Guid Id { get; }
    public GuideOrientation Orientation { get; }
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
