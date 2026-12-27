using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class Ams2Showroom027Tests
{
    private const int Slot = 53;
    private const string Build = "25391793";
    private const string Vehicle = "mclaren_720s_gt3_evo";
    private const string Config = Vehicle + ".xml";
    private const string Original = @"IMSA\body_72.dds";
    private const string Trial = "odl-body-53.dds";
    private const string OriginalHash = "24F03676D5FEE7633D48CED0D25BA87EDE3983009D831E328D8A166127A54B90";
    private const string TrialHash = "C3244C9241F4B1CA604195C61E2031EB41449D65CE26635D1F92CD606AD43D56";
    private static readonly string Qualification = Path.Combine(
        Environment.GetEnvironmentVariable("OdlArtifactsRoot") ?? AppContext.BaseDirectory, "qualification");
    private static readonly string Evidence = Environment.GetEnvironmentVariable("ODL_027_ACTION") == "preflight"
        && Environment.GetEnvironmentVariable("ODL_REPRISE_OUTPUT_BASE") is { } output
        ? Path.Combine(output, "showroom-027")
        : Path.Combine(Qualification, "ODL-AMS2-SHOWROOM-027");
    private static readonly string From025B = Path.Combine(Qualification, "ODL-AMS2-IN-GAME-025B",
        "resultats", "recette-3655e6bf56914c4bb53098bde2ea7724");
    private static readonly Ams2Vehicle Car = Ams2Vehicle.McLaren;

    [Fact]
    public void PreflightOrAuthorizedLocalTransaction()
    {
        var action = Environment.GetEnvironmentVariable("ODL_027_ACTION");
        if (action == null) return;
        Assert.Contains(action, new[] { "preflight", "install-active-slot53", "restore-active-slot53" });
        var profile = new Automobilista2Profile(Car);
        var root = Assert.IsType<string>(profile.DetectRoot());
        var destination = Automobilista2Profile.OverrideDirectory(root, Car);
        var receiptPath = Path.Combine(Evidence, "transaction-active.json");
        var names = new[] { Trial, Config };
        var reference = Reference(destination);
        Ams2SlotCatalog.EnsureGameClosed();
        Assert.Equal(Build, Ams2SlotCatalog.ReadBuild(root));
        Assert.Equal(Vehicle, Car.Id);
        if (action == "restore-active-slot53")
        {
            var installed = JsonSerializer.Deserialize<Receipt>(File.ReadAllText(receiptPath))!;
            Assert.Equal(destination, installed.Destination);
            Assert.Equal(TrialHash, LiveryDelivery.Fingerprint(Path.Combine(destination, Trial)));
            Assert.Equal(installed.InstalledXml, LiveryDelivery.Fingerprint(Path.Combine(destination, Config)));
            Ams2SlotCatalog.EnsureGameClosed();
            var rollbackReceipt = LiveryDelivery.Restore(destination, installed.Backup, names);
            var final = Snapshot(destination, installed.Backup, rollbackReceipt);
            VerifyBaseline(reference, final);
            Save("restauration.json", new { restored = names, installed.Backup, rollbackReceipt, destination,
                originalBody = final[Original], files = final, matching = final.Count });
            return;
        }

        Assert.False(File.Exists(receiptPath), "Une transaction active a déjà été consignée.");
        if (action == "preflight" && Environment.GetEnvironmentVariable("ODL_027_ARCHIVE") is { } archive)
        {
            var expected = new Dictionary<string, string>(reference, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(archive))!)
            {
                Assert.StartsWith("ODL-Sauvegarde-", entry.Key);
                expected.Add(entry.Key, entry.Value);
            }
            VerifyBaseline(expected, Snapshot(destination));
            destination = Path.Combine(Qualification, "ODL-AMS2-SHOWROOM-027", "originaux");
        }
        VerifyBaseline(reference, Snapshot(destination));
        var choice = Assert.Single(Ams2SlotCatalog.Read(root, Car), item => item.Id == Slot);
        Assert.Equal("Arrow McLaren Racing #72", choice.Name);
        var live = Ams2Overrides.ReadBodySource(destination, Slot, Car);
        Assert.Equal(Original, live.RelativePath);
        Assert.Equal(OriginalHash, Hash(live.Bytes));
        var body = File.ReadAllBytes(Path.Combine(From025B, "body-bc3.dds"));
        Assert.Equal(TrialHash, Hash(body));
        var level = Assert.Single(LiveryDds.ReadBc3(body));
        Assert.Equal((4096, 6144), (level.Width, level.Height));
        LiveryDds.VerifyBc3Reference(live.Bytes, body);
        VerifyPriorQualification();
        var transfer = Ams2Overrides.Prepare(destination, Slot, body, car: Car);
        Assert.Equal(Original, transfer.PreviousBody);
        Assert.Equal(names.Order(), transfer.Files.Keys.Order());
        Assert.Equal(reference[Config], transfer.Expected[Config]);
        Assert.Null(transfer.Expected[Trial]);
        VerifyOnlySlotChange(File.ReadAllBytes(Path.Combine(destination, Config)), transfer.Files[Config]);

        if (action == "preflight")
        {
            Directory.CreateDirectory(Path.Combine(Evidence, "captures"));
            var backup = Directory.CreateDirectory(Path.Combine(Evidence, "originaux")).FullName;
            var isolated = Directory.CreateDirectory(Path.Combine(Evidence, "isole-" + Guid.NewGuid().ToString("N"))).FullName;
            foreach (var path in reference.Keys)
            {
                CopyChecked(destination, backup, path, reference[path]);
                CopyChecked(backup, isolated, path, reference[path]);
            }
            var rehearsal = Ams2Overrides.Prepare(isolated, Slot, body, car: Car);
            var receipt = LiveryDelivery.Install(isolated, rehearsal.Files, rehearsal.Expected);
            LiveryDelivery.VerifyExport(isolated, rehearsal.Files);
            var reversal = LiveryDelivery.Restore(isolated, receipt, names);
            VerifyBaseline(reference, Snapshot(isolated, receipt, reversal));
            File.Copy(Path.Combine(From025B, "export-final.png"), Path.Combine(Evidence, "apercu-export-odl.png"), overwrite: true);
            File.Copy(Path.Combine(From025B, "limites-ensemble.png"), Path.Combine(Evidence, "comparaison-bordures-025B.png"), overwrite: true);
            Save("preflight.json", new { destination, build = Build, vehicle = Car.Name, slot = Slot, choice.Name,
                original = Original, originalHash = OriginalHash, candidate = TrialHash, level.Width, level.Height,
                levels = 1, alphaDifferences = 0, rgbOutsideDifferences = 0, previewValidated = true,
                files = reference, backup, isolatedRollback = true, expectedWrites = names });
            return;
        }

        Assert.True(File.Exists(Path.Combine(Evidence, "preflight.json")));
        VerifyBaseline(reference, Snapshot(Path.Combine(Evidence, "originaux")));
        Ams2SlotCatalog.EnsureGameClosed();
        VerifyBaseline(reference, Snapshot(destination));
        var activeBackup = LiveryDelivery.Install(destination, transfer.Files, transfer.Expected);
        var installedReceipt = new Receipt(destination, activeBackup, Hash(transfer.Files[Config]));
        try
        {
            Save("transaction-active.json", installedReceipt);
            LiveryDelivery.VerifyExport(destination, transfer.Files);
            var installed = Snapshot(destination, activeBackup);
            var after = new Dictionary<string, string>(reference, StringComparer.OrdinalIgnoreCase)
            {
                [Config] = installedReceipt.InstalledXml,
                [Trial] = TrialHash
            };
            VerifyBaseline(after, installed);
            Save("installation-verifiee.json", new { destination, activeBackup, files = installed, modified = Config,
                created = Trial, untouched = reference.Count - 1 });
        }
        catch
        {
            Ams2SlotCatalog.EnsureGameClosed();
            var rollback = LiveryDelivery.Restore(destination, activeBackup, names);
            var restored = Snapshot(destination, activeBackup, rollback);
            VerifyBaseline(reference, restored);
            Save("restauration-sur-erreur.json", new { destination, activeBackup, rollback, files = restored });
            throw;
        }
    }

    private sealed record Receipt(string Destination, string Backup, string InstalledXml);

    private static Dictionary<string, string> Reference(string destination)
    {
        var path = Path.Combine(Qualification, "ODL-AMS2-IN-GAME-025B", "sauvegarde-avant-ecriture", "empreintes-initiales.json");
        using var json = JsonDocument.Parse(File.ReadAllBytes(path));
        Assert.Equal(Path.GetFullPath(destination), Path.GetFullPath(json.RootElement.GetProperty("dest").GetString()!), ignoreCase: true);
        var reference = json.RootElement.GetProperty("items").EnumerateObject().ToDictionary(
            pair => pair.Name, pair => pair.Value.GetProperty("sha256").GetString()!.ToUpperInvariant(),
            StringComparer.OrdinalIgnoreCase);
        Assert.Equal(19, reference.Count);
        Assert.Equal(OriginalHash, reference[Original]);
        Assert.DoesNotContain(Trial, reference.Keys);
        return reference;
    }

    private static void VerifyPriorQualification()
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(From025B, "rapport.json")));
        var report = json.RootElement;
        Assert.Equal(TrialHash, report.GetProperty("ExportedSha256").GetString());
        Assert.Equal(OriginalHash, report.GetProperty("OriginalSha256").GetString());
        Assert.Equal(Slot, report.GetProperty("Slot").GetInt32());
        Assert.Equal(Build, report.GetProperty("Build").GetString());
        var data = report.GetProperty("DecodedLevel0");
        foreach (var key in new[] { "AlphaDifferences", "RgbOutside", "FullBlocksOutsideChanged" })
            Assert.Equal(0, data.GetProperty(key).GetInt32());
        Assert.True(data.GetProperty("Yellow").GetInt32() > 0);
        foreach (var value in report.GetProperty("Preview").EnumerateObject())
            Assert.Equal(0, value.Value.GetInt32());
    }

    private static void VerifyOnlySlotChange(byte[] original, byte[] installed)
    {
        var expected = XDocument.Parse(Encoding.UTF8.GetString(original));
        var changed = XDocument.Parse(Encoding.UTF8.GetString(installed));
        var entry = Assert.Single(expected.Root!.Elements("LIVERY_OVERRIDE"), node => (int)node.Attribute("LIVERY")! == Slot);
        var body = Assert.Single(entry.Elements("TEXTURE"), node => (string?)node.Attribute("NAME") == "BODY");
        Assert.Equal(Original, (string?)body.Attribute("PATH"));
        body.SetAttributeValue("PATH", Trial);
        Assert.True(XNode.DeepEquals(expected.Root, changed.Root));
    }

    private static Dictionary<string, string> Snapshot(string root, params string[] receiptFolders)
    {
        LiveryDelivery.CheckDirectory(root);
        var ignored = receiptFolders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var snapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Read(root);
        return snapshot;

        void Read(string dir)
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(dir))
            {
                if (ignored.Contains(path)) continue;
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Redirection inattendue : " + path);
                if ((attributes & FileAttributes.Directory) != 0) Read(path);
                else snapshot.Add(Path.GetRelativePath(root, path), LiveryDelivery.Fingerprint(path)!);
            }
        }
    }

    private static void VerifyBaseline(Dictionary<string, string> expected, Dictionary<string, string> actual)
    {
        var differences = expected.Keys.Concat(actual.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => !string.Equals(expected.GetValueOrDefault(name), actual.GetValueOrDefault(name), StringComparison.OrdinalIgnoreCase))
            .Select(name => $"{name} : attendu {expected.GetValueOrDefault(name) ?? "absent"}, trouvé {actual.GetValueOrDefault(name) ?? "absent"}")
            .ToArray();
        Assert.True(differences.Length == 0, string.Join(Environment.NewLine, differences));
    }

    private static void CopyChecked(string from, string to, string relative, string hash)
    {
        var output = Path.Combine(to, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        if (!File.Exists(output)) File.Copy(Path.Combine(from, relative), output);
        Assert.Equal(hash, LiveryDelivery.Fingerprint(output));
    }

    private static string Hash(byte[] content) => Convert.ToHexString(SHA256.HashData(content));
    private static void Save(string file, object state) => File.WriteAllText(Path.Combine(Evidence, file),
        JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
}
