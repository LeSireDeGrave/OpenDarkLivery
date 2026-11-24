// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using S = OpenDark.VectorCore.Segmentation;

namespace OpenDarkLivery.Candidate.Services;

// Host policy only: no segmentation, fitting, documentary insertion or fallback here.
internal static class VectorCoreCommandBridge
{
    internal static VectorizationResult Calculate(ImageShape snapshot,DocumentAffine placement,DocumentAffine world,
        VectorizationOptions options,CancellationToken token,bool materialize,Action<VectorCoreAdapterResult> observe,
        string profile=VectorCoreExperimentalProfiles.Existing)
    {
        token.ThrowIfCancellationRequested();options.Validate();
        if(options.Mode!=VectorizationMode.Color||options.Invert||options.Threshold!=128||options.Smoothing!=0||
            options.ToleranceMm!=0||options.WorkPercent!=100||options.DenoisePasses!=0||options.MergeAreaPixels!=0||options.MinimumAreaPixels!=0)
            throw new VectorizationException("VectorCore VC-005B : choisir Couleur, résolution 100 %, lissage/tolérance/aire/filtre/fusion à zéro, seuil 128 sans inversion. Couleurs = plafond de couleurs exactes ; aucune quantification ni recherche automatique. Aucun repli historique.");
        VectorCoreExperimentalProfiles.ValidateSource(profile,snapshot);
        if(VectorCoreExperimentalProfiles.IsMini(profile)&&options.Colors!=5)
            throw new VectorizationException("QP6 mini : sélectionner 5 couleurs ; palette sRGB qualifiée, alpha 128 sans fond.");
        VectorCoreAdapterResult Invoke(CancellationToken ct)=>VectorCoreVectorizationAdapter.Calculate(snapshot,VectorCoreExperimentalProfiles.Options(profile,options.Colors),ct,placement,world);
        var call=VectorCoreExperimentalProfiles.IsMini(profile)?WithGuards("QP6 mini",token,Invoke):Invoke(token);
        observe(call);token.ThrowIfCancellationRequested();
        if(!call.IsSuccess)throw new VectorizationException("VectorCore VC-005B / "+call.Stage+" : "+string.Join("; ",call.Diagnostics));
        return FromOutput(snapshot,call.Output!,token,materialize);
    }
    internal static T WithGuards<T>(string label,CancellationToken token,Func<CancellationToken,T> calculate,long? maximumGrowthBytes=null)
    {
        if(maximumGrowthBytes is <=0)throw new ArgumentOutOfRangeException(nameof(maximumGrowthBytes));
        long processLimit=1536L<<20;
        if(maximumGrowthBytes is{} growth)
        {
            // A Generic operation can start in a document that already owns
            // large editable results. Admit only available headroom, and bound
            // new private memory rather than charging that live baseline again.
            using var process=System.Diagnostics.Process.GetCurrentProcess();
            processLimit=checked(process.PrivateMemorySize64+Math.Min(growth,RasterMemoryBudget.CurrentBudget()));
        }
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(35));int memoryStopped=0;
        using var monitor=new Timer(_=>
        {
            try{using var process=System.Diagnostics.Process.GetCurrentProcess();long bytes=process.PrivateMemorySize64;if(bytes>processLimit){if(Interlocked.Exchange(ref memoryStopped,1)==0)VectorCoreExecutionObservation.MemoryGuard(bytes);deadline.Cancel();}}
            catch(InvalidOperationException){}
        },null,0,25);
        try{return calculate(deadline.Token);}
        catch(OperationCanceledException) when(!token.IsCancellationRequested)
        {throw new VectorizationException(label+(memoryStopped!=0
            ?maximumGrowthBytes.HasValue?" : garde mémoire de l’opération atteinte ; aucun résultat publié, aucun repli.":" : garde mémoire du processus (1,5 Gio) atteinte ; aucun résultat publié, aucun repli."
            :" : délai de calcul de 35 s atteint ; aucun résultat publié, aucun repli."));}
    }
    internal static VectorizationResult FromOutput(ImageShape snapshot,VectorCoreDetachedResult output,CancellationToken token,bool materialize)
    {
        var g=output.Geometry;
        var contours=g.Regions.SelectMany(r=>r.Contours).ToArray();
        var metrics=new VectorizationMetrics
        {
            SourceWidth=snapshot.Pixels.Width,SourceHeight=snapshot.Pixels.Height,Width=snapshot.Pixels.Width,Height=snapshot.Pixels.Height,
            VisiblePixels=output.Segmentation.Classes.Where(c=>c.Kind==S.ColorClassKind.Opaque).Sum(c=>c.PixelCount),
            ForegroundPixels=output.Segmentation.Classes.Where(c=>c.Kind==S.ColorClassKind.Opaque).Sum(c=>c.PixelCount),
            RetainedRegions=g.Regions.Length,Contours=contours.Length,Nodes=contours.Sum(c=>c.Points.Length),
            CubicSegments=contours.Sum(c=>c.Segments.Count(s=>s.Cubic)),PaletteColors=g.Regions.Select(r=>r.Color).Distinct().Count(),
            Stage="Core command result"
        };
        // HasOutput also tests Geometry != null: never pass an empty geometry to Apply.
        return new(materialize&&g.Regions.Length>0?g.Materialize(token):null,g.Regions.Length,contours.Length,metrics.Nodes,0,false,0)
        {Geometry=g.Regions.Length>0?g:null,Metrics=metrics};
    }
}
