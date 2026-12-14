// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class UiCommandSmokeTests
{
    private static IReadOnlyList<IGroupShape> GroupSelectionContext(UiSmokeWindow f)=>
        (IReadOnlyList<IGroupShape>)typeof(MainWindow).GetField("_groupEditPath",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(f.Window)!;
    private static (GroupShape Group,PathShape Contour,PathShape Decoration) GroupSelectionScene(UiSmokeWindow f)
    {
        var contour=PathSplitEditingTests.Box(80,80,60);var decoration=PathSplitEditingTests.Box(100,100,10);
        decoration.VisualStyle.FillEnabled=true;decoration.VisualStyle.FillColor=new(220,40,30);
        var group=new GroupShape(new IShape[]{contour,decoration},name:"Pièce");
        f.Model.Document.ActiveLayer.AddShape(group);f.Model.Document.NotifyModified();f.Flush();return(group,contour,decoration);
    }
    private static void AssertGroupSelectionIdentity(UiSmokeWindow f,IShape expected)
    {
        f.Flush();Assert.Same(expected,Assert.Single(f.Selection.GetSelectedShapes()));
        Assert.Same(expected,Assert.Single(LayerList(f).SelectedItems!.OfType<ObjectBrowserShapeRowViewModel>()).Shape);
        var rows=LayerBrowser(f).Rows.OfType<ObjectBrowserShapeRowViewModel>().Where(r=>r.IsSelected).ToArray();
        Assert.Same(expected,Assert.Single(rows).Shape);
        Assert.Equal(expected.Name,Properties(f).Name);Assert.Equal(expected is IGroupShape,Properties(f).IsGroup);
        Assert.Equal(expected is CompoundPathShape?"Chemin composé":ShapeCatalog.Get(expected.Type).DisplayName,Properties(f).Type);
        var single=typeof(CanvasViewportControl).GetField("_transformationSelection",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(f.Viewport) as IShape;
        var multiple=(IReadOnlyList<IShape>)typeof(CanvasViewportControl).GetField("_transformationGroup",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(f.Viewport)!;
        Assert.Equal(GroupHierarchy.Leaves(expected).ToHashSet(),(single==null?multiple:new[]{single}).ToHashSet());
        if(expected is IGroupShape)
        {
            var frame=Assert.IsType<ShapeBounds>(typeof(CanvasViewportControl).GetField("_selectionVisualBounds",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(f.Viewport));
            foreach(var leaf in GroupHierarchy.VisibleLeaves(expected))
            {var b=leaf.GetWorldBounds();Assert.InRange(b.CenterX,frame.MinX,frame.MaxX);Assert.InRange(b.CenterY,frame.MinY,frame.MaxY);}
        }
        Assert.Equal(expected is IGroupShape,f.Window.UiCommands.FindCommand("object.ungroup")!.CanExecute(null));
        Assert.All(GroupHierarchy.VisibleLeaves(expected),f.AssertRendered);
    }
    private static void GroupSelectionMenu(UiSmokeWindow f,Core.Point point,string name)
    {
        var at=f.Screen(point);f.Window.MouseDown(at,MouseButton.Right);f.Window.MouseUp(at,MouseButton.Right);f.Flush();
        var menu=f.Viewport.FindControl<MenuItem>(name)!;Assert.True(menu.IsVisible);f.ClickMenu(menu);f.Flush();
    }
    [Theory] [InlineData("canvas")] [InlineData("browser")]
    public Task GroupedSelectionSingleUngroupOpensImmediateParentAndRestoresContextHistory(string access)=>Run(f=>
    {
        var paths=new[]{PathSplitEditingTests.Box(80,80,60),PathSplitEditingTests.Box(100,100,10),PathSplitEditingTests.Box(116,116,8)};
        paths[1].VisualStyle.FillEnabled=true;paths[1].VisualStyle.FillColor=new(220,40,30);
        var piece=new GroupShape(paths,name:"PieceGroup");
        piece.DocumentTransform=new DocumentAffine(1,0,0,1,5,3);
        var other=new GroupShape(new IShape[]{PathSplitEditingTests.Box(180,80,30)},name:"OtherPieceGroup");
        var structural=new GroupShape(new IShape[]{other,piece},name:"StructuralGroup");
        var root=new GroupShape(new IShape[]{structural},name:"RootGroup");
        root.DocumentTransform=new DocumentAffine(1.1,0.2,-0.1,0.9,2,4);
        f.Model.Document.ActiveLayer.AddShape(root);f.Model.Document.NotifyModified();f.Flush();
        var before=ShapeStateCapture.Capture(root);var otherBefore=ShapeStateCapture.Capture(other);
        var worldBounds=paths.Select(p=>p.GetWorldBounds()).ToArray();
        var hit=AffineGeometry.ToWorld(paths[1],new Core.Point(105,105));
        f.Click(hit);AssertGroupSelectionIdentity(f,piece);Assert.Empty(GroupSelectionContext(f));
        f.Command("object.ungroup");
        Assert.Equal(new IShape[]{other}.Concat(paths),structural.Children);
        Assert.Same(root,Assert.Single(f.Model.Document.ActiveLayer.Shapes));Assert.Same(structural,Assert.Single(root.Children));
        Assert.Equal(paths.ToHashSet<IShape>(),f.Selection.GetSelectedShapes().ToHashSet());
        Assert.Equal(paths.ToHashSet<IShape>(),LayerList(f).SelectedItems!.OfType<ObjectBrowserShapeRowViewModel>().Select(r=>r.Shape).ToHashSet());
        Assert.Equal(3,Properties(f).SelectionCount);Assert.True(Properties(f).HasMultipleSelection);
        Assert.Equal(new IGroupShape[]{root,structural},GroupSelectionContext(f));
        Assert.False(f.Window.UiCommands.FindCommand("object.ungroup")!.CanExecute(null));
        Assert.Equal(1,f.Model.Document.History.UndoCount);Assert.True(otherBefore.StateEquals(ShapeStateCapture.Capture(other)));
        Assert.Equal(worldBounds,paths.Select(p=>p.GetWorldBounds()).ToArray());
        void SelectChild()
        {
            var points=new[]{new Core.Point(92,80),new Core.Point(105,105),new Core.Point(120,116)};
            for(var i=0;i<paths.Length;i++)
            {
                f.Command("selection.clear");Thread.Sleep(550);
                if(access=="canvas")f.Click(AffineGeometry.ToWorld(paths[i],points[i]));
                else ClickBrowserRow(f,LayerBrowser(f).Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(r=>r.Shape==paths[i]));
                AssertGroupSelectionIdentity(f,paths[i]);
            }
        }
        SelectChild();var after=ShapeStateCapture.Capture(root);
        f.Command("edit.undo");Assert.True(before.StateEquals(ShapeStateCapture.Capture(root)));
        AssertGroupSelectionIdentity(f,piece);Assert.Empty(GroupSelectionContext(f));
        f.Command("edit.redo");Assert.True(after.StateEquals(ShapeStateCapture.Capture(root)));
        Assert.Equal(paths.ToHashSet<IShape>(),f.Selection.GetSelectedShapes().ToHashSet());
        Assert.Equal(new IGroupShape[]{root,structural},GroupSelectionContext(f));SelectChild();
        GroupSelectionMenu(f,hit,"ExitGroupContextMenuItem");AssertGroupSelectionIdentity(f,structural);
        f.Click(hit);AssertGroupSelectionIdentity(f,structural);
        Assert.True(otherBefore.StateEquals(ShapeStateCapture.Capture(other)));Assert.Equal(1,f.Model.Document.History.UndoCount);
    });
    [Theory] [InlineData("canvas")] [InlineData("browser")] [InlineData("browser-scrolled")]
    public Task GroupedSelectionNearestPieceInsideStructuralAncestors(string access)=>Run(f=>
    {
        GroupShape Piece(double x,string name)
        {
            var paths=new[]{PathSplitEditingTests.Box(x,80,60),PathSplitEditingTests.Box(x+20,100,10),PathSplitEditingTests.Box(x+36,116,8)};
            paths[1].VisualStyle.FillEnabled=true;paths[1].VisualStyle.FillColor=new(220,40,30);
            return new GroupShape(paths,name:name);
        }
        var a=Piece(80,"PieceGroup A");var b=Piece(180,"PieceGroup B");
        var structure=new GroupShape(new IShape[]{a,b},name:"GroupA");
        var root=new GroupShape(new IShape[]{structure},name:"RootGroup");
        f.Model.Document.ActiveLayer.AddShape(root);f.Model.Document.NotifyModified();f.Flush();
        if (access == "browser-scrolled")
        {
            LayerList(f).MaxHeight = 86;
            f.Flush();
        }
        var before=ShapeStateCapture.Capture(root);var bBefore=ShapeStateCapture.Capture(b);
        var positions=a.Children.Select(shape=>shape.GetWorldBounds()).ToArray();
        void SelectPiece(GroupShape piece,Core.Point point)
        {
            f.Command("selection.clear");
            if(access=="canvas")f.Click(point);
            else ClickBrowserRow(f,LayerBrowser(f).Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(r=>r.Shape==piece.Children[1]));
            AssertGroupSelectionIdentity(f,piece);Assert.Empty(GroupSelectionContext(f));
        }
        // Path2 has two structural ancestors above its ordinary piece group.
        SelectPiece(a,new Core.Point(105,105));
        f.Drag(new Core.Point(105,105),new Core.Point(120,115));AssertGroupSelectionIdentity(f,a);
        var moved=a.Children.Select(shape=>shape.GetWorldBounds()).ToArray();
        var dx=moved[0].CenterX-positions[0].CenterX;var dy=moved[0].CenterY-positions[0].CenterY;
        Assert.NotEqual(0,dx);Assert.NotEqual(0,dy);
        for(var i=1;i<positions.Length;i++)
        {Assert.Equal(dx,moved[i].CenterX-positions[i].CenterX,8);Assert.Equal(dy,moved[i].CenterY-positions[i].CenterY,8);}
        Assert.True(bBefore.StateEquals(ShapeStateCapture.Capture(b)));Assert.Equal(1,f.Model.Document.History.UndoCount);
        var after=ShapeStateCapture.Capture(root);
        SelectPiece(b,new Core.Point(205,105));
        f.Command("edit.undo");Assert.True(before.StateEquals(ShapeStateCapture.Capture(root)));AssertGroupSelectionIdentity(f,a);
        f.Command("edit.redo");Assert.True(after.StateEquals(ShapeStateCapture.Capture(root)));AssertGroupSelectionIdentity(f,a);
        SelectPiece(b,new Core.Point(205,105));
        GroupSelectionMenu(f,new Core.Point(205,105),"EnterGroupContextMenuItem");
        Assert.Equal(new IGroupShape[]{root,structure,b},GroupSelectionContext(f));
        f.Click(new Core.Point(205,105));AssertGroupSelectionIdentity(f,b.Children[1]);
        GroupSelectionMenu(f,new Core.Point(205,105),"ExitGroupContextMenuItem");AssertGroupSelectionIdentity(f,b);
        f.Click(new Core.Point(205,105));AssertGroupSelectionIdentity(f,b);
        var bChildren=b.Children.ToArray();
        f.Command("object.ungroup");
        Assert.DoesNotContain(b,structure.Children);Assert.Equal(new IShape[]{a}.Concat(bChildren),structure.Children);
        // The released children are now selectable at the explicit enclosing level.
        Thread.Sleep(550);
        f.Click(new Core.Point(205,105));AssertGroupSelectionIdentity(f,structure.Children[2]);
        f.Command("edit.undo");Assert.Equal(new IShape[]{a,b},structure.Children);AssertGroupSelectionIdentity(f,b);
        f.Command("edit.redo");Assert.Equal(new IShape[]{a}.Concat(bChildren),structure.Children);
    });
    [Theory] [InlineData("contour")] [InlineData("decoration")]
    public Task GroupedSelectionRepeatedCanvasClicksNeverEnterOrSelectAnInternalPath(string target)=>Run(f=>
    {
        var (group,contour,decoration)=GroupSelectionScene(f);
        var otherPath=PathSplitEditingTests.Box(121,121,8);otherPath.VisualStyle.FillEnabled=true;
        var other=new GroupShape(new IShape[]{otherPath,PathSplitEditingTests.Box(132,132,3)},name:"Autre pièce");
        f.Model.Document.ActiveLayer.AddShape(other);f.Model.Document.NotifyModified();f.Flush();var state=ShapeStateCapture.Capture(group);
        var hit=target=="contour"?new Core.Point(92,80):new Core.Point(105,105);
        for(var i=0;i<4;i++)
        {f.Click(hit);AssertGroupSelectionIdentity(f,group);Assert.Empty(GroupSelectionContext(f));}
        // Its visible child is inside the previous group's frame. Precise ink
        // wins over that frame, then resolves to its own ordinary group.
        f.Click(new Core.Point(125,125));AssertGroupSelectionIdentity(f,other);Assert.Empty(GroupSelectionContext(f));
        f.Click(hit);AssertGroupSelectionIdentity(f,group);
        Assert.True(state.StateEquals(ShapeStateCapture.Capture(group)));Assert.Equal(0,f.Model.Document.History.UndoCount);
    });
    [Fact] public Task GroupedSelectionBrowserChildClickUsesTheSameGroupIdentity()=>Run(f=>
    {
        var (group,contour,decoration)=GroupSelectionScene(f);
        foreach(var child in new[]{decoration,contour,decoration})
        {ClickBrowserRow(f,LayerBrowser(f).Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(r=>r.Shape==child));AssertGroupSelectionIdentity(f,group);Assert.Empty(GroupSelectionContext(f));}
    });
    [Theory] [InlineData("canvas")] [InlineData("browser")]
    public Task GroupedSelectionExplicitEnterAndExitAllowChildrenOnlyInEnteredContext(string access)=>Run(f=>
    {
        var (group,contour,decoration)=GroupSelectionScene(f);var state=ShapeStateCapture.Capture(group);
        GroupSelectionMenu(f,new Core.Point(105,105),"EnterGroupContextMenuItem");Assert.Equal(new IGroupShape[]{group},GroupSelectionContext(f));
        if(access=="canvas")f.Click(new Core.Point(105,105));
        else ClickBrowserRow(f,LayerBrowser(f).Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(r=>r.Shape==decoration));
        AssertGroupSelectionIdentity(f,decoration);
        GroupSelectionMenu(f,new Core.Point(105,105),"ExitGroupContextMenuItem");Assert.Empty(GroupSelectionContext(f));AssertGroupSelectionIdentity(f,group);
        f.Click(new Core.Point(105,105));AssertGroupSelectionIdentity(f,group);Assert.Empty(GroupSelectionContext(f));
        Assert.True(state.StateEquals(ShapeStateCapture.Capture(group)));Assert.Equal(0,f.Model.Document.History.UndoCount);
    });
    [Theory] [InlineData("canvas")] [InlineData("browser")]
    public Task GroupedSelectionNestedGroupsResolveAtEachExplicitlyEnteredLevel(string access)=>Run(f=>
    {
        var (outer,contour,decoration)=GroupSelectionScene(f);outer.RemoveChild(decoration);
        var inner=new GroupShape(new IShape[]{decoration,PathSplitEditingTests.Box(116,116,8)},name:"Décor interne");outer.AddChild(inner);
        f.Model.Document.NotifyModified();LayerBrowser(f).RefreshTree();BatchInvoke(f,"RedrawShapes");f.Flush();
        void SelectDecoration()
        {if(access=="canvas")f.Click(new Core.Point(105,105));else ClickBrowserRow(f,LayerBrowser(f).Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(r=>r.Shape==decoration));}
        SelectDecoration();AssertGroupSelectionIdentity(f,inner);Assert.Empty(GroupSelectionContext(f));
        GroupSelectionMenu(f,new Core.Point(92,80),"EnterGroupContextMenuItem");SelectDecoration();AssertGroupSelectionIdentity(f,inner);
        Assert.Equal(new IGroupShape[]{outer},GroupSelectionContext(f));
        GroupSelectionMenu(f,new Core.Point(105,105),"EnterGroupContextMenuItem");SelectDecoration();AssertGroupSelectionIdentity(f,decoration);
        Assert.Equal(new IGroupShape[]{outer,inner},GroupSelectionContext(f));
        GroupSelectionMenu(f,new Core.Point(105,105),"ExitGroupContextMenuItem");AssertGroupSelectionIdentity(f,inner);SelectDecoration();AssertGroupSelectionIdentity(f,inner);
        GroupSelectionMenu(f,new Core.Point(105,105),"ExitGroupContextMenuItem");AssertGroupSelectionIdentity(f,outer);SelectDecoration();AssertGroupSelectionIdentity(f,inner);
        Assert.Empty(GroupSelectionContext(f));Assert.Equal(0,f.Model.Document.History.UndoCount);
    });
    [Fact] public Task GroupedSelectionUngroupAllowsIndividualClicksWithExactZAndHistory()=>Run(f=>
    {
        var (group,contour,decoration)=GroupSelectionScene(f);var before=ShapeStateCapture.Capture(group);
        f.Click(new Core.Point(105,105));AssertGroupSelectionIdentity(f,group);f.Command("object.ungroup");
        Assert.Equal(new IShape[]{contour,decoration},f.Model.Document.ActiveLayer.Shapes);Assert.Equal(1,f.Model.Document.History.UndoCount);
        Assert.False(f.Window.UiCommands.FindCommand("object.ungroup")!.CanExecute(null));
        Thread.Sleep(550); // A fresh primary click, not the existing Path double-click gesture.
        f.Click(new Core.Point(105,105));AssertGroupSelectionIdentity(f,decoration);Assert.Empty(GroupSelectionContext(f));
        f.Command("selection.clear");f.Click(new Core.Point(92,80));AssertGroupSelectionIdentity(f,contour);
        f.Command("edit.undo");Assert.Same(group,Assert.Single(f.Model.Document.ActiveLayer.Shapes));AssertGroupSelectionIdentity(f,group);
        Assert.True(before.StateEquals(ShapeStateCapture.Capture(group)));f.Click(new Core.Point(105,105));AssertGroupSelectionIdentity(f,group);
        f.Command("edit.redo");Assert.Equal(new IShape[]{contour,decoration},f.Model.Document.ActiveLayer.Shapes);Assert.Empty(GroupSelectionContext(f));
        f.Command("selection.clear");Thread.Sleep(550);f.Click(new Core.Point(105,105));AssertGroupSelectionIdentity(f,decoration);
    });
    [Fact] public Task GroupedSelectionGroupingUndoRedoRestoresContextAndSelectionIdentities()=>Run(f=>
    {
        var a=PathSplitEditingTests.Box(80,80,15);var b=PathSplitEditingTests.Box(110,80,15);
        f.Model.Document.ActiveLayer.AddShape(a);f.Model.Document.ActiveLayer.AddShape(b);f.Model.Document.NotifyModified();f.Command("selection.selectAll");
        var before=ShapeStateCapture.CaptureMany(new[]{a,b});f.Command("object.group");var group=Assert.IsType<GroupShape>(Assert.Single(f.Model.Document.ActiveLayer.Shapes));
        Assert.Empty(GroupSelectionContext(f));f.Click(new Core.Point(116,80));AssertGroupSelectionIdentity(f,group);
        GroupSelectionMenu(f,new Core.Point(116,80),"EnterGroupContextMenuItem");f.Click(new Core.Point(116,80));AssertGroupSelectionIdentity(f,b);
        f.Command("edit.undo");Assert.Empty(GroupSelectionContext(f));Assert.Equal(new IShape[]{a,b},f.Model.Document.ActiveLayer.Shapes);
        Assert.True(ShapeStateCapture.Equivalent(before,ShapeStateCapture.CaptureMany(new[]{a,b})));Assert.False(f.Window.UiCommands.FindCommand("object.ungroup")!.CanExecute(null));
        f.Command("edit.redo");Assert.Empty(GroupSelectionContext(f));AssertGroupSelectionIdentity(f,group);f.Click(new Core.Point(116,80));AssertGroupSelectionIdentity(f,group);
    });
    [Theory] [InlineData(false)] [InlineData(true)]
    public Task GroupedSelectionSeparatedPiecesStayClosedToChildSelectionUntilExplicitEntry(bool enteredParent)=>Run(f=>
    {
        var source=PathSeparateHereTests.Outer();source.Translate(80,80);var decoration=PathSplitEditingTests.Box(84,104,4);
        var parent=new GroupShape(new IShape[]{source,decoration},name:"Dessin");
        if(enteredParent)f.Model.Document.ActiveLayer.AddShape(parent);
        else
        {parent.RemoveChild(source);parent.RemoveChild(decoration);f.Model.Document.ActiveLayer.AddShape(source);f.Model.Document.ActiveLayer.AddShape(decoration);}
        f.Model.Document.NotifyModified();f.Flush();
        if(enteredParent)GroupSelectionMenu(f,new Core.Point(92,80),"EnterGroupContextMenuItem");
        f.Selection.Select(source);f.Flush();f.Command("path.nodes.edit");ChooseHereNodes(f,source,source.Nodes[1],source.Nodes[4]);
        var at=f.Screen(source.Nodes[4].Position);f.Window.MouseDown(at,MouseButton.Right);f.Window.MouseUp(at,MouseButton.Right);f.Flush();
        f.ClickMenu(f.Viewport.FindControl<MenuItem>("SeparateHereContextMenuItem")!);WaitPathSplit(f);
        var groups=(enteredParent?parent.Children:f.Model.Document.ActiveLayer.Shapes).OfType<GroupShape>().ToArray();Assert.Equal(2,groups.Length);
        Assert.Equal(groups.ToHashSet<IShape>(),f.Selection.GetSelectedShapes().ToHashSet());
        Assert.Equal(enteredParent?new IGroupShape[]{parent}:Array.Empty<IGroupShape>(),GroupSelectionContext(f));
        var piece=Assert.Single(groups,g=>g.Children.Contains(decoration));
        if(enteredParent)GroupSelectionMenu(f,new Core.Point(86,106),"ExitGroupContextMenuItem");
        f.Command("selection.clear");Assert.Empty(GroupSelectionContext(f));
        for(var i=0;i<3;i++){f.Click(new Core.Point(86,106));AssertGroupSelectionIdentity(f,piece);}
        ClickBrowserRow(f,LayerBrowser(f).Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(r=>r.Shape==decoration));AssertGroupSelectionIdentity(f,piece);
        Assert.Equal(1,f.Model.Document.History.UndoCount);f.Command("edit.undo");Assert.Same(source,Assert.Single(f.Selection.GetSelectedShapes()));
        f.Command("edit.redo");Assert.Equal(groups.ToHashSet<IShape>(),f.Selection.GetSelectedShapes().ToHashSet());
        f.Command("selection.clear");f.Click(new Core.Point(86,106));AssertGroupSelectionIdentity(f,piece);
        Assert.Empty(GroupSelectionContext(f));
    });
}
