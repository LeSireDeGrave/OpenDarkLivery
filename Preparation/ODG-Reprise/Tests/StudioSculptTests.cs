// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class StudioSculptTests
{
    [Fact]
    public void BrushPreservesMeasuredFacesAndUvsAtSharedSeams()
    {
        var a = Vector3.Zero;
        var b = Vector3.UnitX;
        var c = Vector3.UnitY;
        var d = Vector3.One - Vector3.UnitZ;
        var e = new Vector3(2, 0, 0);
        var first = new AutoMeshPart("Mesuré",0,[a,b,c],[Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ],
            [Vector2.Zero,new(.5f,0),new(0,.5f)],[0,1,2]);
        var second = new AutoMeshPart("Estimé",0,[b,e,d],[Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ],
            [new(.5f,0),Vector2.UnitX,new(.5f,.5f)],[0,1,2]);
        var proof = new Dictionary<string,AutoMeshSurfaceInfo>
        {
            [first.Name] = new(AutoMeshEvidence.ObservedUv,AutoMeshVehiclePart.Door,AutoMeshMaterialFamily.BodyPaint,1,"Observation",true,false),
            [second.Name] = AutoMeshWirePanels.EstimateEvidence("Filaire")
        };
        var model = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh([first,second],provenance:proof));
        var original = model.GeometryForQualification(0,0,0).ToArray();
        var draught = model.Sculpt([new([new(1,d)],StudioSculptTool.Raise,1.1f,.45f)],CancellationToken.None);
        Assert.NotNull(draught);
        var result = StudioModel.ReadAdaptation(draught.Bytes).GeometryForQualification(0,0,0).ToArray();
        Assert.Equal(original[0],result[0]);
        Assert.Equal(original[1].A,result[1].A);
        Assert.True(result[1].C.Z > original[1].C.Z);
        Assert.Equal(original.Select(t => (t.Ua,t.Ub,t.Uc)),result.Select(t => (t.Ua,t.Ub,t.Uc)));
        Assert.Null(model.Sculpt([new([new(0,a)],StudioSculptTool.Lower,.2f,.5f)],CancellationToken.None));
    }
}
