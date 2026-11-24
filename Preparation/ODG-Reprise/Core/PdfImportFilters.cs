// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Rendering.Skia;
using UglyToad.PdfPig.Tokens;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Bounds Flate expansion before the parser allocates the decoded stream.</summary>
internal sealed class PdfImportFilters(PdfImportBudget budget) : IFilterProvider
{
    private readonly IFilterProvider _inner = SkiaRenderingFilterProvider.Instance;
    private IReadOnlyList<IFilter> Wrap(IReadOnlyList<IFilter> filters) => filters.Select(f => (IFilter)new Guard(f, budget)).ToArray();
    public IReadOnlyList<IFilter> GetFilters(DictionaryToken dictionary) => Wrap(_inner.GetFilters(dictionary));
    public IReadOnlyList<IFilter> GetNamedFilters(IReadOnlyList<NameToken> names) => Wrap(_inner.GetNamedFilters(names));
    public IReadOnlyList<IFilter> GetAllFilters() => Wrap(_inner.GetAllFilters());

    private sealed class Guard(IFilter inner, PdfImportBudget budget) : IFilter
    {
        public bool IsSupported => inner.IsSupported;
        public Memory<byte> Decode(Memory<byte> input, DictionaryToken dictionary, IFilterProvider provider, int index)
        {
            if (inner is FlateFilter)
            {
                using var source = new MemoryStream(input.ToArray(), false);
                using var inflater = new ZLibStream(source, CompressionMode.Decompress);
                var buffer = new byte[8192];
                long size = 0;
                int read;
                while ((read = inflater.Read(buffer)) != 0)
                {
                    size += read;
                    if (size > budget.Limits.MaxDecodedBytes)
                        throw new PdfImportException("Flux PDF décompressé trop volumineux.", kind: ImportDiagnosticKind.Limit);
                }
                budget.Decoded(size);
            }
            var decoded = inner.Decode(input, dictionary, provider, index);
            if (inner is not FlateFilter) budget.Decoded(decoded.Length);
            return decoded;
        }
    }
}
