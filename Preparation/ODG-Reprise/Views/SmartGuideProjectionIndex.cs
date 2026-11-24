// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;

namespace OpenDarkLivery.Candidate.Views;

// Support-function query on a counterclockwise convex hull. Every direction uses
// two binary searches instead of projecting every hull point for every guide.
internal sealed class SmartGuideProjectionIndex
{
    private readonly (double Angle, Point Vertex)[] _normals;
    internal SmartGuideProjectionIndex(Point[] hull)
    {
        _normals = hull.Select((point,index) =>
        {
            var next = hull[(index+1)%hull.Length];
            return (Angle: Math.Atan2(point.X-next.X,next.Y-point.Y),Vertex: point);
        }).OrderBy(item => item.Angle).ToArray();
    }
    private Point Support(double x, double y)
    {
        if (_normals.Length == 0) return default;
        var angle = Math.Atan2(y,x);
        var low = 0; var high = _normals.Length;
        while (low < high)
        {
            var middle = low+(high-low)/2;
            if (_normals[middle].Angle < angle) low = middle+1; else high = middle;
        }
        return _normals[low == _normals.Length ? 0 : low].Vertex;
    }
    internal (double Minimum, double Maximum) Range(double x, double y, Point origin)
    {
        var minimum = Support(-x,-y); var maximum = Support(x,y);
        return ((minimum.X-origin.X)*x+(minimum.Y-origin.Y)*y,
            (maximum.X-origin.X)*x+(maximum.Y-origin.Y)*y);
    }
}
