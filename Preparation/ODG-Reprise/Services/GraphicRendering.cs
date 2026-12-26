// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using SkiaSharp;
using OpenDarkLivery.Candidate.Core;
using K=OpenDarkLivery.Candidate.Core.GraphicKind;

namespace OpenDarkLivery.Candidate.Services;

internal static class GraphicRendering
{
    private static byte[] Curves(int[] points)
    {
        double Sample(int offset,double v)
        {
            int i=Math.Min(7,(int)v/32);
            double t=(v-i*32)/(i==7?31:32);
            return points[offset+i]*(1-t)+points[offset+i+1]*t;
        }
        var result=new byte[768];
        for(int i=0;i<768;i++)result[i]=Byte(Sample(0,Sample(9+9*(i/256),i%256)));
        return result;
    }
    internal static int Margin(GraphicStack? stack,double scale)=>stack?.Items.Where(o=>o.Enabled).Sum(o=>
        o.Kind is K.Warp or K.Perspective or K.Distort?(int)Math.Ceiling(128*scale)+2:
        o.Kind is K.Blur or K.Sharpen or K.Denoise or K.Edges or >=K.Inside and <=K.Bevel
        ?(int)Math.Ceiling((o.Radius*3+Math.Abs(o.Amount))*scale)+4:0)??0;

    // Intermediate buffers are scoped to one tile. All coordinates refer to the full atlas.
    internal static Avalonia.Rect PixelFrame(ShapeBounds bounds,ShapeBounds page,int w,int h)=>new(
        (bounds.MinX-page.MinX)*w/page.Width,(bounds.MinY-page.MinY)*h/page.Height,
        Math.Max(1,bounds.Width*w/page.Width),Math.Max(1,bounds.Height*h/page.Height));

    internal static SKMatrix PerspectiveMatrix(int[] corners,double scale,Avalonia.Rect frame)
    {
        double X(int n)=>corners[2*n]*scale+(n%3==2?frame.Width:0);
        double Y(int n)=>corners[2*n+1]*scale+(n>=6?frame.Height:0);
        double a=X(2)-X(8),b=X(6)-X(8),c=X(0)-X(2)+X(8)-X(6);
        double d=Y(2)-Y(8),e=Y(6)-Y(8),f=Y(0)-Y(2)+Y(8)-Y(6);
        double det=a*e-b*d;
        if(Math.Abs(det)<1e-6)throw new InvalidOperationException("Coins de perspective confondus.");
        double g=(c*e-b*f)/det,k=(a*f-c*d)/det;
        if(1+g<=0||1+k<=0||1+g+k<=0)throw new InvalidOperationException("Les quatre coins doivent former un quadrilatère convexe.");
        return new SKMatrix((float)((X(2)*(1+g)-X(0))/frame.Width),(float)((X(6)*(1+k)-X(0))/frame.Height),(float)X(0),
            (float)((Y(2)*(1+g)-Y(0))/frame.Width),(float)((Y(6)*(1+k)-Y(0))/frame.Height),(float)Y(0),(float)(g/frame.Width),(float)(k/frame.Height),1);
    }

