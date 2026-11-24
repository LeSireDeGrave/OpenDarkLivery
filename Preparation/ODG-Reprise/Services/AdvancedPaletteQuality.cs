// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using R=OpenDark.VectorCore.Raster.Contracts;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AdvancedGenericAttempt(int Number,int Colors,int WorkPercent,string Stage,
    int Regions,int Edges,long TopologyBytes,string[] Diagnostics)
{
    public VectorCoreResourceLimit[] Limits { get; init; } = [];
    public int DenoisePasses { get; init; }
    public int GroupingArea { get; init; }
    public int GroupedPixels { get; init; }
    public double GroupingMaximumColorDistance { get; init; }
}

/// <summary>Measured Generic policies only. QP6 never calls this analysis.
/// Flat colors are observed, not a fixed palette or a quota of curves.</summary>
internal static class AdvancedPaletteQuality
{
    internal static R.Rgba32 Effective(ReadOnlySpan<byte> pixels,int i,AdvancedGenericOptions options,bool edgeCoverage)
    {
        int p=4*i,a=pixels[p+3],r=pixels[p],g=pixels[p+1],b=pixels[p+2];
        if(a==0)return new(0,0,0,0);
        var alpha=options.Alpha==AdvancedAlphaMode.Auto?(edgeCoverage?AdvancedAlphaMode.Coverage:AdvancedAlphaMode.Composite):options.Alpha;
        if(alpha==AdvancedAlphaMode.Coverage)return a<options.CoverageThreshold?new(0,0,0,0):new((byte)r,(byte)g,(byte)b,255);
        if(alpha==AdvancedAlphaMode.Composite&&a<255)
            return new((byte)((r*a+options.Background.R*(255-a)+127)/255),(byte)((g*a+options.Background.G*(255-a)+127)/255),
                (byte)((b*a+options.Background.B*(255-a)+127)/255),255);
        return new((byte)r,(byte)g,(byte)b,(byte)a);
    }

