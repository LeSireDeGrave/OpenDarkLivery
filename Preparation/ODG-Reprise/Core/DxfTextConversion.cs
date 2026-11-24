// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ACadSharp.Entities;
using ACadSharp.Tables;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Views;
using CSMath;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>DXF anchors mapped onto the existing ODG text layout; no SHX interpreter.</summary>
internal static class DxfTextConversion
{
    internal static TextShape Text(TextEntity entity, double scale, Func<XYZ, Point> map, Action<string>? warn)
    {
        var horizontal = (int)entity.HorizontalAlignment;
        var vertical = (int)entity.VerticalAlignment;
        var anchor = map(horizontal != 0 || vertical != 0 ? entity.AlignmentPoint : entity.InsertPoint);
        var content = DecodeText(entity.Value);
        var text = Create(content, entity.Style, entity.Height * scale, warn);
        if (entity.Mirror != 0 || entity.ObliqueAngle != 0) warn?.Invoke("TEXT : miroir/oblique typographique non restitué.");
        if (horizontal > 2) warn?.Invoke("TEXT : justification Aligned/Fit/Middle convertie en alignement de base, sans étirement CAD.");
        text.ScaleX = entity.WidthFactor;
        text.TextAlignment = horizontal == 1 ? TextHorizontalAlignment.Center : horizontal == 2 ? TextHorizontalAlignment.Right : TextHorizontalAlignment.Left;
        Position(text, anchor, horizontal == 1 ? .5 : horizontal == 2 ? 1 : 0,
            vertical == 3 ? 0 : vertical == 2 ? .5 : vertical == 1 ? 1 : null, -entity.Rotation * 180 / Math.PI);
        return text;
    }

    internal static TextShape MultiLine(MText entity, double scale, Func<XYZ, Point> map, Action<string>? warn)
    {
        var text = Create(entity.PlainText, entity.Style, entity.Height * scale, warn);
        var attachment = (int)entity.AttachmentPoint;
        if (attachment is < 1 or > 9) throw new DxfImportException("MTEXT : point d'attachement invalide.");
        text.TextAlignment = ((attachment - 1) % 3) switch { 1 => TextHorizontalAlignment.Center, 2 => TextHorizontalAlignment.Right, _ => TextHorizontalAlignment.Left };
        if (entity.RectangleWidth > 0 || entity.HasColumns || entity.Value.Contains('\\') || entity.LineSpacing != 1 || (int)entity.BackgroundFillFlags != 0)
            warn?.Invoke("MTEXT : contenu multiligne importé ; formatage CAD, colonnes et largeur de wrapping non conservés.");
        Position(text, map(entity.InsertPoint), ((attachment - 1) % 3) / 2d, ((attachment - 1) / 3) / 2d, -entity.Rotation * 180 / Math.PI);
        return text;
    }

    private static string DecodeText(string content) => Regex.Replace(content.Replace("%%d", "°", StringComparison.OrdinalIgnoreCase)
        .Replace("%%p", "±", StringComparison.OrdinalIgnoreCase).Replace("%%c", "Ø", StringComparison.OrdinalIgnoreCase),
        @"\\U\+([0-9a-fA-F]{4})", match => ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString());

    private static TextShape Create(string content, TextStyle style, double height, Action<string>? warn)
    {
        if (!double.IsFinite(height) || height <= 0) throw new DxfImportException("Hauteur texte DXF invalide.");
        var requested = string.IsNullOrWhiteSpace(style.Filename) ? style.Name : Path.GetFileNameWithoutExtension(style.Filename.Replace('\\', '/'));
        var font = TextFontResolver.Resolve(requested);
        var shx = style.IsShapeFile || string.Equals(Path.GetExtension(style.Filename), ".shx", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(style.BigFontFilename);
        var family = !shx && font.IsRequestedFamilyAvailable ? requested : TextShape.DefaultFontFamily;
        if (family == TextShape.DefaultFontFamily)
            warn?.Invoke($"Police DXF {style.Name} ({style.Filename}, {style.BigFontFilename}) : substitution explicite vers la police ODG par défaut ({TextFontResolver.Resolve(family).RenderedFamilyName}); SHX non interprété.");
        if (style.Width != 1 || style.ObliqueAngle != 0 || style.TrueType != 0 || style.MirrorFlag != 0)
            warn?.Invoke("Style texte DXF : facteurs et attributs CAD supplémentaires non restitués ; police et alignement de base ODG conservés.");
        warn?.Invoke("Hauteur texte DXF interprétée comme corps typographique ODG ; métriques CAD/SHX non garanties.");
        return new TextShape(new(0,0), content, family, TypographyUnits.MillimetersToPoints(height));
    }

    private static void Position(TextShape text, Point anchor, double horizontal, double? vertical, double rotation)
    {
        if (!double.IsFinite(rotation)) throw new DxfImportException("Rotation texte DXF invalide.");
        var width = text.Width; var height = text.Height; var baseline = height * .8;
        try
        {
            var font = TextFontResolver.Resolve(text.FontFamilyName);
            using var layout = TextSpacingLayout.Create(text, font.Family, text.Content);
            width = layout.WidthIncludingTrailingWhitespace; height = layout.Height;
            baseline = layout.TextLines.FirstOrDefault()?.Baseline ?? height * .8;
            text.UpdateRenderMetrics(width, height, font.RenderedFamilyName, font.IsRequestedFamilyAvailable);
            width *= text.ScaleX;
        }
        catch (InvalidOperationException) { /* Core-only operation uses the model's portable metrics. */ }
        var offset = DocumentAffine.Rotation(rotation).Apply(new((.5-horizontal)*width, .5*height-(vertical.HasValue ? vertical.Value*height : baseline)));
        text.MoveTo(anchor.X + offset.X, anchor.Y + offset.Y);
        text.RotationDegrees = rotation;
    }
}
