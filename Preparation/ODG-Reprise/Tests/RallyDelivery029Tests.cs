using System;
using System.Collections.Generic;
using System.IO;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class RallyDelivery029Tests
{
    [Fact]
    public void UpdatesOneOwnedPackageAndRestoresOptionalMapsWithoutTouchingAnotherLivery()
    {
        var root = TestOutput.WorkDirectory("rally-delivery");
        var previous = Directory.CreateDirectory(Path.Combine(root, "Ancienne-recette")).FullName;
        var sibling = Path.Combine(previous, "livery.json");
        File.WriteAllText(sibling, "ancienne livrée");
        var project = Guid.NewGuid();
        const string vehicle = "Peugeot306IIMaxi";
        var empty = RallyDelivery.Inspect(root, project, vehicle);
        Assert.Null(empty.Files);
        var first = Paint(1);
        first.Add("body_livery_roughness.dds", [9]);
        Assert.Null(RallyDelivery.Install(root, empty, first));
        var installed = RallyDelivery.Inspect(root, project, vehicle);
        var variant = RallyDelivery.Inspect(root, project, vehicle, "Pilote 2");
        Assert.NotEqual(installed.Path, variant.Path);
        Assert.Null(RallyDelivery.Install(root, variant, Paint(3)));
        Assert.Throws<IOException>(() => RallyDelivery.Inspect(root, project, "LanciaStratosHF"));
        var second = Paint(2);
        var receipt = Assert.IsType<string>(RallyDelivery.Install(root, installed, second));
        LiveryDelivery.VerifyExport(installed.Path, second);
        Assert.False(File.Exists(Path.Combine(installed.Path, "body_livery_roughness.dds")));
        Assert.Throws<IOException>(() => RallyDelivery.Install(root, installed, first));
        RallyDelivery.Restore(installed, receipt);
        LiveryDelivery.VerifyExport(installed.Path, first);
        Assert.Equal("ancienne livrée", File.ReadAllText(sibling));
        LiveryDelivery.VerifyExport(variant.Path, Paint(3));
        Assert.Equal(3, Directory.GetDirectories(root).Length);

        static Dictionary<string, byte[]> Paint(byte value) => new()
        {
            ["body_livery_albedo.dds"] = [value], ["livery.json"] = [value],
            ["icon.png"] = [value], [RallyMaterialFiles.WindowAlbedo] = [0]
        };
    }
}
