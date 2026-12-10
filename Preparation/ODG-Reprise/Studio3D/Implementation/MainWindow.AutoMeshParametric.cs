// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Controls.Shapes;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task<ParametricConstruction?> EditParametricConstruction(Window owner, ParametricConstruction initial,
        DenseTarget target, string hash, AutoMeshRasterWire wire)
    {
        var dialog = LiveryDialog("Construction des panneaux paramétriques", out var body);
        var format = new JsonSerializerOptions { WriteIndented = true };
        var draft = initial;
        var undo = new Stack<ParametricConstruction>();
        var redo = new Stack<ParametricConstruction>();
        var contours = wire.Faces.Select((_, i) => $"Contour UV {i + 1}").ToArray();
        var face = new ComboBox { ItemsSource = contours, SelectedIndex = 0 };
        var sourceFace = new ComboBox { ItemsSource = contours, SelectedIndex = 0 };
        var name = new TextBox { MinWidth = 165, PlaceholderText = "Nom du panneau" };
        var source = new TextBox { MinWidth = 260, PlaceholderText = "Référence autorisée et méthode de mesure" };
        var reverse = new CheckBox { Content = "Inverser la normale" };
        var coordinates = new TextBox { AcceptsReturn = true, MinHeight = 120, FontFamily = FontFamily.Parse("monospace"),
            PlaceholderText = "X Y Z    X Y Z    X Y Z    X Y Z" };
        var shift = new TextBox { Width = 165, PlaceholderText = "ΔX ΔY ΔZ (m)" };
        var scope = new ComboBox { ItemsSource = new[] { "Point", "Section U", "Section V", "Cage entière" }, SelectedIndex = 0 };
        var row = new NumericUpDown { Minimum = 1, Maximum = 4, Value = 1, Increment = 1, FormatString = "0", Width = 95 };
        var column = new NumericUpDown { Minimum = 1, Maximum = 4, Value = 1, Increment = 1, FormatString = "0", Width = 95 };
        var edgeNames = new[] { "U = 0", "U = 1", "V = 0", "V = 1" };
        var edge = new ComboBox { ItemsSource = edgeNames, SelectedIndex = 0 };
        var sourceEdge = new ComboBox { ItemsSource = edgeNames, SelectedIndex = 1 };
        var order = new ComboBox { ItemsSource = new[] { "Position", "Tangence", "Courbure" }, SelectedIndex = 2 };
        var reverseEdge = new CheckBox { Content = "Inverser le parcours" };
        var atlas = new Canvas { Width = 205, Height = 145, Background = Brushes.Black };
        var projections = Enumerable.Range(0, 3).Select(_ => new Canvas { Width = 205, Height = 145, Background = Brushes.Black }).ToArray();
        var status = LiveryLabel("");
        var undoButton = new Button { Content = "Annuler l’édition" };
        var redoButton = new Button { Content = "Rétablir l’édition" };
        undoButton.Click += (_, _) => Restore(undo, redo);
        redoButton.Click += (_, _) => Restore(redo, undo);
        body.Children.Add(LiveryLabel("Repère calibré en mètres. X latéral, Y vertical, Z vers l’avant. Les quatre lignes du réseau suivent V et les quatre points de chaque ligne suivent U."));
        body.Children.Add(LiveryRow(face, name, source, reverse));
        body.Children.Add(LiveryRow(Preview("Gabarit UV", atlas), Preview("Dessus XZ", projections[0]),
            Preview("Profil ZY", projections[1]), Preview("Face XY", projections[2])));
        body.Children.Add(LiveryLabel("Points de contrôle. Saisissez quatre lignes de quatre triplets X Y Z. Les tracés vont du cyan (faible courbure moyenne) à l’orange (forte courbure)."));
        body.Children.Add(coordinates);
        body.Children.Add(LiveryRow(LiveryButton("Appliquer le réseau", () => Run(() => Set(ReadPanel()))),
            LiveryButton("Retirer le panneau", () => Run(() => Change(draft with
            { Panels = draft.Panels.Where(panel => panel.Face != face.SelectedIndex).ToArray() }))), undoButton, redoButton));
        body.Children.Add(LiveryRow(scope, LiveryLabel("Ligne"), row, LiveryLabel("Colonne"), column, shift,
            LiveryButton("Déplacer", () => Run(Shift))));
        body.Children.Add(LiveryRow(LiveryLabel("Panneau source"), sourceFace, LiveryLabel("Bord source"), sourceEdge,
            LiveryLabel("Bord actif"), edge, order, reverseEdge));
        body.Children.Add(LiveryRow(LiveryButton("Raccorder les bords", () => Run(() =>
        {
            var other = OtherPanel();
            var current = ReadPanel();
            var activeEdge = (PanelEdge)edge.SelectedIndex;
            var otherEdge = (PanelEdge)sourceEdge.SelectedIndex;
            if (!new AutoMeshParametricPanel(current, wire).HasFullEdge(activeEdge)
                || !new AutoMeshParametricPanel(other, wire).HasFullEdge(otherEdge))
                throw new InvalidDataException("Les deux bords doivent coïncider avec un côté complet de leur contour UV.");
            var panel = current.Join(activeEdge, other, otherEdge, reverseEdge.IsChecked == true, (PanelContinuity)order.SelectedIndex);
            Set(panel);
        })), LiveryButton("Réfléchir le panneau source sur X = 0", () => Run(() =>
        {
            var panel = OtherPanel().Mirror(face.SelectedIndex);
            Set(panel with { Name = string.IsNullOrWhiteSpace(name.Text) ? panel.Name + " (symétrie)" : name.Text.Trim() });
        }))));
        body.Children.Add(LiveryRow(LiveryButton("Ouvrir une construction…", async () =>
        {
            var files = await dialog.StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Construction paramétrique du même gabarit",
                FileTypeFilter = [new("Construction JSON") { Patterns = ["*.json"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            Run(() => Change(JsonSerializer.Deserialize<ParametricConstruction>(File.ReadAllBytes(path), format)
                ?? throw new InvalidDataException("Construction vide.")));
        }), LiveryButton("Exporter la construction…", async () =>
        {
            var file = await dialog.StorageProvider.SaveFilePickerAsync(new()
            {
                SuggestedFileName = "construction-forme-014.json",
                FileTypeChoices = [new("Construction JSON") { Patterns = ["*.json"] }]
            });
            if (file?.TryGetLocalPath() is { } path)
                Run(() =>
                {
                    ApplyEdits();
                    LiveryDelivery.Write(path, JsonSerializer.SerializeToUtf8Bytes(draft, format));
                });
        })));
        body.Children.Add(status);
        body.Children.Add(LiveryRow(LiveryButton("Enregistrer dans la session", () => Run(() =>
        {
            ApplyEdits();
            draft.Validate(target, hash, wire);
            dialog.Close(draft);
        })), LiveryButton("Fermer", () => dialog.Close())));
        face.SelectionChanged += (_, _) => Refresh();
        Refresh();
        return await dialog.ShowDialog<ParametricConstruction?>(owner);

        static StackPanel Preview(string title, Canvas preview) => new() { Children = { LiveryLabel(title), preview } };

        void Run(Action operation)
        {
            try { operation(); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException
                or ArgumentException or FormatException or OverflowException)
            {
                status.Text = ex.GetBaseException().Message;
            }
        }

        ParametricPanel OtherPanel() =>
            sourceFace.SelectedIndex != face.SelectedIndex
            && draft.Panels.FirstOrDefault(panel => panel.Face == sourceFace.SelectedIndex) is { } panel
                ? panel : throw new InvalidDataException("Choisissez un autre panneau source déjà défini.");

        ParametricPanel ReadPanel()
        {
            var values = Numbers(coordinates.Text);
            if (values.Length != 48) throw new InvalidDataException("Le réseau doit contenir 16 triplets X Y Z.");
            var panel = new ParametricPanel(face.SelectedIndex, name.Text?.Trim() ?? "", source.Text?.Trim() ?? "",
                values.Chunk(3).Select(value => new PanelControl(value[0], value[1], value[2])).ToArray(), reverse.IsChecked == true);
            panel.Validate();
            return panel;
        }

        void Shift()
        {
            var panel = ReadPanel();
            var delta = Numbers(shift.Text);
            if (delta.Length != 3) throw new InvalidDataException("Saisissez les trois composantes du déplacement.");
            var r = (int)(row.Value ?? 1) - 1;
            var c = (int)(column.Value ?? 1) - 1;
            var offset = new Vector3(delta[0], delta[1], delta[2]);
            for (var i = 0; i < panel.Controls.Length; i++)
            {
                var selected = scope.SelectedIndex switch
                {
                    0 => i / 4 == r && i % 4 == c,
                    1 => i / 4 == r,
                    2 => i % 4 == c,
                    _ => true
                };
                if (selected) panel.Controls[i] = PanelControl.From(panel.Controls[i].Point + offset);
            }
            Set(panel);
        }

        void Set(ParametricPanel panel) => Change(draft with
        { Panels = [.. draft.Panels.Where(other => other.Face != panel.Face), panel] });

        void ApplyEdits()
        {
            if (!string.IsNullOrWhiteSpace(coordinates.Text)
                || !string.IsNullOrWhiteSpace(name.Text) || !string.IsNullOrWhiteSpace(source.Text))
                Set(ReadPanel());
        }

        void Change(ParametricConstruction next)
        {
            next.Validate(target, hash, wire);
            undo.Push(draft);
            redo.Clear();
            draft = next;
            Refresh();
        }

        void Restore(Stack<ParametricConstruction> from, Stack<ParametricConstruction> to)
        {
            if (!from.TryPop(out var previous)) return;
            to.Push(draft);
            draft = previous;
            Refresh();
        }

        void Refresh()
        {
            var current = draft.Panels.FirstOrDefault(panel => panel.Face == face.SelectedIndex);
            name.Text = current?.Name ?? "";
            source.Text = current?.Source ?? "";
            reverse.IsChecked = current?.ReverseNormal ?? false;
            coordinates.Text = current == null ? "" : string.Join(Environment.NewLine, current.Controls.Chunk(4)
                .Select(line => string.Join("    ", line.Select(point => FormattableString.Invariant($"{point.X:R} {point.Y:R} {point.Z:R}")))));
            undoButton.IsEnabled = undo.Count > 0;
            redoButton.IsEnabled = redo.Count > 0;
            status.Text = $"{draft.Panels.Length} panneau(x) documenté(s).";
            DrawAtlas();
            foreach (var projection in projections) projection.Children.Clear();
            if (current == null) return;
            try
            {
                var surface = new AutoMeshParametricPanel(current, wire);
                for (var i = 0; i < projections.Length; i++) DrawSurface(projections[i], i, surface, current.Controls);
            }
            catch (InvalidDataException ex) { status.Text = ex.Message; }
        }

        void DrawAtlas()
        {
            atlas.Children.Clear();
            if (face.SelectedIndex < 0) return;
            var scale = .94 * Math.Min(atlas.Width / wire.Width, atlas.Height / wire.Height);
            var offset = new Vector2((float)(atlas.Width - scale * wire.Width), (float)(atlas.Height - scale * wire.Height)) / 2;
            for (var i = 0; i < wire.Faces.Length; i++)
            {
                var vertices = wire.Faces[i].Boundary.Select(index => PointAt(offset + (float)scale * wire.Vertices[index])).ToArray();
                atlas.Children.Add(new Polygon { Points = new Points(vertices), Stroke = i == face.SelectedIndex ? Brushes.Cyan : Brushes.DimGray,
                    StrokeThickness = i == face.SelectedIndex ? 1.5 : .6 });
            }
        }

        static float[] Numbers(string? value) => (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(text => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
                || float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out result)
                    ? result : throw new FormatException("Une coordonnée n’est pas un nombre valide.")).ToArray();
    }

    private static Point PointAt(Vector2 p) => new(p.X, p.Y);

    private static void DrawSurface(Canvas canvas, int plane, AutoMeshParametricPanel surface, PanelControl[] controls)
    {
        var cage = controls.Select(control => Project(control.Point)).ToArray();
        var min = cage.Aggregate(Vector2.Min);
        var max = cage.Aggregate(Vector2.Max);
        var span = Vector2.Max(max - min, new Vector2(.0001f));
        var scale = (float)Math.Min((canvas.Width - 16) / span.X, (canvas.Height - 16) / span.Y);
        var offset = new Vector2((float)canvas.Width, (float)canvas.Height) / 2 - scale * (max + min) / 2;
        for (var i = 0; i < cage.Length; i++)
        {
            if (i % 4 != 3) Draw(cage[i], cage[i + 1], Brushes.DimGray, .75);
            if (i < 12) Draw(cage[i], cage[i + 4], Brushes.DimGray, .75);
        }
        for (var axis = 0; axis < 2; axis++)
        for (var section = 0; section <= 8; section++)
        for (var j = 0; j < 20; j++)
        {
            var a = At(j / 20f);
            var b = At((j + 1) / 20f);
            var curvature = MathF.Abs(At((j + .5f) / 20).MeanCurvature);
            var amount = float.IsFinite(curvature) ? Math.Clamp(curvature / 12, 0, 1) : 1;
            var color = Color.FromRgb((byte)(45 + 210 * amount), (byte)(213 - 81 * amount), (byte)(227 - 185 * amount));
            Draw(Project(a.Point), Project(b.Point), new SolidColorBrush(color), 1.25);

            PanelSample At(float t) => surface.Sample(axis == 0 ? new(t, section / 8f) : new(section / 8f, t));
        }

        Vector2 Project(Vector3 point) => plane switch { 0 => new(point.X, -point.Z), 1 => new(point.Z, -point.Y), _ => new(point.X, -point.Y) };
        void Draw(Vector2 a, Vector2 b, IBrush brush, double width) =>
            canvas.Children.Add(new Line { StartPoint = PointAt(offset + scale * a), EndPoint = PointAt(offset + scale * b),
                Stroke = brush, StrokeThickness = width });
    }
}
