using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava.Views.Panels;
using Cadoryx.Db;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
using CommunityToolkit.Mvvm.Input;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views.Toolboxes;

/// <summary>
/// The model tree (Cadoryx.wpf/Views/Toolboxes/ModelTreeToolboxView.xaml.cs): the tree follows the document's selection and selects in it;
/// Ctrl+click adds a body to the selection or takes it out; double click and Enter edit a feature or a sketch, F2 renames in place and Del
/// deletes; a row's menu offers what its kind allows; a feature or the rollback bar is dragged to reorder the history or roll it back. The
/// search runs while the name is typed, when the typing rests.
/// </summary>
public partial class ModelTreeToolboxView : UserControl
{
    private ModelTreeToolboxViewModel? observed;
    private long revealRequest;
    /// <summary>How long after the last key in the search box the tree is searched.</summary>
    internal static readonly TimeSpan SearchDelay=TimeSpan.FromMilliseconds(300);
    private readonly DispatcherTimer searchTimer;
    /// <summary>A row dragged within the tree (in the process only: the row's view model itself).</summary>
    internal static readonly DataFormat<ModelTreeItemViewModel> DragFormat=DataFormat.CreateInProcessFormat<ModelTreeItemViewModel>("Cadoryx.ModelTreeRow");
    /// <summary>How far the pointer moves with the button down before a row is dragged (the system's least drag distance).</summary>
    private const double DragDistance=4;

    static ModelTreeToolboxView()
    {
        // The rename box takes the keyboard, with its text selected, when it shows (WPF: IsVisibleChanged on the box).
        IsVisibleProperty.Changed.AddClassHandler<TextBox>((box,e)=>
        {
            if(e.NewValue is not true||!box.Classes.Contains(RenameClass))return;
            Dispatcher.UIThread.Post(()=>{if(box.IsEffectivelyVisible){box.Focus();box.SelectAll();}},DispatcherPriority.Input);
        });
    }
    private const string RenameClass="RenameInput";

    public ModelTreeToolboxView()
    {
        InitializeComponent();
        EditorLock.Attach(this);
        // The tree is searched while the name is typed, when the typing rests (2026-12-06: before, only on Enter or the magnifier).
        searchTimer=new DispatcherTimer(DispatcherPriority.Background){Interval=SearchDelay};
        searchTimer.Tick+=(_,_)=>SearchTypedText();
        // Keep room for the model tree when the panel is low.
        SizeChanged+=(_,_)=>{HistoryScroll.MaxHeight=Math.Clamp(Bounds.Height*.24,48,140);SearchResultsList.MaxHeight=Math.Clamp(Bounds.Height*.2,48,150);};
        Loaded+=(_,_)=>Observe(DataContext as ModelTreeToolboxViewModel);
        Unloaded+=(_,_)=>{searchTimer.Stop();Observe(null);};
        DataContextChanged+=(_,_)=>Observe(IsLoaded?DataContext as ModelTreeToolboxViewModel:null);
        ModelTree.SizeChanged+=(_,e)=>
        {
            if(e.HeightChanged&&observed is not null&&ModelTree.SelectedItem is ModelTreeItemViewModel row)OnReveal(observed,row);
        };
        ModelTree.SelectionChanged+=OnSelectionChanged;
        ModelTree.AddHandler(KeyDownEvent,OnTreeKeyDown);
        ModelTree.AddHandler(KeyDownEvent,OnRenameKeyDown,RoutingStrategies.Tunnel);
        ModelTree.AddHandler(LostFocusEvent,OnRenameLostFocus);
        ModelTree.AddHandler(PointerPressedEvent,OnTreePointerPressed,RoutingStrategies.Tunnel);
        ModelTree.AddHandler(PointerMovedEvent,OnTreePointerMoved,RoutingStrategies.Tunnel);
        ModelTree.AddHandler(PointerReleasedEvent,(_,_)=>ForgetDrag(),RoutingStrategies.Tunnel,true);
        ModelTree.AddHandler(DoubleTappedEvent,OnTreeDoubleTapped,RoutingStrategies.Bubble,true);
        // Filled before the row's own menu opens: the menu handles the request when it reaches the row, on the way back up.
        ModelTree.AddHandler(ContextRequestedEvent,OnRowContextRequested,RoutingStrategies.Tunnel);
        ModelTree.AddHandler(DragDrop.DragOverEvent,OnTreeDragOver);
        ModelTree.AddHandler(DragDrop.DropEvent,OnTreeDrop);
    }

