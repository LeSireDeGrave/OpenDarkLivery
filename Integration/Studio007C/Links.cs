// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
namespace OpenDarkLivery.Candidate.Core;
public sealed partial class Document
{
    internal ProjectionRecipe[] Links007B {get;set;}=[];
    internal ProjectionRecipe[]? CaptureLinks()
    {
        if(Links007B.Length==0 || Livery?.Game!="studio3d")return null;
        var roots=Layers.SelectMany(l=>l.Shapes).ToDictionary(s=>s.Id);
        var links=Links007B.Where(r=>r.Document==OdlId && roots.ContainsKey(r.Cache) && roots.ContainsKey(r.Source))
            .Select(r=>r with { Limits=r.Limits?.Prune(roots.Keys.ToHashSet()) }).ToArray();
        if(links.Length==0)return null;
        if(links.Select(r=>r.Id).Distinct().Count()!=links.Length ||
           links.Select(r=>r.Cache).Distinct().Count()!=links.Length ||
           links.Any(r=>r.Version!=1 || r.Id==Guid.Empty || r.Vehicle!=Livery.Vehicle ||
                r.Mesh!=Livery.Model?.Sha256 || r.Guard!=Livery.ProtectedLayer ||
                r.Channel!="TEXCOORD_0" || !roots.ContainsKey(r.Source) || roots[r.Cache] is not ImageShape ||
                links.Any(other=>other.Cache==r.Source) || r.Limits?.Invalid(links)==true || r.Width is <.02 or >4 || Math.Abs(r.Angle)>360 ||
                r.Hit.Point.Length!=3 || r.Hit.Direction.Length!=3 || r.Hit.Uv.Length!=2 ||
                r.Hit.Uv.Any(v=>v<0 || v>=1) || r.Distance!=8))
            throw new InvalidDataException("Projection incomplète. Restaurez le graphisme source ou retirez sa projection.");
        return links;
    }
}
