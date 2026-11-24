// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;
using ScreenPoint = Avalonia.Point;
namespace OpenDarkLivery.Candidate.Viewport;

public enum ContextualInteractionKind { Selection, Move, Resize, Rotate, Pivot, LineEndpoint, SpiralStartRadius, SpiralEndRadius, GroupMove, GroupResize, GroupRotate }
public readonly record struct ContextualInteraction(ContextualInteractionKind Kind, ShapeBounds? Bounds = null,
    double? AngleDegrees = null, WorldPoint? Position = null)
{ public static ContextualInteraction Selection => new(ContextualInteractionKind.Selection); }
public sealed record ContextualInformation(IReadOnlyList<string> Lines, WorldPoint AnchorWorld, WorldPoint AxisDirection);
public interface IContextualInformationProvider
{ ContextualInformation? Create(IShape shape, ContextualInteraction interaction, CultureInfo culture); }

public sealed class ContextualInformationService
{
    private readonly IReadOnlyList<IContextualInformationProvider> _providers;
    public ContextualInformationService(params IContextualInformationProvider[] providers) => _providers = providers;
    public ContextualInformation? CreateForSelection(IReadOnlyList<IShape> selection, CultureInfo culture) => CreateForSelection(selection, ContextualInteraction.Selection, culture);
    public ContextualInformation? CreateForSelection(IReadOnlyList<IShape> selection, ContextualInteraction interaction, CultureInfo culture)
    {
        if (selection.Count > 1) return CreateGroup(interaction, culture);
        if (selection.Count != 1) return null;
        var shape = selection[0];
        var information = _providers.Select(provider => provider.Create(shape, interaction, culture)).FirstOrDefault(value => value != null);
        if (information == null) return null;
        // Providers measure native geometry. The overlay/layout consumes document
        // coordinates, including parent transforms, for both anchor and direction.
        var matrix = AffineGeometry.EffectiveTransform(shape);
        var direction = information.AxisDirection;
        return information with
        {
            AnchorWorld = matrix.Apply(information.AnchorWorld),
            AxisDirection = new WorldPoint(matrix.A * direction.X + matrix.C * direction.Y,
                matrix.B * direction.X + matrix.D * direction.Y)
        };
    }
    internal static ContextualInformation? CreateGroup(ContextualInteraction interaction, CultureInfo culture)
    {
        if (interaction.Bounds is not { } bounds) return null;
        var lines = interaction.Kind switch
        {
            ContextualInteractionKind.GroupMove => Position(bounds.CenterX, bounds.CenterY, culture),
            ContextualInteractionKind.GroupResize or ContextualInteractionKind.Selection => Dimensions("Largeur", bounds.Width, "Hauteur", bounds.Height, culture),
            ContextualInteractionKind.GroupRotate when interaction.AngleDegrees is { } angle => new[] { Angle(angle, culture) },
            ContextualInteractionKind.Pivot when interaction.Position is { } pivot => new[] { Mm("Pivot X", pivot.X, culture), Mm("Pivot Y", pivot.Y, culture) },
            _ => Array.Empty<string>()
        };
        return lines.Length == 0 ? null : Information(lines, bounds.CenterX, bounds.CenterY);
    }
    internal static string Mm(string label, double value, CultureInfo culture) => $"{label} : {value.ToString("F3", culture)} mm";
    internal static string Angle(double value, CultureInfo culture) => $"Angle : {value.ToString("F1", culture)}°";
    internal static string[] Position(double x, double y, CultureInfo culture) => new[] { Mm("X", x, culture), Mm("Y", y, culture) };
    internal static string[] Dimensions(string wl, double width, string hl, double height, CultureInfo culture) => new[] { Mm(wl, width, culture), Mm(hl, height, culture) };
    internal static ContextualInformation Information(IReadOnlyList<string> lines, double x, double y, WorldPoint? direction = null) => new(lines, new WorldPoint(x, y), direction ?? new WorldPoint(1, 0));
}

public sealed class LineContextualInformationProvider : IContextualInformationProvider
{
    public ContextualInformation? Create(IShape shape, CultureInfo culture) => Create(shape, ContextualInteraction.Selection, culture);
    public ContextualInformation? Create(IShape shape, ContextualInteraction interaction, CultureInfo culture)
    {
        if (shape is not ILineShape line || line.Points.Count < 2) return null;
        var start = line.Points[0]; var end = line.Points[1];
        var lines = interaction.Kind == ContextualInteractionKind.Move
            ? ContextualInformationService.Position(line.PositionX, line.PositionY, culture)
            : new[] { ContextualInformationService.Mm("Longueur", AffineGeometry.ToWorld(shape, start).DistanceTo(AffineGeometry.ToWorld(shape, end)), culture), ContextualInformationService.Angle(line.AngleDegrees, culture) };
        return ContextualInformationService.Information(lines, (start.X + end.X) / 2, (start.Y + end.Y) / 2, new WorldPoint(end.X - start.X, end.Y - start.Y));
    }
}

