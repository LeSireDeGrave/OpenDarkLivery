// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class Ams2ReceivedTests : IDisposable
{
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory("odl-recue-");
    public void Dispose() => work.Delete(true);

    private string Zip(params (string Name, byte[] Bytes, int Attributes)[] entries)
    {
        var path = Path.Combine(work.FullName, Guid.NewGuid() + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, data, attributes) in entries)
        {
            var entry = zip.CreateEntry(name);
            entry.ExternalAttributes = attributes;
            using var stream = entry.Open();
            stream.Write(data);
        }
        return path;
    }

    [Theory]
    [InlineData("../bad.dds")]
    [InlineData("a\\..\\bad.dds")]
    [InlineData("/bad.dds")]
    [InlineData("C:/bad.dds")]
    [InlineData("\\\\server\\share\\bad.dds")]
    [InlineData("a:stream.dds")]
    [InlineData("nul.dds")]
    [InlineData("LPT1.dds")]
    [InlineData("z./bad.dds")]
    [InlineData("pack.zip")]
    [InlineData("readme.exe")]
    [InlineData("go.cmd")]
    [InlineData("file.lnk")]
    public void RejectsUnsafeInventoryBeforeReadingPayload(string name)
    {
        var path = Zip(("body.dds", [0], 0), (name, [0], 0));
        Assert.Throws<InvalidDataException>(() => Ams2ReceivedLivery.Open(path));
        Assert.Single(work.GetFiles());
    }

    [Fact]
    public void RejectsLinksCollisionsAndTruncation()
    {
        foreach (var path in new[] {
            Zip(("body.dds", [0], unchecked((int)0xA0000000))),
            Zip(("link.dds", [0], 0x400)),
            Zip(("e\u0301.dds", [0], 0), ("É.DDS", [1], 0)),
            Zip(("body.dds", "MZ"u8.ToArray(), 0)) })
            Assert.Throws<InvalidDataException>(() => Ams2ReceivedLivery.Open(path));
        var truncated = Zip(("x.dds", [1,2,3], 0));
        using (var file = File.OpenWrite(truncated)) file.SetLength(file.Length - 1);
        Assert.Throws<InvalidDataException>(() => Ams2ReceivedLivery.Open(truncated));
    }

    [Fact]
    public void RejectsDtdAndEscapingReferences()
    {
        var xml = Path.Combine(work.FullName, "oreca_07_g1.xml");
        File.WriteAllText(xml, "<!DOCTYPE x [<!ENTITY z SYSTEM 'file:///missing'>]><USER_OVERRIDES>&z;</USER_OVERRIDES>");
        Assert.Throws<XmlException>(() => Ams2ReceivedLivery.Open(xml));
        File.WriteAllText(xml, Config("../file.dds"));
        Assert.Throws<InvalidDataException>(() => Ams2ReceivedLivery.Open(xml));
    }

    private static string Config(string path) =>
        $"<USER_OVERRIDES><LIVERY_OVERRIDE LIVERY=\"999\" NAME=\"Essai\"><TEXTURE NAME=\"BODY\" PATH=\"{path}\"/></LIVERY_OVERRIDE></USER_OVERRIDES>";

    [Fact]
    public void VariantComesFromConfigNeverFromSlotAndSourcesRemainIndependent()
    {
        var body = LiveryDds.EncodeBc1(4096,4096,new byte[4096 * 4096 * 4]);
        var file = Path.Combine(work.FullName,"body.dds");
        File.WriteAllBytes(file, body);
        var raw = Ams2ReceivedLivery.Open(file).Choices.Single();
        Assert.False(raw.Identified);
        Assert.Contains(Ams2Vehicle.Oreca, raw.Vehicles);
        Assert.Contains(Ams2Vehicle.OrecaGen1, raw.Vehicles);
        var xml = Path.Combine(work.FullName,"oreca_07_g1.xml");
        File.WriteAllText(xml,Config("body.dds"));
        var pack = Ams2ReceivedLivery.Open(xml);
        var choice = pack.Choices.Single();
        Assert.True(choice.Identified);
        Assert.Equal(Ams2Vehicle.OrecaGen1, choice.Vehicles.Single());
        var selected = pack.Select(choice, Ams2Vehicle.OrecaGen1);
        Assert.True(selected.Item.Body.AsSpan().SequenceEqual(body));
        Assert.Throws<InvalidDataException>(() => pack.Select(choice, Ams2Vehicle.Oreca));
        Assert.Throws<InvalidDataException>(() => selected.CheckSource(work.FullName, 53));
        selected.CheckSource(Path.Combine(work.FullName,"game"), 53);
        File.AppendAllText(file, "x");
        Assert.Throws<InvalidDataException>(() => selected.CheckSource(Path.Combine(work.FullName,"game"), 53));
        Assert.Throws<InvalidDataException>(() => Ams2ReceivedLivery.Open(file));
        var conflict = Zip(("mclaren_720s_gt3_evo/oreca_07_g1.xml", Encoding.UTF8.GetBytes(Config("body.dds")),0),
            ("mclaren_720s_gt3_evo/body.dds",body,0));
        Assert.Throws<InvalidDataException>(() => Ams2ReceivedLivery.Open(conflict));
    }
}
