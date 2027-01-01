/*
 * OpenDarkGrave - Logiciel de gravure laser open-source
 * 
 * Copyright (C) 2026 LeSireDeGrave (Pinel S.)
 * 
 * Ce programme est un logiciel libre : vous pouvez le redistribuer
 * et/ou le modifier selon les termes de la GNU General Public License
 * telle que publiee par la Free Software Foundation, version 3 ou
 * (a votre choix) toute version ulterieure.
 * 
 * Ce programme est distribue dans l'espoir qu'il sera utile,
 * mais SANS AUCUNE GARANTIE ; sans meme la garantie implicite de
 * COMMERCIALISATION ou d'ADAPTATION A UN OBJET PARTICULIER.
 * Consultez la GNU General Public License pour plus de details.
 * 
 * Vous avez du recevoir une copie de la GNU General Public License
 * avec ce programme. Si ce n'est pas le cas, consultez :
 * <https://www.gnu.org/licenses/gpl-3.0.html>.
 */

using System;
using System.Collections.Generic;
using System.IO;

namespace OpenDarkLivery.Candidate.Core;

public enum FileType
{
    Vector,
    Image,
    Unknown,
    Project
}

public enum ProcessingAction
{
    Import,
    Engrave,
    Cut,
    Trace,
    Ignore,
    AskUser
}

public class FileAnalysis
{
    public string FilePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public FileType Type { get; set; }
    public long SizeBytes { get; set; }
    public string Extension { get; set; } = "";
    public bool IsValid { get; set; }
    public string? ErrorMessage { get; set; }
    public List<IShape>? Shapes { get; set; }
    public ProcessingAction SuggestedAction { get; set; }
    public bool CanProcess { get; set; }
}

public static class FileProcessor
{
    public static FileAnalysis AnalyzeFile(string filePath)
    {
        if (string.IsNullOrEmpty(filePath))
            throw new ArgumentException("File path cannot be empty", nameof(filePath));

        if (!File.Exists(filePath))
            throw new FileNotFoundException($"File not found: {filePath}");

        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        var fileName = Path.GetFileName(filePath);
        var fileInfo = new FileInfo(filePath);

        var analysis = new FileAnalysis
        {
            FilePath = filePath,
            FileName = fileName,
            Extension = extension,
            SizeBytes = fileInfo.Length,
            IsValid = true
        };

        var detection = DocumentFormatDetector.Detect(filePath);
        analysis.Type = detection.Format switch
        {
            DocumentFormat.Odg => FileType.Project,
            DocumentFormat.LightBurn or DocumentFormat.Cdr or DocumentFormat.Dxf or DocumentFormat.Svg or DocumentFormat.Pdf or DocumentFormat.AiPdf or
                DocumentFormat.AiProbable or DocumentFormat.PostScript => FileType.Vector,
            DocumentFormat.Png or DocumentFormat.Jpeg or DocumentFormat.Bmp or DocumentFormat.Tiff or
                DocumentFormat.WebP or DocumentFormat.Dds or DocumentFormat.Heic or DocumentFormat.Heif => FileType.Image,
            _ => FileType.Unknown
        };
        // Identification is not full validation; capability comes from the opening registry.
        analysis.IsValid = detection.Format != DocumentFormat.Unknown && !detection.IsInvalid;
        analysis.CanProcess = analysis.IsValid && ImportExportService.CanOpen(detection.Format);
        analysis.SuggestedAction = analysis.CanProcess ? ProcessingAction.Import : ProcessingAction.Ignore;
        analysis.ErrorMessage = detection.ErrorMessage;

        return analysis;
    }

    public static ProcessingAction GetUserDecision(FileAnalysis analysis)
    {
        if (!analysis.CanProcess) return ProcessingAction.Ignore;
        return analysis.SuggestedAction;
    }
}
