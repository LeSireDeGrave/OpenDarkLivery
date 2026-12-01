// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AutoMeshCalibrationTests
{
    [Fact]
    public void TriangulatesReferencePointsAndKeepsOfficialDimensions()
    {
        var points = new[] { ("sommet-pavillon", new Vector3(0,1.27f,-.2f)),
            ("pavillon-avant",new Vector3(0,1.24f,.27f)), ("pavillon-arriere",new Vector3(0,1.25f,-.64f)) };
        var cameras = new[] { new Vector3(3,2,4), new Vector3(-3,2,1), new Vector3(1,2,-4) };
        var views = cameras.Select((camera,i) => Camera(camera,i.ToString())).ToArray();
        var profile = AutoMesh.Porsche;
        var input = new AutoMeshReferences(1,AutoMesh.PorscheGuideHash,views);
        var result = AutoMeshCalibration.Fit(input,AutoMesh.PorscheGuideHash,profile);
        Assert.Equal(AutoMeshFidelity.ReferenceRefined,result.Profile.Fidelity);
        Assert.Equal(profile.Length,result.Profile.Length);
        Assert.Equal(profile.FrontWidth,result.Profile.FrontWidth);
        Assert.Equal(profile.Wheelbase,result.Profile.Wheelbase);
        Assert.InRange(result.Profile.RoofHeight,1.269f,1.271f);
        Assert.InRange(result.Profile.FrontRoof,.269f,.271f);
        Assert.InRange(result.Profile.RearRoof,-.641f,-.639f);
        Assert.InRange(result.LargestPixelError,0,.001);
        Assert.Throws<InvalidDataException>(() => AutoMeshCalibration.Fit(input,"autre atlas",profile));
        Assert.Throws<InvalidDataException>(() => AutoMeshCalibration.Fit(input with { Views = [views[0],views[0]] },
            AutoMesh.PorscheGuideHash,profile));

        AutoMeshView Camera(Vector3 origin,string name)
        {
            var target=new Vector3(0,.70f,0);
            var forward=Vector3.Normalize(target-origin);
            var right=Vector3.Normalize(Vector3.Cross(forward,Vector3.UnitY));
            var up=Vector3.Cross(right,forward);
            return new(name,new(origin.X,origin.Y,origin.Z),new(target.X,target.Y,target.Z),1100,640,420,
                points.Select(p =>
                {
                    var d=p.Item2-origin;
                    var depth=Vector3.Dot(d,forward);
                    return new AutoMeshObservation(p.Item1,640+1100*Vector3.Dot(d,right)/depth,420-1100*Vector3.Dot(d,up)/depth);
                }).ToArray());
        }
    }
}
