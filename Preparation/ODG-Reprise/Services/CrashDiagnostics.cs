// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

public enum DiagnosticEvent { Started, Ready, Command, UnobservedTask, Fatal, CleanExit }
public enum CrashOrigin { AbnormalExit, EntryPoint, AppDomain, Dispatcher }
public sealed record DiagnosticEntry(DateTimeOffset TimeUtc, DiagnosticEvent Event, string Detail);
public sealed record DiagnosticException(string Type, int HResult, string[] Frames);
public sealed record CrashReport(Guid Id, string Product, string Version, string Commit,
    DateTimeOffset? BuildUtc, DateTimeOffset StartedUtc, DateTimeOffset RecordedUtc,
    string Platform, string Architecture, string Runtime, CrashOrigin Origin,
    DiagnosticException[] Exceptions, DiagnosticEntry[] Journal)
{
    // Deliberately excludes Exception.Message/Data/ToString, paths, document data and OS identifiers.
    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine("Local crash report — format 1");
        text.AppendLine($"Product: {CrashDiagnostics.Identifier(Product)}");
        text.AppendLine($"Version: {CrashDiagnostics.Identifier(Version)}");
        text.AppendLine($"Commit: {CrashDiagnostics.Identifier(Commit)}");
        text.AppendLine($"Build UTC: {BuildUtc:O}");
        text.AppendLine($"Session: {Id:D}");
        text.AppendLine($"Started UTC: {StartedUtc:O}");
        text.AppendLine($"Recorded UTC: {RecordedUtc:O}");
        text.AppendLine($"OS: {CrashDiagnostics.Identifier(Platform)} / {CrashDiagnostics.Identifier(Architecture)}");
        text.AppendLine($"Runtime: {CrashDiagnostics.Identifier(Runtime)}");
        text.AppendLine($"Reason: {Origin}");
        text.AppendLine("Exception messages, file paths and document content are omitted.");
        if (Exceptions.Length == 0)
            text.AppendLine("No managed exception was captured. An abnormal exit does not establish its cause.");
        foreach (var exception in Exceptions.Take(CrashDiagnostics.MaxExceptions))
        {
            text.AppendLine($"Exception: {CrashDiagnostics.Identifier(exception.Type)} / HRESULT 0x{exception.HResult:X8}");
            foreach (var frame in exception.Frames.Take(CrashDiagnostics.MaxFrames))
                text.AppendLine("  at " + CrashDiagnostics.Identifier(frame));
        }
        text.AppendLine("Recent technical events:");
        foreach (var entry in Journal.TakeLast(CrashDiagnostics.MaxJournalEntries))
            text.AppendLine($"{entry.TimeUtc:O} {entry.Event} {CrashDiagnostics.Identifier(entry.Detail)}");
        return text.ToString();
    }
}

/// <summary>Product-neutral local storage. No UI, network, document or platform-specific branches.</summary>
public sealed class CrashDiagnostics : IDisposable
{
    public const int MaxJournalEntries = 64;
    public const int MaxReports = 10;
    public const int MaxFrames = 48;
    public const int MaxExceptions = 8;
    public const int MaxFileBytes = 128 * 1024;
    private readonly string _directory;
    private readonly string _product;
    private readonly BuildIdentity _build;
    private readonly object _gate = new();
    private readonly Queue<DiagnosticEntry> _journal = new();
    private readonly HashSet<string> _commands = new(StringComparer.Ordinal);
    private FileStream? _lease;
    private CrashReport? _session;
    private bool _clean;
    private int _fatal;
    public bool StorageAvailable { get; private set; }
    public bool RecoveredPreviousSession { get; private set; }
    public string DirectoryPath => _directory;

    public CrashDiagnostics(string directory, string product, BuildIdentity build)
    {
        _directory = directory;
        _product = Identifier(product);
        _build = build;
    }

    public static string DefaultDirectory(string product) => Path.Combine(
        CandidatePaths.DataDirectory, product, "diagnostics");

    // Characters are code identifiers only, never free-form strings or paths.
    internal static string Identifier(string? value) => Regex.Replace(
        (value ?? "")[..Math.Min(value?.Length ?? 0, 240)], @"[^A-Za-z0-9_.+`<>-]", "_");

