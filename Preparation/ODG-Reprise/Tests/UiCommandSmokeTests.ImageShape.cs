// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using WPoint=OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class UiCommandSmokeTests
{
    private static void ImageRendered(UiSmokeWindow f,ImageShape image)
    {
        f.Flush();var drawing=f.Viewport.FindControl<Canvas>("DrawingSurface")!;
        var visual=Assert.IsType<DocumentImageControl>(Assert.Single(drawing.Children,c=>ReferenceEquals(c.Tag,image)));
        Assert.True(visual.IsVisible);Assert.True(visual.Bounds.Width>0);Assert.True(visual.Bounds.Height>0);
        using var frame=f.Window.CaptureRenderedFrame();Assert.NotNull(frame);
    }
    [Fact]
    public Task ImageShapePointerTransformDuplicateDeleteAndExactHistory()=>Run(f=>
    {
        var image=ImageShapeTests.Create();f.Model.AddShape(image);f.Flush();f.Click(new(150,150));
        f.Command("edit.undo");Assert.Empty(f.Model.GetAllShapes());
        f.Command("edit.redo");Assert.Same(image,Assert.Single(f.Model.GetAllShapes()));f.Click(new(150,150));
        Assert.Same(image,Assert.Single(f.Selection.GetSelectedShapes()));ImageRendered(f,image);
        var pixels=image.Pixels.CopyRgba();f.Options(false,false);
        var snap=f.Window.FindControl<MenuItem>("SnapEnabledMenuItem")!;if(snap.IsChecked)f.ClickMenu(snap);
        var before=ShapeStateCapture.Capture(image);f.Drag(new(150,150),new(163,159));
        Assert.False(before.StateEquals(ShapeStateCapture.Capture(image)));f.ExactUndoRedo(image,before);
        foreach(var kind in new[]{TransformationHandleKind.SouthEast,TransformationHandleKind.Rotation,TransformationHandleKind.RotationPivot})
        {
            before=ShapeStateCapture.Capture(image);
            var layout=TransformationOverlayLayoutCalculator.Calculate(image,f.Viewport.ViewportState);
            var screen=layout.Handles.Single(h=>h.Kind==kind).Center;var start=f.Viewport.ViewportState.ScreenToWorld(screen);
            f.Drag(new(start.X,start.Y),new(start.X+17,start.Y+11));
            Assert.False(before.StateEquals(ShapeStateCapture.Capture(image)));f.ExactUndoRedo(image,before);ImageRendered(f,image);
        }
        Assert.Equal(pixels,image.Pixels.CopyRgba());
        f.Command("edit.duplicate");var duplicate=Assert.IsType<ImageShape>(Assert.Single(f.Selection.GetSelectedShapes()));
        Assert.NotSame(image,duplicate);Assert.Equal(pixels,duplicate.Pixels.CopyRgba());
        f.Command("edit.delete");Assert.Single(f.Model.GetAllShapes());f.Command("edit.undo");Assert.Equal(2,f.Model.GetAllShapes().Count());
        f.Command("edit.undo");Assert.Single(f.Model.GetAllShapes());
    });
    [Theory] [InlineData(true,true)] [InlineData(true,false)] [InlineData(false,true)]
    public Task ImageShapeUsesCommonGridDuringPointerMove(bool raster,bool enabled)=>Run(f=>
    {
        IShape shape=raster?ImageShapeTests.Create():new GeometryService().CreateShape(ShapeType.Rectangle,new(150,150),80,60);
        shape.VisualStyle.FillEnabled=true;f.Model.AddShape(shape);f.Flush();f.Click(new(135,140));
        var gridMenu=f.Window.FindControl<MenuItem>("MeasurementGridMenu")!;
        if(gridMenu.IsChecked!=enabled)f.ClickMenu(gridMenu);
        var snapMenu=f.Window.FindControl<MenuItem>("SnapEnabledMenuItem")!;
        if(!snapMenu.IsChecked)f.ClickMenu(snapMenu);
        var viewport=f.Viewport.ViewportState;
        var grid=GridScaleCalculator.Calculate(f.Viewport.InteractionSurface.Bounds.Width,viewport.EffectivePixelsPerMillimeter,viewport.ScreenOrigin.X);
        var step=grid.ShowsMinorLines?grid.MinorStep:grid.MajorStep;
        var epsilon=Math.Min(step/10,1/viewport.EffectivePixelsPerMillimeter);
        var targetX=Math.Round(180/step)*step;var targetY=Math.Round(180/step)*step;
        var before=ShapeStateCapture.Capture(shape);
        // Separate selection from the next press: an immediate second image press
        // intentionally opens image properties in ODG and is not a drag gesture.
        System.Threading.Thread.Sleep(550);
        f.Drag(new(135,140),new(targetX+epsilon-15,targetY+epsilon-10));
        Assert.Equal(targetX+(enabled?0:epsilon),shape.PositionX,7);
        Assert.Equal(targetY+(enabled?0:epsilon),shape.PositionY,7);
        f.ExactUndoRedo(shape,before);
        Assert.Same(shape,Assert.Single(f.Selection.GetSelectedShapes()));
        if(shape is ImageShape image)ImageRendered(f,image);else f.AssertRendered(shape);
    });
    [Fact]
    public Task ImageShapeBrowserVisibilityLockAndHistory()=>Run(f=>
    {
        var image=ImageShapeTests.Create();f.Model.AddShape(image);f.Flush();f.Click(new(135,140));
        var browser=LayerBrowser(f);browser.ToggleLocked(image);f.Flush();Assert.True(image.IsLocked);
        var before=ShapeStateCapture.Capture(image);var count=f.Model.Document.History.UndoCount;
        f.Drag(new(135,140),new(160,160));Assert.True(before.StateEquals(ShapeStateCapture.Capture(image)));
        Assert.Equal(count,f.Model.Document.History.UndoCount);
        f.Command("object.unlock");Assert.False(image.IsLocked);f.Command("edit.undo");Assert.True(image.IsLocked);
        f.Command("edit.redo");Assert.False(image.IsLocked);
        browser.ToggleVisibility(image);f.Flush();Assert.False(image.IsVisible);
        Assert.DoesNotContain(f.Viewport.FindControl<Canvas>("DrawingSurface")!.Children,c=>ReferenceEquals(c.Tag,image));
        f.Command("edit.undo");Assert.True(image.IsVisible);ImageRendered(f,image);
        f.Command("edit.redo");Assert.False(image.IsVisible);
    });
    [Fact]
    public Task ImageShapeCopyPasteAndGroupingUseMainWindowCommands()=>Run(f=>
    {
        var image=ImageShapeTests.Create();f.Model.AddShape(image);f.Flush();f.Click(new(150,150));
        f.Command("edit.copy");f.Command("edit.paste");Assert.Equal(2,f.Model.GetAllShapes().Count());
        f.Command("selection.selectAll");f.Command("object.group");
        var group=Assert.IsType<GroupShape>(Assert.Single(f.Model.Document.ActiveLayer.Shapes));
        Assert.Equal(2,group.Children.Count);Assert.All(group.Children,c=>Assert.IsType<ImageShape>(c));
        // The selection center carries the pivot handle; drag the documentary area instead.
        var before=ShapeStateCapture.Capture(group);f.Drag(new(135,140),new(160,160));
        Assert.False(before.StateEquals(ShapeStateCapture.Capture(group)));f.ExactUndoRedo(group,before);
        foreach(var operation in new[]{"resize","rotate"})
        {
            before=ShapeStateCapture.Capture(group);GroupInvariantGesture(f,group,image,operation);
            Assert.False(before.StateEquals(ShapeStateCapture.Capture(group)));f.ExactUndoRedo(group,before);
            Assert.All(group.Children,c=>Assert.Equal(image.Pixels.CopyRgba(),((ImageShape)c).Pixels.CopyRgba()));
        }
        f.Command("object.ungroup");Assert.Equal(2,f.Model.Document.ActiveLayer.Shapes.Count);
        f.Command("edit.undo");Assert.Same(group,Assert.Single(f.Model.Document.ActiveLayer.Shapes));
        f.Command("edit.redo");Assert.Equal(2,f.Model.Document.ActiveLayer.Shapes.Count);
    });
}
