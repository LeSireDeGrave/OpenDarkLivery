// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>The existing appearance pipeline is the sole materialization boundary.
/// Neutral images read immutable pixels directly; clip/adjustments use a disposable bitmap.</summary>
internal static class ImageVectorization
{
    internal static VectorizationResult Calculate(ImageShape snapshot,DocumentAffine placement,DocumentAffine worldPlacement,
        VectorizationOptions options,CancellationToken token,VectorizationMetrics? metrics=null)
    {
        token.ThrowIfCancellationRequested();
        metrics ??=new();metrics.Width=snapshot.Pixels.Width;metrics.Height=snapshot.Pixels.Height;metrics.Next("appearance");
        var appearance=snapshot.Adjustments!=ImageAdjustments.Neutral||snapshot.Clip!=null||snapshot.VisualStyle.Opacity!=1;
        var peak=RasterVectorization.WorkspacePeak(snapshot.Pixels.Width,snapshot.Pixels.Height,options);
        if(appearance&&options.WorkPercent<100)peak=checked(peak+RasterMemoryBudget.PixelBytes(snapshot.Pixels.Width,snapshot.Pixels.Height));
        using var memory=RasterMemoryBudget.Reserve(peak,snapshot.Pixels.Width,snapshot.Pixels.Height);
        if(snapshot.Adjustments==ImageAdjustments.Neutral && snapshot.Clip==null && snapshot.VisualStyle.Opacity==1)
            return RasterVectorization.Calculate(snapshot.Pixels.Width,snapshot.Pixels.Height,snapshot.Pixels.Rgba,placement,worldPlacement,options,token,metrics:metrics);
        using var bitmap=ImageAdjustmentRendering.MaterializeEffective(snapshot);
        token.ThrowIfCancellationRequested();
        return RasterVectorization.Calculate(bitmap.Width,bitmap.Height,bitmap.GetPixelSpan(),placement,worldPlacement,options,token,premultiplied:true,metrics:metrics);
    }
}
