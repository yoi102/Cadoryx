using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// The model tree in the real main window (Cadoryx.wpf ModelTreeToolboxView; WPF tests: HandFeelWindowTests, TreeSearchWindowTests): the
/// document's selection and the tree's follow each other, Ctrl+click adds a body, F2 renames in place, Del deletes, double click edits a
/// feature, the rows' menus are filled and bound, the search runs while typing, and a dropped rollback bar rolls the history back.
/// </summary>
public sealed class ModelTreePanelTests
{
    private static IEnumerable<ModelTreeItemViewModel> All(IEnumerable<ModelTreeItemViewModel> rows)
    {foreach(var row in rows){yield return row;foreach(var child in All(row.Children))yield return child;}}
    private static async Task ExpandAllAsync(ModelTreeToolboxViewModel vm)
    {
        bool changed;
        do
        {
            changed=false;
            foreach(var row in All(vm.Items).ToList())if(!row.IsExpanded&&row.Children.Count>0){row.IsExpanded=true;changed=true;}
        }
        while(changed);
        await PanelSession.Settle();
    }
    private static ModelTreeItemViewModel BodyRow(ModelTreeToolboxViewModel vm,string name)=>All(vm.Items).Single(r=>r.Name==name&&r.Target is not null);
    private static Panel RowPanel(ModelTreeToolboxView view,ModelTreeItemViewModel row)=>
        view.GetVisualDescendants().OfType<Panel>().First(p=>p.Name=="Row"&&ReferenceEquals(p.DataContext,row));

    private static async Task<(PanelSession Session,ModelTreeToolboxView View,TreeView Tree,ModelTreeToolboxViewModel Vm)> OpenAsync()
    {
        var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");
        await session.AddBoxAsync("Small",80,5);
        var view=session.View<ModelTreeToolboxView>();
        var vm=session.Main.ModelTree;
        await ExpandAllAsync(vm);
        return (session,view,PanelSession.Named<TreeView>(view,"ModelTree"),vm);
    }

    [AvaloniaFact]
    public async Task TheTreeShowsTheBodiesAndTheSelectionGoesBothWays()
    {
        var (session,view,tree,vm)=await OpenAsync();
        await using(session)
        {
            Assert.Same(vm,view.DataContext);
            Assert.Same(vm.Items,tree.ItemsSource);
            var names=view.GetVisualDescendants().OfType<TextBlock>().Where(t=>t.Name=="RowName").Select(t=>t.Text).ToArray();
            Assert.Contains("Block",names);Assert.Contains("Small",names);

            // The document selects: the tree selects the row.
            session.Document.Selection.Replace([session.Target("Small")]);
            await PanelSession.Until(()=>tree.SelectedItem is ModelTreeItemViewModel {Name:"Small"},"the tree to select Small");

            // A click on a row selects its body in the document.
            await session.ClickAsync(RowPanel(view,BodyRow(vm,"Block")));
            Assert.Equal(new[]{session.Target("Block")},session.Document.Selection.Items.ToArray());
            Assert.Equal("Block",(tree.SelectedItem as ModelTreeItemViewModel)?.Name);

            // Ctrl+click adds a body to the selection; the tree's own selected row stays.
            await session.ClickAsync(RowPanel(view,BodyRow(vm,"Small")),RawInputModifiers.Control);
            Assert.Equal(2,session.Document.Selection.Items.Length);
            Assert.True(BodyRow(vm,"Small").IsChecked);
            Assert.Contains("checked",RowPanel(view,BodyRow(vm,"Small")).Classes);
            Assert.Equal("Block",(tree.SelectedItem as ModelTreeItemViewModel)?.Name);

            // Ctrl+click again takes it out.
            await session.ClickAsync(RowPanel(view,BodyRow(vm,"Small")),RawInputModifiers.Control);
            Assert.Equal(new[]{session.Target("Block")},session.Document.Selection.Items.ToArray());
        }
    }

