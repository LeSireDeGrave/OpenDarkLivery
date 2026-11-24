// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private PathInsertionSnap ResolvePathInsertion(System.Guid segmentId,Point pointer)
    {
        var path=_pathNodeEditing!.Path;
        return PathInsertionSnap.Resolve(path,path.Segments.First(s=>s.Id==segmentId),pointer,
            CanvasViewport.ViewportState.EffectivePixelsPerMillimeter,_isSnapEnabled,PathEditOwner(path).Id);
    }

    private PathNode InsertPathNodeAtPointer(System.Guid segmentId,Point pointer)
    {
        var candidate=ResolvePathInsertion(segmentId,pointer);
        ClearPathInsertionPreview();
        if (_compositePathEditing != null)
        {
            var path=_pathNodeEditing!.Path;
            var carrier=path is CompoundPathShape compound?compound.Contours.Single(c=>c.Segments.Any(s=>s.Id==segmentId)):path;
            var contour=StainedGlassPath.FromPath(carrier);
            var segment=contour.Segments.Single(s=>s.Id==segmentId);
            var parameter=candidate.Reference.HasValue ? .5 : StainedGlassAttachments.ParameterAt(contour,segment,
                AffineGeometry.ToNative(_pathNodeEditing.Path,pointer));
            var node=_compositePathEditing.InsertNode(segmentId,parameter);
            _pathNodeEditing.Select(node.Id,false);return node;
        }
        return candidate.Reference.HasValue ? _pathNodeEditing!.InsertNode(segmentId,.5)
            : _pathNodeEditing!.InsertNode(segmentId,pointer);
    }

    private void ClearPathInsertionPreview()
    {
        _pathInsertionPreviewPoint=null;
        CanvasViewport.SetPathInsertionMidpoint(null);
    }
}
