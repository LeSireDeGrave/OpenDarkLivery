// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public sealed partial class ShapeSnapService
{
    // Immutable source projections for a common translation. Source metadata
    // never participates in axis priority; target metadata remains unchanged.
    internal sealed class TranslationSources
    {
        private readonly double[] _x,_y;
        private readonly ShapeBounds _initial;
        internal TranslationSources(IEnumerable<SnapAnchor> anchors,ShapeBounds initial)
        {
            using var timing=InteractionPerformance.Measure("Snap.SourceAxes.Build");
            var values=anchors.ToArray();_initial=initial;
            _x=values.Select(a=>a.Position.X).Distinct().OrderBy(v=>v).ToArray();
            _y=values.Select(a=>a.Position.Y).Distinct().OrderBy(v=>v).ToArray();
        }
        internal SourceAxis X(ShapeBounds candidate)=>new(_x,candidate.MinX,candidate.CenterX,candidate.MaxX,_initial.MinX,true);
        internal SourceAxis Y(ShapeBounds candidate)=>new(_y,candidate.MinY,candidate.CenterY,candidate.MaxY,_initial.MinY,true);
        internal ShapeBounds ProjectedBounds(ShapeBounds candidate)
        {
            var x=X(candidate);var y=Y(candidate);
            return new(Math.Min(candidate.MinX,x.Count>0?x.At(0):candidate.MinX),Math.Min(candidate.MinY,y.Count>0?y.At(0):candidate.MinY),
                Math.Max(candidate.MaxX,x.Count>0?x.At(x.Count-1):candidate.MaxX),Math.Max(candidate.MaxY,y.Count>0?y.At(y.Count-1):candidate.MaxY));
        }
    }

    internal readonly struct SourceAxis(double[] coordinates,double minimum,double center,double maximum,double initial=0,bool translated=false)
    {
        internal int Count=>coordinates.Length;
        internal double Minimum=>minimum;
        internal double Center=>center;
        internal double Maximum=>maximum;
        // Keep the exact arithmetic of DenseDragCandidateAnchors, including
        // rounding at large origins. Addition is not reassociated into a delta.
        internal double At(int index)=>translated?coordinates[index]+minimum-initial:coordinates[index];
    }

    internal ShapeSnapResult CalculateTranslation(ShapeBounds candidate,IEnumerable<ShapeBounds> targets,
        IEnumerable<WorkspaceGuide> guides,double tolerance,ShapeSnapOptions options,TranslationSources sources,IEnumerable<SnapAnchor> anchors)
    {
        using var timing=InteractionPerformance.Measure("ShapeSnapService.Calculate");
        ValidateAxisInput(targets,guides,tolerance);
        if(!options.Enabled)return ShapeSnapResult.None;
        InteractionPerformance.Count("Snap.SourceAxes.Reused");
        return CalculateAxes(targets,guides,tolerance,options,sources.X(candidate),sources.Y(candidate),anchors);
    }
}
