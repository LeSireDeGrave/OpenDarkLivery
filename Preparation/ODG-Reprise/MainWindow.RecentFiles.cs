// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private RecentFileService _recentFiles = null!;
    private sealed record RecentFileOpenRequest(string Path);

    private void InitializeRecentFilesMenu()
    {
        _recentFiles = (Application.Current as App)?.RecentFiles ?? new RecentFileService();
        _recentFiles.Changed += RefreshRecentFilesMenu;
        Closed += (_, _) => _recentFiles.Changed -= RefreshRecentFilesMenu;
        ClearRecentFilesMenu.Click += (_, _) => _recentFiles.Clear();
        RefreshRecentFilesMenu();
    }

    private void RefreshRecentFilesMenu()
    {
        OpenRecentMenu.Items.Clear();
        if (_recentFiles.Files.Count == 0)
            OpenRecentMenu.Items.Add(new MenuItem { Header = "Aucun fichier récent", IsEnabled = false });
        foreach (var path in _recentFiles.Files)
        {
            var item = new MenuItem { Header = _recentFiles.DisplayName(path), Tag = path };
            ToolTip.SetTip(item, path);
            item.Click += (_, _) => OnOpenProjectClick(new RecentFileOpenRequest(path), new RoutedEventArgs());
            OpenRecentMenu.Items.Add(item);
        }
        OpenRecentMenu.Items.Add(new Separator());
        ClearRecentFilesMenu.IsEnabled = _recentFiles.Files.Count > 0;
        OpenRecentMenu.Items.Add(ClearRecentFilesMenu);
    }
}
