// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Shared presentation contract; import, geometry and command policies stay with callers.</summary>
public static class WindowUx
{
    internal static readonly IDataTemplate WrappedChoice = new FuncDataTemplate<string>((value, _) =>
        new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap });

    public static string Text(string key) => Application.Current?.TryGetResource(key, null, out var value) == true
        ? value?.ToString() ?? key : key;
    public static string Format(string key, params object[] values) => string.Format(CultureInfo.CurrentCulture, Text(key), values);
    public static TextBlock Label(string key)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        text.Bind(TextBlock.TextProperty, new DynamicResourceExtension(key));
        return text;
    }
    public static Button Action(string key, string? name = null, bool isDefault = false, bool isCancel = false)
    {
        var button = new Button { Name = name, IsDefault = isDefault, IsCancel = isCancel, ContentTemplate = WrappedChoice };
        button.Bind(ContentControl.ContentProperty, new DynamicResourceExtension(key));
        return button;
    }
    public static ComboBox Choice(string name, params string[] keys) => new()
    {
        Name = name, ItemsSource = keys.Select(Text).ToArray(), SelectedIndex = 0,
        HorizontalAlignment = HorizontalAlignment.Stretch, ItemTemplate = WrappedChoice
    };
    public static Control Heading(string labelKey, string helpKey)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        row.Children.Add(Label(labelKey));
        var help = new ContextHelpButton { HelpKey = helpKey };
        Grid.SetColumn(help, 1); row.Children.Add(help);
        return row;
    }
    public static Window Dialog(string titleKey, double width = 520)
    {
        var window = new Window { Width = width, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window.Bind(Window.TitleProperty, new DynamicResourceExtension(titleKey));
        return window;
    }

    /// <summary>Convert legacy dialog content to the common scrollable body and visible actions.</summary>
    public static void Prepare(Window window,bool constrainChoices=true)
    {
        if (window.Classes.Contains("od-window")) return;
        window.Classes.Add("od-window");
        window.Bind(Window.BackgroundProperty, new DynamicResourceExtension("PanelBackground"));
        window.Bind(TemplatedControl.ForegroundProperty, new DynamicResourceExtension("PrimaryTextBrush"));
        window.CanResize = true;
        window.MinWidth = Math.Min(double.IsNaN(window.Width) ? 360 : window.Width, window.MinWidth > 0 ? window.MinWidth : 360);
        if (window.MinHeight <= 0) window.MinHeight = 160;
        // Explicit dimensions describe the expected presentation, including asynchronous content.
        // Keep them; legacy content-only dialogs are measured once when opened.
        if (!double.IsFinite(window.Height) || window.Height <= 0)
            window.SizeToContent = SizeToContent.Height;
        if (window.Content is StackPanel body)
        {
            window.Content = null; // A control must leave its old logical parent before reparenting.
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            if (body.Children.LastOrDefault() is Panel buttons && buttons.Children.Count > 0 && buttons.Children.All(c => c is Button))
            {
                body.Children.Remove(buttons);
                foreach (var button in buttons.Children.ToArray()) { buttons.Children.Remove(button); actions.Children.Add(button); }
            }
            else
            {
                var trailing = body.Children.Reverse().TakeWhile(c => c is Button).Reverse().ToArray();
                foreach (var button in trailing) { body.Children.Remove(button); actions.Children.Add(button); }
            }
            var margin = body.Margin; body.Margin = default;
            var shell = new Grid { Margin = margin, RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 16 };
            shell.Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            if (actions.Children.Count > 0) { Grid.SetRow(actions, 1); shell.Children.Add(actions); }
            window.Content = shell;
        }
        Localize(window);
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            var help = window.GetLogicalDescendants().OfType<ContextHelpButton>()
                .Select(b => b.Flyout).OfType<Flyout>().FirstOrDefault(f => f.IsOpen);
            if (help is null) return;
            help.Hide(); e.Handled = true;
        }, RoutingStrategies.Tunnel);
        var textLimits = new Dictionary<TextBlock, double>();
        void FitChoices()
        {
            // Responsive palettes constrain their own columns. Reapplying
            // legacy per-window caps to reused controls would capture a prior
            // window's derived MaxWidth as an intrinsic limit on reopening.
            if(!constrainChoices)return;
            var width = Math.Max(100, window.ClientSize.Width - 48);
            foreach (var button in window.GetLogicalDescendants().OfType<Button>())
                if (button.Content is string) button.MaxWidth = width;
            foreach (var combo in window.GetLogicalDescendants().OfType<ComboBox>()) combo.MaxWidth = width;
            foreach (var text in window.GetLogicalDescendants().OfType<TextBlock>())
            {
                text.TextWrapping = TextWrapping.Wrap;
                if (!textLimits.TryGetValue(text, out var limit)) textLimits[text] = limit = text.MaxWidth;
                text.MaxWidth = Math.Min(limit, width);
            }
        }
        window.SizeChanged += (_, _) => FitChoices();
        window.Opened += (_, _) =>
        {
            // A caller may finish and close synchronously during Opened (for
            // example, an invalid CDR). Do not query its disposed native handle.
            if (!window.IsVisible) return;
            foreach (var button in window.GetLogicalDescendants().OfType<Button>())
            {
                if (button is ContextHelpButton) continue;
                if (button.GetLogicalAncestors().OfType<NumericStepperControl>().Any()) continue;
                if (button.Content is string) button.ContentTemplate ??= WrappedChoice;
                button.MinHeight = 32; button.Margin = new Thickness(3);
                if (button.Content is string caption && (caption == Text("Action.Cancel") || caption == Text("Action.Close"))) button.IsCancel = true;
            }
            FitChoices();
            // Apply shared metrics before the one-time size is frozen. Otherwise the
            // actions' margins can steal space from a legacy scroll viewer's help buttons.
            window.UpdateLayout();
            FitToWorkArea(window, window.Owner as Window);
        };
    }

    /// <summary>Fit once on opening/detaching, never in response to a user's move or resize.</summary>
    public static void FitToWorkArea(Window window, Window? owner = null,
        OperationPalettePlacement? saved = null, PixelRect? selection = null, Size? preferred = null)
    {
        var screens = window.Screens;
        var screen = screens.All.FirstOrDefault(s => saved != null && s.WorkingArea.Contains(new PixelPoint(saved.X, saved.Y)))
            ?? (selection is { } target ? screens.ScreenFromPoint(new PixelPoint(target.X + target.Width / 2, target.Y + target.Height / 2)) : null)
            ?? screens.ScreenFromWindow(owner ?? window) ?? screens.Primary;
        var size = preferred ?? new Size(double.IsFinite(window.Width) ? window.Width : Math.Max(240, window.ClientSize.Width),
            double.IsFinite(window.Height) ? window.Height : Math.Max(160, window.ClientSize.Height));
        if (screen is null) { window.SizeToContent = SizeToContent.Manual; window.Width = size.Width; window.Height = size.Height; return; }
        var fit = OperationWindowPlacement.Fit(screen.WorkingArea, screen.Scaling, size,
            new Size(window.MinWidth, window.MinHeight), saved, selection);
        window.MinWidth = Math.Min(window.MinWidth, fit.ClientSize.Width);
        window.MinHeight = Math.Min(window.MinHeight, fit.ClientSize.Height);
        window.MaxWidth = Math.Max(window.MinWidth, screen.WorkingArea.Width / screen.Scaling - 16);
        window.MaxHeight = Math.Max(window.MinHeight, screen.WorkingArea.Height / screen.Scaling - 52);
        window.SizeToContent = SizeToContent.Manual;
        window.Width = fit.ClientSize.Width; window.Height = fit.ClientSize.Height;
        // Ordinary dialogs keep the compositor's initial placement, fitted if needed.
        var position = saved != null || selection != null ? fit.Position : OperationWindowPlacement.Fit(
            screen.WorkingArea, screen.Scaling, fit.ClientSize, new Size(window.MinWidth, window.MinHeight),
            new OperationPalettePlacement(window.Position.X, window.Position.Y, window.Width, window.Height)).Position;
        window.Position = position;
    }

    internal static void Localize(Control root)
    {
        foreach (var control in root.GetLogicalDescendants().OfType<Control>().Prepend(root))
        {
            if (control is ComboBoxItem { Tag: OpenDarkLivery.Candidate.Core.ILayer } ||
                control.GetLogicalAncestors().OfType<ComboBoxItem>().Any(i => i.Tag is OpenDarkLivery.Candidate.Core.ILayer) ||
                control.GetLogicalAncestors().OfType<ComboBox>().Any(c => c.Name is "DxfExportLayer" or "SvgExportLayer" or "RasterExportLayer")) continue;
            if (control is TextBlock text && text.Text is { } source && WindowUxTranslations.Keys.TryGetValue(source, out var key))
            { text.TextWrapping = TextWrapping.Wrap; text.Bind(TextBlock.TextProperty, new DynamicResourceExtension(key)); }
            if (control is ContentControl content && control is not ComboBoxItem { Tag: OpenDarkLivery.Candidate.Core.ILayer } &&
                content.Content is string caption && WindowUxTranslations.Keys.TryGetValue(caption, out key))
                content.Bind(ContentControl.ContentProperty, new DynamicResourceExtension(key));
            if (control is Window window && window.Title is { } title && WindowUxTranslations.Keys.TryGetValue(title, out key))
                window.Bind(Window.TitleProperty, new DynamicResourceExtension(key));
            if (control is ComboBox combo)
            {
                if (combo.ItemsSource is string[] strings)
                {
                    combo.ItemTemplate ??= WrappedChoice;
                    // Layer names are user data, even when they happen to match
                    // a caption such as "Document" or "Calque".
                    if (combo.Name is "DxfExportLayer" or "SvgExportLayer" or "RasterExportLayer") continue;
                    var localized = strings.Select(s => WindowUxTranslations.Keys.TryGetValue(s, out var k) ? Text(k) : s).ToArray();
                    if (!strings.SequenceEqual(localized))
                    {
                        var selected = combo.SelectedIndex;
                        combo.ItemsSource = localized;
                        combo.SelectedIndex = selected;
                    }
                }
            }
        }
    }
}

