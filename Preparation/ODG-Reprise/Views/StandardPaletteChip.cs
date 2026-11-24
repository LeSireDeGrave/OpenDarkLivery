using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

internal static class StandardPaletteChip
{
    internal static double Luminance(VectorColor color)
    {
        static double Linear(byte value)
        {
            var channel=value/255d;
            return channel<=.04045?channel/12.92:Math.Pow((channel+.055)/1.055,2.4);
        }
        return .2126*Linear(color.R)+.7152*Linear(color.G)+.0722*Linear(color.B);
    }

    internal static bool UseBlack(VectorColor color) => Luminance(color) >= Math.Sqrt(.0525)-.05;

    internal static VectorColor Composite(VectorColor color,Color background)
    {
        var alpha=color.A/255d;
        byte Channel(byte front,byte back)=>(byte)Math.Round(front*alpha+back*(1-alpha));
        return new VectorColor(Channel(color.R,background.R),Channel(color.G,background.G),Channel(color.B,background.B));
    }

    internal static void Label(Button button,string color,string? identity=null,string surface="PanelBackground")
    {
        if(identity==null)
        {
            if(ColorPaletteCatalog.StandardNumber(color) is not { } number)return;
            identity=number.ToString("00",System.Globalization.CultureInfo.InvariantCulture);
        }
        button.Classes.Add("od-standard-color");
        button.HorizontalContentAlignment=HorizontalAlignment.Center;
        button.VerticalContentAlignment=VerticalAlignment.Center;
        var text=new TextBlock
        {
            Text=identity,
            FontSize=11,FontWeight=FontWeight.SemiBold,
            Foreground=UseBlack(VectorColor.Parse(color))?Brushes.Black:Brushes.White,
            IsHitTestVisible=false
        };
        var parsed=VectorColor.Parse(color);
        void RefreshInk()
        {
            var rendered=parsed;
            if(parsed.A<255 && button.TryFindResource(surface,button.ActualThemeVariant,out var resource) && resource is ISolidColorBrush brush)
                rendered=Composite(parsed,brush.Color);
            text.Foreground=UseBlack(rendered)?Brushes.Black:Brushes.White;
        }
        if(parsed.A<255)
        {
            button.AttachedToVisualTree+=(_,_)=>RefreshInk();
            button.ActualThemeVariantChanged+=(_,_)=>RefreshInk();
        }
        if(identity.StartsWith('R') || identity.StartsWith('D'))
        {
            button.Width=double.NaN;
            button.MinWidth=32;
            button.Padding=new Thickness(4,0);
        }
        button.Content=text;
        RefreshInk();
    }
}
