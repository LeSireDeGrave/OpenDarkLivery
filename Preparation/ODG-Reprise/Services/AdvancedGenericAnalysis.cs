// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using R = OpenDark.VectorCore.Raster.Contracts;

namespace OpenDarkLivery.Candidate.Services;

internal enum AdvancedImageKind { Transparent, Monochrome, Grayscale, Color }
internal enum AdvancedImageMode { Auto, Monochrome, Color }
internal enum AdvancedAlphaMode { Preserve, Composite, Coverage, Auto }
internal enum AdvancedAlphaKind { Opaque, Binary, Partial }

internal sealed record AdvancedGenericOptions
{
    internal AdvancedImageMode Mode { get; init; }
    internal int Colors { get; init; } // Zero means accept the measured suggestion.
    internal AdvancedAlphaMode Alpha { get; init; } = AdvancedAlphaMode.Auto;
    internal VectorColor Background { get; init; } = new(255,255,255);
    internal byte CoverageThreshold { get; init; } = 128;
    internal VectorColor? IgnoredColor { get; init; }
    internal double DeviationPixels { get; init; } = .9;
    internal bool PreserveSharpCorners { get; init; }
    internal bool AutomaticThreshold { get; init; } = true;
    internal byte MonochromeThreshold { get; init; } = 128;
    internal void Validate()
    {
        if(!Enum.IsDefined(Mode)||!Enum.IsDefined(Alpha)||Colors is <0 or >64||CoverageThreshold==0||MonochromeThreshold==0||
           Background.A!=255||IgnoredColor is {A:not 255}||!double.IsFinite(DeviationPixels)||DeviationPixels is <0 or >2)
            throw new VectorizationException("Réglages Advanced invalides : 1–64 couleurs, seuil 1–255, fond opaque, déviation 0–2 pixels source.");
    }
}

internal sealed record AdvancedGenericPlan(AdvancedImageKind Kind,int VisiblePixels,int PartialAlphaPixels,
    int TransparentPixels,int HistogramBins,int SuggestedColors,int ChosenColors,R.Rgba32[] Palette,
    bool PaletteLimitReached,double MaximumPaletteDistance,AdvancedGenericOptions Options)
{
    internal AdvancedAlphaKind AlphaKind => PartialAlphaPixels>0?AdvancedAlphaKind.Partial:
        TransparentPixels>0?AdvancedAlphaKind.Binary:AdvancedAlphaKind.Opaque;
    // Keep the requested Auto setting intact, including when reusing analysis.
    // Composition retains every nonzero-alpha pixel; no coverage cutoff or
    // inferred background silently removes translucent details.
    internal AdvancedAlphaMode EffectiveAlpha => Options.Alpha==AdvancedAlphaMode.Auto
        ?AutomaticEdgeCoverage?AdvancedAlphaMode.Coverage:PartialAlphaPixels>0?AdvancedAlphaMode.Composite:AdvancedAlphaMode.Preserve:Options.Alpha;
    internal bool IsMonochrome => Options.Mode==AdvancedImageMode.Monochrome||Options.Mode==AdvancedImageMode.Auto&&Kind==AdvancedImageKind.Monochrome;
    internal byte ChosenMonochromeThreshold { get; init; } = 128;
    internal bool AutomaticEdgeCoverage { get; init; }
    internal int EdgeAlphaPixels { get; init; }
    internal int DroppedAlphaPixels { get; init; }
    internal int InitialSuggestedColors { get; init; }
    internal bool StructuralPalette { get; init; }
    internal double StablePixelFraction { get; init; }
    internal AdvancedGenericAttempt[] Attempts { get; init; } = [];
    internal int WorkingPercent { get; init; } = 100;
    internal int DenoisePasses { get; init; }
    internal int GroupingArea { get; init; }
    internal int GroupedPixels { get; init; }
    internal double GroupingMaximumColorDistance { get; init; }
}

/// <summary>Bounded, advisory analysis. Never segments, resizes, changes source pixels or admits geometry.</summary>
internal static class AdvancedGenericAnalysis
{
    internal const int MaximumPixels=8_000_000;
    internal const double PaletteDistance=.055;
    private sealed class Bin
    {
        internal long Weight,R,G,B;
        internal R.Rgba32 Color => new((byte)((R+Weight/2)/Weight),(byte)((G+Weight/2)/Weight),(byte)((B+Weight/2)/Weight),255);
    }
    private readonly record struct Lab(double L,double A,double B)
    { internal double Distance(Lab other)=>Math.Pow(L-other.L,2)+Math.Pow(A-other.A,2)+Math.Pow(B-other.B,2); }

