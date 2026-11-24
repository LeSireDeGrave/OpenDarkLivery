// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using SkiaSharp;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate.Core;

// The owner is the Avalonia FontManager of this application session. Values only
// contain managed bindings/names, never glyph typefaces, native handles or streams.
internal sealed class PdfFontSessionIndex
{
    private static readonly ConditionalWeakTable<FontManager, Lazy<PdfFontSessionIndex>> Sessions = new();
    private readonly FontManager _manager;
    private readonly FrozenDictionary<string, FontFamily> _systemByName;
    private readonly FrozenSet<string> _defaultFamilies;
    private readonly bool _skiaBackend;
    private readonly Lazy<LinuxFontconfigInventory?> _linuxDiscovery;
    private readonly ConcurrentDictionary<(FontWeight Weight, bool Italic), Lazy<FrozenDictionary<string, Binding[]>>> _bindings = new();
    private readonly ConcurrentDictionary<(FontWeight Weight, bool Italic), Lazy<MetadataIndex>> _metadata = new();
    private int _builds;

    // CWT callbacks can race; publishing a Lazy also makes the initial inventory
    // enumeration happen once when several PDF workers arrive together.
    internal static PdfFontSessionIndex For(FontManager manager) => Sessions.GetValue(manager,
        static m => new Lazy<PdfFontSessionIndex>(() => new(m), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    internal IReadOnlyList<FontFamily> SystemFamilies { get; }
    internal double EnumerationMilliseconds { get; }
    internal int Builds => Volatile.Read(ref _builds);

    private PdfFontSessionIndex(FontManager manager)
    {
        _manager = manager;
        _linuxDiscovery = new(() =>
        {
            var inventory = LinuxFontconfigDiscovery.TryLoad();
            if (inventory is { Postscript.Unknown: false }) Interlocked.Increment(ref _builds);
            return inventory;
        }, LazyThreadSafetyMode.ExecutionAndPublication);
        var timer = Stopwatch.StartNew();
        SystemFamilies = Array.AsReadOnly(manager.SystemFonts.ToArray());
        EnumerationMilliseconds = timer.Elapsed.TotalMilliseconds;
        _systemByName = SystemFamilies.Where(f => !string.IsNullOrWhiteSpace(f.Name))
            .GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToFrozenDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var defaults = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (manager.TryGetGlyphTypeface(new Typeface(manager.DefaultFontFamily), out var glyph))
        {
            defaults.Add(glyph.FamilyName);
            defaults.Add(glyph.PlatformTypeface.FamilyName);
            // ODG's common UseSkia backend uses SKFontManager.Default on all OSes.
            // An injected alternative backend retains the complete Avalonia path.
            _skiaBackend = glyph.PlatformTypeface.GetType().FullName == "Avalonia.Skia.SkiaTypeface";
        }
        _defaultFamilies = defaults.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    internal bool CanMatch(string family, ResolvedTextFont resolved, string postscript,
        FontWeight weight, bool italic, PdfFontResolutionMetrics? metrics, bool useLinuxFontconfig = true)
    {
        // Private collections (including homonymous fonts), mappings and unusual
        // bindings must not be filtered using the system inventory.
        if (!_skiaBackend || !_systemByName.TryGetValue(family, out var system) ||
            !ReferenceEquals(system, resolved.Family) || _defaultFamilies.Contains(family)) return true;
        if (useLinuxFontconfig)
        {
            bool discoveryCold = !_linuxDiscovery.IsValueCreated;
            LinuxFontconfigInventory? discovery;
            using (metrics.Measure("fontconfig-discovery")) discovery = _linuxDiscovery.Value;
            // A global superset avoids making Fontconfig aliases or weights
            // selection rules. Only a name absent from every usable program is
            // rejected; present/uncertain names retain the old Skia backend.
            if (discovery is { Postscript.Unknown: false } && !discovery.Postscript.Names.Contains(postscript))
            {
                if (metrics is not null)
                {
                    metrics.DiscoveryBackend = "Fontconfig";
                    metrics.DiscoveryEntries = discovery.Entries.Count;
                    metrics.DiscoveryFaces = discovery.FileFaces;
                    metrics.DiscoveryMetadataBytes = discovery.MetadataBytes;
                    metrics.IndexBuilds = Builds;
                    if (discoveryCold)
                    {
                        metrics.IndexBuildMilliseconds = discovery.Milliseconds;
                        metrics.DiscoveryEnumerationMilliseconds = discovery.EnumerationMilliseconds;
                        metrics.IndexNativeTypefaces = discovery.OpenedTypefaces;
                        metrics.IndexNameTables = discovery.NameTables;
                        metrics.IndexAllocatedBytes = discovery.AllocatedBytes;
                    }
                }
                foreach (var binding in Bindings(weight, italic)[family])
                    if (!binding.Invalid && CachedCanMatch(binding, postscript, metrics)) return true;
                return false;
            }
        }
        var lazy = _metadata.GetOrAdd((weight, italic), key => new Lazy<MetadataIndex>(
            () => Build(key.Weight, key.Italic), LazyThreadSafetyMode.ExecutionAndPublication));
        bool cold = !lazy.IsValueCreated;
        MetadataIndex index;
        using (metrics.Measure("index-await")) index = lazy.Value;
        if (metrics is not null)
        {
            metrics.IndexBuilds = Builds;
            if (cold)
            {
                metrics.IndexBuildMilliseconds = index.Milliseconds;
                metrics.IndexNativeQueries = index.NativeQueries;
                metrics.IndexNativeTypefaces = index.NativeTypefaces;
                metrics.IndexNameTables = index.NameTables;
                metrics.IndexAllocatedBytes = index.AllocatedBytes;
            }
        }
        if (!index.Bindings.TryGetValue(family, out var bindings)) return true;
        foreach (var binding in bindings)
        {
            if (binding.Invalid) continue; // The existing Typeface.Normalize would throw too.
            if (index.Names[binding.NativeFamily!].CanMatch(postscript)) return true;
            // Character matching or another text consumer can add a different
            // valid face to Avalonia's cache after the index was constructed.
            // Read that cache without creating a face before proving a mismatch.
            if (CachedCanMatch(binding, postscript, metrics)) return true;
        }
        return false;
    }

    private bool CachedCanMatch(Binding binding, string postscript, PdfFontResolutionMetrics? metrics)
    {
        if (metrics is not null) metrics.CachedTypefaceChecks++;
        if (!_manager.SystemFonts.TryGetNearestMatch(binding.NativeFamily!, binding.Style,
                binding.Weight, binding.Stretch, out var cached)) return false;
        using (metrics.Measure("cached-name-table"))
            return !cached.PlatformTypeface.TryGetTable(OpenTypeTag.Parse("name"), out var table) ||
                PdfRasterFontResolver.CouldMatchPostscript(table.Span, postscript);
    }

    private FrozenDictionary<string, Binding[]> Bindings(FontWeight weight, bool italic) =>
        _bindings.GetOrAdd((weight, italic), key => new(() => BuildBindings(key.Weight, key.Italic),
            LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private FrozenDictionary<string, Binding[]> BuildBindings(FontWeight weight, bool italic)
    {
        var styles = italic ? new[] { FontStyle.Italic, FontStyle.Oblique } : new[] { FontStyle.Normal };
        var bindings = new Dictionary<string, Binding[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in _systemByName.Values)
        {
            var row = new Binding[styles.Length];
            for (int i = 0; i < styles.Length; i++)
            {
                try
                {
                    var normalized = new Typeface(family, styles[i], weight).Normalize(out var nativeFamily);
                    row[i] = new(nativeFamily, normalized.Style, normalized.Weight, normalized.Stretch, false);
                }
                catch (Exception ex) when (ex is ArgumentException or FormatException)
                { row[i] = new(null, default, default, default, true); }
            }
            bindings.Add(family.Name, row);
        }
        return bindings.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private MetadataIndex Build(FontWeight weight, bool italic)
    {
        Interlocked.Increment(ref _builds);
        var clock = Stopwatch.StartNew();
        var styles = italic ? new[] { FontStyle.Italic, FontStyle.Oblique } : new[] { FontStyle.Normal };
        var bindings = Bindings(weight, italic);
        // SystemFontCollection normalizes the family/key but passes the original
        // requested style/weight to Skia. Identical native requests are deduplicated;
        // every original family and its cache key are still retained above.
        var families = bindings.Values.SelectMany(row => row).Where(b => !b.Invalid)
            .Select(b => b.NativeFamily!).Distinct(StringComparer.Ordinal).ToArray();
        var results = new PdfPostscriptMetadata[families.Length];
        int cursor = -1, nativeQueries = 0, typefaces = 0, tables = 0;
        long allocations = 0;
        var nativeStyles = styles.Select(s => new SKFontStyle((int)weight, (int)SKFontStyleWidth.Normal,
            s == FontStyle.Italic ? SKFontStyleSlant.Italic : s == FontStyle.Oblique ? SKFontStyleSlant.Oblique : SKFontStyleSlant.Upright)).ToArray();
        try
        {
            var workers = Enumerable.Range(0, Math.Min(8, families.Length)).Select(worker =>
                Task.Factory.StartNew(() =>
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    while (true)
                    {
                        int i = Interlocked.Increment(ref cursor);
                        if (i >= families.Length) break;
                        var names = new HashSet<string>(StringComparer.Ordinal);
                        bool unknown = false;
                        foreach (var style in nativeStyles)
                        {
                            Interlocked.Increment(ref nativeQueries);
                            using var face = SKFontManager.Default.MatchFamily(families[i], style);
                            if (face is null) continue;
                            Interlocked.Increment(ref typefaces);
                            if (!face.TryGetTableData(OpenTypeTag.Parse("name"), out var table))
                            {
                                // GlyphTypeface requires cmap and maxp. A native
                                // bitmap/Type1 face lacking them cannot be the
                                // accepted program. Cached alternatives are
                                // checked at lookup; the default family bypasses
                                // this filter so its normal fallback is preserved.
                                if (face.GetTableSize(OpenTypeTag.Parse("cmap")) > 0 &&
                                    face.GetTableSize(OpenTypeTag.Parse("maxp")) > 0) unknown = true;
                                continue;
                            }
                            Interlocked.Increment(ref tables);
                            var metadata = PdfPostscriptMetadata.Read(table);
                            unknown |= metadata.Unknown;
                            names.UnionWith(metadata.Names);
                        }
                        results[i] = new(names, unknown);
                    }
                    Interlocked.Add(ref allocations, GC.GetAllocatedBytesForCurrentThread() - before);
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            Task.WaitAll(workers);
        }
        finally { foreach (var style in nativeStyles) style.Dispose(); }
        var byQuery = families.Select((name, i) => KeyValuePair.Create(name, results[i]))
            .ToFrozenDictionary(StringComparer.Ordinal);
        return new(bindings, byQuery,
            clock.Elapsed.TotalMilliseconds, nativeQueries, typefaces, tables, allocations);
    }

    private readonly record struct Binding(string? NativeFamily, FontStyle Style, FontWeight Weight, FontStretch Stretch, bool Invalid);
    private sealed record MetadataIndex(FrozenDictionary<string, Binding[]> Bindings,
        FrozenDictionary<string, PdfPostscriptMetadata> Names, double Milliseconds,
        int NativeQueries, int NativeTypefaces, int NameTables, long AllocatedBytes);
}
