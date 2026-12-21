// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using Point = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Views;

public partial class CompactColorPickerControl
{
    internal void UseEditor(Action open)
    {
        SwatchButton.Flyout = null;
        SwatchButton.Click += (_, _) => open();
    }

    internal sealed class Editor : Window
    {
        internal record Result(VectorColor Color, bool Sample);
        internal readonly TextBox Hex = new() { MaxLength = 12 };
        internal readonly TextBox[] Fields = Enumerable.Range(0,7).Select(_ => new TextBox()).ToArray();
        internal readonly Button Apply = WindowUx.Action("Action.Apply", isDefault:true);
        internal readonly Button Sample = WindowUx.Action("Color.Sample");
        internal readonly UniformGrid Chips = new() { Columns = 16, Rows = 6, Height = 126 };
        private readonly Slider opacity = new() { Maximum = 100, Minimum = 0 };
        private readonly Spectrum sv, hue;
        private readonly Swatch after;
        internal VectorColor Current { get; private set; }
        private double h, s, v;
        private bool updating;
        private readonly Action<VectorColor> preview;

        internal Editor(string title, VectorColor initial, VectorColor current, Action<VectorColor> preview,
            string[] favorites, bool opaque)
        {
            this.preview = preview;
            Title = title;
            Width = MinWidth = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            sv = new Spectrum(this,false);
            hue = new Spectrum(this,true);
            after = new Swatch(current);
            var body = new StackPanel { Margin = new(16), Spacing = 9 };
            Grid Row(string widths, params Control[] children)
            {
                var row = new Grid { ColumnDefinitions = new(widths), ColumnSpacing = 10 };
                for (int i=0;i<children.Length;i++)
                {
                    Grid.SetColumn(children[i],i);
                    row.Children.Add(children[i]);
                }
                body.Children.Add(row);
                return row;
            }
            TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };
            Row("*,30",sv,hue).Height = 186;
            var before = new Swatch(initial);
            ToolTip.SetTip(before,ColorTooltip(initial.ToHex()));
            before.PointerPressed += (_,_) => Set(initial);
            Row("*,*,Auto,126,Auto",before,after,Label("HEX"),Hex,Sample);
            string[] names = ["R","G","B","H°","S %","V %",WindowUx.Text("Color.Opacity")+" %"];
            for (int i=0;i<Fields.Length;i++)
            {
                var index = i;
                var field = Fields[i];
                Avalonia.Automation.AutomationProperties.SetName(field,names[i]);
                field.PropertyChanged += (_,e) =>
                {
                    if (!updating && e.Property == TextBox.TextProperty) Number(index);
                };
                field.LostFocus += (_,_) => { if (!updating && Apply.IsEnabled) Sync(); };
            }
            Row("30,*,30,*,30,*",Label(names[0]),Fields[0],Label(names[1]),Fields[1],Label(names[2]),Fields[2]);
            Row("30,*,30,*,30,*",Label(names[3]),Fields[3],Label(names[4]),Fields[4],Label(names[5]),Fields[5]);
            Fields[6].VerticalAlignment = VerticalAlignment.Center;
            Row("Auto,*,88",Label(names[6]),opacity,Fields[6]).IsVisible = !opaque;
            opacity.PropertyChanged += (_,e) =>
            {
                if (!updating && e.Property == RangeBase.ValueProperty) Alpha(opacity.Value);
            };
            Hex.PropertyChanged += (_,e) =>
            {
                if (updating || e.Property != TextBox.TextProperty) return;
                var text = Hex.Text?.Trim() ?? "";
                if (text.StartsWith('#')) text = text[1..];
                if (text.Length is 6 or 8 && text.All(Uri.IsHexDigit) && VectorColor.TryParse("#"+text,out var color)
                    && (!opaque || color.A == 255))
                    Set(text.Length == 6 ? color with { A = Current.A } : color,Hex);
                else Invalid(Hex);
            };
            Hex.LostFocus += (_,_) => { if (Apply.IsEnabled) Sync(); };
            var palette = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = new[] {WindowUx.Text("Color.Quick"),WindowUx.Text("Library.Favorites"),WindowUx.Text("Color.Recent")} };
            void Fill()
            {
                Chips.Children.Clear();
                var colors = palette.SelectedIndex switch { 1 => favorites.AsEnumerable(), 2 => RecentColors.Colors.AsEnumerable(), _ => QuickPalette.AsEnumerable() };
                foreach (string text in colors.Take(96))
                {
                    if (!VectorColor.TryParse(text,out var c)) continue;
                    var chip = new Border { Background = Brush.Parse(c.ToHex()), Margin = new(1,1,2,2),
                        CornerRadius = new(3), BorderThickness = new(1),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(65,128,128,128)),
                        Cursor = new Cursor(StandardCursorType.Hand) };
                    chip.PointerEntered += (_,_) => chip.Opacity = .72;
                    chip.PointerExited += (_,_) => chip.Opacity = 1;
                    Avalonia.Automation.AutomationProperties.SetName(chip,text);
                    ToolTip.SetTip(chip,ColorTooltip(text));
                    chip.PointerPressed += (_,e) =>
                    {
                        if (e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
                            Set(c with { A = opaque ? (byte)255 : text.TrimStart('#').Length == 6 ? Current.A : c.A });
                    };
                    Chips.Children.Add(chip);
                }
            }
            palette.SelectionChanged += (_,_) => Fill();
            palette.SelectedIndex = 0;
            body.Children.Add(palette);
            body.Children.Add(Chips);
            var cancel = WindowUx.Action("Action.Cancel",isCancel:true);
            cancel.Click += (_,_) => Close();
            Apply.Classes.Add("accent");
            Apply.Click += (_,_) => { if (Apply.IsEnabled) Close(new Result(Current,false)); };
            Sample.Click += (_,_) => Close(new Result(Current,true));
            Row("*,Auto,Auto",new Border(),cancel,Apply);
            Content = new ScrollViewer { Content = body };
            WindowUx.Prepare(this,false);
            Current = current;
            Set(current);
        }

        private void Invalid(TextBox field)
        {
            Apply.IsEnabled = false;
            field.BorderBrush = Brushes.IndianRed;
        }

        private void Number(int i)
        {
            var field = Fields[i];
            if (!double.TryParse(field.Text?.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out double n)
                || n < 0 || n > (i < 3 ? 255 : i == 3 ? 360 : 100) || i < 3 && n != Math.Truncate(n))
            { Invalid(field); return; }
            switch (i)
            {
                case 0: Set(Current with { R = (byte)n },field); break;
                case 1: Set(Current with { G = (byte)n },field); break;
                case 2: Set(Current with { B = (byte)n },field); break;
                case 3: Hsv(n,s,v,field); break;
                case 4: Hsv(h,n/100,v,field); break;
                case 5: Hsv(h,s,n/100,field); break;
                default: Alpha(n,field); break;
            }
        }

        private void Alpha(double percent, TextBox? source = null) =>
            Set(Current with { A = (byte)Math.Round(percent*255/100) },source,true);
        private void Hsv(double hueValue,double sat,double value,TextBox? source = null)
        {
            (h,s,v) = (hueValue,sat,value);
            Set(FromHsv(h%360,s,v,Current.A) with { A = Current.A },source,true);
        }
        private void Set(VectorColor color,TextBox? source = null,bool keepHsv = false)
        {
            var changed = Current != color;
            Current = color;
            if (!keepHsv)
            {
                var hsv = ToHsv(color);
                if (hsv.Saturation > 0) h = hsv.Hue;
                s = hsv.Saturation;
                v = hsv.Value;
            }
            Sync(source);
            if (changed) preview(color);
        }
        private void Sync(TextBox? source = null)
        {
            updating = true;
            try
            {
                Apply.IsEnabled = true;
                void Write(TextBox field,string text)
                {
                    field.ClearValue(BorderBrushProperty);
                    if (field != source && field.Text != text) field.Text = text;
                }
                Write(Hex,Current.ToHex());
                double[] values = [Current.R,Current.G,Current.B,h,s*100,v*100,Current.A*100d/255];
                for (int i=0;i<7;i++) Write(Fields[i],values[i].ToString("0.##",CultureInfo.CurrentCulture));
                opacity.Value = values[6];
                after.Color = Current;
                after.InvalidateVisual();
                hue.InvalidateVisual();
                sv.InvalidateVisual();
            }
            finally { updating = false; }
        }

        private sealed class Swatch(VectorColor color) : Control
        {
            internal VectorColor Color = color;
            public override void Render(DrawingContext dc)
            {
                for (int y=0;y<Bounds.Height;y+=6)
                    for (int x=0;x<Bounds.Width;x+=6)
                        dc.FillRectangle((x+y)%12==0 ? Brushes.White : Brushes.LightGray,
                            new Rect(x,y,Math.Min(6,Bounds.Width-x),Math.Min(6,Bounds.Height-y)));
                dc.FillRectangle(Brush.Parse(Color.ToHex()),new Rect(Bounds.Size));
            }
        }

        private sealed class Spectrum(Editor editor,bool strip) : Control
        {
            protected override void OnPointerPressed(PointerPressedEventArgs e)
            {
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                e.Pointer.Capture(this);
                Pick(e);
            }
            protected override void OnPointerMoved(PointerEventArgs e)
            {
                if (e.Pointer.Captured == this) Pick(e);
            }
            protected override void OnPointerReleased(PointerReleasedEventArgs e)
            {
                if (e.Pointer.Captured == this) e.Pointer.Capture(null);
            }
            private void Pick(PointerEventArgs e)
            {
                var p = e.GetPosition(this);
                double y = Math.Clamp(p.Y/Bounds.Height,0,1);
                if (strip) editor.Hsv(360*y,editor.s,editor.v);
                else editor.Hsv(editor.h,Math.Clamp(p.X/Bounds.Width,0,1),1-y);
                e.Handled = true;
            }
            public override void Render(DrawingContext dc)
            {
                var rect = new Rect(Bounds.Size);
                var vertical = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = new(0,1,RelativeUnit.Relative) };
                if (strip)
                {
                    for (int i=0;i<=6;i++) vertical.GradientStops.Add(new(Color.Parse(FromHsv((i%6)*60,1,1).ToHex()),i/6d));
                    dc.FillRectangle(vertical,rect);
                    double y = editor.h/360*Bounds.Height;
                    foreach (var pen in Pens()) dc.DrawLine(pen,new Point(-2,y),new Point(Bounds.Width+2,y));
                }
                else
                {
                    var horizontal = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = new(1,0,RelativeUnit.Relative) };
                    horizontal.GradientStops.Add(new(Colors.White,0));
                    horizontal.GradientStops.Add(new(Color.Parse(FromHsv(editor.h%360,1,1).ToHex()),1));
                    dc.FillRectangle(horizontal,rect);
                    vertical.GradientStops.Add(new(Color.FromArgb(0,0,0,0),0));
                    vertical.GradientStops.Add(new(Colors.Black,1));
                    dc.FillRectangle(vertical,rect);
                    var center = new Point(editor.s*Bounds.Width,(1-editor.v)*Bounds.Height);
                    foreach (var pen in Pens()) dc.DrawEllipse(null,pen,center,6,6);
                }
                static Pen[] Pens() => [new(Brushes.Black,4),new(Brushes.White,2)];
            }
        }
    }
}
