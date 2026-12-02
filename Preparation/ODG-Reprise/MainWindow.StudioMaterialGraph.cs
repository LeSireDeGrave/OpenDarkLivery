// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Controls.Shapes;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Point = Avalonia.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task ShowStudioMaterialGraph(Document document, Window owner)
    {
        if (document.Livery is not { } project) return;
        var saved = project.StudioGraph ?? new([], []);
        var nodes = saved.Nodes.ToList();
        var outputs = saved.Outputs.ToDictionary(output => output.Channel, output => output.Node);
        var dialog = LiveryDialog("Graphe de matériau PBR", out var body);
        dialog.Width = 930;
        dialog.Height = 730;
        var kinds = new[] { "Constante", "Damier", "Tissage carbone", "Onde", "Multiplier", "Mélanger", "Inverser", "Micrograin", "Niveaux du masque" };
        var type = new ComboBox { ItemsSource = kinds, SelectedIndex = 0, MinWidth = 160 };
        var channels = Enum.GetValues<StudioPaintChannel>();
        var channel = new ComboBox { ItemsSource = channels.Select(StudioMaterialBaking.Name).ToArray(), SelectedIndex = 0 };
        var destination = new ComboBox { MinWidth = 165 };
        var inputs = Enumerable.Range(0, 3).Select(_ => new ComboBox { MinWidth = 135 }).ToArray();
        var low = new NumericUpDown { Minimum = 0, Maximum = 1, Increment = .05m, Width = 90 };
        var high = new NumericUpDown { Minimum = 0, Maximum = 1, Increment = .05m, Width = 90 };
        var scale = new NumericUpDown { Minimum = .01m, Maximum = decimal.MaxValue, Width = 100 };
        var canvas = new Canvas { Background = new SolidColorBrush(Color.Parse("#19212D")), MinHeight = 210 };
        var status = LiveryLabel("");
        var selected = nodes.FirstOrDefault()?.Id ?? Guid.Empty;
        var drawing = false;
        body.Children.Add(LiveryRow(type, LiveryButton("Ajouter un nœud", () =>
        {
            selected = Guid.NewGuid();
            nodes.Add(new(selected, (StudioNodeKind)type.SelectedIndex));
            Draw();
        }), LiveryButton("Supprimer", () =>
        {
            nodes.RemoveAll(node => node.Id == selected);
            for (var i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                nodes[i] = n with { A = Unlink(n.A), B = Unlink(n.B), Mask = Unlink(n.Mask) };
            }
            foreach (var key in outputs.Where(output => output.Value == selected).Select(output => output.Key).ToArray())
                outputs.Remove(key);
            selected = nodes.FirstOrDefault()?.Id ?? Guid.Empty;
            Draw();
        })));
        body.Children.Add(new ScrollViewer { MaxHeight = 330, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = canvas });
        body.Children.Add(LiveryRow(LiveryLabel("Entrée A"), inputs[0], LiveryLabel("Entrée B"), inputs[1], LiveryLabel("Masque"), inputs[2]));
        body.Children.Add(LiveryRow(LiveryLabel("Bas"), low, LiveryLabel("Haut"), high, LiveryLabel("Répétitions UV"), scale,
            LiveryButton("Appliquer au nœud", ChangeNode)));
        body.Children.Add(LiveryRow(channel, destination, LiveryButton("Relier la sortie", Assign)));
        body.Children.Add(LiveryRow(LiveryButton("Enregistrer le graphe", () =>
        {
            if (!ReferenceEquals(_viewModel?.Document, document) || document.Livery is not { } current || current.Model != project.Model) return;
            var graph = Graph();
            _ = graph.Order();
            UpdateLiveryMetadata(document, current with { StudioGraph = nodes.Count > 0 ? graph : null }, "Modifier le graphe PBR");
            dialog.Close();
        }), LiveryButton("Annuler", () => dialog.Close())));
        body.Children.Add(status);
        channel.SelectionChanged += (_, _) => ShowChannel();
        Draw();
        await dialog.ShowDialog(owner);

        StudioMaterialGraph Graph() => new(nodes.ToArray(), outputs.Select(output => new StudioGraphOutput(output.Key, output.Value)).ToArray());
        Guid? Unlink(Guid? id) => id == selected ? null : id;
        string Caption(StudioGraphNode node) => $"{nodes.IndexOf(node) + 1} · {kinds[(int)node.Kind]}";
        Guid? Choice(ComboBox box) => box.SelectedIndex > 0 ? nodes[box.SelectedIndex - 1].Id : null;

        void ChangeNode()
        {
            var index = nodes.FindIndex(node => node.Id == selected);
            if (index < 0) return;
            var previous = nodes[index];
            nodes[index] = previous with
            {
                A = Choice(inputs[0]), B = Choice(inputs[1]), Mask = Choice(inputs[2]),
                Low = (double)(low.Value ?? 0), High = (double)(high.Value ?? 1), Scale = (double)(scale.Value ?? 1)
            };
            try { _ = Graph().Order(); Draw(); }
            catch (InvalidDataException ex) { nodes[index] = previous; status.Text = ex.Message; }
        }

        void Assign()
        {
            var target = channels[channel.SelectedIndex];
            if (Choice(destination) is { } source) outputs[target] = source;
            else outputs.Remove(target);
            Draw();
        }

        void ShowChannel()
        {
            if (!drawing && channel.SelectedIndex >= 0)
                destination.SelectedIndex = nodes.FindIndex(node => node.Id == outputs.GetValueOrDefault(channels[channel.SelectedIndex])) + 1;
        }

        void Draw()
        {
            drawing = true;
            canvas.Children.Clear();
            var depths = new Dictionary<Guid, int>();
            var rows = new Dictionary<int, int>();
            var positions = new Dictionary<Guid, Point>();
            foreach (var node in Graph().Order())
            {
                var column = Enumerable.Range(0, node.Inputs).Select(i => node.Input(i))
                    .OfType<Guid>().Select(id => depths[id] + 1).DefaultIfEmpty().Max();
                var row = rows.GetValueOrDefault(column);
                var position = new Point(14 + column * 182, 12 + row * 53);
                depths[node.Id] = column;
                rows[column] = row + 1;
                positions.Add(node.Id, position);
                for (var i = 0; i < node.Inputs; i++)
                    if (node.Input(i) is { } source)
                        canvas.Children.Add(new Line { StartPoint = positions[source] + new Vector(138, 19),
                            EndPoint = position + new Vector(0, 12 + i * 7), Stroke = Brushes.CadetBlue, StrokeThickness = 2 });
            }
            foreach (var node in nodes)
            {
                var button = LiveryButton(Caption(node), () => { selected = node.Id; Draw(); });
                button.Width = 140;
                button.Height = 38;
                if (node.Id == selected) button.Background = Brushes.DarkCyan;
                Canvas.SetLeft(button, positions[node.Id].X);
                Canvas.SetTop(button, positions[node.Id].Y);
                canvas.Children.Add(button);
            }
            canvas.Width = Math.Max(810, positions.Values.Select(p => p.X + 162).DefaultIfEmpty().Max());
            canvas.Height = Math.Max(210, positions.Values.Select(p => p.Y + 49).DefaultIfEmpty().Max());
            var current = nodes.FirstOrDefault(node => node.Id == selected);
            var choices = new[] { "Déconnecté" }.Concat(nodes.Select(Caption)).ToArray();
            for (var i = 0; i < inputs.Length; i++)
            {
                inputs[i].ItemsSource = choices;
                inputs[i].IsEnabled = current != null && i < current.Inputs;
                inputs[i].SelectedIndex = nodes.FindIndex(node => node.Id == current?.Input(i)) + 1;
            }
            low.Value = (decimal)(current?.Low ?? 0);
            high.Value = (decimal)(current?.High ?? 1);
            scale.Value = (decimal)Math.Min((double)decimal.MaxValue / 2, current?.Scale ?? 16);
            destination.ItemsSource = choices;
            drawing = false;
            ShowChannel();
            status.Text = string.Join(" · ", outputs.Select(output =>
                $"{StudioMaterialBaking.Name(output.Key)} ← {Caption(nodes.Single(node => node.Id == output.Value))}"));
        }
    }
}
