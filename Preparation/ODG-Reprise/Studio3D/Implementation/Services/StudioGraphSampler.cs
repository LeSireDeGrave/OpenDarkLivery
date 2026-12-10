// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class StudioGraphSampler
{
    private readonly record struct Operation(StudioGraphNode Node, int A, int B, int Mask);
    private readonly Operation[] _operations;
    private readonly Dictionary<StudioPaintChannel, int> _outputs;
    private readonly double[] _values;
    private double _lastU = double.NaN, _lastV;

    internal StudioGraphSampler(StudioMaterialGraph graph)
    {
        var ordered = graph.Order();
        var nodes = ordered.ToDictionary(node => node.Id);
        var needed = new HashSet<Guid>();
        var pending = new Stack<Guid>(graph.Outputs.Select(output => output.Node));
        while (pending.TryPop(out var id))
            if (needed.Add(id))
                for (var port = 0; port < nodes[id].Inputs; port++)
                    if (nodes[id].Input(port) is { } source) pending.Push(source);
        var used = ordered.Where(node => needed.Contains(node.Id)).ToArray();
        var index = used.Select((node, slot) => (node.Id, slot)).ToDictionary(item => item.Id, item => item.slot);
        _operations = used.Select(node => new Operation(node, Slot(node.A), Slot(node.B), Slot(node.Mask))).ToArray();
        _outputs = graph.Outputs.ToDictionary(output => output.Channel, output => index[output.Node]);
        _values = new double[_operations.Length];

        int Slot(Guid? id) => id.HasValue ? index[id.Value] : -1;
    }

    internal float? Sample(StudioPaintChannel channel, double u, double v)
    {
        if (!_outputs.TryGetValue(channel, out var slot)) return null;
        if (u != _lastU || v != _lastV)
        {
            for (var i = 0; i < _operations.Length; i++)
            {
                var (node, a, b, mask) = _operations[i];
                _values[i] = node.Kind switch
                {
                    StudioNodeKind.Multiply => Value(a, node.Low) * Value(b, node.High),
                    StudioNodeKind.Blend => double.Lerp(Value(a, node.Low), Value(b, node.High), Value(mask, .5)),
                    StudioNodeKind.Invert => 1 - Value(a, node.Low),
                    StudioNodeKind.Levels => SmoothLevels(Value(a, node.Low),node.Low,node.High),
                    _ => Pattern(node, u, v)
                };
            }
            (_lastU, _lastV) = (u, v);
        }
        return (float)_values[slot];
    }

    internal bool Has(StudioPaintChannel channel) => _outputs.ContainsKey(channel);

    private double Value(int i, double fallback) => i >= 0 ? _values[i] : fallback;

    private static double SmoothLevels(double value, double low, double high)
    {
        var t = Math.Clamp((value-low)/(high-low),0,1);
        return t*t*(3-2*t);
    }

    private static double Pattern(StudioGraphNode node, double u, double v)
    {
        if (node.Kind == StudioNodeKind.Constant) return node.Low;
        var x = node.Scale * u;
        var y = node.Scale * v;
        var column = Math.Floor(x);
        var row = Math.Floor(y);
        var phase = node.Kind switch
        {
            StudioNodeKind.Checker => Math.Abs((column % 2 + row % 2) % 2),
            StudioNodeKind.Carbon => (column % 4 - row % 4 + 4) % 4 < 2
                ? .5 + .45 * Math.Cos(Math.Tau * (x - column)) : .5 - .45 * Math.Cos(Math.Tau * (y - row)),
            StudioNodeKind.Wave => .5 + .5 * Math.Sin(Math.Tau * (x % 1)),
            StudioNodeKind.Grain => Grain(column,row,x-column,y-row),
            _ => 0
        };
        return double.Lerp(node.Low, node.High, phase);
    }

    private static double Grain(double x,double y,double u,double v)
    {
        var wx = u*u*(3-2*u);
        var wy = v*v*(3-2*v);
        return double.Lerp(double.Lerp(Hash(x,y),Hash(x+1,y),wx),double.Lerp(Hash(x,y+1),Hash(x+1,y+1),wx),wy);

        static double Hash(double x,double y)
        {
            unchecked
            {
                var h = (uint)(long)(x % 4294967296d) * 0x9E3779B1u ^ (uint)(long)(y % 4294967296d) * 0x85EBCA77u;
                h = (h ^ h >> 16) * 0x7FEB352Du;
                h = (h ^ h >> 15) * 0x846CA68Bu;
                return (h ^ h >> 16) / (double)uint.MaxValue;
            }
        }
    }
}
