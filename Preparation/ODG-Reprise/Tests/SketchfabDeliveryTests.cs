// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class SketchfabDeliveryTests
{
    [Fact]
    public async Task PrivateDeliveryFallsBackToArchiveAndRetainsLicensedOfflineAsset()
    {
        var part = new AutoMeshPart("Carrosserie",0,[Vector3.Zero,Vector3.UnitX,Vector3.UnitY],
            [Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ],[Vector2.Zero,Vector2.UnitX,Vector2.UnitY],[0,1,2]);
        var raw = StudioModel.WriteAutoMesh([part]);
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer,ZipArchiveMode.Create,leaveOpen:true))
        using (var file = zip.CreateEntry("scene.glb").Open()) file.Write(raw);
        var directory = Directory.CreateTempSubdirectory("odl-finder-tests-");
        try
        {
            using var http = new HttpClient(new Fixture(buffer.ToArray()));
            var licence = "https://creativecommons.org/licenses/by/4.0/";
            var listed = new SketchfabModel("testvehicle","Race Car","credit", "https://sketchfab.com/3d-models/testvehicle","CC BY",licence);
            var delivered = await SketchfabModelFinder.Download(listed,"fixture-oauth",CancellationToken.None,http,directory.FullName);
            var local = Assert.Single(SketchfabModelFinder.Saved(directory.FullName));
            Assert.Equal(licence,local.LicenceUrl);
            var restored = SketchfabModelFinder.Restore(local,directory.FullName);
            Assert.NotNull(restored);
            Assert.Equal(delivered.Sha256,restored.Sha256);
            Assert.Contains("credit",restored.Source);
            Assert.True(StudioModel.Read(restored.Path).Mesh(0,0).HasActiveUvs);
            File.AppendAllText(restored.Path,"bad");
            Assert.Null(SketchfabModelFinder.Restore(local,directory.FullName));
            File.WriteAllText(Path.Combine(directory.FullName,"testvehicle.json"),"{partial");
            Assert.Empty(SketchfabModelFinder.Saved(directory.FullName));
            Assert.Null(SketchfabModelFinder.Restore(local,directory.FullName));
        }
        finally { directory.Delete(recursive:true); }
    }

    private sealed class Fixture(byte[] archive) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/download",StringComparison.Ordinal))
                Assert.Equal("fixture-oauth",request.Headers.Authorization?.Parameter);
            else Assert.Null(request.Headers.Authorization);
            return Task.FromResult(path switch
            {
                "/v3/models/testvehicle" => Json("""
                    {"uid":"testvehicle","name":"Race Car","user":{"username":"credit"},"isDownloadable":true,
                    "license":{"label":"CC BY","url":"https://creativecommons.org/licenses/by/4.0/"}}
                    """),
                "/v3/models/testvehicle/download" => Json("""
                    {"glb":{"url":"https://media.sketchfab.com/expired.glb"},"gltf":{"url":"https://media.sketchfab.com/asset.zip"}}
                    """),
                "/expired.glb" => new(HttpStatusCode.Forbidden),
                "/asset.zip" => new(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) },
                _ => throw new InvalidOperationException(path)
            });
        }

        private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK) { Content = new StringContent(content) };
    }
}
