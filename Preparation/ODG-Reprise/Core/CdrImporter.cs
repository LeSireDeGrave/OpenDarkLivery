// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Runtime.InteropServices;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("CdrPrototype")]

namespace OpenDarkLivery.Candidate.Core;

public sealed record CdrPage(Document Document, string Svg, IReadOnlyList<string> Limitations);
public sealed record CdrResult(IReadOnlyList<CdrPage> Pages, string StandardError, TimeSpan ConversionTime);

/// <summary>Shared headless CDR conversion, used by the product and the prototype harness.</summary>
public sealed class CdrImporter(string helper, string temporaryRoot, TimeSpan timeout) : IImporter
{
    public CdrImporter() : this(PrivateHelperPath, Path.Combine(Path.GetTempPath(), "OpenDarkLivery.Candidate", "cdr"), TimeSpan.FromSeconds(30)) { }
    internal static string PrivateHelperPath => Path.Combine(AppContext.BaseDirectory, "runtimes",
        RuntimeInformation.RuntimeIdentifier, "native", "cdr", OperatingSystem.IsWindows() ? "cdr2xhtml.exe" : "cdr2xhtml");
    public string FormatName => "CDR";
    public string[] SupportedExtensions => new[] { ".cdr" };
    public bool CanImport(string path) => Path.GetExtension(path).Equals(".cdr", StringComparison.OrdinalIgnoreCase);
    public IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();
    public IDocument Import(string path) => Task.Run(() => ImportDocumentAsync(path)).GetAwaiter().GetResult();

    public async Task<IDocument> ImportDocumentAsync(string path, CancellationToken cancellation = default)
    {
        Warnings = Array.Empty<string>();
        var detection = DocumentFormatDetector.Detect(path);
        if (detection.Format != DocumentFormat.Cdr || detection.IsInvalid)
            throw new CdrImportException("Fichier CDR invalide ou endommagé.");
        if (!File.Exists(helper))
            throw new CdrImportException("Le helper CDR privé est indisponible sur cette plateforme. Réinstallez le composant CDR fourni avec ODG.", kind: ImportDiagnosticKind.Dependency);
        try
        {
            var result = await ImportAsync(path, cancellation);
            if (result.Pages.Count != 1)
                throw new CdrImportException("CDR reconnu, mais l’ouverture de plusieurs pages n’est pas encore disponible.", kind: ImportDiagnosticKind.Unsupported);
            Warnings = result.Pages[0].Limitations.Distinct().ToArray();
            return result.Pages[0].Document;
        }
        catch (CdrImportException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (TimeoutException ex) { throw new CdrImportException("Conversion CDR interrompue : délai dépassé.", ex, kind: ImportDiagnosticKind.Limit); }
        catch (System.ComponentModel.Win32Exception ex)
        { throw new CdrImportException("Le helper CDR privé ou ses bibliothèques sont indisponibles sur cette plateforme.", ex, kind: ImportDiagnosticKind.Dependency); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException or ArgumentException or InvalidOperationException)
        { throw new CdrImportException(ImportDiagnostics.Read(ex).Message!, ex, ImportDiagnostics.Read(ex).Kind); }
    }

    public async Task<CdrResult> ImportAsync(string path, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) throw new FileNotFoundException("CDR source missing", path);
        if (new FileInfo(path).Length > Persistence.ProjectPersistenceLimits.MaxFileSizeBytes)
            throw new CdrImportException("Fichier CDR trop volumineux : limite de 50 Mio. Aucun contenu n’a été ajouté.", kind: ImportDiagnosticKind.Limit);
        var watch = Stopwatch.StartNew();
        var output = await RunAsync(helper, new[] { path }, timeout, cancellation);
        var pages = ExtractPages(output.Stdout, cancellation);
        if (pages.Count == 0) throw ImportDiagnostics.Exception(new(ImportDiagnosticKind.Internal, "Le lecteur CDR n’a retourné aucune page."));
        var results = new List<CdrPage>();
        foreach (var svg in pages)
        {
            cancellation.ThrowIfCancellationRequested();
            var root = XElement.Parse(svg);
            var diagnostics = CdrSvgDiagnostics.Inspect(root, cancellation);
            var folder = Path.Combine(Path.GetFullPath(temporaryRoot), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var file = Path.Combine(folder, "page.svg");
                await File.WriteAllTextAsync(file, svg, cancellation);
                // Same importer/parser as SVG. No alternate vector model or path conversion.
                var importer = new SvgImporter(new GeometryService());
                Document doc;
                try { doc = (Document)await Task.Run(() => importer.Import(file), cancellation); }
                catch (InvalidDataException ex) when (ex.InnerException is NotSupportedException unsupported)
                { throw new CdrImportException($"CDR non représentable : {unsupported.Message} Aucun contenu n’a été ajouté.", ex, kind: ImportDiagnostics.Read(ex).Kind); }
                cancellation.ThrowIfCancellationRequested();
                doc.WidthMm = Dimension(root.Attribute("width")?.Value);
                doc.HeightMm = Dimension(root.Attribute("height")?.Value);
                doc.Title = Path.GetFileNameWithoutExtension(path);
                doc.ValidateDxfImport();
                var limits = new List<string>(importer.Warnings);
                limits.AddRange(diagnostics);
                limits.AddRange(CdrSvgDiagnostics.HelperWarnings(output.Stderr));
                limits.Add("Les calques CorelDRAW ne sont pas conservés par libcdr ; les groupes disponibles sont conservés.");
                results.Add(new(doc, svg, limits));
            }
            finally { Directory.Delete(folder, recursive: true); }
        }
        return new(results, output.Stderr, watch.Elapsed);
    }