    internal static void Apply(SKBitmap target,GraphicStack stack,PixelRect tile,int w,int h,double scale,Avalonia.Rect? objectFrame=null)
    {
        using var canvas=new SKCanvas(target);
        using var original=stack.Content==100?null:target.Copy();
        if(original!=null)canvas.DrawColor(SKColors.White.WithAlpha(Byte(stack.Content*2.55)),SKBlendMode.DstIn);
        foreach(var op in stack.Items)
        {
            if(!op.Enabled||op.Opacity==0)continue;
            using var source=target.Copy();
            var color=VectorColor.Parse(op.First);var end=VectorColor.Parse(op.Second);
            double radius=Math.Max(.5,op.Radius*scale);
            double angle=op.Angle*Math.PI/180,cos=Math.Cos(angle),sin=Math.Sin(angle);
            var amount=op.Amount/100d;
            var adjustment=op.Kind switch
            {
                K.Light=>new ImageAdjustments{Brightness=op.Amount,Contrast=op.Secondary},
                K.Levels=>new ImageAdjustments{LevelsBlack=Math.Abs(op.Amount),LevelsWhite=255-Math.Abs(op.Secondary)},
                K.Mono=>new ImageAdjustments{IsGrayscale=true},
                K.Negative=>new ImageAdjustments{IsInverted=true},
                K.Threshold=>new ImageAdjustments{ThresholdEnabled=true,ThresholdValue=(amount+1)*127.5},
                _=>null
            };
            if(op.Kind==K.Perspective&&op.Grid is {} corners)
            {
                // Map the full UV rectangle to the user quadrilateral before translating into the current tile.
                var frame=op.ObjectFrame&&objectFrame.HasValue?objectFrame.Value:new Avalonia.Rect(0,0,w,h);
                var matrix=PerspectiveMatrix(corners,scale,frame);
                canvas.Clear(SKColors.Transparent);canvas.Save();
                canvas.Translate((float)frame.X-tile.X,(float)frame.Y-tile.Y);canvas.Concat(matrix);
                canvas.Translate(-(float)frame.X,-(float)frame.Y);
                using var image=SKImage.FromBitmap(source);
                canvas.DrawImage(image,tile.X,tile.Y,new SKSamplingOptions(SKFilterMode.Linear));canvas.Restore();
            }
            else if(adjustment!=null)
            {
                using var filter=ImageAdjustmentRendering.Filter(adjustment);
                using var paint=new SKPaint{ColorFilter=filter,BlendMode=SKBlendMode.Src};
                canvas.DrawBitmap(source,0,0,paint);
            }
            else if(op.Kind is K.Blur or K.Sharpen or K.Denoise or K.Edges)
            {
                using var blur=SKImageFilter.CreateBlur((float)radius,(float)radius,SKShaderTileMode.Clamp);
                using var paint=new SKPaint{ImageFilter=blur,BlendMode=SKBlendMode.Src};
                canvas.DrawBitmap(source,0,0,paint);
                if(op.Kind!=K.Blur)
                {
                    var before=source.GetPixelSpan();var after=target.GetPixelSpan();
                    for(int i=0;i<after.Length;i+=4)
                    {
                        for(int c=0;c<3;c++)
                        {
                            int d=before[i+c]-after[i+c];
                            double v=op.Kind switch{
                                K.Edges=>Math.Abs(d)*(1+Math.Abs(amount)*10),
                                K.Sharpen=>before[i+c]+d*Math.Abs(amount)*5,
                                _=>Math.Abs(d)>Math.Abs(op.Amount)?before[i+c]:after[i+c]};
                            after[i+c]=Math.Min(before[i+3],Byte(v));
                        }
                        after[i+3]=before[i+3];
                    }
                }
            }
            else if(op.Kind is >=K.Inside and <=K.Bevel)
            {
                var shape=original??source;
                bool inner=op.Kind is K.Inside or K.InnerShadow or K.InnerGlow;
                bool stroke=op.Kind is K.Inside or K.Center or K.Outside;
                float r=(float)(op.Kind==K.Center?radius/2:radius);
                using var filter=stroke?(inner?SKImageFilter.CreateErode(r,r):SKImageFilter.CreateDilate(r,r)):
                    SKImageFilter.CreateBlur(r,r);
                using var silhouette=new SKBitmap(shape.Info);
                using var layer=new SKCanvas(silhouette);
                layer.Clear(SKColors.Transparent);
                using var paint=new SKPaint{ImageFilter=filter};
                var distance=op.Kind is K.Shadow or K.InnerShadow or K.Bevel?op.Amount*scale:0;
                layer.DrawBitmap(shape,(float)(distance*cos),(float)(distance*sin),paint);
                var a=shape.GetPixelSpan();var b=silhouette.GetPixelSpan();
                using var erosion=op.Kind==K.Center?SKImageFilter.CreateErode(r,r):null;
                using var eroded=erosion==null?null:new SKBitmap(shape.Info);
                if(eroded!=null)
                {
                    using var ec=new SKCanvas(eroded);ec.Clear(SKColors.Transparent);
                    using var ep=new SKPaint{ImageFilter=erosion};ec.DrawBitmap(shape,0,0,ep);
                }
                var e=eroded==null?default:eroded.GetPixelSpan();
                for(int i=0;i<b.Length;i+=4)
                {
                    int diff=a[i+3]-b[i+3];
                    int alpha=op.Kind==K.Bevel?Math.Abs(diff):op.Kind==K.Center?Math.Max(0,b[i+3]-e[i+3]):
                        inner?Math.Max(0,diff):b[i+3]*(255-a[i+3])/255;
                    var ink=op.Kind==K.Bevel&&diff>0?end:color;
                    b[i]=(byte)(ink.R*alpha/255);b[i+1]=(byte)(ink.G*alpha/255);
                    b[i+2]=(byte)(ink.B*alpha/255);b[i+3]=(byte)alpha;
                }
                using var blend=new SKPaint{BlendMode=RasterPaintLayers.SkiaBlend(op.Blend)};
                canvas.DrawBitmap(silhouette,0,0,blend);
            }
            else
            {
                var bytes=target.GetPixelSpan();var prior=source.GetPixelSpan();
                var controls=op.Controls;
                var curves=op.Kind==K.Curve&&controls!=null?Curves(controls):null;
                double exposure=Math.Pow(2,amount*4),saturation=1+op.Secondary*.01;
                for(int y=0;y<tile.Height;y++)
                for(int x=0;x<tile.Width;x++)
                {
                    int i=(y*tile.Width+x)*4,px=x+tile.X,py=y+tile.Y;
                    double u=(px+.5)/w,v=(py+.5)/h;
                    if(op.Kind is K.Warp or K.Distort&&op.Grid is {} grid)
                    {
                        int col=u<.5?0:1,row=v<.5?0:1,k=(row*3+col)*2;
                        double sx=u*2-col,sy=v*2-row;
                        double Shift(int j)
                        {
                            if(op.Kind==K.Distort)
                            {
                                int q=j%2;
                                return scale*((grid[q]*(1-u)+grid[q+4]*u)*(1-v)+(grid[q+12]*(1-u)+grid[q+16]*u)*v);
                            }
                            return scale*((grid[j]*(1-sx)+grid[j+2]*sx)*(1-sy)+(grid[j+6]*(1-sx)+grid[j+8]*sx)*sy);
                        }
                        int X=x-(int)Math.Round(Shift(k)),Y=y-(int)Math.Round(Shift(k+1));
                        if((uint)X<tile.Width&&(uint)Y<tile.Height)prior.Slice((Y*tile.Width+X)*4,4).CopyTo(bytes.Slice(i,4));
                        else bytes.Slice(i,4).Clear();
                        continue;
                    }
                    int alpha=bytes[i+3];if(alpha==0)continue;
                    if(op.Kind==K.Crop)
                    {
                        if(controls!=null ? u*10000<controls[0]||v*10000<controls[1]||u*10000>=controls[2]||v*10000>=controls[3]
                            : Math.Min(u,1-u)<Math.Abs(amount)*.49||Math.Min(v,1-v)<Math.Abs(op.Secondary)*.0049)
                            bytes.Slice(i,4).Clear();
                        continue;
                    }
                    double r=bytes[i]*255d/alpha,g=bytes[i+1]*255d/alpha,b=bytes[i+2]*255d/alpha;
                    double lum=.2126*r+.7152*g+.0722*b;
                    double noise=((unchecked((uint)(px*73856093 ^ py*19349663)*2654435761u)>>16)/65535d-.5)*op.Amount;
                    double t=op.Kind switch{
                        K.Gradient=>Math.Clamp(.5+(u-.5)*cos+(v-.5)*sin,0,1),
                        K.Pattern=>Math.Sin((px*cos+py*sin)*Math.PI/radius)>=0?1:0,
                        K.Map=>lum/255,_=>0};
                    var sat=amount*(1-(Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b)))/255);
                    bool replace=Math.Max(Math.Abs(r-color.R),Math.Max(Math.Abs(g-color.G),Math.Abs(b-color.B)))<=Math.Abs(amount)*255;
                    for(int c=0;c<3;c++)
                    {
                        double a=c==0?r:c==1?g:b;
                        int low=c==0?color.R:c==1?color.G:color.B,high=c==0?end.R:c==1?end.G:end.B;
                        var steps=Math.Max(1,Math.Abs(op.Amount));
                        double n=op.Kind switch{
                            K.Hue=>lum+saturation*((a-lum)*cos+(c==0?g-b:c==1?b-r:r-g)*sin*.577350269),
                            K.Curve=>curves==null?a+amount*4*a*(255-a)/255:curves[c*256+Byte(a)],
                            K.Balance=>a+(controls==null?(c==0?op.Amount:c==2?op.Secondary:0):
                                controls[c]*Math.Max(0,1-lum/127.5)+controls[c+3]*(1-Math.Abs(lum/127.5-1))
                                +controls[c+6]*Math.Max(0,lum/127.5-1)),
                            K.Exposure=>a*exposure,K.Vibrance=>a+(a-lum)*sat,
                            K.Replace=>replace?high:a,K.Noise=>a+noise,K.Texture=>a*(1+noise*.01),
                            K.Posterize=>Math.Round(a*steps/255)*255/steps,
                            K.Color or K.Map or K.Gradient or K.Pattern=>low+(high-low)*t,_=>a};
                        bytes[i+c]=Byte(Math.Clamp(n,0,255)*alpha/255);
                    }
                }
            }
            if(op.Blend!=RasterBlend.Normal&&op.Kind is >=K.Color and <=K.Texture)
            {
                using var ink=target.Copy();
                canvas.Clear();canvas.DrawBitmap(source,0,0);
                using var paint=new SKPaint{BlendMode=RasterPaintLayers.SkiaBlend(op.Blend)};
                canvas.DrawBitmap(ink,0,0,paint);
                var dst=target.GetPixelSpan();var src=source.GetPixelSpan();
                for(int i=0;i<dst.Length;i+=4)
                {
                    if(dst[i+3]==0)continue;
                    for(int c=0;c<3;c++)dst[i+c]=Byte(dst[i+c]*src[i+3]/(double)dst[i+3]);
                    dst[i+3]=src[i+3];
                }
            }
            if(op.Opacity!=100)Mix(target,source,op.Opacity,null);
        }
    }

    internal static void Mix(SKBitmap target,SKBitmap before,int opacity,SKBitmap? mask)
    {
        var a=target.GetPixelSpan();var b=before.GetPixelSpan();var m=mask==null?default:mask.GetPixelSpan();
        for(int i=0;i<a.Length;i+=4)
        {
            int t=mask==null?opacity*255:opacity*m[i+3];
            for(int j=i;j<i+4;j++)a[j]=(byte)((a[j]*t+b[j]*(25500-t)+12750)/25500);
        }
    }
    private static byte Byte(double n)=>(byte)Math.Clamp(Math.Round(n),0,255);
}
