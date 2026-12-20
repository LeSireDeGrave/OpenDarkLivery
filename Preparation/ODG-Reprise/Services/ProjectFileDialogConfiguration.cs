// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using Avalonia.Platform.Storage;

namespace OpenDarkLivery.Candidate.Services;

public static class ProjectFileDialogConfiguration
{
    public const string Extension = ".odg";
    public static FilePickerFileType ProjectFiles { get; } = new("Projet OpenDarkLivery.Candidate (*.odg)")
    {
        Patterns = new[] { "*.odg", "*.ODG" },
        MimeTypes = new[] { "application/json", "application/octet-stream" }
    };
    public static FilePickerFileType AllFiles { get; } = new("Tous les fichiers")
    {
        Patterns = new[] { "*" }
    };
    public static FilePickerFileType SvgFiles { get; } = new("SVG — nouveau projet ODG (*.svg)")
    {
        Patterns = new[] { "*.svg", "*.SVG" },
        MimeTypes = new[] { "image/svg+xml" }
    };
    public static FilePickerFileType RasterFiles { get; } = new("Images PNG, JPEG, BMP, WebP, DDS")
    {
        Patterns = new[] { "*.png", "*.PNG", "*.jpg", "*.JPG", "*.jpeg", "*.JPEG", "*.bmp", "*.BMP", "*.webp", "*.WEBP", "*.dds", "*.DDS" },
        MimeTypes = new[] { "image/png", "image/jpeg", "image/bmp", "image/webp" }
    };
    public static FilePickerFileType PdfFiles { get; } = new("Documents PDF (*.pdf)")
    {
        Patterns = new[] { "*.pdf", "*.PDF" },
        MimeTypes = new[] { "application/pdf" }
    };

    public static FilePickerFileType CdrFiles { get; } = new("Dessins CorelDRAW (*.cdr)")
    {
        Patterns = new[] { "*.cdr", "*.CDR" }
    };

    public static FilePickerFileType DxfFiles { get; } = new("Dessins DXF (*.dxf)")
    {
        Patterns = new[] { "*.dxf", "*.DXF" }
    };

    public static string EnsureExtension(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Le chemin est vide.", nameof(path));
        return string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase)
            ? path : path + Extension;
    }
}
