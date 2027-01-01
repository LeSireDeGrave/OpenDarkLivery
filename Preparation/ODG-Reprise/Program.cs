/*
 * OpenDarkGrave - Logiciel de gravure laser open-source
 * 
 * Copyright (C) 2026 LeSireDeGrave (Pinel S.)
 * 
 * Ce programme est un logiciel libre : vous pouvez le redistribuer
 * et/ou le modifier selon les termes de la GNU General Public License
 * telle que publiee par la Free Software Foundation, version 3 ou
 * (a votre choix) toute version ulterieure.
 * 
 * Ce programme est distribue dans l'espoir qu'il sera utile,
 * mais SANS AUCUNE GARANTIE ; sans meme la garantie implicite de
 * COMMERCIALISATION ou d'ADAPTATION A UN OBJET PARTICULIER.
 * Consultez la GNU General Public License pour plus de details.
 * 
 * Vous avez du recevoir une copie de la GNU General Public License
 * avec ce programme. Si ce n'est pas le cas, consultez :
 * <https://www.gnu.org/licenses/gpl-3.0.html>.
 */
using Avalonia;
using Avalonia.ReactiveUI;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Services.Plugins;

namespace OpenDarkLivery.Candidate;

static class Program
{
    internal static bool? FreshProfileAtLaunch { get; private set; }
    [System.STAThread]
    public static void Main(string[] args)
    {
        WorkshopTiming.Startup?.Mark("main");
        var coreOnly = args is ["--no-desktop-extension", ..];
        if (coreOnly) args = args[1..];
        var launchArguments = args;
#if ODL_STUDIO_PRODUCT
        if (Studio007Start.Proof is { } proof)
        {
            coreOnly = true;
            args = ["--candidate-state", System.IO.Path.Combine(proof,"Profil"), ..args];
        }
#endif
        if (args is ["--candidate-state", var state, ..])
        {
            CandidatePaths.UseDataDirectory(state);
            args = args[2..];
        }
        FreshProfileAtLaunch = FirstRunInventory.IsFreshProfile(CandidatePaths.DataDirectory);
#if ODL_STUDIO_PRODUCT
        // Replay only the runtime's local compilation profile. No documents or vehicle data.
        if (System.Environment.ProcessorCount>1)
        {
            try
            {
                var folder=System.IO.Directory.CreateDirectory(System.IO.Path.Combine(CandidatePaths.DataDirectory,"Jit"));
                System.Runtime.ProfileOptimization.SetProfileRoot(folder.FullName);
                System.Runtime.ProfileOptimization.StartProfile("startup-v1.profile");
            }
            catch(System.Exception error) when(error is System.IO.IOException or System.UnauthorizedAccessException or System.NotSupportedException)
            {
                System.Diagnostics.Trace.TraceWarning("Cache de démarrage indisponible. {0}",error.Message);
            }
        }
#endif
#if !ODL_STUDIO_3D
        if (!coreOnly && DesktopExtensionStartup.TryRun(launchArguments, PluginLocations.Default)) return;
#endif
        using var diagnostics = new CrashDiagnosticsRuntime(new CrashDiagnostics(
            CrashDiagnostics.DefaultDirectory("OpenDarkLivery.Candidate"), "OpenDarkLivery.Candidate", BuildIdentity.Current));
        try
        {
            BuildAvaloniaApp().AfterPlatformServicesSetup(_ => diagnostics.AttachDispatcher())
                .StartWithClassicDesktopLifetime(args);
            CrashDiagnosticsRuntime.Current?.CompleteCleanly();
        }
        catch (System.Exception exception)
        {
            CrashDiagnosticsRuntime.Current?.CaptureFatal(exception, CrashOrigin.EntryPoint);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .UseReactiveUI()
            .LogToTrace();
}
