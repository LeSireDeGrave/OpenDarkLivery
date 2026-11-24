// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;

namespace OpenDarkLivery.Candidate.Core.Persistence;

/// <summary>
/// Point unique de validation des donnees specifiques v6.
/// </summary>
public static class ShapeSpecificDataValidator
{
    public static void Validate(ShapeType shapeType, ShapeSpecificData? data)
    {
        if (data == null && shapeType is ShapeType.Triangle or ShapeType.RegularPolygon or ShapeType.Star or ShapeType.Spiral or ShapeType.Diamond)
            throw new InvalidDataException("La forme v6 doit contenir ses donnees specifiques typees.");
        if (data == null)
            return;

        var branchCount = (data.Line == null ? 0 : 1)
            + (data.Rectangle == null ? 0 : 1)
            + (data.Diamond == null ? 0 : 1)
            + (data.Triangle == null ? 0 : 1)
            + (data.RegularPolygon == null ? 0 : 1)
            + (data.Star == null ? 0 : 1)
            + (data.Spiral == null ? 0 : 1);
        if (branchCount != 1)
            throw new InvalidDataException("SpecificData doit contenir exactement une branche typee.");

        if (data.Line != null)
        {
            try
            {
                if (data.Line.DashPattern == null)
                    throw new ArgumentException("Le motif de tirets est obligatoire.");
                var stroke = new StrokeStyle
                {
                    Width = data.Line.Width, Cap = data.Line.Cap, DashStyle = data.Line.DashStyle,
                    DashOffset = data.Line.DashOffset, StartMarker = data.Line.StartMarker,
                    EndMarker = data.Line.EndMarker, MarkerSize = data.Line.MarkerSize
                };
                if (data.Line.DashPattern.Length > 0) stroke.DashPattern = data.Line.DashPattern;
                stroke.Validate();
            }
            catch (ArgumentException exception) { throw new InvalidDataException("Les données de trait de la ligne sont invalides.", exception); }
        }

        if (data.Rectangle != null && !ValidRadius(data.Rectangle.CornerRadius))
            throw new InvalidDataException("Le rayon du rectangle est invalide.");
        if (data.Diamond is { } diamond && (!ValidRadius(diamond.CornerRadius) ||
            !double.IsFinite(diamond.Width) || !double.IsFinite(diamond.Height) ||
            diamond.Width <= 0 || diamond.Height <= 0 ||
            diamond.Width > GeometryConstants.MaxCoordinate * 2 || diamond.Height > GeometryConstants.MaxCoordinate * 2))
            throw new InvalidDataException("Les paramètres du losange sont invalides.");
        if (data.Triangle != null && (!Enum.IsDefined(data.Triangle.Kind) || !ValidRadius(data.Triangle.CornerRadius)))
            throw new InvalidDataException($"TriangleKind inconnu : {data.Triangle.Kind}.");
        if (data.RegularPolygon != null &&
            (data.RegularPolygon.SideCount < IRegularPolygonShape.MinSideCount ||
             data.RegularPolygon.SideCount > IRegularPolygonShape.MaxSideCount ||
             !ValidRadius(data.RegularPolygon.CornerRadius) ||
             !HasValidPolygonDimensions(data.RegularPolygon)))
            throw new InvalidDataException("Le nombre de cotes du polygone regulier doit etre compris entre 3 et 128.");
        if (data.Star != null &&
            (data.Star.PointCount < IStarShape.MinPointCount ||
             data.Star.PointCount > IStarShape.MaxPointCount ||
             !double.IsFinite(data.Star.InnerRadiusRatio) ||
             data.Star.InnerRadiusRatio <= 0 ||
             data.Star.InnerRadiusRatio >= 1 ||
             !ValidRadius(data.Star.OuterCornerRadius) ||
             !ValidRadius(data.Star.InnerCornerRadius) ||
             !HasValidStarDimensions(data.Star)))
        {
            throw new InvalidDataException(
                "Une etoile doit avoir au moins trois branches et un rapport de rayon entre 0 et 1.");
        }
        if (data.Spiral != null &&
            (!double.IsFinite(data.Spiral.StartRadius) ||
             !double.IsFinite(data.Spiral.EndRadius) ||
             !double.IsFinite(data.Spiral.Turns) ||
             data.Spiral.StartRadius < 0 ||
             data.Spiral.EndRadius <= data.Spiral.StartRadius ||
             data.Spiral.EndRadius > ISpiralShape.MaxRadius ||
             data.Spiral.Turns < ISpiralShape.MinTurns ||
             data.Spiral.Turns > ISpiralShape.MaxTurns ||
             !Enum.IsDefined(data.Spiral.Direction)))
        {
            throw new InvalidDataException("Les paramètres de la spirale sont invalides.");
        }

        switch (shapeType)
        {
            case ShapeType.Line when data.Line != null:
                return;
            case ShapeType.Rectangle when data.Rectangle != null:
                return;
            case ShapeType.Diamond when data.Diamond != null:
                return;
            case ShapeType.Triangle when data.Triangle != null:
                return;

            case ShapeType.RegularPolygon when data.RegularPolygon != null:
                return;

            case ShapeType.Star when data.Star != null:
                return;

            case ShapeType.Spiral when data.Spiral != null:
                return;

            default:
                throw new InvalidDataException(
                    $"Les donnees specifiques ne correspondent pas au type de forme {shapeType}.");
        }
    }

    private static bool ValidRadius(double radius) => double.IsFinite(radius) && radius >= 0;

    private static bool HasValidStarDimensions(StarShapeData star)
    {
        if (star.OuterWidth == 0 && star.OuterHeight == 0)
            return true;
        return double.IsFinite(star.OuterWidth) && double.IsFinite(star.OuterHeight) &&
            star.OuterWidth > 0 && star.OuterHeight > 0 &&
            star.OuterWidth <= GeometryConstants.MaxCoordinate * 2 &&
            star.OuterHeight <= GeometryConstants.MaxCoordinate * 2;
    }

    private static bool HasValidPolygonDimensions(RegularPolygonShapeData polygon)
    {
        if (polygon.OuterWidth == 0 && polygon.OuterHeight == 0)
            return true;
        return double.IsFinite(polygon.OuterWidth) && double.IsFinite(polygon.OuterHeight) &&
            polygon.OuterWidth > 0 && polygon.OuterHeight > 0 &&
            polygon.OuterWidth <= GeometryConstants.MaxCoordinate * 2 &&
            polygon.OuterHeight <= GeometryConstants.MaxCoordinate * 2;
    }
}
