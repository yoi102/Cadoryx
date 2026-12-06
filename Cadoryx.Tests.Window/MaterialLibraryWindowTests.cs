using System.Windows.Controls;
using Cadoryx.ViewModels.Toolboxes;
using Cadoryx.wpf.Views.Toolboxes;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-06 (user: "做材料库"): in the Properties panel the material list offers the library after the document's materials; a
/// library material chosen there is in the document and on the body at once. Before, a new document's list was empty.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task AMaterialOfTheLibraryIsChosenInThePropertiesPanel()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        document.Selection.Replace([Pick(document,item.BodyId)]);await HiddenDesktop.Settle(250);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var list=(ComboBox)properties.FindName("MaterialInput");
        Assert.True(list.IsVisible);Assert.Empty(document.Session.Snapshot.Materials);
        // A new document has no material of its own: the library is offered, each named as the library's.
        var choices=list.Items.OfType<MaterialChoice>().ToArray();
        // Review of 2026-12-06: the arrow keys on the closed list open it instead of choosing the next row, which would add a
        // material of the library at each row; letters do not choose either.
        Assert.False(list.IsTextSearchEnabled);
        list.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(list)!,0,System.Windows.Input.Key.Down){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent});
        await HiddenDesktop.Settle(150);
        Assert.True(list.IsDropDownOpen);Assert.Null(list.SelectedItem);Assert.Empty(document.Session.Snapshot.Materials);
        list.IsDropDownOpen=false;await HiddenDesktop.Settle(100);
        Assert.NotEmpty(choices);Assert.All(choices,c=>Assert.NotNull(c.Library));
        Assert.Contains(choices,c=>c.Label=="S235JR（材料库）");
        // Chosen in the list as the user chooses: the material is the document's and the body's.
        list.SelectedItem=choices.Single(c=>c.Library!.Name=="S235JR");
        await Until(()=>document.Session.Snapshot.Materials.Count==1&&document.Session.Snapshot.Bodies[item.BodyId].MaterialId is not null,()=>document.ToolStatus);
        await HiddenDesktop.Settle(200);
        var material=document.Session.Snapshot.Materials.Values.Single();Assert.Equal("S235JR",material.Name);
        // The list shows it as the document's, chosen; the status bar says where the values came from.
        Assert.Equal(material.Id,((MaterialChoice)list.SelectedItem).Id);Assert.Equal("S235JR",((MaterialChoice)list.SelectedItem).Label);
        Assert.Contains("S235JR",main.StatusText);
    });
}
