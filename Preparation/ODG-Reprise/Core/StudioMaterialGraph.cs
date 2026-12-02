// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

internal enum StudioNodeKind { Constant, Checker, Carbon, Wave, Multiply, Blend, Invert, Grain, Levels }

internal sealed record StudioGraphNode(Guid Id, StudioNodeKind Kind, double Low = 0, double High = 1, double Scale = 16,
    Guid? A = null, Guid? B = null, Guid? Mask = null)
{
    internal int Inputs => Kind switch { StudioNodeKind.Invert or StudioNodeKind.Levels => 1, StudioNodeKind.Multiply => 2, StudioNodeKind.Blend => 3, _ => 0 };
    internal Guid? Input(int port) => port switch { 0 => A, 1 => B, 2 => Mask, _ => throw new ArgumentOutOfRangeException(nameof(port)) };
}

internal sealed record StudioGraphOutput(StudioPaintChannel Channel, Guid Node);

internal sealed record StudioMaterialGraph(StudioGraphNode[] Nodes, StudioGraphOutput[] Outputs)
{
    internal StudioGraphNode[] Order()
    {
        if (Nodes == null || Outputs == null) throw new InvalidDataException("Graphe de matériau incomplet.");
        var index = new Dictionary<Guid, StudioGraphNode>();
        foreach (var node in Nodes)
            if (node == null || node.Id == Guid.Empty || !Enum.IsDefined(node.Kind) || !(node.Low is >= 0 and <= 1)
                || !(node.High is >= 0 and <= 1) || node.Kind == StudioNodeKind.Levels && node.Low >= node.High
                || !double.IsFinite(node.Scale) || node.Scale <= 0 || !index.TryAdd(node.Id, node))
                throw new InvalidDataException("Nœud de matériau invalide ou dupliqué.");
        var channels = new HashSet<StudioPaintChannel>();
        foreach (var output in Outputs)
            if (output == null || !Enum.IsDefined(output.Channel) || !channels.Add(output.Channel) || !index.ContainsKey(output.Node))
                throw new InvalidDataException("Sortie PBR du graphe invalide ou dupliquée.");
        var remaining = index.Keys.ToDictionary(id => id, _ => 0);
        var consumers = index.Keys.ToDictionary(id => id, _ => new List<Guid>());
        foreach (var node in Nodes)
            for (var port = 0; port < 3; port++)
            {
                if (node.Input(port) is not { } source) continue;
                if (port >= node.Inputs || !consumers.TryGetValue(source, out var links))
                    throw new InvalidDataException("Connexion de matériau invalide.");
                links.Add(node.Id);
                remaining[node.Id]++;
            }
        var ready = new Queue<Guid>(remaining.Where(item => item.Value == 0).Select(item => item.Key));
        var ordered = new List<StudioGraphNode>(Nodes.Length);
        while (ready.TryDequeue(out var id))
        {
            ordered.Add(index[id]);
            foreach (var consumer in consumers[id])
                if (--remaining[consumer] == 0) ready.Enqueue(consumer);
        }
        if (ordered.Count != Nodes.Length) throw new InvalidDataException("Le graphe de matériau contient une boucle.");
        return ordered.ToArray();
    }
}
