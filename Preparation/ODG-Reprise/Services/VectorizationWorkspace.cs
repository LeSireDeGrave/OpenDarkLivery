// SPDX-License-Identifier: GPL-3.0-or-later
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>One immutable source and one bounded analysis entry per palette.
/// Access is serialized by the palette worker. Geometry settings reuse the exact
/// boundary graph; segmentation settings invalidate it before allocating again.</summary>
internal sealed class VectorizationWorkspace
{
    internal ImageShape Snapshot { get; }
    internal System.Action<string>? Trace;
    private readonly DocumentAffine _placement,_world;
    private VectorizationOptions? _key;
    private RasterVectorization.Analysis? _analysis;
    private VectorizationMetrics? _metrics;
    private AdvancedGenericPlan? _genericAnalysis;
    private AdvancedGenericOptions? _genericAnalysisKey;
    internal bool ExperimentalVectorCore { get; }
    internal string CoreProfile { get; }
    internal VectorCoreAdapterResult? LastCoreCall { get; private set; }
    internal AdvancedGenericPlan? LastGenericPlan { get; private set; }
    internal AdvancedPreviewDraft PreparePreview(AdvancedGenericOptions options,CancellationToken token)
        =>PreparePreview(options,token,384,224);
    internal AdvancedPreviewDraft PreparePreview(AdvancedGenericOptions options,CancellationToken token,int displayWidth,int displayHeight)
    {
        if(!ExperimentalVectorCore||CoreProfile!=AdvancedGenericVectorization.Profile)
            throw new System.InvalidOperationException("Generic preview requires the Generic profile.");
        using var memory=RasterMemoryBudget.Reserve(checked(16L*Snapshot.Pixels.Width*Snapshot.Pixels.Height+RasterMemoryBudget.WorkspaceBytes),Snapshot.Pixels.Width,Snapshot.Pixels.Height);
        var appearance=Snapshot.Adjustments!=ImageAdjustments.Neutral||Snapshot.Clip!=null||Snapshot.VisualStyle.Opacity!=1;
        var capture=MeasureHost("ODG preview capture",()=>VectorCoreVectorizationAdapter.Capture(Snapshot,appearance,token));
        var plan=MeasureHost("ODG preview palette",()=>AnalyzeGeneric(capture,options,token));
        return MeasureHost("ODG provisional display geometry",()=>AdvancedGenericPreview.Prepare(Snapshot,capture,plan,_placement,_world,displayWidth,displayHeight,token));
    }
    internal VectorizationExecutionTrace? Diagnostics { get; }
    internal System.Collections.Generic.List<VectorCorePhase> HostPhases { get; }=new();
    internal T MeasureHost<T>(string name,System.Func<T> action)
    {
        if(!ExperimentalVectorCore&&Diagnostics==null)return action();
        var clock=System.Diagnostics.Stopwatch.StartNew();var bytes=System.GC.GetAllocatedBytesForCurrentThread();
        try{return action();}
        finally{var phase=new VectorCorePhase(name,clock.Elapsed.TotalMilliseconds,System.GC.GetAllocatedBytesForCurrentThread()-bytes);HostPhases.Add(phase);Diagnostics?.HostPhase(phase);}
    }
    internal VectorizationWorkspace(ImageShape source,DocumentAffine placement,DocumentAffine world,bool experimentalVectorCore=false,
        string coreProfile=VectorCoreExperimentalProfiles.Existing)
    { Snapshot=(ImageShape)source.Clone();_placement=placement;_world=world;ExperimentalVectorCore=experimentalVectorCore;CoreProfile=coreProfile;Diagnostics=VectorizationExecutionTrace.Open(Snapshot,experimentalVectorCore,coreProfile); }
    internal VectorizationResult Calculate(VectorizationOptions options,CancellationToken token,bool materialize=false,AdvancedGenericOptions? genericOptions=null)
    {
        using var memoryDiagnostics=ExperimentalVectorCore?VectorCoreMemoryDiagnostics.Start(Diagnostics,Snapshot):null;
        Diagnostics?.Requested(options);
        var traceClock=Diagnostics==null?null:System.Diagnostics.Stopwatch.StartNew();
        if(ExperimentalVectorCore){LastCoreCall=null;LastGenericPlan=null;}
        try
        {
            var result=ExperimentalVectorCore&&AdvancedCompactVectorization.IsGeneric(CoreProfile)
                ?AdvancedGenericVectorization.Calculate(Snapshot,_placement,_world,genericOptions??new(),token,materialize,
                    plan=>{LastGenericPlan=plan;Diagnostics?.GenericPlan(plan);},call=>LastCoreCall=call,AnalyzeGeneric,CoreProfile==AdvancedCompactVectorization.Profile)
                :ExperimentalVectorCore
                ?VectorCoreCommandBridge.Calculate(Snapshot,_placement,_world,options,token,materialize,call=>LastCoreCall=call,CoreProfile)
                :WithAnalysis(options,token,(analysis,metrics)=>{Diagnostics?.HistoricalStage("RasterVectorization.Complete");return RasterVectorization.Complete(analysis,options,token,metrics,materialize);});
            Diagnostics?.Result(ExperimentalVectorCore?"VectorCore":"historical",result.HasOutput?"accepted":"empty",result,LastCoreCall,milliseconds:traceClock?.Elapsed.TotalMilliseconds);
            return result;
        }
        catch(System.OperationCanceledException ex){Diagnostics?.Result(ExperimentalVectorCore?"VectorCore":"historical","cancelled",null,LastCoreCall,ex,traceClock?.Elapsed.TotalMilliseconds);throw;}
        catch(System.Exception ex){Diagnostics?.Result(ExperimentalVectorCore?"VectorCore":"historical","refused",null,LastCoreCall,ex,traceClock?.Elapsed.TotalMilliseconds);throw;}
    }
    private AdvancedGenericPlan AnalyzeGeneric(VectorCoreVectorizationAdapter.Captured capture,AdvancedGenericOptions options,CancellationToken token)
    {
        // One bounded proposal for this immutable workspace source. Fitting
        // precision, corners and host color exclusion do not change analysis.
        // No raster/graph is retained and no Core result/certificate is reused.
        token.ThrowIfCancellationRequested();options.Validate();
        var key=options with{DeviationPixels=.9,PreserveSharpCorners=false,IgnoredColor=null};
        if(_genericAnalysis!=null&&key==_genericAnalysisKey)
        {Trace?.Invoke("generic analysis cache hit");return _genericAnalysis with{Options=options};}
        _genericAnalysis=null;_genericAnalysisKey=null;
        Trace?.Invoke("generic analysis begin");
        var plan=AdvancedGenericAnalysis.Analyze(capture.Pixels,Snapshot.Pixels.Width,Snapshot.Pixels.Height,options,token);
        token.ThrowIfCancellationRequested();_genericAnalysis=plan;_genericAnalysisKey=key;return plan;
    }
    internal VectorizationMetrics Inspect(VectorizationOptions options,CancellationToken token)
    {
        Diagnostics?.Requested(options,inspection:true);
        var clock=Diagnostics==null?null:System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if(ExperimentalVectorCore)throw new VectorizationException("VectorCore VC-005B : recherche automatique hors périmètre.");
            var m=WithAnalysis(options,token,(_,metrics)=>metrics);
            if(Diagnostics!=null)Diagnostics.Result("historical","inspection-only",new(null,0,0,0,0,false,0){Metrics=m},null,milliseconds:clock?.Elapsed.TotalMilliseconds);
            return m;
        }
        catch(System.OperationCanceledException ex){Diagnostics?.Result(ExperimentalVectorCore?"VectorCore":"historical","cancelled",null,null,ex,clock?.Elapsed.TotalMilliseconds);throw;}
        catch(System.Exception ex){Diagnostics?.Result(ExperimentalVectorCore?"VectorCore":"historical","refused",null,null,ex,clock?.Elapsed.TotalMilliseconds);throw;}
    }
    private T WithAnalysis<T>(VectorizationOptions options,CancellationToken token,
        System.Func<RasterVectorization.Analysis,VectorizationMetrics,T> use)
    {
        token.ThrowIfCancellationRequested();options.Validate();
        var key=options with{ToleranceMm=0,Smoothing=0};
        var peak=RasterVectorization.WorkspacePeak(Snapshot.Pixels.Width,Snapshot.Pixels.Height,options);
        if(options.WorkPercent<100&&(Snapshot.Adjustments!=ImageAdjustments.Neutral||Snapshot.Clip!=null||Snapshot.VisualStyle.Opacity!=1))
            peak=checked(peak+RasterMemoryBudget.PixelBytes(Snapshot.Pixels.Width,Snapshot.Pixels.Height));
        using var memory=RasterMemoryBudget.Reserve(peak,Snapshot.Pixels.Width,Snapshot.Pixels.Height);
        if(_analysis==null||key!=_key)
        {
            _analysis=null;_key=null;_metrics=null;
            var metrics=new VectorizationMetrics{StageChanged=stage=>Trace?.Invoke(stage)};metrics.Next("appearance");
            RasterVectorization.Analysis analysis;
            if(Snapshot.Adjustments==ImageAdjustments.Neutral&&Snapshot.Clip==null&&Snapshot.VisualStyle.Opacity==1)
            {
                Diagnostics?.HistoricalStage("RasterVectorization.Analyze");
                analysis=RasterVectorization.Analyze(Snapshot.Pixels.Width,Snapshot.Pixels.Height,Snapshot.Pixels.Rgba,_placement,_world,options,token,metrics:metrics);
            }
            else
            {
                using var bitmap=ImageAdjustmentRendering.MaterializeEffective(Snapshot);
                Diagnostics?.HistoricalStage("RasterVectorization.Analyze");
                analysis=RasterVectorization.Analyze(bitmap.Width,bitmap.Height,bitmap.GetPixelSpan(),_placement,_world,options,token,premultiplied:true,metrics:metrics);
            }
            token.ThrowIfCancellationRequested();
            _analysis=analysis;_key=key;_metrics=metrics.ReuseAnalysis();
            return use(analysis,metrics);
        }
        Trace?.Invoke("analysis cache hit");
        return use(_analysis,_metrics!.ReuseAnalysis());
    }
}
