// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
namespace OpenDarkLivery.Candidate.Views;
internal static class PatternBrush
{
    internal static IBrush Create(PatternRecipe recipe,VectorColor color)
    {
        recipe.Validate();
        var drawing=new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing{Brush=Brush.Parse(recipe.Background),Geometry=new RectangleGeometry(new Rect(0,0,100,100))});
        drawing.Children.Add(new GeometryDrawing{Brush=Brush.Parse(color.ToHex()),Geometry=Geometry.Parse("F0 "+recipe.PathData())});
        return new DrawingBrush{
            Drawing=drawing,TileMode=TileMode.Tile,Stretch=Stretch.Fill,
            SourceRect=new RelativeRect(0,0,100,100,RelativeUnit.Absolute),
            DestinationRect=new RelativeRect(recipe.X,recipe.Y,recipe.Size,recipe.Height,RelativeUnit.Absolute),
            Transform=new RotateTransform(recipe.Angle),TransformOrigin=RelativePoint.Center};
    }
}
