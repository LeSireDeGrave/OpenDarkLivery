// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Services;
using Xunit;
namespace OpenDarkLivery.Candidate.Tests;
public class BaselineTransfers
{
    static string Root => Environment.GetEnvironmentVariable("ODL_REPRISE_OUTPUT_BASE")!;
    [Fact]
    public void AcIsolated()
    {
        var root=Path.Combine(Root,"ac");
        var car=Directory.CreateDirectory(Path.Combine(root,"content","cars","abarth500")).FullName;
        var folder=Directory.CreateDirectory(Path.Combine(car,"skins","temoin")).FullName;
        File.WriteAllBytes(Path.Combine(root,"acs.exe"),[]);
        File.WriteAllBytes(Path.Combine(car,"fixture.kn5"),[1]);
        const string name="SkinBase_DEFAULT.dds";
        var before=File.ReadAllBytes(Environment.GetEnvironmentVariable("AC_BEFORE")!);
        var after=File.ReadAllBytes(Environment.GetEnvironmentVariable("AC_AFTER")!);
        Assert.NotEqual(before,after);
        var dest=Path.Combine(folder,name);File.WriteAllBytes(dest,before);
        AcGarage.Refresh(root);
        var vehicle=AcGarage.Current.Require("abarth500");
        var plan=AcDelivery.Prepare(vehicle,Assert.Single(AcGarage.Skins(vehicle)),"test",name,new(){{name,after}},null);
        Assert.Equal(folder,plan.Folder);
        var backup=Assert.IsType<string>(plan.Install());
        Assert.Equal(after,File.ReadAllBytes(dest));
        LiveryDelivery.Restore(folder,backup,[name]);
        Assert.Equal(before,File.ReadAllBytes(dest));
    }
    [Fact]
    public void PmrIsolated()
    {
        var folder=Directory.CreateDirectory(Path.Combine(Root,"pmr")).FullName;
        var current=Environment.GetEnvironmentVariable("PMR_CURRENT")!;
        var name=Path.GetFileName(current);
        var before=File.ReadAllBytes(Environment.GetEnvironmentVariable("PMR_BEFORE")!);
        var after=File.ReadAllBytes(current);
        var dest=Path.Combine(folder,name);File.WriteAllBytes(dest,before);
        Assert.NotEqual(before,after);
        var backup=LiveryDelivery.Install(folder,new System.Collections.Generic.Dictionary<string,byte[]>{{name,after}},LiveryDelivery.Inspect(folder,[name]));
        Assert.Equal(after,File.ReadAllBytes(dest));
        Assert.Equal(PmrLivery.Porsche,Assert.Single(PmrLivery.Open(dest)!.Skins).Vehicle);
        LiveryDelivery.Restore(folder,backup,[name]);
        Assert.Equal(before,File.ReadAllBytes(dest));
    }
}
