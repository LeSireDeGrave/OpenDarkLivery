// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public class CandidateBoundaryTests
{
    [Fact]
    public void RuntimeContainsNoHardwareOrManufacturingTypes()
    {
        var forbidden = new Regex("Laser|Grbl|GCode|Ruida|ProductionPanel|MachinePanel", RegexOptions.IgnoreCase);
        var assembly = typeof(MainWindow).Assembly;
        Assert.DoesNotContain(assembly.GetTypes(), type => forbidden.IsMatch(type.FullName!));
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(), a => a.Name == "System.IO.Ports");
        Assert.DoesNotContain(typeof(ILayer).GetProperties(), p => new[] { "Parameters", "Operation", "Priority", "ConceptualOperation", "OutputEnabled" }.Contains(p.Name));
    }

    [Fact]
    public void LegacyNativeIoFailsBeforeMutatingFileOrDocument()
    {
        Directory.CreateDirectory(CandidatePaths.DataDirectory);
        var path = Path.Combine(CandidatePaths.DataDirectory, "protected-native-io.odg");
        File.WriteAllText(path, "fictitious original");
        var document = new Document(); var layer = document.ActiveLayer;
        Assert.Throws<NotSupportedException>(() => document.Save(path));
        Assert.Equal("fictitious original", File.ReadAllText(path));
        Assert.Throws<NotSupportedException>(() => document.Load(path));
        Assert.Same(layer, document.ActiveLayer);
    }

    [Fact]
    public void GenericWorkspaceRetainsValidatedAtomicBounds()
    {
        var bounds = new GraphicsWorkspaceBounds();
        Assert.Equal(400, bounds.WidthMm); Assert.Equal(400, bounds.HeightMm);
        bounds.Set(800, 500);
        Assert.Throws<ArgumentOutOfRangeException>(() => bounds.Set(1200, double.NaN));
        Assert.Equal(800, bounds.WidthMm); Assert.Equal(500, bounds.HeightMm);
    }
}

[Collection("Avalonia controls")]
public class CandidateShellTests : IClassFixture<UiSmokeSession>
{
    private readonly UiSmokeSession _runtime;
    public CandidateShellTests(UiSmokeSession runtime) => _runtime = runtime;

    [Fact]
    public async Task OpenedHandlerDoesNotStartTheOriginalOdgIntegrationEndpoint()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await _runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow();
            typeof(MainWindow).GetMethod("OnWindowOpened", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(fixture.Window, new object[] { fixture.Window, EventArgs.Empty });
            fixture.Flush();
            Assert.Null(typeof(MainWindow).GetField("_localCommandBridge", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(fixture.Window));
        }, timeout.Token);
    }

    [Fact]
    public async Task ActualNewCommandCancelPreservesUnsavedCandidateAndOffersOdlSave()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await _runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow();
            fixture.Create(ShapeType.Rectangle, "toolbar");
            var document = fixture.Model.Document;
            var original = Assert.Single(document.ActiveLayer.Shapes);
            var history = document.History.UndoCount;
            fixture.Command("file.new");
            var dialog = Assert.Single(fixture.Window.OwnedWindows);
            Assert.Equal("SaveChangesDialog", dialog.Name);
            Assert.True(dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "SaveChangesSave").IsEnabled);
            fixture.Confirm("Annuler");
            Assert.Same(document, fixture.Model.Document);
            Assert.Same(original, Assert.Single(document.ActiveLayer.Shapes));
            Assert.Equal(history, document.History.UndoCount);
            Assert.True(document.IsModified);
        }, timeout.Token);
    }

    [Fact]
    public async Task ActualOdgShellPanelsCanvasAndFileSafetyAreRetained()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await _runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow();
            var window = fixture.Window;
            Assert.NotNull(window.FindControl<CanvasViewportControl>("CanvasViewport"));
            Assert.NotNull(window.FindControl<DockWorkspace>("DockShell"));
            Assert.NotNull(window.FindControl<ObjectBrowserControl>("ObjectBrowserView"));
            Assert.NotNull(window.FindControl<ShapePropertiesControl>("ShapePropertiesView"));
            foreach (var name in new[] { "MachinePanel", "ProductionPanel", "MaterialsPanel" })
                Assert.Null(window.FindControl<Control>(name));
            Assert.DoesNotContain(window.FindControl<DockWorkspace>("DockShell")!.Layout.Panels,
                p => p.Id is "machine" or "materials" or "production");
            foreach (var id in new[] { "file.save", "file.saveAs", "file.open" })
                Assert.True(window.UiCommands.FindCommand(id)!.CanExecute(null));
            foreach (var name in new[] { "SaveProjectMenu", "SaveAsProjectMenu", "OpenProjectMenu" })
                Assert.True(window.FindControl<MenuItem>(name)!.IsEnabled);
            Assert.False(window.FindControl<MenuItem>("PageSetupMenu")!.IsEnabled);
            var page = new PageSetupDialog();
            Assert.Null(page.FindControl<ComboBox>("WorkTypeCombo"));
            Assert.NotNull(page.FindControl<TextBox>("WidthBox"));
            Assert.NotNull(page.FindControl<TextBox>("HeightBox"));
            Assert.Null(typeof(PageSetupDialog).GetProperty("WorkType"));
            fixture.Create(ShapeType.Rectangle, "toolbar"); fixture.Create(ShapeType.Ellipse, "toolbar");
            using var frame = window.CaptureRenderedFrame(); Assert.NotNull(frame);
            Directory.CreateDirectory(CandidatePaths.DataDirectory);
            using var output = File.Create(Path.Combine(CandidatePaths.DataDirectory, "candidate-shell.png"));
            frame.Save(output, PngBitmapEncoderOptions.Default);
        }, timeout.Token);
    }
}
