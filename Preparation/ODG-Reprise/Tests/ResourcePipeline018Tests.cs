// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class ResourcePipeline018Tests
{
    private static string Source => Environment.GetEnvironmentVariable("ODL_BODY_FIXTURES")
        ?? throw new InvalidOperationException("Indiquez le dossier des deux PSD officiels Reiza.");
    private static LiveryProject Project(WorkshopVehicle v, ImagePixels guide, Guid layer) =>
        new(v.Game,v.Id,v.Category,v.Template!,guide.Width,guide.Height,layer,null,null,true,[],null,[],
            guide.ContentKey,null,null,OfficialTemplateHash:Ams2Vehicle.Find(v.Id)?.OfficialPsdHash);

    [Fact]
    public void A_NativeAms2TemplatesCatalogAndDestination()
    {
        var catalog = new WorkshopCatalog(TestOutput.WorkDirectory("native-body-index"));
        foreach (var id in new[]{"mercedes-amg-gt3-evo","porsche-963"})
        {
            var car = Assert.IsType<Ams2Vehicle>(Ams2Vehicle.Find(id));
            var v = WorkshopCatalog.Resolve("ams2","",id);
            var path = Path.Combine(Source,car.Template+".psd");
            var original = WorkshopAsset.Read(path,"Reiza");
            Assert.Equal(car.OfficialPsdHash,original.Sha256);
            Assert.Equal((4096,6144),UvLibrary.Dimensions(path));
            var derived = NativeWorkshopPsd.Prepare(v,path);
            Assert.True(derived.TemplatePrepared);
            var guide = LiveryTextures.ReadWorkshopGuide(derived.Guide,true);
            Assert.Equal((4096,6144),(guide.Width,guide.Height));
            catalog.Save(v,new(WorkshopAsset.Read(derived.Guide,"UV"),guide.ContentKey,guide.Width,guide.Height,
                null,null,derived.Protection==null?null:WorkshopAsset.Read(derived.Protection,"Reiza"),null,true,original));
            Assert.Equal(original,catalog.Find(v)!.Template);
            var p=Project(v,guide,Guid.NewGuid());
            var profile=LiveryGames.Get(p);
            var issues=new List<string>();
            profile.Check(p,null,null,issues);
            Assert.Empty(issues);
            Assert.Equal((4096,4096),profile.OutputSize(p));
            Assert.Equal("4096 × 6144 px", MainWindow.WorkshopDimensions(p));
            var body = profile.Encode(p, new byte[4096 * 4096 * 4], null)["body.dds"];
            Assert.Equal("DDS "u8.ToArray(), body[..4]);
            Assert.Equal(4096, BitConverter.ToInt32(body, 12));
            Assert.Equal(4096, BitConverter.ToInt32(body, 16));
            Assert.True(BitConverter.ToInt32(body, 28) > 1);
            Assert.Contains("body.dds",profile.TextureNames(p));
            var root=Assert.IsType<string>(profile.DetectRoot());
            var build = Ams2SlotCatalog.CheckInstallation(root,car).Build;
            Assert.NotEmpty(build);
            var known = Ams2SlotCatalog.Read(root,car);
            var saved = Ams2GameLiveries.Read(root,car);
            var rows = Ams2GameLiveries.VerifiedRows(root,car);
            Assert.All(known, slot => Assert.Contains(rows, row => row.Id == slot.Id));
            Assert.All(saved, row => Assert.Contains(row, rows));
            Assert.Equal(known.Select(slot => slot.Id).Union(saved.Select(row => row.Id)).Order(), rows.Select(row => row.Id));
            Assert.Equal(rows, Ams2GameLiveries.VerifiedRows(root,car,new Ams2SlotObservation(car.Id,build+"0",0),
                new Ams2SlotObservation("other",build,0)));
            Ams2SlotCatalog.VerifyBodySpec(Path.Combine(Automobilista2Profile.OverrideDirectory(root,car),car.DistributionFile),car);
            Assert.Throws<IOException>(()=>profile.Destination(root,p));
        }
    }

    [Fact]
    public void B_EvoRejectsAms2Source()
    {
        var v=WorkshopCatalog.Resolve("acevo","","mercedes-amg-gt2-2023");
        var path=Path.Combine(Source,Ams2Vehicle.Mercedes.Template+".psd");
        Assert.NotNull(WorkshopCatalog.KnownTemplateConflict(v,path));
        Assert.Throws<InvalidDataException>(()=>NativeWorkshopPsd.Prepare(v,path));
    }

    [Fact]
    public void C_RallyAndLmuKeepTheirDeliveryProfiles()
    {
        Assert.Equal(6,LiveryGames.Profiles.Select(p=>p.Id).Distinct().Count());
        var sample=ImagePixels.FromRgba(2,2,Enumerable.Repeat((byte)255,16).ToArray());
        var rally=LiveryGames.Get("acr");
        var p=Project(WorkshopCatalog.Resolve("acr","","AlfaRomeoGTA1300"),sample,Guid.NewGuid());
        Assert.Equal(GuidedInstallRoute.Rally,GuidedInstallationPolicy.Route(rally));
        Assert.Equal((4096,4096),rally.OutputSize(p));
        Assert.Contains("body_livery_albedo.dds",rally.TextureNames(p));
        var dds = rally.Encode(p,new byte[4096*4096*4],null)["body_livery_albedo.dds"];
        Assert.Equal("DDS "u8.ToArray(),dds[..4]);
        Assert.Equal(4096,BitConverter.ToInt32(dds,12));
        Assert.Equal(4096,BitConverter.ToInt32(dds,16));
        var lmu=LiveryGames.Get("lmu");
        Assert.Equal(GuidedInstallRoute.Lmu,GuidedInstallationPolicy.Route(lmu));
        var pair=lmu.Encode(p with {Game="lmu"},sample.CopyRgba(),sample);
        Assert.Equal(LeMansUltimateProfile.Pair.Order(),pair.Keys.Order());
        Assert.All(pair.Values,b=>Assert.Equal(2,b[2]));
    }

    [Fact]
    public void D_OdlRoundTripKeepsBodyResourceAndCapabilities()
    {
        var v=WorkshopCatalog.Resolve("ams2","","porsche-963");
        var path=Path.Combine(Source,v.Template+".psd");
        var guide=LiveryTextures.ReadWorkshopGuide(NativeWorkshopPsd.Prepare(v,path).Guide,true).Compact();
        var doc=new Document();
        doc.ActiveLayer.Shapes.Add(new ImageShape(guide,new Point(guide.WidthMm/2,guide.HeightMm/2)){IsLocked=true});
        doc.ActiveLayer.IsLocked=true;
        doc.Livery=Project(v,guide,doc.ActiveLayer.Id);
        var reopened=OdlPersistenceTests.Decode(OdlPersistenceTests.Encode(doc)).Document;
        Assert.Equal(doc.Livery.GuideHash,reopened.Livery!.GuideHash);
        Assert.Equal(doc.Livery.OfficialTemplateHash,reopened.Livery.OfficialTemplateHash);
        Assert.Equal((4096,6144),(reopened.Livery.Width,reopened.Livery.Height));
        Assert.Equal(guide.ContentKey,Assert.IsType<ImageShape>(Assert.Single(reopened.ActiveLayer.Shapes)).Pixels.ContentKey);
        Assert.True(LiveryGames.Get(reopened.Livery).CanExport);
    }
}
