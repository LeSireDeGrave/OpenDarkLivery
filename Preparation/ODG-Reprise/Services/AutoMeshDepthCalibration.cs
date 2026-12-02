// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshDepthResidual(string Method, double MedianMm, double P75Mm, double P95Mm);
internal sealed record AutoMeshDepthCheck(string View, int TrainingAnchors, int ControlAnchors, int StereoAnchors, bool Qualified,
    string Decision, AutoMeshDepthResidual[] Residuals, int QualifiedRegions = 0, int TestedRegions = 0, double? RegionalP75Mm = null);
internal readonly record struct AutoMeshDepthWindow(int X,int Y,int Width,int Height)
{
    internal bool Contains(float x,float y) => x >= X && y >= Y && x < X+Width && y < Y+Height;
}
internal sealed record AutoMeshDepthField(AutoMeshDepthFusion.DepthView Source, double[] Fit, float RawMean, float RawDeviation)
{
    internal float Predict(float x,float y,float raw)
    {
        var q = (raw - RawMean) / RawDeviation;
        var d = Fit[0] + Fit[1] * q + Fit[2] * (x / Source.Camera.Width - .5f) + Fit[3] * (y / Source.Camera.Height - .5f);
        return d > 0 && double.IsFinite(d) ? (float)(1/d) : 0;
    }
}

internal static class AutoMeshDepthCalibration
{
    private readonly record struct Anchor(float X,float Y,float Raw,float Z,bool Control,bool Stereo);

