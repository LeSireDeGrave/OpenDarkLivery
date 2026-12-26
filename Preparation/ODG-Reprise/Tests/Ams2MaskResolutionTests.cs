// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class Ams2MaskResolutionTests
{
    [Theory]
    [InlineData("mercedes_amg_gt3_evo")]
    [InlineData("mclaren_720s_gt3_evo")]
    [InlineData("generic_body_profile")]
    public void NativeBodyFormatAndDimensionsAreResolvedWithoutVehicleNameExceptions(string id)
    {
        var directory = TestOutput.WorkDirectory("bc3-profile");
        var car = new Ams2Vehicle(id, id, id, "Template", BodyWidth: 8, BodyHeight: 8,
            GuideWidth: 8, GuideHeight: 12);
        new XElement("USER_OVERRIDES", new XElement("LIVERY_OVERRIDE", new XAttribute("LIVERY", 54),
            new XElement("TEXTURE", new XAttribute("NAME", "BODY"), new XAttribute("PATH", "native.dds"))))
            .Save(Path.Combine(directory, car.DistributionFile));
        var path = Path.Combine(directory, "native.dds");
        foreach (var height in new[] { 8, 12 })
        {
            var bytes = LiveryDds.EncodeBc3(8, height, new byte[8 * height * 4]);
            File.WriteAllBytes(path, bytes);
            Assert.True(Ams2Overrides.UsesBc3(directory, 54, car));
            Assert.Equal(bytes, Ams2Overrides.ReadBodySource(directory, 54, car).Bytes);
            Assert.Throws<InvalidDataException>(() => Ams2Overrides.RefuseBc1OverBc3(directory, 54, car));
        }
        File.WriteAllBytes(path, LiveryDds.EncodeBc3(4, 4, new byte[64]));
        Assert.Throws<InvalidDataException>(() => Ams2Overrides.ReadBodySource(directory, 54, car));
        File.WriteAllBytes(path, LiveryDds.EncodeBc1(8, 8, new byte[256]));
        Assert.False(Ams2Overrides.UsesBc3(directory, 54, car));
    }

    [Fact]
    public void ConfirmedCoverageWorksWithoutBasePaintAndHonoursProtectionAndGuideIdentity()
    {
        var document = new Document();
        var guide = Add("Guide", [0, 255, 0, 255]);
        var coverage = Add("Coverage", [0, 255, 255, 255]);
        var protection = Add("Protection", [0, 0, 255, 0]);
        var project = new LiveryProject("ams2", "any-car", "class", "template", 2, 2,
            guide.Layer.Id, null, protection.Layer.Id, true, [], null, [], guide.Pixels.ContentKey,
            null, protection.Pixels.ContentKey)
        { UvCoverage = new(coverage.Layer.Id, guide.Pixels.ContentKey, coverage.Pixels.ContentKey) };
        document.Livery = project;
        Assert.Null(project.Paint);
        var mask = Assert.IsType<ImagePixels>(BasePaint.Bc3Mask(document, project));
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, mask.CopyRgba().Where((_, i) => i % 4 == 3));
        Assert.Null(BasePaint.Bc3Mask(document, project with { UvCoverage = project.UvCoverage with { GuideHash = new string('A', 64) } }));
        protection.Layer.IsLocked = false;
        Assert.Throws<InvalidDataException>(() => BasePaint.Bc3Mask(document, project));

        (Layer Layer, ImagePixels Pixels) Add(string name, byte[] alpha)
        {
            var rgba = new byte[16];
            for (int i = 0; i < 4; i++) rgba[i * 4 + 3] = alpha[i];
            var pixels = ImagePixels.FromRgba(2, 2, rgba);
            var layer = new Layer(name) { IsLocked = true, IsVisible = false };
            var page = document.PageBounds;
            var image = new ImageShape(pixels, new(page.CenterX, page.CenterY)) { IsLocked = true };
            image.Resize(page.Width, page.Height);
            layer.AddShape(image);
            document.AddLayer(layer);
            return (layer, pixels);
        }
    }
}
