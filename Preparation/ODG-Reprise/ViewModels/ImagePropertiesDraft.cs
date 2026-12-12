// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

/// <summary>Detached settings. No live document changes until the caller commits.</summary>
internal enum ImageSizeMode { FitPage, Original, Custom, FitUvAtlas }

internal sealed class ImagePropertiesDraft
{
    private readonly ImageShape _initial;
    private readonly DocumentAffine _world;
    private readonly double _scaleX,_scaleY;
    internal ShapeBounds? Page { get; }
    internal (int Width, int Height)? Atlas { get; }
    internal bool FitsUvAtlas => SizeMode == ImageSizeMode.FitUvAtlas;
    internal bool AtlasAspectMismatch => FitsUvAtlas && Atlas is { } atlas &&
        (long)PixelWidth * atlas.Height != (long)PixelHeight * atlas.Width;
    internal bool Importing { get; }
    internal Point? DropCenter { get; }
    internal ImageSizeMode SizeMode { get; private set; }=ImageSizeMode.Custom;
    private bool _centerOnPage;
    internal ImagePropertiesDraft(ImageShape image,ShapeBounds? page,bool importing,Point? dropCenter=null,
        (int Width, int Height)? atlas=null):this(image)
    {
        Page=page;Importing=importing;DropCenter=dropCenter;
        if (importing && page != null && atlas is { Width: > 0, Height: > 0 }) Atlas = atlas;
        if(importing)ChooseSize(dropCenter is null?ImageSizeMode.FitPage:ImageSizeMode.Original);
    }
    internal void ChooseSize(ImageSizeMode mode)
    {
        if (mode == ImageSizeMode.FitUvAtlas && (Atlas == null || Page == null))
            throw new InvalidOperationException("Aucun atlas UV n’est disponible pour ce document.");
        SizeMode=mode;
        if(mode==ImageSizeMode.Custom)return;
        if (FitsUvAtlas && Atlas is { } atlas && Page is { } uvPage)
        {
            // Fit in native texture pixels, then map onto the document used for export.
            // Source PPP affects physical placement in classic mode only.
            var scale = Math.Min((double)atlas.Width / PixelWidth, (double)atlas.Height / PixelHeight);
            Width = uvPage.Width * (PixelWidth * scale / atlas.Width);
            Height = uvPage.Height * (PixelHeight * scale / atlas.Height);
            _ratio = Height / Width;
            Linked = false;
            LockAspect = true;
            return;
        }
        var pixels=Image.AvailablePixels;var link=Image.Link;
        Width=PixelWidth*_pixelFractionX*25.4/(pixels?.DpiX??link?.DpiX??ImagePixels.FallbackDpi);
        Height=PixelHeight*_pixelFractionY*25.4/(pixels?.DpiY??link?.DpiY??ImagePixels.FallbackDpi);
        _ratio=Height/Width;LockAspect=true;
        _centerOnPage=Importing&&DropCenter is null || mode==ImageSizeMode.FitPage&&DropCenter is null;
        if(mode==ImageSizeMode.FitPage&&Page is {} page)
        {
            // Five percent on each side, never enlarge a small source.
            var frame=(ImageShape)_initial.Clone();frame.DocumentTransform=_world;
            frame.Resize(Width/_scaleX,Height/_scaleY);var bounds=frame.GetWorldBounds();
            var k=Math.Min(1,Math.Min(page.Width*.9/bounds.Width,page.Height*.9/bounds.Height));Width*=k;Height*=k;
        }
    }
    internal void ApplyGeometry(ImageShape target)
    {
        var width=Width/_scaleX;var height=Height/_scaleY;
        if(Math.Abs(target.Width-width)>1e-12||Math.Abs(target.Height-height)>1e-12)target.Resize(width,height);
        if (FitsUvAtlas && Page is { } page)
        {
            var bounds = target.GetWorldBounds();
            AffineGeometry.ApplyWorld(new[] { target }, DocumentAffine.Translation(page.MinX - bounds.MinX, page.MinY - bounds.MinY));
            return;
        }
        Point? center=Importing&&DropCenter is {} drop?drop:_centerOnPage&&Page is {} p?new Point(p.CenterX,p.CenterY):null;
        if(center is {} c)
        {
            var b=target.GetWorldBounds();AffineGeometry.ApplyWorld(new[]{target},DocumentAffine.Translation(c.X-b.CenterX,c.Y-b.CenterY));
        }
    }
    internal ImageShape PreviewShape()
    {
        var shape=(ImageShape)Image.Clone();
        // Clone has no parent: preserve the original effective transform for the preview.
        shape.DocumentTransform=_world;
        ApplyGeometry(shape);return shape;
    }
    internal string PlacementDescription
    {
        get {var b=PreviewShape().GetWorldBounds();return $"Centre documentaire : X {b.CenterX:0.##} ; Y {b.CenterY:0.##} mm\nTaille sur la page : {Width:0.##} × {Height:0.##} mm";}
    }
    internal bool LargeForPage=>Page is {} p&&(Width>p.Width||Height>p.Height||_initial.Width*_scaleX>p.Width||_initial.Height*_scaleY>p.Height);
    internal ImageShape Image { get; private set; }
    internal double Width { get; private set; }
    internal double Height { get; private set; }
    private bool _lockAspect=true;
    private double _ratio;
    internal bool LockAspect
    {
        get=>_lockAspect;
        set {if(value&&!_lockAspect)_ratio=Height/Width;_lockAspect=value;}
    }
    internal bool Linked { get; set; }
    internal ImageSampling Sampling { get; set; }
    internal bool NeverAsk { get; set; }
    private double _pixelFractionX,_pixelFractionY;
    internal ImagePropertiesDraft(ImageShape image)
    {
        var world=AffineGeometry.EffectiveTransform(image);_world=world;
        double Scale(Point a,Point b)
        {
            var x=b.X-a.X;var y=b.Y-a.Y;var wx=world.A*x+world.C*y;var wy=world.B*x+world.D*y;
            return Math.Sqrt(wx*wx+wy*wy)/Math.Sqrt(x*x+y*y);
        }
        _scaleX=Scale(image.Points[0],image.Points[1]);_scaleY=Scale(image.Points[0],image.Points[3]);
        _initial=(ImageShape)image.Clone();_initial.Name=image.Name;Image=(ImageShape)image.Clone();Reset();
    }
    internal int PixelWidth=>Image.AvailablePixels?.Width??Image.Link?.PixelWidth??0;
    internal int PixelHeight=>Image.AvailablePixels?.Height??Image.Link?.PixelHeight??0;
    internal double DpiX=>PixelWidth*_pixelFractionX*25.4/Width;
    internal double DpiY=>PixelHeight*_pixelFractionY*25.4/Height;
    internal void Reset()
    {
        Image=(ImageShape)_initial.Clone();Image.Name=_initial.Name;Width=Image.Width*_scaleX;Height=Image.Height*_scaleY;
        _ratio=Height/Width;
        _pixelFractionX=Image.Width/Image.Points[0].DistanceTo(Image.Points[1]);
        _pixelFractionY=Image.Height/Image.Points[0].DistanceTo(Image.Points[3]);
        Linked=Image.Link!=null;Sampling=Image.Sampling;LockAspect=true;NeverAsk=false;
        SizeMode=ImageSizeMode.Custom;_centerOnPage=false;
        if(Importing)ChooseSize(DropCenter is null?ImageSizeMode.FitPage:ImageSizeMode.Original);
    }
    internal void SetWidth(double value) { SizeMode=ImageSizeMode.Custom;Width=value;if(LockAspect)Height=value*_ratio; }
    internal void SetHeight(double value) { SizeMode=ImageSizeMode.Custom;Height=value;if(LockAspect)Width=value/_ratio; }
    internal void SetDpi(double value) { SetWidth(PixelWidth*_pixelFractionX*25.4/value); }
    internal string? Error
    {
        get
        {
            if(!double.IsFinite(Width)||!double.IsFinite(Height)||Width<=0||Height<=0||Width>GeometryConstants.MaxCoordinate||Height>GeometryConstants.MaxCoordinate)
                return "Indiquez des dimensions positives dans les limites du document.";
            if(Linked && Image.ReferencePath is null && Image.Link is null)
                return "Retrouvez d'abord le fichier local pour créer un lien.";
            if(!Linked && Image.AvailablePixels is null)
                return "Retrouvez le fichier avant de l'incorporer au document.";
            if(Linked&&Image.AvailablePixels is {} pixels&&Image.ReferencePath is {} path)
            {
                try{ImageLinkResolver.CurrentStamp(ImageLinkResolver.LocalPath(path),pixels);}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException)
                {return e.Message+" Utilisez Retrouver le fichier….";}
            }
            return null;
        }
    }
    internal void Associate(string path,ImagePixels pixels)
    {
        var full=ImageLinkResolver.LocalPath(path);
        Image.SetLinked(LinkedImageSource.Create(full,pixels),full,pixels);
        if (FitsUvAtlas) ChooseSize(ImageSizeMode.FitUvAtlas);
    }
    internal void ApplyTo(ImageShape target)
    {
        if(Error is {} error)throw new InvalidOperationException(error);
        var pixels=Image.AvailablePixels;
        if(Linked)
        {
            var link=pixels!=null && Image.ReferencePath!=null?LinkedImageSource.Create(Image.ReferencePath,pixels):Image.Link!;
            target.SetLinked(link,Image.ReferencePath,pixels);
        }
        else {target.SetEmbedded(pixels!,Image.SourceName,Image.SourceFormat);target.ReferencePath=Image.ReferencePath;}
        target.SetSampling(Sampling);
        ApplyGeometry(target);
    }
    internal string SourceDescription
    {
        get
        {
            var p=Image.AvailablePixels;var link=Image.Link;
            string Dpi(double value,ImageDpiOrigin origin)=>origin==ImageDpiOrigin.Source?$"{value:0.##}":"non déclarés (repli 96)";
            var dpi=p is null?$"PPP enregistrés : {link?.DpiX:0.##} × {link?.DpiY:0.##}" : $"PPP source X : {Dpi(p.DpiX,p.DpiOriginX)} ; Y : {Dpi(p.DpiY,p.DpiOriginY)}";
            return $"{Image.SourceName??Image.Name}\n{Image.SourceFormat?.ToString().ToUpperInvariant()??"Format source non enregistré"} — {PixelWidth} × {PixelHeight} pixels\n{dpi}\nPixels décodés : {(long)PixelWidth*PixelHeight*4/1048576d:0.###} Mio (hors travail temporaire).";
        }
    }
}
