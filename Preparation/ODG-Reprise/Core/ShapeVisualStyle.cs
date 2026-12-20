// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Couleur documentaire RGBA, indépendante de toute bibliothèque d'interface.</summary>
public readonly record struct VectorColor(byte R, byte G, byte B, byte A = 255)
{
    public static VectorColor Black => new(0, 0, 0);
    public string ToHex() => A == 255
        ? $"#{R:X2}{G:X2}{B:X2}"
        : $"#{A:X2}{R:X2}{G:X2}{B:X2}";

    public static bool TryParse(string? text, out VectorColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var hex = text.Trim();
        if (hex.StartsWith('#')) hex = hex[1..];
        if (hex.Length is not (6 or 8) || !uint.TryParse(hex, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out var value)) return false;
        color = hex.Length == 6
            ? new((byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : new((byte)(value >> 16), (byte)(value >> 8), (byte)value, (byte)(value >> 24));
        return true;
    }

    public static VectorColor Parse(string text) => TryParse(text, out var color)
        ? color : throw new FormatException("La couleur doit utiliser #RRGGBB ou #AARRGGBB.");
}

/// <summary>
/// Apparence vectorielle canonique d'une forme. Le remplissage reste une branche
/// distincte avec couleur unie ou dégradé affine immutable, sans modifier le
/// contrat du contour. L'opacité globale 0..1 est appliquée une seule
/// fois au visuel complet ; l'alpha de VectorColor reste propre au contour ou au
/// remplissage. L'opacité effective est donc leur produit, comme en SVG.
/// </summary>
public sealed class ShapeVisualStyle
{
    private static readonly ConditionalWeakTable<object, ShapeVisualStyle> LegacyStyles = new();
    private double _opacity = 1;
    private ShadowStyle _shadow = new();
    public ShadowStyle Shadow
    {
        get => _shadow;
        set { ArgumentNullException.ThrowIfNull(value); value.Validate(); _shadow = value; }
    }
    public StrokeStyle Stroke { get; set; } = new();
    public bool FillEnabled { get; set; }
    private VectorColor _fillColor = VectorColor.Black;
    internal event Action<VectorColor>? FillColorAssigned;
    public PatternRecipe? Pattern {get;set;}
    internal InkKey? FillKey { get; set; }
    public VectorColor FillColor { get => _fillColor; set { FillKey=null; _fillColor = value; FillColorAssigned?.Invoke(value); } }
    public GradientFill? FillGradient { get; set; }
    public StainedGlassFill? StainedGlass { get; set; }
    public FillKind FillKind => !FillEnabled ? FillKind.None : StainedGlass != null ? FillKind.StainedGlass : FillGradient?.Kind ?? FillKind.Solid;
    public double Opacity
    {
        get => _opacity;
        set => _opacity = double.IsFinite(value) && value is >= 0 and <= 1
            ? value : throw new ArgumentOutOfRangeException(nameof(Opacity));
    }

    public ShapeVisualStyle Clone() => new()
    {
        Stroke = Stroke.Clone(), FillEnabled = FillEnabled,
        FillColor = FillColor, FillKey=FillKey, Pattern=Pattern, FillGradient = FillGradient, StainedGlass = StainedGlass, Opacity = Opacity, Shadow = Shadow
    };

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Stroke);
        Stroke.Validate();
        if(StainedGlass!=null&&FillGradient!=null)throw new ArgumentException("Un remplissage ne peut pas être à la fois Vitrail et dégradé.");
        _ = Opacity;
    }

    public static ShapeVisualStyle HistoricalDefault(ShapeType type)
    {
        var style = new ShapeVisualStyle();
        style.Stroke.Color = type switch
        {
            ShapeType.Line => new VectorColor(255, 0, 0),
            ShapeType.Circle or ShapeType.Ellipse => new VectorColor(255, 165, 0),
            _ => new VectorColor(0, 255, 0)
        };
        style.FillEnabled = type is ShapeType.Rectangle or ShapeType.Circle or ShapeType.Ellipse
            or ShapeType.Triangle or ShapeType.Diamond or ShapeType.Star or ShapeType.RegularPolygon or ShapeType.Polygon;
        style.FillColor = type is ShapeType.Circle or ShapeType.Ellipse
            ? new VectorColor(255, 165, 0, 80) : new VectorColor(0, 255, 0, 80);
        return style;
    }

    internal static ShapeVisualStyle ForLegacyShape(object shape, ShapeType type) =>
        LegacyStyles.GetValue(shape, _ => HistoricalDefault(type));
}
