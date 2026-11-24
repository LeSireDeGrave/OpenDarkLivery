// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace OpenDarkLivery.Candidate.Viewport;

public enum TransformationHandleVisualState
{
    Normal,
    Hover,
    Active,
    Disabled
}

/// <summary>
/// Keeps pointer feedback independent from overlay geometry. A drag remains active
/// until pointer capture ends, regardless of the current hover target.
/// </summary>
public sealed class TransformationHandleStateTracker
{
    public TransformationHandleKind HoveredHandle { get; private set; }
    public TransformationHandleKind ActiveHandle { get; private set; }

    public bool UpdateHover(TransformationHandleKind handle)
    {
        if (HoveredHandle == handle)
            return false;
        HoveredHandle = handle;
        return true;
    }

    public bool BeginDrag(TransformationHandleKind handle)
    {
        if (handle == TransformationHandleKind.None)
            throw new ArgumentOutOfRangeException(nameof(handle));
        if (ActiveHandle == handle)
            return false;
        ActiveHandle = handle;
        return true;
    }

    public bool EndDrag()
    {
        if (ActiveHandle == TransformationHandleKind.None)
            return false;
        ActiveHandle = TransformationHandleKind.None;
        return true;
    }

    public bool Reset()
    {
        var changed = HoveredHandle != TransformationHandleKind.None ||
            ActiveHandle != TransformationHandleKind.None;
        HoveredHandle = TransformationHandleKind.None;
        ActiveHandle = TransformationHandleKind.None;
        return changed;
    }

    public TransformationHandleVisualState GetVisualState(
        TransformationHandleKind handle,
        bool isInteractive)
    {
        if (!isInteractive)
            return TransformationHandleVisualState.Disabled;
        if (ActiveHandle == handle)
            return TransformationHandleVisualState.Active;
        return HoveredHandle == handle
            ? TransformationHandleVisualState.Hover
            : TransformationHandleVisualState.Normal;
    }
}
