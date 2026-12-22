// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OpenDarkLivery.Candidate.Core;

public enum ImageDpiOrigin { Source, Fallback }
public enum ImageOrientation { Normal=1, MirrorHorizontal, Rotate180, MirrorVertical, Transpose, Rotate90, Transverse, Rotate270 }

/// <summary>Immutable, normalized RGBA8 pixels owned by the document, never an external file reference.</summary>
public sealed class ImagePixels
{
    public const double FallbackDpi = 96;
    public static int MaxPixelBytes => Array.MaxLength;
    internal const int LegacyPixelBytes = (int)(Persistence.ProjectPersistenceLimits.MaxFileSizeBytes / 4 * 3);
    private readonly byte[]? _rgba;
    internal CompressedRgba? Compressed { get; }
    private string? _contentKey;
    internal string ContentKey => _contentKey ??= ComputeKey();
    private string ComputeKey()
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"RGBA8-sRGB:{Width}:{Height}:{DpiX:R}:{DpiY:R}:{(int)DpiOriginX}:{(int)DpiOriginY}:{(int)SourceOrientation}:")));
        hash.AppendData(Rgba);
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    internal bool ContentEquals(ImagePixels other) => Width==other.Width && Height==other.Height &&
        DpiX==other.DpiX && DpiY==other.DpiY && DpiOriginX==other.DpiOriginX && DpiOriginY==other.DpiOriginY &&
        SourceOrientation==other.SourceOrientation &&
        (_rgba != null && other._rgba != null ? _rgba.AsSpan().SequenceEqual(other._rgba) : ContentKey == other.ContentKey);
    public int Width { get; }
    public int Height { get; }
    public double DpiX { get; }
    public double DpiY { get; }
    public ImageDpiOrigin DpiOriginX { get; }
    public ImageDpiOrigin DpiOriginY { get; }
    public ImageOrientation SourceOrientation { get; }
    public bool OrientationApplied => true;
    public bool HasAlpha { get; }
    public double WidthMm => Width * 25.4 / DpiX;
    public double HeightMm => Height * 25.4 / DpiY;
    public byte[] CopyRgba() => _rgba is { } raw ? (byte[])raw.Clone() : Compressed!.Decode(Width * Height * 4);
    // Bounded internal readers can sample without cloning the full asset.
    internal ReadOnlySpan<byte> Rgba => _rgba ?? Compressed!.Decode(Width * Height * 4);
    internal int[] LuminanceHistogram()
    {
        var rgba=Rgba;var bins=new int[256];var count=rgba.Length/4;var stride=Math.Max(1,(count+65535)/65536);
        for(var i=0;i<count;i+=stride)
        {var p=i*4;if(rgba[p+3]==0)continue;var y=(int)Math.Round(.2126*rgba[p]+.7152*rgba[p+1]+.0722*rgba[p+2]);bins[Math.Clamp(y,0,255)]++;}
        return bins;
    }
    private ImagePixels(int width,int height,byte[] rgba,double dpiX,double dpiY,ImageDpiOrigin originX,ImageDpiOrigin originY,ImageOrientation orientation,
        CompressedRgba? compressed = null)
    {
        Validate(width,height,rgba.Length,dpiX,dpiY,originX,originY,orientation);
        Width=width;Height=height;_rgba=rgba;DpiX=dpiX;DpiY=dpiY;DpiOriginX=originX;DpiOriginY=originY;SourceOrientation=orientation;
        for (var i = 3; i < rgba.Length; i += 4)
            if (rgba[i] != 255) { HasAlpha = true; break; }
        if (compressed != null)
        {
            _contentKey = ComputeKey();
            Compressed = compressed;
            _rgba = null;
        }
    }
    private static void Validate(int width,int height,int length,double dpiX,double dpiY,ImageDpiOrigin originX,ImageDpiOrigin originY,ImageOrientation orientation)
    {
        if(width<=0||height<=0||width>(MaxPixelBytes/4)/height||(long)width*height*4!=length||length>MaxPixelBytes||
            !double.IsFinite(dpiX)||dpiX<=0||!double.IsFinite(dpiY)||dpiY<=0||
            !Enum.IsDefined(originX)||!Enum.IsDefined(originY)||!Enum.IsDefined(orientation)||
            originX==ImageDpiOrigin.Fallback&&dpiX!=FallbackDpi||originY==ImageDpiOrigin.Fallback&&dpiY!=FallbackDpi)
            throw new ArgumentException("Pixels, résolution ou orientation image invalides.");
    }
    public static ImagePixels FromRgba(int width,int height,ReadOnlySpan<byte> rgba,double? dpiX=null,double? dpiY=null,ImageOrientation orientation=ImageOrientation.Normal)
    {
        var x=dpiX??FallbackDpi;var y=dpiY??FallbackDpi;
        var ox=dpiX.HasValue?ImageDpiOrigin.Source:ImageDpiOrigin.Fallback;
        var oy=dpiY.HasValue?ImageDpiOrigin.Source:ImageDpiOrigin.Fallback;
        Validate(width,height,rgba.Length,x,y,ox,oy,orientation);
        var swaps=orientation>=ImageOrientation.Transpose;var w=swaps?height:width;var h=swaps?width:height;
        var normalized=new byte[rgba.Length];
        for(var row=0;row<height;row++)for(var col=0;col<width;col++)
        {
            var (nx,ny)=orientation switch
            {
                ImageOrientation.MirrorHorizontal=>(width-1-col,row),ImageOrientation.Rotate180=>(width-1-col,height-1-row),
                ImageOrientation.MirrorVertical=>(col,height-1-row),ImageOrientation.Transpose=>(row,col),
                ImageOrientation.Rotate90=>(height-1-row,col),ImageOrientation.Transverse=>(height-1-row,width-1-col),
                ImageOrientation.Rotate270=>(row,width-1-col),_=>(col,row)
            };
            rgba.Slice((row*width+col)*4,4).CopyTo(normalized.AsSpan((ny*w+nx)*4,4));
        }
        return new(w,h,normalized,swaps?y:x,swaps?x:y,swaps?oy:ox,swaps?ox:oy,orientation);
    }
    internal static ImagePixels Restore(int width,int height,byte[] rgba,double dpiX,double dpiY,ImageDpiOrigin originX,ImageDpiOrigin originY,ImageOrientation orientation,bool applied)
    {
        if(!applied)throw new ArgumentException("Les pixels documentaires doivent déjà être orientés.");
        return new(width,height,(byte[])rgba.Clone(),dpiX,dpiY,originX,originY,orientation);
    }
    internal static ImagePixels CompressRgba(int width, int height, byte[] rgba) =>
        new(width, height, rgba, FallbackDpi, FallbackDpi, ImageDpiOrigin.Fallback, ImageDpiOrigin.Fallback, ImageOrientation.Normal,
            CompressedRgba.Encode(rgba));
    internal ImagePixels Compact() => _rgba is { } raw
        ? new(Width, Height, raw, DpiX, DpiY, DpiOriginX, DpiOriginY, SourceOrientation, CompressedRgba.Encode(raw))
        : this;
    internal static ImagePixels TakeRgba(int width, int height, byte[] ownedRgba, double dpiX, double dpiY,
        ImageDpiOrigin originX, ImageDpiOrigin originY, ImageOrientation orientation, CompressedRgba? compressed = null) =>
        new(width, height, ownedRgba, dpiX, dpiY, originX, originY, orientation, compressed);
}

