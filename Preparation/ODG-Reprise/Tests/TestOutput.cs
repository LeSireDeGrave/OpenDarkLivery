// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace OpenDarkLivery.Candidate.Tests;

// Generated evidence only. Source/fixture readers must not use this helper.
internal sealed class TestOutputRun
{
    private readonly ConcurrentDictionary<string, TestOutputCase> _cases = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    internal string Root { get; }
    internal string Id => Path.GetFileName(Root);
    internal static readonly JsonSerializerOptions Json = new()
    { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    internal TestOutputRun(string? requestedRoot = null)
    {
        if (requestedRoot == null)
        {
            var created = System.IO.Directory.CreateTempSubdirectory($"odg-tests-{Environment.ProcessId}-");
            // Resolve ordinary OS temp aliases (e.g. macOS /var) once, before use.
            Root = Path.Combine(PhysicalDirectory(created.Parent!.FullName), created.Name);
        }
        else
        {
            if (!Path.IsPathFullyQualified(requestedRoot) || requestedRoot.Replace('\\', '/').Split('/').Any(p => p is "." or ".."))
                throw new ArgumentException("ODG_TEST_OUTPUT_ROOT must be an absolute new directory under the physical OS temp directory.");
            Root = Path.GetFullPath(requestedRoot);
            var temporaryRoot = PhysicalDirectory(Environment.GetEnvironmentVariable("ODL_REPRISE_OUTPUT_BASE") ?? Path.GetTempPath());
            if (!Inside(temporaryRoot, Root)) throw new IOException("A configured test output root must be below the physical OS temp directory.");
            Parts(Path.GetRelativePath(temporaryRoot, Root));
            if (Path.GetRelativePath(temporaryRoot, Root).Replace('\\', '/').Split('/').Any(p =>
                p.Equals("artifacts", StringComparison.OrdinalIgnoreCase) || p.Equals("TestResults", StringComparison.OrdinalIgnoreCase) || p.Equals("TestData", StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Historical result and fixture directories cannot own test output roots.");
            CheckDirectories(Path.GetDirectoryName(Root)!);
            if (System.IO.Directory.Exists(Root) || System.IO.File.Exists(Root) || new DirectoryInfo(Root).LinkTarget != null)
                throw new IOException("Refusing to reuse an existing test output root: " + Root);
            System.IO.Directory.CreateDirectory(Root);
        }
        CheckDirectories(Root);
        using var stream = new FileStream(Path.Combine(Root, "run.json"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, new { schema = 1, runId = Id, process = Environment.ProcessId,
            createdUtc = DateTimeOffset.UtcNow, assembly = typeof(TestOutputRun).Assembly.Location }, Json);
        Console.WriteLine("ODG_TEST_OUTPUT_RUN=" + Root);
    }

    internal TestOutputCase Case(string test, object? parameters = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(test);
        var slug = new string(test.Take(48).Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray());
        var folder = Path.Combine(Root, "case-" + slug + "-" + Guid.NewGuid().ToString("N"));
        CheckDirectories(Root);
        System.IO.Directory.CreateDirectory(folder);
        CheckDirectories(folder);
        var result = new TestOutputCase(this, folder);
        if (!_cases.TryAdd(folder, result)) throw new IOException("Test output case collision: " + folder);
        using var stream = result.Create("case.json");
        JsonSerializer.Serialize(stream, new { schema = 1, runId = Id, test, parameters,
            invocationId = Path.GetFileName(folder), createdUtc = DateTimeOffset.UtcNow }, Json);
        return result;
    }

    internal TestOutputCase Owner(string absolute)
    {
        if (!Path.IsPathFullyQualified(absolute)) throw new ArgumentException("An issued absolute output path is required.");
        var full = Path.GetFullPath(absolute);
        if (Inside(Root, full))
        {
            var relative = Path.GetRelativePath(Root, full);
            var separator = relative.IndexOf(Path.DirectorySeparatorChar);
            if (separator > 0 && _cases.TryGetValue(Path.Combine(Root, relative[..separator]), out var owner)) return owner;
        }
        throw new IOException("Path is not inside an allocated test output case: " + absolute);
    }

    internal static bool Inside(string root, string path) => path.StartsWith(root + Path.DirectorySeparatorChar,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    internal static string[] Parts(string relative)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relative);
        if (Path.IsPathRooted(relative) || relative.Contains(':')) throw new ArgumentException("Rooted paths and streams are forbidden.", nameof(relative));
        var parts = relative.Replace('\\', '/').Split('/');
        foreach (var part in parts)
        {
            if (string.IsNullOrWhiteSpace(part) || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(new[] { '<', '>', '"', '|', '?', '*' }) >= 0 || part.Any(char.IsControl))
                throw new ArgumentException("Unsafe test output path component: " + part, nameof(relative));
            var stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" or "CLOCK$" ||
                stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && (stem[3] is >= '0' and <= '9' or '¹' or '²' or '³'))
                throw new ArgumentException("Device names are forbidden.", nameof(relative));
        }
        return parts;
    }

    internal static void CheckDirectories(string path)
    {
        for (var item = new DirectoryInfo(path); item != null; item = item.Parent)
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Links and junctions are forbidden in test output paths: " + item.FullName);
    }

    private static string PhysicalDirectory(string directory)
    {
        var full = Path.GetFullPath(directory); var current = Path.GetPathRoot(full)!;
        foreach (var part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var item = new DirectoryInfo(Path.Combine(current, part));
            current = (item.Attributes & FileAttributes.ReparsePoint) == 0 ? item.FullName :
                item.ResolveLinkTarget(true)?.FullName ?? throw new IOException("Cannot resolve the OS temp directory.");
        }
        return current;
    }
}

internal sealed class TestOutputCase
{
    internal TestOutputRun Run { get; }
    internal string Root { get; }
    internal TestOutputCase(TestOutputRun run, string root) { Run = run; Root = root; }

    internal string Directory(string relative)
    {
        var current = Root; TestOutputRun.CheckDirectories(current);
        foreach (var part in TestOutputRun.Parts(relative))
        {
            current = Path.Combine(current, part);
            // Do not follow an existing directory link, including a dangling one.
            if (new DirectoryInfo(current).LinkTarget != null) throw new IOException("Output directory is a link: " + current);
            System.IO.Directory.CreateDirectory(current); TestOutputRun.CheckDirectories(current);
        }
        return current;
    }

    internal string PathFor(string relative)
    {
        var parts = TestOutputRun.Parts(relative);
        var parent = parts.Length == 1 ? Root : Directory(string.Join('/', parts[..^1]));
        TestOutputRun.CheckDirectories(parent);
        return Path.Combine(parent, parts[^1]);
    }

    internal FileStream Create(string relative)
    {
        var path = PathFor(relative);
        return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    internal FileStream CreateAbsolute(string path)
        => new(ValidateAbsolute(path), FileMode.CreateNew, FileAccess.Write, FileShare.None);

    internal string ValidateAbsolute(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Replace('\\', '/').Split('/').Any(p => p is "." or "..") ||
            !TestOutputRun.Inside(Root, Path.GetFullPath(path)))
            throw new IOException("Path escapes its test output case: " + path);
        return PathFor(Path.GetRelativePath(Root, path));
    }
}

internal static class TestOutput
{
    private static readonly Lazy<TestOutputRun> Execution = new(() => new TestOutputRun(Environment.GetEnvironmentVariable("ODG_TEST_OUTPUT_ROOT")));
    private static readonly AsyncLocal<TestOutputCase?> Active = new();
    internal static string RunRoot => Execution.Value.Root;
    internal static IDisposable Enter(string test, object? parameters = null)
    {
        var previous = Active.Value; Active.Value = Execution.Value.Case(test, parameters);
        return new Restore(() => Active.Value = previous);
    }

    internal static string Directory(string category, object? parameters = null, [CallerMemberName] string caller = "") =>
        (Active.Value ?? Execution.Value.Case(CallingTest() ?? caller, parameters ?? new { category })).Directory(category);

    internal static string File(string relative, object? parameters = null, [CallerMemberName] string caller = "") =>
        (Active.Value ?? Execution.Value.Case(CallingTest() ?? caller, parameters ?? new { relative })).PathFor(relative);

    // Mutable fixtures are always private copies, separate from published evidence.
    internal static string WorkDirectory(string category, [CallerMemberName] string caller = "") =>
        Directory("work/" + category + "-" + Guid.NewGuid().ToString("N"), caller: caller);

    internal static FileStream CreateFile(string path)
    {
        var owner = Execution.Value.Owner(path);
        if (Active.Value != null && !ReferenceEquals(owner, Active.Value)) throw new IOException("A different test owns this output path.");
        return owner.CreateAbsolute(path);
    }

    internal static void WriteAllText(string path, string text)
    {
        using var stream = CreateFile(path); using var writer = new StreamWriter(stream, new UTF8Encoding(false)); writer.Write(text);
    }
    internal static void WriteAllBytes(string path, byte[] bytes) { using var stream = CreateFile(path); stream.Write(bytes); }
    internal static void CopyFile(string source, string destination)
    { using var input = System.IO.File.OpenRead(source); using var output = CreateFile(destination); input.CopyTo(output); }
    internal static void WriteRecord(string path, string text) => WriteAllText(Path.Combine(Path.GetDirectoryName(path)!,
        Path.GetFileNameWithoutExtension(path) + "-record-" + Guid.NewGuid().ToString("N") + Path.GetExtension(path)), text);
    internal static void ProduceFile(string destination, Action<string> producer)
    {
        var owner = Execution.Value.Owner(destination);
        if (Active.Value != null && !ReferenceEquals(owner, Active.Value)) throw new IOException("A different test owns this output path.");
        destination = owner.ValidateAbsolute(destination);
        static void RefuseExisting(string path)
        {
            if (System.IO.File.Exists(path) || System.IO.Directory.Exists(path) || new FileInfo(path).LinkTarget != null)
                throw new IOException("Refusing to replace existing generated evidence: " + path);
        }
        RefuseExisting(destination);
        // Path-only APIs may serialize relative references or retain FilePath.
        // Claim the name exclusively, then pass the real destination unchanged.
        // Claims remain after failures; the same evidence name is never retried.
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(Path.GetRelativePath(owner.Root, destination).ToUpperInvariant())));
        using var claim = owner.Create(".claims/" + key + ".claim");
        claim.Write(Encoding.UTF8.GetBytes(Path.GetRelativePath(owner.Root, destination))); claim.Flush();
        owner.ValidateAbsolute(destination); RefuseExisting(destination);
        producer(destination);
        owner.ValidateAbsolute(destination);
        if (!System.IO.File.Exists(destination) || new FileInfo(destination).LinkTarget != null)
            throw new IOException("The producer did not create a regular evidence file: " + destination);
    }

    internal static object Parameters(Delegate action)
    {
        var values = new SortedDictionary<string, object?>();
        if (action.Target != null)
            foreach (var field in action.Target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.Name.Contains('<') || field.Name.Contains('$')) continue;
                var value = field.GetValue(action.Target);
                values[field.Name] = value == null || value is string || value.GetType().IsPrimitive || value is decimal ? value :
                    value.GetType().IsEnum ? value.ToString() : new { type = value.GetType().FullName };
            }
        return values;
    }

    private static string? CallingTest()
    {
        foreach (var frame in new StackTrace().GetFrames())
        {
            var method = frame.GetMethod(); if (method == null) continue;
            if (method.GetCustomAttributesData().Any(a => a.AttributeType.FullName is "Xunit.FactAttribute" or "Xunit.TheoryAttribute"))
                return method.DeclaringType?.FullName + "." + method.Name;
        }
        return null;
    }
    private sealed class Restore(Action restore) : IDisposable
    { private Action? _restore = restore; public void Dispose() => Interlocked.Exchange(ref _restore, null)?.Invoke(); }
}
