// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;
using ScreenPoint = Avalonia.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Action<ShapeBounds>? _refreshRasterWorkshop;
    private Action<StudioAtlas, Document, RasterDraft, ShapeBounds>? _refreshSurfaceAtlas;
    private Action? _cancelSurfaceAtlasPreviews;
    private Action? _cancelSurfaceStroke;
    private bool _surfacePaintEnabled;
    private bool SurfaceRasterEnabled => _surfacePaintEnabled && !_surfaceDecorationEnabled
        && _activeWorkshop3d is { IsEffectivelyVisible: true, CanPaintSurface: true }
        && RasterToolsAvailable && !RasterSelectionTool;

    private sealed record SurfaceTarget(StudioAtlas? Atlas, int Width, int Height, RasterGesture Gesture,
        Func<SKRect, bool, IEnumerable<(int X, int Y, SKPoint Screen)>> Project,
        Func<WorkshopSurfaceHit, (int X, int Y)?> Pixel);

    private Action ConnectSurfacePaint(Document document, LiveryProject project, LiveryObjMesh mesh, LiveryPreviewControl view,
        Panel actions, TextBlock message)
    {
        if (project.Model is not { UvConfirmed: true } || !mesh.HasActiveUvs) return () => { };
        view.SurfaceDrawingAvailable = true;
        var enabled = new CheckBox { Content = "Peindre sur la carrosserie", IsChecked = _surfacePaintEnabled };
        var mode = new ComboBox { ItemsSource = new[] { "Surfaces visibles", "Une pièce par geste", "Pièces sélectionnées" }, SelectedIndex = 0 };
        var sizeMode = new ComboBox { ItemsSource = new[] { "Diamètre à l’écran", "Diamètre sur la surface (texels)" }, SelectedIndex = 0 };
        var symmetry = new CheckBox { Content = "Peinture symétrique", IsEnabled = project.Symmetries is { Length: > 0 } };
        var pieces = new HashSet<(int Material, string Object, string Surface)>();
        var detail = LiveryLabel("Clic gauche pour peindre · bouton du milieu pour tourner · bouton droit pour déplacer · molette pour zoomer.");
        var resetPieces = LiveryButton("Effacer les pièces sélectionnées", () => { pieces.Clear(); DescribePieces(); });
        var paintMenu = ShowroomMenu("Peinture 3D", new StackPanel
        {
            Spacing = 6, Children = { enabled, mode, sizeMode, symmetry, resetPieces, detail }
        });
        actions.Children.Add(paintMenu);
        ToolTip.SetTip(paintMenu, "Utilise les outils et réglages de peinture de l’atelier. Maj ajoute une pièce, Alt la retire.");
        if (enabled.IsChecked == true) view.WarmSurfacePicking();
        void DescribePieces() => detail.Text = $"{pieces.Count} pièce(s) sélectionnée(s) · Maj + clic ajoute, Alt + clic retire.";
        void Status(string text) { RasterStatus(text); message.Text = text; }
        enabled.IsCheckedChanged += (_, _) =>
        {
            _surfacePaintEnabled = enabled.IsChecked == true;
            if (_surfacePaintEnabled) { view.WarmSurfacePicking(); paintMenu.Flyout?.Hide(); }
            else { _cancelSurfaceStroke?.Invoke(); view.SetSurfaceOutline([]); }
            UpdateShellContext();
            Status(_surfacePaintEnabled ? "Carrosserie · choisissez un outil de peinture pour peindre." : "Navigation et sélection 3D.");
        };
        symmetry.IsCheckedChanged += (_, _) =>
        {
            if (symmetry.IsChecked == true && mode.SelectedIndex != 0)
                Status("La duplication symétrique suit les pièces autorisées du mode actif.");
        };

        var targets = new List<SurfaceTarget>();
        IPointer? pointer = null;
        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
        SurfacePaintProjection? projector = null;
        var originalState = document.StudioAtlases;
        WorkshopSurfaceHit? initial = null;
        SKPoint start = default;
        SKPoint? lastGradient = null;
        var shared = false;
        var gestureTool = RasterTool.None;
        var cachedRay = default((LiveryCamera Camera, int Width, int Height)?);
        void Cancel(bool committed)
        {
            clock.Stop();
            if (_cancelSurfaceStroke == CancelCurrent) _cancelSurfaceStroke = null;
            var old = pointer;
            pointer = null;
            if (targets.Any(target => target.Atlas != null && target.Gesture.DraftBounds != null))
                _cancelSurfaceAtlasPreviews?.Invoke();
            targets.Clear();
            view.SetSurfaceOutline([]);
            view.SurfaceEditing = false;
            old?.Capture(null);
            if (!committed) CancelRasterGesture();
        }
        void CancelCurrent() => Cancel(false);

        void Press(object? sender, PointerPressedEventArgs args)
        {
            var point = args.GetCurrentPoint(view);
            if (!point.Properties.IsLeftButtonPressed || point.Properties.IsRightButtonPressed
                || !SurfaceRasterEnabled || document.Livery is not { } current || current.Model != project.Model) return;
            args.Handled = true;
            if (pointer != null || _rasterPointer != null || _odlIoBusy) return;
            try
            {
                if (view.SurfaceRayFrame() is not { } ray)
                { Status("Préparation du maillage pour la peinture 3D."); return; }
                initial = ray.Hit(Screen(point.Position));
                if (args.KeyModifiers.HasFlag(KeyModifiers.Shift) || args.KeyModifiers.HasFlag(KeyModifiers.Alt))
                {
                    if (initial is { } part)
                    {
                        if (args.KeyModifiers.HasFlag(KeyModifiers.Alt)) pieces.Remove(Piece(part));
                        else pieces.Add(Piece(part));
                        DescribePieces();
                        Status(detail.Text!);
                    }
                    return;
                }
                if (initial is not { } hit) return;
                if (mode.SelectedIndex == 2 && pieces.Count == 0) { Status("Sélectionnez les pièces avec Maj + clic."); return; }
                gestureTool = _rasterTool;
                shared = false;
                originalState = document.StudioAtlases;
                start = Screen(point.Position);
                lastGradient = null;
                var key = (ray.Camera, ray.Width, ray.Height);
                if (projector == null || cachedRay != key)
                {
                    projector = new(mesh, ray.Camera, ray.Width, ray.Height);
                    cachedRay = key;
                }
                if (hit.Uv == null && originalState?.Others.All(atlas => atlas.Model.Material != hit.Material) != false)
                { Status("La pièce visible n’a pas d’atlas éditable associé."); return; }
                var brush = _rasterBrush;
                if (sizeMode.SelectedIndex == 1 && hit.Uv != null)
                {
                    var size = RasterSize(current);
                    brush = brush with { Diameter = SurfaceDiameter(ray.Hit, start, hit, size, brush.Diameter) };
                }
                var readymade = new List<(StudioAtlas? Atlas, Document Doc, LiveryProject Project, LiveryObjMesh Bound)> { (null, document, current, mesh) };
                if (_rasterScope != RasterPaintScope.Selection && mesh.Source is { } model)
                    foreach (var atlas in originalState?.Others ?? [])
                    {
                        var detached = atlas.Open();
                        var meshes = _atlasMeshes.GetOrCreateValue(model);
                        if (!meshes.TryGetValue(atlas.Model.Sha256, out var cached) || !cached.TryGetTarget(out var bound))
                        {
                            bound = model.Mesh(atlas.Model.UvSet!.Value, atlas.Model.Material);
                            meshes[bound.Sha256] = new(bound);
                        }
                        readymade.Add((atlas, detached, detached.Livery!, bound));
                    }
                foreach (var (atlas, targetDoc, targetProject, bound) in readymade)
                {
                    var target = CreateTarget(atlas, targetDoc, targetProject, bound, brush, ray.Hit);
                    if (target != null) targets.Add(target);
                }
                if (targets.Count == 0) { Cancel(false); return; }
                Status("");
                view.Focus();
                if (gestureTool == RasterTool.Bucket)
                {
                    foreach (var target in targets)
                        if (target.Pixel(hit) is { } seed)
                        {
                            RasterMemoryBudget.Ensure((long)target.Width * target.Height * 8);
                            var surface = new byte[checked(target.Width * target.Height)];
                            foreach (var (x, y, _) in target.Project(new(0, 0, ray.Width, ray.Height), true))
                                surface[y * target.Width + x] = 255;
                            target.Gesture.Stroke.Bucket(seed.X, seed.Y, _rasterTolerance, (x, y) => surface[y * target.Width + x] != 0);
                        }
                    Finish();
                    return;
                }
                pointer = args.Pointer;
                view.SurfaceEditing = true;
                _cancelSurfaceStroke = CancelCurrent;
                pointer.Capture(view);
                if (RasterDabTool) Dab(start, RasterPressure(point));
                if (gestureTool == RasterTool.Spray) clock.Start();
            }
            catch (Exception error) { Cancel(false); Status(error.GetBaseException().Message); }
        }

        SurfaceTarget? CreateTarget(StudioAtlas? atlas, Document targetDoc, LiveryProject targetProject, LiveryObjMesh bound,
            RasterBrush brush, Func<SKPoint, WorkshopSurfaceHit?> ray)
        {
            var size = RasterSize(targetProject);
            RasterMemoryBudget.Ensure((long)size.Width * size.Height * 4);
            var uvCoverage = atlas == null ? GetUvCoverage(document, targetProject, size)
                : RasterUvCoverage.Load(targetDoc, targetProject, bound, size.Width, size.Height);
            if (uvCoverage?.UsesMesh != true) return null;
            var coordinates = atlas == null ? null : atlas.Model;
            (Vector2 A, Vector2 B, Vector2 C)? Uvs(int i, bool limitArea = false)
            {
                var f = mesh.Faces[i];
                var name = WorkshopSurfacePicking.SurfaceName(mesh, i);
                var piece = (f.Material, name, f.Surface);
                if ((mode.SelectedIndex == 1 || limitArea && mode.SelectedIndex != 2) && initial is { } hit && piece != Piece(hit)) return null;
                if (mode.SelectedIndex == 2 && !pieces.Contains(piece)) return null;
                if (coordinates == null)
                    return f.ActiveUv ? (mesh.Uvs[f.A.Uv], mesh.Uvs[f.B.Uv], mesh.Uvs[f.C.Uv]) : null;
                return f.Material == coordinates.Material && f.SourceTriangle >= 0
                    ? mesh.Source!.PaintTriangleUvs(f.SourceTriangle, coordinates.UvSet!.Value) : null;
            }

            IEnumerable<(int X, int Y, SKPoint Screen)> Pixels(SKRect area, bool limitArea)
            {
                foreach (var sample in projector!.Pixels(area, size.Width, size.Height, index => Uvs(index, limitArea), ray))
                {
                    if (uvCoverage.IsShared(sample.X, sample.Y)) { shared = true; continue; }
                    yield return sample;
                    if (symmetry.IsChecked == true && mode.SelectedIndex == 0 && !limitArea && atlas == null
                        && Mirror(targetProject, size, sample.X, sample.Y) is { } mirror && (mirror.X != sample.X || mirror.Y != sample.Y)
                        && uvCoverage.Pixels[mirror.Y * size.Width + mirror.X] != 0)
                    {
                        if (uvCoverage.IsShared(mirror.X, mirror.Y)) { shared = true; continue; }
                        yield return (mirror.X, mirror.Y, sample.Screen);
                    }
                }
            }
            IEnumerable<(int X, int Y, SKPoint Screen)> Disc(SKPoint center, double radius) =>
                Pixels(new(center.X - (float)radius, center.Y - (float)radius,
                    center.X + (float)radius, center.Y + (float)radius), false);
            (int X, int Y)? Pixel(WorkshopSurfaceHit hit) => Uvs(hit.Face) is { } uv
                ? Texel(WorkshopSurfacePicking.Blend(uv.A, uv.B, uv.C, hit.Barycentric), size) : null;
            (int X, int Y)? Center(SKPoint p) => ray(p) is { } hit ? Pixel(hit) : null;
            RasterGesture? gesture;
            if (atlas == null)
            {
                if (!BeginRasterStroke(document, targetProject, size, brush, Disc, Center)) return null;
                gesture = _rasterGesture;
            }
            else
            {
                // Profiles and protection for an inactive atlas come from its detached document.
                var coverage = ProtectRasterScope(targetDoc, targetProject, size, uvCoverage.Pixels);
                if (_limitToPaintable)
                {
                    var mask = KnownPaintableSurfaces(targetDoc, targetProject);
                    if (mask == null) return null;
                    coverage = PaintableIntersection(coverage, mask);
                }
                var layer = targetDoc.Layers.LastOrDefault(l => l.IsVisible && !l.IsLocked && targetProject.IsRasterLayer(l.Id)
                    && targetProject.Settings(l).Raster is { } raster && (raster.Width, raster.Height) == size);
                if (layer == null && gestureTool is RasterTool.Eraser or RasterTool.Smudge) return null;
                gesture = CreateRasterGesture(targetDoc, targetProject, size, layer, coverage, brush, Disc, Center);
            }
            (int X, int Y, SKPoint Screen)[]? areaCache = null;
            var canCacheArea = (long)size.Width * size.Height * 24 < RasterMemoryBudget.CurrentBudget() / 4;
            IEnumerable<(int X, int Y, SKPoint Screen)> Area(SKRect bounds, bool limited) =>
                limited && canCacheArea ? areaCache ??= Pixels(bounds, true).ToArray() : Pixels(bounds, limited);
            return gesture == null ? null : new(atlas, size.Width, size.Height, gesture, Area, Pixel);
        }

        void Dab(SKPoint point, double pressure)
        {
            foreach (var target in targets)
            {
                target.Gesture.Stroke.Move(point, pressure);
                RequestSurfaceDraft(target);
            }
            if (shared) Status("UV partagés · les pixels ambigus sont protégés.");
        }

        void RequestSurfaceDraft(SurfaceTarget target)
        {
            if (target.Atlas == null) RequestRasterPreview(target.Gesture);
            else
            {
                if (PublishRasterPreview(target.Gesture) is { } changed)
                    _refreshSurfaceAtlas?.Invoke(target.Atlas, target.Gesture.Document, target.Gesture.RasterDraft, changed);
            }
        }

        void Move(object? sender, PointerEventArgs args)
        {
            if (!SurfaceRasterEnabled) { view.SetSurfaceOutline([]); return; }
            var at = args.GetCurrentPoint(view);
            if (at.Properties.IsRightButtonPressed || at.Properties.IsMiddleButtonPressed) { view.SetSurfaceOutline([]); return; }
            try
            {
                if (view.SurfaceRayFrame() is { } ray && RasterDabTool)
                {
                    var center = Screen(at.Position);
                    var radius = _rasterBrush.Diameter * .5;
                    if (sizeMode.SelectedIndex == 1 && ray.Hit(center) is { Uv: not null } hit && document.Livery is { } current)
                        radius = SurfaceDiameter(ray.Hit, center, hit, RasterSize(current), 2 * radius) * .5;
                    view.SetSurfaceOutline(Outline(ray.Hit, center, radius, RasterPressure(at)));
                }
                if (pointer == args.Pointer)
                {
                    args.Handled = true;
                    if (RasterDabTool)
                    {
                        foreach (var sample in args.GetIntermediatePoints(view)) Dab(Screen(sample.Position), RasterPressure(sample));
                        Dab(Screen(at.Position), RasterPressure(at));
                    }
                    else if (gestureTool == RasterTool.Gradient) UpdateGradient(Screen(at.Position));
                }
            }
            catch (Exception error) { Cancel(false); Status(error.GetBaseException().Message); }
        }

        void UpdateGradient(SKPoint end)
        {
            if (lastGradient == end) return;
            if (view.SurfaceRayFrame() is not { } ray) return;
            lastGradient = end;
            foreach (var target in targets)
            {
                target.Gesture.Stroke.ResetProjectedPreview();
                target.Gesture.Stroke.ProjectedGradient(start, end, _rasterOtherInk,
                    target.Project(new(0, 0, ray.Width, ray.Height), true));
                RequestSurfaceDraft(target);
            }
        }

        void Release(object? sender, PointerReleasedEventArgs args)
        {
            if (pointer != args.Pointer) return;
            args.Handled = true;
            try
            {
                var end = args.GetCurrentPoint(view);
                if (gestureTool == RasterTool.Gradient) UpdateGradient(Screen(end.Position));
                else foreach (var target in targets) target.Gesture.Stroke.FinishPath(Screen(end.Position), RasterPressure(end));
                Finish();
            }
            catch (Exception error) { Cancel(false); Status(error.GetBaseException().Message); }
        }

        void Finish()
        {
            var active = _rasterGesture;
            var activeEdit = active != null ? PrepareRasterChange(active) : null;
            var replacement = new Dictionary<Guid, StudioAtlas>();
            foreach (var target in targets)
                if (target.Atlas is { } atlas && PrepareRasterChange(target.Gesture) is { } apply)
                {
                    apply(true);
                    replacement.Add(atlas.Id, StudioAtlas.Capture(target.Gesture.Document, atlas.Id, target.Gesture.Document.EmbeddedUvProfile));
                }
            var before = originalState;
            var after = replacement.Count == 0 || before == null ? before
                : before with { Others = before.Others.Select(a => replacement.GetValueOrDefault(a.Id) ?? a).ToArray() };
            _rasterGesture = null;
            if (activeEdit != null || after != before)
            {
                document.History.Push(new LiveryEdit(RasterToolName(gestureTool) + " · carrosserie 3D", () => Apply(true), () => Apply(false)));
                if (activeEdit != null && active!.IsNew) SelectRasterLayer(active.Layer);
            }
            if (active?.DraftBounds is { } dirty) _refreshRasterWorkshop?.Invoke(dirty);
            if (shared) Status("UV partagés · les pixels ambigus sont protégés.");
            Cancel(true);
            RedrawShapes();
            void Apply(bool forward)
            {
                using var batch = document.DeferStateChanges();
                document.StudioAtlases = forward ? after : before;
                activeEdit?.Invoke(forward);
                if (after != before) document.NotifyModified();
            }
        }

        clock.Tick += (_, _) =>
        {
            if (pointer == null) { clock.Stop(); return; }
            try
            {
                foreach (var target in targets) { target.Gesture.Stroke.Air(); RequestSurfaceDraft(target); }
            }
            catch (Exception error) { Cancel(false); Status(error.GetBaseException().Message); }
        };
        void Lost(object? sender, PointerCaptureLostEventArgs args) { if (pointer == args.Pointer) Cancel(false); }
        void Leave(object? sender, PointerEventArgs args) => view.SetSurfaceOutline([]);
        view.Focusable = true;
        view.AddHandler(InputElement.PointerPressedEvent, Press, RoutingStrategies.Tunnel);
        view.AddHandler(InputElement.PointerMovedEvent, Move, RoutingStrategies.Tunnel);
        view.AddHandler(InputElement.PointerReleasedEvent, Release, RoutingStrategies.Tunnel);
        view.PointerCaptureLost += Lost;
        view.PointerExited += Leave;
        return () =>
        {
            if (pointer != null) Cancel(false);
            view.RemoveHandler(InputElement.PointerPressedEvent, Press);
            view.RemoveHandler(InputElement.PointerMovedEvent, Move);
            view.RemoveHandler(InputElement.PointerReleasedEvent, Release);
            view.PointerCaptureLost -= Lost;
            view.PointerExited -= Leave;
        };
    }

    private static (int Material, string Object, string Surface) Piece(WorkshopSurfaceHit hit) => (hit.Material, hit.Object, hit.Surface);
    private static SKPoint Screen(ScreenPoint point) => new((float)point.X, (float)point.Y);
    private static (int X, int Y) Texel(Vector2 uv, (int Width, int Height) size) =>
        (Math.Clamp((int)(uv.X * size.Width), 0, size.Width - 1), Math.Clamp((int)(uv.Y * size.Height), 0, size.Height - 1));

    private static double SurfaceDiameter(Func<SKPoint, WorkshopSurfaceHit?> hitAt, SKPoint center,
        WorkshopSurfaceHit hit, (int Width, int Height) size, double diameter)
    {
        var scale = 0d;
        var samples = 0;
        foreach (var point in new[] { new SKPoint(center.X + 1, center.Y), new SKPoint(center.X, center.Y + 1) })
            if (hitAt(point) is { Uv: { } uv } neighbour && Piece(neighbour) == Piece(hit) && neighbour.Island == hit.Island)
            {
                var delta = uv - hit.Uv!.Value;
                scale += double.Hypot(delta.X * size.Width, delta.Y * size.Height);
                samples++;
            }
        return scale > 1e-6 ? Math.Max(1, diameter * samples / scale) : diameter;
    }

    private static (ScreenPoint, ScreenPoint)[] Outline(Func<SKPoint, WorkshopSurfaceHit?> hitAt, SKPoint center, double radius, double pressure)
    {
        if (hitAt(center) == null) return [];
        radius *= Math.Sqrt(pressure);
        const int steps = 40;
        var segments = new List<(ScreenPoint, ScreenPoint)>();
        SKPoint? previous = null;
        for (var i = 0; i <= steps; i++)
        {
            var (sin, cos) = Math.SinCos(i * Math.Tau / steps);
            var point = new SKPoint(center.X + (float)(cos * radius), center.Y + (float)(sin * radius));
            if (hitAt(point) == null) { previous = null; continue; }
            if (previous is { } last) segments.Add((new(last.X, last.Y), new(point.X, point.Y)));
            previous = point;
        }
        return segments.ToArray();
    }

    private static (int X, int Y)? Mirror(LiveryProject project, (int Width, int Height) size, int x, int y)
    {
        var (u, v) = ((x + .5) / size.Width, (y + .5) / size.Height);
        (int X, int Y)? result = null;
        foreach (var pair in project.Symmetries ?? [])
        {
            var a = project.Zones.Single(z => z.Name == pair.Source);
            var b = project.Zones.Single(z => z.Name == pair.Target);
            if (Contains(b)) (a, b) = (b, a);
            if (!Contains(a)) continue;
            if (result != null) return null;
            var mapped = pair.Map(a, b, u, v);
            result = Texel(new((float)mapped.U, (float)mapped.V), size);
        }
        return result;
        bool Contains(LiveryZone zone) => u >= zone.U && v >= zone.V && u < zone.U + zone.Width && v < zone.V + zone.Height;
    }
}
