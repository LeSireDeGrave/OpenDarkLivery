// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task<IDocument?> PreparePdfImportAsync(string path, bool illustrator = false)
    {
        // A decision and an asynchronous read are required before applying anything.
        var dialog = WindowUx.Dialog(illustrator ? "Window.Illustrator" : "Window.Pdf", 560);
        dialog.Name = "PdfImportDialog";
        var status = WindowUx.Label(illustrator ? "Pdf.IllustratorReading" : "Pdf.Reading");
        status.Name = "PdfImportStatus";
        var diagnostics = new TextBlock { Name = "PdfImportDiagnostics", TextWrapping = TextWrapping.Wrap };
        var details = new Expander { Header = WindowUx.Text("Window.Details"), Content = diagnostics, IsVisible = false };
        var page = new NumericUpDown { Name = "PdfPageNumber", Minimum = 1, Maximum = 1, Value = 1, Increment = 1, FormatString = "0", IsVisible = false };
        var pageLabel = WindowUx.Label("Pdf.Page"); pageLabel.IsVisible = false;
        var mode = WindowUx.Choice("PdfImportMode", "Pdf.Edit", "Pdf.Keep");
        var explanation = WindowUx.Label("Pdf.EditDescription");
        var quality = WindowUx.Choice("PdfImageQuality", "Quality.Standard", "Quality.Good", "Quality.High", "Quality.Custom"); quality.SelectedIndex = 1;
        var qualityLabel = WindowUx.Heading("Quality.Title", "Help.Quality");
        var dpi = new NumericUpDown { Name = "PdfRasterDpi", Minimum = 1, Maximum = decimal.MaxValue, Value = 150, Increment = 25 };
        var dpiLabel = WindowUx.Label("Quality.Dpi");
        var substitute = new CheckBox { Name = "PdfAllowFontSubstitution", Content = WindowUx.Label("Pdf.ReplaceFont") };
        var substituteHeading = WindowUx.Heading("Pdf.MissingFont", "Help.PdfFont");
        var families = TextFontResolver.AvailableFamilies().ToArray();
        var substituteFamily = new AutoCompleteBox { Name = "PdfSubstituteFontFamily", ItemsSource = families, PlaceholderText = WindowUx.Text("Pdf.Automatic") };
        var updatingQuality = false;
        void UpdateMode()
        {
            var raster = mode.SelectedIndex == 1;
            explanation.Bind(TextBlock.TextProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(raster ? "Pdf.KeepDescription" : "Pdf.EditDescription"));
            quality.IsVisible = qualityLabel.IsVisible = substitute.IsVisible = substituteHeading.IsVisible = raster;
            substituteFamily.IsVisible = raster && substitute.IsChecked == true;
            dpi.IsVisible = dpiLabel.IsVisible = raster && quality.SelectedIndex == 3;
        }
        mode.SelectionChanged += (_, _) => UpdateMode();
        substitute.IsCheckedChanged += (_, _) => UpdateMode();
        quality.SelectionChanged += (_, _) =>
        {
            if (!updatingQuality && quality.SelectedIndex is >= 0 and < 3) dpi.Value = new[] { 96m, 150m, 300m }[quality.SelectedIndex];
            UpdateMode();
        };
        dpi.ValueChanged += (_, _) =>
        {
            updatingQuality = true;
            var index = Array.IndexOf(new[] { 96m, 150m, 300m }, dpi.Value ?? 0);
            quality.SelectedIndex = index < 0 ? 3 : index;
            updatingQuality = false; UpdateMode();
        };
        UpdateMode();
        var import = WindowUx.Action("Action.Import", "PdfImportConfirm", isDefault: true); import.IsEnabled = false;
        var cancel = WindowUx.Action("Action.Cancel", isCancel: true);
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
        foreach (var control in new Control[] { status, details, pageLabel, page, WindowUx.Heading(illustrator ? "Pdf.IllustratorGoal" : "Pdf.Goal", "Help.PdfMode"), mode, explanation,
            qualityLabel, quality, dpiLabel, dpi, substituteHeading, substitute, substituteFamily,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { import, cancel } } }) panel.Children.Add(control);
        dialog.Content = panel;
        bool busy = false, closed = false;
        IDocument? warnedDocument = null;
        dialog.Closed += (_, _) => closed = true;
        dialog.Closing += (_, e) => { if (busy) e.Cancel = true; };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += async (_, _) =>
        {
            mode.Focus();
            try
            {
                var info = await Task.Run(() => new PdfImporter().Inspect(path));
                if (closed) return;
                page.Maximum = info.PageCount;
                pageLabel.IsVisible = page.IsVisible = info.PageCount > 1;
                status.Text = WindowUx.Format("Pdf.PageCount", info.PageCount);
                import.IsEnabled = true;
            }
            catch (OperationCanceledException) { busy = false; dialog.Close(); }
            catch (Exception ex)
            {
                if (ImportDiagnostics.Read(ex).Kind == ImportDiagnosticKind.Cancelled) { busy = false; dialog.Close(); return; }
                if (!closed)
                {
                    status.Text = WindowUx.Text(illustrator ? "Pdf.IllustratorReadFailed" : "Pdf.ReadFailed"); diagnostics.Text = ImportDiagnostics.Read(ex).Message; details.IsVisible = true;
                    cancel.Content = WindowUx.Text("Action.Close"); cancel.Focus();
                }
            }
        };
        import.Click += async (_, _) =>
        {
            if (warnedDocument is not null) { dialog.Close(warnedDocument); return; }
            busy = true;
            foreach (var input in new Control[] { substitute, substituteFamily, import, cancel, mode, page, dpi, quality }) input.IsEnabled = false;
            status.Text = WindowUx.Text("Pdf.Preparing");
            details.IsVisible = false;
            try
            {
                var warnings = new List<string>();
                var options = new PdfImportOptions { PageNumber = (int)(page.Value ?? 1), Mode = (PdfImportMode)mode.SelectedIndex, Dpi = (double)(dpi.Value ?? 150), FontSubstitutionWarning = warnings.Add };
                var replace = mode.SelectedIndex == 1 && substitute.IsChecked == true;
                var family = substituteFamily.Text;
                // UI policy only: the existing renderer verifies every actual family,
                // style and character and emits its existing warning. No font alias.
                var candidates = !replace ? new string?[] { null } : !string.IsNullOrWhiteSpace(family)
                    ? new[] { family } : AutomaticPdfFontCandidates(families).Cast<string?>().ToArray();
                if (candidates.Length == 0) throw new PdfImportException(WindowUx.Text("Pdf.NoFont"));
                var document = await Task.Run(() => ImportPdfWithFontChoices(path, options, candidates, warnings));
                busy = false;
                if (warnings.Count > 0)
                {
                    warnedDocument = document;
                    status.Text = WindowUx.Text("Pdf.ConfirmFont");
                    diagnostics.Text = string.Join("\n", warnings); details.IsVisible = true;
                    import.Content = WindowUx.Text("Pdf.ImportWithReplacement");
                    import.IsEnabled = cancel.IsEnabled = true;
                    cancel.Focus(); // A change in appearance requires another deliberate decision.
                    return;
                }
                dialog.Close(document);
            }
            catch (OperationCanceledException) { busy = false; dialog.Close(); }
            catch (Exception ex)
            {
                if (ImportDiagnostics.Read(ex).Kind == ImportDiagnosticKind.Cancelled) { busy = false; dialog.Close(); return; }
                status.Text = WindowUx.Text(ex is PdfVectorNotSupportedException ? "Pdf.ImageSuggested" : "Pdf.ImportFailed");
                diagnostics.Text = ImportDiagnostics.Read(ex).Message; details.IsVisible = true;
                if (ex is PdfVectorNotSupportedException) mode.SelectedIndex = 1;
                busy = false;
                foreach (var input in new Control[] { substitute, substituteFamily, import, cancel, mode, page, dpi, quality }) input.IsEnabled = true;
                cancel.Focus();
            }
        };
        WindowUx.Prepare(dialog);
        return await dialog.ShowDialog<IDocument?>(this);
    }

    internal static IEnumerable<string> AutomaticPdfFontCandidates(IReadOnlyList<string> families)
    {
        var preferred = FontManager.Current.DefaultFontFamily.Name;
        return families.OrderByDescending(f => string.Equals(f, preferred, StringComparison.OrdinalIgnoreCase));
    }

    private static IDocument ImportPdfWithFontChoices(string path, PdfImportOptions options, IReadOnlyList<string?> candidates, List<string> warnings)
    {
        PdfImportException? last = null;
        foreach (var family in candidates)
        {
            warnings.Clear();
            try { return new PdfImporter().Import(path, options with { RasterSubstituteFontFamily = family }); }
            catch (PdfImportException ex) when (family is not null && ex.Message.StartsWith("Police PDF «", StringComparison.Ordinal))
            { last = ex; } // Only a missing usable font may try another available family.
        }
        throw last!;
    }
}
