// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 LeSireDeGrave (Pinel S.)
// Extracted/adapted for OpenDarkLivery, 2026-11-19. See Docs/ODL-PROVENANCE.json.
// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace OpenDarkLivery.App.Viewport;

public enum WheelIntent { None, Increment, Decrement }

/// <summary>
/// Converts platform wheel vectors into one business step. Avalonia may expose
/// vertical wheel motion on either axis and may deliver high-resolution deltas
/// as a succession of very small fractional values.
/// </summary>
public sealed class WheelInputNormalizer
{
    public const double MinimumIntentDelta = 0.01;
    private double _accumulatedDelta;

    public WheelIntent Normalize(double deltaX, double deltaY)
    {
        if (!double.IsFinite(deltaX) || !double.IsFinite(deltaY))
            return WheelIntent.None;

        var delta = Math.Abs(deltaY) > double.Epsilon ? deltaY : deltaX;
        if (delta == 0)
            return WheelIntent.None;

        if (_accumulatedDelta != 0 && Math.Sign(_accumulatedDelta) != Math.Sign(delta))
            _accumulatedDelta = 0;
        _accumulatedDelta += delta;
        if (Math.Abs(_accumulatedDelta) < MinimumIntentDelta)
            return WheelIntent.None;

        var intent = _accumulatedDelta > 0 ? WheelIntent.Increment : WheelIntent.Decrement;
        _accumulatedDelta = 0;
        return intent;
    }

    public static int Direction(WheelIntent intent) => intent switch
    {
        WheelIntent.Increment => 1,
        WheelIntent.Decrement => -1,
        _ => 0
    };

    public void Reset() => _accumulatedDelta = 0;
}