    public void Start()
    {
        lock (_gate)
        {
            if (_session != null) return;
            try
            {
                Directory.CreateDirectory(_directory);
                Recover();
                var id = Guid.NewGuid();
                var now = DateTimeOffset.UtcNow;
                _lease = new FileStream(LeasePath(id), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                _session = new(id, _product, Identifier(_build.Version), Identifier(_build.Commit), _build.BuiltAtUtc,
                    now, now, (OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux") + "-" + Environment.OSVersion.Version,
                    RuntimeInformation.ProcessArchitecture.ToString(), Identifier(RuntimeInformation.FrameworkDescription),
                    CrashOrigin.AbnormalExit, Array.Empty<DiagnosticException>(), Array.Empty<DiagnosticEntry>());
                StorageAvailable = true;
                Record(DiagnosticEvent.Started);
            }
            catch { StorageAvailable = false; _lease?.Dispose(); _lease = null; _session = null; }
        }
    }

    public void RegisterCommand(string id) { lock (_gate) _commands.Add(id); }
    public void RecordCommand(string id)
    {
        lock (_gate) { if (_commands.Contains(id)) Record(DiagnosticEvent.Command, id); }
    }

    public void Record(DiagnosticEvent code) => Record(code, "");
    internal void RecordUnobservedTask(Exception exception) => Record(DiagnosticEvent.UnobservedTask, exception.GetType().FullName ?? "unknown");
    private void Record(DiagnosticEvent code, string detail)
    {
        lock (_gate)
        {
            if (_session == null || _clean || Volatile.Read(ref _fatal) != 0) return;
            // Detail must originate from code identifiers, not user input.
            _journal.Enqueue(new(DateTimeOffset.UtcNow, code, Identifier(detail)));
            while (_journal.Count > MaxJournalEntries) _journal.Dequeue();
            TryWriteSession();
        }
    }

    public void CaptureFatal(Exception? exception, CrashOrigin origin)
    {
        if (Interlocked.CompareExchange(ref _fatal, 1, 0) != 0) return;
        // A dying thread must not wait for a lock held by another suspended thread.
        if (!Monitor.TryEnter(_gate)) return; // The durable session still detects the abnormal exit.
        try
        {
            if (_session == null) return;
            _journal.Enqueue(new(DateTimeOffset.UtcNow, DiagnosticEvent.Fatal, origin.ToString()));
            while (_journal.Count > MaxJournalEntries) _journal.Dequeue();
            _session = _session with { Origin = origin, RecordedUtc = DateTimeOffset.UtcNow,
                Exceptions = CaptureExceptions(exception), Journal = _journal.ToArray() };
            TryWriteSession();
            Try(() => { WriteAtomic(ReportPath(_session.Id), _session); PruneReports(); });
        }
        catch { /* Never mask or replace the original fatal exception. */ }
        finally { Monitor.Exit(_gate); }
    }

    internal static DiagnosticException[] CaptureExceptions(Exception? exception)
    {
        var result = new List<DiagnosticException>();
        var pending = new Queue<Exception>();
        if (exception != null) pending.Enqueue(exception);
        var seen = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        while (pending.Count > 0 && result.Count < MaxExceptions)
        {
            var current = pending.Dequeue();
            if (!seen.Add(current)) continue;
            var frames = new StackTrace(current, false).GetFrames().Take(MaxFrames).Select(frame =>
            {
                var method = frame.GetMethod();
                return Identifier((method?.DeclaringType?.FullName ?? "unknown") + "." + (method?.Name ?? "unknown"));
            }).ToArray();
            result.Add(new(Identifier(current.GetType().FullName), current.HResult, frames));
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.Take(MaxExceptions)) pending.Enqueue(inner);
            }
            else if (current.InnerException != null) pending.Enqueue(current.InnerException);
        }
        return result.ToArray();
    }

    public void CompleteCleanly()
    {
        lock (_gate)
        {
            if (_session == null || _clean || Volatile.Read(ref _fatal) != 0) return;
            _journal.Enqueue(new(DateTimeOffset.UtcNow, DiagnosticEvent.CleanExit, ""));
            while (_journal.Count > MaxJournalEntries) _journal.Dequeue();
            _session = _session with { RecordedUtc = DateTimeOffset.UtcNow, Journal = _journal.ToArray() };
            _clean = true;
            // Keep one bounded technical journal even after a normal exit; last writer wins.
            Try(() => WriteAtomic(Path.Combine(_directory, "technical-journal.json"), new SessionMarker(_session, true)));
            // Persist a clean marker before releasing the lock, including when deletion fails.
            Try(() => WriteAtomic(SessionPath(_session.Id), new SessionMarker(_session, true)));
            _lease?.Dispose(); _lease = null;
            Try(() => File.Delete(SessionPath(_session.Id)));
            Try(() => File.Delete(LeasePath(_session.Id)));
        }
    }

