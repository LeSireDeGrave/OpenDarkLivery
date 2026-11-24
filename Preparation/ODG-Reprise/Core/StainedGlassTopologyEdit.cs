// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Remap glass references as part of the same model mutation as a split/merge.</summary>
internal sealed class StainedGlassTopologyEdit : IDisposable
{
    private readonly ITypedPathShape _path;
    private readonly IShapeStateSnapshot _before;
    private readonly StainedGlassFill _fill;
    private bool _completed;

    private StainedGlassTopologyEdit(ITypedPathShape path)
    {
        _path=path;_before=ShapeStateCapture.Capture(path);
        try
        {
            // A newly converted primitive has new node/segment GUIDs even when
            // its geometry is identical. Bind them before applying a topology edit.
            StainedGlassEditing.RefreshOutline(path,synchronizeIdentities:true);
            _fill=path.VisualStyle.StainedGlass!;
        }
        catch{_before.Restore();throw;}
    }
    internal static StainedGlassTopologyEdit? Begin(ITypedPathShape path)=>
        path.VisualStyle.StainedGlass==null?null:new(path);

    internal void Split(Guid oldSegmentId,Guid rightSegmentId,double split)
    {
        Complete(_fill.Attachments.Select(a=>a.SegmentId!=oldSegmentId?a:
            a.Parameter<=split?a with {Parameter=a.Parameter/split}:
            a with {SegmentId=rightSegmentId,Parameter=(a.Parameter-split)/(1-split)}).ToArray());
    }

    internal void Remove(Guid nodeId)
    {
        var contour=_fill.Outline.Single(c=>c.Nodes.Any(n=>n.Id==nodeId));
        var incoming=contour.Segments.Single(s=>s.End==nodeId);
        var outgoing=contour.Segments.Single(s=>s.Start==nodeId);
        var next=ContourGeometry.Contours(_path).Single(c=>c.Nodes.Any(n=>n.Id==incoming.Start));
        var target=StainedGlassPath.FromPath(next,contour.Id);
        var merged=target.Segments.Single(s=>s.Start==incoming.Start&&s.End==outgoing.End);
        Complete(_fill.Attachments.Select(a=>
        {
            if(a.SegmentId!=incoming.Id&&a.SegmentId!=outgoing.Id)return a;
            var old=a.SegmentId==incoming.Id?incoming:outgoing;
            var point=StainedGlassAttachments.At(contour,old,a.Parameter);
            // The deletion engine may approximate the joined curve. Project only
            // onto that explicitly reconstructed logical segment, never another edge.
            return a with {SegmentId=merged.Id,Parameter=StainedGlassAttachments.ParameterAt(target,merged,point)};
        }).ToArray());
    }

    private void Complete(StainedGlassAttachment[] attachments)
    {
        var outline=ContourGeometry.Contours(_path).Select((c,i)=>StainedGlassPath.FromPath(c,_fill.Outline[i].Id)).ToArray();
        var remapped=new StainedGlassFill(outline,_fill.Boundaries,_fill.Regions,_fill.ExpectedRegions,_fill.ActiveRegionId,
            _fill.OpenEndpoints,attachments,_fill.RegionMemory);
        var attached=StainedGlassAttachments.Reattach(remapped,outline);
        _path.VisualStyle.StainedGlass=StainedGlassGeometry.Calculate(_path,attached.Boundaries,_fill,attached.Attachments);
        _completed=true;
    }
    public void Dispose(){if(!_completed)_before.Restore();}
}
