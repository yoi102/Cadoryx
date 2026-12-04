using Cadoryx.Db;
using Cadoryx.Rendering;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>
/// 2026-12-04, FreeCAD's "Hide all objects", "Toggle all objects" and "Toggle transparency": what the views show of a document's
/// bodies, and which they draw see-through.
/// </summary>
public sealed class ReviewVisibilityTests
{
    private static readonly OccurrencePath Path=new(DocumentId.New(),[]);
    private static InstanceBodyKey Key()=>new(Path,BodyId.New());

    [Fact]
    public void AllBodiesAreHiddenAtOnceAndTheShownAndTheHiddenSwapped()
    {
        var a=Key();var b=Key();var c=Key();InstanceBodyKey[] all=[a,b,c];
        var visibility=new ReviewVisibility();
        Assert.All(all,key=>Assert.True(visibility.Shows(key)));Assert.False(visibility.IsFiltered);
        visibility.HideAll(all);Assert.All(all,key=>Assert.False(visibility.Shows(key)));Assert.True(visibility.IsFiltered);
        // Swapping all hidden shows all; swapping one hidden shows only that one.
        visibility.Invert(all);Assert.All(all,key=>Assert.True(visibility.Shows(key)));Assert.False(visibility.IsFiltered);
        visibility.Hide([b]);visibility.Invert(all);
        Assert.Equal(new[]{false,true,false},all.Select(visibility.Shows));
        // An isolation is swapped the same way: what it left out is shown, and the isolation is over.
        visibility.Reset();visibility.Isolate([a]);Assert.Equal(new[]{true,false,false},all.Select(visibility.Shows));
        visibility.Invert(all);Assert.Equal(new[]{false,true,true},all.Select(visibility.Shows));
        visibility.HideAll(all);visibility.Reset();Assert.False(visibility.IsFiltered);
    }

    [Fact]
    public void BodiesAreSeeThroughOneByOne()
    {
        var a=Key();var b=Key();var visibility=new ReviewVisibility();
        Assert.False(visibility.ToggleSeeThrough([]));Assert.False(visibility.ClearSeeThrough());Assert.Empty(visibility.SeeThrough);
        Assert.True(visibility.ToggleSeeThrough([a]));Assert.Equal(new[]{a},visibility.SeeThrough);
        // One of two is see-through already: both become see-through. Both are: both become solid.
        Assert.True(visibility.ToggleSeeThrough([a,b]));Assert.Equal(2,visibility.SeeThrough.Count);
        Assert.True(visibility.ToggleSeeThrough([a,b]));Assert.Empty(visibility.SeeThrough);
        // Being see-through is not being filtered, and showing all does not change it.
        visibility.ToggleSeeThrough([b]);Assert.False(visibility.IsFiltered);visibility.Reset();Assert.Equal(new[]{b},visibility.SeeThrough);
        Assert.True(visibility.ClearSeeThrough());Assert.Empty(visibility.SeeThrough);
    }
}
