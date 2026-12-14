// SPDX-License-Identifier: GPL-3.0-or-later
// Dependencies selected from the ODG tests at the verified commit; assertions unchanged.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Platform;
using Avalonia.Input;
using Avalonia.Headless;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using OpenDarkLivery.Candidate.Viewport;
using WorldPoint=OpenDarkLivery.Candidate.Core.Point;
using Point=OpenDarkLivery.Candidate.Core.Point;
namespace OpenDarkLivery.Candidate.Tests;

internal static class PathSplitEditingTests
{
    internal static PathShape Box(double x,double y,double size,bool reverse=false)
    {
        var points=new[]{new Point(x,y),new Point(x+size,y),new Point(x+size,y+size),new Point(x,y+size)};
        return new(reverse?points.Reverse():points,true);
    }
}

internal static class PathSeparateHereTests
{
    internal static PathShape Outer()=>new(new[]{new Point(0,0),new Point(20,0),new Point(40,0),new Point(40,40),new Point(20,40),new Point(0,40)},true);
}

internal static class SelectionOverlayHitTests
{
    internal static VectorTextControl Measure(ITextShape text)
    {
        var family = text.FontFamilyName == "Default" ? "DejaVu Sans" : text.FontFamilyName;
        var visual = TextReferenceMetricsTests.Render(text, TypographyTestFonts.Get(family));
        visual.UpdateDocumentRenderMetrics(family, true);
        return visual;
    }
    internal static Point InkPoint(ITextShape text)
    {
        var geometry = Measure(text).GlyphGeometry!;
        var b = geometry.Bounds;
        for (var y = b.Top; y < b.Bottom; y += Math.Max(b.Height / 100, .001))
        for (var x = b.Left; x < b.Right; x += Math.Max(b.Width / 200, .001))
            if (geometry.FillContains(new Avalonia.Point(x, y)))
                return TextRenderBounds.LocalToWorld(text, new Point(x, y));
        throw new InvalidOperationException("Fixture must contain visible ink.");
    }
}

internal static class TextReferenceMetricsTests
{
    internal static VectorTextControl Render(ITextShape text,FontFamily family,TextBox? editor=null)
    {
        var visual=new VectorTextControl(text,family,editor);visual.Measure(Size.Infinity);return visual;
    }
}

public sealed class MeasurementUiTests
{
    static MeasurementUiTests()
    {
        // Filtered runs may initialize the same Skia runtime through TextPathTests first.
        if (Application.Current != null) return;
        AppBuilder.Configure<Application>().UseStandardRuntimePlatformSubsystem().UseSkia().UseHarfBuzz()
            .UseWindowingSubsystem(() => { }, "Tests").SetupWithoutStarting();
    }
}

internal static class TypographyTestFonts
{
    public static FontFamily Get(string family)
    {
        if(Application.Current==null)
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(MeasurementUiTests).TypeHandle);
        var resolved = new FontFamily($"fonts:OdgTypographyFixtures#{family}");
        // A headless session may clear registered fonts while the static fixture survives.
        if(!FontManager.Current.TryGetGlyphTypeface(new Typeface(resolved), out _))
        {
            var collection=new Fixtures();collection.Load();FontManager.Current.AddFontCollection(collection);
        }
        return resolved;
    }
    private sealed class Fixtures:FontCollectionBase
    {
        public override Uri Key {get;}=new("fonts:OdgTypographyFixtures");
        public void Load()
        {
            foreach(var file in new[]{"DejaVuSans"})
            {
                using var stream=AssetLoader.Open(new Uri($"avares://OpenDarkLivery.Candidate.Tests/Fixtures/Typography/{file}.ttf"));
                if(!TryAddGlyphTypeface(stream,out _))throw new InvalidOperationException(file);
            }
        }
    }
}
public sealed partial class UiCommandSmokeTests
{

    private static void BatchInvoke(UiSmokeWindow f, string name, params object[] args) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, args);

    private static void ChooseHereNodes(UiSmokeWindow f,ITypedPathShape source,PathNode first,PathNode second)
    {
        f.Click(AffineGeometry.ToWorld(source,first.Position));
        var at=f.Screen(AffineGeometry.ToWorld(source,second.Position));
        f.Window.MouseDown(at,MouseButton.Left,RawInputModifiers.Control);
        f.Window.MouseUp(at,MouseButton.Left,RawInputModifiers.Control);f.Flush();
    }

    private static void WaitPathSplit(UiSmokeWindow f)
    {
        var deadline=DateTime.UtcNow.AddSeconds(15);
        while(f.Window.PathSplitTask is { IsCompleted:false } && DateTime.UtcNow<deadline)
        { Thread.Sleep(5);f.Flush(); }
        Assert.True(f.Window.PathSplitTask?.IsCompleted);Assert.False(f.Window.PathSplitTask?.IsFaulted);f.Flush();
        Assert.False(f.Window.PathSplitBusy);
    }

}

internal static class ImageShapeTests
{
    internal static byte[] Fixture => new byte[]{255,0,0,255,0,255,0,128,0,0,255,0,255,255,0,255};
    internal static ImageShape Create()=>new(ImagePixels.FromRgba(2,2,Fixture,.635,.8466666666666667),new(150,150));
}

public sealed partial class UiCommandSmokeTests
{
    private static IShape MergeShape(ILayer layer, ShapeType type, double x = 100, double y = 100)
    {
        var shape = ShapeCatalog.CreateDefault(type, new WorldPoint(x, y)); layer.AddShape(shape); return shape;
    }
    private static void GroupInvariantGesture(UiSmokeWindow f, GroupShape group, IShape visible, string operation)
    {
        if (operation.StartsWith("mirror")) { f.Command("object.mirror." + operation[7..]); return; }
        if (operation == "move")
        {
            var hit = f.Ink(visible); f.Drag(hit, new WorldPoint(hit.X + 14, hit.Y + 11)); return;
        }
        var bounds = group.GetWorldBounds();
        var kind = operation == "resize" ? TransformationHandleKind.SouthEast : TransformationHandleKind.Rotation;
        var layout = TransformationOverlayLayoutCalculator.CalculateGroup(bounds, f.Viewport.ViewportState);
        var screen = layout.Handles.Single(h => h.Kind == kind).Center;
        Assert.Equal(kind, f.Viewport.HitTestTransformationHandle(screen));
        var start = f.Viewport.ViewportState.ScreenToWorld(screen);
        f.Drag(new WorldPoint(start.X, start.Y), new WorldPoint(start.X + 28, start.Y + 19));
    }
    // Same active-layer/layer JSON comparison as ODG, without disabled native file IO.
    private static string MergeDocumentState(IDocument document)
    {
        var raw=(string)typeof(Document).GetMethod("SerializeProject",BindingFlags.NonPublic|BindingFlags.Instance)!
            .Invoke(document,new object?[]{document.Modified,null,null,null})!;
        var json=System.Text.Json.Nodes.JsonNode.Parse(raw)!;
        return json["ActiveLayerId"]!.ToJsonString()+json["Layers"]!.ToJsonString();
    }
}
