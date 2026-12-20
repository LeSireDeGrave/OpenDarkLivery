// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

// Original curved panel study under two strip lights. Never baked into the livery.
internal static class FinishSample
{
    internal static Bitmap Render(CarFinish finish,string? color=null,int width=280,int height=144)
    {
        var baseColor=VectorColor.Parse(color??(finish.Kind switch {
            FinishKind.Gloss or FinishKind.Metal=>"#991722",FinishKind.Pearl=>"#E6DACE",
            FinishKind.Matte=>"#303236",FinishKind.Chrome=>"#BCC9D3",FinishKind.Carbon=>"#27292D",_=>"#777C84"}));
        var tint=VectorColor.Parse(finish.Tint);
        var rgba=new byte[4*width*height];
        double rough=finish.Rough*.01,metal=finish.Metal*.01,coat=finish.Coat*.01,
            varnish=finish.CoatRough*.01,power=finish.Strength*.01,angle=finish.Angle*Math.PI/180;
        double c=Math.Cos(angle),s=Math.Sin(angle);
        static double Strip(double d,double r)=>Math.Exp(-d*d/(.00052+.21*r*r))/(.55+5*r);
        static byte Byte(double v)=>(byte)Math.Clamp(v,0,255);
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            double u=(x+.5)/width,v=(y+.5)/height;
            double bend=v+.41*u-.135*Math.Sin(4.3*u)-.8;
            double normal=bend+.09*Math.Tanh(bend*42)+.085*Math.Sin(11*u+v*1.3);
            double shade=.62-.32*normal+.11*Math.Cos(u*12+v);
            double gloss=(Strip(normal-.18,rough)+.66*Strip(normal+.37,rough))*finish.Reflect*.013;
            double shine=coat*(Strip(normal-.17,varnish)+.61*Strip(normal+.38,varnish))*.65;
            double fx=0;
            if(finish.Kind==FinishKind.Chrome)
            {
                shade=.12+.83*Math.Abs(Math.Tanh(normal*8))+.43*Math.Sin(normal*14);
                fx=power;
            }
            if(finish.Kind==FinishKind.Metal)
            {
                int k=1+finish.GrainSize/35;
                uint seed=unchecked((uint)(x/k*73856093 ^ y/k*19349663));
                seed^=seed>>16;seed*=0x7feb352d;seed^=seed>>15;
                if(seed%100<finish.Density)fx=(seed>>16)/65535.0*power*(.16+gloss*.43);
            }
            if(finish.Kind==FinishKind.Pearl)fx=power*(.5+.45*Math.Cos(normal*7+u));
            if(finish.Kind==FinishKind.Carbon)
            {
                double k=2+finish.GrainSize*.12,a=(x*c+y*s)/k,b=(y*c-x*s)/k;
                double z=(((int)Math.Floor(a)+(int)Math.Floor(b))&3)<2?a:b;
                shade=(.48+.85*Math.Pow(Math.Sin(Math.PI*z),2)+.18*Math.Cos(z*25))*power;
            }
            if(finish.Texture is {} tex)shade*=1+power*(tex.Samples[(int)(v*tex.Height)*tex.Width+(int)(u*tex.Width)]/128d-1);
            double edge=Math.Abs(v-.97+.21*u+.03*Math.Cos(4*u));
            double seam=edge<.009?.09:edge<.017?1.26:1;
            byte Mix(byte b,byte t)
            {
                double paint=finish.Kind==FinishKind.Metal?b+t*fx:b*(1-fx)+t*fx;
                return Byte(seam*(paint*shade+gloss*(205*(1-metal)+metal*paint)+shine*182));
            }
            var i=(y*width+x)*4;
            rgba[i]=Mix(baseColor.R,tint.R);rgba[i+1]=Mix(baseColor.G,tint.G);rgba[i+2]=Mix(baseColor.B,tint.B);rgba[i+3]=255;
        }
        using var stream=new MemoryStream(LiveryTextures.EncodePng(width,height,rgba));
        return new Bitmap(stream);
    }
}