    internal static (AutoMeshDepthField? Field, AutoMeshDepthCheck Report) Fit(
        AutoMeshDepthFusion.DepthView raw, AutoMeshDepthFusion.DepthView? stereo,
        DenseCapture capture,DenseFit fit,CancellationToken token, AutoMeshDepthWindow? window = null)
    {
        var camera = raw.Camera;
        var anchors = new List<Anchor>();
        var scale = fit.Frame.Scale;
        var minimum = float.PositiveInfinity;
        var maximum = float.NegativeInfinity;
        foreach (var (id,obs) in capture.Samples)
        {
            if (obs.Confidence <= 0 || window is { } area && !area.Contains(obs.Pixel.X,obs.Pixel.Y)
                || fit.Points[id] is not { } point) continue;
            var p = Vector3.Transform(fit.Frame.Source(point.Position),camera.Rotation) + camera.Translation;
            if (!(p.Z > 0) || camera.Project(fit.Frame.Source(point.Position)) is not { } projected
                || Vector2.DistanceSquared(projected,obs.Pixel) > 4f) continue;
            var value = raw.Depth(obs.Pixel.X,obs.Pixel.Y,float.PositiveInfinity);
            if (value <= 0) continue;
            anchors.Add(new(obs.Pixel.X,obs.Pixel.Y,value,p.Z,Hold(obs.Pixel.X,obs.Pixel.Y),false));
            minimum = Math.Min(minimum,p.Z);
            maximum = Math.Max(maximum,p.Z);
        }
        if (stereo != null && maximum > minimum)
        {
            // Only admit photogrammetric depth in the foreground range measured by UV and at locally smooth pixels.
            var stride = Math.Max(5,Math.Min(camera.Width,camera.Height)/95);
            for (var y = window?.Y ?? stride/2; y < (window == null ? camera.Height : window.Value.Y+window.Value.Height); y += stride)
            {
                token.ThrowIfCancellationRequested();
                for (var x = window?.X ?? stride/2; x < (window == null ? camera.Width : window.Value.X+window.Value.Width); x += stride)
                {
                    var d = stereo.Depth(x+.5f,y+.5f,.09f/scale);
                    if (!(d >= minimum-.12f/scale && d <= maximum+.12f/scale)) continue;
                    var v = raw.Depth(x+.5f,y+.5f,float.PositiveInfinity);
                    if (v > 0) anchors.Add(new(x+.5f,y+.5f,v,d,Hold(x,y),true));
                }
            }
        }
        var train = anchors.Where(a => !a.Control).ToArray();
        var control = anchors.Where(a => a.Control && !a.Stereo).ToArray();
        var stereoCount = train.Count(a => a.Stereo);
        if (train.Length < 40 || control.Length < (window == null ? 18 : 12) || (maximum-minimum)*scale < (window == null ? .08f : .025f))
            return (null,new(capture.Name,train.Length,control.Length,stereoCount,false,"Ancrages distribués insuffisants",[]));
        var mean = (float)train.Average(a => (double)a.Raw);
        var deviation = MathF.Sqrt((float)train.Average(a => (a.Raw-mean)*(a.Raw-mean)));
        if (!(deviation > 1e-8f))
            return (null,new(capture.Name,train.Length,control.Length,stereoCount,false,"Variation de profondeur insuffisante",[]));
        var solutions = new List<(AutoMeshDepthField Field,AutoMeshDepthResidual Residual)>();
        Solve("Plan image",[0,2,3]);
        Solve("Disparité affine",[0,1]);
        Solve("Disparité et biais spatial",[0,1,2,3]);
        var reference = solutions.FirstOrDefault(x => x.Residual.Method == "Plan image").Residual;
        var candidate = solutions.Where(x => x.Field.Fit[1] > 0)
            .OrderBy(x => x.Residual.P75Mm).FirstOrDefault();
        var qualified = candidate.Residual != null && reference != null
            && candidate.Residual.P75Mm <= (window == null ? 100 : 48) && candidate.Residual.P95Mm <= (window == null ? 195 : 90)
            && candidate.Residual.P75Mm <= reference.P75Mm * (window == null ? .93 : .88);
        var reason = qualified ? candidate.Residual!.Method : "Écart de contrôle trop élevé ou gain sur le plan insuffisant";
        return (qualified ? candidate.Field : null,new(capture.Name,train.Length,control.Length,stereoCount,qualified,
            reason,solutions.Select(x => x.Residual).ToArray()));

        void Solve(string name,int[] variables)
        {
            Span<double> coefficients = stackalloc double[4];
            Span<double> row = stackalloc double[4];
            var previous = false;
            for (var round = 0; round < 4; round++)
            {
                token.ThrowIfCancellationRequested();
                var matrix = new double[variables.Length,variables.Length+1];
                foreach (var a in train)
                {
                    row[0] = 1; row[1] = (a.Raw-mean)/deviation; row[2] = a.X/camera.Width-.5; row[3] = a.Y/camera.Height-.5;
                    var target = 1d/a.Z;
                    var estimate = coefficients[0]*row[0]+coefficients[1]*row[1]+coefficients[2]*row[2]+coefficients[3]*row[3];
                    var error = previous && estimate > 0 ? Math.Abs(1/estimate-a.Z)*scale : 0;
                    var weight = (a.Stereo ? .35 : 1) * Math.Min(1,.045/Math.Max(.001,error));
                    for (var i = 0; i < variables.Length; i++)
                    {
                        var v = row[variables[i]]*weight;
                        matrix[i,variables.Length] += v*target;
                        for (var j = 0; j < variables.Length; j++) matrix[i,j] += v*row[variables[j]];
                    }
                }
                if (!Eliminate(matrix,variables.Length)) return;
                for (var i = 0; i < variables.Length; i++) coefficients[variables[i]] = matrix[i,variables.Length];
                previous = true;
            }
            var field = new AutoMeshDepthField(raw,coefficients.ToArray(),mean,deviation);
            var errors = control.Select(a =>
            {
                var predict = field.Predict(a.X,a.Y,a.Raw);
                return predict <= 0 ? 1e8 : Math.Abs(predict-a.Z)*scale*1000d;
            }).Order().ToArray();
            solutions.Add((field,new(name,errors[errors.Length/2],errors[3*errors.Length/4],errors[(int)(.95*(errors.Length-1))])));
        }

        static bool Hold(float x,float y) => (((int)x/52)*3+((int)y/52)*5)%4 == 0;
    }

    private static bool Eliminate(double[,] a,int n)
    {
        for (var k = 0; k < n; k++)
        {
            var pivot = k;
            for (var i = k+1; i < n; i++) if (Math.Abs(a[i,k]) > Math.Abs(a[pivot,k])) pivot = i;
            if (Math.Abs(a[pivot,k]) < 1e-8) return false;
            for (var j = k; j <= n; j++) (a[k,j],a[pivot,j]) = (a[pivot,j],a[k,j]);
            var d = a[k,k];
            for (var j = k; j <= n; j++) a[k,j] /= d;
            for (var i = 0; i < n; i++)
            {
                if (i == k) continue;
                var factor = a[i,k];
                for (var j = k; j <= n; j++) a[i,j] -= factor*a[k,j];
            }
        }
        return true;
    }
}
