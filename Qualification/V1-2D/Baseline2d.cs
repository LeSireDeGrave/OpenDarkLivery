// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using OpenDarkLivery.Candidate.ViewModels;
using Xunit;
namespace OpenDarkLivery.Candidate.Tests;
[Collection("Avalonia controls")]
public sealed class Baseline2d(UiSmokeSession runtime): IClassFixture<UiSmokeSession>
{
    static object? Invoke(MainWindow window,string name,params object?[] args) =>
        typeof(MainWindow).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,args);
    static string Root => Environment.GetEnvironmentVariable("ODL_REPRISE_OUTPUT_BASE")!;
    [Theory]
    [InlineData("ams2")][InlineData("acr")][InlineData("lmu")][InlineData("ac")][InlineData("pmr")][InlineData("acevo")]
    public async Task SevenGuideSteps(string game)
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(()=>{
            using var ui=new UiSmokeWindow();
            Invoke(ui.Window,"OpenLiveryGuide",game,null,null);
            ui.Flush();
            var dialog=Assert.Single(ui.Window.OwnedWindows);
            try {
                for(int i=1;i<=7;i++){
                    var labels=string.Join("\n",dialog.GetLogicalDescendants().OfType<TextBlock>().Select(t=>t.Text));
                    Assert.Contains(LiveryGames.Get(game).Name,labels);
                    Assert.Contains($"{i}/7",labels);
                    var next=dialog.GetLogicalDescendants().OfType<Button>().Last(b=>Equals(b.Content,"Suivant"));
                    Assert.Equal(i<7,next.IsEnabled);
                    if(i<7){next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));ui.Flush();}
                }
            }finally{dialog.Close();}
            return true;
        },limit.Token);
    }
    [Fact]
    public async Task TwoWorkshops()
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(async ()=>{
            using var ui=new UiSmokeWindow();
            var a=ui.Window;
            await (Task)Invoke(a,"OpenOdlProjectAsync",Environment.GetEnvironmentVariable("BASE_A"))!;
            var first=(Document)ui.Model.Document;
            var b=(MainWindow)Invoke(a,"NewWorkshopTab",true)!;
            try{
                await (Task)Invoke(b,"OpenOdlProjectAsync",Environment.GetEnvironmentVariable("BASE_B"))!;
                var second=(Document)((MainWindowViewModel)b.DataContext!).Document;
                Assert.Equal("ams2",first.Livery!.Game);Assert.Equal("lmu",second.Livery!.Game);
                Assert.NotEqual(first.OdlId,second.OdlId);
                Assert.Same(b,ui.ActiveWorkshop);
                Invoke(b,"CycleTab",1);ui.Flush();Assert.Same(a,ui.ActiveWorkshop);
                Assert.Same(first,ui.Model.Document);
                Invoke(a,"CycleTab",1);ui.Flush();Assert.Same(b,ui.ActiveWorkshop);
                Assert.Same(second,((MainWindowViewModel)b.DataContext!).Document);
            }finally{b.Close();}
            return true;
        },limit.Token);
    }
    [Fact]
    public async Task RecoveryLeaseAndRead()
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(async ()=>{
            var doc=new Document{Title="Recuperation 2D"};
            var folder=Path.Combine(Root,"reprise");
            using(var owner=OdlRecoveryCheckpoint.Create(folder)){
                await owner.WriteAsync(OdlGraphMapper.Capture(doc));
                Assert.Null(OdlRecoveryCheckpoint.TryClaim(owner.Path));
            }
            var saved=Assert.Single(OdlRecoveryCheckpoint.Candidates(folder));
            using var claimed=OdlRecoveryCheckpoint.TryClaim(saved.FullName);
            Assert.NotNull(claimed);
            using(var stream=File.OpenRead(saved.FullName)){
                var recovered=OdlArchive.Read(stream).Document;
                Assert.Equal(doc.Title,recovered.Title);
                Assert.Equal(doc.OdlId,recovered.OdlId);
            }
            claimed.Retire();Assert.Empty(OdlRecoveryCheckpoint.Candidates(folder));
            return true;
        },limit.Token);
    }
    [Fact]
    public async Task VersionDisplayed()
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(()=>{
            var bar=new StatusBarControl();
            var label=bar.FindControl<TextBlock>("BuildIdentityTextBlock")!.Text;
            File.WriteAllText(Path.Combine(Root,"version.txt"),label);
            Assert.Equal(BuildIdentity.Current.DisplayText,label);
            Assert.Contains(typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[1][..7],label!);
            return true;
        },limit.Token);
    }
}
