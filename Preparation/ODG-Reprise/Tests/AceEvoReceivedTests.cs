// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AceEvoReceivedTests : IDisposable
{
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory("odl-evo-import-");
    public void Dispose() => work.Delete(true);
    private static readonly byte[] Png = LiveryTextures.EncodePng(1,1,[61,72,83,255]);
    private static readonly Guid Sender = Guid.NewGuid();
    private const string Model = "ks_abarth_695_biposto";
    private static AceEvoGarage.SavedCar Local(Guid id) =>
        new(Model, id, "pilote", DateTime.UtcNow, "", AceEvoGarage.Compatibility.Conditional);

    private string Zip(params (string Name, byte[] Data)[] entries)
    {
        var path = Path.Combine(work.FullName, Guid.NewGuid() + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, data) in entries)
        {
            using var file = zip.CreateEntry(name).Open();
            file.Write(data);
        }
        return path;
    }

    private static byte[] Manifest(string path) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        car_guid = Sender, livery_linker = new { a = "44", b = "93" },
        materials = new[] { new { batch_name = "EXT_SKIN",
            @base = new { base_color_replacement_texture_path = path }, red = new { roughness = .6 } } }
    });

    private static AceEvoReceivedLivery Read(string path) =>
        AceEvoReceivedLivery.TryRead(path, ReceivedLiveryFiles.Read(path))!;

    [Fact]
    public void PackKeepsTexturesAndMaterialDataButUsesOnlyTheLocalSavedCar()
    {
        var zip = Zip(("ExternalLiveries/Blue/external_livery.json", Manifest("paint.png")),
            ("ExternalLiveries/Blue/paint.png", Png), ("ExternalLiveries/Blue/livery_thumbnail.png", Png),
            ($"SavedCars/{Model}_{Sender:D}{AceEvoGarage.SaveExtension}", [1]));
        var pack = Read(zip);
        var item = Assert.Single(pack.Choices);
        Assert.Equal(Model, item.Model);
        var car = Local(Guid.NewGuid());
        var output = item.Prepare(car);
        Assert.Equal(3, output.Count);
        Assert.Equal(Png,output[AceEvoTextures.Color]);
        Assert.Equal(Png,output[AceEvoTextures.Thumbnail]);
        using var json = JsonDocument.Parse(output[AceEvoTextures.Manifest]);
        Assert.Equal(car.Id, json.RootElement.GetProperty("car_guid").GetGuid());
        Assert.False(json.RootElement.TryGetProperty("livery_linker", out _));
        var skin = json.RootElement.GetProperty("materials")[0];
        Assert.Equal(.6, skin.GetProperty("red").GetProperty("roughness").GetDouble());
        Assert.Equal(AceEvoTextures.Color,skin.GetProperty("base").GetProperty("base_color_replacement_texture_path").GetString());
        Assert.Throws<InvalidDataException>(() => item.Prepare(car with { Model = "ks_porsche_992_gt3_cup" }));
        Assert.Throws<InvalidDataException>(() => item.Prepare(car with { Status = AceEvoGarage.Compatibility.Incompatible }));
        Assert.Single(work.GetFiles());
        File.AppendAllText(zip,"changed");
        Assert.Throws<IOException>(() => pack.Verify(Path.Combine(work.FullName,"target")));
    }

    [Fact]
    public void PaintUsesBlackMaskUnlessAnAuthoredMaskOrMaterialZoneIsPresent()
    {
        var car = Local(Guid.NewGuid());
        var body = LiveryTextures.EncodePng(2,1,[1,2,3,255,4,5,6,255]);
        var output = new System.Collections.Generic.Dictionary<string,byte[]> { [AceEvoTextures.Color] = body };
        AceEvoTextures.AddManifest(output, car.Id);
        var mask = Path.Combine(work.FullName, AceEvoTextures.Detail);
        File.WriteAllBytes(mask, output[AceEvoTextures.Detail]);
        Assert.Equal(new byte[] {0,0,0,255,0,0,0,255}, LiveryTextures.ReadPng(mask).CopyRgba());
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(output[AceEvoTextures.Manifest])!;
        var skin = manifest["materials"]![0]!;
        Assert.Equal(AceEvoTextures.Detail,skin["splat_map_replacement_texture_path"]!.GetValue<string>());
        skin["splat_map_replacement_texture_path"] = "";
        var item = Assert.Single(Read(Zip((AceEvoTextures.Color,body),
            (AceEvoTextures.Manifest,JsonSerializer.SerializeToUtf8Bytes(manifest)))).Choices);
        var prepared = item.Prepare(car);
        Assert.Equal(output[AceEvoTextures.Detail],prepared[AceEvoTextures.Detail]);
        Assert.Equal(body,prepared[AceEvoTextures.Color]);
        using var json = JsonDocument.Parse(prepared[AceEvoTextures.Manifest]);
        Assert.Equal(AceEvoTextures.Detail,json.RootElement.GetProperty("materials")[0]
            .GetProperty("splat_map_replacement_texture_path").GetString());
        Assert.Equal("",item.Materials![0]!["splat_map_replacement_texture_path"]!.GetValue<string>());
        var native = Assert.Single(Read(Zip((AceEvoTextures.Color,body),(AceEvoTextures.Detail,body),
            (AceEvoTextures.Manifest,output[AceEvoTextures.Manifest]))).Choices);
        Assert.Equal(body,native.Prepare(car)[AceEvoTextures.Detail]);
        var custom = Assert.Single(Read(Zip((AceEvoTextures.Color,body),
            (AceEvoTextures.Manifest,Manifest(AceEvoTextures.Color)))).Choices);
        Assert.False(custom.Prepare(car).ContainsKey(AceEvoTextures.Detail));
    }

    [Fact]
    public void EvolvesLegacyTrackingWithoutOfferingTheMarkerAsAnEvoManifest()
    {
        var id = Guid.NewGuid();
        var project = Guid.NewGuid();
        const string title = "Blue";
        var expected = new AceEvoDelivery.Owner(project, id);
        var path = AceEvoDelivery.Destination(work.FullName, project, title);
        Directory.CreateDirectory(path);
        File.WriteAllBytes(Path.Combine(path,AceEvoTextures.Manifest), JsonSerializer.SerializeToUtf8Bytes(new { car_guid = id }));
        var old = Path.Combine(path,AceEvoDelivery.LegacyOwnerFile);
        var marker = Path.Combine(path,AceEvoDelivery.OwnerFile);
        File.WriteAllBytes(old,JsonSerializer.SerializeToUtf8Bytes(expected));
        AceEvoDelivery.Snapshot Read() => AceEvoDelivery.Inspect(work.FullName, project, title, id);
        Assert.NotNull(Read().Files);
        File.Move(old,marker);
        Assert.Equal(AceEvoTextures.Manifest,Path.GetFileName(Assert.Single(Directory.GetFiles(path,"*.json"))));
        Assert.Equal(expected,Read().Owner);
        Assert.NotEqual(path,AceEvoDelivery.Inspect(work.FullName,project,title,Guid.NewGuid()).Destination);
        File.Copy(marker,old);
        Assert.Throws<IOException>(() => Read());
    }

    [Fact]
    public void DeniesConflictsAndUntrustedPaths()
    {
        Assert.Throws<InvalidDataException>(() => Read(Zip(("Abarth_695_Biposto/Porsche_992_GT3_Cup/EXT_Skin_C.png",Png))));
        Assert.Throws<InvalidDataException>(() => Read(Zip(("external_livery.json",Manifest("../other.png")),("other.png",Png))));
        Assert.Throws<InvalidDataException>(() => Read(Zip(("external_livery.json",Manifest("missing.png")))));
        Assert.Throws<InvalidDataException>(() => Read(Zip(("EXT_Skin_C.png",Png),("unrelated.png",Png))));
        Assert.Throws<InvalidDataException>(() => Read(Zip(("EXT_Skin_C.png",Png),("EXT_skin_C.PNG",Png))));
        Assert.Throws<InvalidDataException>(() => Read(Zip(("EXT_Skin_C.png",Png),("install.exe",[1]))));
        Assert.Throws<InvalidDataException>(() => Read(Zip(("EXT_Skin_C.png",Png),("livery.json","{}"u8.ToArray()))));
    }

    [Fact]
    public void KeepsDistinctCarAndPackIdentitiesAcrossRevisions()
    {
        var zip = Zip(("A/EXT_Skin_C.png",Png), ("B/EXT_Skin_C.png",Png));
        var options = Read(zip).Choices;
        Assert.Equal(2,options.Count);
        var car = Local(Guid.NewGuid());
        Assert.Null(options[0].ResolveModel([car]));
        Assert.NotEqual(options[0].Project(car.Id),options[1].Project(car.Id));
        Assert.NotEqual(options[0].Project(car.Id),options[0].Project(Guid.NewGuid()));
        var revision = Zip(("A/EXT_Skin_C.png",LiveryTextures.EncodePng(1,1,[0,0,0,255])));
        Assert.Equal(options[0].Project(car.Id),Read(revision).Choices[0].Project(car.Id));
        var body = Path.Combine(work.FullName,AceEvoTextures.Color);
        File.WriteAllBytes(body,Png);
        var direct = Read(body);
        Assert.Throws<IOException>(() => direct.Verify(work.FullName));
        var files = direct.Choices[0].Prepare(car);
        Assert.Equal(Png,files[AceEvoTextures.Color]);
        Assert.True(files.ContainsKey(AceEvoTextures.Manifest));
    }
}