    internal static AdvancedGenericPlan Analyze(ReadOnlySpan<byte> rgba,int width,int height,
        AdvancedGenericOptions options,CancellationToken token=default)
    {
        options.Validate();token.ThrowIfCancellationRequested();
        var count=checked((long)width*height);
        if(width<=0||height<=0||width>32768||height>32768||count>MaximumPixels||rgba.Length!=count*4)
            throw new VectorizationException("Advanced : dimensions non admises (maximum 8 millions de pixels, sans réduction automatique).");
        using var memory=RasterMemoryBudget.Reserve(8L<<20,width,height);
        var bins=new Bin?[32768];var luminances=new long[256];int visible=0,partial=0,transparent=0;
        long totalWeight=0,chromaticWeight=0,endpointWeight=0;bool salientChroma=false;
        for(int pixel=0;pixel<count;pixel++)
        {
            if((pixel&4095)==0)token.ThrowIfCancellationRequested();
            var p=pixel*4;int r=rgba[p],g=rgba[p+1],b=rgba[p+2],a=rgba[p+3];
            if(a==0){transparent++;continue;}
            visible++;if(a<255)partial++;
            // Match the existing explicit Core policy for palette proposals only.
            // Original pixels/provenance are passed intact to Core for its own policy.
            if(options.Alpha==AdvancedAlphaMode.Coverage)
            {if(a<options.CoverageThreshold)continue;a=255;}
            else if(options.Alpha is AdvancedAlphaMode.Composite or AdvancedAlphaMode.Auto&&a<255)
            {
                r=(r*a+options.Background.R*(255-a)+127)/255;
                g=(g*a+options.Background.G*(255-a)+127)/255;
                b=(b*a+options.Background.B*(255-a)+127)/255;a=255;
            }
            // Classify the same effective colors as Core, not the pre-composition
            // RGB. A translucent black mark on white is gray, not opaque black.
            totalWeight+=a;
            int chroma=Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b));
            if(chroma>8)chromaticWeight+=a;
            if(chroma>=32)salientChroma=true;
            var luminance=(54*r+183*g+19*b+128)/256;
            luminances[luminance]++;
            if(luminance<=16||luminance>=239)endpointWeight+=a;
            int key=((r>>3)<<10)|((g>>3)<<5)|(b>>3);
            var bin=bins[key]??=new();bin.Weight+=a;bin.R+=(long)r*a;bin.G+=(long)g*a;bin.B+=(long)b*a;
        }
        var kind=totalWeight==0?AdvancedImageKind.Transparent:
            salientChroma||chromaticWeight*100>totalWeight?AdvancedImageKind.Color:
            endpointWeight*1000>=totalWeight*995?AdvancedImageKind.Monochrome:AdvancedImageKind.Grayscale;
        var samples=bins.Where(b=>b!=null).Select(b=>b!).ToArray();
        var colors=samples.Select(b=>b.Color).ToArray();
        // Gray Auto retains measured intermediate shades rather than choosing BW.
        if(options.Mode==AdvancedImageMode.Auto&&kind==AdvancedImageKind.Grayscale)
            colors=colors.Select(c=>{byte v=(byte)((54*c.R+183*c.G+19*c.B+128)/256);return new R.Rgba32(v,v,v,255);}).ToArray();
        var labs=colors.Select(ToLab).ToArray();var distances=Enumerable.Repeat(double.PositiveInfinity,labs.Length).ToArray();
        var order=new List<int>();int first=0;
        for(int i=1;i<samples.Length;i++)if(samples[i].Weight>samples[first].Weight)first=i;
        double maximum=0;int suggested=0;
        for(int step=0;step<Math.Min(64,samples.Length);step++)
        {
            token.ThrowIfCancellationRequested();int next=first;
            if(step>0)
                for(int i=0;i<labs.Length;i++)
                    if(distances[i]>distances[next]||(distances[i]==distances[next]&&samples[i].Weight>samples[next].Weight))next=i;
            if(step>0&&distances[next]<=1e-18)break;
            order.Add(next);maximum=0;
            for(int i=0;i<labs.Length;i++)
            {
                if((i&1023)==0)token.ThrowIfCancellationRequested();
                distances[i]=Math.Min(distances[i],labs[i].Distance(labs[next]));maximum=Math.Max(maximum,distances[i]);
            }
            if(suggested==0&&maximum<=PaletteDistance*PaletteDistance)suggested=order.Count;
        }
        bool limited=suggested==0&&samples.Length>0&&maximum>PaletteDistance*PaletteDistance;
        suggested=Math.Max(1,suggested==0?order.Count:suggested);
        bool mono=options.Mode==AdvancedImageMode.Monochrome||options.Mode==AdvancedImageMode.Auto&&kind==AdvancedImageKind.Monochrome;
        var chosen=mono?2:options.Colors==0?suggested:options.Colors;
        // Farthest-point coverage can select rare edge shades instead of the
        // large flat areas they approximate. Population-weighted medoids keep
        // the requested count and represent the actual mass of each cluster.
        var centers=mono?Array.Empty<int>():RefineCenters(labs,samples.Select(s=>s.Weight).ToArray(),order.Take(chosen).ToArray(),token);
        var palette=mono?new R.Rgba32[]{new(0,0,0,255),new(255,255,255,255)}:
            centers.Select(i=>colors[i]).Distinct().OrderBy(c=>((uint)c.R<<16)|((uint)c.G<<8)|c.B).ToArray();
        if(palette.Length==0)palette=[new(0,0,0,255)];
        var paletteLabs=palette.Select(ToLab).ToArray();maximum=0;
        for(int i=0;i<labs.Length;i++)
        {if((i&1023)==0)token.ThrowIfCancellationRequested();maximum=Math.Max(maximum,paletteLabs.Min(c=>c.Distance(labs[i])));}
        var plan=new AdvancedGenericPlan(kind,visible,partial,transparent,samples.Length,mono?2:suggested,chosen,palette,limited,Math.Sqrt(maximum),options)
        {ChosenMonochromeThreshold=options.AutomaticThreshold?ChooseThreshold(luminances):options.MonochromeThreshold,InitialSuggestedColors=mono?2:suggested};
        return AdvancedPaletteQuality.Adapt(rgba,width,height,plan,token);
    }

    private static int[] RefineCenters(Lab[] labs,long[] weights,int[] centers,CancellationToken token)
    {
        if(centers.Length<2)return centers;
        var assignment=new int[labs.Length];
        for(int iteration=0;iteration<4;iteration++)
        {
            var total=new long[centers.Length];var l=new double[total.Length];var a=new double[total.Length];var b=new double[total.Length];
            for(int i=0;i<labs.Length;i++)
            {
                if((i&255)==0)token.ThrowIfCancellationRequested();int best=0;double distance=labs[i].Distance(labs[centers[0]]);
                for(int j=1;j<centers.Length;j++){double d=labs[i].Distance(labs[centers[j]]);if(d<distance){distance=d;best=j;}}
                assignment[i]=best;total[best]+=weights[i];l[best]+=weights[i]*labs[i].L;a[best]+=weights[i]*labs[i].A;b[best]+=weights[i]*labs[i].B;
            }
            var next=(int[])centers.Clone();var errors=Enumerable.Repeat(double.PositiveInfinity,centers.Length).ToArray();
            for(int i=0;i<labs.Length;i++)
            {
                int j=assignment[i];var mean=new Lab(l[j]/total[j],a[j]/total[j],b[j]/total[j]);double error=labs[i].Distance(mean);
                if(error<errors[j]){errors[j]=error;next[j]=i;}
            }
            if(centers.SequenceEqual(next))break;centers=next;
        }
        return centers;
    }

    // Otsu between-class variance; choose the midpoint of an equally optimal
    // interval, rather than the darkest sample of a two-flat-color image.
    internal static byte ChooseThreshold(long[] histogram)
    {
        long total=histogram.Sum(),sum=0,weight=0,leftSum=0;
        for(int i=0;i<256;i++)sum+=i*histogram[i];
        if(total==0||histogram.Count(n=>n>0)<2)return 128;
        double best=-1;int first=127,last=127;
        for(int i=0;i<255;i++)
        {
            weight+=histogram[i];leftSum+=i*histogram[i];if(weight==0||weight==total)continue;
            double delta=leftSum/(double)weight-(sum-leftSum)/(double)(total-weight);
            double score=weight*(double)(total-weight)*delta*delta;
            if(score>best+Math.Max(1,Math.Abs(best))*1e-12){best=score;first=last=i;}
            else if(Math.Abs(score-best)<=Math.Max(1,Math.Abs(best))*1e-12)last=i;
        }
        return (byte)Math.Clamp((first+last+2)/2,1,255);
    }

    // Oklab matrices: Björn Ottosson, public-domain reference (2021 matrices),
    // https://bottosson.github.io/posts/oklab/ . Used only to propose a palette;
    // Core's actual assignment remains its documented squared encoded-RGB metric.
    private static Lab ToLab(R.Rgba32 c)
    {
        static double Linear(byte v){double s=v/255d;return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);}
        double r=Linear(c.R),g=Linear(c.G),b=Linear(c.B);
        double l=Math.Cbrt(.4122214708*r+.5363325363*g+.0514459929*b);
        double m=Math.Cbrt(.2119034982*r+.6806995451*g+.1073969566*b);
        double s=Math.Cbrt(.0883024619*r+.2817188376*g+.6299787005*b);
        return new(.2104542553*l+.7936177850*m-.0040720468*s,
            1.9779984951*l-2.4285922050*m+.4505937099*s,
            .0259040371*l+.7827717662*m-.8086757660*s);
    }
}
