// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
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
                    for (int step = 0; step < 24; step++)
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
                    }
                    Assert.NotEmpty(intervals);
                    var timer = Stopwatch.StartNew();
                    var graph = OdlGraphMapper.Capture(document);
                    Assert.Single(graph.Scene.Resources);
                    using (var stream = File.Create(path)) OdlArchive.Write(stream, graph);
                    var save = timer.Elapsed.TotalMilliseconds;
                    long bytes = new FileInfo(path).Length;
                    timer.Restart();
                    using (var stream = File.OpenRead(path))
                        Assert.Equal(count, LinkedCloneService.Leaves(OdlArchive.Read(stream).Document).OfType<LinkedCloneShape>().Count());
                    var reopen = timer.Elapsed.TotalMilliseconds;
                    using var process = Process.GetCurrentProcess();
                    process.Refresh();
                    var gpu = await GpuMemory(process.Id);
                    var active = Memory(false);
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
                        clones = count, active.PrivateRamBytes, active.WorkingSetBytes, active.ManagedBytes,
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

    private sealed record CloneMemorySample(long PrivateRamBytes, long WorkingSetBytes, long ManagedBytes);

    private static CloneMemorySample Memory(bool collect)
    {
        if (collect)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        using var process = Process.GetCurrentProcess();
        return new(process.PrivateMemorySize64, process.WorkingSet64, GC.GetTotalMemory(collect));
    }

    private static double Percentile(List<double> values, double fraction)
    {
        values.Sort();
        return values[(int)Math.Ceiling(values.Count * fraction) - 1];
    }

    private static async Task<(long Dedicated, long Shared)?> GpuMemory(int id)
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
        sample.StartInfo.ArgumentList.Add($"$m = Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -ErrorAction Stop | Where-Object Name -Like 'pid_{id}_*'; if ($m) {{ '{{0}} {{1}}' -f [long](($m | Measure-Object DedicatedUsage -Sum).Sum), [long](($m | Measure-Object SharedUsage -Sum).Sum) }}");
        sample.Start();
        var stdout = sample.StandardOutput.ReadToEndAsync();
        var stderr = sample.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try { await sample.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { sample.Kill(); await sample.WaitForExitAsync(); return null; }
        _ = await stderr;
        var parts = (await stdout).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return sample.ExitCode == 0 && parts.Length == 2 && long.TryParse(parts[0], out var dedicated) &&
            long.TryParse(parts[1], out var shared) ? (dedicated, shared) : null;
    }
}
