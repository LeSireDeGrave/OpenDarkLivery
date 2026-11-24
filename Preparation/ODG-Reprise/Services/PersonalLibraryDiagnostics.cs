// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Opt-in timings of the real save command, never document contents.
/// Each capture stays on its originating thread; only an immutable result is written off-thread.</summary>
internal sealed class PersonalLibraryDiagnostics : IDisposable
{
    [ThreadStatic] private static PersonalLibraryDiagnostics? _current;
    private readonly PersonalLibraryDiagnostics? _previous = _current;
    private readonly long _startedTicks = Stopwatch.GetTimestamp();
    private Task<UiResponse?> _uiResponse = Task.FromResult<UiResponse?>(null);
    private sealed record UiResponse(long DispatcherTicks, long FrameCallbackTicks);
    private static class BinaryIdentity
    {
        internal static readonly Lazy<string?> Hash = new(() =>
        {
            var path = Assembly.GetExecutingAssembly().Location;
            if (string.IsNullOrEmpty(path)) return null;
            using var stream = File.OpenRead(path);
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        });
    }
    internal const string EnvironmentKey = "ODG_LIBRARY_DIAGNOSTICS";
    private readonly InteractionPerformance.Capture _capture = InteractionPerformance.Begin();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly long _allocated = GC.GetAllocatedBytesForCurrentThread();
    private readonly int[] _collections = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
    private readonly TimeSpan _gcPause = GC.GetTotalPauseDuration();
    private readonly DateTimeOffset _started = DateTimeOffset.UtcNow;
    private readonly string _directory, _stage;
    private readonly int _objects, _thread = Environment.CurrentManagedThreadId;
    private bool _disposed;
    internal Task Completion { get; private set; } = Task.CompletedTask;
    private PersonalLibraryDiagnostics(string directory, string stage, int objects)
    {
        _directory = directory; _stage = stage; _objects = objects; _current = this;
    }

    // These are observations of dispatcher/frame callbacks, not a guarantee of
    // physical screen presentation. The save never waits for this diagnostic.
    internal static void ObserveUiCompletion(Window window)
    {
        if (_current is { } capture && window.IsVisible)
            capture._uiResponse = Observe(window);
    }
    private static async Task<UiResponse?> Observe(Window window)
    {
        var dispatcher = new TaskCompletionSource<long>();
        var frame = new TaskCompletionSource<long>();
        void Closed(object? sender, EventArgs args) { dispatcher.TrySetResult(0); frame.TrySetResult(0); }
        window.Closed += Closed;
        try
        {
            Dispatcher.UIThread.Post(() => dispatcher.TrySetResult(Stopwatch.GetTimestamp()), DispatcherPriority.Background);
            window.RequestAnimationFrame(_ => frame.TrySetResult(Stopwatch.GetTimestamp()));
            await Task.WhenAll(dispatcher.Task, frame.Task);
            return dispatcher.Task.Result == 0 || frame.Task.Result == 0 ? null : new(dispatcher.Task.Result, frame.Task.Result);
        }
        finally { window.Closed -= Closed; }
    }

    internal static PersonalLibraryDiagnostics? Begin(string stage, int objects = 0, string? directory = null)
    {
        var path = directory ?? Environment.GetEnvironmentVariable(EnvironmentKey);
        return string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ? null : new(path, stage, objects);
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var elapsed = _clock.Elapsed.TotalMilliseconds;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - _allocated;
        var metrics = new Dictionary<string, InteractionPerformance.Metric>(_capture.Metrics);
        var events = _capture.Events.ToArray();
        _capture.Dispose();
        _current = _previous;
        var result = new
        {
            stage = _stage, objects = _objects, startedUtc = _started, milliseconds = elapsed,
            startedTicks = _startedTicks, stopwatchFrequency = Stopwatch.Frequency, events,
            thread = _thread, allocatedThreadBytes = allocated,
            gcCollections = new[] { GC.CollectionCount(0) - _collections[0], GC.CollectionCount(1) - _collections[1], GC.CollectionCount(2) - _collections[2] },
            gcPauseMilliseconds = (GC.GetTotalPauseDuration() - _gcPause).TotalMilliseconds,
            process = Environment.ProcessId, assembly = Assembly.GetExecutingAssembly().Location,
            moduleId = Assembly.GetExecutingAssembly().ManifestModule.ModuleVersionId, build = BuildIdentity.Current, metrics
        };
        // A diagnostics failure cannot change the result of a library operation.
        Completion = Task.Run(async () =>
        {
            string? temporary = null;
            try
            {
                var uiResponse = await _uiResponse.ConfigureAwait(false);
                Directory.CreateDirectory(_directory);
                var destination = Path.Combine(_directory, $"library-{_stage}-{Environment.ProcessId}-{Guid.NewGuid():N}.json");
                temporary = destination + ".tmp";
                var assemblyHash = BinaryIdentity.Hash.Value;
                File.WriteAllText(temporary, JsonSerializer.Serialize(new { result, uiResponse, assemblySha256 = assemblyHash }, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temporary, destination);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { /* Optional local evidence only; never a success/error notification. */ }
            finally
            {
                if (temporary != null)
                    try { File.Delete(temporary); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        });
    }
}
