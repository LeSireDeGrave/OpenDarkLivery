// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using R=OpenDark.VectorCore.Raster.Contracts;

namespace OpenDarkLivery.Candidate.Services;

internal static class AdvancedAdaptiveDetail
{
    internal const int MaximumAttempts=4;
    internal static bool Enabled(AdvancedGenericOptions options)=>options.Mode==AdvancedImageMode.Auto&&options.Colors==0&&options.IgnoredColor==null;
    // First preserve the source grid and reduce palette pressure. Only after
    // another complete refusal area-sample to 75%, then at worst 50%. Geometry
    // tolerance is never changed; the working-grid bound is disclosed.
    internal static (int Colors,int Percent) Next(int initialColors,int attempt)
        =>(Math.Max(1,initialColors/(attempt==3?4:2)),attempt<2?100:attempt==2?75:50);

    internal static (ImageShape Image,VectorCoreVectorizationAdapter.Captured Capture) Working(
        ImageShape source,VectorCoreVectorizationAdapter.Captured original,int percent,CancellationToken token,int denoisePasses=0)
    {
        if(percent==100&&denoisePasses==0)return(source,original);
        var options=new VectorizationOptions{WorkPercent=percent,DenoisePasses=denoisePasses};
        var bytes=VectorizationRasterPreparation.Prepare(source.Pixels.Width,source.Pixels.Height,original.Pixels,false,options,new(),token);
        var (w,h)=VectorizationRasterPreparation.Size(source.Pixels.Width,source.Pixels.Height,percent);
        var working=new ImageShape(ImagePixels.FromRgba(w,h,bytes),new(0,0));
        var normalization=new R.NormalizationDescriptor(R.PixelColorEncoding.SrgbDeclared,w,h,transparentRgbWasCleared:true,
            processing:[new R.PixelProcessingStep("odg-area-sampled-working-grid-"+percent,"1"),new R.PixelProcessingStep("odg-bilateral-passes-"+denoisePasses,"1")]);
        return(working,new(bytes,new(R.PixelSourceKind.HostAppearance,"OpenDarkLivery.Candidate.Advanced.AutoDetail","1",normalization)));
    }
    internal static (VectorCoreVectorizationAdapter.Captured Capture,int ChangedPixels,double MaximumColorDistance) Group(
        VectorCoreVectorizationAdapter.Captured source,int width,int height,AdvancedGenericPlan plan,int area,CancellationToken token)
    {
        // The established grouping routine has a 32-bit palette membership
        // mask. Only reduced Auto attempts with <=32 colors may call it.
        if(plan.Palette.Length>32)throw new ArgumentOutOfRangeException(nameof(plan));
        int count=checked(width*height);using var memory=RasterMemoryBudget.Reserve(64L*count+RasterMemoryBudget.WorkspaceBytes,width,height);
        var labels=new int[count];var ids=new int[count];var queue=new int[count];var effective=new byte[count*4];
        var palette=plan.Palette.Select(c=>new VectorColor(c.R,c.G,c.B)).ToArray();
        for(int i=0;i<count;i++)
        {
            if((i&4095)==0)token.ThrowIfCancellationRequested();var c=AdvancedPaletteQuality.Effective(source.Pixels,i,plan.Options,plan.AutomaticEdgeCoverage);
            int p=4*i;effective[p]=c.R;effective[p+1]=c.G;effective[p+2]=c.B;effective[p+3]=c.A;
            if(c.A==0){labels[i]=-1;continue;}int best=0,distance=int.MaxValue;
            for(int j=0;j<palette.Length;j++)
            {
                int r=c.R-palette[j].R,g=c.G-palette[j].G,b=c.B-palette[j].B,d=r*r+g*g+b*b;
                if(d<distance){distance=d;best=j;}
            }
            labels[i]=best;
        }
        var before=(int[])labels.Clone();var metrics=new VectorizationMetrics();
        VectorizationRegionGrouping.Apply(width,height,labels,ids,queue,effective,palette,area,metrics,token);
        var bytes=new byte[count*4];int changed=0;
        for(int i=0;i<count;i++)
        {
            if((i&4095)==0)token.ThrowIfCancellationRequested();if(labels[i]<0)continue;var c=palette[labels[i]];int p=4*i;
            bytes[p]=c.R;bytes[p+1]=c.G;bytes[p+2]=c.B;bytes[p+3]=255;if(labels[i]!=before[i])changed++;
        }
        var normalization=new R.NormalizationDescriptor(R.PixelColorEncoding.SrgbDeclared,width,height,transparentRgbWasCleared:true,
            processing:[new R.PixelProcessingStep("odg-area-sampled-working-grid-"+plan.WorkingPercent,"1"),new R.PixelProcessingStep("odg-bilateral-passes-"+plan.DenoisePasses,"1"),
                new R.PixelProcessingStep("odg-effective-alpha-"+plan.EffectiveAlpha,"1"),new R.PixelProcessingStep("odg-palette-classification","1"),new R.PixelProcessingStep("odg-weak-small-region-grouping-area-"+area,"1"),
                new R.PixelProcessingStep("odg-max-class-color-distance-"+VectorizationRegionGrouping.MaximumColorDistance,"1")]);
        return(new(bytes,new(R.PixelSourceKind.HostAppearance,"OpenDarkLivery.Candidate.Advanced.AutoGrouping","1",normalization)),changed,metrics.GroupingMaximumColorDistance);
    }
}
