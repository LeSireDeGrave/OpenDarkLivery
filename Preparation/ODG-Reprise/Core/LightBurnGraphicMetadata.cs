// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.CompilerServices;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Source graphic layer identity only. Never a laser operation or parameter.</summary>
internal static class LightBurnGraphicMetadata
{
    private sealed class Entry { internal int? Index; }
    private static readonly ConditionalWeakTable<IShape, Entry> Entries = new();
    internal static int? Get(IShape shape) => Entries.TryGetValue(shape, out var entry) ? entry.Index : null;
    internal static void Set(IShape shape, int? index)
    {
        if (index is < 0 or > 31) throw new ArgumentOutOfRangeException(nameof(index));
        if (index.HasValue) Entries.GetOrCreateValue(shape).Index = index;
        else Entries.Remove(shape);
    }
    internal static void Copy(IShape source, IShape target) => Set(target, Get(source));
}
