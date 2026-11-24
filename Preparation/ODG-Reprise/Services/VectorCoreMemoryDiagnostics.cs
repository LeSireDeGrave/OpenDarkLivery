// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

// Explicit bounded diagnostics, independent of budgets and geometric results.
// At most 32 phase summaries; no per-pixel data or per-sample file writes.
internal sealed class VectorCoreMemoryDiagnostics:VectorCoreExecutionObservation.IReceiver,IDisposable
{
    private readonly object _gate=new();private readonly VectorizationExecutionTrace _trace;
    private readonly Process _process=Process.GetCurrentProcess();private readonly Stopwatch _clock=Stopwatch.StartNew();
    private readonly List<object> _phases=new(16);private readonly Timer _timer;private readonly IDisposable _scope;
    private readonly Reading _before;private Reading _begin,_peakPrivate,_peakWorking,_globalPrivate,_globalWorking;
    private readonly object _runtime,_sourceSettings;private int _phaseCount;
    private string _phase="calculation";private bool _disposed,_measurementFailed;private long? _guardBytes;private string? _guardPhase;
    private object? _parameters,_partition,_topology;
    private readonly record struct Reading(double Ms,long PrivateBytes,long WorkingSetBytes,long AllocatedBytes,
        long ManagedUsedBytes,long LastGcHeapBytes,long GcCommittedBytes,long FragmentedBytes,int Handles,
        int Gen0,int Gen1,int Gen2,long SkiaResourceCacheBytes,long SkiaFontCacheBytes);
    internal static VectorCoreMemoryDiagnostics? Start(VectorizationExecutionTrace? trace,Core.ImageShape source)=>
        trace!=null&&Environment.GetEnvironmentVariable("ODG_VECTORIZE_MEMORY_DIAGNOSTICS")=="1"?new(trace,source):null;
    private VectorCoreMemoryDiagnostics(VectorizationExecutionTrace trace,Core.ImageShape source)
    {
        _trace=trace;_before=_begin=_peakPrivate=_peakWorking=_globalPrivate=_globalWorking=Read();
        _sourceSettings=new{source.Adjustments,opacity=source.VisualStyle.Opacity,hasClip=source.Clip!=null,
            width=source.Pixels.Width,height=source.Pixels.Height};
        var gc=GC.GetGCMemoryInfo();_runtime=new{version=Environment.Version.ToString(),odgBuild=Core.BuildIdentity.Current,
            os=System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            serverGc=System.Runtime.GCSettings.IsServerGC,gc.TotalAvailableMemoryBytes,gc.MemoryLoadBytes,gc.HighMemoryLoadThresholdBytes,
            budgetBefore=Core.RasterMemoryBudget.CurrentBudget(),systemLoadMeaning="GC system-load observation; not ODG process private memory"};
        _scope=VectorCoreExecutionObservation.Observe(this);
        _timer=new Timer(_=>{lock(_gate){if(!_disposed)Sample();}},null,25,25);
    }
    private Reading Read()
    {
        try
        {
            _process.Refresh();var gc=GC.GetGCMemoryInfo();
            return new(_clock.Elapsed.TotalMilliseconds,_process.PrivateMemorySize64,_process.WorkingSet64,
                GC.GetTotalAllocatedBytes(false),GC.GetTotalMemory(false),gc.HeapSizeBytes,gc.TotalCommittedBytes,gc.FragmentedBytes,_process.HandleCount,
                GC.CollectionCount(0),GC.CollectionCount(1),GC.CollectionCount(2),
                (long)SkiaSharp.SKGraphics.GetResourceCacheTotalBytesUsed(),(long)SkiaSharp.SKGraphics.GetFontCacheUsed());
        }
        catch(Exception){_measurementFailed=true;return default;}
    }
    private Reading Sample()
    {
        var sample=Read();if(sample.PrivateBytes>_peakPrivate.PrivateBytes)_peakPrivate=sample;
        if(sample.WorkingSetBytes>_peakWorking.WorkingSetBytes)_peakWorking=sample;
        if(sample.PrivateBytes>_globalPrivate.PrivateBytes)_globalPrivate=sample;
        if(sample.WorkingSetBytes>_globalWorking.WorkingSetBytes)_globalWorking=sample;return sample;
    }
    private void ClosePhase()
    {
        var after=Sample();
        _phaseCount++;
        if(_phases.Count<32)_phases.Add(new{phase=_phase,before=_begin,after,peakPrivate=_peakPrivate,peakWorkingSet=_peakWorking});
        _begin=_peakPrivate=_peakWorking=after;
    }
    public void Phase(string name,bool begin)
    {lock(_gate){if(_disposed)return;ClosePhase();_phase=begin?name:"between-phases";}}
    public void MemoryGuard(long bytes)
    {lock(_gate){if(_disposed)return;_guardBytes=bytes;_guardPhase=_phase;Sample();}}
    public void Segmentation(int regions,int classes,long estimatedBytes)
    {lock(_gate)_partition=new{regions,classes,estimatedBytes};}
    public void Topology(int edges,int vertices,int cycles,long estimatedBytes)
    {lock(_gate)_topology=new{edges,vertices,cycles,estimatedBytes};}
    public void Parameters(VectorCoreAdapterOptions options)
    {lock(_gate)_parameters=new{options.Admission,options.Segmentation,options.Topology,options.ConservativeFitting,options.AdvancedFitting,options.CornerFitting,options.MaximumProjectionBytes};}
    public void Dispose()
    {
        lock(_gate)
        {
            if(_disposed)return;ClosePhase();_disposed=true;_timer.Dispose();_scope.Dispose();
            _trace.MemoryReport(new{schema=1,processId=Environment.ProcessId,intervalMs=25,before=_before,after=Read(),
                runtime=_runtime,sourceSettings=_sourceSettings,phases=_phases,phaseLimit=32,phaseSummariesTruncated=_phaseCount>32,measurementFailed=_measurementFailed,
                peakPrivate=_globalPrivate,peakWorkingSet=_globalWorking,
                guardPrivateBytes=_guardBytes,guardPhase=_guardPhase,guardLimitBytes=1536L<<20,
                adapterParameters=_parameters,partition=_partition,topology=_topology,
                privateMeaning=OperatingSystem.IsWindows()?"Private committed process memory":"Process private memory; OS semantics differ",
                managedMeaning="Allocated is cumulative; LastGcHeap/committed describe GC observations, not current native memory",
                nativeMeaning="Private minus GC committed is unattributed memory, not an exact native allocation measurement",
                privacy="Computed palette/options included for this explicit diagnostic; no source path, pixels or geometry"});
            _process.Dispose();
        }
    }
}
