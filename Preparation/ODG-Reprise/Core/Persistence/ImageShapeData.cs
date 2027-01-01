// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OpenDarkLivery.Candidate.Core.Persistence;

public sealed class ImageShapeData
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public LinkedImageSource? Link { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int CrewFlag { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public ImageSampling Sampling { get; set; }
    internal OdlAttachment? DdsOriginal { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceName { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DocumentFormat? SourceFormat { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ArtworkBlend { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool ArtworkMaskBaked { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? RasterAssetId { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PathShapeData? Clip { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ImageCrop? Crop { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ImageAdjustments? Adjustments { get; set; }
    public ShapeData Geometry { get; set; } = new();
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int PixelWidth { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int PixelHeight { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Rgba { get; set; } = Array.Empty<byte>();
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public double DpiX { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public double DpiY { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public ImageDpiOrigin DpiOriginX { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public ImageDpiOrigin DpiOriginY { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public ImageOrientation SourceOrientation { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool OrientationApplied { get; set; }
}

internal static class ImageShapeMapper
{
    internal static ImageShapeData Write(ImageShape shape, Dictionary<string,RasterAssetData>? assets=null,
        Dictionary<string,ImagePixels>? sources=null,string? destination=null)
    {
        var geometry=new ShapeDataMapper().ToData(shape);
        // Image corners already carry the complete affine placement, including reflection.
        geometry.Points=shape.Points.Select(p=>new PointData{X=p.X,Y=p.Y}).ToList();
        geometry.InitialSizeReference=new(){Width=shape.InitialWidth,Height=shape.InitialHeight};
        if(shape.Link is not null) return new(){Geometry=geometry,Link=ImageLinkResolver.ForSave(shape,destination),Rgba=null,
            Clip=shape.BaseClip?.ToData(),Crop=shape.Crop,Adjustments=shape.Adjustments,CrewFlag=shape.CrewFlag,Sampling=shape.Sampling,DdsOriginal=shape.DdsOriginal,SourceName=shape.SourceName,SourceFormat=shape.SourceFormat,ArtworkBlend=shape.ArtworkBlend,ArtworkMaskBaked=shape.ArtworkMaskBaked};
        var p=shape.Pixels;
        if(sources!=null)
        {
            var key=p.ContentKey;
            if (sources.TryAdd(key,p)) assets?.Add(key,RasterAssetData.Write(p));
            else if(!ReferenceEquals(sources[key],p) && !sources[key].ContentEquals(p))throw new InvalidDataException("Raster resource collision.");
            return new(){Geometry=geometry,RasterAssetId=key,Rgba=null,Clip=shape.BaseClip?.ToData(),Crop=shape.Crop,
                CrewFlag=shape.CrewFlag,Sampling=shape.Sampling,DdsOriginal=shape.DdsOriginal,SourceName=shape.SourceName,SourceFormat=shape.SourceFormat,ArtworkBlend=shape.ArtworkBlend,ArtworkMaskBaked=shape.ArtworkMaskBaked,Adjustments=shape.Adjustments==ImageAdjustments.Neutral?null:shape.Adjustments};
        }
        if(shape.Clip!=null)throw new InvalidDataException("A clipped image requires shared raster persistence.");
        return new(){Geometry=geometry,PixelWidth=p.Width,PixelHeight=p.Height,Rgba=p.CopyRgba(),DpiX=p.DpiX,DpiY=p.DpiY,
            DpiOriginX=p.DpiOriginX,DpiOriginY=p.DpiOriginY,SourceOrientation=p.SourceOrientation,OrientationApplied=true,
            CrewFlag=shape.CrewFlag,Sampling=shape.Sampling,DdsOriginal=shape.DdsOriginal,SourceName=shape.SourceName,SourceFormat=shape.SourceFormat,ArtworkBlend=shape.ArtworkBlend,ArtworkMaskBaked=shape.ArtworkMaskBaked,Adjustments=shape.Adjustments==ImageAdjustments.Neutral?null:shape.Adjustments};
    }
    internal static ImageShape Read(ImageShapeData data, IReadOnlyDictionary<string,ImagePixels>? assets=null,
        Dictionary<string,ImagePixels>? inlineSources=null)
    {
        try
        {
            var g=data.Geometry;
            if(g==null||g.Type!=ShapeType.Image||g.Id is null||g.Id==Guid.Empty||g.Points==null||g.Points.Count!=4||
                g.Points.Any(p=>p==null||!double.IsFinite(p.X)||!double.IsFinite(p.Y)||Math.Abs(p.X)>GeometryConstants.MaxCoordinate||Math.Abs(p.Y)>GeometryConstants.MaxCoordinate))
                throw new ArgumentException("Placement image invalide.");
            var p=g.Points.Select(p=>new Point(p.X,p.Y)).ToArray();
            if(Math.Abs(p[0].X+p[2].X-p[1].X-p[3].X)>1e-8||Math.Abs(p[0].Y+p[2].Y-p[1].Y-p[3].Y)>1e-8)
                throw new ArgumentException("Le placement image doit rester affine.");
            if(!Enum.IsDefined(data.Sampling))throw new ArgumentException("Affichage image invalide.");
            ImagePixels? pixels=null;
            if(data.Link is { } link)
            {
                link.Validate();
                if(data.RasterAssetId!=null || data.Rgba is {Length:>0} || data.PixelWidth!=0 || data.PixelHeight!=0)
                    throw new ArgumentException("Une image liée ne doit pas incorporer de pixels.");
            }
            else
            if(data.RasterAssetId is { } key)
            {
                if(data.Rgba is {Length:>0} || data.PixelWidth!=0 || data.PixelHeight!=0 || assets==null || !assets.TryGetValue(key,out pixels!))
                    throw new ArgumentException("Invalid raster resource reference.");
            }
            else
            {
                if(data.Clip!=null)throw new ArgumentException("A clip requires a raster resource.");
                pixels=ImagePixels.Restore(data.PixelWidth,data.PixelHeight,data.Rgba ?? throw new ArgumentException("Missing inline pixels."),data.DpiX,data.DpiY,
                    data.DpiOriginX,data.DpiOriginY,data.SourceOrientation,data.OrientationApplied);
                if(inlineSources!=null)
                {
                    var inlineKey=pixels.ContentKey;
                    if(inlineSources.TryGetValue(inlineKey,out var shared))
                    {
                        if(!shared.ContentEquals(pixels))throw new ArgumentException("Raster resource collision.");
                        pixels=shared;
                    }
                    else inlineSources.Add(inlineKey,pixels);
                }
            }
            var shape=data.Link is { } reference ? ImageShape.Missing(reference,g.Id,g.Name) : new ImageShape(pixels!,new(0,0),g.Id,g.Name);
            shape.IsVisible=g.IsVisible;shape.IsLocked=g.IsLocked;
            if(data.SourceFormat is {} format&&!RasterImporter.Supports(format))throw new ArgumentException("Format de l’image source invalide.");
            shape.DdsOriginal=data.DdsOriginal;
            shape.SetSourceMetadata(data.SourceName,data.SourceFormat);
            if (data.ArtworkBlend is { Length: > 16 }) throw new ArgumentException("Identifiant de fusion invalide.");
            shape.ArtworkBlend = data.ArtworkBlend;
            shape.ArtworkMaskBaked = data.ArtworkMaskBaked;
            if(data.Link is null)shape.SetEmbedded(pixels!,data.SourceName);
            shape.CrewFlag=data.CrewFlag;
            shape.SetSampling(data.Sampling);
            shape.RestoreTransformState(new(g.RotationDegrees,g.RotationPivotMode==RotationPivotMode.Custom?new Point(g.RotationPivotX!.Value,g.RotationPivotY!.Value):null,
                g.Reflection??default,g.InitialSizeReference?.Width??shape.InitialWidth,g.InitialSizeReference?.Height??shape.InitialHeight));
            shape.Points.Clear();shape.Points.AddRange(p);VisualStyleMapper.Apply(g.VisualStyle,shape.VisualStyle);
            if(data.Clip!=null)shape.SetClip(RasterClip.FromData(data.Clip));
            if(data.Crop!=null)shape.SetCrop(data.Crop);
            if(data.Adjustments!=null)shape.SetAdjustments(data.Adjustments);
            return shape;
        }
        catch(Exception e) when(e is ArgumentException or NullReferenceException or InvalidOperationException)
        {throw new InvalidDataException("Données ImageShape invalides.",e);}
    }
}
