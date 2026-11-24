// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

// Explicit process-local diagnostics. No source names, paths, pixels, colors, hashes or coordinates.
internal sealed class VectorizationExecutionTrace
{
    private readonly object _gate=new();
    private StreamWriter? _writer;
    private bool _historicalAlgorithmReached;
    private readonly string _profile;
    private VectorizationExecutionTrace(StreamWriter writer,string profile){_writer=writer;_profile=profile;}
    internal static VectorizationExecutionTrace? Open(ImageShape image,bool core,string profile=VectorCoreExperimentalProfiles.Existing)
    {
        var directory=Environment.GetEnvironmentVariable("ODG_VECTORIZE_TRACE_DIR");
        if(string.IsNullOrWhiteSpace(directory))return null;
        try
        {
            if(!Path.IsPathFullyQualified(directory)||!Directory.Exists(directory))return null;
            var stream=new FileStream(Path.Combine(directory,"vectorize-"+Guid.NewGuid().ToString("N")+".jsonl"),FileMode.CreateNew,FileAccess.Write,FileShare.Read);
            var trace=new VectorizationExecutionTrace(new StreamWriter(stream){AutoFlush=true},profile);
            trace.Emit(new{schema=1,kind="session",utc=DateTimeOffset.UtcNow,selectedRoute=core?"VectorCore":"historical",
                profile=core?profile:"historical-options",sourceWidth=image.Pixels.Width,sourceHeight=image.Pixels.Height,pixels=(long)image.Pixels.Width*image.Pixels.Height,
                documentaryPixelsAlreadyNormalized=true,appearanceMaterialization=image.Adjustments!=ImageAdjustments.Neutral||image.Clip!=null||image.VisualStyle.Opacity!=1,
                hasDocumentaryClip=image.Clip!=null,
                coreAssembly=core?typeof(OpenDark.VectorCore.Segmentation.ColorSegmenter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion:null,
                coreLimits=core?CoreLimits(profile):null,
                historicalLimits=core?null:new{RasterVectorization.MaxPixels,RasterVectorization.MaxRegions,RasterVectorization.MaxEdges,RasterVectorization.MaxNodes},
                privacy="No source path, content, pixel hash, colors, documentary identity or coordinates"});
            return trace;
        }
        catch(Exception){return null;}
    }
    private static object CoreLimits(string profile)
    {
        if(AdvancedCompactVectorization.IsGeneric(profile))return new{profile,genericOptionsCapturedPerCalculation=true,
            maxPixels=AdvancedGenericAnalysis.MaximumPixels,defaultAlpha="Auto: preserve opaque/binary; composite partial on explicit background",resampling=false};
        var o=VectorCoreExperimentalProfiles.Options(profile);return new{o.Admission.MaxPixels,o.Admission.MaxWidth,o.Admission.MaxHeight,
            o.Admission.MaxInputBytes,o.Admission.MaxOwnedBytes,o.Admission.MaxEstimatedBytes,
            segmentationPixels=o.Segmentation.MaxPixels,segmentationBytes=o.Segmentation.MaxEstimatedBytes,
            topologyPixels=o.Topology.MaxPixels,topologyBytes=o.Topology.MaxEstimatedBytes,
            fittingBytes=o.AdvancedFitting?.MaxEstimatedBytes??o.ConservativeFitting!.MaxEstimatedBytes,projectionBytes=o.MaximumProjectionBytes,
            alphaPolicy=o.Segmentation.PartialAlpha.ToString(),binaryAlphaThreshold=o.Segmentation.BinaryAlphaThreshold,
            palettePolicy=VectorCoreExperimentalProfiles.IsMini(profile)?"QP3 measured sRGB mini five colors":"exact source colors",
            o.Segmentation.AntialiasNeighbourRadius,o.Segmentation.MixtureResidualSquared,
            fittingMode=o.AdvancedFitting==null?"Exact":"Advanced",fittingDeviationGrid=o.AdvancedFitting==null?0:.9,
            advancedOptions=o.AdvancedFitting,admissionIsNotAnOsQuota=true};
    }
    internal void GenericPlan(AdvancedGenericPlan plan)=>Emit(new{kind="advanced-generic-analysis",mode=plan.Options.Mode.ToString(),
        detected=plan.Kind.ToString(),plan.VisiblePixels,plan.PartialAlphaPixels,plan.TransparentPixels,plan.HistogramBins,
        plan.SuggestedColors,plan.ChosenColors,paletteEntries=plan.Palette.Length,plan.PaletteLimitReached,
        alpha=plan.Options.Alpha.ToString(),detectedAlpha=plan.AlphaKind.ToString(),effectiveAlpha=plan.EffectiveAlpha.ToString(),
        threshold=plan.EffectiveAlpha==AdvancedAlphaMode.Coverage?(int?)plan.Options.CoverageThreshold:null,
        compositionBackground=plan.EffectiveAlpha==AdvancedAlphaMode.Composite?plan.Options.Background.ToHex():null,
        plan.Options.DeviationPixels,plan.Options.PreserveSharpCorners,
        monochromeThreshold=plan.IsMonochrome?(int?)plan.ChosenMonochromeThreshold:null,
        plan.Options.AutomaticThreshold,hostMonochromeWorkingCopy=plan.IsMonochrome,
        cornerPolicy=plan.Options.PreserveSharpCorners?OpenDark.VectorCore.Fitting.CornerPreservingFittingOptions.Version:null,
        ignoredProjectionColor=plan.Options.IgnoredColor?.ToHex(),
          backgroundKept=plan.Options.IgnoredColor==null,smallRegionsRemoved=false,pixelResolutionPercent=plan.WorkingPercent,
          plan.InitialSuggestedColors,plan.StructuralPalette,plan.StablePixelFraction,plan.AutomaticEdgeCoverage,plan.EdgeAlphaPixels,plan.DroppedAlphaPixels,
          plan.DenoisePasses,plan.GroupingArea,plan.GroupedPixels,plan.GroupingMaximumColorDistance,plan.Attempts});
    internal void Requested(VectorizationOptions o,bool inspection=false)
    {
        _historicalAlgorithmReached=false;
        Emit(new{kind="calculation-requested",purpose=inspection?"inspection":"geometry",options=new
        {mode=o.Mode.ToString(),o.Threshold,o.Invert,o.Colors,o.Smoothing,o.ToleranceMm,o.MinimumAreaPixels,o.DenoisePasses,o.MergeAreaPixels,o.WorkPercent},
            effectiveHostMemoryBudgetBytes=RasterMemoryBudget.CurrentBudget(),
            colorCountMeaning=_profile==AdvancedGenericVectorization.Profile?
                "Generic palette settings are recorded by advanced-generic-analysis; these host options are not the palette":
                "For Core: ceiling of exact source/working colors; for historical: quantization setting"});
    }
    internal void Result(string route,string outcome,VectorizationResult? result,VectorCoreAdapterResult? call,Exception? failure=null,double? milliseconds=null)
    {
        var phases=result?.Metrics?.Stages.Select(s=>new{name=s.Stage,milliseconds=s.Milliseconds}).ToArray();
        Emit(new{kind="calculation-result",route,outcome,milliseconds,
            historicalAlgorithmReached=_historicalAlgorithmReached,
            coreAdapterReached=route=="historical"?(bool?)false:call==null?null:true,
            coreAlgorithmReached=route=="historical"?(bool?)false:call?.Phases.Any(p=>p.Name=="Core segmentation"),
            corePackageReached=route=="historical"?(bool?)false:call?.Phases.Any(p=>p.Name.StartsWith("Core ",StringComparison.Ordinal)),
            coreExecutionEvidence=route=="historical"?"historical-route":call==null?"no-adapter-result; Core execution not established":"adapter-result-and-phases",
            coreStage=call?.Stage,coreDiagnosticCodes=call?.Diagnostics.Select(Code).Distinct().ToArray(),corePhases=call?.Phases,
            processedWidth=result?.Metrics?.Width,processedHeight=result?.Metrics?.Height,phases,
            errorType=failure?.GetType().Name,limit=(failure as VectorizationException)?.Limit?.ToString(),
            documentaryInsertion=false});
    }
    internal void HistoricalStage(string stage){_historicalAlgorithmReached=true;Emit(new{kind="historical-stage",stage});}
    private static string Code(string text)
    {
        var code=text.Split(':')[0];return Regex.IsMatch(code,"^[A-Za-z][A-Za-z0-9/_-]{0,80}$")?code:"redacted";
    }
    internal void HostPhase(VectorCorePhase phase)=>Emit(new{kind="host-phase",phase});
    internal void MemoryReport(object report)=>Emit(new{kind="core-memory-report",report});
    internal void End(string outcome)
    {
        lock(_gate){Emit(new{kind="session-end",outcome});try{_writer?.Dispose();}catch(Exception){} _writer=null;}
    }
    private void Emit(object data)
    {
        lock(_gate)
        {
            if(_writer==null)return;
            try{_writer.WriteLine(JsonSerializer.Serialize(data));}
            catch(Exception){try{_writer.Dispose();}catch(Exception){} _writer=null;}
        }
    }
}
