using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
namespace Cadoryx.wpf.Views.Toolboxes;
public partial class ModelTreeToolboxView
{
    private ModelTreeToolboxViewModel? observed;
    private long revealRequest;
    /// <summary>How long after the last key in the search box the tree is searched.</summary>
    internal static readonly TimeSpan SearchDelay=TimeSpan.FromMilliseconds(300);
    private readonly DispatcherTimer searchTimer;
    public ModelTreeToolboxView()
    {
        InitializeComponent();
        // The tree is searched while the name is typed, when the typing rests (2026-12-06: before, only on Enter or the
        // magnifier; typing just emptied the list of hits).
        searchTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=SearchDelay};
        searchTimer.Tick+=(_,_)=>SearchTypedText();
        Unloaded+=(_,_)=>searchTimer.Stop();
        // Keep room for the model tree when Ribbon/docking panes reduce the available height.
        SizeChanged+=(_,_)=>{HistoryScroll.MaxHeight=Math.Clamp(ActualHeight*.24,48,140);SearchResultsList.MaxHeight=Math.Clamp(ActualHeight*.2,48,150);};
        Loaded+=(_,_)=>Observe(DataContext as ModelTreeToolboxViewModel);
        Unloaded+=(_,_)=>Observe(null);
        DataContextChanged+=(_,_)=>Observe(IsLoaded?DataContext as ModelTreeToolboxViewModel:null);
        ModelTree.SizeChanged+=(_,e)=>
        {
            if(e.HeightChanged&&observed is not null&&ModelTree.SelectedItem is ModelTreeItemViewModel row)
                OnReveal(observed,row);
        };
    }
    private void OnSearchTextChanged(object sender,TextChangedEventArgs e){searchTimer.Stop();searchTimer.Start();}
    /// <summary>Searches for what stands in the box now. Also what the timer does when the typing has rested.</summary>
    internal void SearchTypedText()
    {
        searchTimer.Stop();
        // Enter may have searched for this text already; searching again would empty the list under a hit being clicked.
        if(DataContext is ModelTreeToolboxViewModel {HasCurrentSearch:false,SearchCommand:var search}&&search.CanExecute(null))search.Execute(null);
    }
    private void Observe(ModelTreeToolboxViewModel? vm)
    {
        revealRequest++;
        if(observed is not null)observed.RevealRequested-=OnReveal;
        observed=vm;
        if(observed is not null)observed.RevealRequested+=OnReveal;
    }
    private void OnReveal(object? sender,ModelTreeItemViewModel row)
    {
        var request=++revealRequest;
        _=Dispatcher.InvokeAsync(()=>
        {
            if(request!=revealRequest||!IsLoaded||sender!=observed||row.Path is not {} path)return;
            ItemsControl owner=ModelTree;var prefix=new OccurrencePath(path.DocumentId,[]);
            TreeViewItem? container=null;
            foreach(var id in path.Slots)
            {
                prefix=prefix.Append(id);
                var item=owner.Items.OfType<ModelTreeItemViewModel>().FirstOrDefault(n=>Equals(n.Path,prefix)&&n.Target is null);
                if(item is null||(container=Realize(owner,item)) is null)return;
                if(!ReferenceEquals(item,row)){container.IsExpanded=true;container.UpdateLayout();}
                owner=container;
            }
            if(row.Target is not null)container=Realize(owner,row);
            container?.BringIntoView();
        },DispatcherPriority.Loaded);
    }
    private static TreeViewItem? Realize(ItemsControl owner,object item)
    {
        owner.ApplyTemplate();owner.UpdateLayout();
        if(owner.ItemContainerGenerator.ContainerFromItem(item) is not TreeViewItem)
        {
            var panel=FindItemsPanel(owner,owner);
            int index=owner.Items.IndexOf(item);if(index<0)return null;
            panel?.BringIndexIntoViewPublic(index);owner.UpdateLayout();
        }
        var container=owner.ItemContainerGenerator.ContainerFromItem(item) as TreeViewItem;
        container?.BringIntoView();owner.UpdateLayout();return container;
    }
    private static VirtualizingPanel? FindItemsPanel(DependencyObject node,ItemsControl owner)
    {
        if(node is VirtualizingPanel panel&&ReferenceEquals(ItemsControl.GetItemsOwner(panel),owner))return panel;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            if(FindItemsPanel(VisualTreeHelper.GetChild(node,i),owner) is {} found)return found;
        return null;
    }
    private void OnTreeItemSelected(object sender,RoutedEventArgs e)
    {if(ReferenceEquals(sender,e.OriginalSource)&&sender is FrameworkElement row)row.BringIntoView();}
    // Ctrl+click on a body row adds it to the selection or removes it, without changing the tree's own selected row.
    private const string DragFormat="Cadoryx.ModelTreeRow";
    private Point? dragStart;private ModelTreeItemViewModel? dragRow;
    private static TreeViewItem? RowUnder(DependencyObject? source)
    {
        while(source is not null and not TreeViewItem)source=source is Visual?VisualTreeHelper.GetParent(source):LogicalTreeHelper.GetParent(source);
        return source as TreeViewItem;
    }
    private void OnTreeItemPreviewMouseMove(object sender,MouseEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed){dragStart=null;dragRow=null;return;}
        if(dragStart is not {} start||dragRow is not {} row)return;
        var now=e.GetPosition(ModelTree);
        if(Math.Abs(now.X-start.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(now.Y-start.Y)<SystemParameters.MinimumVerticalDragDistance)return;
        dragStart=null;dragRow=null;
        if(row.IsRenaming)return;
        DragDrop.DoDragDrop(ModelTree,new DataObject(DragFormat,row),DragDropEffects.Move);
        e.Handled=true;
    }
    private (ModelTreeToolboxViewModel Vm,ModelTreeItemViewModel Dragged,ModelTreeItemViewModel Target,bool After)? DropTarget(object sender,DragEventArgs e)
    {
        if(DataContext is not ModelTreeToolboxViewModel vm||e.Data.GetData(DragFormat) is not ModelTreeItemViewModel dragged||
           sender is not TreeViewItem item||RowUnder(e.OriginalSource as DependencyObject)!=item||item.DataContext is not ModelTreeItemViewModel target||
           !vm.CanDropOnFeature(dragged,target))return null;
        // The lower half of the row means "after this feature".
        return (vm,dragged,target,e.GetPosition(item).Y>16);
    }
    private void OnTreeItemDragOver(object sender,DragEventArgs e)
    {
        if(sender is TreeViewItem item&&RowUnder(e.OriginalSource as DependencyObject)!=item)return;
        e.Effects=DropTarget(sender,e) is null?DragDropEffects.None:DragDropEffects.Move;e.Handled=true;
    }
    private async void OnTreeItemDrop(object sender,DragEventArgs e)
    {
        if(sender is TreeViewItem item&&RowUnder(e.OriginalSource as DependencyObject)!=item)return;
        if(DropTarget(sender,e) is not {} drop)return;
        e.Handled=true;
        if(drop.Dragged.IsRollbackBar)await drop.Vm.MoveRollbackBarAsync(drop.Target,drop.After);
        else await drop.Vm.MoveFeatureToAsync(drop.Dragged,drop.Target,drop.After);
    }
    private void OnTreeItemPreviewMouseDown(object sender,MouseButtonEventArgs e)
    {
        // A drag starts from the row under the pointer: a feature (reorder) or the rollback bar.
        if(Keyboard.Modifiers==ModifierKeys.None&&ReferenceEquals(RowUnder(e.OriginalSource as DependencyObject),sender)&&
           sender is TreeViewItem {DataContext:ModelTreeItemViewModel candidate}&&(candidate.Feature is not null||candidate.IsRollbackBar))
        {dragStart=e.GetPosition(ModelTree);dragRow=candidate;}
        if(Keyboard.Modifiers!=ModifierKeys.Control||sender is not TreeViewItem {DataContext:ModelTreeItemViewModel {Target:not null} item}||
           DataContext is not ModelTreeToolboxViewModel vm)return;
        // The preview event tunnels through every ancestor row first; only the row under the pointer acts.
        DependencyObject? source=e.OriginalSource as DependencyObject;
        while(source is not null and not TreeViewItem)source=source is Visual?VisualTreeHelper.GetParent(source):LogicalTreeHelper.GetParent(source);
        if(!ReferenceEquals(source,sender)||e.OriginalSource is DependencyObject o&&FindAncestor<System.Windows.Controls.Primitives.ToggleButton>(o) is not null)return;
        vm.ToggleInSelection(item);e.Handled=true;
    }
    private static T? FindAncestor<T>(DependencyObject? element) where T:DependencyObject
    {
        for(var current=element;current is not null and not TreeViewItem;current=current is Visual?VisualTreeHelper.GetParent(current):LogicalTreeHelper.GetParent(current))
            if(current is T match)return match;
        return null;
    }
    private void OnSelectedItemChanged(object sender,RoutedPropertyChangedEventArgs<object> e)
    {if(DataContext is ModelTreeToolboxViewModel vm&&e.NewValue is ModelTreeItemViewModel item)vm.Select(item);}
    private void OnTreeItemDoubleClick(object sender,MouseButtonEventArgs e)
    {
        // The event bubbles through every ancestor row; only the row under the pointer acts.
        if(e.ChangedButton!=MouseButton.Left||e.OriginalSource is not DependencyObject source||!ReferenceEquals(FindTreeRow(source),sender))return;
        if(((TreeViewItem)sender).DataContext is ModelTreeItemViewModel row&&Open(row))e.Handled=true;
    }
    private async void OnTreeKeyDown(object sender,KeyEventArgs e)
    {
        // Keys typed into the rename box are its own.
        if(e.OriginalSource is TextBox||Keyboard.Modifiers!=ModifierKeys.None||
           ModelTree.SelectedItem is not ModelTreeItemViewModel row||DataContext is not ModelTreeToolboxViewModel vm)return;
        switch(e.Key)
        {
            case Key.Enter when Open(row):e.Handled=true;break;
            case Key.F2 when vm.BeginRename(row):e.Handled=true;break;
            case Key.Delete when vm.CanDelete(row):e.Handled=true;await vm.DeleteAsync(row);break;
        }
    }
    private async void OnRenameKeyDown(object sender,KeyEventArgs e)
    {
        if(sender is not FrameworkElement {DataContext:ModelTreeItemViewModel row}||DataContext is not ModelTreeToolboxViewModel vm)return;
        if(e.Key==Key.Enter){e.Handled=true;ModelTree.Focus();await vm.CommitRenameAsync(row);}
        else if(e.Key==Key.Escape){e.Handled=true;vm.CancelRename(row);ModelTree.Focus();}
    }
    private async void OnRenameLostFocus(object sender,KeyboardFocusChangedEventArgs e)
    {
        if(sender is FrameworkElement {DataContext:ModelTreeItemViewModel {IsRenaming:true} row}&&DataContext is ModelTreeToolboxViewModel vm)
            await vm.CommitRenameAsync(row);
    }
    private void OnRenameVisibleChanged(object sender,DependencyPropertyChangedEventArgs e)
    {
        if(e.NewValue is true&&sender is TextBox box)
            _=Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>{box.Focus();box.SelectAll();});
    }
    /// <summary>Edits the row's feature or sketch, as double-click and Enter do in a feature tree.</summary>
    private bool Open(ModelTreeItemViewModel row)
    {
        if(DataContext is not ModelTreeToolboxViewModel vm)return false;
        if(row.Feature is not null)return vm.EditFeature(row);
        if(row.Sketch is not null&&Application.Current.MainWindow?.DataContext is MainWindowViewModel main&&main.EditSketchCommand.CanExecute(null))
        {_=main.EditSketchCommand.ExecuteAsync(null);return true;}
        return false;
    }
    private void OnFeatureContextMenuOpening(object sender,ContextMenuEventArgs e)
    {
        if(e.OriginalSource is not DependencyObject source||DataContext is not ModelTreeToolboxViewModel vm)return;
        var row=FindTreeRow(source);
        if(row?.DataContext is not ModelTreeItemViewModel item){return;}
        ContextMenu? menu=null;
        if(item.Feature is not null)menu=CreateFeatureMenu(item);
        else if(item.Sketch is not null)
        {
            menu=new ContextMenu();var edit=new MenuItem{Header=Strings.EditSketch,FontWeight=FontWeights.SemiBold};
            edit.Click+=(_,_)=>{vm.Select(item);Open(item);};menu.Items.Add(edit);
        }
        else if(vm.CanInsertInSeries(item))menu=CreateRollbackBarMenu(vm);
        else if(ModelTreeToolboxViewModel.IsInstanceRow(item))
        {
            menu=new ContextMenu();var array=new MenuItem{Header=Strings.AssemblyPattern};
            array.Click+=(_,_)=>vm.EditAssemblyRepetition(item);menu.Items.Add(array);
            // 2026-12-14: suppress the instance (out of the model: not drawn, listed, weighed or checked for interference) or restore it.
            if(vm.CanSuppressComponent(item))
            {
                var suppression=new MenuItem{Header=Strings.ResourceManager.GetString(item.IsSuppressed?"AssemblyRestoreComponent":"AssemblySuppressComponent",Strings.Culture)};
                suppression.Click+=async (_,_)=>await vm.SetComponentSuppressionAsync(item,!item.IsSuppressed);menu.Items.Add(suppression);
            }
            // 2026-12-10: the custom properties of the part or assembly the instance places.
            if(vm.DefinitionOf(item) is {} owner&&Application.Current.MainWindow?.DataContext is MainWindowViewModel owning)
            {var properties=new MenuItem{Header=Strings.CustomPropertiesMenu};properties.Click+=(_,_)=>owning.OpenCustomProperties(owner);menu.Items.Add(properties);}
        }
        else if(item.Mate is not null)menu=CreateMateMenu(vm,item);
        // A datum (2026-12-09): a plane opens a new sketch on it; every datum is renamed and deleted as other rows are.
        else if(item.Datum is {} datum)
        {
            menu=new ContextMenu();
            if(item.IsDatumPlane&&Application.Current.MainWindow?.DataContext is MainWindowViewModel main)
            {
                var sketch=new MenuItem{Header=Strings.ResourceManager.GetString("SketchOnDatumPlane",Strings.Culture)};
                sketch.Click+=async (_,_)=>await main.SketchOnDatumAsync(datum);menu.Items.Add(sketch);
            }
        }
        else if(item.Target is not null||item.Branch is not null)menu=new ContextMenu();
        // A body or an instance gets what the viewport menu offers for it: focus, isolate, hide, show all (2026-11-30).
        if(menu is not null&&(item.Target is not null||ModelTreeToolboxViewModel.IsInstanceRow(item))&&vm.Review is {} review)AddViewItems(menu,vm,review,item);
        // 2026-12-10: a sheet-metal body's developed blank as a DXF file for cutting, as File > Export flat pattern DXF.
        if(menu is not null&&vm.IsSheetMetalRow(item)&&Application.Current.MainWindow?.DataContext is MainWindowViewModel flatOwner)
        {
            var flat=new MenuItem{Header=Strings.ExportFlatPatternDxf};
            flat.Click+=(_,_)=>{vm.Select(item);if(flatOwner.ExportFlatPatternDxfCommand.CanExecute(null))flatOwner.ExportFlatPatternDxfCommand.Execute(null);};
            menu.Items.Add(new Separator());menu.Items.Add(flat);
        }
        if(menu is not null)AddRenameAndDelete(menu,vm,item);
        // The history group row, or a body in a read-only document, has nothing to offer: open no empty menu.
        if(menu is null||menu.Items.Count==0){e.Handled=true;return;}
        // Filled into the row's own menu, the one WPF is about to open (a menu set here appeared only on the second right click).
        var shown=row.ContextMenu??=new ContextMenu();
        shown.Items.Clear();
        foreach(var entry in menu.Items.Cast<object>().ToList()){menu.Items.Remove(entry);shown.Items.Add(entry);}
    }
    private static void AddViewItems(ContextMenu menu,ModelTreeToolboxViewModel vm,DocumentReviewViewModel review,ModelTreeItemViewModel row)
    {
        if(menu.Items.Count>0)menu.Items.Add(new Separator());
        // Each acts on the row clicked, which becomes the selection first.
        void Add(string header,CommunityToolkit.Mvvm.Input.IRelayCommand command)
        {
            var item=new MenuItem{Header=header};
            item.Click+=(_,_)=>{vm.Select(row);if(command.CanExecute(null))command.Execute(null);};menu.Items.Add(item);
        }
        Add(Strings.ReviewFocus,review.FocusCommand);Add(Strings.ReviewIsolate,review.IsolateCommand);Add(Strings.ReviewHide,review.HideCommand);
        if(review.ShowAllCommand.CanExecute(null))
        {
            var all=new MenuItem{Header=Strings.ReviewShowAll};all.Click+=(_,_)=>review.ShowAllCommand.Execute(null);menu.Items.Add(all);
        }
    }
    private static void AddRenameAndDelete(ContextMenu menu,ModelTreeToolboxViewModel vm,ModelTreeItemViewModel row)
    {
        bool rename=vm.CanRename(row),delete=vm.CanDelete(row);
        if(!rename&&!delete)return;
        if(menu.Items.Count>0)menu.Items.Add(new Separator());
        if(rename)
        {
            var item=new MenuItem{Header=Strings.Rename,InputGestureText="F2"};
            item.Click+=(_,_)=>vm.BeginRename(row);menu.Items.Add(item);
        }
        if(delete)
        {
            var item=new MenuItem{Header=Strings.Delete,InputGestureText="Del"};
            item.Click+=async (_,_)=>await vm.DeleteAsync(row);menu.Items.Add(item);
        }
    }
    /// <summary>
    /// A mate row's menu (2026-12-09, A3): flip it (a plane, coaxial or parallel mate), suppress or restore it, then rename and delete;
    /// its distance or angle is changed in the Properties panel, which shows the mate once the row is selected.
    /// </summary>
    private static ContextMenu CreateMateMenu(ModelTreeToolboxViewModel vm,ModelTreeItemViewModel mate)
    {
        var menu=new ContextMenu();
        if(vm.CanFlipMate(mate))
        {
            var flip=new MenuItem{Header=Strings.AssemblyMateFlip};
            flip.Click+=async (_,_)=>{vm.Select(mate);await vm.FlipMateAsync(mate);};menu.Items.Add(flip);
        }
        if(vm.CanDelete(mate))
        {
            var suppressed=mate.IsSuppressed;
            var action=new MenuItem{Header=suppressed?Strings.AssemblyRestoreMate:Strings.AssemblySuppressMate};
            action.Click+=async (_,_)=>await vm.SetMateSuppressionAsync(mate,!suppressed);menu.Items.Add(action);
        }
        return menu;
    }
    /// <summary>
    /// The rollback bar's menu while the history is rolled back (2026-12-14): whether a feature added at the bar goes in series, the
    /// features after it then building on it, or beside them as a branch.
    /// </summary>
    internal static ContextMenu CreateRollbackBarMenu(ModelTreeToolboxViewModel vm)
    {
        var menu=new ContextMenu();
        var serial=new MenuItem{Header=Strings.InsertInSeries,IsCheckable=true,IsChecked=vm.InsertsInSeries,ToolTip=Strings.InsertInSeriesTip};
        serial.Click+=(_,_)=>{vm.InsertsInSeries=!vm.InsertsInSeries;serial.IsChecked=vm.InsertsInSeries;};menu.Items.Add(serial);
        return menu;
    }
    internal ContextMenu CreateFeatureMenu(ModelTreeItemViewModel feature)
    {
        var vm=(ModelTreeToolboxViewModel)DataContext;
        var suppressed=feature.IsSuppressed;
        var menu=new ContextMenu();
        var edit=new MenuItem{Header=Strings.EditFeature,FontWeight=FontWeights.SemiBold};
        edit.Click+=(_,_)=>vm.EditFeature(feature);menu.Items.Add(edit);
        // 2026-12-14: a feature that could not be rebuilt offers the repair of the stale references (their only place).
        if(vm.CanRepairStale(feature)&&vm.RepairStale is {} repairStale)
        {
            var repair=new MenuItem{Header=Strings.RepairStaleReferences,ToolTip=Strings.RepairStaleReferencesTip};
            repair.Click+=async (_,_)=>await repairStale.ExecuteAsync(null);menu.Items.Add(repair);
        }
        menu.Items.Add(new Separator());
        var action=new MenuItem{Header=Strings.ResourceManager.GetString(suppressed?"RestoreFeature":"SuppressFeature",Strings.Culture)};
        action.Click+=async (_,_)=>await vm.SetFeatureSuppressionAsync(feature,!suppressed);
        menu.Items.Add(action);
        var before=new MenuItem{Header=Strings.RollbackBefore};before.Click+=async (_,_)=>await vm.RollbackAtFeatureAsync(feature,false);menu.Items.Add(before);
        var after=new MenuItem{Header=Strings.RollbackAfter};after.Click+=async (_,_)=>await vm.RollbackAtFeatureAsync(feature,true);menu.Items.Add(after);
        var end=new MenuItem{Header=Strings.ReturnHistoryEnd};end.Click+=async (_,_)=>await vm.History!.ReturnToEndCommand.ExecuteAsync(null);menu.Items.Add(end);
        menu.Items.Add(new Separator());
        var earlier=new MenuItem{Header=Strings.MoveFeatureEarlier};earlier.Click+=async (_,_)=>await vm.MoveFeatureAsync(feature,-1);menu.Items.Add(earlier);
        var later=new MenuItem{Header=Strings.MoveFeatureLater};later.Click+=async (_,_)=>await vm.MoveFeatureAsync(feature,1);menu.Items.Add(later);
        menu.Items.Add(new Separator());
        var branch=new MenuItem{Header=Strings.ResourceManager.GetString("NameFeatureBranch",Strings.Culture)};branch.Click+=async (_,_)=>await vm.NameBranchAsync(feature);menu.Items.Add(branch);
        if(vm.BranchesFor(feature) is {Count:>0} branches)
        {
            var replay=new MenuItem{Header=Strings.ResourceManager.GetString("ReplayBranchHere",Strings.Culture)};
            // (The name in a text of its own: as the header itself it loses its underscore, the mark of an access key.)
            foreach(var b in branches){var item=new MenuItem{Header=new TextBlock{Text=b.Name}};item.Click+=async (_,_)=>await vm.ReplayBranchAsync(b.Id,feature);replay.Items.Add(item);}
            menu.Items.Add(replay);
        }
        return menu;
    }
    private static TreeViewItem? FindTreeRow(DependencyObject source)
    {
        while(source is not null)
        {
            if(source is TreeViewItem row)return row;
            source=VisualTreeHelper.GetParent(source);
        }
        return null;
    }
}
