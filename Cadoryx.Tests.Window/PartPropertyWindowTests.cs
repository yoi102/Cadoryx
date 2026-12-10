using System.Collections.Immutable;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests;

public sealed partial class EditorWindowTests
{
    /// <summary>A key pressed on <paramref name="at"/> as the keyboard routes it: down the window (PreviewKeyDown), then up again (KeyDown) unless handled.</summary>
    private static async Task PressKey(UIElement at,Key key)
    {
        var source=PresentationSource.FromVisual(at)!;
        var preview=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};at.RaiseEvent(preview);
        if(!preview.Handled)at.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.KeyDownEvent});
        await HiddenDesktop.Settle();
    }

    /// <summary>
    /// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, as Cadoryx.Tests.Avalonia's PartPropertyWindowTests): the properties
    /// window of a part. A row is added with its button; its value is kept with Enter and put back with Esc, which then does not close the
    /// window; a link takes effect when it is chosen and the value is no longer typed; Esc elsewhere closes the window.
    /// </summary>
    [Fact]
    public Task ThePropertiesWindowKeepsAValueWithEnterPutsItBackWithEscAndFollowsALink()=>Show(async ()=>
    {
        var d=await Document((Block,"Block"));var part=d.Session.Snapshot.Definitions.Values.OfType<PartDefinition>().Single().Id;
        return(new CustomPropertiesWindow(new CustomPropertiesViewModel(d,part)),d);
    },async (window,document)=>
    {
        var model=((CustomPropertiesWindow)window).Model;var part=model.Owner!.Value;
        ImmutableArray<CustomProperty> Stored()=>document.Session.Snapshot.CustomProperties.Of(part);
        var grid=Find<DataGrid>(window,"PropertyGrid");var value=Find<TextBox>(window,"PropertyValue");var name=Find<ComboBox>(window,"PropertyName");
        string partName=document.Session.Snapshot.Definitions[part].Name;Assert.Equal(string.Format(Strings.CustomPropertiesTitleFormat,partName),window.Title);
        Assert.False(Find<Button>(window,"DeletePropertyButton").IsEnabled);Assert.Empty(grid.Items);
        await Press(Find<Button>(window,"AddPropertyButton"));
        await Until(()=>Stored().Length==1&&grid.Items.Count==1);
        Assert.Same(grid.Items[0],grid.SelectedItem);Assert.Equal("Part number",name.Text);Assert.True(value.IsEnabled);
        // The value: kept with Enter; Esc puts back what was typed since and the window stays.
        value.Text="BR-100";await PressKey(value,Key.Enter);
        await Until(()=>Stored()[0].Value=="BR-100");
        value.Text="typed";await PressKey(value,Key.Escape);
        Assert.Equal("BR-100",value.Text);Assert.True(window.IsVisible);Assert.Equal("BR-100",Stored()[0].Value);
        // The name, typed or chosen from the usual ones.
        name.Text="Drawing number";await PressKey(name,Key.Enter);
        await Until(()=>Stored()[0].Name=="Drawing number");
        // A link: chosen, it takes effect at once; the value shows the part's name and is not typed.
        Find<ComboBox>(window,"PropertyLink").SelectedItem=model.Links.Single(l=>l.Value==CustomPropertyLink.PartName);
        await Until(()=>Stored()[0].Link==CustomPropertyLink.PartName&&!value.IsEnabled);
        Assert.Equal(partName,value.Text);Assert.False(Find<ComboBox>(window,"PropertyType").IsEnabled);
        Assert.Equal(partName,((CustomPropertyRow)grid.Items[0]).Evaluated);
        // Esc elsewhere closes the window.
        await PressKey(grid,Key.Escape);
        await Until(()=>!window.IsVisible);
    });

    /// <summary>
    /// 2026-12-10 (as Cadoryx.Tests.Avalonia's DrawingWindowTests): the parts list settings of the drawing window. The sheet draws the
    /// older three columns until a column is added; a header is kept with Enter, a width that is not a number is refused and says why,
    /// a kind or alignment takes effect when chosen, a column moves and is removed with its buttons, and Default columns gives the sheet's
    /// own columns up again. Every change is one undo step and the sheet shows it.
    /// </summary>
    [Fact]
    public Task ThePartsListSettingsOfTheDrawingWindowSetTheSheetsColumns()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new TechnicalDrawingWindow(d),d);},async (window,document)=>
    {
        var status=Find<TextBlock>(window,"Status");
        await Press(Find<Button>(window,"AddSheetButton"));await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1);await HiddenDesktop.Settle(100);
        var sheetId=OnlySheet(document).Id;var part=document.Session.Snapshot.Definitions.Values.OfType<PartDefinition>().Single().Id;
        await document.Session.ExecuteAsync(CustomPropertyCommands.Add(part,new("Part number",CustomPropertyType.Text,"BR-100")));
        await document.Session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheetId,Guid.NewGuid(),"Front",DrawingViewKind.Front,new(170,110),1));
        await document.Session.ExecuteAsync(DrawingAnnotationCommands.InsertPartsList(sheetId,new(30,30)));
        Find<TabControl>(window,"InspectorTabs").SelectedIndex=3;Find<Expander>(window,"PartsListColumnsOptions").IsExpanded=true;await HiddenDesktop.Settle(50);
        var list=Find<ListBox>(window,"PartsListColumnList");
        await Until(()=>OnlySheet(document).PartsList.Length==1&&list.Items.Count==3,()=>status.Text);
        Assert.Empty(OnlySheet(document).PartsListColumns);
        Assert.Contains("Part number",(IEnumerable<string>)Find<ComboBox>(window,"PartsListColumnProperty").ItemsSource);

        // Added: a column for the part number, chosen; the sheet shows it.
        await Press(Find<Button>(window,"AddPartsListColumnButton"));
        await Until(()=>OnlySheet(document).PartsListColumns.Length==4&&list.SelectedIndex==3,()=>status.Text);
        var kind=Find<ComboBox>(window,"PartsListColumnKind");
        Assert.Equal(DrawingPartsListColumnKind.Property,((DrawingPartsListColumnKindChoice)kind.SelectedItem).Kind);
        Assert.Equal(Visibility.Visible,Find<StackPanel>(window,"PartsListColumnPropertyPanel").Visibility);
        Assert.Equal("Part number",Find<ComboBox>(window,"PartsListColumnProperty").Text);
        DrawingSheetCanvas Canvas()=>(DrawingSheetCanvas)Find<Border>(window,"PaperHost").Child;
        await Until(()=>Canvas().Page!.Labels.Any(l=>l.Text=="BR-100"));
        // The header with Enter; a width that is no number is refused.
        var header=Find<TextBox>(window,"PartsListColumnHeader");Keyboard.Focus(header);await HiddenDesktop.Settle();
        header.Text="Number";await SendKey(header,Key.Enter);
        await Until(()=>OnlySheet(document).PartsListColumns[3].Header=="Number",()=>status.Text);
        var width=Find<TextBox>(window,"PartsListColumnWidth");Keyboard.Focus(width);await HiddenDesktop.Settle();
        width.Text="wide";await SendKey(width,Key.Enter);
        Assert.Contains(Strings.DrawingPartsListWidth,status.Text);Assert.Equal(30,OnlySheet(document).PartsListColumns[3].WidthMm);
        width.Text="24";await SendKey(width,Key.Enter);
        await Until(()=>OnlySheet(document).PartsListColumns[3].WidthMm==24,()=>status.Text);
        Find<ComboBox>(window,"PartsListColumnAlignment").SelectedIndex=2;
        await Until(()=>OnlySheet(document).PartsListColumns[3].Alignment==DrawingTextAlignment.Right,()=>status.Text);
        Assert.Equal(3,list.SelectedIndex);
        // Moved up: the column stays chosen; the first column shows the quantity instead and its header follows.
        await Press(Find<Button>(window,"MoveUpPartsListColumnButton"));
        await Until(()=>OnlySheet(document).PartsListColumns[2].Header=="Number"&&list.SelectedIndex==2,()=>status.Text);
        list.SelectedIndex=0;await HiddenDesktop.Settle();Assert.False(Find<Button>(window,"MoveUpPartsListColumnButton").IsEnabled);
        kind.SelectedItem=kind.Items.OfType<DrawingPartsListColumnKindChoice>().Single(k=>k.Kind==DrawingPartsListColumnKind.Quantity);
        await Until(()=>OnlySheet(document).PartsListColumns[0].Kind==DrawingPartsListColumnKind.Quantity,()=>status.Text);
        Assert.Equal(DrawingPartsListColumns.Caption(DrawingPartsListColumnKind.Quantity,OnlySheet(document).Template?.Language),OnlySheet(document).PartsListColumns[0].Header);
        Assert.Equal(Visibility.Collapsed,Find<StackPanel>(window,"PartsListColumnPropertyPanel").Visibility);
        // Removed; undo brings it back; the default columns again.
        await Press(Find<Button>(window,"RemovePartsListColumnButton"));
        await Until(()=>OnlySheet(document).PartsListColumns.Length==3,()=>status.Text);
        await document.Session.UndoAsync();await Until(()=>list.Items.Count==4,()=>status.Text);
        await Press(Find<Button>(window,"DefaultPartsListColumnsButton"));
        await Until(()=>OnlySheet(document).PartsListColumns.IsEmpty&&list.Items.Count==3,()=>status.Text);
        await Until(()=>!Canvas().Page!.Labels.Any(l=>l.Text=="BR-100"));
    });

    /// <summary>
    /// 2026-12-10 (as Cadoryx.Tests.Avalonia's PartPropertyWindowTests and ModelTreePanelTests): File, Properties opens the document's
    /// properties, once however often it is asked for, and a part's row in the model tree opens the part's from its menu.
    /// </summary>
    [ViewportFact]
    public Task FilePropertiesAndAPartsRowInTheTreeOpenThePropertiesWindows()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        static IEnumerable<object> Logical(object root)
        {
            yield return root;
            if(root is DependencyObject node)foreach(var child in LogicalTreeHelper.GetChildren(node))foreach(var x in Logical(child))yield return x;
        }
        var document=main.ActiveDocument!;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await HiddenDesktop.Settle(200);
        var part=document.Session.Snapshot.Definitions.Values.OfType<PartDefinition>().Single().Id;
        var file=Logical(window).OfType<MenuItem>().Single(m=>System.Windows.Automation.AutomationProperties.GetAutomationId(m)=="FileProperties");
        Assert.Same(main.OpenDocumentPropertiesCommand,file.Command);Assert.Equal(Strings.CustomPropertiesMenu,file.Header);
        main.OpenDocumentPropertiesCommand.Execute(null);main.OpenDocumentPropertiesCommand.Execute(null);await HiddenDesktop.Settle(100);
        var documentWindow=Assert.Single(window.OwnedWindows.OfType<CustomPropertiesWindow>());Assert.Null(documentWindow.Model.Owner);
        documentWindow.Close();await HiddenDesktop.Settle(50);

        // The part's row: its menu, which it has before the first right click, offers the part's properties.
        System.Windows.Controls.TreeViewItem? row=null;
        await Until(()=>
        {
            foreach(var r in Tree(window).OfType<TreeViewItem>())r.IsExpanded=true;
            return(row=Tree(window).OfType<TreeViewItem>().FirstOrDefault(r=>r.DataContext is Cadoryx.ViewModels.Toolboxes.ModelTreeItemViewModel m&&
                Cadoryx.ViewModels.Toolboxes.ModelTreeToolboxViewModel.IsInstanceRow(m)&&m.Kind==Strings.Part)) is not null;
        });
        var inside=Tree(row!).OfType<TextBlock>().First(t=>t.Text.Length>0);
        var opening=(ContextMenuEventArgs)typeof(ContextMenuEventArgs)
            .GetConstructor(System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance,[typeof(object),typeof(bool)])!.Invoke([inside,true]);
        opening.RoutedEvent=FrameworkElement.ContextMenuOpeningEvent;inside.RaiseEvent(opening);
        var menu=Assert.IsType<ContextMenu>(row!.ContextMenu);
        menu.Items.OfType<MenuItem>().Single(m=>(string)m.Header==Strings.CustomPropertiesMenu).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await HiddenDesktop.Settle(100);
        var properties=Assert.Single(window.OwnedWindows.OfType<CustomPropertiesWindow>());
        Assert.Equal(part,properties.Model.Owner);Assert.Equal(string.Format(Strings.CustomPropertiesTitleFormat,document.Session.Snapshot.Definitions[part].Name),properties.Title);
        properties.Close();await HiddenDesktop.Settle(50);
    });
}
