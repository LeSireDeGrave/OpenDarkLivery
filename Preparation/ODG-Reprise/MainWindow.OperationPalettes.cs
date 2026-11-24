// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private readonly List<Window> _operationPaletteWindows = new();
    private bool OperationPaletteDecisionPending => OwnedWindows.Any(w => w.IsDialog);

    private void RefreshOperationPaletteAvailability()
    {
        if (!IsVisible || PlatformImpl is null) return;
        RefreshImageTools();
        RefreshStatusBarPremium();
        foreach (var window in _operationPaletteWindows) window.IsEnabled = !OperationPaletteDecisionPending;
        RefreshWorkPanel();
    }

    private void InitializeOperationPalettes()
    {
        InitializeWorkPanel();
        // Avalonia disables the modal owner, not its non-modal sibling windows.
        // Observe all dialogs, including the already-qualified file browser.
        var opened = WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            EventHandler? shown = null;
            shown = (_, _) => { window.Opened -= shown; RefreshOperationPaletteAvailability(); };
            window.Opened += shown;
        });
        var closed = WindowClosedEvent.AddClassHandler<Window>((_, _) => Dispatcher.UIThread.Post(RefreshOperationPaletteAvailability));
        Closed += (_, _) => { opened.Dispose(); closed.Dispose(); };
        AttachOperationPalette("SymmetryBar", "Window.Symmetry", CancelSymmetry);
        AttachOperationPalette("ContourToolBar", "Window.Contours", CancelContourTool);
        AttachOperationPalette("BooleanPreviewBar", "Window.Boolean", CancelBooleanPreview);
        AttachOperationPalette("SmartCutBar", "SmartCut.Title", CancelSmartCut);
    }

    private void AttachOperationPalette(string name, string titleKey, Action cancel, ContextualOperationPanel? supplied = null)
    {
        var content = supplied ?? CanvasViewport.FindControl<ContextualOperationPanel>(name)!;
        // XAML's namescope retains the named controls: input consumers keep the
        // same instances, subscriptions and command bindings after reparenting.
        if(content.Parent is Panel parent)parent.Children.Remove(content);
        content.IsFloating = true; content.Margin = default;
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.VerticalAlignment = VerticalAlignment.Stretch;
        WindowUx.Localize(content);
        Window? palette = null;
        bool finishing = false;
        void Hide()
        {
            if (palette is null) return;
            var old = palette; palette = null;
            _operationPaletteWindows.Remove(old);
            old.Content = null;
            finishing = true;
            try { old.Close(); } finally { finishing = false; }
        }
        void Show()
        {
            if (palette is not null || !IsVisible) return;
            DockShell.Layout.OperationPalettes.TryGetValue(name, out var saved);
            bool opening = true;
            var window = WindowUx.Dialog(titleKey, name=="VectorizePalette"?content.PreferredWidth:Math.Min(content.PreferredWidth, 660));
            window.Name = name + "Window";
            if (name == "AgentPalette")
            {
                window.RequestedThemeVariant = ActualThemeVariant;
                void ThemeChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
                { if (e.Property == ActualThemeVariantProperty) window.RequestedThemeVariant = ActualThemeVariant; }
                PropertyChanged += ThemeChanged;
                window.Closed += (_, _) => PropertyChanged -= ThemeChanged;
            }
            window.ShowActivated = false;
            window.Content = content;
            WindowUx.Prepare(window,constrainChoices:name!="VectorizePalette");
            window.MinWidth = 320;
            void FitVectorizationWindow()
            {
                var screen = window.Screens.All.FirstOrDefault(s=>saved is not null&&s.WorkingArea.Contains(new PixelPoint(saved.X,saved.Y)))
                    ?? Screens.ScreenFromWindow(this);
                var scaling=screen?.Scaling??1;
                var maxWidth=Math.Max(160,(screen?.WorkingArea.Width/scaling??1632)-32);
                var maxHeight=Math.Max(120,(screen?.WorkingArea.Height/scaling??1064)-64);
                window.MinWidth=Math.Min(680,maxWidth);window.MinHeight=Math.Min(360,maxHeight);
                window.MaxWidth=maxWidth;window.MaxHeight=maxHeight;
                window.SizeToContent=SizeToContent.Manual;
                // Migrate only the previous default and obsolete narrow palette.
                // Deliberate manual sizes are retained and fitted to this screen.
                var previousDefault=saved is not null&&Math.Abs(saved.Width-1120)<2&&Math.Abs(saved.Height-720)<2;
                window.Width=Math.Clamp(saved is {Width:>=620}&&!previousDefault?saved.Width:content.PreferredWidth,window.MinWidth,window.MaxWidth);
                window.Height=Math.Clamp(!previousDefault&&saved is not null?saved.Height:content.PreferredHeight,window.MinHeight,window.MaxHeight);
            }
            if(name=="VectorizePalette")FitVectorizationWindow();
            else if(saved is not null)
            {
                window.SizeToContent=SizeToContent.Manual;
                window.Width=Math.Clamp(saved.Width,window.MinWidth,window.MaxWidth);
                window.Height=Math.Clamp(saved.Height,window.MinHeight,window.MaxHeight);
            }
            window.KeyDown += (_, e) =>
            {
                if(name=="ImagePalette"&&_cropImage!=null&&e.Source is not TextBox and not NumericUpDown)
                {
                    if(e.Key==Key.Enter){ApplyImageCrop();e.Handled=true;return;}
                    if(e.Key==Key.Escape){CancelImageCrop();e.Handled=true;return;}
                }
                if (name == "SmartCutBar" && e.Key == Key.Enter && e.Source is not TextBox and not ComboBox)
                { ApplySmartCut(); e.Handled = true; return; }
                if (e.Key != Key.Escape) return;
                // The help flyout consumes its own Escape before this handler.
                if (name == "SmartCutBar") EscapeSmartCut(); else cancel();
                e.Handled = true; CanvasViewport.InteractionSurface.Focus();
            };
            window.Closing += (_, e) =>
            {
                // Let the owner perform its existing save/busy decision. If it
                // actually closes, its Closed lifecycle cleans up the preview.
                if (finishing || e.CloseReason == WindowCloseReason.OwnerWindowClosing) return;
                e.Cancel = true;
                if (OperationPaletteDecisionPending)
                {
                    OwnedWindows.Last(w => w.IsDialog).Activate(); return;
                }
                // Finish the native closing notification before closing the host
                // through the operation's cancellation lifecycle.
                Dispatcher.UIThread.Post(() => { cancel(); CanvasViewport.InteractionSurface.Focus(); });
            };
            window.Opened += (_, _) =>
            {
                // Reapply after WindowUx's generic screen fitting, on the saved
                // monitor (which may differ from the owner's monitor/DPI).
                if(name=="VectorizePalette")FitVectorizationWindow();
                if (saved is not null || name == "VectorizePalette")
                    WindowUx.FitToWorkArea(window, this, saved, preferred: new Size(window.Width, window.Height));
                opening = false;
                if(name=="VectorizePalette")Remember();
            };
            void Remember()
            {
                if (opening || !window.IsVisible || window.WindowState != WindowState.Normal) return;
                var screen = window.Screens.ScreenFromWindow(window);
                var area = screen?.WorkingArea;
                DockShell.Layout.OperationPalettes[name] = new(window.Position.X, window.Position.Y, window.Bounds.Width, window.Bounds.Height,
                    area is { } a ? new PaletteScreen(a.X,a.Y,a.Width,a.Height,screen!.Scaling) : null);
                _layoutSaveTimer.Stop(); _layoutSaveTimer.Start();
            }
            window.PositionChanged += (_, _) => Remember();
            window.SizeChanged += (_, _) => Remember();
            palette = window;
            _operationPaletteWindows.Add(window);
            window.Show(this);
            RefreshOperationPaletteAvailability();
        }
        content.PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            if (content.IsVisible) Show(); else Hide();
        };
        Closed += (_, _) => Hide();
    }
}
