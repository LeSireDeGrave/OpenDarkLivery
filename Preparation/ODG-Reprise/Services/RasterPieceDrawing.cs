// SPDX-License-Identifier: GPL-3.0-or-later
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal static class RasterPieceDrawing
{
    // Caller owns the canvas save/restore, placement, opacity and source bitmap.
    internal static void Clip(SKCanvas canvas, ImageShape image, RasterPaintRegion? region)
    {
        using var path=region!=null ? region.PathData==null?null:SKPath.ParseSvgPathData(region.PathData) : image.Clip?.BuildPath();
        if(path==null)return;
        if(region!=null)path.FillType=region.EvenOdd?SKPathFillType.EvenOdd:SKPathFillType.Winding;
        canvas.ClipPath(path,SKClipOperation.Intersect,true);
    }
}
