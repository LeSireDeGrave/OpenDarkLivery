// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Core;
using Xunit;
namespace OpenDarkLivery.Candidate.Tests;
public class BaselineTransfers
{
    static string Root => Environment.GetEnvironmentVariable("ODL_REPRISE_OUTPUT_BASE")!;
    [Fact]
    public void Local004NamedSkinAndRestore()
    {
        var root=Directory.CreateDirectory(Path.Combine(Root,"ac004",Guid.NewGuid().ToString("N"))).FullName;
        var car=Directory.CreateDirectory(Path.Combine(root,"content","cars","abarth500")).FullName;
        var reference=Directory.CreateDirectory(Path.Combine(car,"skins","temoin")).FullName;
        File.WriteAllBytes(Path.Combine(root,"acs.exe"),[]);
        File.WriteAllBytes(Path.Combine(car,"fixture.kn5"),[1]);
        const string body="SkinBase_DEFAULT.dds";
        var rgba=new byte[512*512*4];
        var before=LiveryDds.EncodeBc3(512,512,rgba);
        Array.Fill(rgba,(byte)255);
        var after=LiveryDds.EncodeBc3(512,512,rgba);
        File.WriteAllBytes(Path.Combine(reference,body),before);
        var original=AcGarage.Current.Root;
        try
        {
            AcGarage.Refresh(root);
            var vehicle=AcGarage.Current.Require("abarth500");
            var doc=new Document{Title="Projet source"};
            Assert.Equal(doc.Title,doc.LiveryName);
            var identity=new LiveryIdentity(1,"Équipe / Nuit 27","Alice","Atelier","27","","1",null);
            doc.Livery=new("ac",vehicle.Id,"","test",512,512,Guid.NewGuid(),null,null,false,[],null,[],"",null,null,Identity:identity);
            Assert.Equal(identity.Name,doc.LiveryName);
            Assert.Equal("Projet source",doc.Title);
            var files=new System.Collections.Generic.Dictionary<string,byte[]>{{body,before}};
            AcTexture.Complete(files,doc.LiveryName,identity);
            var add=AcDelivery.Prepare(vehicle,null,doc.LiveryName,body,files,null);
            Assert.Equal(vehicle.Skins,Path.GetDirectoryName(add.Folder));
            Assert.Null(add.Install());
            var metadata=Path.Combine(add.Folder,"ui_skin.json");
            var json=File.ReadAllText(metadata);
            using var ui=System.Text.Json.JsonDocument.Parse(json);
            Assert.Equal(identity.Name,ui.RootElement.GetProperty("skinname").GetString());
            Assert.Equal(identity.Team,ui.RootElement.GetProperty("team").GetString());
            Assert.Equal(identity.Number,ui.RootElement.GetProperty("number").GetString());
            Assert.Throws<IOException>(()=>AcDelivery.Prepare(vehicle,null,doc.LiveryName,body,files,null));
            var skin=AcGarage.Skins(vehicle).Single(s=>s.Folder==add.Folder);
            var update=AcDelivery.Prepare(vehicle,skin,"Autre nom",body,new(){{body,after}},null);
            var backup=Assert.IsType<string>(update.Install());
            Assert.Equal(json,File.ReadAllText(metadata));
            Assert.Equal(after,File.ReadAllBytes(Path.Combine(add.Folder,body)));
            LiveryDelivery.Restore(add.Folder,backup,[body]);
            Assert.Equal(before,File.ReadAllBytes(Path.Combine(add.Folder,body)));
        }
        finally { AcGarage.Refresh(original); }
    }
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
