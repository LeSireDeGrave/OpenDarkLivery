// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Services;
using Xunit;
using static OpenDarkLivery.Candidate.Services.LeMansUltimateProfile;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class LmuReceivedTests
{
    [Fact]
    public void ShowroomRequiresAnExactModelAndAnIntactSource()
    {
        var cars = LmuReceivedLivery.Catalog();
        Assert.Equal(35,cars.Length);
        Assert.Equal(34,cars.Select(c => c.Car.Template).Distinct().Count());
        var temp = Directory.CreateTempSubdirectory("odl-lmu-input-");
        try
        {
            var root = temp.FullName;
            var folder = Directory.CreateDirectory(Path.Combine(root,"Template_LMP2_Oreca07")).FullName;
            var color = Path.Combine(folder,Body);
            var map = Path.Combine(folder,Region);
            LmuReceivedLivery Open(string path) => LmuReceivedLivery.TryRead(path, ReceivedLiveryFiles.Read(path))!;
            File.WriteAllBytes(map,[1]);
            Assert.Throws<InvalidDataException>(() => Open(map));
            File.WriteAllBytes(color,LiveryTextures.Tga(1,1,[1,2,3,255],false,true));
            var package = Open(map);
            var choice = Assert.Single(package.Choices);
            Assert.Equal(2,choice.Targets.Length);
            Assert.NotNull(choice.Map);
            Assert.Throws<InvalidDataException>(() => choice.Prepare(choice.Targets.First(),root));
            Assert.Throws<InvalidDataException>(() => choice.Prepare(cars.First(c => c.Car.IsPorscheRsr),root));
            Assert.Throws<IOException>(() => package.Verify(folder));
            File.AppendAllText(color,"changed");
            Assert.Throws<IOException>(() => package.Verify(root));
            var zip = Path.Combine(root,"porsche-911-rsr-19.zip");
            LiveryDelivery.ExportZip(zip,"Template_LMP2_Oreca07",new System.Collections.Generic.Dictionary<string,byte[]> { [Body] = [1] });
            Assert.Throws<InvalidDataException>(() => Open(zip));
        }
        finally { temp.Delete(true); }
    }
}
