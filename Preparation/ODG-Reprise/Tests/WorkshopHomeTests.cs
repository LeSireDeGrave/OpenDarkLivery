// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

internal static class WorkshopRecipe
{
    internal static MainWindow Active(MainWindow window)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var group = typeof(MainWindow).GetField("_workshops", flags)!.GetValue(window)!;
        var active = Assert.IsType<MainWindow>(group.GetType().GetField("Active", flags)!.GetValue(group));
        if (window != active)
        {
            active.OdlMessageForTests = window.OdlMessageForTests;
            active.OdlPathPickerForTests = window.OdlPathPickerForTests;
            active.OdlConfirmForTests = window.OdlConfirmForTests;
        }
        return active;
    }

    internal static Core.Document DocumentOf(MainWindow window) =>
        Assert.IsType<Core.Document>(((ViewModels.MainWindowViewModel)typeof(MainWindow)
            .GetField("_viewModel", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).Document);

    internal static void AddRaster(MainWindow window)
    {
        var browser = window.GetVisualDescendants().OfType<Views.ObjectBrowserControl>().Single();
        var document = DocumentOf(window);
        var count = document.Layers.Count;
        browser.CreateRasterLayerRequested!.Invoke();
        Assert.Equal(count + 1, document.Layers.Count);
    }
}

[Collection("Avalonia controls")]
public sealed class WorkshopHomeTests
{
    [Fact]
    public async Task WorkshopHomeKeepsItsCardRowsAndGuidedStepsWithinTheViewport()
    {
        var session = new LiveryRecipeTestSession();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await session.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var window = fixture.Window;
            var app = Assert.IsAssignableFrom<App>(Application.Current);
            typeof(MainWindow).GetMethod("ShowWorkshopHome", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
            window.Height = 900;
            Flush();
            Assert.False(window.Studio3dEnabled);
            Cards("workshop-home-advanced", "Importer un gabarit");
            var extensions = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Extensions"));
            Assert.Null(extensions.Flyout);
            extensions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var manager = window.OpenPluginManager()!;
            manager.Close();
            var studio = typeof(MainWindow).GetMethod("ToggleStudio3d", BindingFlags.Instance | BindingFlags.NonPublic);
            if (studio != null) studio.Invoke(window, null);
            Flush();
            Assert.Equal(studio != null, window.Studio3dEnabled);
            var menu = window.FindControl<Menu>("MainMenu")!;
            foreach (var variant in new[] { ThemeVariant.Light, App.SportTheme, ThemeVariant.Dark })
            {
                app.RequestedThemeVariant = variant;
                foreach (var width in new[] { 640, 857, 1440 })
                {
                    window.Width = width;
                    Flush();
                    Assert.False(menu.IsVisible);
                    Assert.Equal(variant, window.ActualThemeVariant);
                    var rail = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("workshop-rail"));
                    Assert.Contains(rail.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "Accueil");
                    var canvas = window.GetVisualDescendants().OfType<ScrollViewer>()
                        .Single(v => v.Content is StackPanel page && page.Children.OfType<Border>().Any(b => b.Classes.Contains("workshop-hero")));
                    Assert.InRange(canvas.Extent.Width, 1, canvas.Viewport.Width + 1);
                    var main = Cards("workshop-home-main", "Créer une livrée", "Créer un design libre", "Ouvrir un projet .odl");
                    var descriptions = new[] { "Sélectionnez un véhicule et son gabarit pour commencer votre création.",
                        "Dessinez un motif vectoriel que vous pourrez appliquer à une voiture.", "Reprenez une livrée ou un design existant." };
                    foreach (var (card, description) in main.Zip(descriptions))
                    {
                        Assert.Equal(140, card.MinHeight);
                        Assert.Equal(new Thickness(18, 14), card.Padding);
                        Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == description && label.FontSize == 16);
                        Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == AutomationProperties.GetName(card) && label.FontSize == 22);
                    }
                    var advanced = studio == null ? Cards("workshop-home-advanced", "Importer un gabarit") : Cards("workshop-home-advanced", "Importer un modèle 3D", "AutoMesh", "Model Finder", "ODL Connect", "Importer un gabarit");
                    Assert.Equal(studio == null ? new[] { "PSD / XCF" } : new[] { "OBJ, GLB, glTF", "Reconstruire en 3D", "Banques de modèles", "Import Blender", "PSD / XCF" },
                        advanced.Select(AutomationProperties.GetHelpText));
                    Assert.Equal(studio != null && width == 640 ? 2 : 1, advanced.Select(card => card.Bounds.Y).Distinct().Count());
                    Assert.All(advanced, card => Assert.InRange(Math.Abs(card.Bounds.Width - advanced[0].Bounds.Width), 0, 1));
                    var steps = Row("workshop-home-steps");
                    var labels = steps.Children.OfType<TextBlock>().ToArray();
                    Assert.Equal(new[] { "1. Jeu", "2. Catégorie", "3. Voiture", "4. Ressources", "5. Atelier" }, labels.Select(label => label.Text));
                    Assert.All(labels, label => Assert.Equal(labels[0].Bounds.Y, label.Bounds.Y));
                    Assert.InRange(labels[^1].Bounds.Right, 1, steps.Bounds.Width + 1);

                    if (variant == App.SportTheme && width <= 857 && Environment.GetEnvironmentVariable("ODL_HOME_PREVIEW") is { } directory)
                    {
                        using var capture = window.CaptureRenderedFrame();
                        Assert.NotNull(capture);
                        capture.Save(Path.Combine(directory, $"accueil-sport-{width}.png"), PngBitmapEncoderOptions.Default);
                    }
                }
            }

            using var rendered = window.CaptureRenderedFrame();
            Assert.NotNull(rendered);
            var homeCards = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("workshop-home-card"));
            foreach (var card in homeCards)
            {
                var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(Corner(card)));
                Assert.Same(card, hit as Button ?? hit.FindAncestorOfType<Button>());
            }
            var firstCard = Row("workshop-home-main").Children.OfType<Button>().First();
            var corner = Corner(firstCard);
            window.MouseDown(corner, MouseButton.Left);
            window.MouseUp(corner, MouseButton.Left);
            Flush();
            Assert.True(menu.IsVisible);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), label => label.IsEffectivelyVisible && label.Text == "Jeu");

            void Flush()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }

            Point Corner(Button card) => card.TranslatePoint(new Point(card.Bounds.Width - 5, card.Bounds.Height - 5), window)!.Value;

            Panel Row(string style) => window.GetVisualDescendants().OfType<Panel>().Single(panel => panel.Classes.Contains(style));

            Button[] Cards(string style, params string[] names)
            {
                var row = Row(style);
                var cards = row.Children.OfType<Button>().ToArray();
                Assert.Equal(names, cards.Select(AutomationProperties.GetName));
                Assert.All(cards, card =>
                {
                    Assert.Equal(cards[0].Bounds.Height, card.Bounds.Height);
                    Assert.NotNull(card.GetVisualDescendants().OfType<OpenDarkIcon>().Single().Data);
                    Assert.InRange(card.Bounds.Right, 1, row.Bounds.Width + 1);
                });
                return cards;
            }
        }, timeout.Token);
    }
}
