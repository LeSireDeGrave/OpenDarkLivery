// SPDX-License-Identifier: GPL-3.0-or-later
using System.Threading;
using R=OpenDark.VectorCore.Raster.Contracts;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Explicit host appearance transform on an owned copy, never a file
/// rewrite. Luminance and alpha rounding match the analysis; Core receives the
/// exact binary image it certifies, with its own host-transform provenance.</summary>
internal static class AdvancedMonochromePreparation
{
    internal static VectorCoreVectorizationAdapter.Captured Prepare(VectorCoreVectorizationAdapter.Captured source,
        int width,int height,AdvancedGenericPlan plan,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();var pixels=(byte[])source.Pixels.Clone();var options=plan.Options;
        for(int p=0;p<pixels.Length;p+=4)
        {
            if((p&16383)==0)token.ThrowIfCancellationRequested();
            int a=pixels[p+3],r=pixels[p],g=pixels[p+1],b=pixels[p+2];
            if(a==0||plan.EffectiveAlpha==AdvancedAlphaMode.Coverage&&a<options.CoverageThreshold)
            {pixels[p]=pixels[p+1]=pixels[p+2]=pixels[p+3]=0;continue;}
            if(plan.EffectiveAlpha==AdvancedAlphaMode.Composite&&a<255)
            {
                r=(r*a+options.Background.R*(255-a)+127)/255;
                g=(g*a+options.Background.G*(255-a)+127)/255;
                b=(b*a+options.Background.B*(255-a)+127)/255;
            }
            byte value=(54*r+183*g+19*b+128)/256<plan.ChosenMonochromeThreshold?(byte)0:(byte)255;
            pixels[p]=pixels[p+1]=pixels[p+2]=value;pixels[p+3]=255;
        }
        var normalization=new R.NormalizationDescriptor(R.PixelColorEncoding.SrgbDeclared,width,height,transparentRgbWasCleared:true,
            processing:[new R.PixelProcessingStep("odg-effective-appearance-monochrome","1"),
                new R.PixelProcessingStep("odg-alpha-"+plan.EffectiveAlpha,"1"),
                new R.PixelProcessingStep("odg-luma-threshold-"+plan.ChosenMonochromeThreshold,"1")]);
        return new(pixels,new(R.PixelSourceKind.HostAppearance,"OpenDarkLivery.Candidate.Advanced.Monochrome","1",normalization));
    }
}
