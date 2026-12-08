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
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class WorkshopHomeTests
{
    [Fact]
    public async Task WorkshopHomeKeepsItsCardRowsAndGuidedStepsWithinTheViewport()
    {
        using var session = new LiveryRecipeTestSession();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await session.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var window = fixture.Window;
            var app = Assert.IsAssignableFrom<App>(Application.Current);
            typeof(MainWindow).GetMethod("ShowWorkshopHome", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
            window.Height = 500;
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
                    var canvas = window.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Classes.Contains("workshop-home-canvas"));
                    Assert.InRange(canvas.Extent.Width, 1, canvas.Viewport.Width + 1);
                    var panel = Assert.IsType<Border>(canvas.Content);
                    var guide = panel.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("workshop-home-guide"));
                    var guideBottom = guide.TranslatePoint(new Point(0, guide.Bounds.Height), panel)!.Value.Y;
                    Assert.InRange(panel.Bounds.Height - guideBottom, 11, 13);
                    var main = Cards("workshop-home-main", "Créer pour une voiture", "Créer un design libre", "Ouvrir un projet .odl");
                    var advanced = Cards("workshop-home-advanced", "Importer un modèle 3D", "AutoMesh", "Model Finder", "ODL Connect", "Importer un gabarit");
                    Assert.Equal(new[] { "OBJ, GLB, glTF", "Reconstruire en 3D", "Banques de modèles", "Import Blender", "PSD / XCF" },
                        advanced.Select(AutomationProperties.GetHelpText));
                    Assert.Equal(SemanticThemeResource.GetBrush(window, "WorkshopHomePrimary"), main[0].Background);
                    Assert.Equal(SemanticThemeResource.GetBrush(window, "WorkshopHomeCard"), advanced[0].Background);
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

            Grid Row(string style) => window.GetVisualDescendants().OfType<Grid>().Single(grid => grid.Classes.Contains(style));

            Button[] Cards(string style, params string[] names)
            {
                var row = Row(style);
                var cards = row.Children.OfType<Button>().ToArray();
                Assert.Equal(names, cards.Select(AutomationProperties.GetName));
                Assert.All(cards, card =>
                {
                    Assert.Equal(cards[0].Bounds.Y, card.Bounds.Y);
                    Assert.Equal(cards[0].Bounds.Height, card.Bounds.Height);
                    Assert.InRange(Math.Abs(card.Bounds.Width - cards[0].Bounds.Width), 0, 1);
                    Assert.NotNull(card.GetVisualDescendants().OfType<OpenDarkIcon>().Single().Data);
                });
                for (var i = 1; i < cards.Length; i++)
                    Assert.InRange(cards[i].Bounds.X - cards[i - 1].Bounds.Right, 7, 9);
                Assert.InRange(cards[^1].Bounds.Right, row.Bounds.Width - 1, row.Bounds.Width + 1);
                return cards;
            }
        }, timeout.Token);
    }
}
