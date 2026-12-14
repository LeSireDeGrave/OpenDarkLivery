// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class LiveryRecipeTestSession
{
    internal HeadlessUnitTestSession Session => HeadlessUnitTestSession.GetOrStartForAssembly(typeof(LiveryRecipeTestSession).Assembly);
}

internal sealed class LiveryRecipeTestWindow : IDisposable, IAsyncDisposable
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

    public async ValueTask DisposeAsync()
    {
        Dispose();
        var recoveryWrite = typeof(MainWindow).GetField("_recoveryWrite", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)recoveryWrite.GetValue(Window)!;
    }
}
