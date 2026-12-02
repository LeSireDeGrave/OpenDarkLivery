// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class LiveryRecipeTestApplication : App
{
    public override void Initialize()
    {
        var resources = typeof(App).GetMethod("!XamlIlPopulateTrampoline",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException("The production Avalonia resources could not be loaded.");
        resources.Invoke(null, [this]);
        SetLanguage("fr");
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<LiveryRecipeTestApplication>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseSkia().WithInterFont();
}

public sealed class LiveryRecipeTestSession : IDisposable
{
    internal HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(
        typeof(LiveryRecipeTestApplication),AvaloniaTestIsolationLevel.PerTest);

    public void Dispose() => Session.Dispose();
}

internal sealed class LiveryRecipeTestWindow : IDisposable
{
    internal MainWindow Window { get; } = new() { WindowState = WindowState.Normal, Width = 1400, Height = 1000 };
    internal MainWindowViewModel Model => (MainWindowViewModel)Window.DataContext!;

    internal LiveryRecipeTestWindow()
    {
        const BindingFlags handlers = BindingFlags.Instance | BindingFlags.NonPublic;
        Window.Opened -= typeof(MainWindow).GetMethod("OnWindowOpened",handlers)!.CreateDelegate<EventHandler>(Window);
        Window.Closing -= typeof(MainWindow).GetMethod("OnWindowClosing",handlers)!.CreateDelegate<EventHandler<WindowClosingEventArgs>>(Window);
        Window.UiCommands.TryExecute("workspace.layout.reset");
        Window.Show();
        Window.FindControl<CanvasViewportControl>("CanvasViewport")?.FitWorkspace();
        Dispatcher.UIThread.RunJobs();
        Window.UpdateLayout();
    }

    public void Dispose()
    {
        Window.Close();
        Dispatcher.UIThread.RunJobs();
    }
}
