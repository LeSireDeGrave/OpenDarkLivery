// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Opt-in measurements; absent from ordinary searches unless a probe subscribes.</summary>
internal sealed class VectorizationAutoTelemetry
{
    internal sealed record StageTiming(string Stage,double Milliseconds);
    internal sealed record Sample(string Stage,double Milliseconds,int Candidate,int WorkPercent,int Regions,int Nodes,
        long AllocatedBytes,IReadOnlyList<StageTiming>? EngineTimings);
    private readonly Stopwatch _clock=Stopwatch.StartNew();
    private int _candidate,_percent;
    internal List<Sample> Samples { get; }=new();
    internal void Candidate(int number,VectorizationOptions options){_candidate=number;_percent=options.WorkPercent;Record("candidate begin");}
    internal void Record(string stage,VectorizationMetrics? metrics=null)=>Samples.Add(new(stage,_clock.Elapsed.TotalMilliseconds,
        _candidate,_percent,metrics?.RetainedRegions??0,metrics?.Nodes??0,System.GC.GetAllocatedBytesForCurrentThread(),
        metrics?.Stages.Select(s=>new StageTiming(s.Stage,s.Milliseconds)).ToArray()));
}
