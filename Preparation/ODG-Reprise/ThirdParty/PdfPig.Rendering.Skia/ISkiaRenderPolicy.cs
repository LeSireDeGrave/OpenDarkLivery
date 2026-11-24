// SPDX-License-Identifier: Apache-2.0
// ODG controlled rendering policy; upstream provenance is recorded in README.ODG.md.
using System;
using SkiaSharp;
using UglyToad.PdfPig.PdfFonts;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Tokenization.Scanner;

namespace UglyToad.PdfPig.Rendering.Skia;

/// <summary>Optional host policy: exact font programs and per-import safety budgets.</summary>
public interface ISkiaRenderPolicy
{
    /// <summary>Return an owned verified typeface, or throw; no renderer fallback follows.</summary>
    SKTypeface ResolveFont(IFont font, string unicode);
    /// <summary>Charge operations and enter a resource scope. Dispose on leaving it.</summary>
    IDisposable EnterOperations(int count);
    /// <summary>Validate graphics stack depth before a push.</summary>
    void CheckStack(int depth);
    /// <summary>Check image dimensions and nested masks before decoding.</summary>
    void ValidateImage(DictionaryToken dictionary, IPdfTokenScanner scanner);
    /// <summary>Charge an image or intermediate raster allocation before allocating.</summary>
    void AllocateImage(int width, int height);
}