/// <summary>Click or keyboard opens readable, wrapping help; no dependency on pointer hover.</summary>
public sealed class ContextHelpButton : Button
{
    protected override Type StyleKeyOverride => typeof(Button);
    public static readonly StyledProperty<string> HelpKeyProperty = AvaloniaProperty.Register<ContextHelpButton, string>(nameof(HelpKey), "");
    public string HelpKey { get => GetValue(HelpKeyProperty); set => SetValue(HelpKeyProperty, value); }
    public ContextHelpButton()
    {
        Content = "?"; MinWidth = 28; MinHeight = 28; Padding = new Thickness(4, 0);
        VerticalAlignment = VerticalAlignment.Center;
        Bind(AutomationProperties.NameProperty, new DynamicResourceExtension("Window.Help"));
        PropertyChanged += (_, e) =>
        {
            if (e.Property != HelpKeyProperty) return;
            var help = WindowUx.Label(HelpKey); help.MaxWidth = 340;
            var surface = new Border { Padding = new Thickness(12), Child = new ScrollViewer { Content = help, MaxHeight = 320, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
            surface.Bind(Border.BackgroundProperty, new DynamicResourceExtension("PanelBackground"));
            help.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("PrimaryTextBrush"));
            Flyout = new Flyout { Content = surface };
        };
    }
}
