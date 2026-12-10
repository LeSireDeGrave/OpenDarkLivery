// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshBand(float Start, float End, float Min, float Max, bool AlongY = false, bool Flip = false);

internal sealed class AutoMeshAtlas(ImagePixels mask, ImagePixels wire, WorkshopUvProfile? selections)
{
    internal List<AutoMeshIslandReport> Report { get; } = [];
    internal int UsedSelections { get; private set; }

    internal Func<float, float, Vector2> Trace(string name, AutoMeshBand band)
    {
        var axisLength = band.AlongY ? mask.Height : mask.Width;
        var crossLength = band.AlongY ? mask.Width : mask.Height;
        var start = Index(Math.Min(band.Start, band.End), axisLength);
        var end = Index(Math.Max(band.Start, band.End), axisLength);
        var low = Index(band.Min, crossLength);
        var high = Index(band.Max, crossLength);
        var width = end - start + 1;
        var height = high - low + 1;
        using var limit = RasterMemoryBudget.Reserve(checked((long)width * height * 8));
        var pixels = mask.Rgba;
        var guide = wire.Rgba;
        var field = new byte[checked(width * height)];
        var matches = selections?.Entries.Where(entry => entry.Review == UvEntryReview.LocallyReviewed
            && entry.Role is UvEntryRole.Island or UvEntryRole.Paintable or UvEntryRole.Selection
            && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        var selected = matches is { Length: 1 } ? matches[0].Mask : null;
        var selectedPixels = selected?.Decode();
        var edges = 0;
        var vertices = 0;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var (u, v) = band.AlongY ? (low + y, start + x) : (start + x, low + y);
            var at = (v * mask.Width + u) * 4;
            var alpha = pixels[at + 3];
            // The PSD export mask is black over unpaintable atlas areas and transparent over the islands.
            if (pixels[at] * alpha + 255 * (255 - alpha) > 127 * 255
                && (selected == null || selected.Contains(u, v, selectedPixels!))) field[y * width + x] = 1;
            if (guide[at + 3] < 64 || Math.Max(guide[at], Math.Max(guide[at + 1], guide[at + 2])) < 120) continue;
            edges++;
            if (u > 0 && u + 1 < mask.Width && v > 0 && v + 1 < mask.Height)
            {
                var vertical = (guide[at + 4 * mask.Width + 1] > 120 ? 1 : 0) + (guide[at - 4 * mask.Width + 1] > 120 ? 1 : 0);
                var horizontal = (guide[at + 5] > 120 ? 1 : 0) + (guide[at - 3] > 120 ? 1 : 0);
                if (vertical > 0 && horizontal > 0 && vertical + horizontal >= 3) vertices++;
            }
        }
        var largest = new List<int>();
        var queue = new Queue<int>();
        for (var index = 0; index < field.Length; index++)
        {
            if (field[index] != 1) continue;
            var component = new List<int>();
            queue.Enqueue(index);
            field[index] = 2;
            while (queue.TryDequeue(out var current))
            {
                component.Add(current);
                var x = current % width;
                var y = current / width;
                if (x != 0) Visit(current - 1);
                if (x + 1 != width) Visit(current + 1);
                if (y != 0) Visit(current - width);
                if (y + 1 != height) Visit(current + width);
            }
            if (component.Count > largest.Count) largest = component;
        }
        if (largest.Count == 0) throw new InvalidDataException($"Le contour UV de « {name} » est absent du gabarit.");
        if (selected != null) UsedSelections++;
        var min = Enumerable.Repeat(int.MaxValue, width).ToArray();
        var max = Enumerable.Repeat(int.MinValue, width).ToArray();
        foreach (var point in largest)
        {
            var x = point % width;
            var y = point / width;
            min[x] = Math.Min(min[x], y);
            max[x] = Math.Max(max[x], y);
        }
        var first = Array.FindIndex(min, x => x != int.MaxValue);
        var last = Array.FindLastIndex(min, x => x != int.MaxValue);
        if (first == last) throw new InvalidDataException($"L’îlot UV « {name} » n’a pas de surface.");
        Report.Add(new(name, largest.Count, 2 * (last - first + 1), edges, vertices));
        return (s, t) =>
        {
            if (band.End < band.Start) s = 1 - s;
            var column = first + s * (last - first);
            var a = Math.Min(last - 1, (int)column);
            var fraction = column - a;
            var left = (1 - fraction) * min[a] + fraction * min[a + 1];
            var right = (1 - fraction) * max[a] + fraction * max[a + 1];
            if (band.Flip) t = 1 - t;
            var u = Math.Clamp((start + column + .5f) / axisLength, 0, 1);
            var v = Math.Clamp((low + left + t * (right - left) + .5f) / crossLength, 0, 1);
            return band.AlongY ? new(v, u) : new(u, v);
        };

        void Visit(int index)
        {
            if (field[index] != 1) return;
            field[index] = 2;
            queue.Enqueue(index);
        }
        static int Index(float fraction, int length) => Math.Clamp((int)(fraction * length), 0, length - 1);
    }
}

internal sealed record AutoMeshIslandReport(string Surface, int Area, int ContourPoints, int WirePixels, int WireJunctionSamples);
