// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class LmuIsolatedTransferTests
{
    [Fact]
    public void TransferPreflightLeavesTheInstallationAndMissingFilesUntouched()
    {
        var target = TestOutput.WorkDirectory("lmu-transfer");
        var existing = Path.Combine(target, "customskin.tga");
        var optional = Path.Combine(target, "customskin_region.tga");
        File.WriteAllBytes(existing, [1, 2, 3]);
        var project = new LiveryProject("lmu", "porsche-911-rsr-19", "GTE", "template", 32, 32,
            Guid.NewGuid(), null, null, true, [], null, [], new string('A', 64), null, null);
        LiveryGuideTransfer.VerifyIsolated(project, new LeMansUltimateProfile(), null, target, Guid.NewGuid(), "LMU",
            new Dictionary<string, byte[]> { ["customskin.tga"] = [7, 8, 9], ["customskin_region.tga"] = [4, 5, 6] });
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(existing));
        Assert.False(File.Exists(optional));
        Assert.Single(Directory.GetFiles(target));
    }
}
