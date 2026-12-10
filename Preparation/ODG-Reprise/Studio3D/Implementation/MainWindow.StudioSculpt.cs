// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task ShowStudioSculpt(Document document, LiveryProject project, LiveryObjMesh original)
    {
        if (original.Source is not { CanSculpt: true } source || project.Model is not { } binding) return;
        var dialog = LiveryDialog("Sculpture de surface", out var body);
        dialog.Width = 1100;
        dialog.Height = 800;
        var scene = new ShowroomScene(Exposure: .45f, Floor: false, Finish: ShowroomFinish.Satin);
        var view = new Grid { Height = 535 };
        var tools = new ComboBox { ItemsSource = new[] { "Lisser", "Relever", "Creuser", "Aplanir" }, SelectedIndex = 0 };
        var radius = new NumericUpDown { Minimum = .1m, Maximum = decimal.MaxValue, Value = 50, Width = 95 };
        var intensity = new Slider { Minimum = .01, Maximum = 1, Value = .35, Width = 130 };
        var status = LiveryLabel("");
        var reference = new Image { IsHitTestVisible = false, Stretch = Stretch.Uniform, Opacity = .38 };
        var opacity = new Slider { Minimum = 0, Maximum = 1, Value = reference.Opacity, Width = 135 };
        opacity.PropertyChanged += (_, change) => { if (change.Property == Slider.ValueProperty) reference.Opacity = opacity.Value; };
        var draft = new List<StudioSculptStroke>();
        var undone = new Stack<StudioSculptStroke>();
        var samples = new List<StudioSculptDab>();
        var pending = Array.Empty<byte>();
        var mesh = original;
        LiveryPreviewControl? preview = null;
        LiveryCamera? orbit = null;
        IPointer? pointer = null;
        var busy = false;
        using var lifetime = new CancellationTokenSource();
        dialog.Closed += (_, _) => { lifetime.Cancel(); preview?.Dispose(); (reference.Source as Bitmap)?.Dispose(); };
        dialog.Closing += (_, e) => { if (busy) e.Cancel = true; };
        var undo = new Button { Content = "Annuler la passe", IsEnabled = false };
        var redo = new Button { Content = "Rétablir la passe", IsEnabled = false };
        var apply = LiveryButton("Appliquer au projet", () => { if (!busy && pending.Length > 0) dialog.Close(pending); });
        apply.IsEnabled = false;
        undo.Click += async (_, _) =>
        {
            if (busy || draft.Count == 0) return;
            var old = draft[^1];
            draft.RemoveAt(draft.Count - 1);
            if (await DrawDraft()) undone.Push(old);
            else draft.Add(old);
            UpdateActions();
        };
        redo.Click += async (_, _) =>
        {
            if (busy || undone.Count == 0) return;
            var stroke = undone.Pop();
            draft.Add(stroke);
            if (!await DrawDraft())
            {
                draft.RemoveAt(draft.Count - 1);
                undone.Push(stroke);
            }
            UpdateActions();
        };
        body.Children.Add(LiveryRow(tools, LiveryLabel("Rayon en mm"), radius, LiveryLabel("Intensité"), intensity));
        body.Children.Add(LiveryRow(LiveryButton("Superposer une référence…", OpenReference),
            LiveryLabel("Opacité"), opacity, LiveryButton("Retirer la référence", ClearReference)));
        body.Children.Add(view);
        body.Children.Add(LiveryLabel("Glisser gauche pour sculpter · molette pour zoomer · bouton milieu pour tourner."));
        body.Children.Add(LiveryRow(undo, redo, apply, LiveryButton("Fermer", () => { if (!busy) dialog.Close(); })));
        body.Children.Add(status);
        RefreshViewport();
        var confirmed = await dialog.ShowDialog<byte[]?>(this);
        if (confirmed is not { Length: > 0 } || document.Livery != project || !ReferenceEquals(_viewModel?.Document, document)) return;
        try
        {
            var atlases = document.StudioAtlases;
            var staged = await Task.Run(() =>
            {
                var path = VehicleUvAdaptation.StoreGlb(confirmed);
                var model = StudioModel.Read(path);
                var corrected = model.Mesh(binding.UvSet ?? 0,binding.Material,binding.UvConfirmed);
                var updated = project with { Model = binding with { Path = Path.GetFileName(path), Sha256 = corrected.Sha256 } };
                var package = model.Package();
                var rebased = atlases == null ? null : atlases with
                {
                    Others = atlases.Others.Select(atlas =>
                    {
                        var atlasDoc = atlas.Open();
                        var newModel = atlas.Model with
                        {
                            Path = Path.GetFileName(path),
                            Sha256 = model.BindingHash(atlas.Model.UvSet!.Value, atlas.Model.Material, true)
                        };
                        atlasDoc.Livery = atlasDoc.Livery! with { Model = newModel };
                        return StudioAtlas.Capture(atlasDoc,atlas.Id,atlasDoc.EmbeddedUvProfile);
                    }).ToArray()
                };
                return (updated,corrected,package,rebased,path);
            });
            if (document.Livery != project || document.StudioAtlases != atlases || !ReferenceEquals(_viewModel?.Document,document)) return;
            var asset = WorkshopAsset.Read(staged.path,"Studio 3D · sculpture native");
            if (project.Game == "studio3d") _workshopCatalog.SaveModel(staged.updated,asset);
            else _workshopCatalog.SavePreparedModel(staged.updated,staged.package,asset);
            UpdateLiveryBinding(document,staged.updated,"Sculpter la surface",staged.package,null,keepUvProfile:true,replacementAtlases:staged.rebased);
            _liveryMesh = staged.corrected;
            _liveryMeshDocument = document.OdlId;
            OpenWorkshopPreview(document,staged.updated,staged.corrected,_workshopLayout);
        }
        catch (Exception ex) { await OdlMessage("Sculpture de surface",ex.GetBaseException().Message); }

        void RefreshViewport()
        {
            orbit = preview?.Camera ?? orbit;
            preview?.Dispose();
            view.Children.Clear();
            var active = new LiveryPreviewControl(mesh,project.Zones,showroom:true);
            preview = active;
            active.SetWorkshopPicking(true);
            active.SetScene(scene);
            if (orbit.HasValue) active.UseStudioCamera(orbit.Value,scene);
            view.Children.Add(active.AttachGpu());
            view.Children.Add(active);
            view.Children.Add(reference);
            active.AddHandler(InputElement.PointerPressedEvent,Start,RoutingStrategies.Tunnel);
            active.AddHandler(InputElement.PointerMovedEvent,Move,RoutingStrategies.Tunnel);
            active.AddHandler(InputElement.PointerReleasedEvent,Finish,RoutingStrategies.Tunnel);
            active.PointerCaptureLost += (_, _) => { pointer = null; samples.Clear(); };

            void Start(object? _,PointerPressedEventArgs e)
            {
                if (!e.GetCurrentPoint(active).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                if (busy) return;
                samples.Clear();
                pointer = e.Pointer;
                pointer.Capture(active);
                Append(e);
            }
            void Move(object? _,PointerEventArgs e)
            {
                if (pointer != e.Pointer) return;
                e.Handled = true;
                Append(e);
            }
            async void Finish(object? _,PointerReleasedEventArgs e)
            {
                if (pointer != e.Pointer) return;
                e.Handled = true;
                var stroke = samples.ToArray();
                pointer = null;
                e.Pointer.Capture(null);
                if (stroke.Length == 0 || busy) return;
                var item = new StudioSculptStroke(stroke,(StudioSculptTool)tools.SelectedIndex,(float)(radius.Value ?? 50) / 1000,(float)intensity.Value);
                draft.Add(item);
                if (await DrawDraft()) undone.Clear();
                else draft.RemoveAt(draft.Count - 1);
                UpdateActions();
            }
            void Append(PointerEventArgs e)
            {
                var p = e.GetPosition(active);
                if (active.SurfaceRayFrame()?.Hit(new((float)p.X,(float)p.Y)) is not { } hit) return;
                var r = (float)(radius.Value ?? 50) / 1000;
                if (samples.Count > 0 && Vector3.DistanceSquared(samples[^1].Position,hit.Position) < r*r*.04f) return;
                samples.Add(new(mesh.Faces[hit.Face].SourceTriangle,hit.Position));
            }
        }

        async Task<bool> DrawDraft()
        {
            busy = true;
            UpdateActions();
            try
            {
                status.Text = "Calcul des normales et contrôle des faces…";
                var strokes = draft.ToArray();
                var result = await Task.Run(() =>
                {
                    var edited = source.Sculpt(strokes,lifetime.Token);
                    return edited == null ? (null,original) : (edited,StudioModel.ReadAdaptation(edited.Bytes)
                        .Mesh(binding.UvSet ?? 0,binding.Material,binding.UvConfirmed));
                },lifetime.Token);
                if (result.Item1 == null && strokes.Length > 0)
                {
                    status.Text = "Aucun sommet modifiable dans la zone. Vérifiez le rayon et les surfaces mesurées.";
                    return false;
                }
                pending = result.Item1?.Bytes ?? [];
                mesh = result.Item2;
                RefreshViewport();
                status.Text = result.Item1 == null ? "" : $"{result.Item1.Vertices:N0} sommets modifiés. Les autres passes restent annulables.";
                return true;
            }
            catch (Exception ex) { status.Text = ex.GetBaseException().Message; return false; }
            finally { busy = false; UpdateActions(); }
        }

        void UpdateActions()
        {
            apply.IsEnabled = !busy && pending.Length > 0;
            undo.IsEnabled = !busy && draft.Count > 0;
            redo.IsEnabled = !busy && undone.Count > 0;
        }

        async void OpenReference()
        {
            var files = await dialog.StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Image de référence à aligner manuellement",
                FileTypeFilter = [new("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"] }]
            });
            if (lifetime.IsCancellationRequested || files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            try
            {
                using var stream = File.OpenRead(path);
                var next = Bitmap.DecodeToWidth(stream, 1600);
                ClearReference();
                reference.Source = next;
                status.Text = "Alignez la vue du modèle sur la référence avec les commandes de caméra.";
            }
            catch (Exception ex) { status.Text = ex.GetBaseException().Message; }
        }

        void ClearReference()
        {
            var previous = reference.Source as Bitmap;
            reference.Source = null;
            previous?.Dispose();
        }
    }
}
