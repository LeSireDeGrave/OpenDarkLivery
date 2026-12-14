using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class LiveryGuideNativeTests
{
    [Fact]
    public async Task McLarenThenOtherGuidesInNativeWindows()
    {
        var output = Environment.GetEnvironmentVariable("ODL_GUIDE_NATIVE");
        var source = Environment.GetEnvironmentVariable("ODL_GUIDE_MCLAREN");
        if (output == null || source == null || !OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(output);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(output, "profile-" + Guid.NewGuid().ToString("N")));
                AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont()
                    .AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                    {
                        var app = (App)Application.Current!;
                        var desktop = (IClassicDesktopStyleApplicationLifetime)app.ApplicationLifetime!;
                        try { await Check((MainWindow)desktop.MainWindow!, source, output); }
                        catch (Exception error) { done.TrySetException(error); }
                        finally { desktop.Shutdown(); }
                    }, DispatcherPriority.ApplicationIdle))
                    .StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                done.TrySetResult();
            }
            catch (Exception error) { done.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(100));
    }

    private static async Task Check(MainWindow window, string source, string output)
    {
        const string caption = "Comment créer ma livrée ?";
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
        window.WindowState = WindowState.Normal;
        window.Width = 1440; window.Height = 1000;
        var copy = Path.Combine(output, "McLaren-" + Guid.NewGuid().ToString("N") + ".odl");
        File.Copy(source, copy);
        await (Task)Run("OpenOdlProjectAsync", copy)!;
        window = WorkshopRecipe.Active(window);
        await Layout();
        var model = typeof(MainWindow).GetField("_viewModel", flags)!.GetValue(window)!;
        var document = (Document)model.GetType().GetProperty("Document", flags | BindingFlags.Public)!.GetValue(model)!;
        Assert.Equal("ams2", document.Livery?.Game);
        var key = LiveryGuideJournal.Key(document);

        var guideItem = window.FindControl<Menu>("MainMenu")!.GetLogicalDescendants().OfType<MenuItem>()
            .Single(item => Equals(item.Header, "Guide de création…"));
        Assert.True(guideItem.IsEnabled);
        guideItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        var guide = CurrentGuide();
        Assert.Contains("McLaren", Labels(guide));
        Assert.Contains("carrosserie reste non vérifiée", Labels(guide));
        Assert.True(window.IsEnabled);
        Capture(guide, "01-McLaren-peinture");
        await Press(guide, Button(guide, "Peindre ma voiture"));
        Assert.DoesNotContain(window.OwnedWindows, owned => owned.Title == "Peinture de la voiture");
        Assert.Contains(window.GetVisualDescendants().OfType<Expander>(), expander => Equals(expander.Header, "Masque de carrosserie"));
        Capture(window, "02-McLaren-palette");
        Assert.Equal(key, LiveryGuideJournal.Key(document));
        await Next(guide, 2);
        Capture(guide, "03-McLaren-preflight");
        await Press(guide, Button(guide, "Configurer la cible"));
        var options = await WaitOwned("Options du jeu");
        var slots = options.GetVisualDescendants().OfType<ComboBox>().Single();
        var observed = slots.Items.OfType<Ams2SlotCatalog.Slot>().First();
        slots.SelectedItem = observed;
        await Press(options, Button(options, "Appliquer"));
        await Layout();
        Assert.Equal(observed.Id, document.Livery!.Ams2Slot);
        Assert.Contains($"Slot · {observed}", Labels(guide));
        Assert.Contains("Build Steam ·", Labels(guide));
        Assert.DoesNotContain("Mercedes", Labels(guide));
        Capture(guide, "04-McLaren-slot-verifie");
        await Next(guide, 2);
        var profile = new Automobilista2Profile(Ams2Vehicle.McLaren);
        var root = profile.DetectRoot()!;
        var destination = profile.Destination(root, document.Livery);
        var before = LiveryDelivery.Inspect(destination, Ams2Overrides.InstallationNames(observed.Id, profile.Car));
        await Press(guide, Button(guide, "Choisir l’installation"));
        var installer = await WaitOwned("Installer ma livrée");
        await Press(installer, Button(installer, "Mode manuel"));
        installer = await WaitOwned("Installer la livrée");
        var inlineSlots = installer.GetVisualDescendants().OfType<ComboBox>().Single(control => control.Name == "Ams2SlotPicker");
        Assert.Equal(observed.Id, Assert.IsType<Ams2SlotCatalog.Slot>(inlineSlots.SelectedItem).Id);
        var slotHelp = installer.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
            .Single(control => control.Name == "Ams2SlotHelp");
        slotHelp.IsChecked = true;
        Assert.Contains("-showLiveryIDs", Labels(installer));
        await Press(installer, Button(installer, "Installer dans le jeu…"));
        var confirmation = await WaitOwned("Confirmer l’installation active");
        Assert.Contains(destination, Labels(confirmation));
        Assert.Contains(Ams2Vehicle.McLaren.UserFile, Labels(confirmation));
        Assert.Contains("Build Steam ·", Labels(confirmation));
        Capture(confirmation, "05a-McLaren-confirmation");
        await Press(confirmation, Button(confirmation, "Annuler"));
        Assert.Equal(before.OrderBy(entry => entry.Key), LiveryDelivery.Inspect(destination, before.Keys).OrderBy(entry => entry.Key));
        var evidence = LiveryGuideJournal.Read(document.OdlId, LiveryGuideJournal.Key(document));
        Assert.NotNull(evidence.Isolated);
        Assert.Null(evidence.Installation);
        await Next(guide, 1);
        Assert.Contains("Rendu en jeu · Non testé", Labels(guide));
        Capture(guide, "05-McLaren-rendu-NT");
        guide.Close();
        window.UiCommands.TryExecute("edit.undo");
        Assert.Equal(key, LiveryGuideJournal.Key(document));

        Run("BeginWorkshopCreation", false, null, null);
        window = WorkshopRecipe.Active(window);
        await Layout();
        Capture(window, "06-cartes-des-jeux");
        foreach (var (game, marker, file) in new[]
        {
            ("lmu", "RELOAD", "07-LMU"), ("acevo", "Mes voitures", "08-AC-EVO"),
            ("acr", "spéciale", "09-AC-Rally"), ("ac", "Content Manager", "10-AC"), ("pmr", "ModHub", "11-PMR")
        })
        {
            var name = LiveryGames.Get(game).Name;
            var help = window.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == caption + " · " + name);
            await Press(window, help);
            guide = CurrentGuide();
            Assert.Contains(name, Labels(guide));
            await Next(guide, 6);
            Assert.Contains(marker, Labels(guide));
            Capture(guide, file);
            guide.Close();
            await Layout();
        }

        object? Run(string method, params object?[] args) => typeof(MainWindow).GetMethod(method, flags)!.Invoke(window, args);
        Window CurrentGuide() => Assert.IsAssignableFrom<Window>(typeof(MainWindow).GetField("_liveryGuide", flags)!.GetValue(window));
        async Task Next(Window target, int count)
        {
            for (var i = 0; i < count; i++) await Press(target, Button(target, "Suivant"));
        }
        async Task<Window> WaitOwned(string title)
        {
            for (var attempt = 0; attempt < 150; attempt++)
            {
                if (window.OwnedWindows.FirstOrDefault(child => child.Title == title && child.IsVisible) is { } found)
                    return found;
                await Task.Delay(200);
            }
            throw new InvalidOperationException("Fenêtre introuvable : " + title);
        }
        void Capture(Window target, string name)
        {
            target.UpdateLayout();
            var scale = target.RenderScaling;
            var size = new PixelSize((int)Math.Ceiling(target.ClientSize.Width * scale), (int)Math.Ceiling(target.ClientSize.Height * scale));
            using var frame = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
            frame.Render(target);
            frame.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }

    private static string Labels(Window window) => string.Join("\n", window.GetLogicalDescendants().OfType<TextBlock>().Select(label => label.Text));
    private static Button Button(Window window, string label) => window.GetVisualDescendants().OfType<Button>()
        .Last(button => Equals(button.Content, label) && button.IsEffectivelyVisible);
    private static Task Layout() => Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).GetTask();
    private static async Task Press(Window window, Button button)
    {
        Assert.Same(window, TopLevel.GetTopLevel(button));
        for (var i = 0; i < 100 && !button.IsEffectivelyEnabled; i++)
            await Task.Delay(100);
        Assert.True(button.IsEffectivelyEnabled);
        typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, null);
        await Layout();
    }
}