    public CrashReport? LatestReport() => Reports().FirstOrDefault();
    public IReadOnlyList<CrashReport> Reports()
    {
        try
        {
            return Directory.EnumerateFiles(_directory, "*.report.json")
                .Select(Read<CrashReport>).Where(r => r != null).Cast<CrashReport>()
                .OrderByDescending(r => r.RecordedUtc).Take(MaxReports).ToArray();
        }
        catch { return Array.Empty<CrashReport>(); }
    }

    private void Recover()
    {
        foreach (var path in Directory.EnumerateFiles(_directory, "*.session.json").Take(50))
        {
            if (!Guid.TryParse(Path.GetFileName(path).Split('.')[0], out var id)) continue;
            try
            {
                using (new FileStream(LeasePath(id), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    var marker = Read<SessionMarker>(path);
                    if (marker?.Clean != true)
                    {
                        var report = marker?.Report ?? new CrashReport(id, _product, "unknown", "unknown", null,
                            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "unknown", "unknown", "unknown",
                            CrashOrigin.AbnormalExit, Array.Empty<DiagnosticException>(), Array.Empty<DiagnosticEntry>());
                        if (Read<CrashReport>(ReportPath(id)) == null)
                            WriteAtomic(ReportPath(id), report with { Id = id, RecordedUtc = DateTimeOffset.UtcNow });
                        RecoveredPreviousSession = true;
                    }
                    File.Delete(path);
                }
                File.Delete(LeasePath(id));
            }
            catch (IOException) { /* Live session or unavailable storage: never claim it crashed. */ }
            catch (UnauthorizedAccessException) { }
        }
        PruneReports();
        // A interrupted atomic write may leave a temp file; never delete a current writer's file.
        foreach (var temp in Directory.EnumerateFiles(_directory, "*.tmp"))
            if (File.GetLastWriteTimeUtc(temp) < DateTime.UtcNow.AddDays(-1)) Try(() => File.Delete(temp));
    }

    private IEnumerable<string> ReportsOnDisk() => Directory.EnumerateFiles(_directory, "*.report.json")
        .Where(path => Guid.TryParse(Path.GetFileName(path).Split('.')[0], out _))
        .OrderByDescending(File.GetLastWriteTimeUtc);
    private void PruneReports()
    {
        foreach (var report in ReportsOnDisk().Skip(MaxReports)) Try(() => File.Delete(report));
    }
    private sealed record SessionMarker(CrashReport Report, bool Clean);
    private string SessionPath(Guid id) => Path.Combine(_directory, id + ".session.json");
    private string LeasePath(Guid id) => Path.Combine(_directory, id + ".lock");
    private string ReportPath(Guid id) => Path.Combine(_directory, id + ".report.json");
    private void TryWriteSession()
    {
        try
        {
            WriteAtomic(SessionPath(_session!.Id), new SessionMarker(_session with { Journal = _journal.ToArray() }, false));
            StorageAvailable = true;
        }
        catch { StorageAvailable = false; }
    }

    private static T? Read<T>(string path)
    {
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes) return default;
            var value = JsonSerializer.Deserialize<T>(File.ReadAllText(path));
            var report = value is SessionMarker marker ? marker.Report : value as CrashReport;
            if (report != null && (report.Exceptions == null || report.Journal == null ||
                !Enum.IsDefined(report.Origin) || report.Exceptions.Any(e => e == null || e.Frames == null) ||
                report.Journal.Any(e => e == null || !Enum.IsDefined(e.Event)))) return default;
            return value;
        }
        catch { return default; }
    }
    private static void WriteAtomic<T>(string path, T value)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(value);
        if (data.Length > MaxFileBytes) throw new IOException("Diagnostic storage limit");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(data); stream.Flush(true); }
            File.Move(temp, path, true);
        }
        finally { Try(() => File.Delete(temp)); }
    }
    private static void Try(Action action) { try { action(); } catch { } }
    public void Dispose() { lock (_gate) { _lease?.Dispose(); _lease = null; } }
}