/// <summary>The sole documentary raster shape. Its four corners use the standard Shape transforms/history.</summary>
internal sealed class ImageShape : ShapeBase
{
    private ImagePixels? _pixels;
    internal LinkedImageSource? Link { get; private set; }
    internal Persistence.OdlAttachment? DdsOriginal { get; set; }
    internal string? ReferencePath { get; set; }
    internal int CrewFlag { get; set; }
    internal string? SourceName { get; private set; }
    internal DocumentFormat? SourceFormat { get; private set; }
    internal string? ArtworkBlend { get; set; }
    internal bool ArtworkMaskBaked { get; set; }
    internal void SetSourceMetadata(string? name,DocumentFormat? format)
    { SourceName=name??SourceName;SourceFormat=format; }
    internal ImageSampling Sampling { get; private set; }
    internal string? LinkDiagnostic { get; private set; }
    private long _sourceLength, _sourceWrite;
    internal ImagePixels? AvailablePixels
    {
        get
        {
            if (Link is null) return _pixels;
            if (_pixels is null || ReferencePath is null) return null;
            try { var f=new System.IO.FileInfo(ReferencePath); return f.Exists && f.Length==_sourceLength && f.LastWriteTimeUtc.Ticks==_sourceWrite ? _pixels : null; }
            catch (Exception e) when(e is System.IO.IOException or UnauthorizedAccessException) { return null; }
        }
    }
    public ImagePixels Pixels => AvailablePixels ?? throw new InvalidOperationException("Image liée indisponible. Utilisez Propriétés de l'image > Retrouver le fichier….");
    internal void SetUnavailable(string reason) { _pixels=null;LinkDiagnostic=reason; }
    internal void SetLinked(LinkedImageSource source,string? path,ImagePixels? pixels)
    {
        if(pixels!=null&&(pixels.ContentKey!=source.ContentKey||path is null||pixels.Width!=source.PixelWidth||pixels.Height!=source.PixelHeight||pixels.DpiX!=source.DpiX||pixels.DpiY!=source.DpiY))
            throw new ArgumentException("La source ne correspond pas aux pixels décodés.");
        if(pixels!=null)path=ImageLinkResolver.LocalPath(path!);
        var stamp=pixels!=null?ImageLinkResolver.CurrentStamp(path!,pixels):default;
        source.Validate();Link=source;ReferencePath=path;_pixels=pixels;SourceName=System.IO.Path.GetFileName(source.Path);
        LinkDiagnostic=null;
        _sourceLength=stamp.Length;_sourceWrite=stamp.Write;
        if(pixels!=null)SourceFormat=stamp.Format;
    }
    internal void SetEmbedded(ImagePixels pixels,string? name=null,DocumentFormat? format=null)
    { _pixels=pixels;Link=null;LinkDiagnostic=null;SourceName=name??SourceName;SourceFormat=format??SourceFormat; }
    internal void SetSampling(ImageSampling mode)
    { if(!Enum.IsDefined(mode))throw new ArgumentException("Affichage image invalide.");Sampling=mode; }
    internal static ImageShape Missing(LinkedImageSource source,Guid? id=null,string? name=null)
    {
        source.Validate();var image=new ImageShape(source.PixelWidth*25.4/source.DpiX,source.PixelHeight*25.4/source.DpiY,id,name);
        image.SetLinked(source,null,null);return image;
    }
    internal RasterClip? Clip { get; private set; }
    internal RasterClip? BaseClip { get; private set; }
    internal ImageCrop? Crop { get; private set; }
    internal ImageAdjustments Adjustments { get; private set; } = ImageAdjustments.Neutral;
    // UI-only preview, excluded from history, clones and persistence.
    internal ImageAdjustments? PreviewAdjustments { get; set; }
    internal ImageAdjustments VisibleAdjustments => PreviewAdjustments ?? Adjustments;
    internal void SetAdjustments(ImageAdjustments value) { value.Validate();Adjustments=value; }
    internal void SetClip(RasterClip? clip)
    {
        var effective=RasterClip.IntersectCrop(clip,Crop);
        BaseClip=clip;Clip=effective;
    }
    internal void SetCrop(ImageCrop? crop)
    {
        crop?.Validate();var effective=RasterClip.IntersectCrop(BaseClip,crop);
        Crop=crop;Clip=effective;
    }
    private sealed record Parameters(RasterClip? BaseClip,ImageCrop? Crop,ImageAdjustments Adjustments,
        LinkedImageSource? Link,ImagePixels? Pixels,string? Path,string? Name,DocumentFormat? Format,ImageSampling Sampling,long Length,long Write,string? Diagnostic) : ShapeParameters;
    internal override ShapeParameters CaptureParameters() => new Parameters(BaseClip,Crop,Adjustments,Link,_pixels,ReferencePath,SourceName,SourceFormat,Sampling,_sourceLength,_sourceWrite,LinkDiagnostic);
    internal override void RestoreParameters(ShapeParameters? state)
    {
        var p=(Parameters)state!;BaseClip=p.BaseClip;Crop=p.Crop;Adjustments=p.Adjustments;
        Link=p.Link;_pixels=p.Pixels;ReferencePath=p.Path;SourceName=p.Name;SourceFormat=p.Format;Sampling=p.Sampling;_sourceLength=p.Length;_sourceWrite=p.Write;LinkDiagnostic=p.Diagnostic;
        Clip=RasterClip.IntersectCrop(BaseClip,Crop);PreviewAdjustments=null;
    }
    internal DocumentAffine PixelPlacement => new(Points[1].X-Points[0].X,Points[1].Y-Points[0].Y,
        Points[3].X-Points[0].X,Points[3].Y-Points[0].Y,Points[0].X,Points[0].Y);
    internal override ShapeBounds GetNativeBounds() => Clip is null ? base.GetNativeBounds() : Clip.Bounds(PixelPlacement);
    public override ShapeBounds GetWorldBounds() => Clip is null ? base.GetWorldBounds() : Clip.Bounds(AffineGeometry.EffectiveTransform(this)*PixelPlacement);
    public override List<Point> Points { get; } = new();
    public override bool IsSelected { get; set; }
    public override object? Tag { get; set; }
    // Points/PixelPlacement remain the sampling rectangle. The editable frame is
    // derived from the clip in the native, unrotated object axes, never from alpha.
    private ShapeBounds TightFrame => Clip!.Bounds(DocumentAffine.Rotation(-RotationDegrees)*PixelPlacement);
    private Point TightCenter
    {
        get { var b=TightFrame;return DocumentAffine.Rotation(RotationDegrees).Apply(new(b.CenterX,b.CenterY)); }
    }
    internal IReadOnlyList<Point> SelectionPoints
    {
        get
        {
            if(Clip is null)return Points;
            var b=TightFrame;var rotation=DocumentAffine.Rotation(RotationDegrees);
            return new[]{new Point(b.MinX,b.MinY),new Point(b.MaxX,b.MinY),new Point(b.MaxX,b.MaxY),new Point(b.MinX,b.MaxY)}
                .Select(rotation.Apply).ToArray();
        }
    }
    public override double PositionX { get=>Clip is null?base.PositionX:TightCenter.X;set=>MoveTo(value,PositionY); }
    public override double PositionY { get=>Clip is null?base.PositionY:TightCenter.Y;set=>MoveTo(PositionX,value); }
    public override double Width { get=>Clip is null?Points[0].DistanceTo(Points[1]):TightFrame.Width; set=>Resize(value,Height); }
    public override double Height { get=>Clip is null?Points[0].DistanceTo(Points[3]):TightFrame.Height; set=>Resize(Width,value); }
    public override void Rotate(double deltaDegrees)
    {
        if(Clip is null){base.Rotate(deltaDegrees);return;}
        var before=CaptureGeometrySnapshot();var center=TightCenter;
        try { base.Rotate(deltaDegrees);Translate(center.X-PositionX,center.Y-PositionY); }
        catch { RestoreGeometrySnapshot(before);throw; }
    }
    public override void Resize(double width,double height)
    {
        if(CrewFlag>0&&AvailablePixels is {} flag)
        {
            double ratio=(double)flag.Width/flag.Height;
            if(Math.Abs(width-Width)>1e-8)height=width/ratio;
            else width=height*ratio;
        }
        if(!double.IsFinite(width)||!double.IsFinite(height)||width<=0||height<=0)
            throw new ArgumentOutOfRangeException(nameof(width));
        var before=CaptureGeometrySnapshot();var rotation=RotationDegrees;
        try
        {
            if(Clip is null){base.Rotate(-rotation);base.Resize(width,height);base.Rotate(rotation);}
            else
            {
                Rotate(-rotation);var center=TightCenter;var sampling=base.GetNativeBounds();
                base.Resize(sampling.Width*width/Width,sampling.Height*height/Height);
                Translate(center.X-PositionX,center.Y-PositionY);Rotate(rotation);
            }
        }
        catch { RestoreGeometrySnapshot(before);throw; }
    }
    public ImageShape(ImagePixels pixels,Point center,Guid? id=null,string? name=null):this((pixels??throw new ArgumentNullException(nameof(pixels))).WidthMm,pixels.HeightMm,id,name)
    { _pixels=pixels;MoveTo(center.X,center.Y); }
    private ImageShape(double w,double h,Guid? id=null,string? name=null):base(ShapeType.Image,id,name)
    {
        if(!double.IsFinite(w)||!double.IsFinite(h)||w<=0||h<=0||w>GeometryConstants.MaxCoordinate*2||h>GeometryConstants.MaxCoordinate*2)
            throw new ArgumentException("Dimensions physiques image hors limites.");
        Points.AddRange(new[]{new Point(-w/2,-h/2),new Point(w/2,-h/2),new Point(w/2,h/2),new Point(-w/2,h/2)});
        CaptureInitialSizeReference(w,h);VisualStyle.FillEnabled=true;VisualStyle.Stroke.IsEnabled=false;
    }
    private ImageShape CopyImageState(ImageShape copy)
    {
        copy.RestoreParameters(CaptureParameters());
        copy.CrewFlag=CrewFlag;
        copy.DdsOriginal = DdsOriginal;
        copy.ArtworkBlend = ArtworkBlend;
        copy.ArtworkMaskBaked = ArtworkMaskBaked;
        return copy;
    }
    public override IShape Clone()=>CompleteClone(CopyImageState(new ImageShape(InitialWidth,InitialHeight)));
    internal ImageShape WithIdentity(Guid id)=>(ImageShape)CompleteClone(CopyImageState(new ImageShape(InitialWidth,InitialHeight,id,Name)));
}
