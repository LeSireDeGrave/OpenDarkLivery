using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AceEvoQualificationTests
{
    [Fact]
    public void GarageWindowsAndPorscheTemplate()
    {
        var recipe = Environment.GetEnvironmentVariable("ODL_ACEVO_019");
        if (recipe == null) return;
        var root = Assert.IsType<string>(AceEvoGarage.DetectRoot());
        var garage = AceEvoGarage.Read(root);
        var cars = garage.Where(item => item.Model == AceEvoGarage.PorscheModel).ToArray();
        Assert.NotEmpty(cars);
        var vehicle = Assert.IsType<WorkshopVehicle>(AceEvoGarage.Vehicle(AceEvoGarage.PorscheModel));
        Assert.True(AceEvoGarage.MatchesTemplate(vehicle.Id,
            Path.Combine(recipe, "Templates", "Porsche_992_GT3_Cup", "EXT_Skin.psd")));
        using var file = File.OpenRead(Path.Combine(recipe, "run-20261126-182050", "Porsche-Recette-27.odl"));
        var target = OdlArchive.Read(file).Document.Livery!.AceEvo!;
        foreach (var car in cars)
        {
            Assert.EndsWith($"_{car.Id:D}.carfinalstatewithconsumable", car.Path);
            Assert.Equal(car.CanAssociate ? car : null,
                AceEvoGarage.Find(root, target with { CarGuid = car.Id, Profile = car.Profile }));
            Console.WriteLine($"{car.Model} {car.Id:D} known incompatible: {car.KnownIncompatible}");
        }
        if (Environment.GetEnvironmentVariable("ODL_030_INVENTORY") is { } inventory)
            File.WriteAllText(inventory, JsonSerializer.Serialize(new
            {
                buildSteam = "25170311",
                inventory = garage.Select(car => new { car.Model, car.Id, car.Profile, car.Path, status = car.Status.ToString(), sha256 = Hash(car.Path) })
            }, new JsonSerializerOptions { WriteIndented = true }));
    }

    [Fact]
    public void ExistingV4PackageNativePngAndIsolatedTransaction()
    {
        var recipe = Environment.GetEnvironmentVariable("ODL_ACEVO_019");
        if (recipe == null) return;
        var run = Path.Combine(recipe, "run-20261126-182050");
        var sample = Path.Combine(recipe, "Kunos-sample");
        var root = Path.Combine(Environment.GetEnvironmentVariable("ODL_REPRISE_OUTPUT_BASE")!, "isolated-ACE-" + Guid.NewGuid().ToString("N"));
        var carDirectory = Path.Combine(root, "ProfileData", "qualification", "OpenData", "SavedCars");
        Directory.CreateDirectory(carDirectory);
        var original = Assert.Single(Directory.GetFiles(sample, "*.carfinalstatewithconsumable"));
        var carPath = Path.Combine(carDirectory, Path.GetFileName(original));
        File.Copy(original, carPath);
        var carHash = Hash(carPath);
        using var input = File.OpenRead(Path.Combine(run, "Porsche-Recette-27.odl"));
        var loaded = OdlArchive.Read(input);
        Assert.Equal(4, loaded.SchemaVersion);
        var document = loaded.Document;
        var project = document.Livery!;
        var target = project.AceEvo!;
        var car = Assert.Single(AceEvoGarage.Read(root));
        Assert.Equal(car.Id, target.CarGuid);
        Assert.Equal(car, AceEvoGarage.Find(root, target));
        Assert.Equal((4096, 4096), (project.Width, project.Height));

        using var zip = ZipFile.OpenRead(Path.Combine(run, "Porsche-Recette-27.zip"));
        var exported = Assert.Single(Directory.GetDirectories(run, "Porsche-Recette-27-*"));
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            Assert.Equal("ExternalLiveries/Porsche-Recette-27/" + entry.Name, entry.FullName);
            using var source = entry.Open();
            using var bytes = new MemoryStream();
            source.CopyTo(bytes);
            var data = bytes.ToArray();
            Assert.Equal(File.ReadAllBytes(Path.Combine(exported, entry.Name)), data);
            files.Add(entry.Name, data);
        }
        Assert.Equal(new[] { AceEvoTextures.Color, AceEvoTextures.Detail, AceEvoTextures.Manifest }, files.Keys.Order(StringComparer.Ordinal));
        var color = LiveryTextures.ReadPng(Path.Combine(exported, AceEvoTextures.Color));
        var detail = Assert.Single(AceEvoTextures.ReadOptional(exported, project));
        Assert.Equal(AceEvoTextures.Detail, detail.Key);
        Assert.Equal((4096, 4096), (color.Width, color.Height));
        var paint = color.CopyRgba();
        Assert.True(Enumerable.Range(0, paint.Length / 4).All(i => paint[i * 4 + 3] == 255));
        Assert.False(paint.AsSpan(0, paint.Length / 2).SequenceEqual(paint.AsSpan(paint.Length / 2)));
        var reencoded = AceEvoTextures.Encode(project, paint, new Dictionary<string, byte[]> { [detail.Key] = detail.Value });
        Assert.Equal(files[AceEvoTextures.Color], reencoded[AceEvoTextures.Color]);
        Assert.Equal(files[AceEvoTextures.Manifest], reencoded[AceEvoTextures.Manifest]);
        var newZip = Path.Combine(root, "Porsche-Recette-27-verifie.zip");
        LiveryDelivery.ExportZip(newZip, "ExternalLiveries/Porsche-Recette-27", reencoded);
        using (var generated = ZipFile.OpenRead(newZip))
            Assert.Equal(zip.Entries.Select(entry => entry.FullName).Order(), generated.Entries.Select(entry => entry.FullName).Order());
        var options = AceEvoTextures.ReadOptional(sample, project);
        options.Add(AceEvoTextures.Thumbnail, File.ReadAllBytes(Path.Combine(recipe, "community-thumbnail.png")));
        var extended = AceEvoTextures.Encode(project, paint, options);
        Assert.Equal(9, extended.Count);
        using var json = JsonDocument.Parse(extended[AceEvoTextures.Manifest]);
        Assert.Equal(car.Id, json.RootElement.GetProperty("car_guid").GetGuid());
        var materials = json.RootElement.GetProperty("materials");
        var body = materials[0];
        Assert.Equal("EXT_SKIN", body.GetProperty("batch_name").GetString());
        Assert.Equal(AceEvoTextures.Detail, body.GetProperty("splat_map_replacement_texture_path").GetString());
        var properties = body.GetProperty("base");
        Assert.Equal("EXT_Skin_R.png", properties.GetProperty("roughness_replacement_texture_path").GetString());
        Assert.Equal("EXT_Skin_M.png", properties.GetProperty("metalness_replacement_texture_path").GetString());
        Assert.Equal("EXT_Skin_CC.png", properties.GetProperty("clearcoat_replacement_texture_path").GetString());
        Assert.Equal("EXT_Skin_CR.png", properties.GetProperty("clearcoat_roughness_replacement_texture_path").GetString());
        Assert.Equal("EXT_BANNER", materials[1].GetProperty("batch_name").GetString());

        var other = Path.Combine(root, "ExternalLiveries", "separate-fixture");
        Directory.CreateDirectory(other);
        var otherCache = Path.Combine(other, "EXT_Skin_C.texture");
        File.WriteAllText(otherCache, "independent");
        var initial = Inspect();
        Assert.Null(AceEvoDelivery.Install(root, document.Title, initial, target, files));
        Assert.All(files, pair => Assert.Equal(pair.Value, File.ReadAllBytes(Path.Combine(initial.Destination, pair.Key))));
        var cache = Path.Combine(initial.Destination, "EXT_Skin_C.texturemips");
        File.WriteAllText(cache, "previous cache");
        var manifest = Path.Combine(initial.Destination, AceEvoTextures.Manifest);
        var installed = JsonNode.Parse(File.ReadAllBytes(manifest))!.AsObject();
        installed["livery_linker"] = JsonNode.Parse("""{"a":"1","b":"2"}""");
        File.WriteAllText(manifest, installed.ToJsonString());
        var previous = Inspect();
        Assert.Throws<IOException>(() => AceEvoDelivery.Install(root, document.Title, initial, target, extended));
        var backup = Assert.IsType<string>(AceEvoDelivery.Install(root, document.Title, previous, target, extended));
        Assert.False(File.Exists(cache));
        Assert.Equal("previous cache", File.ReadAllText(Path.Combine(backup, Path.GetFileName(cache))));
        using var updated = JsonDocument.Parse(File.ReadAllBytes(manifest));
        Assert.Equal("2", updated.RootElement.GetProperty("livery_linker").GetProperty("b").GetString());
        var current = Inspect();
        var priorReceipt = AceEvoDelivery.InspectBackup(root, current, backup);
        var newerBackup = AceEvoDelivery.Restore(root, document.Title, current, backup, priorReceipt);
        Assert.Equal(previous.Files!.OrderBy(pair => pair.Key), Inspect().Files!.OrderBy(pair => pair.Key));
        Assert.Equal(current.Files!.OrderBy(pair => pair.Key),
            AceEvoDelivery.InspectBackup(root, previous, newerBackup).OrderBy(pair => pair.Key));
        Assert.Equal(carHash, Hash(carPath));
        Assert.Equal("independent", File.ReadAllText(otherCache));
        Console.WriteLine(root);

        AceEvoDelivery.Snapshot Inspect() => AceEvoDelivery.Inspect(root, document.OdlId, document.Title, car.Id);
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}

