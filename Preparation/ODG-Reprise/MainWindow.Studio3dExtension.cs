// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
#if ODL_STUDIO_3D
    internal bool Studio3dEnabled => (App.Current as App)?.Studio3dEnabled == true;
    private int _studio3dGeneration;
    private bool _restoreStudioOnReturn;
    private Action? _refreshLibreCorsaStudioOptions;
    private MenuItem[]? _studioMenus;

    private void RefreshStudio3dMenu()
    {
        if (_studioMenus == null && !Studio3dEnabled) return;
        _studioMenus ??= AddStudioMenus();
        foreach (var item in _studioMenus) item.IsVisible = Studio3dEnabled;
    }

    private MenuItem[] AddStudioMenus()
    {
        var preferences = new MenuItem { Header = "Préférences", Items = { Entry("Navigation 3D…", OnNavigation3dClick) } };
        return [
            Before(PageSetupMenu, Entry("ODL Connect · Blender…", OnOdlConnect)),
            Before(LiveryMaterialsMenu, Entry("Aperçu 3D…", OnLiveryPreview, "StudioPreviewMenuItem")),
            Before(LiveryLogosMenu, Entry("Continuité carrosserie…", OnLiveryContinuity)),
            Before(HelpMenu, preferences),
            Before(CrashReportMenu, Entry("Informations graphiques 3D", OnGraphicsInformationClick))
        ];

        static MenuItem Entry(string label, EventHandler<RoutedEventArgs> command, string? name = null)
        {
            var item = new MenuItem { Header = label, Name = name };
            item.Click += command;
            return item;
        }

        static MenuItem Before(MenuItem anchor, MenuItem item)
        {
            if (anchor.Parent is ItemsControl container) container.Items.Insert(container.Items.IndexOf(anchor), item);
            return item;
        }
    }

    private void ToggleStudio3d()
    {
        if (App.Current is not App app) return;
        if (_workshopDraft is { Busy: true }) return;
        app.SetStudio3dEnabled(!app.Studio3dEnabled);
        _studio3dGeneration++;
        RefreshStudio3dMenu();

        if (!Studio3dEnabled)
        {
            _restoreStudioOnReturn = false;
            _cancelWorkshopOperation?.Invoke();
            _presentationWindow?.Close();
            _studioGraphicsWindow?.Close();
            DetachWorkshopPreview();
            _liveryMesh = null;
            _workshopRecovery = null;
        }

        if (_workshopEditorOpened && _viewModel?.Document is Document { Livery: { } project } document)
        {
            ShowWorkshopToolbar(project);
            if (Studio3dEnabled)
            {
                if (WorkshopStart.IsVisible) _restoreStudioOnReturn = true;
                else RestoreStudioPreview(document, project, preferBody: false);
            }
            else if (!WorkshopStart.IsVisible) FitWorkshopPage(document);
        }

        if (_rasterContext?.IsVisible == true) BuildRasterContext();
        if (!WorkshopStart.IsVisible) return;
        if (!MainMenu.IsVisible) ShowWorkshopHome();
        else if (_refreshLibreCorsaStudioOptions is { } refreshLibreCorsa) refreshLibreCorsa();
        else if (_workshopDraft is { Busy: false }) RenderWorkshopCreation();
    }
#else
    internal bool Studio3dEnabled => false;
    private Action? _refreshLibreCorsaStudioOptions;
    private void RefreshStudio3dMenu() { }
#endif
}
