// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Fixed, source-relative image pipeline. Values never own or mutate pixels.</summary>
public sealed record ImageAdjustments
{
    public static ImageAdjustments Neutral { get; } = new();
    public double Brightness { get; init; }
    public double Contrast { get; init; }
    public double Gamma { get; init; } = 1;
    public double Saturation { get; init; } = 100;
    public double LevelsBlack { get; init; }
    public double LevelsWhite { get; init; } = 255;
    public double LevelsMid { get; init; } = 1;
    public bool IsGrayscale { get; init; }
    public bool IsInverted { get; init; }
    public bool ThresholdEnabled { get; init; }
    public double ThresholdValue { get; init; } = 128;
    public double FadeLeft { get; init; }
    public double FadeRight { get; init; }
    public double FadeTop { get; init; }
    public double FadeBottom { get; init; }
    public double FadeLeftPixels { get; init; }
    public double FadeRightPixels { get; init; }
    public double FadeTopPixels { get; init; }
    public double FadeBottomPixels { get; init; }
    public double FadeStrength { get; init; } = 100;
    public double FadeSoftness { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ColorToAlpha { get; init; }
    public double ColorAlphaTolerance { get; init; }
    internal bool HasFade => FadeStrength > 0 && (FadeLeft > 0 || FadeRight > 0 || FadeTop > 0 || FadeBottom > 0
        || FadeLeftPixels > 0 || FadeRightPixels > 0 || FadeTopPixels > 0 || FadeBottomPixels > 0);
    public void Validate()
    {
        static bool In(double v,double min,double max)=>double.IsFinite(v)&&v>=min&&v<=max;
        if(!In(Brightness,-100,100)||!In(Contrast,-100,100)||!In(Gamma,.1,5)||!In(Saturation,0,200)||
           !In(LevelsBlack,0,254)||!In(LevelsWhite,1,255)||LevelsBlack>=LevelsWhite||!In(LevelsMid,.1,5)||!In(ThresholdValue,0,255)||
           !In(FadeLeft,0,100)||!In(FadeRight,0,100)||!In(FadeTop,0,100)||!In(FadeBottom,0,100)||
           !In(FadeLeftPixels,0,8192)||!In(FadeRightPixels,0,8192)||!In(FadeTopPixels,0,8192)||!In(FadeBottomPixels,0,8192)||
           !In(FadeStrength,0,100)||!In(FadeSoftness,0,100)||!In(ColorAlphaTolerance,0,100)||
           ColorToAlpha != null && (!VectorColor.TryParse(ColorToAlpha,out var color) || color.A != 255))
            throw new ArgumentException("Réglages image invalides.");
    }
}

/// <summary>Crop in normalized source coordinates, independent of object placement.</summary>
public sealed record ImageCrop(double Left,double Top,double Right,double Bottom)
{
    public void Validate()
    {
        if(!double.IsFinite(Left)||!double.IsFinite(Top)||!double.IsFinite(Right)||!double.IsFinite(Bottom)||
           Left<0||Top<0||Right>1||Bottom>1||Right-Left<1e-6||Bottom-Top<1e-6)
            throw new ArgumentException("Recadrage image invalide.");
    }
}
