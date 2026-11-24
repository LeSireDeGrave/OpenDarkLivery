// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using System.Collections.Generic;
using OpenDarkLivery.Candidate.Core;
using F=OpenDark.VectorCore.Fitting;
using S=OpenDark.VectorCore.Segmentation;
using T=OpenDark.VectorCore.Topology;
using R=OpenDark.VectorCore.Raster.Contracts;

namespace OpenDarkLivery.Candidate.Services;

internal static class AdvancedGenericVectorization
{
    internal const string Profile="Advanced.Generic.1";
    internal const int MaximumFittingEdges=200_000;
    internal static long FittingBytes(long pixels)=>Math.Min(768L<<20,(16L<<20)+4608L*Math.Min(MaximumFittingEdges,4*pixels));
    internal static VectorCoreAdapterOptions Options(AdvancedGenericPlan plan)
    {
        long pixels=(long)plan.VisiblePixels+plan.TransparentPixels;
        // One admitted source edge may need one primitive. The previous 100k
        // segment cap was smaller than the existing 200k edge contract.
        var advanced=new F.AdvancedFittingOptions(plan.Options.DeviationPixels,maxEdges:MaximumFittingEdges,maxSegments:MaximumFittingEdges,
            maxCertificationSteps:32_000_000,maxEstimatedBytes:FittingBytes(pixels),distanceProofSubdivisionDepth:8);
        var alpha=plan.IsMonochrome?AdvancedAlphaMode.Preserve:plan.EffectiveAlpha;
        return new()
        {
        Admission=new(maxPixels:AdvancedGenericAnalysis.MaximumPixels,maxEstimatedBytes:256L<<20),
        Segmentation=new(mode:S.SegmentationMode.ImposedPalette,palette:plan.Palette,
            partialAlpha:alpha switch {AdvancedAlphaMode.Composite=>S.PartialAlphaPolicy.CompositeOnExplicitBackground,
                AdvancedAlphaMode.Coverage=>S.PartialAlphaPolicy.BinaryCoverageThreshold,_=>S.PartialAlphaPolicy.Reject},
            background:alpha==AdvancedAlphaMode.Composite?new R.Rgba32(plan.Options.Background.R,plan.Options.Background.G,plan.Options.Background.B,255):null,
            binaryAlphaThreshold:alpha==AdvancedAlphaMode.Coverage?plan.Options.CoverageThreshold:null,
            maxPixels:AdvancedGenericAnalysis.MaximumPixels,maxSourceColors:262144,maxWorkingColors:262144,
            maxEstimatedBytes:384L<<20,antialiasNeighbourRadius:2,mixtureResidualSquared:9),
        Topology=new(maxPixels:AdvancedGenericAnalysis.MaximumPixels,splitVertexContacts:true,maxEstimatedBytes:256L<<20),
        ConservativeFitting=null,
        ExperimentalCoherentMonochrome=BwCoreExperimental.Enabled && plan.IsMonochrome && !plan.Options.PreserveSharpCorners,
        AdvancedFitting=plan.Options.PreserveSharpCorners?null:advanced,
        CornerFitting=plan.Options.PreserveSharpCorners?new(advanced):null,
        MaximumProjectionBytes=Math.Min(192L<<20,(1L<<20)+1024L*Math.Min(MaximumFittingEdges,4*pixels)+512L*Math.Min(100_000,pixels))
        };
    }
    internal static VectorizationResult Calculate(ImageShape image,DocumentAffine placement,DocumentAffine world,
        AdvancedGenericOptions options,CancellationToken token,bool materialize,
        Action<AdvancedGenericPlan> analyzed,Action<VectorCoreAdapterResult> observe,
        Func<VectorCoreVectorizationAdapter.Captured,AdvancedGenericOptions,CancellationToken,AdvancedGenericPlan>? analyze=null,bool optimized=false)
    {
        options.Validate();
        return VectorCoreCommandBridge.WithGuards("Advanced",token,ct=>
        {
            var pixels=image.Pixels;long count=(long)pixels.Width*pixels.Height;
            if(count>AdvancedGenericAnalysis.MaximumPixels||pixels.Width>32768||pixels.Height>32768)
                throw new VectorizationException("Advanced : maximum 8 millions de pixels. Aucun redimensionnement automatique ; choisissez explicitement une image plus petite.");
            // Existing shared budget, including all independent Core ceilings,
            // owned captures and a bounded histogram. Never an OS/RSS guarantee.
            using var captureMemory=RasterMemoryBudget.Reserve(checked(16*count+RasterMemoryBudget.WorkspaceBytes),pixels.Width,pixels.Height);
            var appearance=image.Adjustments!=ImageAdjustments.Neutral||image.Clip!=null||image.VisualStyle.Opacity!=1;
            VectorCoreExecutionObservation.Phase("ODG appearance capture",true);
            var capture=VectorCoreVectorizationAdapter.Capture(image,appearance,ct);
            VectorCoreExecutionObservation.Phase("ODG appearance capture",false);
            VectorCoreExecutionObservation.Phase("ODG Auto analysis",true);
            var plan=analyze!=null?analyze(capture,options,ct):AdvancedGenericAnalysis.Analyze(capture.Pixels,pixels.Width,pixels.Height,options,ct);
            VectorCoreExecutionObservation.Phase("ODG Auto analysis",false);
            var original=capture;var initial=plan;var attempts=new List<AdvancedGenericAttempt>();
            for(int attempt=0;attempt<AdvancedAdaptiveDetail.MaximumAttempts;attempt++)
            {
                ct.ThrowIfCancellationRequested();int percent=100;var working=image;
                if(attempt>0)
                {
                    var next=AdvancedAdaptiveDetail.Next(initial.Palette.Length,attempt);percent=next.Percent;
                    // The last bounded candidate keeps the area-sampled source
                    // detail. Cleaner candidates can be refused by Core's G1 /
                    // distance proof; never publish them or relax that proof.
                    int filterPasses=attempt==AdvancedAdaptiveDetail.MaximumAttempts-1?0:attempt;
                    (working,capture)=AdvancedAdaptiveDetail.Working(image,original,percent,ct,denoisePasses:filterPasses);
                    plan=AdvancedGenericAnalysis.Analyze(capture.Pixels,working.Pixels.Width,working.Pixels.Height,options with{Colors=next.Colors},ct)
                        with{Options=options,InitialSuggestedColors=initial.InitialSuggestedColors,WorkingPercent=percent,DenoisePasses=filterPasses};
                    plan=plan with{ChosenColors=plan.Palette.Length};
                }
                if(attempt>0&&attempt<AdvancedAdaptiveDetail.MaximumAttempts-1&&plan.Palette.Length<=32&&!plan.IsMonochrome)
                {
                    int area=(attempt+1)*(attempt+1);
                    var grouped=AdvancedAdaptiveDetail.Group(capture,working.Pixels.Width,working.Pixels.Height,plan,area,ct);
                    capture=grouped.Capture;plan=plan with{GroupingArea=area,GroupedPixels=grouped.ChangedPixels,GroupingMaximumColorDistance=grouped.MaximumColorDistance};
                }
                analyzed(plan);ct.ThrowIfCancellationRequested();
                if(plan.PartialAlphaPixels>0&&plan.EffectiveAlpha==AdvancedAlphaMode.Preserve)
                    throw new VectorizationException($"Advanced : {plan.PartialAlphaPixels} pixels semi-transparents. Le mode binaire accepte seulement alpha 0 ou 255 ; l’alpha partiel exact n’est pas pris en charge. Choisissez explicitement Composition ou Seuil de couverture. Source inchangée.");
                if(options.IgnoredColor is{} ignored&&!Array.Exists(plan.Palette,c=>new VectorColor(c.R,c.G,c.B,c.A)==ignored))
                    throw new VectorizationException("Advanced : la couleur à ignorer n’appartient plus à la palette. Choisissez une couleur de la nouvelle proposition ou désactivez son exclusion.");
                var coreOptions=Options(plan);
                if(optimized)coreOptions=coreOptions with{ExperimentalCompact=true,CompactOpaqueComplement=options.IgnoredColor==null,
                    ExperimentalCoherentMonochrome=false,CornerFitting=null,
                    AdvancedFitting=new(options.DeviationPixels,maxSegments:200_000,maxCertificationSteps:32_000_000,
                        maxEstimatedBytes:768L<<20,distanceProofSubdivisionDepth:8)};
                var wp=working.Pixels;long wc=(long)wp.Width*wp.Height;
                // Every attempt reserves its configured Core envelopes before
                // allocation. No failed/partial graph becomes an editable output.
                using var memory=RasterMemoryBudget.Reserve(checked(16*wc+coreOptions.Segmentation.MaxEstimatedBytes+
                    coreOptions.Topology.MaxEstimatedBytes+(coreOptions.CornerFitting?.Advanced.MaxEstimatedBytes??coreOptions.AdvancedFitting!.MaxEstimatedBytes)+
                    coreOptions.MaximumProjectionBytes+RasterMemoryBudget.WorkspaceBytes),wp.Width,wp.Height);
                var prepared=plan.IsMonochrome?AdvancedMonochromePreparation.Prepare(capture,wp.Width,wp.Height,plan,ct):capture;
                // Binary inputs already satisfy the monochrome policy. Keep the
                // shared capture and its provenance when preparation changes no
                // pixels, so N&B and Color 2 feed the same raster to Advanced.
                // A real threshold/alpha transform retains its own provenance.
                if(plan.IsMonochrome&&prepared.Pixels.AsSpan().SequenceEqual(capture.Pixels))prepared=capture;
                var call=VectorCoreVectorizationAdapter.Calculate(working,coreOptions,ct,placement,world,prepared);ct.ThrowIfCancellationRequested();
                attempts.Add(new(attempt+1,plan.Palette.Length,percent,call.Stage,call.SegmentedRegionCount,call.TopologyEdgeCount,call.ObservedTopologyBytes,call.Diagnostics)
                    {Limits=call.Limits,DenoisePasses=plan.DenoisePasses,GroupingArea=plan.GroupingArea,GroupedPixels=plan.GroupedPixels,GroupingMaximumColorDistance=plan.GroupingMaximumColorDistance});
                plan=plan with{Attempts=attempts.ToArray()};analyzed(plan);
                int removed=0;
                if(call.Output is{} output&&options.IgnoredColor is{} color)
                {
                    var regions=Array.FindAll(output.Geometry.Regions,r=>r.Color!=color);removed=output.Geometry.Regions.Length-regions.Length;
                    var origins=Array.FindAll(output.Contours,c=>
                    {
                        var cls=output.Segmentation.Classes[output.Segmentation.Regions[c.RegionId].ClassId].Color;
                        return new VectorColor(cls.R,cls.G,cls.B,cls.A)!=color;
                    });
                    call=call with {Output=output with{Geometry=new(regions),Contours=origins}};
                }
                observe(call);
                if(call.ExperimentalResult is{} candidate)
                {
                    if(options.IgnoredColor is{} ignoredColor)
                    {
                        var kept=Array.FindAll(candidate.Geometry!.Regions,r=>r.Color!=ignoredColor);
                        removed=candidate.Geometry.Regions.Length-kept.Length;
                        candidate=AdvancedCompactVectorization.Result(kept,wp.Width,wp.Height) with{RemovedRegions=removed};
                    }
                    return materialize&&candidate.HasOutput?candidate with{Shape=candidate.Materialize(ct)}:candidate;
                }
                if(call.IsSuccess)
                {
                    var result=VectorCoreCommandBridge.FromOutput(image,call.Output!,ct,materialize) with{RemovedRegions=removed};
                    if(result.Metrics is{} metrics){metrics.Width=wp.Width;metrics.Height=wp.Height;metrics.WorkPercent=percent;}
                    return result;
                }
                bool retry=!optimized&&AdvancedAdaptiveDetail.Enabled(options)&&attempt+1<AdvancedAdaptiveDetail.MaximumAttempts&&call.Stage is "segmentation" or "topology" or "fitting";
                if(retry)continue;
                string limit=string.Concat(Array.ConvertAll(call.Limits,l=>$" ; {l.Stage}/{l.Name} : {l.Observed} > {l.Maximum}"));
                string reason=Array.FindLast(call.Diagnostics,d=>d.Contains("LimitExceeded",StringComparison.Ordinal))??string.Join("; ",call.Diagnostics);
                if(Array.Exists(call.Diagnostics,d=>d.Contains("LimitExceeded",StringComparison.Ordinal)))
                    throw new VectorizationException("Advanced : budget de complexité atteint ("+call.Stage+")"+limit+". "+reason+" Aucun résultat publié. "+
                        (AdvancedAdaptiveDetail.Enabled(options)?"Les reprises Auto bornées n’ont pas donné de résultat sûr.":"Réglages manuels conservés ; choisissez Auto ou modifiez explicitement les réglages."));
                throw new VectorizationException("Advanced / "+call.Stage+limit+" : "+string.Join("; ",call.Diagnostics));
            }
            throw new VectorizationException("Advanced : aucun résultat complet après les reprises bornées.");
        },maximumGrowthBytes:1536L<<20);
    }
}
