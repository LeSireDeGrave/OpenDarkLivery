// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>One raster target, detached gestures, one global preview and one cut transaction.</summary>
internal sealed class RasterCutSession
{
    private readonly List<PathShape> _gestures=new();
    internal ImageShape Target { get; }
    internal SmartCutSession Transaction { get; }
    internal SmartCutPlan? Preview { get; private set; }
    internal IReadOnlyList<PathShape> Gestures => _gestures.AsReadOnly();
    internal RasterCutSession(IDocument document,ImageShape target,PathShape first,IReadOnlyList<IShape> selection)
    {
        Target=target;
        // The existing transaction's private blade supplies provenance only.
        // Closed/free gestures are partition boundaries, never documentary blades.
        Transaction=new(document,new[]{target},new PathShape(first.Points,false),selection);
    }
    internal bool IsCurrent()=>Transaction.IsCurrent();
    internal void Append(PathShape gesture)
    {
        if(!IsCurrent())throw new SmartCutRefusal("SmartCut.Stale");
        var copy=(PathShape)gesture.Clone();
        var candidate=Calculate(_gestures.Append(copy).ToArray());
        // Reject redundant/non-separating strokes without losing accepted gestures.
        if(Preview!=null&&candidate.Pieces.Length<=Preview.Pieces.Length)throw new SmartCutRefusal("SmartCut.NoEffect");
        _gestures.Add(copy);Preview=candidate;
    }
    internal void RemoveLast()
    {
        if(!IsCurrent())throw new SmartCutRefusal("SmartCut.Stale");
        if(_gestures.Count==0)return;
        var remaining=_gestures.Take(_gestures.Count-1).ToArray();
        var next=remaining.Length==0?null:Calculate(remaining);
        _gestures.RemoveAt(_gestures.Count-1);Preview=next;
    }
    private SmartCutPlan Calculate(IReadOnlyList<PathShape> gestures)
    {
        try{return RasterSmartCut.CalculateGestures(Transaction,Transaction.Sources.Single(s=>ReferenceEquals(s.Original,Target)),gestures);}
        catch(SmartCutRefusal){throw;}
        catch(Exception e)when(e is ArgumentException or InvalidOperationException or NotSupportedException or BooleanGeometryException)
        {throw new SmartCutRefusal("SmartCut.Ambiguous");}
    }
}
