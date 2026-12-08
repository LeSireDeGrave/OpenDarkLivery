// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class AutoMeshGuideCurve(float[] stations, Vector3[] values)
{
    // Shape-preserving Hermite slopes shared by adjacent longitudinal sections.
    private readonly Vector3[] _slopes = Slopes(stations, values);

    internal (Vector3 Value, Vector3 Slope) Sample(int segment, float t)
    {
        var next = segment + 1;
        if (t <= 0) return (values[segment], _slopes[segment]);
        if (t >= 1) return (values[next], _slopes[next]);

        var span = stations[next] - stations[segment];
        var startSlope = _slopes[segment] * span;
        var endSlope = _slopes[next] * span;
        var change = values[next] - values[segment];
        var quadratic = 3 * change - 2 * startSlope - endSlope;
        var cubic = startSlope + endSlope - 2 * change;
        return (values[segment] + t * (startSlope + t * (quadratic + t * cubic)),
            (startSlope + t * (2 * quadratic + 3 * t * cubic)) / span);
    }

    private static Vector3[] Slopes(float[] stations, Vector3[] values)
    {
        var result = new Vector3[values.Length];
        var steps = new float[values.Length - 1];
        var secants = new Vector3[steps.Length];
        for (var i = 0; i < steps.Length; i++)
        {
            steps[i] = stations[i + 1] - stations[i];
            secants[i] = (values[i + 1] - values[i]) / steps[i];
        }
        result[0] = Endpoint(secants[0], secants[1], steps[0], steps[1]);
        result[^1] = Endpoint(secants[^1], secants[^2], steps[^1], steps[^2]);
        for (var i = 1; i < result.Length - 1; i++)
        {
            var before = steps[i - 1];
            var after = steps[i];
            var leftWeight = 2 * after + before;
            var rightWeight = after + 2 * before;
            for (var axis = 0; axis < 3; axis++)
            {
                var left = secants[i - 1][axis];
                var right = secants[i][axis];
                if (left * right > 0)
                    result[i][axis] = (leftWeight + rightWeight) / (leftWeight / left + rightWeight / right);
            }
        }
        return result;

        static Vector3 Endpoint(Vector3 edge, Vector3 adjacent, float edgeStep, float adjacentStep)
        {
            var slope = ((2 * edgeStep + adjacentStep) * edge - edgeStep * adjacent) / (edgeStep + adjacentStep);
            for (var axis = 0; axis < 3; axis++)
            {
                if (edge[axis] * slope[axis] <= 0) slope[axis] = 0;
                else if (edge[axis] * adjacent[axis] <= 0 && MathF.Abs(slope[axis]) > MathF.Abs(3 * edge[axis]))
                    slope[axis] = 3 * edge[axis];
            }
            return slope;
        }
    }
}
