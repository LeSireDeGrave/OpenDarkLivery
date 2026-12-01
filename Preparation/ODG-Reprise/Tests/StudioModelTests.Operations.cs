// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static async Task RunGpuOperations(MainWindow window, Document document, LiveryObjMesh mesh, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var (layer, marker) = document.Layers.SelectMany(layer => layer.Shapes.OfType<RectangleShape>().Select(shape => (layer, shape))).First();
        var project = document.Livery!;
        var edit = (Task)Call("EditLiveryContinuity", document, project, mesh, layer, marker, null, VectorColor.Parse("#ED7932"), null)!;
        var tool = window.FindControl<ContentControl>("WorkshopOperation")!;
        var route = await Until(() => tool.GetVisualDescendants().OfType<LiveryPreviewControl>().SingleOrDefault());
        var camera = new LiveryCamera(MathF.PI, -MathF.PI / 2, 2.6f, Vector2.Zero);
        route.LockRouteView(camera, 1001, 521);
        var hardware = await Until(() => route.GpuMetrics);
        Assert.False(hardware.Software);
        Assert.Equal((1001, 521), (hardware.FrameSize.Width, hardware.FrameSize.Height));
        Assert.Null(route.RouteFrame);
        var visibility = await route.CaptureRouteVisibility(CancellationToken.None);
        Assert.Equal(camera, visibility.Camera);
        Assert.Contains(visibility.FaceIndices, i => i >= 0 && mesh.Faces[i].Surface == "BodyHood");
        route.SetForceSoftware(true);
        var fallback = await Until(() => route.RouteFrame);
        Assert.Equal((visibility.Width, visibility.Height, visibility.Camera), (fallback.Width, fallback.Height, fallback.Camera));
        Assert.Null(route.GpuMetrics);
        Click(tool, "Annuler");
        await edit;

        Call("OnNavigation3dClick", null, new RoutedEventArgs());
        var settings = await Until(() => window.OwnedWindows.SingleOrDefault(child => child.Title == "Navigation 3D"));
        var layout = window.FindControl<DockWorkspace>("DockShell")!.Layout;
        var inverted = settings.GetLogicalDescendants().OfType<CheckBox>().Single(check => Equals(check.Content, "Inverser la rotation X"));
        inverted.IsChecked = true;
        Assert.True(layout.Navigation3d.InvertRotationX);
        Click(settings, "Rétablir les réglages par défaut");
        Assert.Equal(Navigation3dPreferences.Default, layout.Navigation3d);
        settings.Close();

        var page = document.PageBounds;
        var from = new LiveryZone("Départ", .05, .1, .4, .8, false);
        var to = new LiveryZone("Arrivée", .55, .1, .4, .8, false);
        document.Livery = project with { Zones = [from, to], Symmetries = [] };
        marker.MoveTo(page.MinX + page.Width * .25, page.MinY + page.Height * .5);
        var stored = ShapeStateCapture.Capture(marker);
        var edits = document.History.UndoCount;
        ((SelectionService)typeof(MainWindow).GetField("_selectionService", flags)!.GetValue(window)!).ReplaceSelection([marker]);
        Call("OnLiverySymmetry", null, new RoutedEventArgs());
        var dialog = await Until(() => window.OwnedWindows.SingleOrDefault(child => child.Title == "Placement entre zones symétriques"));
        Click(dialog, "Prévisualiser en 3D");
        var symmetry = await Until(() => dialog.GetVisualDescendants().OfType<LiveryPreviewControl>().SingleOrDefault());
        var rendered = await Until(() => symmetry.GpuMetrics);
        Assert.False(rendered.Software);
        Assert.True(stored.StateEquals(ShapeStateCapture.Capture(marker)));
        Assert.Equal(edits, document.History.UndoCount);
        Assert.Empty(document.Livery.Symmetries!);
        File.WriteAllLines(Path.Combine(output, "operations-3d.txt"), [hardware.ToString(), rendered.ToString()]);
        dialog.Close();

        object? Call(string method, params object?[] values) => typeof(MainWindow).GetMethod(method, flags)!.Invoke(window, values);
        static void Click(Control root, string caption) => root.GetLogicalDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, caption)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static async Task<T> Until<T>(Func<T?> find) where T : class
        {
            for (var i = 0; i < 250; i++)
            {
                if (find() is { } result) return result;
                await Task.Delay(50);
            }
            throw new InvalidOperationException("La vue attendue n’a pas été présentée.");
        }
    }
}
