using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Db;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using MahApps.Metro.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-06: the placement of the selected instance had three buttons, "Rename" beside each of the two names and "Apply
/// instance placement" under seven numbers, and what was typed did nothing until its button was clicked. Enter in a field does
/// it now, and the buttons are gone.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task EnterInTheInstancePlacementMovesAndRenamesWithoutAButton()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        document.Selection.Replace([Pick(document,item.BodyId)]);await HiddenDesktop.Settle(250);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var placement=Tree(properties).OfType<InstancePlacementView>().Single();
        var expander=(Expander)placement.FindName("PlacementExpander");
        // Closed until asked for; no button to rename or to apply in it.
        Assert.False(expander.IsExpanded);expander.IsExpanded=true;await HiddenDesktop.Settle(200);
        foreach(var button in new[]{"RenameOccurrenceButton","RenameDefinitionButton"})Assert.Null(placement.FindName(button));
        Assert.DoesNotContain(Tree(placement).OfType<Button>().Where(b=>b.IsVisible),b=>b.Command is not null&&ReferenceEquals(b.Command,((Cadoryx.ViewModels.InstancePlacementViewModel)placement.DataContext).ApplyCommand));
        Assert.True(((TextBlock)placement.FindName("EnterHint")).IsVisible);
        void Enter(UIElement at)=>at.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(placement)!,0,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent});
        Vector3d Place()=>document.Scene.Items.Single(i=>i.BodyId==item.BodyId).WorldTransform.Translation;

        // A number typed and Enter: the instance is where the number says. Left alone, a typed number moves nothing.
        var x=(NumericUpDown)placement.FindName("XInput");var start=Place();
        x.Value=start.X+25;await HiddenDesktop.Settle(200);
        Assert.Equal(start,Place());
        Enter(x);
        await Until(()=>Math.Abs(Place().X-(start.X+25))<1e-9,()=>$"The instance is at {Place()} after Enter.");
        // Undo takes the move back.
        await document.Session.UndoAsync();await HiddenDesktop.Settle(200);Assert.Equal(start,Place());

        // A name typed and Enter: the instance has the name.
        var name=(TextBox)placement.FindName("OccurrenceNameInput");
        name.Text="Bracket left";Enter(name);
        await Until(()=>document.Session.Snapshot.EnumerateOccurrences().Any(o=>o.Name=="Bracket left"),()=>"The instance was not renamed: "+string.Join(", ",document.Session.Snapshot.EnumerateOccurrences().Select(o=>o.Name)));
        // Enter somewhere else in the section (a button of the structure actions, say) is not the placement's.
        Assert.Null(placement.CommandFor(expander));

        // Review of 2026-12-06: Enter only was not enough. Esc shows the instance as it is again; Enter on a value that was not
        // changed makes no step of the history; the view model changes only what was changed.
        var vm=(Cadoryx.ViewModels.InstancePlacementViewModel)placement.DataContext;var snapshot=document.Session.Snapshot;
        name.Text="Not kept";name.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(placement)!,0,Key.Escape){RoutedEvent=Keyboard.KeyDownEvent});
        await HiddenDesktop.Settle(100);Assert.Equal("Bracket left",name.Text);Assert.Same(snapshot,document.Session.Snapshot);
        Enter(name);Enter(x);await HiddenDesktop.Settle(200);
        Assert.Same(snapshot,document.Session.Snapshot);Assert.False(vm.HasPlacementChanges);Assert.False(vm.HasInstanceNameChanges);
        // A value changed and the field left (here: the command that leaving runs) is applied, once.
        x.Value=start.X+7;Assert.True(vm.HasPlacementChanges);
        await vm.ApplyCommand.ExecuteAsync(null);await HiddenDesktop.Settle(150);
        Assert.Equal(start.X+7,Place().X,9);Assert.False(vm.HasPlacementChanges);
        var moved=document.Session.Snapshot;await vm.ApplyCommand.ExecuteAsync(null);Assert.Same(moved,document.Session.Snapshot);

        // Leaving a field applies at once, before a click elsewhere (in the model tree, say) selects another instance and the
        // fields are loaded for it (review of 2026-12-06: run later, the change was lost). Here: the field loses its focus, and
        // in the same moment nothing is selected any more.
        x.Value=start.X+11;
        System.Windows.Input.Keyboard.ClearFocus();x.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));document.Selection.Replace([]);
        await Until(()=>Math.Abs(Place().X-(start.X+11))<1e-9,()=>$"The change was lost when the field was left: {Place()}");
    });
}
