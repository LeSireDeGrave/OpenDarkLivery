// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

internal sealed partial class StudioPresentationWindow
{
    private Stopwatch? _playback;

    private Control PhotoPanel()
    {
        var panel = Panel();
        var reload = new List<Action>();
        var name = new TextBox { MinWidth = 160 };
        reload.Add(() => name.Text = _shot.Name);
        name.TextChanged += (_, _) => { if (!_refreshing) _shot = _shot with { Name = name.Text ?? "" }; };
        Field(panel, "Nom de la caméra", name);
        panel.Children.Add(Row(Button("Enregistrer", () => SaveShot()), Button("Dupliquer", () => SaveShot(true)),
            Button("Supprimer", () =>
            {
                var next = _data.Shots.Where(s => s.Id != _shot.Id).ToArray();
                if (next.Length == 0) { _status.Text = "Le studio conserve au moins une caméra."; return; }
                if (Save(_data with { Shots = next, Keys = _data.Keys.Where(k => k.Shot != _shot.Id).ToArray() }))
                    Select(next[0]);
            })));
        panel.Children.Add(Button("Relever la vue manipulée", () =>
        {
            if (_preview == null) return;
            var source = StudioShot.From(_preview.Camera);
            Select(_shot with { Azimuth = source.Azimuth, Elevation = source.Elevation, Roll = source.Roll,
                Distance = source.Distance, PanX = source.PanX, PanY = source.PanY, Focal = source.Focal,
                TrackX = source.TrackX, TrackY = source.TrackY });
        }));
        ChoiceGroup(panel, "Caméra");
        Entry("Azimut °", s => s.Azimuth, (s, x) => s with { Azimuth = x });
        Entry("Inclinaison °", s => s.Elevation, (s, x) => s with { Elevation = x });
        Entry("Roulis °", s => s.Roll, (s, x) => s with { Roll = x });
        Entry("Distance (unités du modèle)", s => s.Distance, (s, x) => s with { Distance = x }, .05m, .05m);
        Entry("Décalage X", s => s.PanX, (s, x) => s with { PanX = x }, step: .02m);
        Entry("Décalage Y", s => s.PanY, (s, x) => s with { PanY = x }, step: .02m);
        Entry("Travelling horizontal (unités)", s => s.TrackX, (s, x) => s with { TrackX = x }, step: .05m);
        Entry("Travelling vertical (unités)", s => s.TrackY, (s, x) => s with { TrackY = x }, step: .05m);
        Entry("Focale équivalente (mm)", s => s.Focal, (s, x) => s with { Focal = x }, .01m);
        Toggle("Orthographique", s => s.Orthographic, (s, x) => s with { Orthographic = x });
        Entry("Mise au point (distance)", s => s.Focus, (s, x) => s with { Focus = x }, .05m, .05m);
        Entry("Rayon d’ouverture (0 = net)", s => s.Aperture, (s, x) => s with { Aperture = x }, 0, .005m);
        Entry("Échantillons optiques", s => s.Samples, (s, x) => s with { Samples = (int)x }, 1, 1, int.MaxValue);
        Toggle("Anticrénelage", s => s.Antialias, (s, x) => s with { Antialias = x });

        ChoiceGroup(panel, "Lumière");
        Entry("Exposition EV", s => s.Exposure, (s, x) => s with { Exposure = x }, step: .1m);
        Entry("Balance des blancs K", s => s.WhiteBalance, (s, x) => s with { WhiteBalance = x }, 1, 100);
        Entry("Principale · azimut °", s => s.KeyAngle, (s, x) => s with { KeyAngle = x });
        Entry("Principale · élévation °", s => s.KeyHeight, (s, x) => s with { KeyHeight = x });
        Entry("Principale · distance (0 = directionnelle)", s => s.KeyDistance, (s, x) => s with { KeyDistance = x }, 0, .1m);
        Entry("Principale · intensité", s => s.KeyPower, (s, x) => s with { KeyPower = x }, 0, .1m);
        Entry("Principale · température K", s => s.KeyTemperature, (s, x) => s with { KeyTemperature = x }, 1, 100);
        Entry("Secondaire · azimut °", s => s.FillAngle, (s, x) => s with { FillAngle = x });
        Entry("Secondaire · élévation °", s => s.FillHeight, (s, x) => s with { FillHeight = x });
        Entry("Secondaire · distance (0 = directionnelle)", s => s.FillDistance, (s, x) => s with { FillDistance = x }, 0, .1m);
        Entry("Secondaire · intensité", s => s.FillPower, (s, x) => s with { FillPower = x }, 0, .1m);
        Entry("Secondaire · température K", s => s.FillTemperature, (s, x) => s with { FillTemperature = x }, 1, 100);
        Toggle("Ombres de contact", s => s.Shadows, (s, x) => s with { Shadows = x });
        Toggle("Reflets", s => s.Reflections, (s, x) => s with { Reflections = x });

        ChoiceGroup(panel, "Environnement");
        var backdrop = new ComboBox
        {
            ItemsSource = new[] { "Studio sombre", "Studio clair", "Garage 3D", "Extérieur 3D", "Circuit 3D", "Fond photo", "Décor importé 3D" }
        };
        reload.Add(() => backdrop.SelectedIndex = (int)_shot.Backdrop);
        backdrop.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && backdrop.SelectedIndex >= 0) Change(_shot with { Backdrop = (StudioBackdrop)backdrop.SelectedIndex });
        };
        panel.Children.Add(backdrop);
        panel.Children.Add(Row(Button("Importer un fond…", async () =>
        {
            if (await Import(StudioAssetKind.Photo, "Fond photographique", "*.png", "*.jpg", "*.jpeg") is { } asset)
                Select(_shot with { Background = asset.Id, Backdrop = StudioBackdrop.Photo });
        }), Button("Importer un HDRI…", async () =>
        {
            if (await Import(StudioAssetKind.Hdri, "Éclairage HDRI Radiance", "*.hdr") is { } asset)
                Select(_shot with { Hdri = asset.Id });
        }), Button("Retirer le HDRI", () => Select(_shot with { Hdri = null }))));
        panel.Children.Add(Button("Importer un décor 3D autorisé…", async () =>
        {
            if (await Import(StudioAssetKind.Environment, "Décor 3D autorisé", "*.glb", "*.gltf", "*.obj") is { } asset)
                Select(_shot with { Environment = asset.Id, Backdrop = StudioBackdrop.Model });
        }));

        var format = new ComboBox { ItemsSource = new[] { "PNG", "JPEG", "PNG fond transparent" }, SelectedIndex = 0 };
        panel.Children.Add(Row(format, Button("Exporter la photo…", async () =>
        {
            var jpeg = format.SelectedIndex == 1;
            var transparent = format.SelectedIndex == 2;
            var ext = jpeg ? "jpg" : "png";
            if (await FileFor("Exporter la photo", "Carrosserie." + ext, ext) is not { } target) return;
            var (width, height) = Dimensions();
            await Run(async token => await StudioVideoEncoder.WriteImage(target,
                await Capture(_shot, width, height, jpeg, transparent, token), overwrite: true, token));
        })));
        _loadPhoto = () => { foreach (var read in reload) read(); };
        return panel;

        void Change(StudioShot next) { _shot = next; ShowShot(); }
        void Entry(string title, Func<StudioShot, double> read, Func<StudioShot, double, StudioShot> change,
            decimal min = decimal.MinValue, decimal step = 1, decimal max = decimal.MaxValue)
        {
            var entry = Numeric(min, max, 0, step);
            reload.Add(() => entry.Value = (decimal)Math.Clamp(read(_shot), (double)min, (double)max));
            entry.ValueChanged += (_, _) =>
            {
                if (!_refreshing && entry.Value is { } value) Change(change(_shot, (double)value));
            };
            Field(panel, title, entry);
        }
        void Toggle(string title, Func<StudioShot, bool> read, Func<StudioShot, bool, StudioShot> change)
        {
            var input = new CheckBox { Content = title };
            reload.Add(() => input.IsChecked = read(_shot));
            input.IsCheckedChanged += (_, _) =>
            {
                if (!_refreshing) Change(change(_shot, input.IsChecked == true));
            };
            panel.Children.Add(input);
        }
    }

    private Control TimelinePanel()
    {
        var panel = Panel();
        var duration = Numeric(.0001m, decimal.MaxValue, (decimal)_data.Duration, .25m);
        var speed = Numeric(.0001m, decimal.MaxValue, 100, 5);
        var seconds = Numeric(0, decimal.MaxValue, 0, .25m);
        var fps = Numeric(.0001m, decimal.MaxValue, 24, 1);
        var crf = Numeric(0, 51, 18);
        var loop = new CheckBox { Content = "Lecture en boucle", IsChecked = _data.Loop };
        var timeline = new Slider { Minimum = 0, Maximum = _data.Duration };
        var keys = new ListBox { MinHeight = 75 };
        var transition = new ComboBox { ItemsSource = new[] { "Linéaire", "Progressive", "Coupe" }, SelectedIndex = 1 };
        var format = new ComboBox { ItemsSource = new[] { "MP4 · H.264", "WebM · VP9", "Images PNG" }, SelectedIndex = 0 };
        var encoder = Label(_ffmpeg == null ? "Encodeur externe à sélectionner" : Path.GetFileName(_ffmpeg));
        format.SelectionChanged += (_, _) =>
        {
            crf.Maximum = format.SelectedIndex == 1 ? 63 : 51;
            crf.IsEnabled = format.SelectedIndex != 2;
        };
        Field(panel, "Durée du parcours (s)", duration);
        Field(panel, "Vitesse (%)", speed);
        panel.Children.Add(loop);
        panel.Children.Add(Row(Button("Rotation 360°", () =>
        {
            var end = (double)(duration.Value ?? 6);
            var a = _shot with { Id = Guid.NewGuid(), Name = _shot.Name + " · départ" };
            var b = _shot with { Id = Guid.NewGuid(), Name = _shot.Name + " · tour complet", Azimuth = _shot.Azimuth + 360 };
            Save(_data with { Duration = end, Loop = loop.IsChecked == true, Shots = [.. _data.Shots, a, b],
                Keys = [new(a.Id, 0, StudioTransition.Linear), new(b.Id, end, StudioTransition.Linear)] });
        }), Button("Enregistrer la durée", () => SaveTiming())));
        Field(panel, "Temps de l’image clé (s)", seconds);
        panel.Children.Add(Row(transition, Button("Poser / remplacer la clé", () =>
        {
            if (!SaveShot()) return;
            var time = (double)(seconds.Value ?? 0);
            Save(_data with
            {
                Duration = (double)(duration.Value ?? 6), Loop = loop.IsChecked == true,
                Keys = [.. _data.Keys.Where(k => k.Time != time), new(_shot.Id, time, (StudioTransition)transition.SelectedIndex)]
            });
        })));
        panel.Children.Add(keys);
        panel.Children.Add(Button("Retirer la clé sélectionnée", () =>
        {
            if (keys.SelectedIndex is var index && index >= 0)
                Save(_data with { Keys = _data.Keys.Where((_, i) => i != index).ToArray() });
        }));
        _loadKeys = () =>
        {
            keys.ItemsSource = _data.Keys.Select(k => $"{k.Time:0.####} s · {_data.Shots.Single(s => s.Id == k.Shot).Name} · {k.Transition}").ToArray();
            timeline.Maximum = _data.Duration;
        };
        keys.SelectionChanged += (_, _) =>
        {
            if (keys.SelectedIndex < 0) return;
            var key = _data.Keys[keys.SelectedIndex];
            seconds.Value = (decimal)key.Time;
            timeline.Value = key.Time;
            transition.SelectedIndex = (int)key.Transition;
            Select(_data.Shots.Single(s => s.Id == key.Shot));
        };
        timeline.PropertyChanged += (_, args) =>
        {
            if (args.Property == Slider.ValueProperty) ShowTime(timeline.Value);
        };
        panel.Children.Add(timeline);
        panel.Children.Add(Row(Button("Lire", () =>
        {
            if (!SaveTiming()) return;
            StopPlayback();
            var clock = _playback = Stopwatch.StartNew();
            var factor = (double)(speed.Value ?? 100) / 100;
            RequestAnimationFrame(Advance);
            void Advance(TimeSpan ignored)
            {
                if (!ReferenceEquals(_playback, clock) || !IsVisible) return;
                var time = clock.Elapsed.TotalSeconds * factor;
                if (time > _data.Duration)
                {
                    if (loop.IsChecked == true) time %= _data.Duration;
                    else { timeline.Value = _data.Duration; StopPlayback(); return; }
                }
                timeline.Value = time;
                if (ReferenceEquals(_playback, clock)) RequestAnimationFrame(Advance);
            }
        }), Button("Arrêter", () => { StopPlayback(); ShowShot(); })));
        ChoiceGroup(panel, "Export vidéo");
        panel.Children.Add(format);
        Field(panel, "Images par seconde", fps);
        Field(panel, "Qualité CRF (plus bas = plus fidèle)", crf);
        panel.Children.Add(Row(encoder, Button("Choisir FFmpeg…", async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Sélectionner FFmpeg", AllowMultiple = false });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            {
                _ffmpeg = path;
                encoder.Text = Path.GetFileName(path);
            }
        })));
        panel.Children.Add(Button("Exporter l’animation…", async () =>
        {
            if (!SaveTiming()) return;
            var type = (StudioVideoFormat)format.SelectedIndex;
            string? path;
            if (type == StudioVideoFormat.PngSequence)
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Dossier parent de la séquence", AllowMultiple = false });
                path = folders.FirstOrDefault()?.TryGetLocalPath();
                if (path != null) path = Path.Combine(path, "ODL-images-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff"));
            }
            else
            {
                var ext = type == StudioVideoFormat.Mp4 ? "mp4" : "webm";
                path = await FileFor("Exporter l’animation", "Carrosserie." + ext, ext);
            }
            if (path == null) return;
            var (width, height) = Dimensions();
            var setting = new StudioVideoSettings(type, width, height, (double)(fps.Value ?? 24), (int)(crf.Value ?? 18));
            await Run(token => ExportVideo(path, setting, (double)(speed.Value ?? 100) / 100, _ffmpeg, token));
        }));
        return panel;

        bool SaveTiming() => Save(_data with { Duration = (double)(duration.Value ?? 6), Loop = loop.IsChecked == true });
        void ShowTime(double time)
        {
            try { Present(_data.At(time, _shot)); }
            catch (Exception error) { StopPlayback(); _status.Text = error.GetBaseException().Message; }
        }
    }

    private Control BoardPanel()
    {
        var panel = Panel();
        var team = new TextBox { Text = _data.Board.Team };
        var vehicle = new TextBox { Text = _data.Board.Vehicle };
        var number = new TextBox { Text = _data.Board.Number };
        var caption = new TextBox { Text = _data.Board.Caption, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var columns = Numeric(1, 6, _data.Board.Columns);
        var order = _data.Board.Order.ToArray();
        var logo = _data.Board.Logo;
        var list = new ListBox { ItemsSource = order.Select(i => StudioBoardRenderer.Views[i]).ToArray(), SelectedIndex = 0 };
        Field(panel, "Équipe", team);
        Field(panel, "Véhicule", vehicle);
        Field(panel, "Numéro", number);
        Field(panel, "Légende", caption);
        Field(panel, "Colonnes pour les six vues", columns);
        panel.Children.Add(list);
        panel.Children.Add(Row(Button("Monter", () => Move(-1)), Button("Descendre", () => Move(1))));
        var brand = Label(logo == null ? "" : _data.Assets.Single(a => a.Id == logo).Name);
        panel.Children.Add(Row(Button("Importer le logo…", async () =>
        {
            if (await Import(StudioAssetKind.Logo, "Logo d’équipe", "*.png", "*.jpg", "*.jpeg") is { } asset)
            { logo = asset.Id; brand.Text = asset.Name; }
        }), Button("Retirer le logo", () => { logo = null; brand.Text = ""; }), brand));
        panel.Children.Add(Row(Button("Enregistrer la planche", () => Save(_data with { Board = Read() })),
            Button("Exporter la planche PNG…", async () =>
            {
                if (await FileFor("Exporter la planche", "Présentation.png", "png") is not { } path) return;
                var (width, height) = Dimensions();
                await Run(async token => await StudioVideoEncoder.WriteImage(path,
                    await CaptureBoard(Read(), width, height, token), overwrite: true, token));
            })));
        return panel;

        StudioBoard Read() => new(team.Text ?? "", vehicle.Text ?? "", number.Text ?? "", caption.Text ?? "", logo,
            (int)(columns.Value ?? 3), (int[])order.Clone());
        void Move(int change)
        {
            var at = list.SelectedIndex;
            if (at < 0 || (uint)(at + change) >= order.Length) return;
            (order[at], order[at + change]) = (order[at + change], order[at]);
            list.ItemsSource = order.Select(i => StudioBoardRenderer.Views[i]).ToArray();
            list.SelectedIndex = at + change;
        }
    }

    private void StopPlayback()
    {
        _playback?.Stop();
        _playback = null;
    }

    private static void ChoiceGroup(Panel panel, string caption) => panel.Children.Add(new ExpanderHeading(caption));

    private sealed class ExpanderHeading : TextBlock
    {
        internal ExpanderHeading(string caption) { Text = caption; FontWeight = Avalonia.Media.FontWeight.SemiBold; Margin = new Thickness(0, 6, 0, 0); }
    }
}
