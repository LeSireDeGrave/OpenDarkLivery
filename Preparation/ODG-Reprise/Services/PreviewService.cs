// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

public enum PreviewStatus { Ready, Unavailable, Invalid, Cancelled }
public enum PreviewPriority { Selected, Visible }
public sealed record PreviewRequest(string Path, int Width = 160, int Height = 120,
    PreviewPriority Priority = PreviewPriority.Visible, double PixelsPerDip = 1, double? DxfMillimetersPerUnit = null);
public sealed record PreviewResult(PreviewStatus Status, DocumentFormat Format, PreviewImage? Image = null, string? Message = null,
    ImportDiagnostic? Diagnostic = null)
{
    internal static PreviewResult Failure(DocumentFormat format, ImportDiagnostic diagnostic) => new(
        diagnostic.Kind == ImportDiagnosticKind.Cancelled ? PreviewStatus.Cancelled :
        diagnostic.Kind == ImportDiagnosticKind.Invalid ? PreviewStatus.Invalid : PreviewStatus.Unavailable,
        format, Message: diagnostic.Message, Diagnostic: diagnostic);
    internal static PreviewResult Failure(DocumentFormat format, Exception error) => Failure(format, ImportDiagnostics.Read(error));
}

/// <summary>Immutable encoded output; providers never return live UI objects or documents.</summary>
public sealed class PreviewImage
{
    private readonly byte[] _png;
    public int Width { get; }
    public int Height { get; }
    public long MemoryCost => _png.LongLength + (long)Width * Height * 4;
    public Stream OpenRead() => new MemoryStream(_png, false);
    public PreviewImage(byte[] png, int width, int height)
    {
        if (width is < 1 or > 1024 || height is < 1 or > 1024 || png.Length is < 1 or > 8 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(png));
        _png = (byte[])png.Clone(); Width = width; Height = height;
    }
}

/// <summary>Executed only by the service's bounded worker pool, never by the UI caller.
/// Implementations must be read-only, local, and safe for concurrent requests.</summary>
public interface IPreviewProvider
{
    string Id { get; }
    string Version { get; }
    bool Supports(DocumentFormat format);
    PreviewResult Create(PreviewRequest request, DocumentFormat format, CancellationToken cancellationToken);
}

public sealed record PreviewServiceOptions
{
    public int Workers { get; init; } = 2;
    public int QueueCapacity { get; init; } = 128;
    public int CacheEntries { get; init; } = 256;
    public long CacheBytes { get; init; } = 32 * 1024 * 1024;
    public long MaxFileBytes { get; init; } = 32 * 1024 * 1024;
}

