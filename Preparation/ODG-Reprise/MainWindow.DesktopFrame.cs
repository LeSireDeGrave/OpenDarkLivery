// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    internal Window DesktopFrame => (Window?)_workshops.Frame ?? this;
    internal Window CreateDesktopFrame()
    {
#if ODL_STUDIO_PRODUCT
        if (OperatingSystem.IsWindows() && this.TryGetPlatformHandle() is { Handle: not 0 })
            return _workshops.Frame = new WorkshopFrame(this);
#endif
        return this;
    }

    // Keep each editor's Avalonia namescope and WebView host alive as a native child.
    private sealed class WorkshopFrame : Window
    {
        private readonly WorkshopGroup group;
        private MainWindow? closeAfterIo;
        internal bool ClosePending=>closeAfterIo!=null;
        internal void ResumeClose()
        {
            if(closeAfterIo==null||group.Pages.Any(p=>p._odlIoBusy))return;
            var requested=closeAfterIo;
            closeAfterIo=null;
            Dispatcher.UIThread.Post(()=>RequestClose(requested),DispatcherPriority.Background);
        }
        private void RequestClose(MainWindow requested)
        {
            if(ActiveEditor!=requested||group.ClosingAll||requested._closeConfirmationActive)return;
            if(group.Pages.Any(p=>p._odlIoBusy)){closeAfterIo=requested;return;}
            foreach(var page in group.Pages)
            {
                if(page.OwnedWindows.FirstOrDefault(w=>w.IsDialog) is {} modal)
                {
                    if(page!=requested)requested.SelectTab(page);
                    modal.Activate();
                    return;
                }
                if(!page.IsEnabled)return;
            }
            requested.OnCloseClick(null,new());
        }
        public MainWindow? ActiveEditor => group.Active;
        private nint Handle => this.TryGetPlatformHandle()?.Handle ?? 0;
        private const int Style = -16, Child = 0x40000000, ClipSiblings = 0x04000000,
            ClipChildren = 0x02000000, OverlappedWindow = 0xcf0000, Popup = unchecked((int)0x80000000);
        [StructLayout(LayoutKind.Sequential)]
        private struct RectPx { internal int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern int GetWindowLongW(nint h, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLongW(nint h, int index, int value);
        [DllImport("user32.dll")] private static extern nint SetParent(nint h, nint parent);
        [DllImport("user32.dll")] private static extern nint GetParent(nint h);
        [DllImport("user32.dll")] private static extern nint SetFocus(nint h);
        [DllImport("user32.dll")] private static extern bool GetClientRect(nint h, out RectPx rect);
        [DllImport("user32.dll")] private static extern nint SendMessageW(nint h, uint msg, nint dpi, ref RectPx rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int height, uint flags);

        internal WorkshopFrame(MainWindow first)
        {
            group = first._workshops;
            Title = first.Title;
            Icon = first.Icon;
            Background = first.Background;
            Width = first.Width;
            Height = first.Height;
            MinWidth = first.MinWidth;
            MinHeight = first.MinHeight;
            WindowStartupLocation = first.WindowStartupLocation;
            WindowState = first.WindowState;
            Opened += (_, _) => Display(ActiveEditor!);
            SizeChanged += (_, _) => Fit();
            ScalingChanged += (_, _) => Dispatcher.UIThread.Post(Fit);
            Closing += (_, e) =>
            {
                if (group.Pages.Count == 0) return;
                e.Cancel = true;
                if (ActiveEditor is { } editor && !group.ClosingAll)
                    Dispatcher.UIThread.Post(()=>RequestClose(editor));
            };
        }

        internal void Display(MainWindow page)
        {
            var child = page.TryGetPlatformHandle()!.Handle;
            if (GetParent(child) != Handle)
            {
                page.WindowState = WindowState.Normal;
                page.ShowInTaskbar = false;
                page.WindowDecorations = WindowDecorations.None;
                page.WindowStartupLocation = WindowStartupLocation.Manual;
                page.ShowActivated = false;
                SetWindowLongW(Handle, Style, GetWindowLongW(Handle, Style) | ClipChildren);
                Attach(child);
                page.PropertyChanged += (_, e) =>
                {
                    if (e.Property == TitleProperty && ActiveEditor == page) Title = page.Title;
                };
            }
            Title = page.Title;
            Fit();
            page.Show();
            // Avalonia can reapply its top-level styles on Show.
            if ((GetWindowLongW(child, Style) & Child) == 0 || GetParent(child) != Handle) Attach(child);
            Fit();
            SetFocus(child);
        }

        private void Attach(nint child)
        {
            SetWindowLongW(child, Style, (GetWindowLongW(child, Style) & ~(Popup | OverlappedWindow)) |
                Child | ClipSiblings | ClipChildren);
            SetParent(child, Handle);
            if (GetParent(child) != Handle || (GetWindowLongW(child, Style) & Child) == 0)
                throw new InvalidOperationException("Impossible de rattacher l’atelier.");
        }

        private void Fit()
        {
            if (Handle == 0 || ActiveEditor is not { } editor || editor.TryGetPlatformHandle() is not { } target || GetParent(target.Handle) != Handle ||
                !GetClientRect(Handle, out var r) || r.Right <= 0 || r.Bottom <= 0) return;
            // A hidden editor can miss the parent's monitor change. Use the same physical client area.
            if (Math.Abs(editor.RenderScaling - RenderScaling) > .001)
            {
                var dpi = (int)Math.Round(RenderScaling * 96);
                var suggested = r;
                SendMessageW(target.Handle, 0x02E0, dpi | (dpi << 16), ref suggested); // WM_DPICHANGED
            }
            SetWindowPos(target.Handle, 0, 0, 0, r.Right, r.Bottom, 0x30); // FRAMECHANGED | NOACTIVATE
        }
    }
}
