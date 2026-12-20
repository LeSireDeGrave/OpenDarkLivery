using System.Text.Json;
using System.Text.RegularExpressions;
using OpenDarkLivery.Core;

namespace OpenDarkLivery.Tests;

public class BootstrapBoundaryTests
{
    [Fact]
    public void ProductHasNoSourceRepositoryOrManufacturingDependency()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "OpenDarkLivery.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        var forbidden = new Regex(@"\b(OpenDarkGrave|OpenDarkVector|LaserParameters|LaserOperation|GRBL|GCode|MachineWorkspaceBounds|SerialPort)\b", RegexOptions.IgnoreCase);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories)
                     .Where(p => !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !p.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
        {
            var source = Regex.Replace(File.ReadAllText(file), @"/\*[\s\S]*?\*/|//[^\r\n]*", "");
            Assert.False(forbidden.IsMatch(source), file);
        }
        foreach (var assembly in new[] { typeof(LiveryDocument).Assembly, typeof(OpenDarkLivery.App.Views.MainWindow).Assembly })
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), r => forbidden.IsMatch(r.Name!));
        var deps = Path.Combine(AppContext.BaseDirectory, "OpenDarkLivery.App.deps.json");
        using var json = JsonDocument.Parse(File.ReadAllText(deps));
        Assert.DoesNotContain(json.RootElement.GetProperty("libraries").EnumerateObject(), p => forbidden.IsMatch(p.Name));
    }
}
