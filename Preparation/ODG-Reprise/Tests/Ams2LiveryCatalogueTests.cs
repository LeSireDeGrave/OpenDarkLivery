// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class Ams2LiveryCatalogueTests
{
    [Fact]
    public void OrecaExcludesGen1EvenWhenBothHaveTheSameDisplayNameAndSlot()
    {
        var source = Parse(Ams2Vehicle.Oreca, """
            {"id": 440916666, "name": "Oreca 07", "class": "LMP2_Gen1",
                "liveries": [{"id": 55, "name": "Gen1 #62"}]},
            {"id": -484149203, "name": "Oreca 07", "class": "LMP2",
                "liveries": [{"id": 55, "name": "Original #04"}, {"id": 54, "name": "Red"}]}
            """)!;
        Assert.Equal(-484149203, source.VehicleId);
        Assert.Equal("LMP2", source.Category);
        Assert.Equal("oreca_07", source.Variant);
        Assert.EndsWith(Path.Combine("oreca_07", "oreca_07.xml"), source.XmlDestination);
        Assert.Equal(new[] { 54, 55 }, source.Entries.Select(row => row.Id));
        Assert.Null(source.Entries[0].Number);
        Assert.Equal("04", source.Entries[1].Number);
        Assert.Null(source.Server);
        Assert.Contains("enum-gg", source.Source);
    }

    [Fact]
    public void SameIdentityWithWrongClassOrRepeatedSlotFailsClosed()
    {
        Assert.Throws<InvalidDataException>(() => Parse(Ams2Vehicle.Oreca, """
            {"id": -484149203, "class": "LMP2_Gen1", "liveries": [{"id": 55, "name": "Gen1 #62"}]}
            """));
        Assert.Throws<InvalidDataException>(() => Parse(Ams2Vehicle.Oreca, """
            {"id": -484149203, "class": "LMP2", "liveries": [{"id": 55, "name": "One"}, {"id": 55, "name": "Two"}]}
            """));
        Assert.Null(Parse(Ams2Vehicle.Oreca, """
            {"id": 440916666, "class": "LMP2_Gen1", "liveries": [{"id": 55, "name": "Gen1 #62"}]}
            """));
    }

    [Fact]
    public void McLarenEvoAndBaseUseDifferentCatalogueRowsAndDestinations()
    {
        const string rows = """
            {"id": -310556497, "class": "GT3", "liveries": [{"id": 55, "name": "GT3 #94"}]},
            {"id": -1026941607, "class": "GT3_Gen2", "liveries": [{"id": 55, "name": "Evo #59"}]}
            """;
        var evo = Parse(Ams2Vehicle.McLaren, rows)!;
        var baseline = Parse(Ams2Vehicle.Find("mclaren_720s_gt3")!, rows)!;
        Assert.Equal("59", Assert.Single(evo.Entries).Number);
        Assert.Equal("94", Assert.Single(baseline.Entries).Number);
        Assert.NotEqual(evo.XmlDestination, baseline.XmlDestination);
    }

    [Fact]
    public void CustomizationComesFromTheActiveOverrideXml()
    {
        var temp = Directory.CreateTempSubdirectory("odl-ams2-test-");
        try
        {
            var car = Ams2Vehicle.Oreca;
            File.WriteAllText(Path.Combine(temp.FullName, car.DistributionFile), """
                <USER_OVERRIDES><LIVERY_OVERRIDE LIVERY="50" NAME="Distribution" /></USER_OVERRIDES>
                """);
            File.WriteAllText(Path.Combine(temp.FullName, car.UserFile), """
                <USER_OVERRIDES>
                  <!-- <LIVERY_OVERRIDE LIVERY="54" NAME="Example" /> -->
                  <LIVERY_OVERRIDE LIVERY="55" NAME="PX"><TEXTURE NAME="BODY" PATH="px.dds" /></LIVERY_OVERRIDE>
                </USER_OVERRIDES>
                """);
            var custom = Assert.Single(Ams2Overrides.ReadCustomSlots(temp.FullName, car));
            Assert.Equal(55, custom.Key);
            Assert.Equal("PX", custom.Value);
        }
        finally { temp.Delete(recursive: true); }
    }

    private static Ams2LiveryCatalogue.Catalogue? Parse(Ams2Vehicle car, string rows) =>
        Ams2LiveryCatalogue.Parse(Path.GetFullPath("fixture-ams2"), car,
            new(1, new("123", "1.2.3.4"), DateTimeOffset.UtcNow, null,
                Encoding.UTF8.GetBytes("""{"result":"ok","response":{"list":[""" + rows + "]}}")));
}