    internal static AdvancedGenericPlan Adapt(ReadOnlySpan<byte> pixels,int width,int height,AdvancedGenericPlan plan,CancellationToken token)
    {
        using var memory=RasterMemoryBudget.Reserve(16L<<20,width,height);
        int edge=0,dropped=0;
        if(plan.Options.Alpha==AdvancedAlphaMode.Auto&&plan.Options.Background==new VectorColor(255,255,255)&&plan.PartialAlphaPixels>0)
        {
            for(int i=0;i<width*height;i++)
            {
                if((i&4095)==0)token.ThrowIfCancellationRequested();int alpha=pixels[4*i+3];if(alpha is 0 or 255)continue;
                if(alpha<plan.Options.CoverageThreshold)dropped++;
                int x=i%width,y=i/width;bool zero=false,opaque=false;
                for(int yy=Math.Max(0,y-2);yy<=Math.Min(height-1,y+2);yy++)for(int xx=Math.Max(0,x-2);xx<=Math.Min(width-1,x+2);xx++)
                {int a=pixels[4*(yy*width+xx)+3];zero|=a==0;opaque|=a==255;}
                if(zero&&opaque)edge++;
            }
            // Coverage is only proposed for an almost entirely thin cutout
            // fringe. True translucent interiors retain composition. The 1%
            // unconfirmed allowance and every dropped pixel are disclosed.
            if((long)edge*100>=99L*plan.PartialAlphaPixels)
                plan=plan with{AutomaticEdgeCoverage=true,EdgeAlphaPixels=edge,DroppedAlphaPixels=dropped};
        }
        if(plan.IsMonochrome||plan.Options.Mode!=AdvancedImageMode.Auto||plan.Options.Colors!=0)return plan;

        var stable=new Dictionary<R.Rgba32,int>();int solid=0,visible=0;
        for(int y=0;y<height;y++)
        {
            token.ThrowIfCancellationRequested();
            for(int x=0;x<width;x++)
            {
                int i=y*width+x;var c=Effective(pixels,i,plan.Options,plan.AutomaticEdgeCoverage);if(c.A==0)continue;visible++;
                if(x==0||y==0||x==width-1||y==height-1)continue;
                if(c==Effective(pixels,i-1,plan.Options,plan.AutomaticEdgeCoverage)&&c==Effective(pixels,i+1,plan.Options,plan.AutomaticEdgeCoverage)&&
                    c==Effective(pixels,i-width,plan.Options,plan.AutomaticEdgeCoverage)&&c==Effective(pixels,i+width,plan.Options,plan.AutomaticEdgeCoverage))
                {solid++;if(stable.Count<=64||stable.ContainsKey(c))stable[c]=stable.GetValueOrDefault(c)+1;}
            }
        }
        double fraction=solid/(double)Math.Max(1,visible);plan=plan with{StablePixelFraction=fraction};
        if(solid*10L<visible*9L||stable.Count is 0 or >64)return plan;
        var palette=stable.Keys.Select(c=>new R.Rgba32(c.R,c.G,c.B,255)).Distinct().OrderBy(c=>Key(c)).ToList();
        var tested=new HashSet<R.Rgba32>();long work=0;
        for(int i=0;i<width*height;i++)
        {
            if((i&4095)==0)token.ThrowIfCancellationRequested();var c=Effective(pixels,i,plan.Options,plan.AutomaticEdgeCoverage);
            if(c.A==0||stable.ContainsKey(c)||!tested.Add(c))continue;
            if(tested.Count>65536)return plan;
            bool mixture=false;
            for(int a=0;a<palette.Count&&!mixture;a++)for(int b=a;b<palette.Count;b++)
            {
                if(++work>2_000_000)return plan;
                if(Mixture(c,palette[a],palette[b])||LinearMixture(c,palette[a],palette[b])){mixture=true;break;}
            }
            // Antialiasing at a three-color junction is a convex mixture of
            // three observed fills. It must not become a new one-pixel fill.
            for(int a=0;a<palette.Count&&!mixture;a++)for(int b=a+1;b<palette.Count&&!mixture;b++)for(int d=b+1;d<palette.Count;d++)
            {
                if(++work>2_000_000)return plan;
                if(TriangleMixture(c,palette[a],palette[b],palette[d])){mixture=true;break;}
            }
            // A distinct accent outside the observed color mixtures is kept,
            // even when only a single pixel supports it. Never drop by area.
            if(!mixture){palette.Add(new(c.R,c.G,c.B,255));if(palette.Count>64)return plan;}
        }
        return plan with{Palette=palette.OrderBy(c=>Key(c)).ToArray(),ChosenColors=palette.Count,SuggestedColors=palette.Count,StructuralPalette=true};
    }
    private static uint Key(R.Rgba32 c)=>(uint)c.R<<16|(uint)c.G<<8|c.B;
    private static bool Mixture(R.Rgba32 c,R.Rgba32 a,R.Rgba32 b)
    {
        long dr=b.R-a.R,dg=b.G-a.G,db=b.B-a.B,den=dr*dr+dg*dg+db*db;
        long rr=c.R-a.R,gg=c.G-a.G,bb=c.B-a.B;if(den==0)return rr*rr+gg*gg+bb*bb<=9;
        long dot=rr*dr+gg*dg+bb*db,t=Math.Clamp(dot,0,den);
        return (rr*rr+gg*gg+bb*bb)*den-2*dot*t+t*t<=9*den;
    }
    private static bool TriangleMixture(R.Rgba32 p,R.Rgba32 a,R.Rgba32 b,R.Rgba32 c)
    {
        long ux=b.R-a.R,uy=b.G-a.G,uz=b.B-a.B,vx=c.R-a.R,vy=c.G-a.G,vz=c.B-a.B,
            wx=p.R-a.R,wy=p.G-a.G,wz=p.B-a.B;
        long uu=ux*ux+uy*uy+uz*uz,vv=vx*vx+vy*vy+vz*vz,uv=ux*vx+uy*vy+uz*vz,
            wu=wx*ux+wy*uy+wz*uz,wv=wx*vx+wy*vy+wz*vz,ww=wx*wx+wy*wy+wz*wz;
        long den=uu*vv-uv*uv;if(den<=0)return false;
        long s=wu*vv-wv*uv,t=wv*uu-wu*uv;
        return s>=0&&t>=0&&s+t<=den&&ww*den-s*wu-t*wv<=9*den;
    }
    private static readonly double[] Linear=Enumerable.Range(0,256).Select(i=>
    {double v=i/255d;return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4);}).ToArray();
    private static bool LinearMixture(R.Rgba32 p,R.Rgba32 a,R.Rgba32 b)
    {
        double r=Linear[b.R]-Linear[a.R],g=Linear[b.G]-Linear[a.G],blue=Linear[b.B]-Linear[a.B],den=r*r+g*g+blue*blue;
        if(den==0)return false;
        double t=Math.Clamp(((Linear[p.R]-Linear[a.R])*r+(Linear[p.G]-Linear[a.G])*g+(Linear[p.B]-Linear[a.B])*blue)/den,0,1);
        static double Encoded(double v)=>255*(v<=.0031308?12.92*v:1.055*Math.Pow(v,1/2.4)-.055);
        double dr=p.R-Encoded(Linear[a.R]+t*r),dg=p.G-Encoded(Linear[a.G]+t*g),db=p.B-Encoded(Linear[a.B]+t*blue);
        // Same RGB8 residual as the existing mixture policy, evaluated after
        // re-encoding. This recognizes gamma-correct antialiasing; it does not
        // enlarge a geometric tolerance or invent a new pigment.
        return dr*dr+dg*dg+db*db<=9;
    }
}
