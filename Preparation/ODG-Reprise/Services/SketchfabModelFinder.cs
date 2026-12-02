// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record SketchfabModel(string Id, string Name, string Author, string Source, string Licence, string? LicenceUrl)
{
    public override string ToString() => $"{Name} · {Author} · {Licence}";
    internal string Credit => $"{Name} par {Author} · fourni par Sketchfab · {Licence} · {LicenceUrl} · {Source}";
}
internal sealed record SketchfabResults(SketchfabModel[] Models, Uri? Next);
internal sealed record CachedSketchfabModel(SketchfabModel Model, string Sha256);

internal static class SketchfabModelFinder
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });
    private static readonly Uri Api = new("https://api.sketchfab.com/v3/");
    private static string Cache => Path.Combine(CandidatePaths.DataDirectory, "vehicle-downloads", "sketchfab");

    internal static async Task<SketchfabResults> Search(string query, Uri? next, CancellationToken token, bool vehicles = false)
    {
        var category = vehicles ? "&categories=cars-vehicles" : "";
        var uri = next ?? new(Api, "search?type=models&downloadable=true&q=" + Uri.EscapeDataString(query) + category + "&source=OpenDarkLivery");
        var page = await ApiGet(uri, null, token);
        var records = (page["results"] as JsonArray ?? []).Select(Parse).OfType<SketchfabModel>().ToArray();
        return new(records, Uri.TryCreate(Value(page["next"]), UriKind.Absolute, out var link) && ApiUri(link) ? link : null);
    }

    internal static async Task<string> Authenticate(string accessToken, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(accessToken)) throw new InvalidDataException("Le jeton OAuth Sketchfab est requis.");
        var me = await ApiGet(new(Api, "me"), accessToken, token);
        return Value(me["username"]) ?? throw new InvalidDataException("Le compte Sketchfab n’a pas pu être identifié.");
    }

    internal static IEnumerable<SketchfabModel> Saved(string? directory = null)
    {
        var cache = directory ?? Cache;
        if (!Directory.Exists(cache)) yield break;
        foreach (var file in Directory.EnumerateFiles(cache, "*.json"))
        {
            var item = Receipt(file);
            if (item?.Model is { } model && SafeId(model.Id) && ValidDigest(item.Sha256)
                && File.Exists(ModelPath(cache,item.Sha256))) yield return model;
        }
    }

    internal static WorkshopAsset? Restore(SketchfabModel model, string? directory = null)
    {
        if (!SafeId(model.Id)) return null;
        var cache = directory ?? Cache;
        var stored = Receipt(Path.Combine(cache, model.Id + ".json"));
        if (stored?.Model?.Id != model.Id || !ValidDigest(stored.Sha256)) return null;
        var path = ModelPath(cache,stored.Sha256);
        if (!File.Exists(path)) return null;
        var asset = WorkshopAsset.Read(path, stored.Model.Credit);
        if (asset.Sha256 != stored.Sha256) return null;
        StudioModel.VerifySelfContainedGlb(path);
        return asset;
    }

    private static CachedSketchfabModel? Receipt(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<CachedSketchfabModel>(File.ReadAllBytes(file)) : null; }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }

    internal static async Task<SketchfabModel> Describe(SketchfabModel item, CancellationToken token, HttpClient? transport = null)
    {
        if (!SafeId(item.Id)) throw new InvalidDataException("Identifiant Sketchfab invalide.");
        var model = Parse(await ApiGet(new(Api, $"models/{item.Id}"), null, token, transport));
        if (model == null || model.Id != item.Id || model.LicenceUrl == null)
            throw new InvalidDataException("La provenance ou la licence de ce modèle n’a pas pu être vérifiée.");
        return model;
    }

    internal static async Task<WorkshopAsset> Download(SketchfabModel item, string oauth, CancellationToken token,
        HttpClient? transport = null, string? directory = null)
    {
        var cache = directory ?? Cache;
        var model = await Describe(item, token, transport);
        if (model.LicenceUrl != item.LicenceUrl || model.Author != item.Author)
            throw new InvalidDataException("La licence ou l’attribution a changé. Rechargez la fiche avant de télécharger.");
        if (!Uri.TryCreate(model.LicenceUrl, UriKind.Absolute, out var licence)
            || licence.Host != "creativecommons.org" || !AllowsAdaptation(licence))
            throw new InvalidDataException("Le parcours d’adaptation exige une licence Creative Commons qui autorise la modification.");
        var delivery = await ApiGet(new(Api, $"models/{model.Id}/download"), oauth, token, transport);
        var alternatives = new[] { Value(delivery["glb"]?["url"]), Value(delivery["gltf"]?["url"]) }
            .Select(link => Uri.TryCreate(link, UriKind.Absolute, out var url) && DownloadUri(url) ? url : null)
            .OfType<Uri>().Distinct().ToArray();
        if (alternatives.Length == 0)
            throw new InvalidDataException("Sketchfab n’a fourni aucun lien de téléchargement GLB ou glTF valide.");

        Directory.CreateDirectory(cache);
        Exception? failure = null;
        foreach (var address in alternatives)
        {
            try { return await Receive(address); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or EndOfStreamException or JsonException)
            {
                failure = ex;
            }
        }
        throw new InvalidDataException("Aucune des versions GLB ou glTF livrées par Sketchfab n’a pu être importée.", failure);

        async Task<WorkshopAsset> Receive(Uri url)
        {
            var staging = Directory.CreateTempSubdirectory("odl-sketchfab-").FullName;
            try { return await Stage(staging, url); }
            finally { Directory.Delete(staging, recursive: true); }
        }

        async Task<WorkshopAsset> Stage(string staging, Uri url)
        {
            var file = Path.Combine(staging, "delivery.bin");
            using (var response = await (transport ?? Http).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token))
            {
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"Le stockage Sketchfab a répondu HTTP {(int)response.StatusCode}.");
                await using var target = File.Create(file);
                await response.Content.CopyToAsync(target, token);
            }
            string source;
            using (var stream = File.OpenRead(file))
            {
                Span<byte> header = stackalloc byte[4];
                stream.ReadExactly(header);
                if (header.SequenceEqual("glTF"u8)) source = file;
                else if (header.SequenceEqual("PK\x03\x04"u8))
                {
                    var extraction = Directory.CreateDirectory(Path.Combine(staging, "data")).FullName;
                    using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
                    var cost = archive.Entries.Sum(entry => entry.Length);
                    if (new DriveInfo(Path.GetPathRoot(staging)!).AvailableFreeSpace < cost)
                        throw new IOException("Espace disque insuffisant pour l’archive Sketchfab.");
                    archive.ExtractToDirectory(extraction);
                    var models = Directory.EnumerateFiles(extraction, "*", SearchOption.AllDirectories)
                        .Where(p => Path.GetExtension(p).Equals(".gltf", StringComparison.OrdinalIgnoreCase)
                            || Path.GetExtension(p).Equals(".glb", StringComparison.OrdinalIgnoreCase)).ToArray();
                    source = models.SingleOrDefault(p => Path.GetFileName(p).Equals("scene.gltf", StringComparison.OrdinalIgnoreCase))
                        ?? (models.Length == 1 ? models[0] : throw new InvalidDataException("L’archive ne désigne pas une scène glTF unique."));
                }
                else throw new InvalidDataException("Format de téléchargement Sketchfab inconnu.");
            }
            if (source == file)
            {
                source = Path.Combine(staging, "scene.glb");
                File.Move(file, source);
            }
            token.ThrowIfCancellationRequested();
            var glb = StudioModel.Read(source).ExportWithAttribution(model.Credit);
            var pending = Path.Combine(cache, Guid.NewGuid().ToString("N") + ".glb");
            var receipt = pending + ".json";
            try
            {
                LiveryDelivery.Write(pending, glb);
                StudioModel.VerifySelfContainedGlb(pending);
                var inspected = WorkshopAsset.Read(pending, model.Credit);
                LiveryDelivery.Write(receipt, JsonSerializer.SerializeToUtf8Bytes(new CachedSketchfabModel(model, inspected.Sha256)));
                token.ThrowIfCancellationRequested();
                var installed = ModelPath(cache,inspected.Sha256);
                File.Move(pending, installed, overwrite: true);
                File.Move(receipt, Path.Combine(cache, model.Id + ".json"), overwrite: true);
                return inspected with { Path = installed };
            }
            finally { File.Delete(pending); File.Delete(receipt); }
        }
    }

    private static async Task<JsonNode> ApiGet(Uri uri, string? token, CancellationToken cancel, HttpClient? transport = null)
    {
        if (!ApiUri(uri)) throw new InvalidDataException("Adresse API Sketchfab invalide.");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("OpenDarkLivery");
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        using var response = await (transport ?? Http).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new InvalidDataException("Sketchfab refuse cet accès. Vérifiez le compte et l’autorisation OAuth.");
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancel);
        return await JsonNode.ParseAsync(stream, cancellationToken: cancel) ?? throw new InvalidDataException("Réponse Sketchfab vide.");
    }

    private static SketchfabModel? Parse(JsonNode? value)
    {
        if (value is not JsonObject node || node["isDownloadable"]?.GetValue<bool>() != true
            || Value(node["uid"]) is not { } id || !SafeId(id) || Value(node["name"]) is not { } name
            || Value(node["user"]?["username"]) is not { } author || Value(node["license"]?["label"]) is not { } licence)
            return null;
        var url = Value(node["viewerUrl"]);
        var source = Uri.TryCreate(url, UriKind.Absolute, out var listed) && listed.Scheme == "https"
            && listed.Host is "sketchfab.com" or "www.sketchfab.com" ? listed.AbsoluteUri : $"https://sketchfab.com/3d-models/{id}";
        return new(id, name, author, source, licence, Value(node["license"]?["url"]));
    }

    private static string? Value(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static bool SafeId(string id) => id.Length is > 0 and <= 128 && id.All(char.IsAsciiLetterOrDigit);
    private static bool ApiUri(Uri uri) => uri.Scheme == "https" && uri.IsDefaultPort && uri.Host == Api.Host
        && uri.UserInfo.Length == 0 && uri.AbsolutePath.StartsWith("/v3/", StringComparison.Ordinal);
    private static bool DownloadUri(Uri uri) => uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0
        && (uri.Host.EndsWith(".sketchfab.com", StringComparison.Ordinal) || uri.Host.StartsWith("sketchfab-", StringComparison.Ordinal)
            && uri.Host.EndsWith(".amazonaws.com", StringComparison.Ordinal));
    private static bool AllowsAdaptation(Uri licence)
    {
        var path = licence.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return path is ["publicdomain", "zero", _]
            or ["licenses", "by" or "by-sa" or "by-nc" or "by-nc-sa", _];
    }
    private static bool ValidDigest(string? digest) => digest is { Length: 64 } && digest.All(Uri.IsHexDigit);
    private static string ModelPath(string cache, string digest) => Path.Combine(cache, digest + ".glb");
}

internal sealed partial class StudioModel
{
    internal byte[] ExportWithAttribution(string credit)
    {
        var root = _gltf?.DeepClone().AsObject() ?? throw new InvalidDataException("Un modèle glTF est requis.");
        var asset = root["asset"]?.AsObject() ?? throw new InvalidDataException("Métadonnées glTF absentes.");
        var previous = S(asset["copyright"]);
        asset["copyright"] = string.IsNullOrEmpty(previous) ? credit : $"{previous}\n{credit}";
        return ExportGltf("scene.glb", [], true, root)["scene.glb"];
    }
}
