// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class LmuDirectDeliveryTests
{
    [Fact]
    public void ReplacesOnlyTwoFilesAndRollsBackWhenSecondWriteFails()
    {
        var path = TestOutput.WorkDirectory("lmu-direct");
        var first = Path.Combine(path, "customskin.tga");
        var second = Path.Combine(path, "customskin_region.tga");
        var witness = Path.Combine(path, "other.tga");
        File.WriteAllBytes(first, [1,2,3]);
        File.WriteAllBytes(second, [4,5,6]);
        File.WriteAllBytes(witness, [7,8,9]);
        byte[] Color(byte value) => LiveryTextures.Tga(4, 2,
            Enumerable.Range(0, 8).SelectMany(_ => new byte[] {value, 50, 90, 255}).ToArray(),
            rle:false, alpha:false, topOrigin:true);
        Dictionary<string,byte[]> Package(byte x) => new() {
            ["customskin.tga"] = Color(x), ["customskin_region.tga"] = Color(0)
        };
        LmuDirectDelivery.Commit(path,Package(20));
        var old = File.ReadAllBytes(first);
        var regions = File.ReadAllBytes(second);
        Assert.Equal(2,old[2]); Assert.Equal(24,old[16]);
        LmuDirectDelivery.Commit(path,Package(30));
        var current = File.ReadAllBytes(first);
        Assert.False(old.SequenceEqual(current));
        Assert.Throws<IOException>(() => LmuDirectDelivery.Commit(path,Package(40), i => {
            if(i==1)throw new IOException("Échec simulé");
        }));
        Assert.Equal(current,File.ReadAllBytes(first));
        Assert.Equal(regions,File.ReadAllBytes(second));
        using (var locked = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => LmuDirectDelivery.Commit(path,Package(50)));
        Assert.Equal(current,File.ReadAllBytes(first));
        Assert.Equal(regions,File.ReadAllBytes(second));
        Assert.Equal(new byte[]{7,8,9},File.ReadAllBytes(witness));
        Assert.Equal(3,Directory.GetFileSystemEntries(path).Length);
    }
}
