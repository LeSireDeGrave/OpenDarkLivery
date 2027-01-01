// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class GuidedInstallationCorrectionTests
{
    [Fact]
    public void A_AllActiveSimulatorsHaveTheirHistoricalGuidedRoute()
    {
        var routes = LiveryGames.Profiles.Select(profile => profile is Automobilista2Profile
            ? GuidedInstallationPolicy.Route(new Automobilista2Profile(Ams2Vehicle.Mercedes))
            : GuidedInstallationPolicy.Route(profile)).ToArray();
        Assert.Equal(6, routes.Distinct().Count());
        Assert.DoesNotContain(GuidedInstallRoute.None, routes);
        Assert.Equal(GuidedInstallRoute.None, GuidedInstallationPolicy.Route(LiveryGames.Get("iracing")));
        Assert.Equal(GuidedInstallRoute.None, GuidedInstallationPolicy.Route(LiveryGames.Get("acc")));
        Assert.Equal(GuidedInstallRoute.None, GuidedInstallationPolicy.Route(LiveryGames.Get("rf2")));
        Assert.Equal(GuidedInstallRoute.None, GuidedInstallationPolicy.Route(new Automobilista2Profile(null)));
    }

    [Fact]
    public void B_PreflightRecognizesVerifiedGuideAndDeferredVehicleChoices()
    {
        var car = Ams2Vehicle.Mercedes;
        var guide = ImagePixels.FromRgba(2, 3, new byte[24]);
        var project = new LiveryProject("ams2", car.Id, "GT3", car.Template + ".psd", 2, 3,
            Guid.NewGuid(), null, null, false, [], null, [], guide.ContentKey, null, null);
        var profile = new Automobilista2Profile(car);
        var entry = new WorkshopResources(new("guide.png", new string('A', 64), "catalogue"), guide.ContentKey,
            2, 3, null, null, null, null, true);
        Assert.Null(LiveryInstallationPreflight.FromRegisteredResources(project, profile, entry with { Prepared = false }, guide, null, null));
        var verified = LiveryInstallationPreflight.FromRegisteredResources(project, profile, entry, guide, null, null);
        Assert.True(verified?.LevelsPrepared);
        Assert.True(GuidedInstallationPolicy.HasDefiniteVariant(verified!, null));
        var ac = GuidedInstallationPolicy.ResourceTarget(project with { Game = "ac" }, new AssettoCorsaProfile());
        Assert.Equal("BODY.dds", ((AssettoCorsaProfile)ac.Profile).SelectedBody);
        var evo = GuidedInstallationPolicy.ResourceTarget(project with { Game = "acevo",
            AceEvo = new(AceEvoGarage.PorscheModel, guide.ContentKey, Guid.NewGuid(), "test") }, new AssettoCorsaEvoProfile());
        Assert.Null(evo.Project.AceEvo);
    }

    [Fact]
    public void C_LmuGuidedAndManualUseUncompressedPairWithExternalSnapshots()
    {
        var root = TestOutput.WorkDirectory("lmu-guided-correction");
        var game = Directory.CreateDirectory(Path.Combine(root, "UserData", "Liveries")).FullName;
        var store = Directory.CreateDirectory(Path.Combine(root, "ODL")).FullName;
        var regions = ImagePixels.FromRgba(4, 2, Enumerable.Range(0, 8).SelectMany(_ => new byte[] { 255, 0, 0, 255 }).ToArray());
        var p = new LiveryProject("lmu", "fixture", "", "fixture", 4, 2,
            Guid.NewGuid(), Guid.NewGuid(), null, true, [], null, [], regions.ContentKey, regions.ContentKey, null);
        Dictionary<string, byte[]> Pair(byte value) => LmuDirectDelivery.EncodePair(p,
            Enumerable.Range(0, 8).SelectMany(_ => new byte[] { value, 50, 90, 255 }).ToArray(), regions);
        var first = Pair(10);
        var second = Pair(20);
        Assert.All(first.Values, bytes => { Assert.Equal(2, bytes[2]); Assert.Equal(24, bytes[16]); });
        File.WriteAllText(Path.Combine(game, "other.tga"), "untouched");
        Assert.Null(LmuDirectDelivery.Install(game, first, store));
        var backup = Assert.IsType<string>(LmuDirectDelivery.Install(game, second, store));
        Assert.StartsWith(store, backup, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, Directory.GetFileSystemEntries(game).Length);
        Assert.Equal(backup, Assert.Single(LmuDirectDelivery.Backups(game, store)).Path);
        LmuDirectDelivery.Restore(game, store, backup);
        Assert.All(first, pair => Assert.Equal(pair.Value, File.ReadAllBytes(Path.Combine(game, pair.Key))));
        Assert.Equal("untouched", File.ReadAllText(Path.Combine(game, "other.tga")));
        Assert.Equal(3, Directory.GetFileSystemEntries(game).Length);
    }

    [Fact]
    public void D_EvoExternalReplacementRequiresExplicitChoiceAndRestoresOriginal()
    {
        var root = TestOutput.WorkDirectory("evo-guided-correction");
        var id = Guid.NewGuid();
        var saved = Directory.CreateDirectory(Path.Combine(root, "ProfileData", "fixture", "OpenData", "SavedCars")).FullName;
        File.WriteAllText(Path.Combine(saved, AceEvoGarage.PorscheModel + "_" + id.ToString("D") + AceEvoGarage.SaveExtension), "EXT_SKIN.material");
        var car = Assert.Single(AceEvoGarage.Read(root));
        Assert.True(car.CanAssociate);
        var external = Directory.CreateDirectory(Path.Combine(root, "ExternalLiveries", "previous")).FullName;
        var original = LiveryTextures.EncodePng(2, 2, Enumerable.Repeat((byte)255, 16).ToArray());
        File.WriteAllBytes(Path.Combine(external, AceEvoTextures.Color), original);
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new { car_guid = id });
        File.WriteAllBytes(Path.Combine(external, AceEvoTextures.Manifest), manifest);
        File.WriteAllText(Path.Combine(external, "previous.texture"), "cache");
        var other = Directory.CreateDirectory(Path.Combine(root, "ExternalLiveries", "other")).FullName;
        File.WriteAllText(Path.Combine(other, "keep"), "independent");
        var project = Guid.NewGuid();
        Assert.Throws<IOException>(() => AceEvoDelivery.Select(root, car, project, "Nouvelle"));
        var choice = AceEvoDelivery.Select(root, car, project, "Nouvelle", allowReplacement: true);
        Assert.True(choice.Snapshot.ReplacesExternal);
        Assert.Equal(external, choice.Snapshot.Destination);
        var files = new Dictionary<string, byte[]> { [AceEvoTextures.Color] = original };
        AceEvoTextures.AddManifest(files, id);
        var backup = Assert.IsType<string>(AceEvoDelivery.Install(root, "Nouvelle", choice.Snapshot, choice.Target(new string('A', 64)), files));
        Assert.True(File.Exists(Path.Combine(backup, "previous.texture")));
        var current = AceEvoDelivery.Inspect(root, project, "Nouvelle", id);
        Assert.False(current.ReplacesExternal);
        Assert.Contains(backup, AceEvoDelivery.BackupPaths(root, current));
        AceEvoDelivery.Restore(root, "Nouvelle", current, backup, AceEvoDelivery.InspectBackup(root, current, backup));
        Assert.Equal(manifest, File.ReadAllBytes(Path.Combine(external, AceEvoTextures.Manifest)));
        Assert.Equal("cache", File.ReadAllText(Path.Combine(external, "previous.texture")));
        Assert.Equal("independent", File.ReadAllText(Path.Combine(other, "keep")));
    }
}
