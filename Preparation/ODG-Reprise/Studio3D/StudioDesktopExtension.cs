// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Runtime.InteropServices;
using OpenDark.PluginSdk;
using OpenDarkLivery.Candidate.Services.Plugins;

namespace OpenDarkLivery.Candidate;

public sealed class StudioDesktopExtension : IDesktopExtension
{
    public void Run(string[] arguments, PluginIdentity identity, string bundleSha256)
    {
        ConfigureSession(identity, bundleSha256);
        Program.Main(arguments);
    }

    private static void ConfigureSession(PluginIdentity identity, string bundleSha256)
    {
        DesktopExtensionStartup.Active = new(identity.Id, bundleSha256, true, null);
        NativeLibrary.SetDllImportResolver(typeof(StudioDesktopExtension).Assembly, (name, _, _) =>
            name == "runtimes/win-x64/native/OdlMeshNative.dll"
                && NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, name), out var meshopt) ? meshopt : IntPtr.Zero);
    }
}
