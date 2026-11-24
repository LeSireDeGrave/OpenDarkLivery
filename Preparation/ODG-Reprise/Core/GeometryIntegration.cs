// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Shared adaptive Simpson integration, formerly private to TextPathGeometry.
/// Arc lengths use a 1e-9 mm absolute error budget per segment, independent of rendering.</summary>
internal static class GeometryIntegration
{
    internal const double ArcLengthToleranceMm = 1e-9;
    internal const int Stations = 32;

    internal static double ArcLength(Func<double, Point> derivative, double tolerance = ArcLengthToleranceMm)
    {
        var length = 0d;
        for (var i = 0; i < Stations; i++)
            length += SpeedIntegral(derivative, (double)i / Stations, (i + 1d) / Stations, tolerance / Stations);
        return length;
    }

    internal static double SpeedIntegral(Func<double, Point> derivative, double a, double b, double tolerance) =>
        Integrate(t => { var d = derivative(t); return Math.Sqrt(d.X * d.X + d.Y * d.Y); }, a, b, tolerance);

    internal static double Integrate(Func<double, double> f, double a, double b, double tolerance)
    {
        var mid = (a + b) / 2; var fa = f(a); var fm = f(mid); var fb = f(b);
        double Refine(double l, double r, double fl, double fc, double fr, double estimate, double error, int depth)
        {
            var c = (l + r) / 2; var f1 = f((l + c) / 2); var f2 = f((c + r) / 2);
            var first = (c - l) * (fl + 4 * f1 + fc) / 6; var second = (r - c) * (fc + 4 * f2 + fr) / 6;
            var delta = first + second - estimate;
            if (depth == 0 || Math.Abs(delta) <= 15 * error) return first + second + delta / 15;
            return Refine(l, c, fl, f1, fc, first, error / 2, depth - 1) + Refine(c, r, fc, f2, fr, second, error / 2, depth - 1);
        }
        return Refine(a, b, fa, fm, fb, (b - a) * (fa + 4 * fm + fb) / 6, tolerance, 24);
    }
}
