// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace OpenDarkLivery.Candidate;

// Local, opt-in. Concurrent phases overlap. Times are offsets from one monotonic origin.
internal sealed class WorkshopTiming
{
    private static readonly string? Folder = Environment.GetEnvironmentVariable("ODL_TIMINGS");
    internal static readonly WorkshopTiming? Startup = Begin("startup");
    internal static WorkshopTiming? Begin(string action) =>
        string.IsNullOrWhiteSpace(Folder) ? null : new(action);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly ConcurrentDictionary<string,double> offsets = new();
    private readonly string action;
    private WorkshopTiming(string action) => this.action = action;
    internal void Mark(string phase) => offsets.TryAdd(phase, clock.Elapsed.TotalMilliseconds);
    internal void Complete(object? details = null)
    {
        if (!offsets.TryAdd("interactive",clock.Elapsed.TotalMilliseconds)) return;
        try
        {
            Directory.CreateDirectory(Folder!);
            File.WriteAllText(Path.Combine(Folder!, $"{action}-{Guid.NewGuid():N}.json"),
                JsonSerializer.Serialize(new { version=1, action, offsetsMs=offsets, details }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Trace.TraceWarning("Mesures locales indisponibles. {0}",ex.Message);
        }
    }
}