    [AvaloniaFact]
    public async Task F2RenamesInPlaceEnterAppliesEscCancelsAndDelDeletes()
    {
        var (session,view,tree,vm)=await OpenAsync();
        await using(session)
        {
            await session.ClickAsync(RowPanel(view,BodyRow(vm,"Block")));
            await session.PressAsync(tree,Key.F2);
            var row=BodyRow(vm,"Block");
            Assert.True(row.IsRenaming);
            var box=view.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Name=="RenameInput"&&ReferenceEquals(t.DataContext,row));
            await PanelSession.Until(()=>box.IsFocused,"the rename box to take the keyboard");
            Assert.Equal("Block",box.SelectedText);
            await session.TypeAsync("Bracket");
            Assert.Equal("Bracket",row.EditName);
            await session.PressAsync(box,Key.Enter);
            await PanelSession.Until(()=>session.HasBody("Bracket"),"the body to be renamed");
            Assert.False(session.HasBody("Block"));

            // Esc gives a rename up.
            await ExpandAllAsync(vm);
            await session.ClickAsync(RowPanel(view,BodyRow(vm,"Small")));
            await session.PressAsync(tree,Key.F2);
            var small=BodyRow(vm,"Small");
            var smallBox=view.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Name=="RenameInput"&&ReferenceEquals(t.DataContext,small));
            await PanelSession.Until(()=>smallBox.IsFocused,"the rename box to take the keyboard");
            await session.TypeAsync("Nothing");
            await session.PressAsync(smallBox,Key.Escape);
            Assert.False(small.IsRenaming);
            Assert.True(session.HasBody("Small"));
            Assert.False(session.HasBody("Nothing"));