    internal static IReadOnlyList<string> ExtractPages(string xhtml, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        XmlReader CreateReader() => XmlReader.Create(new StringReader(xhtml), new XmlReaderSettings
        { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 64 * 1024 * 1024 });
        using (var probe = CreateReader())
            while (probe.Read())
            {
                cancellation.ThrowIfCancellationRequested();
                if (probe.Depth > Persistence.ProjectPersistenceLimits.MaxJsonDepth)
                    throw ImportDiagnostics.Exception(new(ImportDiagnosticKind.Limit, "Sortie XML CDR trop profonde."));
            }
        using var reader = CreateReader();
        var xml = XDocument.Load(reader);
        return xml.Descendants(XName.Get("svg", "http://www.w3.org/2000/svg"))
            .Where(e => !e.Ancestors().Any(a => a.Name.LocalName == "svg"))
            .Select(e => new XElement(e).ToString()).ToArray();
    }

    internal static double Dimension(string? value)
    {
        var match = Regex.Match(value ?? "", @"^\s*([0-9]+(?:\.[0-9]+)?)\s*(in|mm|cm|pt|px)?\s*$");
        if (!match.Success) throw new InvalidDataException("Unknown SVG physical dimension: " + value);
        var size = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var mm = size * (match.Groups[2].Value switch { "in" => 25.4, "cm" => 10, "pt" => 25.4 / 72, "mm" => 1, _ => 25.4 / 96 });
        if (!double.IsFinite(mm) || mm <= 0) throw new InvalidDataException("Invalid SVG dimension.");
        return mm;
    }

    internal static async Task<(string Stdout, string Stderr)> RunAsync(string executable, IReadOnlyList<string> arguments,
        TimeSpan timeout, CancellationToken cancellation = default)
    {
        executable = Path.GetFullPath(executable);
        if (!File.Exists(executable)) throw new FileNotFoundException("Private libcdr helper missing", executable);
        using var budget = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, budget.Token);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(executable)!
        };
        foreach (var arg in arguments) info.ArgumentList.Add(arg);
        // Private DLL directory + system runtime only; never mutate the system PATH.
        info.Environment["PATH"] = Path.GetDirectoryName(executable)! + Path.PathSeparator +
            (OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.System) : "/usr/bin:/bin");
        using var process = new Process { StartInfo = info };
        process.Start();
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } });
        async Task<string> Read(StreamReader stream, int limit)
        {
            var result = new StringBuilder(); var buffer = new char[8192];
            try
            {
                int count;
                while ((count = await stream.ReadAsync(buffer.AsMemory(), token)) != 0)
                {
                    if (result.Length + count > limit) throw ImportDiagnostics.Exception(new(ImportDiagnosticKind.Limit, "Sortie du lecteur CDR trop volumineuse."));
                    result.Append(buffer, 0, count);
                }
                return result.ToString();
            }
            catch { linked.Cancel(); throw; }
        }
        var stdout = Read(process.StandardOutput, 64 * 1024 * 1024);
        var stderr = Read(process.StandardError, 1024 * 1024);
        try
        {
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(token));
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw ImportDiagnostics.Exception(new(ImportDiagnosticKind.Internal, "La conversion CDR a échoué."));
            return (stdout.Result, stderr.Result);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !cancellation.IsCancellationRequested)
        { throw new TimeoutException("libcdr conversion timed out."); }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
    }
}

public sealed class CdrImportException(string message, Exception? inner = null, ImportDiagnosticKind kind = ImportDiagnosticKind.Invalid) : Exception(message, inner), IImportDiagnosticFailure
{
    public ImportDiagnosticKind DiagnosticKind { get; } = kind;
}