[Collection("Avalonia controls")]
public sealed class AceEvoPackageRenderTests(LiveryRecipeTestSession runtime) : IClassFixture<LiveryRecipeTestSession>
{
    [Fact]
    public async Task ExistingAtlasMatchesCurrentPreflightAtSameCoordinates()
    {
        var run = Environment.GetEnvironmentVariable("ODL_ACEVO_PACKAGE_RUN");
        if (run == null) return;
        var exported = Assert.Single(Directory.GetDirectories(run, "Porsche-Recette-27-*"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            using var input = File.OpenRead(Path.Combine(run, "Porsche-Recette-27.odl"));
            var document = OdlArchive.Read(input).Document;
            var prepare = typeof(MainWindow).GetMethod("PrepareLiveryPaint", BindingFlags.Instance | BindingFlags.NonPublic)!;
            object?[] arguments = [document, document.Livery, LiveryGames.Get("acevo"), null, null, null];
            Assert.Empty(Assert.IsType<List<string>>(prepare.Invoke(fixture.Window, arguments)));
            var pixels = Assert.IsType<byte[]>(arguments[4]);
            var archived = LiveryTextures.ReadPng(Path.Combine(exported, AceEvoTextures.Color)).CopyRgba();
            Assert.Equal(archived.Length, pixels.Length);
            Assert.True(archived.AsSpan().SequenceEqual(pixels), "Current preflight and packaged atlas differ.");
            return true;
        }, timeout.Token);
    }
}
