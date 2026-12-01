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
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class App : Application
{
    public static readonly ThemeVariant SportTheme = new("Sport", ThemeVariant.Dark);
    private static string _currentLanguage = "fr";
    private static readonly Dictionary<string, string> LanguageFiles = new()
    {
        { "fr", "avares://OpenDarkLivery.Candidate/Resources/Strings.fr.axaml" },
        { "en", "avares://OpenDarkLivery.Candidate/Resources/Strings.en.axaml" },
        { "de", "avares://OpenDarkLivery.Candidate/Resources/Strings.de.axaml" },
        { "es", "avares://OpenDarkLivery.Candidate/Resources/Strings.es.axaml" },
        { "it", "avares://OpenDarkLivery.Candidate/Resources/Strings.it.axaml" },
        { "pt", "avares://OpenDarkLivery.Candidate/Resources/Strings.pt.axaml" },
        { "nl", "avares://OpenDarkLivery.Candidate/Resources/Strings.nl.axaml" },
        { "pl", "avares://OpenDarkLivery.Candidate/Resources/Strings.pl.axaml" },
        { "ja", "avares://OpenDarkLivery.Candidate/Resources/Strings.ja.axaml" },
        { "zh", "avares://OpenDarkLivery.Candidate/Resources/Strings.zh.axaml" }
    };

    public static string CurrentLanguage => _currentLanguage;
    public static event Action? LanguageChanged;
    private static ShellPreferenceStore? _shellPreferences;
    private Core.EditingGuidePreferences _editingGuideVisibility = new();
    public RecentFileService RecentFiles { get; } = new();
    internal FileBrowserWindowSize FileBrowserSize { get; private set; } = new();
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
        AvaloniaXamlLoader.Load(this);
        var preferencesPath = Path.Combine(
            CandidatePaths.DataDirectory,
            "OpenDarkLivery.Candidate",
            "ui-preferences.json");
        ThemeService = new ThemeService(
            new JsonThemePreferenceStore(preferencesPath),
            ApplyTheme);
        _shellPreferences=new ShellPreferenceStore(Path.Combine(CandidatePaths.DataDirectory,"OpenDarkLivery.Candidate","shell-preferences.json"));
        var shell=_shellPreferences.Load();
        DocumentBackground = shell.DocumentBackground;
        FileBrowserSize = FileBrowserWindowSize.Normalize(shell.FileBrowser);
        HiddenDockSides=shell.HiddenDockSides??Array.Empty<DockSide>();
        _editingGuideVisibility = shell.EditingGuides ?? new();
        RecentFiles.Load(shell.RecentFiles);
        RecentFiles.Changed += SaveShellPreferences;
        foreach(var color in shell.RecentColors.Reverse())CompactColorPickerControl.RecentColors.Add(color);
        CompactColorPickerControl.RecentColors.Changed+=SaveShellPreferences;
        SetLanguage(shell.Language);
    }

    private void ApplyTheme(ThemeMode mode)
    {
        RequestedThemeVariant = mode switch
        {
            ThemeMode.Light => ThemeVariant.Light,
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
            var window = new MainWindow();
            desktop.MainWindow = window;
            window.SetConnectStartupArguments(desktop.Args);
        }

        base.OnFrameworkInitializationCompleted();
    }

    public static void SetLanguage(string culture)
    {
        if (!LanguageFiles.ContainsKey(culture))
            return;

        _currentLanguage = culture;
        if(Current is App app)
        {
            foreach(var resource in app.Resources.MergedDictionaries.OfType<Avalonia.Markup.Xaml.Styling.ResourceInclude>().Where(r=>r.Source?.OriginalString.Contains("/Strings.")==true).ToArray())
                app.Resources.MergedDictionaries.Remove(resource);
            app.Resources.MergedDictionaries.Add(new Avalonia.Markup.Xaml.Styling.ResourceInclude(new Uri("avares://OpenDarkLivery.Candidate/")) { Source=new Uri(LanguageFiles[culture]) });
        }
        SaveShellPreferences();LanguageChanged?.Invoke();
    }
    private static void SaveShellPreferences()=>_shellPreferences?.Save(new(_currentLanguage,CompactColorPickerControl.RecentColors.Colors.ToArray(), (Current as App)?._editingGuideVisibility, (Current as App)?.RecentFiles.Files, (Current as App)?.DocumentBackground ?? DocumentBackgroundMode.Auto, (Current as App)?.FileBrowserSize, (Current as App)?.HiddenDockSides));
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
