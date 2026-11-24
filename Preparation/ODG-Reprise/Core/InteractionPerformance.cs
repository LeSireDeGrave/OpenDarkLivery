// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Opt-in synchronous UI diagnostics. No timers or allocations while disabled.</summary>
internal static class InteractionPerformance
{
    [ThreadStatic] private static Capture? _current;
    internal static bool Enabled => _current != null;
    internal static Capture Begin() => new();
    internal static Scope Measure(string name) => new(_current, name);
    internal static void Count(string name, long count = 1) => _current?.Count(name, count);
    internal static void Mark(string name, long? value = null) => _current?.Events.Add(
        new(name, Stopwatch.GetTimestamp(), Environment.CurrentManagedThreadId, value));
    internal sealed record TraceEvent(string Name, long Ticks, int Thread, long? Value);
    internal sealed record Metric(long Calls, double Milliseconds);
    internal sealed class Capture : IDisposable
    {
        private readonly Capture? _previous = _current;
        internal Dictionary<string, Metric> Metrics { get; } = new();
        internal List<TraceEvent> Events { get; } = new();
        internal Capture() => _current = this;
        public void Dispose() => _current = _previous;
        internal void Count(string name, long count)
        {
            var old = Metrics.GetValueOrDefault(name) ?? new Metric(0, 0);
            Metrics[name] = new(old.Calls + count, old.Milliseconds);
        }
        internal void Add(string name, long ticks)
        {
            var old = Metrics.GetValueOrDefault(name) ?? new Metric(0, 0);
            Metrics[name] = new(old.Calls + 1, old.Milliseconds + ticks * 1000d / Stopwatch.Frequency);
        }
    }
    internal readonly struct Scope : IDisposable
    {
        private readonly Capture? _capture;
        private readonly string _name;
        private readonly long _start;
        internal Scope(Capture? capture, string name)
        { _capture = capture; _name = name; _start = capture == null ? 0 : Stopwatch.GetTimestamp(); }
        public void Dispose() { if (_capture != null) _capture.Add(_name, Stopwatch.GetTimestamp() - _start); }
    }
}
