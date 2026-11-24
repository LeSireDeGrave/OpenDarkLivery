// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public static class GradientHandleMetrics
{
    public const double HitRadiusPixels=9;
    public const double EndpointDiameterPixels=12;
    public const double StopDiameterPixels=10;
    public static int? HitTest(GradientFill paint,Point world,double pixelsPerMillimeter)
    {
        if(!double.IsFinite(pixelsPerMillimeter) || pixelsPerMillimeter<=0)throw new ArgumentOutOfRangeException(nameof(pixelsPerMillimeter));
        int? hit=null;var distance=HitRadiusPixels/pixelsPerMillimeter;
        void Check(int handle,Point point) {var d=point.DistanceTo(world);if(d<=distance){distance=d;hit=handle;}}
        for(var i=0;i<paint.Stops.Count;i++)if(paint.Stops[i].Position is >0 and <1)Check(i,paint.World(paint.Stops[i].Position));
        Check(GradientDragSession.OriginHandle,paint.Origin);Check(GradientDragSession.EndHandle,paint.End);return hit;
    }
}

public static class ColorEditing
{
    public static bool CanEdit(IDocument document,IShape shape)=>shape is not IGroupShape and not LinkedCloneShape && !shape.IsLocked && shape.IsVisible &&
        DocumentHierarchyLocator.Find(document,shape) is { IsEffectivelyLocked:false, Layer.IsVisible:true } location && location.Ancestors.All(g=>g.IsVisible);
    public static IEnumerable<IShape> VisibleLeaves(IDocument document)=>document.Layers.Where(l=>l.IsVisible).SelectMany(l=>l.Shapes).SelectMany(Visible);
    private static IEnumerable<IShape> Visible(IShape shape)=>!shape.IsVisible?Array.Empty<IShape>():shape is IGroupShape g?g.Children.SelectMany(Visible):new[]{shape};
    public static bool ApplySample(IDocument document,IEnumerable<IShape> selection,VectorColor color,bool strokeTarget)
    {
        var shapes=selection.Where(s=>CanEdit(document,s) && (strokeTarget || (s is VectorMasterShape master ? master.Geometry.IsClosed : s is not ILineShape && ShapeTopologyInspector.GetTopology(s)!=ShapeTopology.Open))).ToArray();
        var before=ShapeStateCapture.CaptureMany(shapes);
        foreach(var shape in shapes)
        {
            if(strokeTarget) {shape.VisualStyle.Stroke.Color=color;shape.VisualStyle.Stroke.IsEnabled=true;}
            else if(shape.VisualStyle.StainedGlass is { } glass) {if(glass.ActiveRegionId is { } id)shape.VisualStyle.StainedGlass=glass.Paint(id,color);}
            else {shape.VisualStyle.FillColor=color;shape.VisualStyle.FillEnabled=true;shape.VisualStyle.FillGradient=null;}
        }
        var after=ShapeStateCapture.CaptureMany(shapes);if(ShapeStateCapture.Equivalent(before,after))return false;
        document.History.Record(ShapeStateCapture.Command("Pipette",before,after,document.NotifyModified));document.NotifyModified();return true;
    }
}

/// <summary>A drag always evaluates from its initial immutable paint, never from
/// the preceding preview. Preview touches only paint; commit owns dirty/history.</summary>
public sealed class GradientDragSession
{
    public const int OriginHandle=-1, EndHandle=-2;
    private readonly IShape _shape;
    private readonly GradientFill _initial;
    private readonly int _handle;
    private bool _finished;
    public GradientDragSession(IShape shape,int handle)
    {
        _shape=shape;_initial=shape.VisualStyle.FillGradient??throw new ArgumentException("Aucun dégradé.");
        if(handle<EndHandle || handle>=_initial.Stops.Count)throw new ArgumentOutOfRangeException(nameof(handle));_handle=handle;
    }
    public void Move(Point point)
    {
        if(_finished)return;
        if(_handle>=0)
        {
            var stops=_initial.Stops.ToArray();stops[_handle]=stops[_handle] with {Position=Math.Clamp(_initial.Parameter(point),0,1)};
            _shape.VisualStyle.FillGradient=_initial.WithStops(stops);return;
        }
        var origin=_handle==OriginHandle?point:_initial.Origin;var end=_handle==EndHandle?point:_initial.End;
        if(_handle==OriginHandle && _initial.Kind==FillKind.RadialGradient)
        {
            var dx=point.X-_initial.Origin.X;var dy=point.Y-_initial.Origin.Y;
            _shape.VisualStyle.FillGradient=_initial.Transform(p=>new(p.X+dx,p.Y+dy));return;
        }
        if(origin.DistanceTo(end)<.000001)return;
        var oldX=_initial.End.X-_initial.Origin.X;var oldY=_initial.End.Y-_initial.Origin.Y;
        var x=end.X-origin.X;var y=end.Y-origin.Y;var length=oldX*oldX+oldY*oldY;
        var a=(x*oldX+y*oldY)/length;var b=(y*oldX-x*oldY)/length;
        var vx=_initial.Cross.X-_initial.Origin.X;var vy=_initial.Cross.Y-_initial.Origin.Y;
        _shape.VisualStyle.FillGradient=_initial.WithFrame(origin,end,new(origin.X+a*vx-b*vy,origin.Y+b*vx+a*vy));
    }
    public void Cancel() { if(_finished)return;_shape.VisualStyle.FillGradient=_initial;_finished=true; }
    public bool Commit(IDocument document)
    {
        if(_finished)return false;
        if(!ColorEditing.CanEdit(document,_shape)) {Cancel();return false;}
        _finished=true;var result=_shape.VisualStyle.FillGradient!;if(_initial.Equals(result))return false;
        document.History.Record(new UndoableAction("Modifier le dégradé",
            ()=> { _shape.VisualStyle.FillGradient=_initial;document.NotifyModified(); },
            ()=> { _shape.VisualStyle.FillGradient=result;document.NotifyModified(); }));
        document.NotifyModified();return true;
    }
}
