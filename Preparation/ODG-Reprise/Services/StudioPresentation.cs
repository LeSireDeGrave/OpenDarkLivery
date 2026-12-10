// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Numerics;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Services;

internal enum StudioBackdrop { Dark, Light, Garage, Outdoor, Circuit, Photo, Model }
internal enum StudioTransition { Linear, Smooth, Cut }
internal enum StudioAssetKind { Photo, Hdri, Environment, Logo }

internal sealed record StudioShot(Guid Id, string Name, double Azimuth, double Elevation, double Roll, double Distance,
    double PanX, double PanY, double Focal, bool Orthographic, double Exposure, double WhiteBalance,
    double KeyAngle, double KeyHeight, double KeyPower, double KeyTemperature, double FillAngle, double FillHeight,
    double FillPower, double FillTemperature, double Focus, double Aperture, int Samples, bool Antialias,
    bool Shadows, bool Reflections, StudioBackdrop Backdrop, Guid? Background, Guid? Hdri, Guid? Environment,
    double TrackX = 0, double TrackY = 0, double KeyDistance = 0, double FillDistance = 0)
{
#if ODL_STUDIO_3D
    internal static StudioShot From(LiveryCamera camera) => new(Guid.NewGuid(), "Caméra", Degrees(camera.Yaw),
        Degrees(camera.Pitch), Degrees(camera.Roll), camera.Distance, camera.Pan.X, camera.Pan.Y,
        37.8 * camera.FramingScale, camera.Orthographic, .3, 6500, -35, 44, 1, 6500, 110, 22, 1.24, 6500,
        camera.Distance, 0, 8, true, true, true, StudioBackdrop.Dark, null, null, null, camera.Translation.X, camera.Translation.Y);

    internal LiveryCamera Camera => new(Radians(Azimuth), Radians(Elevation), (float)Distance, new((float)PanX, (float)PanY),
        Orthographic, (float)(Focal / 37.8), Radians(Roll), Translation: new((float)TrackX, (float)TrackY));
#endif

    internal bool IsValid => Id != Guid.Empty && !string.IsNullOrWhiteSpace(Name) && Enum.IsDefined(Backdrop)
        && new[] { Azimuth, Elevation, Roll, Distance, PanX, PanY, Focal, Exposure, WhiteBalance, KeyAngle, KeyHeight, KeyPower,
            KeyTemperature, FillAngle, FillHeight, FillPower, FillTemperature, Focus, Aperture, TrackX, TrackY, KeyDistance, FillDistance }.All(double.IsFinite)
        && Distance > 0 && Focal > 0 && WhiteBalance > 0 && KeyPower >= 0 && FillPower >= 0
        && KeyTemperature > 0 && FillTemperature > 0 && Focus > 0 && Aperture >= 0 && Samples > 0
        && KeyDistance >= 0 && FillDistance >= 0 && Math.Abs(TrackX) <= float.MaxValue && Math.Abs(TrackY) <= float.MaxValue
        && (Backdrop != StudioBackdrop.Photo || Background != null) && (Backdrop != StudioBackdrop.Model || Environment != null)
        && Distance <= float.MaxValue && Focal <= float.MaxValue && Math.Abs(PanX) <= float.MaxValue && Math.Abs(PanY) <= float.MaxValue;

    internal static float Radians(double degrees) => (float)(Math.IEEERemainder(degrees, 360) * Math.PI / 180);
    internal static double Degrees(float radians) => radians * 180d / Math.PI;
}