public sealed class SpiralContextualInformationProvider : IContextualInformationProvider
{
    public ContextualInformation? Create(IShape shape, ContextualInteraction interaction, CultureInfo culture)
    {
        if (shape is not ISpiralShape spiral) return null;
        IReadOnlyList<string> lines = interaction.Kind switch
        {
            ContextualInteractionKind.Move => ContextualInformationService.Position(spiral.PositionX, spiral.PositionY, culture),
            ContextualInteractionKind.Rotate => new[] { ContextualInformationService.Angle(spiral.RotationDegrees, culture) },
            ContextualInteractionKind.SpiralStartRadius => new[] { ContextualInformationService.Mm("Rayon initial", spiral.StartRadius, culture) },
            ContextualInteractionKind.SpiralEndRadius => new[] { ContextualInformationService.Mm("Rayon final", spiral.EndRadius, culture) },
            _ => new[] { ContextualInformationService.Mm("Rayon initial", spiral.StartRadius, culture), ContextualInformationService.Mm("Rayon final", spiral.EndRadius, culture), $"Tours : {spiral.Turns.ToString("F3", culture)}" }
        };
        return ContextualInformationService.Information(lines, spiral.PositionX, spiral.PositionY);
    }
}

public sealed class ShapeContextualInformationProvider : IContextualInformationProvider
{
    public ContextualInformation? Create(IShape shape, ContextualInteraction interaction, CultureInfo culture)
    {
        if (shape is ILineShape or ISpiralShape or ITypedPathShape or IGroupShape) return null;
        IReadOnlyList<string> lines = interaction.Kind switch
        {
            ContextualInteractionKind.Move => ContextualInformationService.Position(shape.PositionX, shape.PositionY, culture),
            ContextualInteractionKind.Rotate => new[] { ContextualInformationService.Angle(shape.RotationDegrees, culture) },
            ContextualInteractionKind.Pivot => new[] { ContextualInformationService.Mm("Pivot X", shape.RotationPivotX, culture), ContextualInformationService.Mm("Pivot Y", shape.RotationPivotY, culture) },
            ContextualInteractionKind.Resize when shape is ITextShape text => TextResizeDimensions(text, culture),
            _ => ShapeDimensions(shape, culture)
        };
        return ContextualInformationService.Information(lines, shape.PositionX, shape.PositionY);
    }
    private static IReadOnlyList<string> ShapeDimensions(IShape shape, CultureInfo culture) => shape switch
    {
        IStarShape star => ContextualInformationService.Dimensions("Largeur extérieure", star.OuterWidth, "Hauteur extérieure", star.OuterHeight, culture),
        IRegularPolygonShape polygon => ContextualInformationService.Dimensions("Largeur extérieure", polygon.OuterWidth, "Hauteur extérieure", polygon.OuterHeight, culture),
        _ => ContextualInformationService.Dimensions("Largeur", shape.Width, "Hauteur", shape.Height, culture)
    };
    private static IReadOnlyList<string> TextResizeDimensions(ITextShape text, CultureInfo culture) => new[]
    {
        $"{text.FontSize.ToString("0.##", culture)} pt | " +
        $"{text.Width.ToString("0.0", culture)} × {text.Height.ToString("0.0", culture)} mm" +
        (Math.Abs(text.ScaleX - 1) > GeometryConstants.Tolerance || Math.Abs(text.ScaleY - 1) > GeometryConstants.Tolerance
            ? $" | X {text.ScaleX.ToString("0.##", culture)} · Y {text.ScaleY.ToString("0.##", culture)}"
            : "")
    };
}

public sealed class PathContextualInformationProvider : IContextualInformationProvider
{
    public Func<ITypedPathShape,CultureInfo,string>? LengthText {get;set;}
    public ContextualInformation? Create(IShape shape, ContextualInteraction interaction, CultureInfo culture)
    {
        if (shape is not ITypedPathShape path) return null;
        using var timing=InteractionPerformance.Measure("Contextual.PathInformation");
        return ContextualInformationService.Information(new[]
        {
            LengthText is { } resolve?$"Longueur : {resolve(path,culture)}":ContextualInformationService.Mm("Longueur", PathRoundedGeometry.Length(path, AffineGeometry.EffectiveTransform(shape)), culture),
            path.IsClosed ? "Fermé" : "Ouvert"
        }, path.PositionX, path.PositionY);
    }
}

public static class ContextualInformationLayout
{
    public const double PerpendicularOffsetScreenPx = 24;
    public const double ViewportMarginScreenPx = 6;
    public static readonly Size EstimatedBlockSize = new(175, 58);
    public static ScreenPoint ScreenAnchor(ContextualInformation information, ViewportState viewport) => ScreenAnchor(information, viewport, default);
    public static ScreenPoint ScreenAnchor(ContextualInformation information, ViewportState viewport, Size viewportSize)
    {
        var anchor = viewport.WorldToScreen(new ScreenPoint(information.AnchorWorld.X, information.AnchorWorld.Y));
        var direction = information.AxisDirection; var length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
        var nx = length <= GeometryConstants.Tolerance ? 0 : -direction.Y / length;
        var ny = length <= GeometryConstants.Tolerance ? -1 : direction.X / length;
        if (ny > 0) { nx = -nx; ny = -ny; }
        var result = new ScreenPoint(anchor.X + nx * PerpendicularOffsetScreenPx, anchor.Y + ny * PerpendicularOffsetScreenPx);
        if (viewportSize.Width <= 0 || viewportSize.Height <= 0) return result;
        return new ScreenPoint(Math.Clamp(result.X, ViewportMarginScreenPx, Math.Max(ViewportMarginScreenPx, viewportSize.Width - EstimatedBlockSize.Width - ViewportMarginScreenPx)),
            Math.Clamp(result.Y, ViewportMarginScreenPx + 18, Math.Max(ViewportMarginScreenPx + 18, viewportSize.Height - EstimatedBlockSize.Height)));
    }
}
