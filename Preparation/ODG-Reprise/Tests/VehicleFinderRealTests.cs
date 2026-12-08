// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class VehicleFinderRealTests
{
    [Fact]
    public async Task DownloadsLicensedCompetitionGlbAndReusesAdaptedAtlasOffline()
    {
        var root = Environment.GetEnvironmentVariable("ODL_VEHICLE_FINDER_REAL_OUTPUT");
        var sources = Environment.GetEnvironmentVariable("ODL_DENSE_BENCHMARK_ASSETS");
        if (root == null || sources == null) return;
        var folder = Directory.CreateDirectory(Path.Combine(root,"gt-"+Guid.NewGuid().ToString("N")[..8])).FullName;
        var remote = Assert.Single(VehicleModelFinder.Search("GT compétition"));
        var cache = Path.Combine(folder,"cache");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var blocked = new HttpClient(new NoNetwork());
        var savedSource = Environment.GetEnvironmentVariable("ODL_VEHICLE_FINDER_LICENSED_GLB");
        if (savedSource != null)
        {
            Directory.CreateDirectory(cache);
            File.Copy(savedSource, Path.Combine(cache, remote.Sha256 + ".glb"));
        }
        var received = await VehicleModelDownload.GetAsync(remote.DownloadUrl,remote.Sha256,remote.Credit,timeout.Token,cache,
            savedSource == null ? null : blocked);
        Assert.Equal(remote.Sha256,received.Sha256);
        var source = StudioModel.Read(received.Path);
        var guidePath = Environment.GetEnvironmentVariable("ODL_VEHICLE_FINDER_REFERENCE_GLB")
            ?? Path.Combine(sources,"gt-race-car-reference.glb");
        var guide = StudioModel.Read(guidePath);
        var guideMaterial = Assert.Single(Enumerable.Range(0,guide.Materials.Count),i => guide.Material(i).Name == "AutoMesh benchmark paint");
        var match = VehicleUvReferenceMatch.Apply(source,guide,0,guideMaterial,timeout.Token);
        Assert.InRange(match.MatchedSourceFaces,(int)(match.ReferenceFaces*.98),match.ReferenceFaces);
        Assert.True(match.UvSet > source.UvSets.Max());
        var body = match.SourceMaterials.MaxBy(x => x.Value).Key;
        Assert.False(source.Mesh(0,body).HasActiveUvs);
        var adaptedPath = Path.Combine(folder,"gt-race-car-uv-match.glb");
        File.WriteAllBytes(adaptedPath,match.Glb);
        var adapted = StudioModel.Read(adaptedPath);
        var mesh = adapted.Mesh(match.UvSet,body);
        Assert.True(mesh.HasActiveUvs);
        Assert.True(source.GeometryForQualification(0,body,0).Select(t => (t.A,t.B,t.C)).ToHashSet()
            .SetEquals(adapted.GeometryForQualification(match.UvSet,body,0).Select(t => (t.A,t.B,t.C))));
        var binding = new LiveryModel(Path.GetFileName(adaptedPath),mesh.Sha256,true,match.UvSet,body);
        var document = MainWindow.BuildStudioModelDocument(mesh,binding,1024,1024);
        document.Title = "GT Race Car · Model Finder 008";
        document.PortableModel = adapted.Package();
        var prepared = WorkshopAsset.Read(adaptedPath,received.Source+" · Atlas de référence CC BY 4.0");
        var catalog = new WorkshopCatalog(folder);
        catalog.SaveModel(document.Livery!,prepared);
        var reopened = Assert.IsType<WorkshopAsset>(new WorkshopCatalog(folder).FindModel(document.Livery!));
        Assert.Equal(prepared,reopened);
        Assert.Contains("CC BY 4.0",reopened.Source);
        var cached = await VehicleModelDownload.GetAsync(remote.DownloadUrl,remote.Sha256,remote.Credit,timeout.Token,cache,blocked);
        Assert.Equal(received,cached);
        using (var file = File.Create(Path.Combine(folder,"gt-model-finder-008.odl")))
            OdlArchive.Write(file,OdlGraphMapper.Capture(document));
        File.WriteAllBytes(Path.Combine(folder,"preuve-model-finder.json"),JsonSerializer.SerializeToUtf8Bytes(new
        {
            Catalogue = remote.Name, remote.DownloadUrl, received.Sha256, received.Source, match.UvSet, match.MatchedSourceFaces,
            match.ReferenceFaces, match.Ambiguous, match.SourceMaterials, ReutilisationHorsConnexion = true, Adapted = prepared
        },new JsonSerializerOptions { WriteIndented = true }));
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            throw new InvalidOperationException("La recette hors connexion a tenté de joindre le réseau.");
    }
}
