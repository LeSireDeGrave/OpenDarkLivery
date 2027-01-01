using System;
using System.Linq;
namespace OpenDarkLivery.Candidate.Core.Persistence;

internal static class VisualStyleMapper
{
    public static ShapeVisualStyleData ToData(ShapeVisualStyle style) => new()
    {
        Pattern=style.Pattern, FillKey=style.FillKey, StrokeKey=style.Stroke.Key,
        StrokeEnabled = style.Stroke.IsEnabled,
        StrokeColor = style.Stroke.Color.ToHex(),
        StrokeWidth = style.Stroke.Width,
        StrokeJoin = style.Stroke.LineJoin,
        StrokeMiterLimit = style.Stroke.MiterLimit,
        FillEnabled = style.FillEnabled,
        FillColor = style.FillColor.ToHex(),
        FillGradient = ToData(style.FillGradient),
        StainedGlass = StainedGlassMapper.Write(style.StainedGlass),
        Opacity = style.Opacity,
        Shadow = style.Shadow == new ShadowStyle() ? null : new ShadowStyleData
        {
            Enabled = style.Shadow.Enabled, Color = style.Shadow.Color.ToHex(), Opacity = style.Shadow.Opacity,
            OffsetX = style.Shadow.OffsetX, OffsetY = style.Shadow.OffsetY, Blur = style.Shadow.Blur
        }
    };

    public static void Apply(ShapeVisualStyleData? data, ShapeVisualStyle target)
    {
        if (data == null) return; // v0-v12: le constructeur conserve le visuel historique.
        target.Stroke.IsEnabled = data.StrokeEnabled;
        target.Stroke.Color = VectorColor.Parse(data.StrokeColor);
        target.Stroke.Width = data.StrokeWidth;
        target.Stroke.LineJoin = data.StrokeJoin;
        target.Stroke.MiterLimit = data.StrokeMiterLimit;
        target.FillEnabled = data.FillEnabled;
        target.FillColor = VectorColor.Parse(data.FillColor);
        data.Pattern?.Validate();target.Pattern=data.Pattern;target.FillKey=data.FillKey;target.Stroke.Key=data.StrokeKey;
        target.Opacity = data.Opacity;
        target.Shadow = FromData(data.Shadow);
        target.FillGradient = FromData(data.FillGradient);
        target.StainedGlass = StainedGlassMapper.Read(data.StainedGlass);
        target.Validate();
    }
    public static ShadowStyle FromData(ShadowStyleData? data) => data == null ? new() : new()
    {
        Enabled = data.Enabled, Color = VectorColor.Parse(data.Color), Opacity = data.Opacity,
        OffsetX = data.OffsetX, OffsetY = data.OffsetY, Blur = data.Blur
    };
    public static GradientFillData? ToData(GradientFill? paint) => paint == null ? null : new()
    {
        Kind=paint.Kind, Origin=new(){X=paint.Origin.X,Y=paint.Origin.Y},
        End=new(){X=paint.End.X,Y=paint.End.Y}, Cross=new(){X=paint.Cross.X,Y=paint.Cross.Y},
        Stops=paint.Stops.Select(s=>new ColorStopData { Position=s.Position, Color=s.Color.ToHex(),Key=s.Key }).ToList()
    };
    public static GradientFill? FromData(GradientFillData? data)
    {
        if(data==null)return null;
        if(data.Origin==null || data.End==null || data.Cross==null || data.Stops==null || data.Stops.Any(s=>s==null))throw new ArgumentException("Invalid gradient data.");
        return new(data.Kind,new(data.Origin.X,data.Origin.Y),new(data.End.X,data.End.Y),new(data.Cross.X,data.Cross.Y),
            data.Stops.Select(s=>new ColorStop(s.Position,VectorColor.Parse(s.Color)){Key=s.Key}));
    }
}
