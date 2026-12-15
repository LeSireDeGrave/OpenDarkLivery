// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.ViewModels;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    [Fact]
    [Trait("Qualification", "GuideSymmetryWindows")]
    public async Task GuideCloneWindowsBenchmark()
    {
        var output = Environment.GetEnvironmentVariable("ODL_CLONE_BENCHMARK");
        if (!OperatingSystem.IsWindows() || output == null) return;
        Directory.CreateDirectory(output);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var previous = CandidatePaths.DataDirectory;
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(output, "profile"));
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var desktop = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Benchmark((MainWindow)desktop.MainWindow!); }
                    catch (Exception ex) { done.TrySetException(ex); }
                    finally { desktop.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                done.TrySetResult();
            }
            catch (Exception ex) { done.TrySetException(ex); }
            finally { CandidatePaths.UseDataDirectory(previous); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromMinutes(5));

        async Task Benchmark(MainWindow editor)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var newProject = typeof(MainWindow).GetMethod("NewProjectAsync", flags)!.CreateDelegate<Func<Task>>(editor);
            editor.OdlConfirmForTests = (_, _) => Task.FromResult(true);
            await newProject();
            editor.WindowState = WindowState.Normal;
            editor.Width = 1550;
            editor.Height = 1000;
            var document = (Document)((MainWindowViewModel)editor.DataContext!).Document;
            var redraw = typeof(MainWindow).GetMethod("RedrawShapes", flags)!.CreateDelegate<Action>(editor);
            document.PageBounds = new(0, 0, 480, 320);
            var axis = new WorkspaceGuide(GuideOrientation.Vertical, 135) { Symmetry = new(IsLive: true) };
            document.Guides.Add(axis);
            var raster = new byte[256 * 256 * 4];
            for (var y = 0; y < 256; y++)
            for (var x = 0; x < 256; x++)
            {
                int at = (y * 256 + x) * 4;
                raster[at] = (byte)x; raster[at + 1] = (byte)y;
                raster[at + 2] = 190; raster[at + 3] = 255;
            }
            var pixels = ImagePixels.FromRgba(256, 256, raster);
            var image = new ImageShape(pixels, new(80, 65), name: "Motif raster partagé");
            image.Resize(12, 12);
            var master = new GroupShape([image, new TextShape(new(80, 71), "PX"), new TriangleShape(new(82, 59), 4, 4)]);
            document.ActiveLayer.AddShape(master);
            var measurements = new List<object>();
            var clones = new List<LinkedCloneShape>();
            var path = Path.Combine(output, "mesure-temp.odl");
            var configuredCount = Environment.GetEnvironmentVariable("ODL_CLONE_COUNT");
            var counts = configuredCount == null ? new[] { 1, 16, 64, 128 } : [int.Parse(configuredCount)];
            try
            {
                foreach (var count in counts)
                {
                    while (clones.Count < count)
                    {
                        var index = clones.Count;
                        new GuideDuplication(document, axis, axis.Symmetry!, [master]).Apply(_ => { });
                        var clone = Assert.IsType<LinkedCloneShape>(document.ActiveLayer.Shapes[1]);
                        clone.MoveTo(155 + index % 16 * 18, 30 + index / 16 * 24);
                        clones.Add(clone);
                    }
                    redraw();
                    await Frame();
                    var propagation = new List<double>();
                    var redrawTimes = new List<double>();
                    long projectionBytes = 0, redrawBytes = 0;
                    int rebuiltProjections = 0, replacedVisuals = 0;
                    var intervals = new List<double>();
                    var projections = clones.Select(clone => clone.Materialize()).ToArray();
                    var visuals = ImageControls();
                    var previousFrame = await Frame();
                    using var process = Process.GetCurrentProcess();
                    var cpu = process.TotalProcessorTime;
                    var elapsed = Stopwatch.StartNew();
                    var total = GC.GetTotalAllocatedBytes(true);
                    object? cold = null;
                    for (int step = 0; step < 101; step++)
                    {
                        var started = Stopwatch.GetTimestamp();
                        var allocated = GC.GetAllocatedBytesForCurrentThread();
                        master.Translate(step % 2 == 0 ? .4 : -.4, 0);
                        using (new LinkedCloneReadScope())
                        for (var index = 0; index < clones.Count; index++)
                        {
                            var materialized = Assert.IsAssignableFrom<IGroupShape>(clones[index].Materialize());
                            if (!ReferenceEquals(materialized, projections[index])) rebuiltProjections++;
                            projections[index] = (IShape)materialized;
                            Assert.Same(pixels, materialized.Children.OfType<ImageShape>().Single().Pixels);
                        }
                        projectionBytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
                        propagation.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                        started = Stopwatch.GetTimestamp();
                        allocated = GC.GetAllocatedBytesForCurrentThread();
                        redraw();
                        redrawTimes.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                        redrawBytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
                        var updated = ImageControls();
                        replacedVisuals += updated.Count(control => !visuals.Contains(control));
                        visuals = updated;
                        var frame = await Frame();
                        if (frame > previousFrame) intervals.Add((frame - previousFrame).TotalMilliseconds);
                        previousFrame = frame;
                        if (step == 0)
                        {
                            cold = new { memory = Memory(false), frameMs = intervals.Single(), propagationMs = propagation.Single(),
                                redrawMs = redrawTimes.Single(), projectionBytes, redrawBytes };
                            propagation.Clear();
                            redrawTimes.Clear();
                            intervals.Clear();
                            projectionBytes = redrawBytes = rebuiltProjections = replacedVisuals = 0;
                            process.Refresh();
                            cpu = process.TotalProcessorTime;
                            elapsed.Restart();
                            total = GC.GetTotalAllocatedBytes(true);
                        }
                    }
                    var allocatedBytes = GC.GetTotalAllocatedBytes(true) - total;
                    process.Refresh();
                    var cpuPercent = (process.TotalProcessorTime - cpu).TotalMilliseconds * 100 /
                        (elapsed.Elapsed.TotalMilliseconds * Environment.ProcessorCount);
                    var active = Memory(false);
                    Assert.NotEmpty(intervals);
                    double firstSave = 0, firstReopen = 0, save = 0, reopen = 0;
                    long bytes = 0;
                    for (var pass = 0; pass < 2; pass++)
                    {
                        var timer = Stopwatch.StartNew();
                        var graph = OdlGraphMapper.Capture(document);
                        Assert.Single(graph.Scene.Resources);
                        using (var stream = File.Create(path)) OdlArchive.Write(stream, graph);
                        save = timer.Elapsed.TotalMilliseconds;
                        bytes = new FileInfo(path).Length;
                        timer.Restart();
                        using (var stream = File.OpenRead(path))
                            Assert.Equal(count, LinkedCloneService.Leaves(OdlArchive.Read(stream).Document).OfType<LinkedCloneShape>().Count());
                        reopen = timer.Elapsed.TotalMilliseconds;
                        if (pass == 0) (firstSave, firstReopen) = (save, reopen);
                    }
                    // CIM can take longer than the entire timed series. Keep animating
                    // in a separate pass so the query samples an active compositor.
                    var gpuTask = GpuMemory(process.Id);
                    int extraFrames = 0;
                    while (!gpuTask.IsCompleted)
                    {
                        master.Translate(.4, 0);
                        redraw();
                        await Frame();
                        master.Translate(-.4, 0);
                        redraw();
                        await Frame();
                        extraFrames += 2;
                    }
                    var gpu = await gpuTask;
                    var project = new LiveryProject("acr", "Peugeot306IIMaxi", "Kit Car", "Peugeot306IIMaxi_Body",
                        1440, 960, Guid.Empty, null, null, true, [], null, [], pixels.ContentKey, null, null);
                    var texture = editor.CaptureLiveryPaint(document, project, null, 1440, 960,
                        preserveAlpha: true, applyUvPadding: false);
                    Assert.True(texture.Distinct().Count() > 16);
                    var textureSha256 = Convert.ToHexString(SHA256.HashData(texture));
                    if (Environment.GetEnvironmentVariable("ODL_CLONE_CHECK_REUSE") == "1" && count > 0)
                    {
                        redraw();
                        var stable = ImageControls();
                        redraw();
                        Assert.Equal(count, ImageControls().Count(stable.Contains));
                        clones[0].Rotate(13);
                        redraw();
                        Assert.Equal(count - 1, ImageControls().Count(stable.Contains));
                        master.VisualStyle.Opacity = .65;
                        redraw();
                        Assert.DoesNotContain(ImageControls(), stable.Contains);
                        master.VisualStyle.Opacity = 1;
                        clones[0].Rotate(-13);
                    }
                    if (Environment.GetEnvironmentVariable("ODL_CLONE_CYCLES") == "1")
                        await CheckCycles(editor, document, path, output);
                    object? release = null;
                    if (configuredCount != null)
                    {
                        var weakProjections = projections.Select(projection => new WeakReference<IShape>(projection)).ToArray();
                        Array.Clear(projections);
                        visuals.Clear();
                        var weak = clones.Select(clone => new WeakReference<LinkedCloneShape>(clone)).ToArray();
                        foreach (var clone in clones) document.ActiveLayer.RemoveShape(clone);
                        clones.Clear();
                        redraw();
                        await Frame();
                        var afterDelete = Memory(true);
                        var retainedByHistory = weak.Count(reference => reference.TryGetTarget(out _));
                        var projectionsAfterDelete = weakProjections.Count(reference => reference.TryGetTarget(out _));
                        document.History.Clear();
                        redraw();
                        await Frame();
                        var afterHistory = Memory(true);
                        var retainedAfterHistory = weak.Count(reference => reference.TryGetTarget(out _));
                        var recovery = (Task)typeof(MainWindow).GetField("_recoveryWrite", flags)!.GetValue(editor)!;
                        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        editor.Closed += (_, _) => closed.TrySetResult();
                        editor.Close();
                        if (!closed.Task.IsCompleted)
                        {
                            var confirm = Assert.Single(editor.OwnedWindows, window => window.Name == "SaveChangesDialog");
                            var discard = Assert.Single(confirm.GetVisualDescendants().OfType<Button>(), button => button.Name == "SaveChangesDontSave");
                            discard.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        }
                        await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));
                        await recovery;
                        await Task.Delay(150);
                        var afterClose = Memory(true);
                        var retainedAfterClose = weak.Count(reference => reference.TryGetTarget(out _));
                        release = new { afterDelete, retainedByHistory, projectionsAfterDelete, afterHistory, retainedAfterHistory, afterClose, retainedAfterClose };
                    }
                    measurements.Add(new
                    {
                        clones = count, textureSha256, cold, firstSave, firstReopen, allocatedBytes, cpuPercent, gpuPercent = gpu?.Load, extraFrames,
                        active.PrivateRamBytes, active.WorkingSetBytes, active.ManagedBytes, active.Handles, active.CommittedHeap, active.Gdi, active.UserObjects,
                        frameP99Ms = Percentile(intervals, .99), frames = intervals.Count,
                        dedicatedVramBytes = gpu?.Dedicated, sharedGpuBytes = gpu?.Shared,
                        frameMedianMs = Percentile(intervals, .50), frameP95Ms = Percentile(intervals, .95),
                        propagationMedianMs = Percentile(propagation, .50), propagationP95Ms = Percentile(propagation, .95),
                        redrawP95Ms = Percentile(redrawTimes, .95), projectionBytes, redrawBytes, rebuiltProjections, replacedVisuals, release,
                        saveMs = save, reopenMs = reopen, archiveBytes = bytes
                    });
                    File.WriteAllText(Path.Combine(output, "paliers.json"), JsonSerializer.Serialize(measurements,
                        new JsonSerializerOptions { WriteIndented = true }));
                }
            }
            finally { File.Delete(path); }

            HashSet<Views.DocumentImageControl> ImageControls() => editor.GetVisualDescendants().OfType<Views.DocumentImageControl>().ToHashSet();

            async Task<TimeSpan> Frame()
            {
                var completion = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
                editor.RequestAnimationFrame(time => completion.TrySetResult(time));
                return await completion.Task.WaitAsync(TimeSpan.FromSeconds(8));
            }
        }
    }

    private static async Task CheckCycles(MainWindow owner, Document original, string path, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var tabs = new List<WeakReference>();
        var documents = new List<WeakReference>();
        var removed = new List<WeakReference>();
        var samples = new List<object>();
        var initial = original.ActiveLayer.Shapes.ToArray();
        for (int i = 1; i <= 20; i++)
        {
            await Cycle();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(100);
            var memory = Memory(true);
            samples.Add(new { cycle = i, memory, windows = tabs.Count(w => w.IsAlive),
                documents = documents.Count(w => w.IsAlive), clones = removed.Count(w => w.IsAlive) });
            File.WriteAllText(Path.Combine(output, "cycles.json"), JsonSerializer.Serialize(samples));
            Assert.Equal(initial, original.ActiveLayer.Shapes.ToArray());
        }
        Assert.DoesNotContain(tabs.Take(19), w => w.IsAlive);
        Assert.DoesNotContain(documents.Take(19), w => w.IsAlive);
        Assert.DoesNotContain(removed.Take(19), w => w.IsAlive);

        async Task Cycle()
        {
            var tab = (MainWindow)typeof(MainWindow).GetMethod("NewWorkshopTab", flags)!.Invoke(owner, [true])!;
            tabs.Add(new(tab));
            tab.OdlConfirmForTests = (_, _) => Task.FromResult(true);
            await (Task)typeof(MainWindow).GetMethod("OpenOdlProjectAsync", flags)!.Invoke(tab, [path])!;
            var doc = (Document)((MainWindowViewModel)tab.DataContext!).Document;
            documents.Add(new(doc));
            Assert.NotSame(original, doc);
            var source = Assert.Single(doc.ActiveLayer.Shapes.OfType<GroupShape>());
            var guide = Assert.Single(doc.Guides);
            new GuideDuplication(doc, guide, guide.Symmetry!, [source]).Apply(_ => { });
            var clone = Assert.IsType<LinkedCloneShape>(doc.ActiveLayer.Shapes[1]);
            removed.Add(new(clone));
            var projection = clone.Materialize();
            source.Translate(.75, 0);
            Assert.NotSame(projection, clone.Materialize());
            clone.Rotate(17);
            var bounds = clone.GetWorldBounds();
            Assert.True(LinkedCloneService.Delete(doc, [clone], CloneSourceDeletion.DeleteClones));
            doc.History.Undo();
            Assert.Contains(clone, doc.ActiveLayer.Shapes);
            Assert.Equal(bounds, clone.GetWorldBounds());
            doc.History.Redo();
            Assert.DoesNotContain(clone, doc.ActiveLayer.Shapes);
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.Closed += (_, _) => closed.TrySetResult();
            tab.Close();
            if (!closed.Task.IsCompleted)
            {
                var dialog = Assert.Single(tab.OwnedWindows, w => w.Name == "SaveChangesDialog");
                var discard = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => b.Name == "SaveChangesDontSave");
                discard.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetGuiResources(IntPtr process, int flags);

    private sealed record CloneMemorySample(long PrivateRamBytes, long WorkingSetBytes, long ManagedBytes,
        int Handles, long CommittedHeap, int Gdi, int UserObjects);

    private static CloneMemorySample Memory(bool collect)
    {
        if (collect)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        using var process = Process.GetCurrentProcess();
        return new(process.PrivateMemorySize64, process.WorkingSet64, GC.GetTotalMemory(collect), process.HandleCount,
            GC.GetGCMemoryInfo().TotalCommittedBytes, GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
    }

    private static double Percentile(List<double> values, double fraction)
    {
        values.Sort();
        return values[(int)Math.Ceiling(values.Count * fraction) - 1];
    }

    private static async Task<(long Dedicated, long Shared, long Load)?> GpuMemory(int id)
    {
        using var sample = new Process
        {
            StartInfo = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            }
        };
        sample.StartInfo.ArgumentList.Add("-NoProfile");
        sample.StartInfo.ArgumentList.Add("-Command");
        sample.StartInfo.ArgumentList.Add($"$g = Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine | Where-Object Name -Like 'pid_{id}_*'; $m = Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -ErrorAction Stop | Where-Object Name -Like 'pid_{id}_*'; if ($m) {{ '{{0}} {{1}} {{2}}' -f [long](($m | Measure-Object DedicatedUsage -Sum).Sum), [long](($m | Measure-Object SharedUsage -Sum).Sum), [long](($g | Measure-Object UtilizationPercentage -Maximum).Maximum) }}");
        sample.Start();
        var stdout = sample.StandardOutput.ReadToEndAsync();
        var stderr = sample.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try { await sample.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { sample.Kill(); await sample.WaitForExitAsync(); return null; }
        _ = await stderr;
        var parts = (await stdout).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return sample.ExitCode == 0 && parts.Length == 3 && long.TryParse(parts[0], out var dedicated) &&
            long.TryParse(parts[1], out var shared) && long.TryParse(parts[2], out var load) ? (dedicated, shared, load) : null;
    }
}
