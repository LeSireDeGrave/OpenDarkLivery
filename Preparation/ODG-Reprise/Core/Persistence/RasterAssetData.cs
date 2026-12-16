// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;

namespace OpenDarkLivery.Candidate.Core.Persistence;

public sealed class RasterAssetData
{
    public int PixelWidth { get; set; }
    public int PixelHeight { get; set; }
    public byte[] Rgba { get; set; }=Array.Empty<byte>();
    public double DpiX { get; set; }
    public double DpiY { get; set; }
    public ImageDpiOrigin DpiOriginX { get; set; }
    public ImageDpiOrigin DpiOriginY { get; set; }
    public ImageOrientation SourceOrientation { get; set; }
    internal static RasterAssetData Write(ImagePixels p) => new(){PixelWidth=p.Width,PixelHeight=p.Height,Rgba=p.CopyRgba(),
        DpiX=p.DpiX,DpiY=p.DpiY,DpiOriginX=p.DpiOriginX,DpiOriginY=p.DpiOriginY,SourceOrientation=p.SourceOrientation};
    internal ImagePixels Read() => ImagePixels.Restore(PixelWidth,PixelHeight,Rgba,DpiX,DpiY,DpiOriginX,DpiOriginY,SourceOrientation,true);
    internal static Dictionary<string,ImagePixels> ReadTable(DocumentData document, bool shareVerifiedPixels = false)
    {
        var result=new Dictionary<string,ImagePixels>(StringComparer.Ordinal);
        if(document.RasterAssets is null)return result;
        if(document.FormatVersion<DocumentData.SharedRasterFormatVersion || document.RasterAssets.Count>ProjectPersistenceLimits.MaxTotalShapes)
            throw new InvalidDataException("Invalid raster resource table.");
        long total=0;
        foreach(var (key,value) in document.RasterAssets)
        {
            if(value is null || value.Rgba is null || key.Length!=64)throw new InvalidDataException("Invalid raster resource.");
            if(value.Rgba.Length>RasterMemoryBudget.MaxAssetBytes)throw new InvalidDataException("Raster resource exceeds the Base64 writer capacity.");
            total=checked(total+value.Rgba.LongLength);
            if(total>RasterMemoryBudget.MaxProjectBytes/4*3)throw new InvalidDataException("Raster resources exceed the serializer's technical capacity.");
            ImagePixels pixels;
            try{pixels=value.Read();}catch(ArgumentException e){throw new InvalidDataException("Invalid raster pixels.",e);}
            if(pixels.ContentKey!=key)throw new InvalidDataException("Raster resource fingerprint mismatch.");
            result.Add(key,shareVerifiedPixels ? OdlGraphMapper.ShareVerifiedPixels(pixels) : pixels);
        }
        return result;
    }
}
