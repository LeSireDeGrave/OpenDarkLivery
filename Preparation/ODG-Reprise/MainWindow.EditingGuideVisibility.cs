// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private readonly List<(MenuItem Item, Func<bool> Read)> _editingGuideChecks = new();
    private bool _editingGuideVisibilityReady;

    private void InitializeEditingGuideVisibility()
    {
        var preferences = _editingPreferences.EditingGuides;
        App.LoadEditingGuideVisibility(preferences);
        CanvasViewport.EditingGuides = preferences;
        var menu = EditingGuidesMenu;
        var context = CanvasViewport.FindControl<MenuItem>("EditingGuidesContextMenu")!;
        var snap = SnapAnglesMenuItem; var step = AngleStepMenu;
        menu.Items.Clear();
        void Header(MenuItem item, string key) => item.Bind(MenuItem.HeaderProperty,
            this.GetResourceObservable("EditingGuides." + key));
        Header(menu, "Title"); Header(context, "Title");
        void Add(string key, Func<bool> read, Action<bool> write, MenuItem? existing = null)
        {
            var command = new UiCommand(() => { write(!read()); ApplyEditingGuideVisibility(); });
            UiCommands.Register("guides.visibility." + key, command, "EditingGuides." + key, "view");
            foreach (var parent in new[] { menu, context })
            {
                var item = parent == menu && existing != null ? existing : new MenuItem();
                Header(item, key); item.Tag = key; item.ToggleType = MenuItemToggleType.CheckBox;
                item.Command = command; parent.Items.Add(item); _editingGuideChecks.Add((item, read));
            }
        }
        Add("Frame", () => preferences.ShowSelectionFrame, value => preferences.ShowSelectionFrame = value);
        Add("Handles", () => preferences.ShowHandles, value => preferences.ShowHandles = value);
        Add("Nodes", () => preferences.ShowNodes, value => preferences.ShowNodes = value);
        Add("BezierHandles", () => preferences.ShowBezierHandles, value => preferences.ShowBezierHandles = value);
        Add("BezierLines", () => preferences.ShowBezierLines, value => preferences.ShowBezierLines = value);
        Add("Alignment", () => preferences.ShowAlignment, value => preferences.ShowAlignment = value);
        // The existing angular-snap controls keep their own independent state.
        ShowAnglesMenuItem.Click -= OnAngleOptionsClick;
        Add("Angles", () => preferences.ShowAngles, value => preferences.ShowAngles = value, ShowAnglesMenuItem);
        Add("Distances", () => preferences.ShowDistances, value => preferences.ShowDistances = value);
        Add("Pivot", () => preferences.ShowPivot, value => preferences.ShowPivot = value);
        foreach (var parent in new[] { menu, context }) parent.Items.Add(new Separator());
        foreach (var visible in new[] { true, false })
        {
            var key = visible ? "ShowAll" : "HideAll";
            var command = new UiCommand(() =>
            {
                preferences.CopyVisibilityFrom(new EditingGuidePreferences
                {
                    ShowSelectionFrame = visible, ShowHandles = visible, ShowNodes = visible,
                    ShowBezierHandles = visible, ShowBezierLines = visible, ShowAlignment = visible,
                    ShowAngles = visible, ShowDistances = visible, ShowPivot = visible
                });
                ApplyEditingGuideVisibility();
            });
            UiCommands.Register("guides.visibility." + key, command, "EditingGuides." + key, "view");
            foreach (var parent in new[] { menu, context })
            {
                var item = new MenuItem { Command = command, Tag = key }; Header(item, key); parent.Items.Add(item);
            }
        }
        menu.Items.Add(new Separator()); menu.Items.Add(snap); menu.Items.Add(step);
        _editingGuideVisibilityReady = true;
        ApplyEditingGuideVisibility(save: false);
    }

    private void ApplyEditingGuideVisibility(bool save = true)
    {
        if (!_editingGuideVisibilityReady) return;
        var preferences = _editingPreferences.EditingGuides;
        foreach (var (item, read) in _editingGuideChecks) item.IsChecked = read();
        CanvasViewport.ShowsAngles = preferences.ShowAngles;
        if (_selectionRect != null) _selectionRect.Opacity = preferences.ShowSelectionFrame ? 1 : 0;
        RedrawShapes();
        if (save) App.SaveEditingGuideVisibility(preferences);
    }
}
