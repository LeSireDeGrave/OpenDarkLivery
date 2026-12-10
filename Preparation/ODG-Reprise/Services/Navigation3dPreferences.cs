// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;

namespace OpenDarkLivery.Candidate.Services;

public sealed record Navigation3dPreferences(
    bool InvertRotationX = false, bool InvertRotationY = false,
    bool InvertPanX = false, bool InvertPanY = false, bool InvertWheel = false,
    int RotationPercent = 100, int PanPercent = 100, int ZoomPercent = 100)
{
    internal const int MinPercent = 10, MaxPercent = 1000;
    internal static Navigation3dPreferences Default { get; } = new();

    internal Navigation3dPreferences Normalize() => this with
    {
        RotationPercent = Normalize(RotationPercent), PanPercent = Normalize(PanPercent), ZoomPercent = Normalize(ZoomPercent)
    };

#if ODL_STUDIO_3D
    internal LiveryCamera Drag(LiveryCamera camera, bool pan, double dx, double dy, double width, double height)
    {
        if (pan)
        {
            var scale = PanPercent / 100f;
            var shift = new Vector2((float)(dx / Math.Max(1, width)) * Signed(scale, InvertPanX),
                (float)(dy / Math.Max(1, height)) * Signed(scale, InvertPanY));
            return camera with { Pan = Vector2.Clamp(camera.Pan + shift, new(-2), new(2)) };
        }
        var sensitivity = .009f * RotationPercent / 100;
        return camera with
        {
            Yaw = MathF.IEEERemainder(camera.Yaw + (float)dx * Signed(sensitivity, InvertRotationX), MathF.Tau),
            Pitch = MathF.IEEERemainder(camera.Pitch + (float)dy * Signed(sensitivity, InvertRotationY), MathF.Tau)
        };
    }

    internal LiveryCamera Wheel(LiveryCamera camera, double delta) => camera with
    {
        Distance = Math.Clamp(camera.Distance * MathF.Pow(.88f, (float)delta * Signed(ZoomPercent / 100f, InvertWheel)), 1.25f, 15f)
    };

    private static float Signed(float value, bool inverted) => inverted ? -value : value;
#endif
    private static int Normalize(int percent) => percent >= MinPercent && percent <= MaxPercent ? percent : 100;
}
