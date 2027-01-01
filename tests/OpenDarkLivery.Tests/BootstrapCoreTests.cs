using OpenDarkLivery.Core;

namespace OpenDarkLivery.Tests;

public class BootstrapCoreTests
{
    [Fact]
    public void HistoryRestoresIdentitySelectionAndBranches()
    {
        var d = new LiveryDocument(); var first = d.Add(ItemKind.Rectangle);
        var second = d.Add(ItemKind.Ellipse);
        d.Select(new[] { first.Id, second.Id });
        var before = d.Items.ToArray();
        d.TransformAroundSelection(35, 1.2);
        var after = d.Items.ToArray();
        d.History.Undo(); Assert.Equal(before, d.Items); Assert.Equal(2, d.Selection.Count);
        d.History.Redo(); Assert.Equal(after, d.Items);
        d.DeleteSelection(); Assert.Empty(d.Items);
        d.History.Undo(); Assert.Equal(after, d.Items); Assert.Equal(2, d.Selection.Count);
        d.History.Undo(); d.TransformSelection(DocumentAffine.Translation(10, 20));
        Assert.False(d.History.CanRedo);
        Assert.Equal(first.Id, d.Items[0].Id);
    }
    [Fact]
    public void InvalidTransformAndEmptyCommandsLeaveHistoryUntouched()
    {
        var d = new LiveryDocument(); d.DeleteSelection(); Assert.False(d.History.CanUndo);
        d.Add(ItemKind.Rectangle); var before = d.Items.ToArray(); var count = d.History.UndoCount;
        Assert.Throws<ArgumentException>(() => d.TransformSelection(DocumentAffine.Scale(0, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => d.TransformAroundSelection(double.NaN, 1));
        Assert.Equal(before, d.Items); Assert.Equal(count, d.History.UndoCount);
    }
    [Fact]
    public void AffineInverseAndRotatedHitTest()
    {
        var d = new LiveryDocument(); d.Add(ItemKind.Rectangle);
        d.TransformAroundSelection(31, 1.7); var item = d.Items[0];
        var point = new Point(20, 25); var world = item.Transform.Apply(point);
        var restored = item.Transform.Inverse().Apply(world);
        Assert.Equal(point.X, restored.X, 8); Assert.Equal(point.Y, restored.Y, 8);
        Assert.True(item.Contains(world)); Assert.False(item.Contains(item.Transform.Apply(new Point(-2, -2))));
    }
    [Fact]
    public void TextUndoAndHistoryLimitSavePointNavigation()
    {
        var d = new LiveryDocument(); d.Add(ItemKind.Text, "avant"); d.History.MarkSavePoint();
        d.SetText("après"); Assert.False(d.History.IsAtSavePoint);
        d.History.Undo(); Assert.Equal("avant", d.Items[0].Text); Assert.True(d.History.IsAtSavePoint);
        d.History.Redo(); var state = d.History.Steps.Last().StateId;
        d.TransformSelection(DocumentAffine.Translation(1, 0)); Assert.True(d.History.NavigateTo(state));
        Assert.Equal("après", d.Items[0].Text);
        for (int i = 0; i < 110; i++) d.TransformSelection(DocumentAffine.Translation(1, 0));
        Assert.Equal(100, d.History.UndoCount); Assert.False(d.History.NavigateTo(-999));
    }
    [Fact]
    public void ImageBudgetIncludesDeletedAssetsAndHistorySharesBytes()
    {
        var d = new LiveryDocument();
        var image = new ImageAsset(System.Collections.Immutable.ImmutableArray.Create<byte>(1, 2, 3), 4000, 4000);
        d.Add(ItemKind.Image, image: image);
        d.DeleteSelection();
        Assert.Throws<ArgumentException>(() => d.Add(ItemKind.Image, image: image with { Bytes = System.Collections.Immutable.ImmutableArray.Create<byte>(4) }));
        Assert.Empty(d.Items); Assert.Equal(2, d.History.UndoCount);
        d.History.Undo(); Assert.Same(image, d.Items.Single().Image);
        d.TransformAroundSelection(15, 1.1); Assert.Same(image, d.Items.Single().Image);
    }
}