            // Del deletes the selected row's body.
            await session.PressAsync(tree,Key.Delete);
            await PanelSession.Until(()=>!session.HasBody("Small"),()=>$"the body to be deleted (status: {session.Main.StatusText}; selected: {(tree.SelectedItem as ModelTreeItemViewModel)?.Name}; keyboard: {session.Window.FocusManager?.GetFocusedElement()})");
        }
    }

    [AvaloniaFact]
    public async Task ABodyRowsMenuIsFilledFromTheStartAndIsolatesFocusesHidesRenamesAndDeletes()
    {
        var (session,view,tree,vm)=await OpenAsync();
        await using(session)
        {
            var row=BodyRow(vm,"Small");
            var panel=RowPanel(view,row);
            // Every row has its own menu before the first right click, and keeps it.
            var menu=panel.ContextMenu;
            Assert.NotNull(menu);
            Assert.NotSame(menu,RowPanel(view,BodyRow(vm,"Block")).ContextMenu);
            await session.ClickAsync(PanelSession.Named<TextBlock>(panel,"RowName"),button:MouseButton.Right);
            Assert.Same(menu,panel.ContextMenu);
            await PanelSession.Until(()=>menu.IsOpen,"the row's menu to open");
            // The right click selects nothing (as in the WPF tree); the menu's items select the row they act on.
            Assert.Empty(session.Document.Selection.Items);
            var items=menu.Items.OfType<MenuItem>().ToArray();
            var headers=items.Select(i=>i.Header as string).ToArray();
            Assert.Contains(Strings.ReviewFocus,headers);Assert.Contains(Strings.ReviewIsolate,headers);Assert.Contains(Strings.ReviewHide,headers);
            Assert.Contains(Strings.Rename,headers);Assert.Contains(Strings.Delete,headers);
            Assert.Equal(new KeyGesture(Key.F2),items.Single(i=>(string?)i.Header==Strings.Rename).InputGesture);
            // The keys are written as the WPF tree writes them (its InputGestureText "F2" and "Del", not Avalonia's "Delete").
            Assert.Equal("F2",Cadoryx.Ava.Controls.Shell.MenuGesture.Shown(items.Single(i=>(string?)i.Header==Strings.Rename)));
            Assert.Equal("Del",Cadoryx.Ava.Controls.Shell.MenuGesture.Shown(items.Single(i=>(string?)i.Header==Strings.Delete)));

            // Isolate acts on the row clicked, which becomes the selection first.
            items.Single(i=>(string?)i.Header==Strings.ReviewIsolate).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await PanelSession.Settle();
            Assert.True(session.Document.Review.IsFiltered);
            Assert.Equal(new[]{session.Target("Small")},session.Document.Selection.Items.ToArray());
            menu.Close();
            session.Document.Review.ShowAllCommand.Execute(null);
            Assert.False(session.Document.Review.IsFiltered);
        }
    }

    /// <summary>
    /// The rows made in code follow a language change (2026-12-08: "Feature history" and "Rollback bar" stayed English in the Chinese
    /// pictures until the document changed), and a folded history stays folded.
    /// </summary>
    [AvaloniaFact]
    public async Task TheRowsFollowALanguageChangeAndAFoldedHistoryStaysFolded()
    {
        var (session,view,_,vm)=await OpenAsync();
        await using(session)
        {
            var before=session.Main.CurrentCultureLCID;
            var other=before==2052?"1033":"2052";
            try
            {
                var history=All(vm.Items).Single(r=>r.IsFeatureHistory);
                var oldName=history.Name;
                history.IsExpanded=false;await PanelSession.Settle();
                session.Main.ChangeCultureCommand.Execute(other);await PanelSession.Settle();
                var now=All(vm.Items).Single(r=>r.IsFeatureHistory);
                Assert.NotEqual(oldName,now.Name);
                Assert.Equal(Strings.FeatureHistory,now.Name);
                Assert.False(now.IsExpanded);
                // Opened, it holds the rollback bar in the new language; the tree shows the new texts and none of the old.
                now.IsExpanded=true;await PanelSession.Settle();
                Assert.Equal(Strings.ResourceManager.GetString("RollbackBar",Strings.Culture),All(now.Children).Single(r=>r.IsRollbackBar).Name);
                // The panel's view is made again for the new language (the panel's title changed); the tree's rows are the view model's.
                ModelTreeToolboxView Shown()=>session.View<ModelTreeToolboxView>();
                await PanelSession.Until(()=>Shown().GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==Strings.FeatureHistory),
                    ()=>$"the tree to show \"{Strings.FeatureHistory}\" (shown: {string.Join(", ",Shown().GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text))})");
                Assert.DoesNotContain(Shown().GetVisualDescendants().OfType<TextBlock>(),t=>t.Text==oldName);
                // An opened history stays open through a second change.
                session.Main.ChangeCultureCommand.Execute(before.ToString(System.Globalization.CultureInfo.InvariantCulture));await PanelSession.Settle();
                Assert.True(All(vm.Items).Single(r=>r.IsFeatureHistory).IsExpanded);
            }
            finally
            {
                if(session.Main.CurrentCultureLCID!=before)session.Main.ChangeCultureCommand.Execute(before.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }

    [AvaloniaFact]
    public async Task AFeatureRowsMenuIsBoundAndDoubleClickEditsTheFeature()
    {
        var (session,view,tree,vm)=await OpenAsync();
        await using(session)
        {
            var feature=All(vm.Items).First(r=>r.Feature is not null);
            var panel=RowPanel(view,feature);
            await session.ClickAsync(PanelSession.Named<TextBlock>(panel,"RowName"),button:MouseButton.Right);
            var menu=panel.ContextMenu!;
            await PanelSession.Until(()=>menu.IsOpen,"the feature's menu to open");
            var items=menu.Items.OfType<MenuItem>().ToArray();
            var headers=items.Select(i=>i.Header as string).ToArray();
            Assert.Contains(Strings.EditFeature,headers);Assert.Contains(Strings.RollbackBefore,headers);Assert.Contains(Strings.RollbackAfter,headers);
            Assert.Contains(Strings.MoveFeatureEarlier,headers);Assert.Contains(Strings.MoveFeatureLater,headers);
            Assert.Contains(Strings.ResourceManager.GetString("SuppressFeature",Strings.Culture),headers);
            // "Roll back before" rolls the history back to just before the feature.
            items.Single(i=>(string?)i.Header==Strings.RollbackBefore).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await PanelSession.Until(()=>session.Document.Session.IsRolledBack,"the history to roll back");
            menu.Close();
            await session.Document.Session.ReturnToHistoryEndAsync();
            await PanelSession.Settle();

            // A double click on a feature row edits the feature: the Properties panel shows its values.
            await ExpandAllAsync(vm);
            feature=All(vm.Items).First(r=>r.Feature is not null);
            var name=PanelSession.Named<TextBlock>(RowPanel(view,feature),"RowName");
            var point=session.CentreOf(name);
            session.Window.MouseDown(point,MouseButton.Left);session.Window.MouseUp(point,MouseButton.Left);
            session.Window.MouseDown(point,MouseButton.Left);session.Window.MouseUp(point,MouseButton.Left);
            await PanelSession.Until(()=>session.Main.Properties.IsModeling,"the feature to be edited");
            Assert.NotNull(session.Document.EditingFeature);
        }
    }

    [AvaloniaFact]
    public async Task TheTreeIsSearchedWhileTypingAndAClickedHitIsSelected()
    {
        var (session,view,tree,vm)=await OpenAsync();
        await using(session)
        {
            var input=PanelSession.Named<TextBox>(view,"SearchInput");
            input.Focus();
            await session.TypeAsync("Sma");
            Assert.False(vm.HasCurrentSearch&&vm.SearchResults.Count>0);
            await PanelSession.Until(()=>vm.SearchResults.Count==1,"the search after the typing rests");
            Assert.True(vm.ShowSearchResults);
            var list=PanelSession.Named<ListBox>(view,"SearchResultsList");
            list.SelectedItem=vm.SearchResults[0];
            await PanelSession.Settle();
            Assert.Equal(new[]{session.Target("Small")},session.Document.Selection.Items.ToArray());
            Assert.True(vm.ShowSearchResults);

            // Enter searches at once.
            input.Text="Blo";
            await session.PressAsync(input,Key.Enter);
            await PanelSession.Until(()=>vm.SearchResults.Count==1&&vm.SearchResults[0].Name=="Block","Enter to search");
        }
    }

    [AvaloniaFact]
    public async Task TheRollbackBarDroppedOnAFeatureRollsTheHistoryBack()
    {
        var (session,view,tree,vm)=await OpenAsync();
        await using(session)
        {
            var bar=All(vm.Items).Single(r=>r.IsRollbackBar);
            var target=All(vm.Items).Last(r=>r.Feature is not null);
            var panel=RowPanel(view,target);
            var point=session.CentreOf(panel)-new Point(0,8);
            var transfer=new DataTransfer();
            transfer.Add(DataTransferItem.Create(ModelTreeToolboxView.DragFormat,bar));
            session.Window.DragDrop(point,RawDragEventType.DragEnter,transfer,DragDropEffects.Move,RawInputModifiers.None);
            session.Window.DragDrop(point,RawDragEventType.DragOver,transfer,DragDropEffects.Move,RawInputModifiers.None);
            session.Window.DragDrop(point,RawDragEventType.Drop,transfer,DragDropEffects.Move,RawInputModifiers.None);
            await PanelSession.Until(()=>session.Document.Session.IsRolledBack,"the history to roll back to the dropped bar");
            Assert.True(session.Document.History?.IsRolledBack);
            Assert.True(PanelSession.Named<Button>(view,"ReturnHistoryEndButton").IsEffectivelyVisible);
        }
    }

    /// <summary>2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): a part's row offers its custom properties in its menu; a body's does not.</summary>
    [AvaloniaFact]
    public async Task APartsRowOpensItsCustomPropertiesFromItsMenu()
    {
        var (session,view,tree,vm)=await OpenAsync();
        await using(session)
        {
            var row=All(vm.Items).First(r=>ModelTreeToolboxViewModel.IsInstanceRow(r)&&r.Kind==Strings.Part);
            var owner=vm.DefinitionOf(row);Assert.NotNull(owner);Assert.Null(vm.DefinitionOf(BodyRow(vm,"Block")));
            var panel=RowPanel(view,row);
            await session.ClickAsync(PanelSession.Named<TextBlock>(panel,"RowName"),button:MouseButton.Right);
            var menu=panel.ContextMenu!;
            await PanelSession.Until(()=>menu.IsOpen,"the part's menu to open");
            var item=menu.Items.OfType<MenuItem>().Single(i=>(string?)i.Header==Strings.CustomPropertiesMenu);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));menu.Close();
            await PanelSession.Until(()=>session.Window.OwnedWindows.OfType<Cadoryx.Ava.Views.CustomPropertiesWindow>().Any(),"the properties window to open");
            var properties=session.Window.OwnedWindows.OfType<Cadoryx.Ava.Views.CustomPropertiesWindow>().Single();
            Assert.Equal(owner,properties.Model.Owner);
            Assert.Equal(string.Format(Strings.CustomPropertiesTitleFormat,session.Document.Session.Snapshot.Definitions[owner!.Value].Name),properties.Title);
            properties.Close();await PanelSession.Settle();
            // A body's menu has no such item.
            var body=RowPanel(view,BodyRow(vm,"Block"));
            await session.ClickAsync(PanelSession.Named<TextBlock>(body,"RowName"),button:MouseButton.Right);
            await PanelSession.Until(()=>body.ContextMenu?.IsOpen==true,"the body's menu to open");
            Assert.DoesNotContain(body.ContextMenu!.Items.OfType<MenuItem>(),i=>(string?)i.Header==Strings.CustomPropertiesMenu);
            body.ContextMenu.Close();
        }
    }
}