    private void OnSearchTextChanged(object? sender,TextChangedEventArgs e){searchTimer.Stop();searchTimer.Start();}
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

    /// <summary>Opens the rows down to <paramref name="row"/>, selects it in the tree and scrolls it into view, once the rows are made.</summary>
    private void OnReveal(object? sender,ModelTreeItemViewModel row)
    {
        var request=++revealRequest;
        Dispatcher.UIThread.Post(()=>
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
            if(container is null)return;
            // The row the document selected is the tree's selected row too (the tree selects it only once its container is there).
            if(row.IsSelected&&!ReferenceEquals(ModelTree.SelectedItem,row))ModelTree.SelectedItem=row;
            container.BringIntoView();
        },DispatcherPriority.Loaded);
    }
    private static TreeViewItem? Realize(ItemsControl owner,object item)
    {
        if(owner.ContainerFromItem(item) is not TreeViewItem)
        {
            owner.ApplyTemplate();owner.UpdateLayout();
            if(owner.ContainerFromItem(item) is not TreeViewItem)
            {
                int index=owner.Items.IndexOf(item);if(index<0)return null;
                owner.ScrollIntoView(index);owner.UpdateLayout();
            }
        }
        var container=owner.ContainerFromItem(item) as TreeViewItem;
        container?.BringIntoView();return container;
    }

    private void OnSelectionChanged(object? sender,SelectionChangedEventArgs e)
    {
        if(!ReferenceEquals(e.Source,ModelTree))return;
        if(e.AddedItems.Count>0&&DataContext is ModelTreeToolboxViewModel vm&&ModelTree.SelectedItem is ModelTreeItemViewModel item)vm.Select(item);
    }

    /// <summary>The row (tree item) <paramref name="source"/> is in.</summary>
    internal static TreeViewItem? ItemUnder(Visual? source)
    {
        for(var current=source;current is not null;current=current.GetVisualParent())
            if(current is TreeViewItem item)return item;
        return null;
    }
    /// <summary>The panel of a row's own line (its name, eye and icon) that <paramref name="source"/> is in; a row's children are not in it.</summary>
    internal static Panel? RowPanelOf(Visual? source)
    {
        for(var current=source;current is not null and not TreeViewItem;current=current.GetVisualParent())
            if(current is Panel {Name:"Row"} row)return row;
        return source is TreeViewItem item?RowPanelOf(item):null;
    }
    internal static Panel? RowPanelOf(TreeViewItem item)=>
        item.GetVisualDescendants().OfType<Panel>().FirstOrDefault(p=>p.Name=="Row"&&ReferenceEquals(p.DataContext,item.DataContext)&&ReferenceEquals(ItemUnder(p),item));
    // A press on a row's eye or on its expander is theirs.
    private static bool InToggle(Visual? source)
    {
        for(var current=source;current is not null and not TreeViewItem;current=current.GetVisualParent())
            if(current is ToggleButton)return true;
        return false;
    }

    // Ctrl+click on a body row adds it to the selection or removes it, without changing the tree's own selected row.
    private Point? dragStart;private ModelTreeItemViewModel? dragRow;private PointerPressedEventArgs? dragPress;
    private void ForgetDrag(){dragStart=null;dragRow=null;dragPress=null;}
    private void OnTreePointerPressed(object? sender,PointerPressedEventArgs e)
    {
        var point=e.GetCurrentPoint(ModelTree);
        // A right click opens the row's menu without selecting the row, as in the WPF tree (its items act on the row, which they select).
        if(point.Properties.IsRightButtonPressed&&RowPanelOf(e.Source as Visual) is not null){e.Handled=true;return;}
        if(!point.Properties.IsLeftButtonPressed)return;
        var source=e.Source as Visual;var item=ItemUnder(source);
        // A drag starts from the row under the pointer: a feature (reorder) or the rollback bar.
        ForgetDrag();
        if(e.KeyModifiers==KeyModifiers.None&&item?.DataContext is ModelTreeItemViewModel candidate&&(candidate.Feature is not null||candidate.IsRollbackBar)&&!InToggle(source))
        {dragStart=point.Position;dragRow=candidate;dragPress=e;}
        if(e.KeyModifiers!=KeyModifiers.Control||item?.DataContext is not ModelTreeItemViewModel {Target:not null} body||DataContext is not ModelTreeToolboxViewModel vm||InToggle(source))return;
        vm.ToggleInSelection(body);e.Handled=true;
    }
    private void OnTreePointerMoved(object? sender,PointerEventArgs e)
    {
        if(dragStart is not {} start||dragRow is not {} row||dragPress is not {} press)return;
        var point=e.GetCurrentPoint(ModelTree);
        if(!point.Properties.IsLeftButtonPressed){ForgetDrag();return;}
        if(Math.Abs(point.Position.X-start.X)<DragDistance&&Math.Abs(point.Position.Y-start.Y)<DragDistance)return;
        ForgetDrag();
        if(row.IsRenaming)return;
        e.Handled=true;
        _=DragAsync(press,row);
    }
    private static async Task DragAsync(PointerPressedEventArgs press,ModelTreeItemViewModel row)
    {
        var transfer=new DataTransfer();
        transfer.Add(DataTransferItem.Create(DragFormat,row));
        await DragDrop.DoDragDropAsync(press,transfer,DragDropEffects.Move);
    }
    private (ModelTreeToolboxViewModel Vm,ModelTreeItemViewModel Dragged,ModelTreeItemViewModel Target,bool After)? DropTarget(DragEventArgs e)
    {
        if(DataContext is not ModelTreeToolboxViewModel vm||e.DataTransfer.TryGetValue(DragFormat) is not {} dragged||
           ItemUnder(e.Source as Visual) is not {DataContext:ModelTreeItemViewModel target} item||!vm.CanDropOnFeature(dragged,target))return null;
        // The lower half of the row means "after this feature".
        return (vm,dragged,target,e.GetPosition(item).Y>16);
    }
    private void OnTreeDragOver(object? sender,DragEventArgs e)
    {
        if(!e.DataTransfer.Contains(DragFormat))return;
        e.DragEffects=DropTarget(e) is null?DragDropEffects.None:DragDropEffects.Move;e.Handled=true;
    }
    private async void OnTreeDrop(object? sender,DragEventArgs e)
    {
        if(DropTarget(e) is not {} drop)return;
        e.Handled=true;
        await DropAsync(drop.Vm,drop.Dragged,drop.Target,drop.After);
    }
    /// <summary>What a dropped row does: the rollback bar rolls the history to the row, a feature moves there.</summary>
    internal static Task DropAsync(ModelTreeToolboxViewModel vm,ModelTreeItemViewModel dragged,ModelTreeItemViewModel target,bool after)=>
        dragged.IsRollbackBar?vm.MoveRollbackBarAsync(target,after):vm.MoveFeatureToAsync(dragged,target,after);

    private void OnTreeDoubleTapped(object? sender,TappedEventArgs e)
    {
        // Only the row under the pointer acts, and not its eye or its expander.
        if(e.Source is not Visual source||InToggle(source)||RowPanelOf(source) is not {DataContext:ModelTreeItemViewModel row}||EditorLock.IsLocked(this))return;
        if(Open(row))e.Handled=true;
    }
    private async void OnTreeKeyDown(object? sender,KeyEventArgs e)
    {
        // Keys typed into the rename box are its own.
        if(e.Handled||e.Source is TextBox||e.KeyModifiers!=KeyModifiers.None||
           ModelTree.SelectedItem is not ModelTreeItemViewModel row||DataContext is not ModelTreeToolboxViewModel vm)return;
        switch(e.Key)
        {
            case Key.Enter when Open(row):e.Handled=true;break;
            case Key.F2 when vm.BeginRename(row):e.Handled=true;break;
            case Key.Delete when vm.CanDelete(row):e.Handled=true;await vm.DeleteAsync(row);break;
        }
    }
    private async void OnRenameKeyDown(object? sender,KeyEventArgs e)
    {
        if(e.Source is not TextBox box||!box.Classes.Contains(RenameClass)||box.DataContext is not ModelTreeItemViewModel row||DataContext is not ModelTreeToolboxViewModel vm)return;
        if(e.Key==Key.Enter){e.Handled=true;FocusRow(row);await vm.CommitRenameAsync(row);}
        else if(e.Key==Key.Escape){e.Handled=true;vm.CancelRename(row);FocusRow(row);}
    }
    private async void OnRenameLostFocus(object? sender,FocusChangedEventArgs e)
    {
        if(e.Source is TextBox box&&box.Classes.Contains(RenameClass)&&box.DataContext is ModelTreeItemViewModel {IsRenaming:true} row&&DataContext is ModelTreeToolboxViewModel vm)
            await vm.CommitRenameAsync(row);
    }

    /// <summary>The keyboard goes back to the tree, on the row that was renamed (WPF: the tree takes the focus).</summary>
    private void FocusRow(ModelTreeItemViewModel row)
    {
        if(ModelTree.GetVisualDescendants().OfType<TreeViewItem>().FirstOrDefault(i=>ReferenceEquals(i.DataContext,row)) is {} item&&item.Focus())return;
        ModelTree.Focus();
    }

    /// <summary>Edits the row's feature or sketch, as double-click and Enter do in a feature tree.</summary>
    private bool Open(ModelTreeItemViewModel row)
    {
        if(DataContext is not ModelTreeToolboxViewModel vm)return false;
        if(row.Feature is not null)return vm.EditFeature(row);
        if(row.Sketch is not null&&EditorLock.MainOf(this) is {} main&&main.EditSketchCommand.CanExecute(null))
        {_=main.EditSketchCommand.ExecuteAsync(null);return true;}
        return false;
    }

    private void OnRowContextRequested(object? sender,ContextRequestedEventArgs e)
    {
        if(e.Source is not Visual source||RowPanelOf(source) is not {DataContext:ModelTreeItemViewModel item} row)return;
        var menu=row.ContextMenu??=new ContextMenu();
        // The history group row, or a body in a read-only document, has nothing to offer: open no empty menu.
        if(!FillRowMenu(menu,item)){e.Handled=true;return;}
        // The keyboard's menu key comes from the row's item, above the line that carries the menu: it is opened here.
        if(source is TreeViewItem){e.Handled=true;menu.Open(row);}
    }

    /// <summary>Fills a row's menu with what its kind offers; false when there is nothing.</summary>
    internal bool FillRowMenu(ContextMenu shown,ModelTreeItemViewModel item)
    {
        shown.Items.Clear();
        if(DataContext is not ModelTreeToolboxViewModel vm)return false;
        ContextMenu? menu=null;
        if(item.Feature is not null)menu=CreateFeatureMenu(item);
        else if(item.Sketch is not null)
        {
            menu=new ContextMenu();var edit=new MenuItem{Header=Strings.EditSketch,FontWeight=FontWeight.SemiBold};
            edit.Click+=(_,_)=>{vm.Select(item);Open(item);};menu.Items.Add(edit);
        }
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
            if(vm.DefinitionOf(item) is {} owner&&EditorLock.MainOf(this) is {} owning)
            {var properties=new MenuItem{Header=Strings.CustomPropertiesMenu};properties.Click+=(_,_)=>owning.OpenCustomProperties(owner);menu.Items.Add(properties);}
        }
        else if(item.Mate is not null)menu=CreateMateMenu(vm,item);
        // A datum (2026-12-09): a plane opens a new sketch on it; every datum is renamed and deleted as other rows are.
        else if(item.Datum is {} datum)
        {
            menu=new ContextMenu();
            if(item.IsDatumPlane&&EditorLock.MainOf(this) is {} main)
            {
                var sketch=new MenuItem{Header=Strings.ResourceManager.GetString("SketchOnDatumPlane",Strings.Culture)};
                sketch.Click+=async (_,_)=>await main.SketchOnDatumAsync(datum);menu.Items.Add(sketch);
            }
        }
        else if(item.Target is not null||item.Branch is not null)menu=new ContextMenu();
        else if(vm.CanInsertInSeries(item))menu=CreateRollbackBarMenu(vm);
        // A body or an instance gets what the viewport menu offers for it: focus, isolate, hide, show all (2026-11-30).
        if(menu is not null&&(item.Target is not null||ModelTreeToolboxViewModel.IsInstanceRow(item))&&vm.Review is {} review)AddViewItems(menu,vm,review,item);
        // 2026-12-10: a sheet-metal body's developed blank as a DXF file for cutting, as File > Export flat pattern DXF.
        if(menu is not null&&vm.IsSheetMetalRow(item)&&EditorLock.MainOf(this) is {} flatOwner)
        {
            var flat=new MenuItem{Header=Strings.ExportFlatPatternDxf};
            flat.Click+=(_,_)=>{vm.Select(item);if(flatOwner.ExportFlatPatternDxfCommand.CanExecute(null))flatOwner.ExportFlatPatternDxfCommand.Execute(null);};
            menu.Items.Add(new Separator());menu.Items.Add(flat);
        }
        if(menu is not null)AddRenameAndDelete(menu,vm,item);
        if(menu is null||menu.Items.Count==0)return false;
        foreach(var entry in menu.Items.Cast<object>().ToList()){menu.Items.Remove(entry);shown.Items.Add(entry);}
        return true;
    }
    private static void AddViewItems(ContextMenu menu,ModelTreeToolboxViewModel vm,DocumentReviewViewModel review,ModelTreeItemViewModel row)
    {
        if(menu.Items.Count>0)menu.Items.Add(new Separator());
        // Each acts on the row clicked, which becomes the selection first.
        void Add(string header,IRelayCommand command)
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
    private void AddRenameAndDelete(ContextMenu menu,ModelTreeToolboxViewModel vm,ModelTreeItemViewModel row)
    {
        bool rename=vm.CanRename(row),delete=vm.CanDelete(row);
        if(!rename&&!delete)return;
        if(menu.Items.Count>0)menu.Items.Add(new Separator());
        if(rename)
        {
            var item=new MenuItem{Header=Strings.Rename,InputGesture=new KeyGesture(Key.F2)};Cadoryx.Ava.Controls.Shell.MenuGesture.SetText(item,"F2");
            item.Click+=(_,_)=>vm.BeginRename(row);menu.Items.Add(item);
        }
        if(delete)
        {
            var item=new MenuItem{Header=Strings.Delete,InputGesture=new KeyGesture(Key.Delete)};Cadoryx.Ava.Controls.Shell.MenuGesture.SetText(item,"Del");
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
        var serial=new MenuItem{Header=Strings.InsertInSeries,ToggleType=MenuItemToggleType.CheckBox,IsChecked=vm.InsertsInSeries};
        ToolTip.SetTip(serial,Strings.InsertInSeriesTip);
        serial.Click+=(_,_)=>{vm.InsertsInSeries=!vm.InsertsInSeries;serial.IsChecked=vm.InsertsInSeries;};menu.Items.Add(serial);
        return menu;
    }
    internal ContextMenu CreateFeatureMenu(ModelTreeItemViewModel feature)
    {
        var vm=(ModelTreeToolboxViewModel)DataContext!;
        var suppressed=feature.IsSuppressed;
        var menu=new ContextMenu();
        var edit=new MenuItem{Header=Strings.EditFeature,FontWeight=FontWeight.SemiBold};
        edit.Click+=(_,_)=>vm.EditFeature(feature);menu.Items.Add(edit);
        // 2026-12-14: a feature that could not be rebuilt offers the repair of the stale references (their only place).
        if(vm.CanRepairStale(feature)&&vm.RepairStale is {} repairStale)
        {
            var repair=new MenuItem{Header=Strings.RepairStaleReferences};ToolTip.SetTip(repair,Strings.RepairStaleReferencesTip);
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
            foreach(var b in branches){var item=new MenuItem{Header=new TextBlock{Text=b.Name},[AutomationProperties.NameProperty]=b.Name};item.Click+=async (_,_)=>await vm.ReplayBranchAsync(b.Id,feature);replay.Items.Add(item);}
            menu.Items.Add(replay);
        }
        return menu;
    }
}