/// <summary>One registry, bounded priority queue, single-flight requests and byte-bounded LRU.
/// No per-file Task.Run, persistent disk cache, document commands or dispatcher dependency.</summary>
public sealed class PreviewService : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly IPreviewProvider[] _providers;
    private readonly PreviewServiceOptions _options;
    private readonly Func<FileSystemInfo, FileAttributes> _readAttributes;
    private readonly SemaphoreSlim _available = new(0);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task[] _workers;
    private readonly List<Work> _queue = new();
    private readonly HashSet<Work> _running = new();
    private readonly Dictionary<RequestKey, Work> _pending = new();
    private readonly Dictionary<CacheKey, LinkedListNode<CacheEntry>> _cache = new();
    private readonly LinkedList<CacheEntry> _lru = new();
    private long _cacheBytes;
    private bool _disposed;
    private bool _resourcesDisposed;
    private readonly record struct RequestKey(string Path, int Width, int Height, double PixelsPerDip, double? DxfMillimetersPerUnit);
    private readonly record struct CacheKey(RequestKey Request, long Length, long Modified,
        DocumentFormat Format, string Provider, string Version);
    private sealed record CacheEntry(CacheKey Key, PreviewResult Result, long Bytes);
    private sealed class Work(PreviewRequest request, RequestKey key)
    {
        internal readonly PreviewRequest Request = request;
        internal readonly RequestKey Key = key;
        internal PreviewPriority Priority = request.Priority;
        internal int Consumers;
        internal readonly CancellationTokenSource Cancellation = new();
        internal readonly TaskCompletionSource<PreviewResult> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public PreviewService(IEnumerable<IPreviewProvider> providers, PreviewServiceOptions? options = null)
        : this(providers, options, entry => entry.Attributes)
    {
    }

    // Keep filesystem metadata injectable without replacing the security traversal or decision.
    internal PreviewService(IEnumerable<IPreviewProvider> providers, PreviewServiceOptions? options,
        Func<FileSystemInfo, FileAttributes> readAttributes)
    {
        _readAttributes = readAttributes;
        _providers = providers.ToArray(); _options = options ?? new();
        if (_options.Workers is < 1 or > 8 || _options.QueueCapacity < 1 || _options.CacheEntries < 1 ||
            _options.CacheBytes < 1 || _options.MaxFileBytes < 1 || _providers.Select(p => p.Id).Distinct().Count() != _providers.Length)
            throw new ArgumentException("Configuration preview invalide.");
        _workers = Enumerable.Range(0, _options.Workers).Select(_ => Task.Run(Worker)).ToArray();
    }
    public static PreviewService CreateDefault(PreviewServiceOptions? options = null) => new(new IPreviewProvider[]
        { new RasterPreviewProvider(), new SvgPreviewProvider(), new DxfPreviewProvider(), new CdrPreviewProvider(),
            new LightBurnPreviewProvider(), new PdfPreviewProvider() }, options);
    public long CachedBytes { get { lock (_gate) return _cacheBytes; } }

    // A cancelled consumer can finish before its provider releases its resources.
    // Lifecycle checks must include those running jobs, even after _pending removes them.
    internal async Task WhenIdleAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task[] unfinished;
            lock (_gate)
                unfinished = _queue.Concat(_running).Select(work => work.Completion.Task).ToArray();
            if (unfinished.Length == 0) return;
            await Task.WhenAll(unfinished).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<PreviewResult> GetAsync(PreviewRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Width is < 1 or > 1024 || request.Height is < 1 or > 1024 || !Enum.IsDefined(request.Priority))
            throw new ArgumentOutOfRangeException(nameof(request));
        if (!double.IsFinite(request.PixelsPerDip) || request.PixelsPerDip <= 0 || request.PixelsPerDip > 8)
            throw new ArgumentOutOfRangeException(nameof(request));
        if (cancellationToken.IsCancellationRequested) return Cancelled();
        string path;
        try
        {
            if (request.Path.Contains("://", StringComparison.Ordinal) || request.Path.StartsWith(@"\\") || request.Path.StartsWith("//"))
                return new(PreviewStatus.Unavailable, DocumentFormat.Unknown, Message: "Aperçu local uniquement.");
            path = Path.GetFullPath(request.Path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        { return new(PreviewStatus.Invalid, DocumentFormat.Unknown, Message: "Chemin invalide."); }
        var key = new RequestKey(OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path, request.Width, request.Height, request.PixelsPerDip, request.DxfMillimetersPerUnit);
        Work work;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_pending.TryGetValue(key, out work!))
            {
                if (_queue.Count >= _options.QueueCapacity)
                    return new(PreviewStatus.Unavailable, DocumentFormat.Unknown, Message: "File d’aperçus occupée. Réessayez.");
                work = new(request with { Path = path }, key);
                _pending.Add(key, work); _queue.Add(work); _available.Release();
            }
            if (request.Priority < work.Priority) work.Priority = request.Priority;
            work.Consumers++;
        }
        var released = 0;
        void ReleaseConsumer()
        {
            if (Interlocked.Exchange(ref released, 1) != 0) return;
            lock (_gate)
            {
                if (--work.Consumers == 0 && !work.Completion.Task.IsCompleted)
                {
                    // A cancelled consumer does not cancel another consumer of the same image.
                    work.Cancellation.Cancel();
                    if (_pending.TryGetValue(key, out var current) && ReferenceEquals(current, work)) _pending.Remove(key);
                    if (_queue.Remove(work)) { work.Completion.TrySetResult(Cancelled()); work.Cancellation.Dispose(); }
                }
            }
        }
        // Forward detachment/close cancellation immediately. Waiting for the
        // async finally could let a worker start an already abandoned thumbnail.
        using var registration = cancellationToken.Register(ReleaseConsumer);
        try { return await work.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return Cancelled(); }
        finally { ReleaseConsumer(); }
    }

    private async Task Worker()
    {
        while (true)
        {
            try { await _available.WaitAsync(_shutdown.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            Work work;
            lock (_gate)
            {
                if (_queue.Count == 0) continue;
                work = _queue.OrderBy(w => w.Priority).First(); _queue.Remove(work);
                _running.Add(work);
            }
            PreviewResult result;
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(work.Cancellation.Token, _shutdown.Token))
            {
                try { result = Generate(work, linked.Token); }
                catch (OperationCanceledException) { result = Cancelled(); }
                catch (Exception e) when (e is not OutOfMemoryException)
                { result = PreviewResult.Failure(DocumentFormat.Unknown, e); }
            }
            lock (_gate)
            {
                if (_pending.TryGetValue(work.Key, out var current) && ReferenceEquals(current, work)) _pending.Remove(work.Key);
                _running.Remove(work);
                work.Completion.TrySetResult(result); work.Cancellation.Dispose();
            }
        }
    }

    private PreviewResult Generate(Work work, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var path = work.Request.Path;
        if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network)
            return new(PreviewStatus.Unavailable, DocumentFormat.Unknown, Message: "Aperçu local uniquement.");
        var file = new FileInfo(path);
        // Reject links/junctions before opening: a local-looking path can redirect to a network share.
        for (FileSystemInfo? entry = file; entry != null; entry = entry is FileInfo f ? f.Directory : ((DirectoryInfo)entry).Parent)
        {
            // macOS exposes its local temporary directory through /var -> /private/var.
            // Follow only this exact system alias, then inspect the destination and its
            // ancestors too. Arbitrary file/directory links must still be rejected.
            if (OperatingSystem.IsMacOS() && entry is DirectoryInfo && entry.FullName == "/var" &&
                entry.LinkTarget is { } target && Path.GetFullPath(target, "/") == "/private/var")
                entry = new DirectoryInfo("/private/var");
            if (entry.Exists && (_readAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                return new(PreviewStatus.Unavailable, DocumentFormat.Unknown, Message: "Aperçu des liens et jonctions indisponible.");
        }
        if (!file.Exists)
            return PreviewResult.Failure(DocumentFormat.Unknown, new ImportDiagnostic(ImportDiagnosticKind.Invalid, "Fichier absent."));
        if (file.Length == 0)
            return PreviewResult.Failure(DocumentFormat.Unknown, new ImportDiagnostic(ImportDiagnosticKind.Invalid, "Fichier vide ou endommagé."));
        var length = file.Length; var modified = file.LastWriteTimeUtc.Ticks;
        var detection = DocumentFormatDetector.Detect(path);
        // Raster providers preflight the decoded peak, including concurrent reservations.
        // A large source file alone is not a reason to refuse their preview.
        if (file.Length > _options.MaxFileBytes && !RasterImporter.Supports(detection.Format))
            return PreviewResult.Failure(DocumentFormat.Unknown, new ImportDiagnostic(ImportDiagnosticKind.Limit, "Limite de sécurité : fichier trop volumineux pour un aperçu."));
        if (detection.ErrorMessage is { } reason) return PreviewResult.Failure(detection.Format,
            detection.Diagnostic ?? new(detection.IsInvalid ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Unsupported, reason));
        var provider = _providers.FirstOrDefault(p => p.Supports(detection.Format));
        if (provider == null) return PreviewResult.Failure(detection.Format,
            new ImportDiagnostic(ImportDiagnosticKind.Unsupported, "Aperçu indisponible pour ce format"));
        var key = new CacheKey(work.Key, length, modified, detection.Format, provider.Id, provider.Version);
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out var saved)) { _lru.Remove(saved); _lru.AddFirst(saved); return saved.Value.Result; }
        }
        PreviewResult result;
        try { result = provider.Create(work.Request, detection.Format, token); }
        catch (OperationCanceledException) { throw; }
        catch (NotSupportedException e) { return PreviewResult.Failure(detection.Format, e); }
        catch (Exception e) when (e is not OutOfMemoryException)
        { return PreviewResult.Failure(detection.Format, e); }
        token.ThrowIfCancellationRequested(); file.Refresh();
        if (!file.Exists || file.Length != length || file.LastWriteTimeUtc.Ticks != modified)
            return new(PreviewStatus.Unavailable, detection.Format, Message: "Le fichier a changé. Relancez l’aperçu.");
        if (result.Status != PreviewStatus.Ready || result.Image == null) return result;
        if (result.Image.Width > work.Request.Width || result.Image.Height > work.Request.Height)
            throw new InvalidOperationException("Provider output exceeds the requested size.");
        var cost = result.Image.MemoryCost;
        lock (_gate)
        {
            if (_disposed || cost > _options.CacheBytes) return result;
            // Discard superseded versions, without caching errors or cancellations.
            foreach (var stale in _cache.Keys.Where(k => k.Request == work.Key).ToArray()) Remove(stale);
            while (_cache.Count >= _options.CacheEntries || _cacheBytes + cost > _options.CacheBytes) Remove(_lru.Last!.Value.Key);
            _cache.Add(key, _lru.AddFirst(new CacheEntry(key, result, cost))); _cacheBytes += cost;
        }
        return result;
    }
    private void Remove(CacheKey key)
    {
        var node = _cache[key]; _cacheBytes -= node.Value.Bytes; _lru.Remove(node); _cache.Remove(key);
    }
    private static PreviewResult Cancelled() => PreviewResult.Failure(DocumentFormat.Unknown, new ImportDiagnostic(ImportDiagnosticKind.Cancelled, null));

    // Application exit cancels synchronously; waiting for UI-dependent rendering
    // on that dispatcher would deadlock. Owners that can await still use DisposeAsync.
    internal void RequestShutdown()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var work in _queue) { work.Completion.TrySetResult(Cancelled()); work.Cancellation.Dispose(); }
            _queue.Clear(); _pending.Clear(); _cache.Clear(); _lru.Clear(); _cacheBytes = 0;
        }
        _shutdown.Cancel();
    }

    public async ValueTask DisposeAsync()
    {
        RequestShutdown();
        await Task.WhenAll(_workers).ConfigureAwait(false);
        lock (_gate)
        {
            if (_resourcesDisposed) return;
            _resourcesDisposed = true;
            _available.Dispose(); _shutdown.Dispose();
        }
    }
}
