// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshVector(float X, float Y, float Z)
{
    internal Vector3 Value => new(X,Y,Z);
}
internal sealed record AutoMeshObservation(string Landmark, float X, float Y);
internal sealed record AutoMeshView(string Name, AutoMeshVector Origin, AutoMeshVector Target, float FocalPixels,
    float CenterX, float CenterY, AutoMeshObservation[] Observations);
internal sealed record AutoMeshReferences(int Version, string GuideHash, AutoMeshView[] Views);
internal sealed record AutoMeshRefinement(AutoMeshProfile Profile, double LargestPixelError);

internal static class AutoMeshCalibration
{
    internal static AutoMeshRefinement Fit(AutoMeshReferences input, string guideHash, AutoMeshProfile profile)
    {
        if (input.Version != 1 || input.GuideHash != guideHash || input.Views is not { Length: >= 2 })
            throw new InvalidDataException("La calibration doit viser ce gabarit et comporter au moins deux vues calibrées.");
        var readings = new Dictionary<string, List<Reading>>(StringComparer.Ordinal);
        foreach (var view in input.Views)
        {
            if (view == null || view.Origin == null || view.Target == null || !(view.FocalPixels > 0) || !float.IsFinite(view.FocalPixels)
                || !float.IsFinite(view.CenterX) || !float.IsFinite(view.CenterY) || view.Observations == null)
                throw new InvalidDataException("Paramètres de caméra incomplets.");
            var origin = view.Origin.Value;
            var forward = Vector3.Normalize(view.Target.Value-origin);
            var right = Vector3.Normalize(Vector3.Cross(forward,Vector3.UnitY));
            var up = Vector3.Cross(right,forward);
            if (!float.IsFinite(forward.LengthSquared()) || !float.IsFinite(right.LengthSquared()))
                throw new InvalidDataException("La direction de la caméra est indéterminée.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mark in view.Observations)
            {
                if (mark == null || string.IsNullOrWhiteSpace(mark.Landmark) || !float.IsFinite(mark.X) || !float.IsFinite(mark.Y)
                    || !seen.Add(mark.Landmark)) throw new InvalidDataException("Repère invalide ou dupliqué dans une vue.");
                if (!readings.TryGetValue(mark.Landmark, out var group)) readings.Add(mark.Landmark, group = []);
                var ray = Vector3.Normalize(forward + right * ((mark.X-view.CenterX)/view.FocalPixels)
                    - up*((mark.Y-view.CenterY)/view.FocalPixels));
                group.Add(new(origin, forward, right, up, ray, view.FocalPixels, mark.X-view.CenterX, mark.Y-view.CenterY));
            }
        }
        var worst = 0d;
        var crest = Locate("sommet-pavillon");
        var front = Locate("pavillon-avant");
        var rear = Locate("pavillon-arriere");
        var calibrated = profile with { RoofHeight = crest.Y, FrontRoof = front.Z, RearRoof = rear.Z,
            Fidelity = AutoMeshFidelity.ReferenceRefined };
        if (!float.IsFinite(crest.Y) || crest.Y <= 2 * profile.TireRadius || front.Z <= rear.Z
            || front.Z >= .64f || rear.Z <= -.99f)
            throw new InvalidDataException("Les points triangulés ne correspondent pas au volume du pavillon GT.");
        return new(calibrated, worst);

        Vector3 Locate(string label)
        {
            if (!readings.TryGetValue(label, out var group) || group.Count < 2)
                throw new InvalidDataException($"Le repère « {label} » doit être observé dans deux vues distinctes.");
            var normal = new Matrix4x4 { M44 = 1 };
            var projected = Vector3.Zero;
            foreach (var read in group)
            {
                var d = read.Ray;
                var a = new Matrix4x4(
                    1-d.X*d.X,-d.X*d.Y,-d.X*d.Z,0,
                    -d.Y*d.X,1-d.Y*d.Y,-d.Y*d.Z,0,
                    -d.Z*d.X,-d.Z*d.Y,1-d.Z*d.Z,0,
                    0,0,0,0);
                normal += a;
                projected += Vector3.TransformNormal(read.Origin,a);
            }
            if (!Matrix4x4.Invert(normal,out var inverse) || Math.Abs(normal.GetDeterminant()) < 1e-5f)
                throw new InvalidDataException($"Les angles de vue pour « {label} » sont trop proches pour trianguler.");
            var point = Vector3.TransformNormal(projected,inverse);
            foreach (var read in group)
            {
                var delta = point-read.Origin;
                var forward = Vector3.Dot(delta, read.Forward);
                if (forward <= 0) throw new InvalidDataException($"Le repère « {label} » se trouve derrière une caméra.");
                var x = read.Focal * Vector3.Dot(delta,read.Right) / forward;
                var y = -read.Focal * Vector3.Dot(delta,read.Up) / forward;
                worst = Math.Max(worst,double.Hypot(x-read.X,y-read.Y));
            }
            return point;
        }
    }

    internal static IReadOnlyDictionary<string, byte[]> Target(LiveryProject project)
    {
        var width = project.Width;
        var height = project.Height;
        using var memory = RasterMemoryBudget.Reserve(RasterMemoryBudget.PixelBytes(width,height)*3, width,height);
        using var bitmap = new SKBitmap(new SKImageInfo(width,height,SKColorType.Rgba8888,SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = true };
        using var font = new SKFont(SKTypeface.Default,width/90f);
        var marks = new List<object>();
        const int steps = AutoMeshUvMarker.Grid;
        for (var y=0;y<steps;y++)
        for (var x=0;x<steps;x++)
        {
            var code = y*steps+x;
            var uv = AutoMeshUvMarker.Coordinates(code);
            var (u,v) = (uv.X,uv.Y);
            var rect=new SKRect(width*x/(float)steps,height*y/(float)steps,width*(x+1)/(float)steps,height*(y+1)/(float)steps);
            paint.Color = ((x+y)&1)==0 ? new SKColor(14,86,127) : new SKColor(167,74,35);
            canvas.DrawRect(rect,paint);
            var size = Math.Min(width,height)/(float)steps/2;
            var cell = size/AutoMeshUvMarker.Cells;
            var left = u*width-size/2;
            var top = v*height-size/2;
            paint.IsAntialias = false;
            paint.Color = SKColors.White;
            canvas.DrawRect(left-cell,top-cell,size+2*cell,size+2*cell,paint);
            for (var row=0; row<AutoMeshUvMarker.Cells; row++)
            for (var column=0; column<AutoMeshUvMarker.Cells; column++)
            {
                paint.Color = AutoMeshUvMarker.IsLight(code,column,row) ? SKColors.White : SKColors.Black;
                canvas.DrawRect(left+column*cell,top+row*cell,cell,cell,paint);
            }
            paint.IsAntialias = true;
            paint.Color = SKColors.White;
            var id=$"{(char)('A'+y)}{x+1:00}";
            canvas.DrawText(id,rect.Left+width/150f,rect.Top+height/70f,SKTextAlign.Left,font,paint);
            marks.Add(new { id,code,u,v });
        }
        canvas.Flush();
        return new Dictionary<string, byte[]>
        {
            ["customskin.tga"] = LiveryTextures.Tga(width,height,bitmap.GetPixelSpan(),rle:false),
            ["reperes-uv.json"] = JsonSerializer.SerializeToUtf8Bytes(new { version=2, project.Game, project.Vehicle, project.GuideHash, marks },
                new JsonSerializerOptions { WriteIndented=true })
        };
    }

    private sealed record Reading(Vector3 Origin,Vector3 Forward,Vector3 Right,Vector3 Up,Vector3 Ray,float Focal,float X,float Y);
}
