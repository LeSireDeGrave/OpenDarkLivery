// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

public sealed record CdrPreviewResource(string Name, string MediaType, byte[] Bytes);

/// <summary>Bounded embedded preview reader shared with the CDR prototype. Never extracts ZIP paths.</summary>
public static class CdrPreviewSource
{
    internal const int Limit = 16 * 1024 * 1024;
    public static IReadOnlyList<CdrPreviewResource> Read(string file, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(file);
        if (stream.Length is < 12 or > 32 * 1024 * 1024) throw ImportDiagnostics.WithKind(new InvalidDataException("CDR preview source exceeds limits."), stream.Length < 12 ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Limit);
        using var reader = new BinaryReader(stream);
        var magic = reader.ReadUInt32(); stream.Position = 0;
        var result = new List<CdrPreviewResource>(); var total = 0;
        if (magic == 0x04034b50)
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            if (zip.Entries.Count > 4096) throw ImportDiagnostics.WithKind(new InvalidDataException("Too many CDR ZIP entries."), ImportDiagnosticKind.Limit);
            var entries = zip.Entries.Where(e => e.FullName is "previews/thumbnail.png" or "previews/page1.png" or
                "metadata/thumbnails/thumbnail.bmp" or "metadata/thumbnails/page1.bmp")
                .OrderBy(e => e.FullName.Contains("thumbnail.", StringComparison.Ordinal) ? 0 : 1).ToArray();
            if (entries.Length > 4) throw new InvalidDataException("Duplicate CDR preview resources.");
            foreach (var entry in entries)
            {
                cancellation.ThrowIfCancellationRequested();
                if (entry.Length > Limit - total) throw ImportDiagnostics.WithKind(new InvalidDataException("CDR previews exceed total limit."), ImportDiagnosticKind.Limit);
                using var input = entry.Open(); using var output = new MemoryStream();
                var buffer = new byte[8192]; int count;
                while ((count = input.Read(buffer)) != 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (output.Length + count > Limit - total) throw ImportDiagnostics.WithKind(new InvalidDataException("CDR preview inflated beyond limit."), ImportDiagnosticKind.Limit);
                    output.Write(buffer, 0, count);
                }
                var bytes = output.ToArray(); total += bytes.Length;
                result.Add(new(entry.FullName, entry.FullName.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/bmp", bytes));
            }
        }
        else if (magic == 0x46464952)
        {
            stream.Position = 4;
            var end = (long)reader.ReadUInt32() + 8;
            if (end > stream.Length || end < 12 || reader.ReadByte() != 'C' || reader.ReadByte() != 'D' || reader.ReadByte() != 'R')
                throw new InvalidDataException("Invalid CDR RIFF.");
            stream.Position = 12;
            while (stream.Position < end)
            {
                cancellation.ThrowIfCancellationRequested();
                if (end - stream.Position < 8) throw new InvalidDataException("Truncated CDR RIFF chunk.");
                var tag = reader.ReadUInt32(); var size = reader.ReadUInt32(); var start = stream.Position;
                if (start + size + size % 2 > end) throw new InvalidDataException("Truncated CDR RIFF chunk.");
                if (tag == 0x50534944 && size >= 4)
                {
                    if (size - 4 > Limit - total || result.Count >= 4) throw ImportDiagnostics.WithKind(new InvalidDataException("CDR previews exceed total limit."), ImportDiagnosticKind.Limit);
                    var kind = reader.ReadUInt32();
                    if (kind == 8)
                    {
                        var bytes = reader.ReadBytes((int)size - 4); total += bytes.Length;
                        result.Add(new("RIFF/DISP", "image/x-dib", bytes));
                    }
                }
                stream.Position = start + size + size % 2;
            }
        }
        else throw new InvalidDataException("Unknown CDR container.");
        cancellation.ThrowIfCancellationRequested();
        return result;
    }
}
