// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

internal static class DocumentAffineRendering
{
    // Shared placement convention for the documentary renderer and retained
    // gesture previews: origin -> native transform -> canvas position -> world.
    internal static TransformGroup AppendWorldTransform(Control source, Transform world)
    {
        var origin = source.RenderTransformOrigin.ToPixels(source.Bounds.Size);
        var left = double.IsFinite(Canvas.GetLeft(source)) ? Canvas.GetLeft(source) : 0;
        var top = double.IsFinite(Canvas.GetTop(source)) ? Canvas.GetTop(source) : 0;
        var native = Matrix.CreateTranslation(-origin.X, -origin.Y) * (source.RenderTransform?.Value ?? Matrix.Identity) *
            Matrix.CreateTranslation(origin.X + left, origin.Y + top);
        source.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute);
        var group = new TransformGroup();
        group.Children.Add(new MatrixTransform(native)); group.Children.Add(world);
        group.Children.Add(new MatrixTransform(Matrix.CreateTranslation(-left, -top)));
        source.RenderTransform = group;
        return group;
    }

    internal static Control Apply(Control source, IShape shape)
    {
        var affine=AffineGeometry.EffectiveTransform(shape);
        if(affine.IsIdentity)return source;
        source.Measure(Size.Infinity);
        var origin=source.RenderTransformOrigin.ToPixels(source.DesiredSize);
        var left=double.IsFinite(Canvas.GetLeft(source))?Canvas.GetLeft(source):0;
        var top=double.IsFinite(Canvas.GetTop(source))?Canvas.GetTop(source):0;
        var native=Matrix.CreateTranslation(-origin.X,-origin.Y)*(source.RenderTransform?.Value??Matrix.Identity)*Matrix.CreateTranslation(origin.X,origin.Y);
        source.RenderTransformOrigin=new RelativePoint(0,0,RelativeUnit.Absolute);
        source.RenderTransform=new MatrixTransform(native*Matrix.CreateTranslation(left,top)*
            new Matrix(affine.A,affine.B,affine.C,affine.D,affine.E,affine.F)*Matrix.CreateTranslation(-left,-top));
        return source;
    }
}
