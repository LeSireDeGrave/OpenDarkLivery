// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static ToggleButton WorkshopGameCard(LiveryGameProfile game, bool selected, Action choose, Action<Action> register, bool delivery=false)
    {
        var name = WorkshopHeading(game.Name, 17);
        name.TextAlignment = TextAlignment.Center;
        var fallback = WorkshopHeading(game.Name, 25);
        fallback.TextAlignment = TextAlignment.Center;
        fallback.VerticalAlignment = VerticalAlignment.Center;
        var logo = new Image
        {
            Name = "WorkshopGameLogo",
            MaxWidth = 306, MaxHeight = 84, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var face = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 10 };
        var backing = new Border { Child=logo,CornerRadius=new CornerRadius(5) };
        face.Children.Add(backing);
        face.Children.Add(fallback);
        Grid.SetRow(name, 1);
        face.Children.Add(name);
        var indicator = new Border
        {
            Classes = { "game-card-selection" }, Height = 3, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, -7)
        };
        var card = new ToggleButton
        {
            Classes = { "workshop-game-card" }, IsChecked = selected,
            Content = new Grid { Children = { face, indicator } }
        };
        if (delivery)
        {
            card.Height = 144;
            card.Margin = new Thickness(5);
            card.Padding = new Thickness(14,12);
            card.CornerRadius = new CornerRadius(10);
            card.BorderThickness = new Thickness(1);
            card.HorizontalAlignment = HorizontalAlignment.Stretch;
            card.VerticalAlignment = VerticalAlignment.Stretch;
            card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            card.VerticalContentAlignment = VerticalAlignment.Stretch;
            card.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            name.FontSize = 15;
            name.HorizontalAlignment = HorizontalAlignment.Center;
            fallback.Text = game.Id switch { "acevo"=>"AC EVO", "acr"=>"AC Rally", _=>game.Id.ToUpperInvariant() };
            fallback.FontSize = 30;
            fallback.HorizontalAlignment = HorizontalAlignment.Center;
            fallback.FontWeight = FontWeight.Bold;
            logo.MaxWidth = 180;
            logo.MaxHeight = 68;
            backing.Padding = new Thickness(6);
            backing.Margin = new Thickness(3);
            indicator.IsVisible = selected;
            indicator.Bind(Border.BackgroundProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("AccentBrush"));
            void Highlight(bool over)
            {
                card.Bind(BorderBrushProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(
                    over || selected ? "AccentBrush" : "BorderBrush"));
                card.Bind(BackgroundProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(
                    over || selected ? "HoverBackground" : "ButtonBackground"));
            }
            Highlight(false);
            card.PointerEntered += (_,_)=>Highlight(true);
            card.PointerExited += (_,_)=>Highlight(false);
        }
        register(BindGameLogo(card, game, logo, backing, visible =>
        {
            name.IsVisible = delivery || visible;
            backing.IsVisible = !delivery || visible;
            fallback.IsVisible = !visible;
        }));
        card.Click += (_, _) => choose();
        AutomationProperties.SetName(card, game.Name);
        AutomationProperties.SetHelpText(card, game.Status);
        ToolTip.SetTip(card, delivery ? game.Name : game.Status);
        return card;
    }

    private static Control SimulatorIdentity(System.Collections.Generic.IEnumerable<string> ids, bool wide = false)
    {
        var matches = ids.ToHashSet(StringComparer.Ordinal);
        var identities = new StackPanel { Spacing = 3 };
        foreach (var game in LiveryGames.Profiles.Where(g => matches.Contains(g.Id)))
        {
            var logo = new Image { Width = wide ? 152 : 88, Height = wide ? 42 : 30, Stretch = Stretch.Uniform };
            var backing = new Border { Child = logo, CornerRadius = new CornerRadius(4) };
            var row = new Grid { ColumnDefinitions = new("Auto,*"), Children = { backing } };
            var name = WorkshopHeading(game.Name, 14);
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            BindGameLogo(row, game, logo, backing, visible =>
            {
                backing.IsVisible = visible;
                name.Margin = new Thickness(visible ? 8 : 0, 0, 0, 0);
            });
            identities.Children.Add(row);
        }
        return identities.Children.Count == 0 ? WorkshopHeading("Simulateur non déterminé", 14) : identities;
    }

    private static Action BindGameLogo(Control card, LiveryGameProfile game, Image logo, Border backing, Action<bool> update)
    {
        void Refresh()
        {
            var bitmap = WorkshopGameLogos.Load(game.Id, card.ActualThemeVariant == ThemeVariant.Light);
            var previous = logo.Source as Bitmap;
            logo.Source = bitmap;
            backing.Background=bitmap==null ? null : game.Id switch
            {
                "ac" => new SolidColorBrush(Color.Parse("#ECEEF1")),
                "pmr" => new SolidColorBrush(Color.Parse("#242935")),
                _ => null
            };
            previous?.Dispose();
            logo.IsVisible = bitmap != null;
            update(bitmap != null);
        }
        card.ActualThemeVariantChanged += (_, _) => { if (card.IsLoaded) Refresh(); };
        card.AttachedToVisualTree += (_, _) => Refresh();
        card.DetachedFromVisualTree += (_, _) =>
        {
            var previous = logo.Source as Bitmap;
            logo.Source = null;
            previous?.Dispose();
        };
        return Refresh;
    }

    private async void ShowWorkshopGameLogos(LiveryGameProfile? current, Action refresh)
    {
        var profiles = LiveryGames.Profiles.ToArray();
        var games = new ComboBox
        {
            ItemsSource = profiles.Select(game => game.Name).ToArray(),
            SelectedIndex = Math.Max(0, Array.IndexOf(profiles, current)),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(games, "Jeu");
        var window = new Window
        {
            Name = "WorkshopGameLogoSettings", Title = "Logos locaux", Width = 520,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var body = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children =
        {
            WorkshopSecondary("Associez un PNG sur fond transparent pour chaque thème. Les images sont copiées dans le profil local d’ODL."),
            games
        }};
        var status = WorkshopSecondary("");
        var versions = new (bool Light, TextBlock Status, Button Remove)[2];
        versions[0] = AddVersion(true, "Clair");
        versions[1] = AddVersion(false, "Sombre et Sport");
        body.Children.Add(status);
        var close = WorkshopButton("Fermer", () => window.Close());
        close.IsCancel = true;
        body.Children.Add(close);
        games.SelectionChanged += (_, _) => RefreshRows();
        RefreshRows();
        window.Content = body;
        await window.ShowDialog(this);

        (bool Light, TextBlock Status, Button Remove) AddVersion(bool light, string label)
        {
            var summary = WorkshopSecondary("");
            var pick = WorkshopButton($"Choisir un PNG · {label}", () => _ = Pick(light));
            var remove = WorkshopButton("Retirer", () =>
            {
                try
                {
                    File.Delete(WorkshopGameLogos.PathFor(profiles[games.SelectedIndex].Id, light));
                    RefreshRows();
                    refresh();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { status.Text = error.Message; }
            });
            AutomationProperties.SetName(remove, $"Retirer le logo · {label}");
            body.Children.Add(LiveryRow(pick, remove, summary));
            return (light, summary, remove);
        }

        async System.Threading.Tasks.Task Pick(bool light)
        {
            var game = profiles[games.SelectedIndex];
            status.Text = "";
            try
            {
                var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = game.Name + " · Logo sur fond transparent",
                    FileTypeFilter = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }]
                });
                if (files.Count != 1 || files[0].TryGetLocalPath() is not { } path) return;
                WorkshopGameLogos.Associate(game.Id, light, path);
                RefreshRows();
                refresh();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
                or ArgumentException or InvalidOperationException or NotSupportedException)
            { status.Text = error.Message; }
        }

        void RefreshRows()
        {
            status.Text = "";
            foreach (var (light, summary, remove) in versions)
            {
                var exists = File.Exists(WorkshopGameLogos.PathFor(profiles[games.SelectedIndex].Id, light));
                summary.Text = exists ? "PNG associé" : "Nom du jeu";
                remove.IsEnabled = exists;
            }
        }
    }
}
