// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class Studio3dExtensionTests(LiveryRecipeTestSession runtime) : IClassFixture<LiveryRecipeTestSession>
{
    [Fact]
    public void PreferencesBeforeTheExtensionDefaultToOffAndRememberAnExplicitChoice()
    {
        var path = Path.Combine(TestOutput.WorkDirectory("studio-preferences"), "shell-preferences.json");
        File.WriteAllText(path, """{"Language":"fr","RecentColors":["#112233"]}""");
        var store = new ShellPreferenceStore(path);
        var before = store.Load();
        Assert.False(before.Studio3dEnabled);
        Assert.True(store.Save(before with { Studio3dEnabled = true }));
        var enabled = store.Load();
        Assert.True(enabled.Studio3dEnabled);
        Assert.Equal(before.RecentColors, enabled.RecentColors);
        Assert.True(store.Save(enabled with { Studio3dEnabled = false }));
        Assert.False(store.Load().Studio3dEnabled);
    }
}