internal sealed record StudioKey(Guid Shot, double Time, StudioTransition Transition);
internal sealed record StudioBoard(string Team, string Vehicle, string Number, string Caption, Guid? Logo, int Columns, int[] Order)
{
    internal static StudioBoard Default { get; } = new("", "", "", "", null, 3, [0, 1, 2, 3, 4, 5]);
    internal bool IsValid => Team != null && Vehicle != null && Number != null && Caption != null && Columns is >= 1 and <= 6
        && Order is { Length: 6 } && Order.Order().SequenceEqual(Enumerable.Range(0, 6));
}
internal sealed record StudioAsset(Guid Id, string Name, StudioAssetKind Kind, OdlAttachment Content);
internal sealed record StudioPresentation(StudioShot[] Shots, StudioKey[] Keys, double Duration, bool Loop, StudioBoard Board,
    StudioAsset[] Assets)
{
    internal static StudioPresentation New(StudioShot shot) => new([shot], [], 6, true, StudioBoard.Default, []);
    internal bool IsValid => Shots is { Length: > 0 } && Shots.All(shot => shot?.IsValid == true)
        && Shots.Select(s => s.Id).Distinct().Count() == Shots.Length && Assets != null
        && Assets.All(a => a is { Id: var id, Name: not null, Content: not null } && id != Guid.Empty && Enum.IsDefined(a.Kind))
        && Assets.Select(a => a.Id).Distinct().Count() == Assets.Length
        && Board?.IsValid == true && Has(Board.Logo, StudioAssetKind.Logo)
        && double.IsFinite(Duration) && Duration > 0 && Keys != null
        && Keys.All(k => k != null && double.IsFinite(k.Time) && k.Time >= 0 && k.Time <= Duration
            && Enum.IsDefined(k.Transition) && Shots.Any(s => s.Id == k.Shot))
        && Keys.Select(k => k.Time).Distinct().Count() == Keys.Length
        && Shots.All(s => Has(s.Background, StudioAssetKind.Photo) && Has(s.Hdri, StudioAssetKind.Hdri)
            && Has(s.Environment, StudioAssetKind.Environment));

    private bool Has(Guid? id, StudioAssetKind kind) => id == null || Assets.Any(a => a.Id == id && a.Kind == kind);

#if ODL_STUDIO_3D
    internal StudioShot At(double seconds, StudioShot fallback)
    {
        if (Keys.Length == 0) return fallback with { Azimuth = fallback.Azimuth + seconds / Duration * 360 };
        var index = Array.FindIndex(Keys, entry => entry.Time > seconds);
        if (index == 0) return Find(Keys[0]);
        if (index < 0) return Find(Keys[^1]);
        var from = Keys[index - 1];
        var to = Keys[index];
        var a = Find(from);
        var b = Find(to);
        var t = (seconds - from.Time) / (to.Time - from.Time);
        if (to.Transition == StudioTransition.Cut) return a;
        if (to.Transition == StudioTransition.Smooth) t *= t * (3 - 2 * t);
        return a with
        {
            Azimuth = Mix(a.Azimuth, b.Azimuth), Elevation = Mix(a.Elevation, b.Elevation), Roll = Mix(a.Roll, b.Roll),
            Distance = Mix(a.Distance, b.Distance), PanX = Mix(a.PanX, b.PanX), PanY = Mix(a.PanY, b.PanY), Focal = Mix(a.Focal, b.Focal),
            TrackX = Mix(a.TrackX, b.TrackX), TrackY = Mix(a.TrackY, b.TrackY),
            Exposure = Mix(a.Exposure, b.Exposure), WhiteBalance = Mix(a.WhiteBalance, b.WhiteBalance),
            KeyAngle = Mix(a.KeyAngle, b.KeyAngle), KeyHeight = Mix(a.KeyHeight, b.KeyHeight),
            KeyPower = Mix(a.KeyPower, b.KeyPower), KeyTemperature = Mix(a.KeyTemperature, b.KeyTemperature),
            KeyDistance = Mix(a.KeyDistance, b.KeyDistance), FillDistance = Mix(a.FillDistance, b.FillDistance),
            FillAngle = Mix(a.FillAngle, b.FillAngle), FillHeight = Mix(a.FillHeight, b.FillHeight),
            FillPower = Mix(a.FillPower, b.FillPower), FillTemperature = Mix(a.FillTemperature, b.FillTemperature),
            Focus = Mix(a.Focus, b.Focus), Aperture = Mix(a.Aperture, b.Aperture)
        };
        double Mix(double x, double y) => x + (y - x) * t;
        StudioShot Find(StudioKey key) => Shots.Single(shot => shot.Id == key.Shot);
    }

    internal static long Frames(double duration, double fps)
    {
        var frames = Math.Ceiling(duration * fps);
        if (!double.IsFinite(frames) || frames < 1 || frames >= long.MaxValue || fps <= 0)
            throw new InvalidOperationException("La durée et la cadence dépassent la capacité du compteur vidéo.");
        return (long)frames;
    }
#endif
}
