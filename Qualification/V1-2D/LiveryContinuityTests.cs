using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class LiveryContinuityTests
{

    [Fact]
    public void DocumentedIracingTeamNamingAndRallyDdsRequirementsAreChecked()
    {
        var profile = new IRacingProfile();
        var project = new LiveryProject("iracing", "car", "GT", "UV", 1024, 1024, Guid.NewGuid(), null, null,
            true, [], null, [], new string('a', 64), null, null, CustomerId: 456, IRacing: new(true, true, true));
        var errors = new System.Collections.Generic.List<string>();
        profile.Check(project, null, null, errors);
        Assert.Empty(errors);
        var paint = new byte[1024 * 1024 * 4];
        var tga = profile.Encode(project, paint, null)["car_num_team_456.tga"];
        Assert.Equal(32, tga[16]);
        Assert.Equal(10, tga[2]);
        profile.Check(project with { Height = 1000 }, null, null, errors);
        Assert.Single(errors);

        var folder = Path.GetDirectoryName(OdlPersistenceTests.Output("body_livery_roughness.dds"))!;
        var file = Path.Combine(folder, "body_livery_roughness.dds");
        var header = new byte[128];
        "DDS "u8.CopyTo(header);
        "ATI1"u8.CopyTo(header.AsSpan(84));
        void Set(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(at), value);
        Set(4, 124); Set(12, 4096); Set(16, 4096); Set(28, 1); Set(76, 32); Set(80, 4);
        using (var stream = File.Create(file)) { stream.Write(header); stream.SetLength(128 + 1024L * 1024 * 8); }
        Assert.Single(RallyMaterialFiles.Read(folder));
        using (var stream = File.OpenWrite(file)) stream.SetLength(129);
        Assert.Throws<IOException>(() => RallyMaterialFiles.Read(folder));
    }

}
