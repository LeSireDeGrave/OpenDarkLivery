// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class CrashReportWindow : Window
{
    // The browser receives no report, build data, identifier or query parameters.
    internal static Uri IssueUri { get; } = new("https://github.com/LeSireDeGrave/OpenDarkLivery.Candidate/issues/new");
    internal string ReportText { get; }
    internal Task ActionCompletion { get; private set; } = Task.CompletedTask;
    internal Func<string, Task>? CopyOverride { get; set; }
    internal Func<Task<Stream?>>? SaveOverride { get; set; }
    internal Func<Uri, Task<bool>>? LaunchOverride { get; set; }
    private readonly TextBlock _feedback = new() { Name = "CrashFeedback" };

    internal CrashReportWindow(CrashReport report)
    {
        ReportText = report.ToText();
        Width = 800; Height = 620; MinWidth = 420; MinHeight = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Bind(TitleProperty, new DynamicResourceExtension("Crash.Title"));
        var copy = WindowUx.Action("Crash.Copy", "CrashCopy");
        var save = WindowUx.Action("Crash.Save", "CrashSave");
        var github = WindowUx.Action("Crash.GitHub", "CrashGitHub");
        var close = WindowUx.Action("Crash.Close", "CrashClose", isCancel: true);
        copy.Click += (_, _) => ActionCompletion = RunAsync(CopyAsync, "Crash.Copied");
        save.Click += (_, _) => ActionCompletion = RunAsync(SaveAsync, "Crash.Saved");
        github.Click += (_, _) => ActionCompletion = RunAsync(LaunchAsync, "Crash.Opened");
        close.Click += (_, _) => Close();
        var panel = new Grid { Margin = new Thickness(16), RowDefinitions = new("Auto,Auto,*,Auto,Auto"), RowSpacing = 12 };
        panel.Children.Add(WindowUx.Label("Crash.Notice"));
        var privacy = WindowUx.Label("Crash.Privacy"); Grid.SetRow(privacy, 1); panel.Children.Add(privacy);
        var text = new TextBox { Name = "CrashText", Text = ReportText, IsReadOnly = true, AcceptsReturn = true,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetRow(text, 2); panel.Children.Add(text);
        Grid.SetRow(_feedback, 3); panel.Children.Add(_feedback);
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, Children = { copy, save, github, close } };
        Grid.SetRow(actions, 4); panel.Children.Add(actions);
        Content = panel;
    }

    private async Task RunAsync(Func<Task<bool>> action, string successKey)
    {
        try { _feedback.Text = WindowUx.Text(await action() ? successKey : "Crash.Failed"); }
        catch { _feedback.Text = WindowUx.Text("Crash.Failed"); }
    }
    private async Task<bool> CopyAsync()
    {
        if (CopyOverride != null) await CopyOverride(ReportText);
        else if (Clipboard is { } clipboard) await clipboard.SetTextAsync(ReportText);
        else return false;
        return true;
    }
    private async Task<bool> SaveAsync()
    {
        Stream? stream;
        if (SaveOverride != null) stream = await SaveOverride();
        else
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = WindowUx.Text("Crash.Save"), SuggestedFileName = "ODG-crash-report.txt", DefaultExtension = "txt",
                FileTypeChoices = new[] { new FilePickerFileType(WindowUx.Text("Crash.TextFile")) { Patterns = new[] { "*.txt" } } }
            });
            if (file == null) return false;
            stream = await file.OpenWriteAsync();
        }
        if (stream == null) return false;
        await using (stream)
        {
            if (stream.CanSeek) stream.SetLength(0);
            var bytes = Encoding.UTF8.GetBytes(ReportText);
            await stream.WriteAsync(bytes);
            await stream.FlushAsync();
        }
        return true;
    }
    private Task<bool> LaunchAsync() => LaunchOverride != null ? LaunchOverride(IssueUri) : Launcher.LaunchUriAsync(IssueUri);
}
