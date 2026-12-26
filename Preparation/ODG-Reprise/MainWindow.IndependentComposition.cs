// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    // Independent source-over layers can use the retained canvas. An adjustment,
    // clip, backdrop blend or linked effect still needs the complete scene.
    private bool CanDrawIndependentLayers(Document doc,LiveryProject project)
    {
        if (_fillDraft!=null || _inlineEditedText!=null || _layerOpacityPreview!=null || _rasterGesture!=null ||
            project.FolderCompositions?.Any(f=>f.Effect.Active)==true ||
            project.LayerSettings?.Any(s=>s.Composition?.Active==true || s.Raster is {Blend:not RasterBlend.Normal} || s.Opacity!=1)==true ||
            doc.Layers.OfType<Layer>().Any(l=>l.Fill is {Kind:not ArtworkKind.Solid})) return false;
        var effects=project.ObjectGraphics;
        foreach(var layer in doc.Layers)
        foreach(var root in layer.Shapes)
        foreach(var shape in GroupHierarchy.Nodes(root))
        {
            if(shape is ImageShape image && (image.Clip!=null || image.ArtworkBlend is not (null or "norm" or "pass")))return false;
            if(shape is LinkedCloneShape clone && effects?.ContainsKey(clone.SourceId)==true)return false;
            if(effects==null || !effects.TryGetValue(shape.Id,out var stack))continue;
            if(shape!=root || stack.Content!=100 || stack.Adjustment || stack.Items is not
                [{Kind:GraphicKind.Perspective,ObjectFrame:true,Opacity:100,Enabled:true}])return false;
        }
        return true;
    }

    // Project the existing shape visual in document coordinates. Using the same
    // homography as texture composition keeps the four handles in the same frame.
    private Control PerspectiveVisual(Document doc,IShape shape,GraphicOperation op)
    {
        var page=doc.PageBounds;
        var project=doc.Livery!;
        var bounds=shape.GetWorldBounds();
        var painted=shape;
        if(shape.VisualStyle.Pattern!=null && shape is not IGroupShape)
        {
            painted=shape.Clone();
            RasterExportScene.PlaceDetachedShape(painted,AffineGeometry.EffectiveTransform(shape));
        }
        var source=CreateShapeControl(painted,null,IsArtworkNodeVisible);
        if(source!=null && painted!=shape)
        {
            source.Tag=shape;
            source.UseLayoutRounding=false;
        }
        var frame=GraphicRendering.PixelFrame(bounds,page,project.Width,project.Height);
        var m=GraphicRendering.PerspectiveMatrix(op.Grid??new int[18],1,frame);
        var projection=new Matrix(m.ScaleX,m.SkewY,m.Persp0,m.SkewX,m.ScaleY,m.Persp1,m.TransX,m.TransY,m.Persp2);
        var sx=project.Width/page.Width;var sy=project.Height/page.Height;
        var transform=Matrix.CreateScale(sx,sy)*projection*Matrix.CreateScale(1/sx,1/sy);
        var visual=new ProjectedCanvas{Tag=shape,IsHitTestVisible=false,UseLayoutRounding=false,
            Width=bounds.Width,Height=bounds.Height,
            RenderTransformOrigin=new RelativePoint(0,0,RelativeUnit.Absolute),RenderTransform=new MatrixTransform(transform)};
        Canvas.SetLeft(visual,bounds.MinX);Canvas.SetTop(visual,bounds.MinY);
        // The page can cross the homography's horizon even when the object
        // is entirely in front of it. Keep the pre-projection clip local to
        // the ink so the compositor can cull it safely at any zoom.
        var pageRect=new Avalonia.Rect(page.MinX,page.MinY,page.Width,page.Height);
        var extent=new Avalonia.Rect(bounds.MinX,bounds.MinY,bounds.Width,bounds.Height);
        if(source!=null && GroupVisualBounds.MeasureVisual(source) is {} ink)
            extent=extent.Union(ink);
        var clip=extent.Inflate(Math.Max(1/sx,1/sy)).Intersect(pageRect);
        var local=new Canvas{UseLayoutRounding=false,Width=page.Width,Height=page.Height,
            Clip=new RectangleGeometry(clip)};
        Canvas.SetLeft(local,-bounds.MinX);Canvas.SetTop(local,-bounds.MinY);
        if(source!=null)local.Children.Add(source);
        visual.Children.Add(local);
        return visual;
    }

    private sealed class ProjectedCanvas : Canvas { }
}
