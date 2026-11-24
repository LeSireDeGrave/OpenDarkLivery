// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;
using UglyToad.PdfPig.Fonts.TrueType;
using UglyToad.PdfPig.Fonts.TrueType.Parser;
using UglyToad.PdfPig.PdfFonts;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Resolves verified font programs, without extracting any ODG glyph contours.</summary>
internal static class PdfRasterFontResolver
{
    internal static SKTypeface Resolve(IFont font, string unicode, string? substituteFamily = null, Action<string>? warn = null,
        PdfFontResolutionMetrics? metrics = null, bool useLinuxFontconfig = true)
    {
        var clock = metrics is null ? null : Stopwatch.StartNew();
        long allocatedBefore = metrics is null ? 0 : GC.GetAllocatedBytesForCurrentThread();
        try
        {
            var name = font.Name?.Data ?? string.Empty;
            var weight = font.Details.Weight > 0 ? (FontWeight)font.Details.Weight : FontWeight.Normal;
            var italic = font.Details.IsItalic;
            // Base14 AFM "Medium" is PdfPig weight 500; the exact regular Helvetica
            // program is weight 400. Share vector classification, without changing PDF metrics.
            if (PdfHelveticaOutlines.TryGetStandard14Style(font, out var standardWeight, out var standardStyle))
            {
                weight = standardWeight;
                italic = standardStyle != FontStyle.Normal;
            }
            // Match the actual PostScript name, across installed families. No per-family aliases.
            // The renderer reaches this only after its embedded glyph program could not render.
            FontManager manager;
            try { manager = FontManager.Current; }
            catch (InvalidOperationException) { throw Missing(name); }
            PdfFontSessionIndex session;
            IReadOnlyList<(string Name, ResolvedTextFont Font)> families;
            using (metrics.Measure("snapshot"))
            {
                session = PdfFontSessionIndex.For(manager);
                families = TextFontResolver.CaptureAvailableFonts(session.SystemFamilies);
            }
            if (metrics is not null) metrics.AvailableFamilies = families.Count;
            (string Name, ResolvedTextFont Font)[] ordered;
            using (metrics.Measure("sort-startswith"))
                ordered = families.OrderByDescending(f => name.StartsWith(f.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach (var family in ordered)
            {
                if (!name.StartsWith(family.Name, StringComparison.OrdinalIgnoreCase) &&
                    !session.CanMatch(family.Name, family.Font, name, weight, italic, metrics, useLinuxFontconfig)) continue;
                if (metrics is not null) metrics.ExaminedFamilies++;
                var exact = TryFace(manager, family.Name, family.Font, name, weight, italic, unicode, out _, metrics);
                if (exact is not null)
                {
                    if (metrics is not null) metrics.SelectedFamily = exact.FamilyName;
                    return exact;
                }
            }
            if (!string.IsNullOrWhiteSpace(substituteFamily) && warn is not null)
            {
                var selected = families.FirstOrDefault(f => string.Equals(f.Name, substituteFamily, StringComparison.OrdinalIgnoreCase));
                var resolved = selected.Name is null ? TextFontResolver.Resolve(substituteFamily) : selected.Font;
                var substitute = TryFace(manager, substituteFamily, resolved, null, weight, italic, unicode, out var actualName, metrics);
                if (substitute is not null)
                {
                    try { warn($"Police PDF « {name} » remplacée par « {actualName} » ({substituteFamily}). Le texte n'est pas strictement fidèle à la police source."); }
                    catch { substitute.Dispose(); throw; }
                    if (metrics is not null) metrics.SelectedFamily = substitute.FamilyName;
                    return substitute;
                }
            }
            throw Missing(name);
        }
        finally
        {
            if (metrics is not null)
            {
                metrics.Elapsed = clock!.Elapsed;
                metrics.AllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            }
        }
    }

    private static SKTypeface? TryFace(FontManager manager, string family, ResolvedTextFont resolved, string? requiredPostscript,
        FontWeight weight, bool italic, string unicode, out string? postscript, PdfFontResolutionMetrics? metrics)
    {
        postscript = null;
        if (!resolved.IsRequestedFamilyAvailable || !string.Equals(resolved.RenderedFamilyName, family, StringComparison.OrdinalIgnoreCase)) return null;
        foreach (var style in italic ? new[] { FontStyle.Italic, FontStyle.Oblique } : new[] { FontStyle.Normal })
        {
            try
            {
                GlyphTypeface? glyph;
                bool found;
                using (metrics.Measure("glyph-lookup-create"))
                    found = manager.TryGetGlyphTypeface(new Typeface(resolved.Family, style, weight), out glyph);
                if (!found) continue;
                if (metrics is not null) metrics.OpenedTypefaces++;
                bool styleMatches;
                using (metrics.Measure("weight-style-simulations"))
                    styleMatches = !(glyph!.FontSimulations != FontSimulations.None || glyph.PlatformTypeface.FontSimulations != FontSimulations.None ||
                        glyph.Weight != weight || glyph.Stretch != Avalonia.Media.FontStretch.Normal ||
                        (italic ? glyph.Style == FontStyle.Normal : glyph.Style != FontStyle.Normal));
                if (!styleMatches) continue;
                // Reject only a proven name mismatch. Unsupported/malformed name
                // metadata takes the existing full-program validation path.
                bool nameMatches = true;
                if (requiredPostscript is not null)
                {
                    using (metrics.Measure("name-table"))
                        if (glyph!.PlatformTypeface.TryGetTable(OpenTypeTag.Parse("name"), out var names))
                            nameMatches = CouldMatchPostscript(names.Span, requiredPostscript);
                }
                if (!nameMatches) continue;
                Stream? stream;
                using (metrics.Measure("full-stream-open")) found = glyph!.PlatformTypeface.TryGetStream(out stream);
                if (!found) continue;
                using (stream)
                using (var bytes = new MemoryStream())
                {
                    using (metrics.Measure("full-stream-copy")) stream!.CopyTo(bytes);
                    if (metrics is not null) { metrics.ReadStreams++; metrics.ReadBytes += bytes.Length; }
                    TrueTypeFont program;
                    using (metrics.Measure("program-parse")) program = TrueTypeFontParser.Parse(new TrueTypeDataBytes(bytes.ToArray()));
                    postscript = program.TableRegister.NameTable?.GetPostscriptName();
                    if (string.IsNullOrEmpty(postscript) || (requiredPostscript is not null && postscript != requiredPostscript) || program.GetUnitsPerEm() <= 0) continue;
                    // Skia must own a native copy: the managed stream is disposed below.
                    SKTypeface? face;
                    using (metrics.Measure("native-program-copy-create"))
                    {
                        using var data = SKData.CreateCopy(bytes.ToArray());
                        face = SKTypeface.FromData(data);
                    }
                    if (face is null) continue;
                    bool valid;
                    using (metrics.Measure("final-family-weight-style"))
                        valid = string.Equals(face.FamilyName, family, StringComparison.OrdinalIgnoreCase) && face.FontWeight == (int)weight &&
                            (italic ? face.FontSlant != SKFontStyleSlant.Upright : face.FontSlant == SKFontStyleSlant.Upright);
                    bool covered;
                    using (metrics.Measure("final-unicode")) covered = valid && face.ContainsGlyphs(unicode);
                    if (!covered)
                    { face.Dispose(); continue; }
                    return face; // Ownership transfers to the document-scoped renderer cache.
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException or IOException or NotSupportedException or UglyToad.PdfPig.Fonts.InvalidFontFormatException)
            { /* An unusable installed program is not a match. No source PDF is changed. */ }
        }
        return null;
    }

    internal static bool CouldMatchPostscript(ReadOnlySpan<byte> table, string expected) =>
        PdfPostscriptMetadata.Read(table).CanMatch(expected);

    private static PdfImportException Missing(string name) => new(
        $"Police PDF « {name} » : aucun programme de police exact utilisable pour le rendu raster. Aucune substitution de police effectuée.", kind: ImportDiagnosticKind.Unsupported);

}

internal sealed class PdfFontResolutionMetrics
{
    internal int AvailableFamilies { get; set; }
    internal int ExaminedFamilies { get; set; }
    internal int OpenedTypefaces { get; set; }
    internal int ReadStreams { get; set; }
    internal long ReadBytes { get; set; }
    internal long AllocatedBytes { get; set; }
    internal int IndexBuilds { get; set; }
    internal double IndexBuildMilliseconds { get; set; }
    internal int IndexNativeQueries { get; set; }
    internal int IndexNativeTypefaces { get; set; }
    internal int IndexNameTables { get; set; }
    internal long IndexAllocatedBytes { get; set; }
    internal int CachedTypefaceChecks { get; set; }
    internal string? DiscoveryBackend { get; set; }
    internal int DiscoveryEntries { get; set; }
    internal int DiscoveryFaces { get; set; }
    internal long DiscoveryMetadataBytes { get; set; }
    internal double DiscoveryEnumerationMilliseconds { get; set; }
    internal Dictionary<string, PdfFontProfileEntry> Profile { get; } = new();
    internal TimeSpan Elapsed { get; set; }
    internal string? SelectedFamily { get; set; }
}

internal sealed class PdfFontProfileEntry
{
    public int Calls { get; set; }
    public double Milliseconds { get; set; }
}

internal static class PdfFontProfiling
{
    internal static PdfFontProfileScope Measure(this PdfFontResolutionMetrics? metrics, string stage) => new(metrics, stage);
}

internal readonly struct PdfFontProfileScope : IDisposable
{
    private readonly PdfFontResolutionMetrics? _metrics;
    private readonly string _stage;
    private readonly long _start;
    internal PdfFontProfileScope(PdfFontResolutionMetrics? metrics, string stage)
    { _metrics = metrics; _stage = stage; _start = metrics is null ? 0 : Stopwatch.GetTimestamp(); }
    public void Dispose()
    {
        if (_metrics is null) return;
        if (!_metrics.Profile.TryGetValue(_stage, out var entry)) _metrics.Profile[_stage] = entry = new();
        entry.Calls++;
        entry.Milliseconds += Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
    }
}
