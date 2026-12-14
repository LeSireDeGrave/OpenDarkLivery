// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class RallyReceivedTests : IDisposable
{
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory("odl-rally-recue-");
    public void Dispose() => work.Delete(true);

    private string Archive(params (string Name, byte[] Bytes)[] items)
    {
        var path = Path.Combine(work.FullName, Guid.NewGuid() + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, bytes) in items)
        {
            using var output = zip.CreateEntry(name).Open();
            output.Write(bytes);
        }
        return path;
    }

    private static RallyReceivedLivery Read(string path) =>
        RallyReceivedLivery.TryRead(path, ReceivedLiveryFiles.Read(path))!;

    [Fact]
    public void SeparatesCarsAndFillsOnlyMissingResources()
    {
        var body = LiveryDds.EncodeTransparentBc3(4096,4096);
        var path = Archive(("Peugeot306IIMaxiKitCar/A/body_livery_albedo.dds",body),
            ("LanciaDeltaS4/B/body_livery_albedo.dds",body),
            ("LanciaDeltaS4/B/livery.json","{\"UseStickers\":false}"u8.ToArray()));
        var pack = Read(path);
        var a = pack.Choices.Single(c => c.Vehicle == "Peugeot306IIMaxi");
        var b = pack.Choices.Single(c => c.Vehicle == "LanciaDeltaS4GroupB");
        Assert.NotEqual(a.Id(a.Vehicle!), b.Id(b.Vehicle!));
        Assert.Throws<InvalidDataException>(() => pack.Prepare(a,b.Vehicle!));
        var files = pack.Prepare(a,a.Vehicle!);
        Assert.Same(a.Files[RallyReceivedLivery.Body], files[RallyReceivedLivery.Body]);
        Assert.Contains(RallyMaterialFiles.WindowAlbedo,files.Keys);
        Assert.Equal(48, LiveryTextures.ReadPng(files["icon.png"]).Width);
        Assert.Same(b.Files["livery.json"],pack.Prepare(b,b.Vehicle!)["livery.json"]);
        Assert.Single(work.GetFiles());
    }

    [Fact]
    public void RejectsMixedVehiclesOverlappingTexturesAndUnknownResources()
    {
        Assert.Throws<InvalidDataException>(() => Read(Archive(("LanciaDeltaS4/Peugeot306IIMaxi/body_livery_albedo.dds",[1]))));
        Assert.Throws<InvalidDataException>(() => Read(Archive((RallyReceivedLivery.Body,[1]),("body_livery_albedo.png",[2]))));
        Assert.Throws<InvalidDataException>(() => Read(Archive((RallyReceivedLivery.Body,[1]),("override.xml",[2]))));
        Assert.Throws<InvalidDataException>(() => Read(Archive((RallyReceivedLivery.Body,[1]),("../icon.png",[2]))));
    }

    [Fact]
    public void AnonymousBodyNeedsVehicleAndCannotReplaceItsSource()
    {
        var path = Path.Combine(work.FullName,RallyReceivedLivery.Body);
        File.WriteAllBytes(path,LiveryDds.EncodeTransparentBc3(4096,4096));
        var pack = Read(path);
        var choice = Assert.Single(pack.Choices);
        Assert.Null(choice.Vehicle);
        Assert.Throws<InvalidDataException>(() => pack.Prepare(choice,""));
        Assert.Throws<IOException>(() => pack.Verify(work.FullName));
        File.AppendAllText(path,"x");
        Assert.Throws<IOException>(() => pack.Verify(Path.Combine(work.FullName,"other")));
    }
}
