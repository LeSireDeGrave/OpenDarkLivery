using Avalonia;
using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Input;
using OpenDarkLivery.App;
using OpenDarkLivery.App.Views;
using OpenDarkLivery.Core;
using OpenDarkLivery.Core.Persistence;

namespace OpenDarkLivery.Tests;

public class ProjectWorkflowTests
{
    [Fact]
    public async Task EmptyFileAndSaveAsKeepStableIdentityAndSavePoint()
    {
        var dialogs = new ProjectDialogsFake(); var store = ProjectTestData.Store();
        var workspace = new ProjectWorkspace(new LiveryDocument(), store, dialogs);
        var empty = ProjectTestData.FilePath("empty.odl"); dialogs.SavePaths.Enqueue(empty);
        Assert.True(await workspace.SaveAsync()); Assert.False(workspace.IsModified);
        Assert.Empty((await store.LoadAsync(empty)).Snapshot.Items);
        workspace.Document.Add(ItemKind.Rectangle); var id = workspace.Document.Items[0].Id;
        Assert.True(workspace.IsModified); Assert.True(await workspace.SaveAsync(), string.Join("; ", dialogs.Errors)); Assert.False(workspace.IsModified);
        workspace.Document.TransformAroundSelection(45, 1.2); Assert.True(workspace.IsModified);
        workspace.Document.History.Undo(); Assert.False(workspace.IsModified);
        workspace.Document.History.Redo(); Assert.True(workspace.IsModified);
        var second = ProjectTestData.FilePath("save-as.odl"); dialogs.SavePaths.Enqueue(second);
        Assert.True(await workspace.SaveAsync(true)); Assert.Equal(second, workspace.FilePath); Assert.False(workspace.IsModified);
        Assert.Equal(id, (await store.LoadAsync(second)).Snapshot.Items[0].Id);
        dialogs.OpenPath = second; Assert.True(await workspace.OpenAsync());
        Assert.False(workspace.Document.History.CanUndo); Assert.Empty(workspace.Document.Selection); Assert.False(workspace.IsModified);
        Assert.Equal(id, workspace.Document.Items[0].Id);
    }
    [Fact]
    public async Task SaveAsCancellationAndExternalChangesNeverOverwriteSilently()
    {
        var dialogs = new ProjectDialogsFake(); var store = ProjectTestData.Store(); var document = new LiveryDocument();
        document.Add(ItemKind.Rectangle); var workspace = new ProjectWorkspace(document, store, dialogs);
        var path = ProjectTestData.FilePath("external.odl"); dialogs.SavePaths.Enqueue(path);
        Assert.True(await workspace.SaveAsync());
        var original = await File.ReadAllBytesAsync(path);
        document.TransformAroundSelection(15, 1); dialogs.SavePaths.Enqueue(path); dialogs.Overwrite = false;
        Assert.False(await workspace.SaveAsync(true)); Assert.Equal(original, await File.ReadAllBytesAsync(path)); Assert.True(workspace.IsModified);
        var external = new byte[] { 1, 2, 3, 4 }; await File.WriteAllBytesAsync(path, external);
        Assert.False(await workspace.SaveAsync()); Assert.True(workspace.IsModified);
        Assert.Equal(external, await File.ReadAllBytesAsync(path)); Assert.Single(dialogs.Errors);
        Assert.False(await workspace.SaveAsync(true)); // Cancelled save picker.
        Assert.Equal(path, workspace.FilePath);
    }
    [Fact]
    public async Task CorruptOrBrokenImageOpenPreservesActiveStateWithoutSavePrompt()
    {
        var dialogs = new ProjectDialogsFake { Choice = UnsavedChoice.Save }; var store = ProjectTestData.Store();
        var document = new LiveryDocument(); document.Add(ItemKind.Text, "à conserver");
        var workspace = new ProjectWorkspace(document, store, dialogs); var old = document.CaptureSnapshot(); var selection = document.Selection.ToArray();
        var corrupt = ProjectTestData.FilePath("corrupt.odl"); await File.WriteAllBytesAsync(corrupt, new byte[] { 1, 2, 3 });
        var imageDoc = new LiveryDocument(); imageDoc.Add(ItemKind.Image, image: ProjectTestData.Image());
        var brokenImage = ProjectTestData.FilePath("broken-image.odl");
        await File.WriteAllBytesAsync(brokenImage, ProjectArchiveTests.BrokenImage(ProjectTestData.Encode(imageDoc.CaptureSnapshot())));
        foreach (var path in new[] { corrupt, brokenImage })
        {
            dialogs.OpenPath = path; Assert.False(await workspace.OpenAsync());
            Assert.Same(document, workspace.Document); Assert.Equal(old, document.CaptureSnapshot());
            Assert.Equal(selection, document.Selection); Assert.True(workspace.IsModified); Assert.Equal(1, document.History.UndoCount);
        }
        Assert.Equal(0, dialogs.UnsavedPrompts); Assert.Equal(2, dialogs.Errors.Count);
    }
    [Fact]
    public async Task ReplacementFailureKeepsPreviousValidFileAndDirtyStateWithRecovery()
    {
        var path = ProjectTestData.FilePath("replace-failure.odl"); var initial = new LiveryDocument(); initial.Add(ItemKind.Rectangle);
        var store = ProjectTestData.Store(); await store.SaveAsync(path, initial.CaptureSnapshot(), null);
        var original = await File.ReadAllBytesAsync(path);
        var dialogs = new ProjectDialogsFake { OpenPath = path };
        var workspace = new ProjectWorkspace(new LiveryDocument(), ProjectTestData.Store(new FailingCommitter()), dialogs);
        Assert.True(await workspace.OpenAsync()); workspace.Document.Add(ItemKind.Text, "new");
        Assert.False(await workspace.SaveAsync()); Assert.True(workspace.IsModified);
        Assert.Equal(original, await File.ReadAllBytesAsync(path)); Assert.Single(dialogs.Errors);
        Assert.Contains("secours", dialogs.Errors[0]);
        var recovery = Directory.GetFiles(Path.GetDirectoryName(path)!, ".replace-failure.odl.*.tmp");
        Assert.Single(recovery); Assert.Equal(2, (await store.LoadAsync(recovery[0])).Snapshot.Items.Length);
        Assert.Single((await store.LoadAsync(path)).Snapshot.Items);
    }
    [Fact]
    public async Task SuccessfulReplaceAndDiscardOrSaveBeforeNewAreExplicit()
    {
        var dialogs = new ProjectDialogsFake(); var store = ProjectTestData.Store();
        var document = new LiveryDocument(); document.Add(ItemKind.Rectangle);
        var workspace = new ProjectWorkspace(document, store, dialogs);
        var path = ProjectTestData.FilePath("replace-success.odl"); dialogs.SavePaths.Enqueue(path);
        Assert.True(await workspace.SaveAsync()); document.Add(ItemKind.Ellipse); Assert.True(await workspace.SaveAsync(), string.Join("; ", dialogs.Errors));
        Assert.Equal(2, (await store.LoadAsync(path)).Snapshot.Items.Length);
        document.Add(ItemKind.Text, "third"); dialogs.Choice = UnsavedChoice.Cancel;
        Assert.False(await workspace.NewAsync()); Assert.Same(document, workspace.Document);
        dialogs.Choice = UnsavedChoice.Save; Assert.True(await workspace.NewAsync());
        Assert.Empty(workspace.Document.Items); Assert.Equal(3, (await store.LoadAsync(path)).Snapshot.Items.Length);
        workspace.Document.Add(ItemKind.Rectangle); dialogs.Choice = UnsavedChoice.Discard;
        Assert.True(await workspace.NewAsync()); Assert.Empty(workspace.Document.Items);
    }
    [Fact]
    public async Task OpeningCurrentFileAfterSavePromptLoadsTheNewlySavedContent()
    {
        var dialogs = new ProjectDialogsFake { Choice = UnsavedChoice.Save };
        var workspace = new ProjectWorkspace(new LiveryDocument(), ProjectTestData.Store(), dialogs);
        var path = ProjectTestData.FilePath("open-current.odl"); dialogs.SavePaths.Enqueue(path);
        workspace.Document.Add(ItemKind.Rectangle); Assert.True(await workspace.SaveAsync());
        workspace.Document.Add(ItemKind.Text, "Latest unsaved text"); dialogs.OpenPath = path;
        Assert.True(await workspace.OpenAsync(), string.Join("; ", dialogs.Errors));
        Assert.Equal(2, workspace.Document.Items.Count); Assert.Equal("Latest unsaved text", workspace.Document.Items[1].Text);
        Assert.False(workspace.IsModified);
    }
    [Fact]
    public async Task ConcurrentExternalWriteAtCommitKeepsItsRecoveryCopyAndReportsConflict()
    {
        var path = ProjectTestData.FilePath("commit-race.odl"); var original = new LiveryDocument(); original.Add(ItemKind.Rectangle);
        await ProjectTestData.Store().SaveAsync(path, original.CaptureSnapshot(), null);
        var external = new LiveryDocument(); external.Add(ItemKind.Text, "Concurrent external document");
        var externalBytes = ProjectTestData.Encode(external.CaptureSnapshot());
        var dialogs = new ProjectDialogsFake { OpenPath = path };
        var workspace = new ProjectWorkspace(new LiveryDocument(), ProjectTestData.Store(new RacingCommitter(externalBytes)), dialogs);
        Assert.True(await workspace.OpenAsync()); workspace.Document.Add(ItemKind.Ellipse);
        Assert.False(await workspace.SaveAsync()); Assert.True(workspace.IsModified);
        var recovery = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, ".commit-race.odl.*.recovery"));
        Assert.Equal(externalBytes, await File.ReadAllBytesAsync(recovery));
        Assert.Contains("concurrente", Assert.Single(dialogs.Errors));
    }
    [Fact]
    public async Task EditDuringSaveRemainsDirtyAndUndoFindsCapturedSavePoint()
    {
        using var gate = new GatedCommitter(); var dialogs = new ProjectDialogsFake();
        var document = new LiveryDocument(); document.Add(ItemKind.Rectangle);
        var snapshot = document.CaptureSnapshot(); var store = ProjectTestData.Store(gate);
        var workspace = new ProjectWorkspace(document, store, dialogs);
        var path = ProjectTestData.FilePath("concurrent-edit.odl"); dialogs.SavePaths.Enqueue(path);
        var save = workspace.SaveAsync();
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        document.TransformSelection(DocumentAffine.Translation(17, 9));
        gate.Release.Set(); Assert.True(await save); Assert.True(workspace.IsModified);
        Assert.Equal(snapshot.Items.ToArray(), (await store.LoadAsync(path)).Snapshot.Items.ToArray());
        document.History.Undo(); Assert.False(workspace.IsModified);
    }
    private sealed class FailingCommitter : IProjectFileCommitter
    { public void Commit(string temporary, string destination, string? backup) => throw new IOException("Erreur simulée avant remplacement."); }
    private sealed class RacingCommitter(byte[] bytes) : IProjectFileCommitter
    {
        public void Commit(string temporary, string destination, string? backup)
        {
            File.WriteAllBytes(destination, bytes);
            new LocalProjectFileCommitter().Commit(temporary, destination, backup);
        }
    }
    private sealed class GatedCommitter : IProjectFileCommitter, IDisposable
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new();
        public void Commit(string temporary, string destination, string? backup)
        {
            Entered.SetResult();
            if (!Release.Wait(TimeSpan.FromSeconds(10))) throw new IOException("Test gate timeout");
            new LocalProjectFileCommitter().Commit(temporary, destination, backup);
        }
        public void Dispose() => Release.Dispose();
    }
}

