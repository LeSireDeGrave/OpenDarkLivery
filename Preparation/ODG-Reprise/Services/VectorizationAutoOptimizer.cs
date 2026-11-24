// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal enum VectorizationAutoProfile { Detail, Balanced, Simplified }
internal sealed record VectorizationAutoProposal(VectorizationOptions Options,VectorizationResult Result,
    byte[] Preview,double PreviewDifference,double RemovedFraction,int Attempts);
internal sealed record VectorizationAutoSearch(VectorizationAutoProposal? Proposal,int Attempts,string? Reason,byte[]? SourcePreview=null);

/// <summary>One serialized, bounded search over the existing engine. No document mutation.</summary>
internal static class VectorizationAutoOptimizer
{
    internal const int MaximumCandidates=4;
    internal static readonly TimeSpan SearchBudget=TimeSpan.FromSeconds(3);
    internal const string NoResult="Aucun réglage automatique n'a permis une vectorisation suffisamment fidèle dans les limites de complexité du logiciel.";
    internal static IEnumerable<VectorizationOptions> Candidates(ImageShape image,VectorizationOptions original,VectorizationAutoProfile profile)
    {
        var level=(int)profile;
        var baseline=original with
        {
            MinimumAreaPixels=Math.Max(original.MinimumAreaPixels,new[]{0,2,8}[level]),
            DenoisePasses=Math.Max(original.DenoisePasses,new[]{0,1,2}[level]),
            ToleranceMm=Math.Max(original.ToleranceMm,new[]{.05,.15,.35}[level]),
            Smoothing=profile==VectorizationAutoProfile.Detail?Math.Min(original.Smoothing,20):0,
            MergeAreaPixels=original.Mode==VectorizationMode.Color?Math.Max(original.MergeAreaPixels,new[]{0,2,8}[level]):original.MergeAreaPixels
        };
        yield return baseline;
        // Same segmentation key: reuses the current exact graph if it was built.
        yield return baseline with {ToleranceMm=Math.Min(10,baseline.ToleranceMm*2),Smoothing=0};
        var adapted=baseline with
        {
            Threshold=original.Mode==VectorizationMode.Monochrome?Threshold(image.Pixels.LuminanceHistogram()):original.Threshold,
            Colors=original.Mode==VectorizationMode.Color?Math.Max(2,original.Colors-(level+1)):original.Colors
        };
        yield return adapted;
        var filtered=adapted with {MinimumAreaPixels=Math.Max(adapted.MinimumAreaPixels,new[]{4,12,32}[level]),DenoisePasses=Math.Max(adapted.DenoisePasses,1)};
        yield return filtered;
        yield return filtered with {ToleranceMm=Math.Min(10,Math.Max(filtered.ToleranceMm*2,.2)),Smoothing=0};
        // Last resort only. Percentages are relative to the user's current working grid.
        foreach(var factor in new[]{.75,.5,.25})
            yield return filtered with {WorkPercent=Math.Max(10,(int)Math.Floor(original.WorkPercent*factor)),Threshold=original.Threshold};
    }
    internal static int Threshold(int[] bins)
    {
        long count=bins.Sum(x=>(long)x);double sum=0;for(var i=0;i<256;i++)sum+=(double)i*bins[i];
        long left=0;double leftSum=0,best=-1;var result=128;
        for(var t=0;t<255;t++)
        {
            left+=bins[t];leftSum+=(double)t*bins[t];var right=count-left;if(left==0||right==0)continue;
            var delta=leftSum/left-(sum-leftSum)/right;var variance=left*(double)right*delta*delta;
            if(variance>best){best=variance;result=t+1;}
        }
        return result;
    }
    internal static VectorizationAutoSearch Search(VectorizationWorkspace workspace,DocumentAffine parent,
        VectorizationOptions original,VectorizationAutoProfile profile,CancellationToken token,Action<int,VectorizationOptions>? progress=null,
        VectorizationAutoTelemetry? telemetry=null,Action<string>? stageProgress=null)
    {
        original.Validate();if(!Enum.IsDefined(profile))throw new ArgumentOutOfRangeException(nameof(profile));
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(SearchBudget);
        var attempts=0;VectorizationLimit? previousLimit=null;var previous=original;string? reason=null;byte[]? sourcePreview=null;
        var previousTrace=workspace.Trace;if(telemetry!=null)workspace.Trace=stage=>telemetry.Record("engine: "+stage);
        telemetry?.Record("search begin");
        try
        {
            var cancellation=deadline.Token;cancellation.ThrowIfCancellationRequested();
            telemetry?.Record("quick raster analysis begin");
            var plan=VectorizationAutoPlan.Inspect(workspace.Snapshot,original,profile,cancellation);
            telemetry?.Record("quick raster analysis end");
            stageProgress?.Invoke(plan.WorkPercent<original.WorkPercent?
                $"Analyse rapide : grille proposée à {plan.WorkPercent} % ; détails fins susceptibles de disparaître. Réglages manuels inchangés.":
                "Analyse rapide terminée ; grille de travail conservée. Réglages manuels inchangés.");
            var planned=original with {WorkPercent=plan.WorkPercent};var lossRefusals=0;
            // One source appearance for every candidate, with the existing camera/rendering.
            // Avoid aliasing a pixel-scale pattern into a misleading coarse score.
            // Small sources get at least one display pixel per source pixel (plus framing).
            var inspection=Math.Clamp(Math.Max(workspace.Snapshot.Pixels.Width,workspace.Snapshot.Pixels.Height)+16,192,1024);
            telemetry?.Record("source preview begin");
            sourcePreview=VectorizationPreview.Render(workspace.Snapshot,null,true,parent,cancellation,null,inspection,inspection);
            telemetry?.Record("source preview end / PNG decode begin");
            using var source=SKBitmap.Decode(sourcePreview);
            telemetry?.Record("PNG decode end");
            foreach(var options in Candidates(workspace.Snapshot,planned,profile).Distinct())
            {
                cancellation.ThrowIfCancellationRequested();
                if(attempts>=MaximumCandidates)break;
                // Geometry controls cannot repair an analysis refused before geometry.
                if(previousLimit is VectorizationLimit.Regions or VectorizationLimit.Edges &&
                    (options with {ToleranceMm=0,Smoothing=0})==(previous with {ToleranceMm=0,Smoothing=0}))continue;
                previous=options;attempts++;progress?.Invoke(attempts,options);
                telemetry?.Candidate(attempts,options);
                try
                {
                    // Use the existing bounded analysis once, then reuse its exact
                    // graph. Reject excessive removed area before simplification.
                    var analysis=workspace.Inspect(options,cancellation);
                    telemetry?.Record("candidate analysis end",analysis);
                    var areaLimit=new[]{.03,.10,.25}[(int)profile];
                    if(analysis.ForegroundPixels==0||analysis.RemovedPixels/(double)analysis.ForegroundPixels>areaLimit)
                    {
                        reason="Le filtrage dépasse le budget de détails du profil choisi.";
                        telemetry?.Record("candidate rejected before geometry: filtered area",analysis);
                        if(++lossRefusals>=2)break;
                        continue;
                    }
                    var result=workspace.Calculate(options,cancellation);previousLimit=null;
                    telemetry?.Record("candidate geometry end",result.Metrics);
                    if(!result.HasOutput){reason="Le filtrage ne conserve aucun contour.";continue;}
                    telemetry?.Record("candidate preview begin");
                    var preview=VectorizationPreview.Render(workspace.Snapshot,null,false,parent,cancellation,result.Geometry,inspection,inspection);
                    telemetry?.Record("candidate preview end");
                    using var rendered=SKBitmap.Decode(preview);
                    var difference=Difference(source,rendered,cancellation);
                    var metrics=result.Metrics!;
                    var removed=metrics.ForegroundPixels>0?(double)metrics.RemovedPixels/metrics.ForegroundPixels:1;
                    var lossLimit=new[]{.08,.16,.25}[(int)profile];
                    cancellation.ThrowIfCancellationRequested();
                    if(difference>lossLimit||removed>areaLimit)
                    {reason="Les pertes mesurées dépassent le budget du profil choisi.";telemetry?.Record("candidate rejected: losses",result.Metrics);if(++lossRefusals>=2)break;continue;}
                    // Explicitly preserve the safety limits even if a future adapter changes.
                    if(result.Regions>RasterVectorization.MaxRegions||result.Nodes>RasterVectorization.MaxNodes)
                        throw new VectorizationException("Proposition hors limites de complexité.");
                    telemetry?.Record("candidate accepted",result.Metrics);
                    return new(new(options,result,preview,difference,removed,attempts),attempts,null,sourcePreview);
                }
                catch(VectorizationException ex){previousLimit=ex.Limit;reason=ex.Message;telemetry?.Record("candidate refused: "+ex.Limit,ex.Metrics);}
            }
            return new(null,attempts,reason,sourcePreview);
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested)
        {telemetry?.Record("deadline cancellation observed");return new(null,attempts,"Budget de recherche atteint (3 secondes, annulation coopérative).",sourcePreview);}
        catch(OperationCanceledException)
        {telemetry?.Record("external cancellation observed");throw;}
        catch(RasterImportException ex)
        {return new(null,attempts,"Recherche arrêtée par la protection mémoire. "+ex.Message,sourcePreview);}
        finally {workspace.Trace=previousTrace;telemetry?.Record("search end");}
    }
    private static double Difference(SKBitmap source,SKBitmap result,CancellationToken token)
    {
        double total=0;
        for(var y=0;y<source.Height;y++)
        {
            token.ThrowIfCancellationRequested();
            for(var x=0;x<source.Width;x++)
            {
                var a=source.GetPixel(x,y);var b=result.GetPixel(x,y);
                total+=Math.Abs(a.Red-b.Red)+Math.Abs(a.Green-b.Green)+Math.Abs(a.Blue-b.Blue);
            }
        }
        return total/(source.Width*(double)source.Height*3*255);
    }
}
