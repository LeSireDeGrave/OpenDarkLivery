// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;

namespace OpenDarkLivery.Candidate.Services;

public readonly record struct FittedWindow(PixelPoint Position, Size ClientSize);

/// <summary>One opening-time policy, in screen pixels; sizes stay in logical units.</summary>
public static class OperationWindowPlacement
{
    public static FittedWindow Fit(PixelRect workArea, double scaling, Size preferred, Size minimum,
        OperationPalettePlacement? saved = null, PixelRect? selection = null)
    {
        scaling = double.IsFinite(scaling) && scaling > 0 ? scaling : 1;
        var area = new Rect(workArea.X + 8 * scaling, workArea.Y + 8 * scaling,
            Math.Max(1, workArea.Width - 16 * scaling), Math.Max(1, workArea.Height - 16 * scaling));
        var maxWidth = area.Width / scaling;
        var maxHeight = Math.Max(1, area.Height / scaling - 36); // Leave room for native decorations.
        double Length(double requested, double fallback, double min, double max) =>
            Math.Clamp(double.IsFinite(requested) && requested > 0 ? requested : fallback, Math.Min(min, max), max);
        var width = Length(saved?.Width ?? preferred.Width, preferred.Width, minimum.Width, maxWidth);
        var height = Length(saved?.Height ?? preferred.Height, preferred.Height, minimum.Height, maxHeight);
        var outer = new Size(width * scaling, (height + 36) * scaling);
        Point Clamp(Point p) => new(Math.Clamp(p.X, area.X, Math.Max(area.X, area.Right - outer.Width)),
            Math.Clamp(p.Y, area.Y, Math.Max(area.Y, area.Bottom - outer.Height)));
        Point location;
        if (saved is not null)
        {
            location = new(saved.X, saved.Y);
            if (saved.Screen is { } old && (old.X != workArea.X || old.Y != workArea.Y ||
                old.Width != workArea.Width || old.Height != workArea.Height || Math.Abs(old.Scaling - scaling) > .001))
            {
                // Preserve the user's relative location when a monitor disappears or changes DPI.
                var oldScale = old.Scaling > 0 ? old.Scaling : scaling;
                var x = (saved.X - old.X - 8 * oldScale) / Math.Max(1, old.Width - (saved.Width + 16) * oldScale);
                var y = (saved.Y - old.Y - 8 * oldScale) / Math.Max(1, old.Height - (saved.Height + 52) * oldScale);
                location = new(area.X + Math.Clamp(x, 0, 1) * Math.Max(0, area.Width - outer.Width),
                    area.Y + Math.Clamp(y, 0, 1) * Math.Max(0, area.Height - outer.Height));
            }
            location = Clamp(location); // A usable manual placement wins over automatic avoidance.
        }
        else if (selection is { Width: > 0, Height: > 0 } target)
        {
            var avoid = new Rect(target.X, target.Y, target.Width, target.Height).Inflate(12 * scaling);
            var candidates = new[] {
                new Point(avoid.Right, avoid.Center.Y - outer.Height / 2),
                new Point(avoid.X - outer.Width, avoid.Center.Y - outer.Height / 2),
                new Point(avoid.Center.X - outer.Width / 2, avoid.Bottom),
                new Point(avoid.Center.X - outer.Width / 2, avoid.Y - outer.Height),
                area.TopLeft, new Point(area.Right - outer.Width, area.Y),
                new Point(area.X, area.Bottom - outer.Height), new Point(area.Right - outer.Width, area.Bottom - outer.Height)
            };
            location = candidates.Select(Clamp).OrderBy(p =>
            {
                var overlap = new Rect(p, outer).Intersect(avoid);
                return overlap.Width * overlap.Height;
            }).ThenBy(p =>
            {
                var center = new Rect(p, outer).Center;
                return Math.Pow(center.X - avoid.Center.X, 2) + Math.Pow(center.Y - avoid.Center.Y, 2);
            }).First();
        }
        else location = Clamp(new Point(area.Center.X - outer.Width / 2, area.Center.Y - outer.Height / 2));
        return new(new PixelPoint((int)Math.Round(location.X), (int)Math.Round(location.Y)), new Size(width, height));
    }
}
