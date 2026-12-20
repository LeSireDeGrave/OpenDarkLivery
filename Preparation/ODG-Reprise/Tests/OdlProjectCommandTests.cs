// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public class OdlProjectCommandTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    [Fact]
    public async Task ActualClosingConfirmationHonorsCancelAndCanceledSavePicker()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow(); fixture.Create(ShapeType.Rectangle, "toolbar");
            var closing = (EventHandler<WindowClosingEventArgs>)typeof(MainWindow)
                .GetMethod("OnWindowClosing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .CreateDelegate(typeof(EventHandler<WindowClosingEventArgs>), fixture.Window);
            fixture.Window.Closing += closing;
            fixture.Window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(null);
            fixture.Window.Close(); fixture.Flush(); fixture.Confirm("Annuler");
            Assert.True(fixture.Window.IsVisible); Assert.True(fixture.Model.Document.IsModified);
            fixture.Window.Close(); fixture.Flush(); fixture.Confirm("Enregistrer"); fixture.Flush();
            Assert.True(fixture.Window.IsVisible); Assert.True(fixture.Model.Document.IsModified);
            fixture.Window.Close(); fixture.Flush(); fixture.Confirm("Ne pas enregistrer"); fixture.Flush();
            Assert.False(fixture.Window.IsVisible);
        }, timeout.Token);
    }
    [Fact]
    public async Task V1FileCommandsRequireExplicitSeparateV2SaveAndHonorOverwriteCancel()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(async () =>
        {
            using var fixture = new UiSmokeWindow();
            var original = OdlPersistenceTests.ReferenceV1(); var sourceBytes = File.ReadAllBytes(original);
            var selectedPath = original; var messages = new List<string>();
            fixture.Window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(selectedPath);
            fixture.Window.OdlMessageForTests = (_, message) => { messages.Add(message); return Task.CompletedTask; };
            int confirmations=0;
            fixture.Window.OdlConfirmForTests = (_, _) => { confirmations++;return Task.FromResult(false); };
            fixture.Command("file.open"); await fixture.Window.OdlLastOperation;
            Assert.False(fixture.Model.Document.IsModified); Assert.Contains(messages, m => m.Contains("V1") && m.Contains("V2"));
            var ids = fixture.Model.Document.ActiveLayer.Shapes.Select(s => s.Id).ToArray();
            fixture.Command("file.save"); await fixture.Window.OdlLastOperation;
            Assert.Equal(sourceBytes, File.ReadAllBytes(original)); Assert.Equal(original, fixture.Model.Document.FilePath);
            Assert.Contains(messages, m => m.Contains("distinct"));
            Assert.Equal(0,confirmations);
            selectedPath = OdlPersistenceTests.Output("explicit-v2.odl");
            fixture.Command("file.save"); await fixture.Window.OdlLastOperation;
            Assert.True(File.Exists(selectedPath)); Assert.Equal(selectedPath, fixture.Model.Document.FilePath);
            Assert.Equal(sourceBytes, File.ReadAllBytes(original));
            var saved = selectedPath; var existing = OdlPersistenceTests.Output("do-not-overwrite.odl");
            File.WriteAllBytes(existing, sourceBytes); selectedPath = existing;
            int picks=0;
            fixture.Window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(++picks==1 ? selectedPath : null);
            fixture.Command("file.saveAs"); await fixture.Window.OdlLastOperation;
            Assert.Equal(2,picks);
            Assert.Equal(1,confirmations);
            Assert.Equal(sourceBytes, File.ReadAllBytes(existing)); Assert.Equal(saved, fixture.Model.Document.FilePath);
            Assert.Equal(ids, fixture.Model.Document.ActiveLayer.Shapes.Select(s => s.Id));
            return true;
        }, timeout.Token);
    }
    [Fact]
    public async Task ActualOdgFileCommandsSaveOpenCancelAndRestoreSavepoints()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await runtime.Session.Dispatch(async () =>
        {
            using var fixture = new UiSmokeWindow();
            var path = OdlPersistenceTests.Output("commands.odl"); var messages = new List<string>();
            fixture.Window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(path);
            fixture.Window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
            fixture.Window.OdlMessageForTests = (_, m) => { messages.Add(m); return Task.CompletedTask; };
            fixture.Create(ShapeType.Rectangle, "toolbar");
            fixture.Command("file.saveAs"); await fixture.Window.OdlLastOperation;
            Assert.True(File.Exists(path)); Assert.False(fixture.Model.Document.IsModified);
            Assert.DoesNotContain("*", fixture.Window.Title); fixture.Flush();
            Assert.True(fixture.Window.FindControl<MenuItem>("SaveProjectMenu")!.IsEnabled);
            fixture.Create(ShapeType.Ellipse, "toolbar"); Assert.True(fixture.Model.Document.IsModified);
            fixture.Command("edit.undo"); Assert.False(fixture.Model.Document.IsModified);
            fixture.Command("edit.redo"); Assert.True(fixture.Model.Document.IsModified);
            fixture.Command("file.save"); await fixture.Window.OdlLastOperation; Assert.Empty(messages);
            Assert.Equal(2, OdlPersistenceTests.Decode(File.ReadAllBytes(path)).Document.ActiveLayer.Shapes.Count);
            fixture.Window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(null);
            fixture.Command("file.open"); await fixture.Window.OdlLastOperation;
            Assert.Equal(2, fixture.Model.Document.ActiveLayer.Shapes.Count);
            fixture.Window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(path);
            fixture.Command("file.open"); await fixture.Window.OdlLastOperation;
            Assert.Equal(2, fixture.Model.Document.ActiveLayer.Shapes.Count);
            Assert.Equal(0, fixture.Model.Document.History.UndoCount); Assert.Empty(fixture.Selection.GetSelectedShapes());
            Assert.False(fixture.Model.Document.IsModified);
            fixture.Create(ShapeType.Rectangle, "toolbar"); fixture.Command("file.new");
            var other = fixture.ActiveWorkshop;
            Assert.NotSame(fixture.Window, other);
            var created = Assert.IsType<MainWindowViewModel>(other.DataContext).Document;
            Assert.Empty(created.ActiveLayer.Shapes);
            Assert.False(created.IsModified);
            Assert.Equal(3, fixture.Model.Document.ActiveLayer.Shapes.Count);
            Assert.True(fixture.Model.Document.IsModified);
            Assert.True(other.UiCommands.TryExecute("workshop.previous"));
            Assert.Same(fixture.Window, fixture.ActiveWorkshop);
            const BindingFlags handlers = BindingFlags.Instance | BindingFlags.NonPublic;
            fixture.Window.Closing += typeof(MainWindow).GetMethod("OnWindowClosing", handlers)!
                .CreateDelegate<EventHandler<WindowClosingEventArgs>>(fixture.Window);
            fixture.Window.Close();
            var dialog = Assert.Single(fixture.Window.OwnedWindows);
            Assert.True(dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "SaveChangesSave").IsEnabled);
            fixture.Confirm("Annuler"); Assert.Equal(3, fixture.Model.Document.ActiveLayer.Shapes.Count);
            Assert.Same(fixture.Window, fixture.ActiveWorkshop);
            fixture.Window.Close(); fixture.Confirm("Ne pas enregistrer");
            Assert.Same(other, fixture.ActiveWorkshop);
            Assert.Empty(created.ActiveLayer.Shapes); Assert.False(created.IsModified);
            Assert.Equal(2, OdlPersistenceTests.Decode(File.ReadAllBytes(path)).Document.ActiveLayer.Shapes.Count);
            return true;
        }, timeout.Token);
    }

    [Fact]
    public async Task InvalidProjectPreservesSelectionHistoryAndExistingDrawing()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(async () =>
        {
            var path = OdlPersistenceTests.Output("invalid-ui.odl"); File.WriteAllText(path, "fictitious invalid archive");
            using var fixture = new UiSmokeWindow(); fixture.Create(ShapeType.Rectangle, "toolbar");
            var original = fixture.Model.Document.ActiveLayer.Shapes.Single(); fixture.Click(fixture.Ink(original));
            var messages = new List<string>();
            fixture.Window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(path);
            fixture.Window.OdlMessageForTests = (_, m) => { messages.Add(m); return Task.CompletedTask; };
            fixture.Command("file.open"); await fixture.Window.OdlLastOperation;
            Assert.Same(original, fixture.Model.Document.ActiveLayer.Shapes.Single());
            Assert.Same(original, fixture.Selection.GetSelectedShapes().Single());
            Assert.Equal(1, fixture.Model.Document.History.UndoCount); Assert.True(fixture.Model.Document.IsModified);
            Assert.Empty(fixture.Window.OwnedWindows); Assert.Single(messages);
            return true;
        }, timeout.Token);
    }

    [Fact]
    public async Task V1TextUsesSameFormattedLayoutAndClippingInExistingRenderer()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var loaded = await new OdlFileStore().LoadAsync(OdlPersistenceTests.ReferenceV1());
        await runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow();
            ((Document)fixture.Model.Document).AdoptOdl(loaded.Project.Document, null);
            // Reuse the same live text control used by the candidate canvas.
            var text = LinkedCloneService.Nodes(fixture.Model.Document).OfType<TextShape>().Single();
            var frame = text.OdlV1Box!;
            var control = new VectorTextControl(text, Avalonia.Media.FontFamily.Default);
            control.Measure(Avalonia.Size.Infinity); control.Arrange(new Avalonia.Rect(control.DesiredSize));
            Assert.Equal(frame.Width, control.DesiredSize.Width); Assert.Equal(frame.Height, control.DesiredSize.Height);
            using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize((int)Math.Ceiling(frame.Width), (int)Math.Ceiling(frame.Height)));
            bitmap.Render(control);
            var reference = new LegacyTextReference(text.Content, frame.Width, frame.Height, text.VisualStyle.FillColor);
            reference.Measure(Avalonia.Size.Infinity); reference.Arrange(new Avalonia.Rect(control.DesiredSize));
            using var expected = new Avalonia.Media.Imaging.RenderTargetBitmap(bitmap.PixelSize); expected.Render(reference);
            using var a = new MemoryStream(); using var b = new MemoryStream();
            bitmap.Save(a, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            expected.Save(b, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            Assert.Equal(b.ToArray(), a.ToArray());
            Assert.Equal(frame.Width, text.Width, 8); Assert.Equal(frame.Height, text.Height, 8);
        }, timeout.Token);
    }
    private sealed class LegacyTextReference(string content, double width, double height, VectorColor color) : Control
    {
        protected override Avalonia.Size MeasureOverride(Avalonia.Size availableSize) => new(width, height);
        public override void Render(Avalonia.Media.DrawingContext context)
        {
            var formatted = new Avalonia.Media.FormattedText(content, System.Globalization.CultureInfo.CurrentCulture,
                Avalonia.Media.FlowDirection.LeftToRight, new Avalonia.Media.Typeface(Avalonia.Media.FontFamily.Default), 28,
                new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(color.A, color.R, color.G, color.B)))
                { MaxTextWidth = width, MaxTextHeight = height };
            using (context.PushClip(new Avalonia.Rect(0, 0, width, height))) context.DrawText(formatted, default);
        }
    }
}
