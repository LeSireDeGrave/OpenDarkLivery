// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal static class AutoMeshUvMarker
{
    internal const int Cells = 6;
    internal const int Grid = 16;

    internal static bool IsLight(int id, int x, int y)
    {
        if (x == 0 || y == 0 || x == Cells-1 || y == Cells-1) return false;
        if (Corner(x,y)) return x == 1 && y == 1;
        var word = id | Check(id) << 8;
        var bit = 0;
        for (var row=1;row<=4;row++)
        for (var column=1;column<=4;column++)
        {
            if (Corner(column,row)) continue;
            if (column == x && row == y) return (word & (1 << bit)) != 0;
            bit++;
        }
        return false;
    }

    internal static Vector2 Coordinates(int id) => new((id % Grid + .5f) / Grid, (id / Grid + .5f) / Grid);

    internal static bool TrySample(SKBitmap photo, ReadOnlySpan<Vector2> corners, out int id, out Vector2 center)
    {
        id = -1;
        center = default;
        if (corners.Length != 4) return false;
        foreach (var corner in corners)
            if (!(corner.X >= 0 && corner.X < photo.Width && corner.Y >= 0 && corner.Y < photo.Height)) return false;
        for (var i=0;i<4;i++)
            if (Cross(corners[(i+1)%4]-corners[i],corners[(i+2)%4]-corners[(i+1)%4]) <= 0) return false;
        var (a,b,c,d) = (corners[0],corners[1],corners[2],corners[3]);
        var denominator = Cross(b-c,d-c);
        var drift = a-b+c-d;
        var g = Cross(drift,d-c)/denominator;
        var h = Cross(b-c,drift)/denominator;
        if (Math.Abs(denominator) < 1e-6f || !(1+g > 0 && 1+h > 0 && 1+g+h > 0)) return false;
        var column = (1+g)*b-a;
        var row = (1+h)*d-a;
        Span<byte> samples = stackalloc byte[Cells*Cells];
        for (var y=0;y<Cells;y++)
        for (var x=0;x<Cells;x++)
        {
            var p = Rectify((x+.5f)/Cells,(y+.5f)/Cells);
            var color = photo.GetPixel(Math.Clamp((int)p.X,0,photo.Width-1),Math.Clamp((int)p.Y,0,photo.Height-1));
            samples[y*Cells+x] = (byte)((color.Red*54+color.Green*183+color.Blue*19)/256);
        }
        center = Rectify(.5f,.5f);
        return TryDecode(samples,out id,out _);

        Vector2 Rectify(float u,float v) => (a + u*column + v*row)/(1+g*u+h*v);
        static float Cross(Vector2 u,Vector2 v) => u.X*v.Y-u.Y*v.X;
    }

    // Samples are perspective-rectified by the caller. The bright corner gives the
    // orientation and the checksum rejects inconsistent payloads.
    internal static bool TryDecode(ReadOnlySpan<byte> cells, out int id, out int turns)
    {
        id = -1;
        turns = -1;
        if (cells.Length != Cells*Cells) return false;
        var min = byte.MaxValue;
        var max = byte.MinValue;
        foreach (var value in cells) { min = Math.Min(min,value); max = Math.Max(max,value); }
        if (max == min) return false;
        var threshold = (min+max)/2;
        for (var y=0;y<Cells;y++)
        for (var x=0;x<Cells;x++)
            if ((x == 0 || y == 0 || x == Cells-1 || y == Cells-1) && cells[y*Cells+x] > threshold) return false;
        for (var rotation=0;rotation<4;rotation++)
        {
            var word=0;
            var bit=0;
            var oriented=true;
            for (var y=1;y<Cells-1;y++)
            for (var x=1;x<Cells-1;x++)
            {
                var cell = rotation switch
                {
                    0 => y*Cells+x,
                    1 => x*Cells+Cells-1-y,
                    2 => (Cells-1-y)*Cells+Cells-1-x,
                    _ => (Cells-1-x)*Cells+y
                };
                var light = cells[cell] > threshold;
                if (Corner(x,y))
                {
                    if (light != (x == 1 && y == 1)) oriented = false;
                }
                else
                {
                    if (light) word |= 1 << bit;
                    bit++;
                }
            }
            if (!oriented || (word >> 8) != Check(word & 255)) continue;
            if (id >= 0) { id = turns = -1; return false; }
            id = word & 255;
            turns = rotation;
        }
        return id >= 0;
    }

    private static bool Corner(int x,int y) => (x == 1 || x == 4) && (y == 1 || y == 4);

    private static int Check(int id)
    {
        var crc = id;
        for (var i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xc : 0);
        return crc & 15;
    }
}
