// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Small color filters, shared by canvas, previews and exports. No slider bitmap.</summary>
internal static class ImageAdjustmentRendering
{
    private static readonly Lazy<SKRuntimeEffect> ColorAlphaEffect = new(() =>
    {
        const string shader = """
            uniform half3 target;
            uniform half tolerance;
            half4 main(half4 color) {
                half3 delta = abs(color.rgb - target);
                half difference = max(delta.r, max(delta.g, delta.b));
                half factor = smoothstep(tolerance, tolerance + 0.003921569, difference);
                return half4(color.rgb, color.a * factor);
            }
            """;
        return SKRuntimeEffect.CreateColorFilter(shader, out var error)
            ?? throw new InvalidOperationException("Couleur vers alpha indisponible : " + error);
    });

    internal static double Levels(int channel, double black, double white, double gamma) =>
        Math.Pow(Math.Clamp((channel - black) / (white - black), 0, 1), 1 / gamma);

    internal static SKColorFilter? Filter(ImageAdjustments a)
    {
        a.Validate();if(a==ImageAdjustments.Neutral)return null;
        SKColorFilter? pipeline=null;
        void Append(SKColorFilter next)
        {
            if(pipeline is null){pipeline=next;return;}
            var combined=SKColorFilter.CreateCompose(next,pipeline);next.Dispose();pipeline.Dispose();pipeline=combined;
        }
        static byte Byte(double value)=>(byte)Math.Clamp(Math.Round(value,MidpointRounding.AwayFromZero),0,255);
        static SKColorFilter Table(Func<int,byte> map)
        {
            var alpha=new byte[256];var rgb=new byte[256];
            for(var i=0;i<256;i++){alpha[i]=(byte)i;rgb[i]=map(i);}
            return SKColorFilter.CreateTable(alpha,rgb,rgb,rgb);
        }
        try
        {
            if(a.LevelsBlack!=0||a.LevelsWhite!=255||a.LevelsMid!=1||a.Brightness!=0||a.Contrast!=0||a.Gamma!=1)
                Append(Table(i=>{
                    var level=Levels(i,a.LevelsBlack,a.LevelsWhite,a.LevelsMid);
                    var light=Math.Clamp((level-.5)*(1+a.Contrast/100)+.5+a.Brightness/100,0,1);
                    return Byte(255*Math.Pow(light,1/a.Gamma));
                }));
            void Saturate(double s)
            {
                const double r=.2126,g=.7152,b=.0722;var u=1-s;
                Append(SKColorFilter.CreateColorMatrix(new float[]{
                    (float)(u*r+s),(float)(u*g),(float)(u*b),0,0,
                    (float)(u*r),(float)(u*g+s),(float)(u*b),0,0,
                    (float)(u*r),(float)(u*g),(float)(u*b+s),0,0,
                    0,0,0,1,0}));
            }
            if(a.Saturation!=100)Saturate(a.Saturation/100);
            if(a.IsGrayscale)Saturate(0);
            if(a.IsInverted)Append(Table(i=>(byte)(255-i)));
            if(a.ThresholdEnabled){Saturate(0);Append(Table(i=>i>=a.ThresholdValue?(byte)255:(byte)0));}
            if (a.ColorToAlpha is {} target)
            {
                var color = VectorColor.Parse(target);
                var effect = ColorAlphaEffect.Value;
                var uniforms = new SKRuntimeEffectUniforms(effect);
                uniforms["target"] = new float[] { color.R / 255f, color.G / 255f, color.B / 255f };
                uniforms["tolerance"] = (float)(a.ColorAlphaTolerance / 100);
                Append(effect.ToColorFilter(uniforms));
            }
            return pipeline;
        }
        catch {pipeline?.Dispose();throw;}
    }
    internal static void Draw(SKCanvas canvas,SKBitmap source,SKRect destination,ImageAdjustments adjustments,double opacity=1,
        ImageSampling sampling=ImageSampling.Default, SKBlendMode blend = SKBlendMode.SrcOver, SKBlender? blender = null,
        int sourceWidth = 0, int sourceHeight = 0)
    {
        using var filter=Filter(adjustments);
        using var paint=new SKPaint{ColorFilter=filter,Color=SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(opacity,0,1)*255)),
            IsAntialias=sampling!=ImageSampling.Pixelated,BlendMode=blend};
        if (blender != null) paint.Blender = blender;
        using var image=SKImage.FromBitmap(source);
        var options=sampling==ImageSampling.Smooth?new SKSamplingOptions(SKCubicResampler.Mitchell):new SKSamplingOptions(SKFilterMode.Nearest);
        if (!adjustments.HasFade)
        {
            canvas.DrawImage(image,destination,options,paint);
            return;
        }

        // Compose the image in isolation, then apply independent alpha ramps.
        // The layer paint keeps the original blend mode and global opacity.
        using var composition = new SKPaint { Color=paint.Color, BlendMode=blend };
        if (blender != null) composition.Blender=blender;
        canvas.SaveLayer(destination, composition);
        try
        {
            using var contents = new SKPaint { ColorFilter=filter, IsAntialias=paint.IsAntialias };
            canvas.DrawImage(image,destination,options,contents);
            float width = sourceWidth > 0 ? sourceWidth : source.Width;
            float height = sourceHeight > 0 ? sourceHeight : source.Height;
            float left = (float)Math.Clamp(Math.Max(adjustments.FadeLeft / 100, adjustments.FadeLeftPixels / width), 0, 1);
            float right = (float)Math.Clamp(Math.Max(adjustments.FadeRight / 100, adjustments.FadeRightPixels / width), 0, 1);
            float top = (float)Math.Clamp(Math.Max(adjustments.FadeTop / 100, adjustments.FadeTopPixels / height), 0, 1);
            float bottom = (float)Math.Clamp(Math.Max(adjustments.FadeBottom / 100, adjustments.FadeBottomPixels / height), 0, 1);
            Fade(left, new(destination.Left,destination.Top), new(destination.Left+destination.Width*left,destination.Top));
            Fade(right, new(destination.Right,destination.Top), new(destination.Right-destination.Width*right,destination.Top));
            Fade(top, new(destination.Left,destination.Top), new(destination.Left,destination.Top+destination.Height*top));
            Fade(bottom, new(destination.Left,destination.Bottom), new(destination.Left,destination.Bottom-destination.Height*bottom));
            void Fade(float distance, SKPoint start, SKPoint end)
            {
                if (distance <= 0) return;
                const int n = 17;
                var colors = new SKColor[n];
                var stops = new float[n];
                for (int i=0; i<n; i++)
                {
                    float t=(float)i/(n-1);
                    float smooth=t*t*(3-2*t);
                    double curve=t+(smooth-t)*adjustments.FadeSoftness/100;
                    byte alpha=(byte)Math.Round(255*(1-adjustments.FadeStrength/100*(1-curve)));
                    colors[i]=SKColors.White.WithAlpha(alpha);
                    stops[i]=t;
                }
                using var shader=SKShader.CreateLinearGradient(start,end,colors,stops,SKShaderTileMode.Clamp);
                using var mask=new SKPaint{Shader=shader,BlendMode=SKBlendMode.DstIn};
                canvas.DrawRect(destination,mask);
            }
        }
        finally { canvas.Restore(); }
    }
    // Explicit materialization boundary for formats/future vectorization that need effective pixels.
    // Caller owns/disposes the output. Crop/placement remain vector geometry at scene export.
    internal static SKBitmap Materialize(ImagePixels pixels,ImageAdjustments adjustments)
    {
        using var reservation=RasterMemoryBudget.Reserve(checked(3*RasterMemoryBudget.PixelBytes(pixels.Width,pixels.Height)+8L*1024*1024));
        using var source=PreviewSceneRenderer.Raster(pixels);
        var result=new SKBitmap(pixels.Width,pixels.Height,SKColorType.Rgba8888,SKAlphaType.Premul);
        try {using var canvas=new SKCanvas(result);canvas.Clear(SKColors.Transparent);Draw(canvas,source,new(0,0,pixels.Width,pixels.Height),adjustments);return result;}
        catch {result.Dispose();throw;}
    }
    // Effective source-grid appearance for future consumers (including vectorization).
    // Transparent outside the clip. Geometry mapping remains the existing PixelPlacement.
    internal static SKBitmap MaterializeEffective(ImageShape image)
    {
        var pixels=image.Pixels;
        using var reservation=RasterMemoryBudget.Reserve(checked(3*RasterMemoryBudget.PixelBytes(pixels.Width,pixels.Height)+8L*1024*1024));
        using var source=PreviewSceneRenderer.Raster(pixels);
        var result=new SKBitmap(pixels.Width,pixels.Height,SKColorType.Rgba8888,SKAlphaType.Premul);
        try
        {
            using var canvas=new SKCanvas(result);canvas.Clear(SKColors.Transparent);canvas.Scale(pixels.Width,pixels.Height);
            RasterPieceDrawing.Clip(canvas,image,null);Draw(canvas,source,new(0,0,1,1),image.Adjustments,image.VisualStyle.Opacity);return result;
        }
        catch{result.Dispose();throw;}
    }
}
