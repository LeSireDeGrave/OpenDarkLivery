// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

// Modal editor for a detached value. Cancel leaves the original node intact.
internal sealed class LayerFillProperties : Window
{
    internal LayerFillProperties(LayerFill node, string title)
    {
        Title = "Propriétés · " + title;
        Width = 540;
        MaxHeight = 740;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Spacing = 6, Margin = new(14) };
        var main = panel;
        var gradient = node.Kind is ArtworkKind.Linear or ArtworkKind.Radial;
        var radial = new CheckBox { Content = "Dégradé radial", IsChecked = node.Kind == ArtworkKind.Radial };
        var angle = new NumericUpDown { Minimum = -360, Maximum = 360, Value = (decimal)(node.Angle % 360) };
        var colors = new StackPanel { Spacing = 4 };
        var stops = new List<Func<PaintStop>>();
        void AddStop(PaintStop stop)
        {
            var c = VectorColor.Parse(stop.Color);
            var picker = new Button { Width = 160, Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, Children = {
                    new Border { Width = 38, Height = 20, Background = Avalonia.Media.Brush.Parse(c.ToHex()) },
                    new TextBlock { Text = c.ToHex() }
                }
            } };
            var position = new NumericUpDown { Minimum = 0, Maximum = 100, Value = (decimal)stop.Offset * 100, Width = 110, IsVisible = gradient };
            var alpha = new NumericUpDown { Minimum = 0, Maximum = 255, Value = c.A, Width = 100 };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { picker, position, alpha } };
            PaintStop Read() => new(position.Value == (decimal)stop.Offset * 100 ? stop.Offset : (double)(position.Value ?? 0) / 100,
                alpha.Value == c.A ? stop.Color : (c with { A = (byte)(alpha.Value ?? 255) }).ToHex());
            stops.Add(Read);
            picker.Click += (_, _) => Close(new Change(ReadFill(), stops.IndexOf(Read)));
            if (gradient)
            {
                var remove = new Button { Content = "−" };
                remove.Click += (_, _) =>
                {
                    if (stops.Count <= 2) return;
                    stops.Remove(Read);
                    colors.Children.Remove(row);
                };
                row.Children.Add(remove);
            }
            colors.Children.Add(row);
        }
        if (gradient)
        {
            main.Children.Add(radial);
            main.Children.Add(new TextBlock { Text = "Direction linéaire (°)" });
            main.Children.Add(angle);
        }
        if (node.Stops is {} values)
        {
            main.Children.Add(new TextBlock { Text = gradient ? "Couleur · position (%) · alpha (0–255)" : "Couleur · alpha (0–255)" });
            main.Children.Add(colors);
            foreach (var stop in values.Take(gradient ? values.Length : 1)) AddStop(stop);
            if (gradient)
            {
                var add = new Button { Content = "+ Point de couleur" };
                add.Click += (_, _) => { if (stops.Count < 256) AddStop(new(.5, "#808080")); };
                main.Children.Add(add);
            }
        }

        LayerFill ReadFill()
        {
            var edited = stops.Select(read => read()).ToArray();
            if (edited.Length == 1) edited = [edited[0], edited[0] with { Offset = 1 }];
            return new(gradient ? radial.IsChecked == true ? ArtworkKind.Radial : ArtworkKind.Linear : node.Kind,
                edited, angle.Value == (decimal)(node.Angle % 360) ? node.Angle : (double)(angle.Value ?? 0));
        }
        var apply = new Button { Content = "Appliquer", IsDefault = true };
        var cancel = new Button { Content = "Annuler", IsCancel = true };
        apply.Click += (_, _) => Close(new Change(ReadFill(), null));
        cancel.Click += (_, _) => Close();
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { apply, cancel } });
        Content = new ScrollViewer { Content = panel };
    }
    internal record Change(LayerFill Fill, int? Point);
}
