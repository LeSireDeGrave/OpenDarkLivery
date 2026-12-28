// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using ShapePath = Avalonia.Controls.Shapes.Path;
using Rectangle = Avalonia.Controls.Shapes.Rectangle;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private FirstRunWindow? firstRunWindow;
    private void OnFirstRun(object? sender, RoutedEventArgs e) => OpenFirstRun();
    internal async void OpenFirstRun()
    {
        if (firstRunWindow != null) { firstRunWindow.Activate(); return; }
        var dialog = firstRunWindow = new FirstRunWindow(this, (App)Application.Current!);
        try { await dialog.ShowDialog(DesktopFrame); }
        finally { firstRunWindow = null; }
        switch (dialog.Destination)
        {
            case "create": BeginWorkshopCreation(false, dialog.SingleGame); break;
            case "free": await (_workshopEditorOpened ? NewWorkshopTab() : this).NewProjectAsync(); break;
            case "help": ShowCreatorHelp(); break;
            case "home": ActivateHome(); break;
#if ODL_STUDIO_PRODUCT
            case "models": ShowStudioLibrary(); break;
#endif
        }
    }

    private sealed partial class FirstRunWindow : Window
    {
        private readonly App app;
        private readonly LiveryGameProfile[] games = [.. LiveryGames.Profiles.Where(g => g.Id != "iracing")];
        private readonly Dictionary<string,string> roots;
        private readonly HashSet<string> selected;
        private readonly HashSet<string> valid = new();
        private readonly Dictionary<string,FirstRunInventory> inventories = new();
        private readonly Dictionary<string,string> issues = new();
        private readonly StackPanel rail = new() { Spacing = 10, Margin = new Thickness(14,24) };
        private readonly StackPanel body = new() { Spacing = 14, Margin = new Thickness(24,18) };
        private readonly StackPanel footer = new() { Spacing = 4, Margin = new Thickness(14,6) };
        private readonly ScrollViewer scroll = new();
        private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap };
        private readonly Grid shell = new() { ColumnDefinitions = new("170,*"), RowDefinitions = new("*,Auto") };
        private readonly ProgressBar progress = new() { IsIndeterminate = true, Height = 5, Width = 196 };
        private readonly StackPanel activity = new() { HorizontalAlignment=HorizontalAlignment.Center,Spacing=3 };
        private readonly MainWindow host;
        private CancellationTokenSource? work;
        private string language;
        private ThemeMode theme;
        private ResourceInclude strings = null!;
        private int step;
        private bool scanned, closed, committed;
        private string? details;
        private readonly HashSet<string> choicesTouched = new();
        private readonly string[] stages = ["Welcome","Games","Resources","Done"];
        internal string? Destination { get; private set; }
        internal LiveryGameProfile? SingleGame => selected.Count == 1
            ? games.FirstOrDefault(g => selected.Contains(g.Id) && g.Id != "iracing") : null;

        internal FirstRunWindow(MainWindow host, App app)
        {
            this.host = host;
            this.app = app;
            var settings = app.FirstRun;
            roots = new(settings?.Roots ?? new());
            selected = new(settings?.Selected ?? []);
            selected.Remove("iracing");
            if (settings?.State == FirstRunState.Completed) choicesTouched.UnionWith(games.Select(g => g.Id));
            language = App.CurrentLanguage;
            theme = app.ThemeService.CurrentMode;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            CanResize = true;
            var screen = host.DesktopFrame.Screens.ScreenFromWindow(host.DesktopFrame);
            Width = Math.Min(1040, screen == null ? 1040 : screen.WorkingArea.Width / screen.Scaling - 32);
            Height = Math.Min(720, screen == null ? 720 : screen.WorkingArea.Height / screen.Scaling - 40);
            MinWidth = Math.Min(520, Width);
            MinHeight = Math.Min(360, Height);
            Icon = host.DesktopFrame.Icon;
            var resourceBase = new Uri($"avares://{typeof(App).Assembly.GetName().Name}/");
            Resources.MergedDictionaries.Add(new ResourceInclude(resourceBase) {
                Source = new Uri(resourceBase,"Resources/WorkshopBrand.axaml") });
            KeyDown += (_,e)=>{
                if(e.Key==Avalonia.Input.Key.F1){ ShowStepHelp(); e.Handled=true; }
                if(e.Key==Avalonia.Input.Key.Escape){ if(work!=null)work.Cancel();else Close();e.Handled=true; }
            };
            Bind(BackgroundProperty,new DynamicResourceExtension("PanelBackground"));
            var sidebar = new Border { Child = rail };
            sidebar.Bind(BackgroundProperty,new DynamicResourceExtension("ButtonBackground"));
            Grid.SetRowSpan(sidebar,2);
            shell.Children.Add(sidebar);
            scroll.Content = body;
            Put(shell,scroll,1,0);
            Put(shell,footer,1,1);
            Content = shell;
            SizeChanged += (_,_) => shell.ColumnDefinitions[0].Width = new GridLength(Bounds.Width < 680 ? 104 : 170);
            Closed += (_,_) => { closed = true; work?.Cancel(); };
            PreviewLanguage();
            PreviewTheme();
            Render();
        }

        private void PreviewLanguage()
        {
            var uri = new Uri($"avares://{typeof(App).Assembly.GetName().Name}/");
            strings = new ResourceInclude(uri) { Source = new Uri(uri, $"Resources/Strings.{language}.axaml") };
            Title = T("Title");
        }
        private void PreviewTheme() => RequestedThemeVariant = theme switch
        {
            ThemeMode.Light => ThemeVariant.Light, ThemeMode.Sport => App.SportTheme,
            ThemeMode.RallyDark => ThemeVariant.Dark,
            _ => app.PlatformSettings?.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Dark
                ? ThemeVariant.Dark : ThemeVariant.Light
        };
        private string T(string key) => strings.TryGetResource("FirstRun."+key,null,out var value)
            && value is string label ? label : "OpenDarkLivery";
        private static void Put(Grid grid, Control control, int column, int row)
        {
            Grid.SetColumn(control,column); Grid.SetRow(control,row); grid.Children.Add(control);
        }
        private static Rectangle Logo(double width, double height)
        {
            var logo = new Rectangle { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Left };
            logo.Bind(Rectangle.FillProperty,new DynamicResourceExtension("WorkshopBrandFull"));
            return logo;
        }
        private Button ActionButton(string key, Action action, bool primary = false)
            => WorkshopButton(T(key),action,primary);
        private static Border Card(Control content, int padding)
        {
            var card=WorkshopPanel(content,padding);
            card.BorderThickness=new Thickness(1);
            card.Bind(Border.BorderBrushProperty,new DynamicResourceExtension("BorderBrush"));
            card.Bind(Border.BackgroundProperty,new DynamicResourceExtension("ButtonBackground"));
            return card;
        }
        private void Render()
        {
            rail.Children.Clear(); body.Children.Clear(); footer.Children.Clear();
            rail.Children.Add(Logo(78,36));
            for (int i = 0; i < stages.Length; i++)
            {
                var item = WorkshopHeading((i < step ? "✓" : (i+1).ToString()) + "   " + T(stages[i]),15);
                item.Margin = new Thickness(0,7);
                if (i == step) item.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("AccentBrush"));
                rail.Children.Add(item);
            }
            var help = WorkshopButton("?", ShowStepHelp);
            ToolTip.SetTip(help,T("HelpTip"));
            AutomationProperties.SetName(help,T("HelpTip"));
            rail.Children.Add(help);
            var heading = new[] { "Greeting","YourGames","Prepare","Ready" };
            body.Children.Add(WorkshopHeading(T(heading[step]),30));
            if (step == 0) Welcome();
            if (step == 1) GameCards();
            if (step == 2) ResourcesPage();
            if (step == 3) SummaryPage();
            footer.Children.Add(message);
            footer.Children.Add(activity);
            var actions = LiveryRow();
            if (work != null) actions.Children.Add(ActionButton("Cancel",()=>work?.Cancel()));
            else
            {
                if (step is 1 or 2) actions.Children.Add(ActionButton("Back",()=>Go(step-1)));
                if (step == 0) actions.Children.Add(ActionButton("Skip",()=>Save(true)));
                if (step == 1) actions.Children.Add(ActionButton("Without",()=>{
                    selected.Clear(); choicesTouched.UnionWith(games.Select(g=>g.Id)); Go(2);
                }));
                if (step < 3) actions.Children.Add(ActionButton(step switch {0=>"Configure",1=>"Next",_=>"Finish"},
                    ()=>{ if (step == 2) Save(false); else Go(step+1); },true));
                else actions.Children.Add(ActionButton("Home",()=>Leave("home")));
            }
            footer.Children.Add(actions);
            body.IsEnabled = work == null;
            message.IsVisible = work == null;
        }
        private void Welcome()
        {
            body.Children.Add(LiveryLabel(T("Subtitle")));
            var art = new Canvas { Width = 580, Height = 155 };
            void Draw(string geometry,string brush)
            {
                var path = new ShapePath { Data = Geometry.Parse(geometry) };
                path.Bind(ShapePath.FillProperty,new DynamicResourceExtension(brush));
                art.Children.Add(path);
            }
            // Original ODL silhouette. The cutouts leave room for both axles and the side air intake.
            Draw("M36,111 L55,91 139,77 211,43 Q228,35 259,36 L336,36 Q358,37 384,53 L425,70 497,75 525,88 537,106 530,118 489,119 Q486,85 457,85 Q427,85 424,119 L163,119 Q162,86 131,86 Q101,86 99,119 L43,119 Z","PrimaryTextBrush");
            Draw("M165,77 L220,47 269,43 257,71 Z M274,43 L328,43 375,65 269,71 Z","PanelBackground");
            Draw("M173,114 L274,76 306,74 238,114 Z M254,114 L361,73 376,72 299,114 Z M415,72 L418,50 486,48 491,54 430,58 428,73 Z","AccentBrush");
            foreach (var x in new[]{130,457})
            {
                void Wheel(int radius,string brush)
                {
                    var circle = new Avalonia.Controls.Shapes.Ellipse {Width=radius*2,Height=radius*2};
                    circle.Bind(Avalonia.Controls.Shapes.Ellipse.FillProperty,new DynamicResourceExtension(brush));
                    Canvas.SetLeft(circle,x-radius); Canvas.SetTop(circle,112-radius); art.Children.Add(circle);
                }
                Wheel(23,"BorderBrush"); Wheel(13,"PanelBackground"); Wheel(5,"AccentBrush");
            }
            var graphic = new Viewbox { Child = art, Height = 150, Stretch = Stretch.Uniform };
            body.Children.Add(Card(graphic,4));
            var languages = App.GetAvailableLanguages();
            var chooseLanguage = new ComboBox { ItemsSource=languages.Select(App.GetLanguageDisplayName).ToArray(),
                SelectedIndex=Array.IndexOf(languages,language) };
            chooseLanguage.SelectionChanged += (_,_)=>{
                if (chooseLanguage.SelectedIndex < 0) return;
                language=languages[chooseLanguage.SelectedIndex]; PreviewLanguage(); Render();
            };
            var modes = new[]{ThemeMode.System,ThemeMode.RallyDark,ThemeMode.Sport,ThemeMode.Light};
            var chooseTheme = new ComboBox { ItemsSource=new[]{T("System"),T("Dark"),"Sport",T("Light")},
                SelectedIndex=Array.IndexOf(modes,theme) };
            chooseTheme.SelectionChanged += (_,_)=>{
                if (chooseTheme.SelectedIndex >= 0) { theme=modes[chooseTheme.SelectedIndex]; PreviewTheme(); }
            };
            body.Children.Add(LiveryRow(Field("Language",chooseLanguage),Field("Appearance",chooseTheme)));
            body.Children.Add(LiveryLabel(T("Advice")));
        }
        private StackPanel Field(string key, Control editor)
        {
            AutomationProperties.SetName(editor,T(key));
            return new StackPanel {Spacing=4,Children={LiveryLabel(T(key)),editor}};
        }
        private void Go(int target)
        {
            step=target; details=null; message.Text=""; scroll.Offset=default; Render();
            if (target == 1 && !scanned) Detect();
            if (target == 2) Count();
        }
        private async Task Run(Func<CancellationToken,Task> operation)
        {
            if (work != null || closed) return;
            using var cancel = new CancellationTokenSource();
            var reveal=new Avalonia.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(140) };
            reveal.Tick+=(_,_)=>{
                reveal.Stop();
                if(closed || work!=cancel || cancel.IsCancellationRequested)return;
                activity.Children.Add(new FirstRunTurntable());
                activity.Children.Add(progress);
            };
            Meter();
            work=cancel; message.Text=""; Render();
            reveal.Start();
            try { await operation(cancel.Token); }
            catch (OperationCanceledException) { message.Text=T("Cancelled"); }
            catch (Exception e) { message.Text=T("Problem"); System.Diagnostics.Trace.TraceWarning("FirstRun: {0}",e.GetType().Name); }
            finally { reveal.Stop();activity.Children.Clear();work=null; if (!closed) Render(); }
        }
        private void Meter(int done=0,int total=0)
        {
            progress.IsIndeterminate=total<=0;
            if(total>0){progress.Maximum=total;progress.Value=done;}
        }
        private async void Detect() => await Run(async token=>{
            scanned=true;
            int done=0;
            Meter(0,games.Length);
            foreach (var game in games)
            {
                token.ThrowIfCancellationRequested();
                string? previous=roots.GetValueOrDefault(game.Id);
                try
                {
                    var found=await Task.Run(()=>previous != null && WorkshopCatalog.IsInstallation(game.Id,previous)
                        ? previous : WorkshopCatalog.InstalledRoot(game),token);
                    token.ThrowIfCancellationRequested();
                    if (found != null)
                    {
                        roots[game.Id]=found; valid.Add(game.Id); issues.Remove(game.Id);
                        if (!choicesTouched.Contains(game.Id)) selected.Add(game.Id);
                    }
                    else { valid.Remove(game.Id); selected.Remove(game.Id); if(previous!=null) issues[game.Id]="Invalid"; }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                { valid.Remove(game.Id); selected.Remove(game.Id); issues[game.Id]="Problem"; }
                Meter(++done,games.Length);
            }
            message.Text="";
        });
        private void GameCards()
        {
            body.Children.Add(LiveryLabel(T("SearchHint")));
            body.Children.Add(LiveryRow(ActionButton("Refresh",()=>{inventories.Clear();Detect();}),
                ActionButton("All",()=>{selected.UnionWith(valid);choicesTouched.UnionWith(valid);Render();}),
                ActionButton("None",()=>{selected.Clear();choicesTouched.UnionWith(games.Select(g=>g.Id));Render();})));
            var grid=new UniformGrid { Columns=2 };
            grid.SizeChanged+=(_,e)=>grid.Columns=e.NewSize.Width<535 ? 1 : 2;
            foreach(var game in games)
            {
                var check=new CheckBox { Content=game.Name, IsChecked=selected.Contains(game.Id),IsEnabled=valid.Contains(game.Id) };
                check.IsCheckedChanged+=(_,_)=>{choicesTouched.Add(game.Id);if(check.IsChecked==true)selected.Add(game.Id);else selected.Remove(game.Id);};
                var locate=ActionButton(valid.Contains(game.Id)?"Change":"Locate",async ()=>{
                    var folder=(await StorageProvider.OpenFolderPickerAsync(new(){Title=T("Locate")})).FirstOrDefault()?.TryGetLocalPath();
                    if(folder==null)return;
                    if(!WorkshopCatalog.IsInstallation(game.Id,folder)){message.Text=game.Name+" · "+T("Invalid");return;}
                    roots[game.Id]=folder; valid.Add(game.Id); selected.Add(game.Id);choicesTouched.Add(game.Id);
                    inventories.Remove(game.Id);issues.Remove(game.Id);message.Text="";Render();
                });
                var state=issues.GetValueOrDefault(game.Id)??(valid.Contains(game.Id)?"Found":"Absent");
                var panel=new StackPanel {Spacing=4, Children={Identity(game),check,LiveryLabel(T(state)),locate}};
                var card=Card(panel,12);card.Margin=new Thickness(3);
                ToolTip.SetTip(card,roots.GetValueOrDefault(game.Id)??game.Name);
                grid.Children.Add(card);
            }
            body.Children.Add(grid);body.Children.Add(LiveryLabel("iRacing · "+T("Suspended")));
            body.Children.Add(LiveryLabel(T("FreeHint")));
        }
        private static Control Identity(LiveryGameProfile game) => game.Id == "iracing" ? WorkshopHeading(game.Name,15) : SimulatorIdentity([game.Id]);
        private void Leave(string destination) { Destination=destination;Close(); }
        private void Save(bool skip)
        {
            if (work!=null || committed)return;
            var before=app.FirstRun;
            var preserved = before?.Selected?.Where(id => id == "iracing") ?? Enumerable.Empty<string>();
            var settings=skip ? before is {State:FirstRunState.Completed} ? before :
                new FirstRunSettings(FirstRunState.Skipped,before?.Selected??[],before?.Roots??new())
                : new FirstRunSettings(FirstRunState.Completed,selected.Where(valid.Contains).Concat(preserved).ToArray(),new(roots));
            var priorTheme=app.ThemeService.CurrentMode;
            try
            {
                if(!skip)app.ThemeService.SetMode(theme);
                if(!app.SaveFirstRun(settings,skip ? App.CurrentLanguage : language))
                {
                    if(!skip)app.ThemeService.SetMode(priorTheme);
                    message.Text=T("SaveFailed");return;
                }
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            {message.Text=T("SaveFailed");return;}
            if(!skip && inventories.GetValueOrDefault("ac")?.Garage is {} garage)AcGarage.UseInventory(garage);
            committed=true;
            if(skip)Leave("home");else Go(3);
        }
    }
}
