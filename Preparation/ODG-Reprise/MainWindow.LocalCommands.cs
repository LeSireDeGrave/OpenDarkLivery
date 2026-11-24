using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private LocalCommandBridge? _localCommandBridge;

    private bool IsLocalCommandAvailable(string id)
    {
        if (!IsVisible || !IsEnabled || _closeConfirmationActive || _viewModel == null) return false;
        if (_odlIoBusy) return false;
        if (_symmetryActive || _booleanActive || _contourActive || _inlineTextEditor?.IsFocused == true) return false;
        if (id == "edit.delete")
            return UiCommands.DeleteSelection.CanExecute(null);
        if (id == "selection.selectAll") return CurrentLevelShapes().Count > 0;
        return true;
    }

    // Aliases retain the exact command instance, including its CanExecute and UI context.
    private void InitializeLocalCommandAliases()
    {
        UiCommands.Register("layers.mergeSelected", _mergeLayersCommand!);
        UiCommands.Register("layer.groupContents", UiCommands.FindCommand("layer.merge-content")!);
        UiCommands.Register("editingGuides.showAll", UiCommands.FindCommand("guides.visibility.ShowAll")!);
        UiCommands.Register("editingGuides.hideAll", UiCommands.FindCommand("guides.visibility.HideAll")!);
        UiCommands.Register("editingGuides.toggleSelectionFrame", UiCommands.FindCommand("guides.visibility.Frame")!);
        UiCommands.Register("editingGuides.toggleTransformHandles", UiCommands.FindCommand("guides.visibility.Handles")!);
        UiCommands.Register("editingGuides.toggleNodes", UiCommands.FindCommand("guides.visibility.Nodes")!);
        UiCommands.Register("editingGuides.toggleBezierHandles", UiCommands.FindCommand("guides.visibility.BezierHandles")!);
        UiCommands.Register("editingGuides.toggleBezierLines", UiCommands.FindCommand("guides.visibility.BezierLines")!);
        UiCommands.Register("editingGuides.toggleGuidesHV", UiCommands.FindCommand("guides.visibility.Alignment")!);
        UiCommands.Register("editingGuides.toggleAngles", UiCommands.FindCommand("guides.visibility.Angles")!);
        UiCommands.Register("editingGuides.toggleDistances", UiCommands.FindCommand("guides.visibility.Distances")!);
        UiCommands.Register("editingGuides.togglePivot", UiCommands.FindCommand("guides.visibility.Pivot")!);
    }

    private void StartLocalCommandBridge()
    {
        var handler = new LocalSaveCommandHandler(UiCommands, IsLocalCommandAvailable);
        _localCommandBridge = new LocalCommandBridge((commandId, token) =>
        {
            var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            Dispatcher.UIThread.Post(async () =>
            {
                // An expired request must not execute later when the UI becomes responsive.
                if (token.IsCancellationRequested) { completion.TrySetCanceled(token); return; }
                try { completion.TrySetResult(await handler.ExecuteAsync(commandId)); }
                catch (Exception ex) { completion.TrySetException(ex); }
            });
            return completion.Task;
        });
        _localCommandBridge.Start();
    }
}
