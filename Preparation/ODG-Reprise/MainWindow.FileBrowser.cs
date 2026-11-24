// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task<string?> ChooseDocumentFileAsync(FileBrowserPurpose purpose)
    {
        var directory = _viewModel?.Document.FilePath is { } path ? Path.GetDirectoryName(path) : null;
        var browser = new ImportBrowserWindow(directory, purpose: purpose);
        if (Application.Current is App app)
        {
            browser.Width = app.FileBrowserSize.Width; browser.Height = app.FileBrowserSize.Height;
            browser.Closed += (_, _) =>
            {
                if (browser.WindowState == WindowState.Normal) app.SaveFileBrowserSize(browser.Bounds.Width, browser.Bounds.Height);
            };
        }
        return await browser.ShowDialog<string?>(this);
    }
}
