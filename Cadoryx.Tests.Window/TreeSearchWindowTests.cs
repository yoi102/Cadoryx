using System.Windows;
using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels.Toolboxes;
using Cadoryx.wpf.Views.Toolboxes;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-06: finding a body by its name took five steps: type, Enter, the list opens, click a hit, click "Locate result".
/// The tree is searched while the name is typed, and a hit that is clicked is shown and selected at once.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheTreeIsSearchedWhileTypingAndAClickedHitIsShownAtOnce()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Bracket"));
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(80,0,0)),"Bolt head"));
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(120,0,0)),"Bolt nut"));
        await Until(()=>viewport.VisibleBodyCount==3);
        var view=Tree(window).OfType<ModelTreeToolboxView>().Single(v=>v.IsVisible);var tree=(ModelTreeToolboxViewModel)view.DataContext;
        var box=(TextBox)view.FindName("SearchInput");var list=(ListBox)view.FindName("SearchResultsList");
        // No button under the list to show the hit that was clicked.
        Assert.Null(view.FindName("LocateResultButton"));

        // Typed, not entered: a moment after the typing rests the hits are listed.
        box.Text="bo";box.Text="bol";box.Text="bolt";
        Assert.Empty(tree.SearchResults);
        await Until(()=>tree.SearchResults.Count==2,()=>$"{tree.SearchResults.Count} hits for \"{tree.SearchText}\" ({tree.SearchSummary})");
        Assert.True(tree.ShowSearchResults);Assert.True(tree.HasCurrentSearch);
        Assert.Equal(new[]{"Bolt head","Bolt nut"},tree.SearchResults.Select(hit=>hit.Name).Order());
        // The search is not run again for the same text: the list is not emptied under the pointer.
        var hits=tree.SearchResults.ToArray();
        view.SearchTypedText();await HiddenDesktop.Settle((int)ModelTreeToolboxView.SearchDelay.TotalMilliseconds+200);
        Assert.Equal(hits,tree.SearchResults.ToArray());

        // A click on a hit selects that body and leaves the list open for the next click.
        var nut=tree.SearchResults.Single(hit=>hit.Name=="Bolt nut");
        list.SelectedItem=nut;await HiddenDesktop.Settle(100);
        var chosen=Assert.Single(document.Selection.Items);
        Assert.Equal("Bolt nut",document.Session.Snapshot.Bodies[chosen.BodyId].Name);
        Assert.True(tree.ShowSearchResults);Assert.Equal(2,tree.SearchResults.Count);
        var head=tree.SearchResults.Single(hit=>hit.Name=="Bolt head");
        list.SelectedItem=head;await HiddenDesktop.Settle(100);
        Assert.Equal("Bolt head",document.Session.Snapshot.Bodies[Assert.Single(document.Selection.Items).BodyId].Name);

        // Other text: the old hits go at once, the new ones come when the typing rests; an empty box lists nothing.
        box.Text="bracket";Assert.Empty(tree.SearchResults);
        await Until(()=>tree.SearchResults.Count==1,()=>$"{tree.SearchResults.Count} hits for \"{tree.SearchText}\"");
        box.Text="";await HiddenDesktop.Settle((int)ModelTreeToolboxView.SearchDelay.TotalMilliseconds+200);
        Assert.Empty(tree.SearchResults);Assert.False(tree.ShowSearchResults);
    });
}
