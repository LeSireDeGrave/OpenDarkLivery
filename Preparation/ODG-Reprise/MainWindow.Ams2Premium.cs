// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    // All colours follow the active ODL palette, including changes while the guide is open.
    private sealed class Ams2Page
    {
        private readonly MainWindow owner;
        internal readonly Window Dialog;
        internal readonly StackPanel Content = new() { Spacing = 10 };
        internal readonly TextBlock Notice = LiveryLabel("");
        internal readonly TextBlock Status = LiveryLabel("");
        internal readonly Button Back = LiveryButton("Retour", () => { });
        internal readonly Button Next = WorkshopButton("Continuer", () => { }, major: true);
        internal readonly Button Close;
        internal Action? Manual;
        internal readonly TextBlock Vehicle;
        internal readonly Grid Actions = new() { ColumnDefinitions = new("Auto,*,Auto,Auto") };
        internal readonly ScrollViewer Scroll;
        private readonly Button info = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(9), HorizontalAlignment = HorizontalAlignment.Right };
        private readonly StackPanel details = new() { Spacing = 6, IsVisible = false };
        private readonly Grid steps = new() { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 6 };
        private readonly StackPanel header;
        private readonly StackPanel footer;
        private readonly StackPanel body;
        private double fitted;
        private bool scheduled;

        internal Ams2Page(MainWindow owner, string vehicle, string game = "Automobilista 2", string prefix = "Ams2")
        {
            this.owner = owner;
            Dialog = LiveryDialog("Installer ma livrée", out body);
            var screen = owner.Screens.ScreenFromWindow(owner);
            Dialog.MinWidth = 510;
            Dialog.Width = screen == null ? 760 : Math.Clamp(screen.WorkingArea.Width / screen.Scaling - 48, 510, 760);
            Dialog.MinHeight = 330;
            Dialog.Height = 460;
            Close = LiveryButton("Annuler", () => Dialog.Close(false));
            var manual = Link("Mode manuel", "Accéder aux réglages d’installation et aux sauvegardes.", () => { if (Manual != null) Manual(); else Dialog.Close(true); });
            Next.Name = prefix + "GuideNext";
            Next.MinHeight = 42;
            Next.Padding = new Thickness(17, 9);
            Next.FontWeight = FontWeight.SemiBold;
            Next.CornerRadius = new CornerRadius(8);
            Back.Name = prefix + "GuideBack";
            ToolTip.SetTip(Back, "Revenir sans modifier les fichiers du jeu.");
            ToolTip.SetTip(Close, "Fermer l’assistant. Les fichiers déjà installés seront conservés.");
            Actions.ColumnSpacing = 8;
            foreach (var button in new[] { Back, manual, Close, Next })
            {
                Grid.SetColumn(button, Actions.Children.Count);
                Actions.Children.Add(button);
            }
            Scroll = (ScrollViewer)Dialog.Content!;
            Dialog.Content = null;
            body.Margin = new Thickness(0, 14);
            body.Children.Add(Content);
            body.Children.Add(Notice);
            foreach (var label in new[] { Notice, Status })
            {
                label.IsVisible = false;
                label.PropertyChanged += (_, e) =>
                {
                    if (e.Property == TextBlock.TextProperty) label.IsVisible = !string.IsNullOrWhiteSpace(label.Text);
                };
                label.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("WarningBrush"));
            }
            Vehicle = Caption(game + "  ·  " + vehicle);
            var heading = Line("game", new StackPanel { Spacing = 3, Children =
            {
                WorkshopHeading("Installer ma livrée", 19), Vehicle
            }});
            info.Content = Icon("info", "SecondaryTextBrush");
            info.IsVisible = false;
            ToolTip.SetTip(info, "Afficher ou masquer les détails techniques");
            AutomationProperties.SetName(info, "Détails techniques");
            Grid.SetColumn(info, 2);
            heading.Children.Add(info);
            body.Children.Add(details);
            info.Click += (_, _) =>
            {
                details.IsVisible = !details.IsVisible;
                Fit();
                Dispatcher.UIThread.Post(() =>
                {
                    if (details.IsVisible) details.BringIntoView();
                    else Scroll.Offset = default;
                }, DispatcherPriority.Background);
            };
            header = new StackPanel { Spacing = 14, Children = { heading, steps, Rule() } };
            footer = new StackPanel { Spacing = 10, Children = { Status, Rule(), Actions } };
            var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new Thickness(22, 18, 22, 16) };
            Grid.SetRow(Scroll, 1);
            Grid.SetRow(footer, 2);
            layout.Children.Add(header);
            layout.Children.Add(Scroll);
            layout.Children.Add(footer);
            Dialog.Content = layout;
            Dialog.SizeChanged += (_, _) =>
            {
                var narrow = Dialog.Bounds.Width < 605;
                manual.Content = narrow ? "Manuel" : "Mode manuel";
                Next.Padding = new Thickness(narrow ? 8 : 17, 9);
                Actions.ColumnSpacing = narrow ? 2 : 8;
            };
        }

        internal void Fit()
        {
            if (scheduled || !Dialog.IsVisible) return;
            scheduled = true;
            Dispatcher.UIThread.Post(FitAfterLayout, DispatcherPriority.Loaded);
        }

        private void FitAfterLayout()
        {
            scheduled = false;
            if (!Dialog.IsVisible || Dialog.WindowState != WindowState.Normal
                || fitted != 0 && Math.Abs(Dialog.Height - fitted) > 2) return;
            Dialog.UpdateLayout();
            var size = new Size(Dialog.Width - 44, double.PositiveInfinity);
            header.Measure(size);
            body.Measure(size);
            footer.Measure(size);
            var screen = Dialog.Screens.ScreenFromWindow(Dialog);
            var max = screen == null || screen.WorkingArea.Height <= 0 ? 680 : Math.Clamp(screen.WorkingArea.Height / screen.Scaling - 90, 330, 700);
            var height = header.DesiredSize.Height + body.DesiredSize.Height + footer.DesiredSize.Height + 36;
            fitted = Math.Clamp(Math.Ceiling(height), 330, max);
            Dialog.Height = fitted;
        }

        internal void Details(Control? control)
        {
            details.Children.Clear();
            details.IsVisible = false;
            info.IsVisible = control != null;
            if (control != null)
            {
                details.Children.Add(Rule());
                details.Children.Add(WorkshopHeading("Détails techniques", 15));
                details.Children.Add(control);
            }
        }

        private TextBox? nameField;
        private LiveryVariant? namedVariant;

        // A committed transfer must never become an install action again because
        // a local journal, thumbnail or document metadata update failed.
        internal async System.Threading.Tasks.Task CompleteInstallation(string destination,
            Func<System.Threading.Tasks.Task> finish)
        {
            var field = nameField;
            var variant = namedVariant;
            Step(2);
            nameField = field;
            namedVariant = variant;
            Next.IsVisible = Back.IsVisible = false;
            Close.Content = "Terminer";
            Content.Children.Clear();
            Content.Children.Add(Line("ok", WorkshopHeading("Fichiers installés", 18)));
            Content.Children.Add(owner.DeliveryDestination(destination));
            Scroll.Offset = default;
            try { await finish(); }
            catch (Exception error)
            {
                Step(2);
                Next.IsVisible = Back.IsVisible = false;
                Content.Children.Clear();
                Content.Children.Add(Line("ok", WorkshopHeading("Fichiers installés", 18)));
                Content.Children.Add(owner.DeliveryDestination(destination));
                Content.Children.Add(Link("Options et sauvegardes…", "Ouvrir les options de l’installation existante.",
                    () => { if (Manual != null) Manual(); else Dialog.Close(true); }));
                Notice.Text = "Les fichiers sont installés. La finalisation locale nécessite une vérification : " + error.Message;
            }
            Fit();
        }

        internal static string RememberInstallation(Action update)
        {
            try { update(); return ""; }
            catch (Exception error)
            { return "\nFichiers installés ; mémorisation locale incomplète : " + error.Message; }
        }

        internal TextBox? EditName(Document? document, LiveryVariant? variant, string? initial = null)
        {
            if (document == null) return null;
            namedVariant = variant;
            nameField = new TextBox { Name = "InstallLiveryName", MaxLength = 80,
                Text = initial ?? variant?.LiveryName ?? document.LiveryName };
            AutomationProperties.SetName(nameField, "Nom de la livrée");
            Content.Children.Add(new StackPanel { Spacing = 4,
                Children = { LiveryLabel("Nom de la livrée"), nameField } });
            return nameField;
        }

        internal string ReadName()
        {
            var name = nameField?.Text?.Trim() ?? "";
            if (nameField != null && (name.Length is 0 or > 80 || name.Any(char.IsControl)))
            {
                nameField.Focus();
                throw new IOException("Saisissez un nom de livrée de 1 à 80 caractères.");
            }
            return name;
        }

        internal void RememberName(MainWindow owner, Document? document, string name)
        {
            if (document == null || nameField == null) return;
            var target = document == owner._deliveryCopy ? owner._deliveryOwner : document;
            if (target?.Livery is not { } p) return;
            if (namedVariant is { } v)
            {
                var index = Array.FindIndex(p.Variants, candidate => v.VariantId is { } id
                    ? candidate.VariantId == id : candidate.Name == v.Name);
                if (index < 0 || p.Variants[index].LiveryName == name) return;
                var variants = p.Variants.ToArray();
                variants[index] = variants[index] with { DisplayName = name };
                p = p with { Variants = variants };
            }
            else
            {
                if (target.LiveryName == name && p.Identity != null) return;
                var identity = p.Identity ?? new LiveryIdentity(1,name,"","","","","",null);
                p = p with { Identity = identity with { Name = name } };
            }
            UpdateLiveryMetadata(target,p,"Nom de la livrée");
        }

        internal void Step(int current)
        {
            Next.IsVisible = true;
            nameField = null;
            namedVariant = null;
            Details(null);
            steps.Children.Clear();
            foreach (var title in new[] { "1. Choisir", "2. Installer", "3. Visualiser" })
            {
                var index = steps.Children.Count;
                var text = Caption(title);
                if (index == current)
                {
                    text.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("PrimaryTextBrush"));
                    text.FontWeight = FontWeight.Bold;
                }
                var item = new StackPanel { Spacing = 6, Children = { Rule(index <= current ? "AccentBrush" : "BorderBrush", 4), text } };
                Grid.SetColumn(item, index);
                steps.Children.Add(item);
            }
        }

        private static Border Rule(string colour = "BorderBrush", int height = 1)
        {
            var rule = new Border { Height = height, CornerRadius = new CornerRadius(2) };
            rule.Bind(Border.BackgroundProperty, new DynamicResourceExtension(colour));
            return rule;
        }

        internal static TextBlock Caption(string value)
        {
            var label = LiveryLabel(value);
            label.FontSize = 14;
            label.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("SecondaryTextBrush"));
            return label;
        }

        internal static Button Link(string name, string help, Action click)
        {
            var link = LiveryButton(name, click);
            link.Background = Brushes.Transparent;
            link.BorderThickness = new Thickness(0);
            link.Padding = new Thickness(6, 8);
            ToolTip.SetTip(link, help);
            return link;
        }

        internal static Button Option(string icon, string label, string help, Action click)
        {
            var button = Link(label, help, click);
            button.Content = Line(icon, LiveryLabel(label));
            AutomationProperties.SetName(button, label);
            return button;
        }

        private static PathIcon Icon(string name, string brush)
        {
            var icon = new PathIcon { Width = 22, Height = 22, Data = Geometry.Parse(name switch
            {
                "warning" => "M12,0 A12,12 0 1 1 11.99,0 Z M12,2 A10,10 0 1 0 12.01,2 Z M11,5 H13 V14 H11 Z M11,16 H13 V18 H11 Z",
                "info" => "M12,0 A12,12 0 1 1 11.99,0 Z M12,2 A10,10 0 1 0 12.01,2 Z M11,6 H13 V8 H11 Z M11,10 H13 V18 H11 Z",
                "restore" => "M2,2 H4 V6 A10,10 0 1 1 2,14 H4 A8,8 0 1 0 5,8 H9 V10 H2 Z M11,7 H13 V12 L17,15 L16,17 L11,13 Z",
                "game" => "M6,4 H18 Q21,4 22,9 L24,18 Q23,23 19,20 L16,17 H8 L5,20 Q1,23 0,18 L2,9 Q3,4 6,4 Z M6,6 Q4,6 4,9 L2,18 Q2,20 4,18 L7,15 H17 L20,18 Q22,20 22,18 L20,9 Q20,6 18,6 Z M6,8 H8 V10 H10 V12 H8 V14 H6 V12 H4 V10 H6 Z M15,11 H17 V13 H15 Z M18,8 H20 V10 H18 Z",
                "car" => "M2,10 L5,3 H19 L22,10 H24 V20 H21 V22 H18 V20 H6 V22 H3 V20 H0 V10 Z M5,10 H19 L17.5,5 H6.5 Z M2,12 V18 H22 V12 Z M4,14 H8 V16 H4 Z M16,14 H20 V16 H16 Z",
                "image" => "M1,3 H14 V5 H3 V18 L9,12 L12,15 L15,12 L20,17 V11 H22 V22 H1 Z M5,20 H19 L15,15 L12,18 L9,15 Z M18,0 H20 V4 H24 V6 H20 V10 H18 V6 H14 V4 H18 Z M6,7 H10 V11 H6 Z",
                "shield" => "M12,0 L22,4 V11 Q21,19 12,24 Q3,19 2,11 V4 Z M12,2 L4,5 V11 Q5,18 12,21 Q19,18 20,11 V5 Z M7,11 L9,9 L11,12 L16,7 L18,9 L11,16 Z",
                _ => "M12,0 A12,12 0 1 1 11.99,0 Z M12,2 A10,10 0 1 0 12.01,2 Z M5,12 L7,10 L10,13 L17,6 L19,8 L10,17 Z"
            }) };
            icon.Bind(TemplatedControl.ForegroundProperty, new DynamicResourceExtension(brush));
            return icon;
        }

        internal static Grid Line(string name, Control text, Bitmap? image = null)
        {
            var row = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 12 };
            row.Children.Add(image == null ? Icon(name, name == "ok" ? "SuccessBrush" : name == "warning" ? "WarningBrush" : "PrimaryTextBrush")
                : new Image { Source = image, Width = 118, Height = 66, Stretch = Stretch.Uniform });
            Grid.SetColumn(text, 1);
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
            return row;
        }

        internal static Button Card(string title, string subtitle, string help, Bitmap? image, bool add = false)
        {
            var line = Line(add ? "image" : "car", new StackPanel { Spacing = 4,
                Children = { WorkshopHeading(title, 16), Caption(subtitle) } }, image);
            if (!add)
            {
                var check = Icon("ok", "SuccessBrush");
                Grid.SetColumn(check, 2);
                check.IsVisible = false;
                line.Children.Add(check);
            }
            var button = new Button { Content = line, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                MinHeight = 72, Background = Brushes.Transparent };
            Select(button, false);
            AutomationProperties.SetName(button, title + " · " + subtitle);
            ToolTip.SetTip(button, help);
            return button;
        }

        internal static void Select(Button card, bool selected)
        {
            card.BorderThickness = new Thickness(selected ? 2 : 1);
            card.Bind(TemplatedControl.BorderBrushProperty, new DynamicResourceExtension(selected ? "AccentBrush" : "BorderBrush"));
            if (card.Content is Grid { Children.Count: 3 } row) row.Children[2].IsVisible = selected;
            AutomationProperties.SetHelpText(card, selected ? "Livrée sélectionnée" : "");
        }
    }
}
