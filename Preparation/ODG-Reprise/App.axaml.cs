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

using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Styling;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Services.Plugins;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class App : Application
{
    public static readonly ThemeVariant SportTheme = new("Sport", ThemeVariant.Dark);
    private static string _currentLanguage = "fr";
    private static readonly Dictionary<string, string> LanguageFiles = new()
    {
        { "fr", "Resources/Strings.fr.axaml" },
        { "en", "Resources/Strings.en.axaml" },
        { "de", "Resources/Strings.de.axaml" },
        { "es", "Resources/Strings.es.axaml" },
        { "it", "Resources/Strings.it.axaml" },
        { "pt", "Resources/Strings.pt.axaml" },
        { "nl", "Resources/Strings.nl.axaml" },
        { "pl", "Resources/Strings.pl.axaml" },
        { "ja", "Resources/Strings.ja.axaml" },
        { "zh", "Resources/Strings.zh.axaml" }
    };

    public static string CurrentLanguage => _currentLanguage;
    private event Action? _languageChanged;
    public static event Action? LanguageChanged
    {
        add { if (Current is App app) app._languageChanged += value; }
        remove { if (Current is App app) app._languageChanged -= value; }
    }
    private ShellPreferenceStore? _shellPreferences;
    internal FirstRunSettings? FirstRun { get; private set; }
    internal bool SaveFirstRun(FirstRunSettings settings, string language)
    {
        var previous = FirstRun;
        FirstRun = settings;
        if (WriteShellPreferences(language))
        {
            if (language != CurrentLanguage) ApplyLanguage(language, false);
            return true;
        }
        FirstRun = previous;
        return false;
    }
    private Core.EditingGuidePreferences _editingGuideVisibility = new();
    private System.Collections.Generic.Dictionary<string, int> _templateOrientations = new(StringComparer.Ordinal);
    public RecentFileService RecentFiles { get; } = new();
    internal FileBrowserWindowSize FileBrowserSize { get; private set; } = new();
    internal bool Studio3dEnabled { get; private set; }
    internal void SetStudio3dEnabled(bool enabled)
    {
        if (Studio3dEnabled == enabled) return;
        Studio3dEnabled = enabled;
        SaveShellPreferences();
    }

    internal System.Collections.Generic.IReadOnlyList<DockSide> HiddenDockSides { get; private set; } = Array.Empty<DockSide>();
    internal void SetHiddenDockSides(System.Collections.Generic.IReadOnlyList<DockSide> sides)
    {
        if(HiddenDockSides.Order().SequenceEqual(sides.Order()))return;
        HiddenDockSides=sides.ToArray();SaveShellPreferences();
    }
    internal void SaveFileBrowserSize(double width, double height)
    {
        FileBrowserSize = FileBrowserWindowSize.Normalize(new(width, height));
        SaveShellPreferences();
    }
    public DocumentBackgroundMode DocumentBackground { get; private set; } = DocumentBackgroundMode.Auto;
    internal void SetDocumentBackground(DocumentBackgroundMode mode)
    {
        DocumentBackground = mode;
        SaveShellPreferences();
    }
    public IThemeService ThemeService { get; private set; } = null!;
    public UserFontLibraryService UserFontLibrary { get; private set; } = null!;
    public UserFontRegistry UserFontRegistry { get; private set; } = null!;

    public override void Initialize()
    {
        WorkshopTiming.Startup?.Mark("platform");
        AvaloniaXamlLoader.Load(this);
        WorkshopTiming.Startup?.Mark("xaml");
        var preferencesPath = Path.Combine(
            CandidatePaths.DataDirectory,
            "OpenDarkLivery.Candidate",
            "ui-preferences.json");
        var fresh = Program.FreshProfileAtLaunch ?? FirstRunInventory.IsFreshProfile(CandidatePaths.DataDirectory);
        ThemeService = new ThemeService(
            new JsonThemePreferenceStore(preferencesPath),
            ApplyTheme);
        _shellPreferences=new ShellPreferenceStore(Path.Combine(CandidatePaths.DataDirectory,"OpenDarkLivery.Candidate","shell-preferences.json"));
        var shell=_shellPreferences.Load();
        FirstRun = shell.FirstRun ?? (fresh ? new(FirstRunState.NeverPresented, [], new()) : null);
        DocumentBackground = shell.DocumentBackground;
        FileBrowserSize = FileBrowserWindowSize.Normalize(shell.FileBrowser);
        HiddenDockSides=shell.HiddenDockSides??Array.Empty<DockSide>();
        _templateOrientations = shell.TemplateOrientations ?? new(StringComparer.Ordinal);
#if ODL_STUDIO_3D
        Studio3dEnabled = DesktopExtensionStartup.Active != null || shell.Studio3dEnabled;
#endif
        _editingGuideVisibility = shell.EditingGuides ?? new();
        RecentFiles.Load(shell.RecentFiles,shell.RecentProjects);
        RecentFiles.Changed += SaveShellPreferences;
        RememberRecent=ColorsPanelControl.Settings.Read().Remember;
        if(RememberRecent)foreach(var color in shell.RecentColors.Reverse())CompactColorPickerControl.RecentColors.Add(color);
        CompactColorPickerControl.RecentColors.Changed+=SaveShellPreferences;
        var systemLanguage = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        SetLanguage(fresh && LanguageFiles.ContainsKey(systemLanguage) ? systemLanguage : shell.Language);
        WorkshopTiming.Startup?.Mark("preferences");
    }

    private void ApplyTheme(ThemeMode mode)
    {
        RequestedThemeVariant = mode switch
        {
            ThemeMode.Light => ThemeVariant.Light,
            ThemeMode.RallyDark => ThemeVariant.Dark,
            ThemeMode.Sport => SportTheme,
            _ => ResolveSystemTheme(PlatformSettings?.GetColorValues())
        };
    }

    private static ThemeVariant ResolveSystemTheme(PlatformColorValues? colors) =>
        colors?.ThemeVariant == PlatformThemeVariant.Dark ? ThemeVariant.Dark : ThemeVariant.Light;

    private void OnPlatformColorsChanged(object? sender, PlatformColorValues colors)
    {
        if (ThemeService.CurrentMode == ThemeMode.System)
            RequestedThemeVariant = ResolveSystemTheme(colors);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ThemeService is not null && PlatformSettings is { } settings)
        {
            settings.ColorValuesChanged += OnPlatformColorsChanged;
            if (ApplicationLifetime is IControlledApplicationLifetime lifetime)
                lifetime.Exit += (_, _) => settings.ColorValuesChanged -= OnPlatformColorsChanged;
        }

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            UserFontLibrary = new UserFontLibraryService(
                UserFontLibraryService.DefaultLibraryDirectory(), new AvaloniaUserFontInspector());
            foreach (var diagnostic in UserFontLibrary.Diagnostics)
                Console.Error.WriteLine($"Bibliothèque de polices ODG : {diagnostic}");
            UserFontRegistry = new UserFontRegistry(UserFontLibrary);
            TextFontResolver.Configure(UserFontRegistry);
            desktop.Exit += (_, _) =>
            {
                OpenDarkLivery.Candidate.Views.FilePreviewControl.ShutdownSharedService();
                UserFontRegistry.Dispose();
            };
            WorkshopTiming.Startup?.Mark("fonts");
            var window = new MainWindow();
            if (System.OperatingSystem.IsWindows())
            {
                using var icon = typeof(App).Assembly.GetManifestResourceStream("ODL.Application.ico");
                if (icon != null) window.Icon = new Avalonia.Controls.WindowIcon(icon);
            }
            WorkshopTiming.Startup?.Mark("window");
            desktop.MainWindow = window.CreateDesktopFrame();
#if ODL_STUDIO_PRODUCT
            if (desktop.Args is ["--models"])
                desktop.MainWindow.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => window.ShowStudioLibrary());