[Collection("Avalonia UI")]
public class ProjectWindowTests
{
    [Fact]
    public async Task CanvasPixelsAndEditableResourcesSurviveAFileRoundTrip()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(async () =>
        {
            var source = new LiveryDocument(); source.Add(ItemKind.Rectangle); source.Add(ItemKind.Ellipse);
            source.Add(ItemKind.Text, "ODL TEST"); source.Add(ItemKind.Image, image: ProjectTestData.Image());
            source.Add(ItemKind.Image, image: ProjectTestData.Image(true));
            var snapshot = source.CaptureSnapshot();
            snapshot = snapshot with { Items = snapshot.Items.Select((item, i) => item with
            {
                Transform = DocumentAffine.Translation(40 + i * 135, 60 + i * 45) * DocumentAffine.Rotation(i * 8),
                Appearance = item.VisualStyle with { Opacity = .65 }
            }).ToImmutableArray() };
            var initial = ProjectTestData.FilePath("render-source.odl"); var saved = ProjectTestData.FilePath("render-saved.odl");
            await ProjectTestData.Store().SaveAsync(initial, snapshot, null);
            var dialogs = new ProjectDialogsFake { OpenPath = initial };
            var w = new MainWindow(dialogs); w.Show(); w.UpdateLayout(); Assert.True(await w.Workspace.OpenAsync());
            byte[] Pixels()
            {
                w.UpdateLayout(); w.Canvas.FitPage();
                using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1100, 760), new Vector(96, 96));
                bitmap.Render(w.Canvas);
                var pixels = new byte[1100 * 760 * 4];
                var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
                try { bitmap.CopyPixels(new PixelRect(0, 0, 1100, 760), pin.AddrOfPinnedObject(), pixels.Length, 1100 * 4); }
                finally { pin.Free(); }
                return pixels;
            }
            var before = Pixels(); dialogs.SavePaths.Enqueue(saved); Assert.True(await w.Workspace.SaveAsync(true));
            Assert.True(await w.Workspace.NewAsync()); dialogs.OpenPath = saved; Assert.True(await w.Workspace.OpenAsync());
            Assert.Equal(before, Pixels()); Assert.Contains(before, b => b != 0);
            Assert.Equal("ODL TEST", w.Document.Items[2].Text);
            w.Close(); await w.LastProjectOperation; return 0;
        }, CancellationToken.None);
    }
    [Fact]
    public async Task ActualCommandsOpenSaveAndCancelNativeClosingEvent()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(async () =>
        {
            var dialogs = new ProjectDialogsFake(); var w = new MainWindow(dialogs); w.Show(); w.UpdateLayout();
            void Click(string name) => w.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click("RectangleButton"); var document = w.Document;
            w.Close(); await w.LastProjectOperation;
            Assert.True(w.IsVisible); Assert.Same(document, w.Document); Assert.True(w.Workspace.IsModified);
            var path = ProjectTestData.FilePath("window.odl"); dialogs.SavePaths.Enqueue(path);
            w.FindControl<TextBox>("TextContentInput")!.Focus();
            var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            w.KeyPressQwerty(PhysicalKey.S, modifier); w.KeyReleaseQwerty(PhysicalKey.S, modifier);
            await w.LastProjectOperation;
            Assert.True(File.Exists(path)); Assert.DoesNotContain("*", w.Title); Assert.Contains(path, w.FindControl<TextBlock>("ProjectLocation")!.Text);
            Click("NewButton"); await w.LastProjectOperation; Assert.Empty(w.Document.Items);
            dialogs.OpenPath = path; Click("OpenButton"); await w.LastProjectOperation;
            Assert.Equal(document.Items, w.Document.Items); Assert.False(w.Workspace.IsModified);
            using var frame = w.CaptureRenderedFrame(); Assert.NotNull(frame);
            w.Document.Select(new[] { w.Document.Items[0].Id });
            Click("DeleteButton"); Assert.Empty(w.Document.Items);
            Click("UndoButton"); Assert.Single(w.Document.Items);
            Click("TextButton"); Assert.Contains("*", w.Title);
            dialogs.Choice = UnsavedChoice.Discard; w.Close(); await w.LastProjectOperation;
            Assert.False(w.IsVisible);
            return 0;
        }, CancellationToken.None);
    }
}
