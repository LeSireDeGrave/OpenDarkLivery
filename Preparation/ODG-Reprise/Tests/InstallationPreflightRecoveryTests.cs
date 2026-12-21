// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class InstallationPreflightRecoveryTests
{
    [Fact]
    public void A_OfficialMercedesTemplateRestoresMissingProofAndTechnicalResources()
    {
        var profile = new LeMansUltimateProfile();
        var vehicle = WorkshopCatalog.Resolve("lmu", "LMGT3", "mercedes-amg-lmgt3");
        var root = Assert.IsType<string>(WorkshopCatalog.InstalledRoot(profile));
        var path = Path.Combine(root, "Support", "LiveryTemplates", "Template_GT3_MercedesAMG_2025.psd");
        var native = NativeWorkshopPsd.Prepare(vehicle, path);
        Assert.True(native.TemplatePrepared);
        var guide = LiveryTextures.ReadWorkshopGuide(native.Guide, false);
        var legacy = LiveryTextures.ReadPng(Assert.IsType<string>(native.LegacyProtection));
        var project = new LiveryProject("lmu", vehicle.Id, vehicle.Category, Path.GetFileName(path), 4096, 4096,
            Guid.NewGuid(), null, Guid.NewGuid(), false, [], null, [], guide.ContentKey, null, legacy.ContentKey,
            BaseColor: "#D00000");
        var reference = Assert.IsType<ResourceReference>(ResourceRecovery.Official(project, profile, vehicle, path, null));
        var recovered = ResourceRecovery.Resolve(project, profile, reference, guide, null, legacy);
        Assert.Equal(ResourceRecoveryState.Recoverable, recovered.State);
        Assert.True(recovered.Project.LevelsPrepared);
        Assert.Equal(reference.OfficialHash, recovered.Project.OfficialTemplateHash);
        Assert.Equal(reference.Levels, recovered.Project.Levels);
        Assert.NotNull(recovered.Regions);
        Assert.NotEqual(legacy.ContentKey, recovered.Protection!.ContentKey);
        Assert.Equal(project.BaseColor, recovered.Project.BaseColor);
        Assert.Equal(project.GuideHash, recovered.Project.GuideHash);
        Assert.Same(guide, recovered.Guide);
    }

    [Fact]
    public void B_SameResolutionDifferentUvDoesNotEstablishProof()
    {
        var guide = ImagePixels.FromRgba(2, 2, Enumerable.Repeat((byte)255, 16).ToArray());
        var wrong = ImagePixels.FromRgba(2, 2, new byte[16]);
        var p = new LiveryProject("lmu", "fixture", "", "fixture", 2, 2,
            Guid.NewGuid(), null, null, false, [], null, [], wrong.ContentKey, null, null);
        var result = ResourceRecovery.Resolve(p, new LeMansUltimateProfile(),
            new(guide, null, null, null, new string('A', 64)), wrong, null, null);
        Assert.Equal(ResourceRecoveryState.Incompatible, result.State);
        Assert.Same(p, result.Project);
        Assert.False(result.Project.LevelsPrepared);
    }

    [Fact]
    public void C_ProfileAndTransferWriteTheSameUncompressedPair()
    {
        var profile = new LeMansUltimateProfile();
        var region = ImagePixels.FromRgba(4, 2, Enumerable.Range(0, 8).SelectMany(_ => new byte[] { 255, 0, 0, 255 }).ToArray());
        var p = new LiveryProject("lmu", "fixture", "", "fixture", 4, 2, Guid.NewGuid(), Guid.NewGuid(), null,
            true, [], null, [], region.ContentKey, region.ContentKey, null);
        var folder = TestOutput.WorkDirectory("lmu-preflight-recovery");
        var game = Directory.CreateDirectory(Path.Combine(folder, "UserData", "Liveries")).FullName;
        var store = Directory.CreateDirectory(Path.Combine(folder, "backup")).FullName;
        File.WriteAllText(Path.Combine(game, "other.tga"), "keep");
        var first = profile.Encode(p, region.CopyRgba(), region);
        var next = profile.Encode(p with { LmuShowroomFormat = true }, region.CopyRgba(), region);
        foreach (var pair in new[] { first, next })
        {
            Assert.Equal(2, pair.Count);
            Assert.All(pair.Values, data =>
            {
                Assert.Equal(2, data[2]);
                Assert.Equal(4, data[12]);
                Assert.Equal(2, data[14]);
                Assert.Equal(0x20, data[17] & 0x20);
            });
            Assert.Equal(24, pair[LeMansUltimateProfile.Region][16]);
        }
        Assert.Equal(24, first[LeMansUltimateProfile.Body][16]);
        Assert.Equal(32, next[LeMansUltimateProfile.Body][16]);
        Assert.Null(LmuDirectDelivery.Install(game, first, store));
        var backup = Assert.IsType<string>(LmuDirectDelivery.Install(game, next, store));
        Assert.All(next, pair => Assert.Equal(pair.Value, File.ReadAllBytes(Path.Combine(game, pair.Key))));
        LmuDirectDelivery.Restore(game, store, backup);
        Assert.All(first, pair => Assert.Equal(pair.Value, File.ReadAllBytes(Path.Combine(game, pair.Key))));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(game, "other.tga")));
        Assert.Equal(3, Directory.GetFileSystemEntries(game).Length);
    }
}
