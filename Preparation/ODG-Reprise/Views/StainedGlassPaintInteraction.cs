// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Transient preview. Only an explicit canvas press may publish paint.</summary>
internal sealed class StainedGlassPaintInteraction
{
    public VectorColor Color { get; set; }=new(255,0,0);
    public Guid? HoveredRegionId { get; set; }
    public bool Move(StainedGlassFill fill,Point point)
    {
        var id=fill.HitTest(point)?.Id;
        if(id==HoveredRegionId)return false;
        HoveredRegionId=id;return true;
    }
    public bool Press(IDocument document,IShape shape,Point point)
    {
        if(shape.VisualStyle is not {FillEnabled:true,StainedGlass:{ } fill} || fill.HitTest(point) is not { } region)return false;
        return StainedGlassEditing.Apply(document,shape,fill.Paint(region.Id,Color),"Colorier une région — Vitrail");
    }
}
