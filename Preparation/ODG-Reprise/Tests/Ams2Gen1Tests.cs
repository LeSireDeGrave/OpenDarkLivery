// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using OpenDarkLivery.Candidate.Core;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class Ams2Gen1Tests
{
    [Fact]
    public async Task ServerCandidatesNeedConfirmationEvenWhenTheirIdsCoincideWithObservedSlots()
    {
        var temp = Directory.CreateTempSubdirectory("ams2-gen1-");
        var previous = CandidatePaths.DataDirectory;
        try
        {
            var car = Ams2Vehicle.OrecaGen1;
            var root = Path.Combine(temp.FullName, "common", "Game");
            var directory = Directory.CreateDirectory(Automobilista2Profile.OverrideDirectory(root, car)).FullName;
            File.WriteAllBytes(Path.Combine(root, "AMS2.exe"), []);
            File.WriteAllText(Path.Combine(temp.FullName, "appmanifest_1066890.acf"), "\"buildid\" \"25391793\"");
            File.WriteAllText(Path.Combine(directory, car.DistributionFile), "BODY - test\n- 4096 x 4096\n- DXT1 with MIPs");
            var vehicle = Directory.CreateDirectory(Path.Combine(root, "Vehicles", "oreca_07")).FullName;
            var crd = Path.Combine(vehicle, "oreca_07_g1.crd");
            File.WriteAllText(crd, """
                <Reflection><prop name="Name" data="Oreca_07_G1"/><prop name="Vehicle Class" data="LMP2_Gen1"/>
                <prop name="Vehicle Render Model" data="Oreca_07.vhf"/></Reflection>
                """);
            var pak = Directory.CreateDirectory(Path.Combine(root, "PakFiles", "Vehicles")).FullName;
            File.WriteAllBytes(Path.Combine(pak, "Oreca_07_G1_Livery.bff"), []);
            CandidatePaths.UseDataDirectory(Path.Combine(temp.FullName, "profile"));
            var cache = Directory.CreateDirectory(Path.Combine(CandidatePaths.DataDirectory, "catalogue-ams2")).FullName;
            var game = Ams2LiveryCatalogue.ReadGame(root);
            File.WriteAllBytes(Path.Combine(cache, game.Build + ".json"),
                JsonSerializer.SerializeToUtf8Bytes(new Ams2LiveryCatalogue.Cache(1, game, DateTimeOffset.UtcNow, null, """
                    {"result":"ok","response":{"list":[{"id":440916666,"class":"LMP2_Gen1",
                    "liveries":[{"id":52,"name":"Oreca 07 #35"},{"id":53,"name":"Oreca 07 #47"}]}]}}
                    """u8.ToArray())));
            Ams2GameLiveries.Record(root, car, game, [new(53, null, "35", null, "Capture")]);
            var session = new LiveryRecipeTestSession();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            await session.Session.Dispatch<bool>(async () =>
            {
                await using var ui = new LiveryRecipeTestWindow();
                var window = ui.Window;
                var document = (Document)ui.Model.Document;
                var legacy = new LiveryProject("ams2", Ams2Vehicle.Oreca.Id, "LMP2", car.Template, 256, 256, Guid.NewGuid(),
                    null, null, true, [], null, [], car.OfficialGuideHash!, null, null, Ams2Slot: 55);
                document.Livery = legacy;
                Assert.Same(legacy, LiveryGuideJournal.Ams2Target(document.OdlId, legacy));
                LiveryGuideJournal.SelectOrecaTarget(document.OdlId, legacy, car);
                Assert.Null(LiveryGuideJournal.Ams2Target(document.OdlId, legacy).Ams2Slot);
                Assert.Same(legacy, LiveryGuideJournal.Ams2Target(Guid.NewGuid(), legacy));
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(MainWindow).GetField("_ams2Root", flags)!.SetValue(window, root);
                typeof(MainWindow).GetMethod("ShowAms2InstallationGuide", flags)!.Invoke(window,
                    [document, legacy, new Automobilista2Profile(Ams2Vehicle.Oreca), Ams2Vehicle.Oreca]);
                var dialog = window.OwnedWindows.Single();
                async Task Click(string name)
                {
                    var button = dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == name);
                    Assert.True(button.IsEffectivelyEnabled);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Task.Delay(60, timeout.Token);
                }
                await Task.Delay(150, timeout.Token);
                await Click("Ams2Slot53");
                await Click("Ams2Candidate53");
                await Click("Ams2GuideNext");
                var field = dialog.GetLogicalDescendants().OfType<TextBox>().Single();
                field.Text = "53";
                await Click("Ams2GuideNext");
                Assert.Single(Ams2GameLiveries.Read(root, car));
                Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(),
                    label => label.Text?.Contains("autre livrée") == true);
                await Click("Ams2GuideBack");
                Assert.Same(legacy, document.Livery);
                dialog.Close(false);
                return true;
            }, timeout.Token);
            var choices = Ams2GameLiveries.Destinations(Ams2GameLiveries.Read(root, car),
                Ams2LiveryCatalogue.Read(root, car)!.Entries, new Dictionary<int, string>());
            Ams2GameLiveries.Confirm(root, car, game, choices[1], 54);
            Assert.Equal("47", Ams2GameLiveries.Read(root, car).Single(r => r.Id == 54).RaceNumber);
            Assert.False(File.Exists(Path.Combine(directory, car.UserFile)));
            File.WriteAllText(crd, File.ReadAllText(crd).Replace("LMP2_Gen1", "LMP2"));
            Assert.Throws<IOException>(() => Ams2SlotCatalog.CheckInstallation(root, car));
        }
        finally { CandidatePaths.UseDataDirectory(previous); temp.Delete(true); }
    }

    [Fact]
    public void SeparateXmlAndBodyEvenForSameSlotAndAtlas()
    {
        var car = Ams2Vehicle.OrecaGen1;
        Assert.Equal(car, Ams2Vehicle.Find("oreca-07-gen1"));
        Assert.Equal(car, Ams2Vehicle.Find("oreca_07_g1"));
        Assert.Equal("oreca_07_dist.xml", car.DistributionFile);
        Assert.Equal("oreca_07_g1.xml", car.UserFile);
        Assert.Equal(Automobilista2Profile.OverrideDirectory("game", Ams2Vehicle.Oreca),
            Automobilista2Profile.OverrideDirectory("game", car));
        Assert.Empty(Ams2Overrides.RestorationSets(53, car).SelectMany(s => s)
            .Intersect(Ams2Overrides.RestorationSets(53, Ams2Vehicle.Oreca).SelectMany(s => s)));
        Assert.False(Ams2SlotCatalog.IsSelected(53, car, new("oreca_07", "25391793", 53)));
    }

    [Fact]
    public void DoNotUseServerIdAsNativeId()
    {
        var choices = Ams2GameLiveries.Destinations(
            [new(53, null, "35", null, "Capture"), new(54, null, "47", null, "Capture")],
            [new(52, "Oreca 07 #35", "35"), new(53, "Oreca 07 #47", "47"), new(54, "Oreca 07 #50", "50")],
            new Dictionary<int, string> { [53] = "Perso", [55] = "Autre" });
        Assert.Equal(4, choices.Count);
        Assert.Equal("Perso", choices[0].Title);
        Assert.Equal(53, choices[0].Slot);
        Assert.Equal(54, choices[1].Slot);
        Assert.Null(choices[2].Slot);
        Assert.Null(choices[3].Observation);
        Assert.Equal("Autre", choices[3].Title);
        Assert.NotNull(Ams2GameLiveries.VariantIssue(Ams2Vehicle.OrecaGen1, new("25391793", "1.6.9.96"),
            [new(53, null, "47", null, "Capture")]));
    }

    [Fact]
    public void DuplicateNumbersRemainUnpaired()
    {
        var choices = Ams2GameLiveries.Destinations([new(53, null, "35", null, "Capture")],
            [new(52, "A #35", "35"), new(53, "B #35", "35")], new Dictionary<int, string>());
        Assert.Equal(3, choices.Count);
        Assert.Null(choices[0].Slot);
        Assert.Null(choices[1].Slot);
        Assert.Equal(53, choices[2].Slot);
    }
}
