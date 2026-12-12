// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal static class Ams2LiveryCatalogue
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private const string CommunityDump = "https://raw.githubusercontent.com/enum-gg/ams2-server-docs/main/docs/dumps/liveries.json";
    private static readonly HttpClient LocalHttp = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
    private static readonly HttpClient PublicHttp = new(new HttpClientHandler { AllowAutoRedirect = false });
    private static readonly Regex RaceNumber = new(@"(?<!\S)#([0-9]{1,6})(?=\s|$)",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    internal sealed record Game(string Build, string Version);
    internal sealed record Entry(int Id, string Name, string? Number);
    internal sealed record Choice(Game Game, string Variant, int Id, string Name,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? ActiveName = null);
    internal sealed record Dedicated(string SteamBuild, int Build, int Protocol, int Lua);
    internal sealed record Cache(int Schema, Game Game, DateTimeOffset FetchedUtc, Dedicated? Server, byte[] Payload);
    internal sealed record Catalogue(Game Game, int VehicleId, string Category, string Variant, string XmlDestination,
        DateTimeOffset FetchedUtc, Dedicated? Server, string Source, Entry[] Entries);

    // Numeric IDs and class tokens reported by Reiza's server, bound to existing ODL BODY profiles.
    // The LMP2 Gen1 Oreca (440916666) has no qualified BODY profile here.
    private static (int Id, string Class) Identity(Ams2Vehicle car) => car.Id switch
    {
        "oreca_07" => (-484149203, "LMP2"),
        "mercedes_amg_gt3_evo" => (160008140, "GT3_Gen2"),
        "mclaren_720s_gt3_evo" => (-1026941607, "GT3_Gen2"),
        "alpine_a424" => (-1404454397, "LMDh"),
        "arc_camaro" => (1785300635, "ARC_Cam"),
        "aston_martin_valkyrie" => (-615502661, "Hypercars"),
        "aston_martin_vantage_gte" => (1401532035, "GTE"),
        "audi_r8_lms_gt4" => (1132970248, "GT4"),
        "bmw_m4_gt3" => (1311912387, "GT3_Gen2"),
        "bmw_m6_gt3" => (-241187148, "GT3"),
        "brabham_bt62" => (1630268373, "Hypercars"),
        "cadillac_dpi-vr" => (912279169, "DPI"),
        "citroen_ds3_rx" => (-983006067, "RX"),
        "dallara_sp1" => (-610534646, "LMP1_05"),
        "dodge_viper_acr" => (-1835337441, "Supercars"),
        "dodge_viper_gts_r" => (-1768443172, "GT1_05"),
        "ginetta_g40" => (310900789, "GT5"),
        "ginetta_g55_gt3" => (-1170674276, "GTOpen"),
        "ginetta_g55_gt4" => (379055283, "GT4"),
        "lamborghini_murcielago_r_gt" => (1380008006, "GT1_05"),
        "lamborghini_sc63" => (1122735892, "LMDh"),
        "ligier_js_p320" => (1723657866, "P1Gen2"),
        "ligier_js2r" => (1561601348, "LES_2025"),
        "lotus_23" => (-830134672, "TC60S2"),
        // Reiza's server changelog records these display-name changes.
        "lotus_72e" => (-532210519, "F-Retro_Gen1"),
        "lotus_79" => (1439296671, "F-Retro_Gen2"),
        "mclaren_570s_gt4" => (850609487, "GT4"),
        "mclaren_720s_gt3" => (-310556497, "GT3"),
        "mclaren_f1_gtr" => (-1001569309, "GT1"),
        "mclaren_f1_lm" => (-204135982, "Supercars"),
        "mclaren_m23" => (553963368, "F-Retro_Gen1"),
        "mercedes_amg_gt3" => (1353949246, "GT3"),
        "mercedes_amg_gt4" => (-855144880, "GT4"),
        "milano_gt55" => (760386338, "GT1_05"),
        "mini_coopers_1965" => (1330326301, "TC60S2"),
        "nissan_r89c" => (1891730007, "Group C"),
        "panoz_esperante_gtlm" => (2134184300, "GT2_05"),
        "porsche_911_gt1_98" => (1076438091, "GT1"),
        "porsche_992_gt3r" => (-519566358, "GT3_Gen2"),
        "puma_p052" => (-93205368, "GT5"),
        "saleen_s7r_gt1" => (109500005, "GT1_05"),
        "stock_usa_g3" => (-1199329799, "Stock_USA_Gen3"),
        "stock_usa_g3_lm" => (1221944856, "Stock_USA_Gen3_LM"),
        "super_v8" => (253111186, "SuperV8"),
        _ => (0, "")
    };

    internal static bool Supports(Ams2Vehicle car) => Identity(car).Id != 0;

    internal static Game ReadGame(string root)
    {
        var build = Ams2SlotCatalog.ReadBuild(root);
        if (build.Length is 0 or > 20) throw new IOException("Build Steam AMS2 introuvable.");
        var exe = FileVersionInfo.GetVersionInfo(Path.Combine(root, "AMS2.exe"));
        return new(build, exe.FileVersion ?? "");
    }

    internal static Catalogue? Read(string root, Ams2Vehicle car)
    {
        if (!Supports(car)) return null;
        var game = ReadGame(root);
        var file = new FileInfo(CachePath(game));
        if (!file.Exists || file.Length > MaxBytes * 2) return null;
        var cache = JsonSerializer.Deserialize<Cache>(File.ReadAllBytes(file.FullName));
        return cache is { Schema: 1 } && cache.Game == game ? Parse(root, car, cache) : null;
    }

    internal static async Task<Catalogue?> Refresh(string root, Ams2Vehicle car, bool community = false)
    {
        var game = ReadGame(root);
        if (!Supports(car)) return null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(7));
        var token = timeout.Token;
        Cache cache;
        try
        {
            if (community)
                cache = new(1, game, DateTimeOffset.UtcNow, null, await Download(new(CommunityDump), token));
            else
            {
                var server = WorkshopCatalog.Ams2DedicatedServer();
                if (server == null) return null;
                cache = await ReadDedicated(game, server.Value.Root, server.Value.Build, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw new IOException("La source des livrées AMS2 n’a pas répondu à temps.");
        }
        var result = Parse(root, car, cache);
        if (result != null)
        {
            if (ReadGame(root) != game) throw new IOException("L’installation AMS2 a changé. Actualisez la liste.");
            Save(CachePath(cache.Game), cache);
        }
        return result;
    }

    internal static Catalogue? Parse(string root, Ams2Vehicle car, Cache cache)
    {
        var (vehicle, category) = Identity(car);
        if (vehicle == 0) return null;
        if (cache.Payload == null || cache.Payload.Length > MaxBytes) throw InvalidResponse();
        using var json = JsonDocument.Parse(cache.Payload, new() { MaxDepth = 12 });
        var items = Field(Response(json.RootElement), "list");
        if (items.ValueKind != JsonValueKind.Array) throw InvalidResponse();
        var vehicles = items.EnumerateArray().Where(row => Integer(row, "id") == vehicle).ToArray();
        if (vehicles.Length == 0) return null;
        if (vehicles.Length != 1 || String(vehicles[0], "class") != category) throw InvalidResponse();
        var liveries = Field(vehicles[0], "liveries");
        if (liveries.ValueKind != JsonValueKind.Array || liveries.GetArrayLength() > 2000) throw InvalidResponse();
        var entries = new Dictionary<int, Entry>();
        foreach (var row in liveries.EnumerateArray())
        {
            var id = Integer(row, "id");
            var name = String(row, "name");
            if (id is null or < 0 || name is not { Length: > 0 and <= 240 } || name.Any(char.IsControl))
                throw InvalidResponse();
            name = name.Trim();
            var numbers = RaceNumber.Matches(name);
            if (name.Length == 0 || !entries.TryAdd(id.Value, new(id.Value, name,
                numbers.Count == 1 ? numbers[0].Groups[1].Value : null))) throw InvalidResponse();
        }
        if (entries.Count == 0) return null;
        var destination = Path.Combine(Automobilista2Profile.OverrideDirectory(root, car), car.UserFile);
        return new(cache.Game, vehicle, category, car.Id, Path.GetRelativePath(root, destination), cache.FetchedUtc,
            cache.Server, cache.Server == null ? CommunityDump : "Serveur dédié AMS2 · /api/list/liveries",
            entries.Values.OrderBy(entry => entry.Id).ToArray());
    }

    private static async Task<Cache> ReadDedicated(Game game, string serverRoot, string steamBuild, CancellationToken token)
    {
        var work = Directory.CreateTempSubdirectory("odl-ams2-liveries-");
        try
        {
            using var http = LocalSocket(SocketType.Stream, ProtocolType.Tcp);
            var httpPort = Port(http);
            using var steam = LocalSocket(SocketType.Dgram, ProtocolType.Udp);
            using var host = LocalSocket(SocketType.Dgram, ProtocolType.Udp);
            using var query = LocalSocket(SocketType.Dgram, ProtocolType.Udp);
            var config = FormattableString.Invariant($$"""
                name : "ODL catalogue local"
                bindIP : "127.0.0.1"
                sportsPlay : true
                secure : false
                steamPort : {{Port(steam)}}
                hostPort : {{Port(host)}}
                queryPort : {{Port(query)}}
                enableHttpApi : true
                httpApiInterface : "127.0.0.1"
                httpApiPort : {{httpPort}}
                allowEmptyJoin : false
                enableLuaApi : false
                httpApiAccessLevels : { "api/version" : "public", "api/list/liveries" : "public", "*" : "admin" }
                httpApiAccessFilters : { "public" : [ { "type" : "accept" } ], "admin" : [ { "type" : "reject" } ] }
                """);
            await File.WriteAllTextAsync(Path.Combine(work.FullName, "odl.cfg"), config, token);
            http.Dispose();
            steam.Dispose();
            host.Dispose();
            query.Dispose();
            var info = new ProcessStartInfo(Path.Combine(serverRoot, "DedicatedServerCmd.exe"))
            {
                WorkingDirectory = work.FullName, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add("odl.cfg");
            using var server = Process.Start(info) ?? throw new IOException("Le serveur dédié local n’a pas démarré.");
            try
            {
                server.BeginOutputReadLine();
                server.BeginErrorReadLine();
                byte[] version;
                while (true)
                {
                    if (server.HasExited) throw new IOException("Le serveur dédié local s’est arrêté avant de fournir son catalogue.");
                    try
                    {
                        version = await Download(Local("version"), token);
                        break;
                    }
                    catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.ConnectionError)
                    {
                        await Task.Delay(150, token);
                    }
                }
                using var json = JsonDocument.Parse(version);
                var status = Response(json.RootElement);
                var stamp = new Dedicated(steamBuild, Integer(status, "build_version") ?? throw InvalidResponse(),
                    Integer(status, "protocol_version") ?? throw InvalidResponse(),
                    Integer(status, "lua_version") ?? throw InvalidResponse());
                var payload = await Download(Local("list/liveries"), token);
                if (server.HasExited) throw new IOException("Le serveur dédié local a été interrompu.");
                return new(1, game, DateTimeOffset.UtcNow, stamp, payload);
            }
            finally
            {
                try { if (!server.HasExited) server.Kill(); }
                catch (InvalidOperationException) when (server.HasExited) { }
                await server.WaitForExitAsync();
            }

            Uri Local(string endpoint) => new(FormattableString.Invariant($"http://127.0.0.1:{httpPort}/api/{endpoint}"));
        }
        finally
        {
            try { work.Delete(recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static Socket LocalSocket(SocketType type, ProtocolType protocol)
    {
        var socket = new Socket(AddressFamily.InterNetwork, type, protocol);
        try
        {
            socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            return socket;
        }
        catch { socket.Dispose(); throw; }
    }

    private static int Port(Socket socket) => ((IPEndPoint)socket.LocalEndPoint!).Port;

    private static async Task<byte[]> Download(Uri uri, CancellationToken token)
    {
        var client = uri.IsLoopback ? LocalHttp : PublicHttp;
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxBytes) throw InvalidResponse();
        using var input = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        var block = new byte[8192];
        int count;
        while ((count = await input.ReadAsync(block, token)) != 0)
        {
            if (output.Length + count > MaxBytes) throw InvalidResponse();
            output.Write(block, 0, count);
        }
        return output.ToArray();
    }

    private static JsonElement Response(JsonElement json) => String(json, "result") == "ok"
        ? Field(json, "response") : throw InvalidResponse();
    private static JsonElement Field(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) ? value : default;
    private static string? String(JsonElement json, string key) =>
        Field(json, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    private static int? Integer(JsonElement json, string key) =>
        Field(json, key) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var result) ? result : null;
    private static InvalidDataException InvalidResponse() => new("Réponse du catalogue AMS2 invalide ou variante ambiguë.");

    private static string CachePath(Game game) =>
        Path.Combine(CandidatePaths.DataDirectory, "catalogue-ams2", game.Build + ".json");

    private static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(value));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