#endif
            if (FirstRun?.State == FirstRunState.NeverPresented && desktop.Args is not { Length: > 0 })
                desktop.MainWindow.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(window.OpenFirstRun);
            if (desktop.MainWindow != window) desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
#if ODL_STUDIO_3D
            window.SetConnectStartupArguments(desktop.Args);
#endif
        }

        base.OnFrameworkInitializationCompleted();
    }

    public static void SetLanguage(string culture) => ApplyLanguage(culture, true);
    private static void ApplyLanguage(string culture, bool persist)
    {
        if (!LanguageFiles.ContainsKey(culture))
            return;

        _currentLanguage = culture;
        if(Current is App app)
        {
            foreach(var resource in app.Resources.MergedDictionaries.OfType<Avalonia.Markup.Xaml.Styling.ResourceInclude>().Where(r=>r.Source?.OriginalString.Contains("/Strings.")==true).ToArray())
                app.Resources.MergedDictionaries.Remove(resource);
            app.Resources.MergedDictionaries.Add(new Avalonia.Markup.Xaml.Styling.ResourceInclude(new Uri($"avares://{typeof(App).Assembly.GetName().Name}/")) { Source=new Uri($"avares://{typeof(App).Assembly.GetName().Name}/{LanguageFiles[culture]}") });
        }
        if (persist) SaveShellPreferences();
        if (Current is App current) current._languageChanged?.Invoke();
    }
    internal static bool RememberRecent=true;
    internal static void SaveShellPreferences()
    {
        if (Current is App app) app.WriteShellPreferences();
    }
    private bool WriteShellPreferences(string? language = null) =>
        _shellPreferences?.Save(new(language ?? _currentLanguage, RememberRecent?CompactColorPickerControl.RecentColors.Colors.ToArray():[],
            _editingGuideVisibility, RecentFiles.Files, DocumentBackground, FileBrowserSize,
            HiddenDockSides, _templateOrientations, Studio3dEnabled, RecentFiles.Details, FirstRun)) == true;

    internal int TemplateOrientation(string key) => _templateOrientations.TryGetValue(key, out var turns) ? turns : 0;

    internal void RememberTemplateOrientation(string key, int turns)
    {
        if (TemplateOrientation(key) == turns) return;
        if (turns == 0) _templateOrientations.Remove(key);
        else _templateOrientations[key] = turns;
        SaveShellPreferences();
    }
    internal static void LoadEditingGuideVisibility(Core.EditingGuidePreferences target)
    {
        if (Current is App app) target.CopyVisibilityFrom(app._editingGuideVisibility);
    }
    internal static void SaveEditingGuideVisibility(Core.EditingGuidePreferences source)
    {
        if (Current is not App app) return;
        app._editingGuideVisibility.CopyVisibilityFrom(source);
        SaveShellPreferences();
    }

    public static string[] GetAvailableLanguages()
    {
        return new[] { "fr", "en", "de", "es", "it", "pt", "nl", "pl", "ja", "zh" };
    }

    public static string GetLanguageDisplayName(string code)
    {
        return code switch
        {
            "fr" => "Français",
            "en" => "English",
            "de" => "Deutsch",
            "es" => "Espanol",
            "it" => "Italiano",
            "pt" => "Portugues",
            "nl" => "Nederlands",
            "pl" => "Polski",
            "ja" => "日本语",
            "zh" => "中文",
            _ => code
        };
    }
}
