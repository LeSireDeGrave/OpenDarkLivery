// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

// Optional discovery through an already-installed system tool. No library,
// installation requirement, shell, persistent cache or font selection is added.
internal sealed record FontconfigFontEntry(string File, int Index, IReadOnlyList<string> Families,
    string Style, string Weight, string Slant, IReadOnlyList<string> Postscripts, string Charset)
{
    internal string Family => string.Join(",", Families);
    internal string Postscript => string.Join(",", Postscripts);
    // FreeType encodes a named variable instance in the high 16 bits. The
    // underlying sfnt/name table belongs to the collection face in the low bits.
    internal int CollectionFace => Index & 0xffff;
}

internal sealed record LinuxFontconfigInventory(PdfPostscriptMetadata Postscript,
    IReadOnlyList<FontconfigFontEntry> Entries, double Milliseconds,
    double EnumerationMilliseconds, int FileFaces, int OpenedTypefaces,
    int NameTables, long MetadataBytes, long AllocatedBytes, long OutputBytes,
    IReadOnlyList<string> UncertainFamilies);

internal static class LinuxFontconfigDiscovery
{
    private const string Executable = "/usr/bin/fc-list";
    private const string Format = "<font><file>%{file|xmlescape}</file><index>%{index}</index>" +
        "<families>%{[]family{<family>%{family|xmlescape}</family>}}</families>" +
        "<style>%{style|xmlescape}</style><weight>%{weight}</weight><slant>%{slant}</slant>" +
        "<postscripts>%{[]postscriptname{<name>%{postscriptname|xmlescape}</name>}}</postscripts>" +
        "<charset>%{charset}</charset></font>\n";

    internal static LinuxFontconfigInventory? TryLoad()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(Executable)) return null;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        try
        {
            var info = new ProcessStartInfo(Executable)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            info.ArgumentList.Add("--format");
            info.ArgumentList.Add(Format);
            // Diagnostics must not contaminate the machine-readable inventory.
            info.Environment.Remove("FC_DEBUG");
            using var process = Process.Start(info);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            string text = output.GetAwaiter().GetResult();
            string stderr = error.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || stderr.Length != 0 || text.Length == 0) return null;
            double enumeration = clock.Elapsed.TotalMilliseconds;
            var entries = Parse(text);
            if (entries.Length == 0) return null;
            var names = new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<(string File, int Face)>();
            var inspectedNativeFamilies = new HashSet<string>(StringComparer.Ordinal);
            bool unknown = false;
            var uncertain = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int opened = 0, tables = 0;
            long bytes = 0;
            foreach (var entry in entries)
            {
                // Fontconfig may expose a sanitized PS name or a variable
                // instance name. Retaining it only makes the filter more
                // conservative; actual name-table strings are also required.
                foreach (var name in entry.Postscripts)
                    if (name.Length != 0) names.Add(name);
                if (!seen.Add((entry.File, entry.CollectionFace))) continue;
                try
                {
                    if (PdfFontFileMetadata.TryRead(entry.File, entry.CollectionFace, out var fileMetadata, out var fileBytes))
                    {
                        if (fileBytes > 0) tables++;
                        bytes += fileBytes;
                        names.UnionWith(fileMetadata.Names);
                        unknown |= fileMetadata.Unknown;
                        if (fileMetadata.Unknown) uncertain.Add(entry.Family);
                        continue;
                    }
                    // Direct file/face access avoids thousands of MatchFamily
                    // calls for non-sfnt formats. The owned face is released
                    // here, never cached. Uncertainty retains native discovery.
                    using var face = SKTypeface.FromFile(entry.File, entry.CollectionFace);
                    if (face is null)
                    {
                        // Some Fontconfig entries use wrappers unsupported by
                        // direct file loading. Inspect their native style sets
                        // instead. Empty/unusable faces cannot pass Avalonia;
                        // any unknown usable name retains the old backend.
                        foreach (var family in entry.Families)
                        {
                            if (!inspectedNativeFamilies.Add(family)) continue;
                            using var set = SKFontManager.Default.GetFontStyles(family);
                            for (int i = 0; i < set.Count; i++)
                            {
                                using var item = set.CreateTypeface(i);
                                if (item is null) continue;
                                opened++;
                                if (!item.TryGetTableData(0x6e616d65, out var nativeTable))
                                {
                                    if (item.GetTableSize(0x636d6170) > 0 && item.GetTableSize(0x6d617870) > 0)
                                    { unknown = true; uncertain.Add(family); }
                                    continue;
                                }
                                tables++; bytes += nativeTable.Length;
                                var nativeMetadata = PdfPostscriptMetadata.Read(nativeTable);
                                names.UnionWith(nativeMetadata.Names);
                                unknown |= nativeMetadata.Unknown;
                                if (nativeMetadata.Unknown) uncertain.Add(family);
                            }
                        }
                        continue;
                    }
                    opened++;
                    if (!face.TryGetTableData(0x6e616d65, out var table))
                    {
                        // Avalonia's GlyphTypeface requires cmap and maxp.
                        if (face.GetTableSize(0x636d6170) > 0 && face.GetTableSize(0x6d617870) > 0)
                        { unknown = true; uncertain.Add(entry.Family); uncertain.Add(face.FamilyName); }
                        continue;
                    }
                    tables++;
                    bytes += table.Length;
                    var metadata = PdfPostscriptMetadata.Read(table);
                    names.UnionWith(metadata.Names);
                    unknown |= metadata.Unknown;
                    if (metadata.Unknown) { uncertain.Add(entry.Family); uncertain.Add(face.FamilyName); }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                { unknown = true; uncertain.Add(entry.Family); }
            }
            return new(new(names, unknown), Array.AsReadOnly(entries), clock.Elapsed.TotalMilliseconds,
                enumeration, seen.Count, opened, tables, bytes,
                GC.GetAllocatedBytesForCurrentThread() - allocated, Encoding.UTF8.GetByteCount(text),
                Array.AsReadOnly(uncertain.ToArray()));
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or FormatException or ArgumentException or InvalidOperationException or XmlException)
        { return null; } // Preserve the existing discovery backend on any uncertainty.
    }

    internal static FontconfigFontEntry[] Parse(string text)
    {
        var entries = new List<FontconfigFontEntry>();
        var root = XElement.Parse("<fonts>" + text + "</fonts>");
        foreach (var font in root.Elements())
        {
            if (font.Name != "font" || font.Elements().Count() != 8 ||
                !int.TryParse(font.Element("index")?.Value, NumberStyles.None,
                    CultureInfo.InvariantCulture, out int index)) throw new FormatException("Invalid Fontconfig inventory");
            string file = font.Element("file")?.Value ?? string.Empty;
            if (!Path.IsPathFullyQualified(file)) throw new FormatException("Fontconfig path is not absolute");
            var families = font.Element("families")?.Elements("family").Select(e => e.Value).ToArray();
            var postscripts = font.Element("postscripts")?.Elements("name").Select(e => e.Value).ToArray();
            if (families is null || families.Length == 0 || postscripts is null)
                throw new FormatException("Invalid Fontconfig name lists");
            entries.Add(new(file, index, Array.AsReadOnly(families), font.Element("style")?.Value ?? "",
                font.Element("weight")?.Value ?? "", font.Element("slant")?.Value ?? "",
                Array.AsReadOnly(postscripts), font.Element("charset")?.Value ?? ""));
        }
        return entries.ToArray();
    }

}
