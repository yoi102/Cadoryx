using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using MahApps.Metro.Controls;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-09, the assembly part of the comparison with other CAD (docs/CAD_WORKFLOW_COMPARISON.md A1–A3) in the real main window: Insert
/// component is a button of the assembly tab and clicks in the view; after the one-step mate its flip and distance are at the top of the
/// Properties panel, where Enter keeps a distance and Esc shows the mate as it is.
/// </summary>
public sealed partial class EditorWindowTests
{
    // Named apart from the drawing tests' SendKey, which goes down the window first and waits (2026-12-09 merge).
    private static void RaiseKey(UIElement at,Key key,bool preview=false)=>
        at.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(at)!,0,key){RoutedEvent=preview?Keyboard.PreviewKeyDownEvent:Keyboard.KeyDownEvent});

    /// <summary>
    /// The button on the assembly tab starts it; the Properties panel shows what it inserts in place of the selection's properties. A
    /// click beside the block places one on the work plane under the click, a click on the block's top one there, each one step of the
    /// history; Esc ends it with the keyboard in the panel's list.
    /// </summary>
    [ViewportFact]
    public Task InsertComponentPlacesThePartWhereTheViewIsClicked()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        await Until(()=>viewport.VisibleBodyCount==1);
        main.SetViewCommand.Execute("Top");await Until(()=>!pane.IsCameraAnimationActive);viewport.FitAll();await HiddenDesktop.Settle(100);
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.AssemblyTab.IsSelected=true;await HiddenDesktop.Settle(80);
        await Press(Tree(ribbon).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="InsertComponent"));
        await Until(()=>document.IsInsertingComponent&&document.IsModelPickPending,()=>document.ToolStatus);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var form=Tree(properties).OfType<ComponentInsertionView>().Single();
        Assert.True(form.IsVisible);Assert.False(((FrameworkElement)properties.FindName("SelectionProperties")).IsVisible);
        var list=(ListBox)form.FindName("ChoiceList");Assert.Single(list.Items);Assert.NotNull(list.SelectedItem);
        Assert.Equal(Strings.InsertComponentPick,document.ToolStatus);Assert.Equal(Strings.InsertComponentPick,main.StatusText);
        Vector3d[] Places()=>document.Session.Snapshot.EnumerateOccurrences().Select(o=>o.WorldTransform.Translation).ToArray();
        int steps=document.Session.UndoNames.Count;

        // Beside the block (left of it, in the view): one more on the work plane there.
        var (width,height)=Size(host);var (x,y)=viewport.WorldToScreen(new(-8,15,0));
        Assert.True(x>0&&x<width&&y>0&&y<height,$"The point beside the block is at {x}, {y} of {width} × {height}.");
        await Click(host,x,y);
        await Until(()=>Places().Length==2,()=>document.ToolStatus);
        var beside=Places()[1];
        Assert.True(Math.Abs(beside.X+8)<=document.GridSpacingMm&&Math.Abs(beside.Y-15)<=document.GridSpacingMm&&Math.Abs(beside.Z)<1e-6,$"Placed at {beside}.");
        Assert.Equal(steps+1,document.Session.UndoNames.Count);Assert.Equal(Strings.InsertComponentStep,document.Session.UndoNames[0]);
        await Until(()=>document.IsModelPickPending);
        // What the click did stays in the status bar while the next one is awaited (2026-12-16).
        string placed=string.Format(Strings.InsertComponentPlacedFormat,((ComponentChoice)list.SelectedItem!).Name);
        Assert.Equal(placed,main.StatusText);

        // On the block's top: the new one stands where it was clicked.
        await ClickAt(host,new(10,12,20));
        await Until(()=>Places().Length==3,()=>document.ToolStatus);
        var top=Places()[2];
        Assert.True(Math.Abs(top.X-10)<1&&Math.Abs(top.Y-12)<1&&Math.Abs(top.Z-20)<1e-3,$"Placed at {top}.");
        Assert.Equal(steps+2,document.Session.UndoNames.Count);
        await Until(()=>document.IsModelPickPending);Assert.Equal(placed,main.StatusText);

        // Esc with the keyboard in the list ends it; the panel shows the selection's properties again.
        list.Focus();RaiseKey(list,Key.Escape,preview:true);
        await Until(()=>!document.IsInsertingComponent);await document.ComponentInsertion.Running;await HiddenDesktop.Settle(80);
        Assert.False(document.IsModelPickPending);Assert.False(form.IsVisible);Assert.Equal(Strings.Ready,main.StatusText);
        // Ctrl+Z takes one placement back.
        await document.Session.UndoAsync();Assert.Equal(2,Places().Length);
    });

    /// <summary>
    /// 2026-12-09, follow-up of A1: the part follows the pointer before the click places it, see-through, on the work plane beside the
    /// block and on the block's top over it; it is not picked, so the click there places the part where it stood; Esc takes it away.
    /// </summary>
    [ViewportFact]
    public Task InsertComponentShowsThePartUnderThePointerBeforeTheClick()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        await Until(()=>viewport.VisibleBodyCount==1);
        main.SetViewCommand.Execute("Top");await Until(()=>!pane.IsCameraAnimationActive);viewport.FitAll();await HiddenDesktop.Settle(100);
        document.ComponentInsertion.StartCommand.Execute(null);
        await Until(()=>document.IsInsertingComponent&&document.IsModelPickPending,()=>document.ToolStatus);
        Assert.Equal(1,viewport.ComponentPreviewBodyCount);Assert.Null(viewport.ComponentPreviewPlacement);
        int Count()=>document.Session.Snapshot.EnumerateOccurrences().Count();var state=document.Session.Snapshot.StateId;

        // Beside the block: on the work plane under the pointer (snapped as the click is).
        var (x,y)=viewport.WorldToScreen(new(-8,15,0));
        await Move(host,x,y);
        Assert.NotNull(viewport.ComponentPreviewPlacement);var beside=viewport.ComponentPreviewPlacement!.Value.Translation;
        Assert.True(Math.Abs(beside.X+8)<=document.GridSpacingMm&&Math.Abs(beside.Y-15)<=document.GridSpacingMm&&Math.Abs(beside.Z)<1e-6,$"Shown at {beside}.");
        Assert.Equal(document.ComponentInsertion.PreviewPlacement,viewport.ComponentPreviewPlacement);
        // Over the block's top: on the top, where the pointer is.
        var over=viewport.WorldToScreen(new(10,12,20));
        await Move(host,over.X,over.Y);
        var on=viewport.ComponentPreviewPlacement!.Value.Translation;
        Assert.True(Math.Abs(on.X-10)<1&&Math.Abs(on.Y-12)<1&&Math.Abs(on.Z-20)<1e-3,$"Shown at {on}.");
        Assert.Equal(state,document.Session.Snapshot.StateId);Assert.Equal(1,Count());

        // The click there: the preview is not what is picked, the block's top is, and the part goes where the preview stood.
        await Click(host,over.X,over.Y);
        await Until(()=>Count()==2,()=>document.ToolStatus);
        var placed=document.Session.Snapshot.EnumerateOccurrences().Last().WorldTransform.Translation;
        Assert.True((placed-on).Length<1e-6,$"Placed at {placed}, shown at {on}.");
        await Until(()=>document.IsModelPickPending);
        Assert.Equal(1,viewport.ComponentPreviewBodyCount);

        // Esc: the preview goes, and nothing more is placed.
        await Move(host,x,y);Assert.NotNull(viewport.ComponentPreviewPlacement);
        RaiseKey(host,Key.Escape,preview:true);
        await Until(()=>!document.IsInsertingComponent);await document.ComponentInsertion.Running;await HiddenDesktop.Settle(80);
        Assert.Equal(0,viewport.ComponentPreviewBodyCount);Assert.Null(viewport.ComponentPreviewPlacement);Assert.Equal(2,Count());
    });

    /// <summary>
    /// The one-step mate selects the new mate, and its flip and distance show at the top of the Properties panel; a distance typed and
    /// Enter keep the faces apart, one step; Esc puts a typed value back; the angle, which a plane mate has not, is not shown.
    /// </summary>
    [ViewportFact]
    public Task AfterTheMateItsDistanceIsTypedInThePropertiesPanelAndKeptWithEnter()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;await Ready(window);
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var snapshot=document.Session.Snapshot;var body=snapshot.Bodies.Values.Single();
        var first=snapshot.EnumerateOccurrences().Single().Path;var slot=ComponentSlotId.New();
        await document.Session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(new(snapshot.Id,[]),body.PartId,slot,"Second",RigidTransform3d.Translate(60,0,0)));
        var second=new OccurrencePath(snapshot.Id,[slot]);
        int right,left;string fingerprint;
        using(var shape=OcctGeometryBridge.ReadShape(body.Geometry,document.Session.Assets))
        using(var map=TopologySnapshot.Create(shape))
        {
            int Face(bool rightSide)=>map.Topology.Single(t=>
            {
                if(t.Kind!=OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;
                using var face=map.CopySubshape(t.Selection);var box=face.GetBoundingBox();
                return rightSide?box.Minimum.X>39.5:box.Maximum.X<0.5;
            }).Selection.Index;
            right=Face(true);left=Face(false);fingerprint=map.Fingerprint;
        }
        var editor=document.AssemblyConstraints;var options=editor.Options;
        editor.StartMateCommand.Execute(null);
        await editor.ReceiveDatumPickAsync(first,body.Id,right,fingerprint);
        await editor.ReceiveDatumPickAsync(second,body.Id,left,fingerprint);
        var mate=Assert.Single(document.Session.Snapshot.AssemblyConstraints.Values).Id;
        await Until(()=>options.IsVisible);await HiddenDesktop.Settle(150);
        double SecondX()=>document.Scene.Items.First(i=>i.Path.Equals(second)).WorldTransform.Translation.X;
        Assert.Equal(40,SecondX(),6);

        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var strip=(AssemblyMateOptionsView)properties.FindName("MateOptions");
        Assert.Same(options,strip.DataContext);Assert.True(strip.IsVisible);
        Assert.True(((Button)strip.FindName("FlipButton")).IsVisible);
        Assert.True(((FrameworkElement)strip.FindName("DistanceField")).IsVisible);Assert.False(((FrameworkElement)strip.FindName("AngleField")).IsVisible);
        Assert.Equal(Strings.AssemblyMateFacesOpposed,((TextBlock)strip.FindName("DirectionText")).Text);

        // A value alone changes nothing; Enter keeps it and solves, one step.
        int steps=document.Session.UndoNames.Count;
        var distance=(NumericUpDown)strip.FindName("DistanceInput");
        Assert.Same(options.ApplyDistanceCommand,strip.CommandFor(distance));
        distance.Value=5;await HiddenDesktop.Settle(80);
        Assert.Equal(steps,document.Session.UndoNames.Count);
        RaiseKey(distance,Key.Enter);
        await Until(()=>document.Session.UndoNames.Count==steps+1,()=>$"{document.Session.UndoNames.Count} steps");
        Assert.Equal(5,document.Session.Snapshot.AssemblyConstraints[mate].OffsetMm);Assert.Equal(Strings.AssemblyOffsetStep,document.Session.UndoNames[0]);
        await Until(()=>Math.Abs(SecondX()-45)<1e-6,()=>$"The second block is at {SecondX()}.");

        // Esc puts a typed value back.
        distance.Value=9;await HiddenDesktop.Settle(50);
        RaiseKey(distance,Key.Escape);await HiddenDesktop.Settle(50);
        Assert.Equal(5,options.DistanceMm);Assert.Equal(steps+1,document.Session.UndoNames.Count);

        // The flip, one click.
        await Press((Button)strip.FindName("FlipButton"));
        await Until(()=>document.Session.Snapshot.AssemblyConstraints[mate].Alignment==AssemblyMateAlignment.Aligned);
        await Until(()=>((TextBlock)strip.FindName("DirectionText")).Text==Strings.AssemblyMateFacesAligned);
        Assert.Equal(Strings.AssemblyFlipStep,document.Session.UndoNames[0]);

        // The mate is a row of the model tree, under its assembly's "Mates".
        var tree=main.ModelTree;
        var group=Assert.Single(tree.Items,r=>r.IsMateGroup);group.IsExpanded=true;await HiddenDesktop.Settle(50);
        Assert.Equal(mate,Assert.Single(group.Children).Mate);
    });

    /// <summary>
    /// A8: the button on the assembly tab opens the bill of materials beside the model; two bolts of one specification are one row of two,
    /// a third inserted is counted at once, and the row clicked selects the three in the view.
    /// </summary>
    [ViewportFact]
    public Task TheBillOfMaterialsPanelOpensFromTheAssemblyTabAndSelectsTheRowsInstances()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;await Ready(window);
        var bolt=new StandardPartSpec(StandardPartKind.HexBolt,"M8",30);
        await document.Session.ExecuteAsync(new InsertStandardPartCommand(bolt,RigidTransform3d.Identity));
        await document.Session.ExecuteAsync(new InsertStandardPartCommand(bolt,RigidTransform3d.Translate(20,0,0)));
        Assert.DoesNotContain(Tree(window).OfType<BomToolboxView>(),v=>v.IsVisible);
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.AssemblyTab.IsSelected=true;await HiddenDesktop.Settle(80);
        var button=Tree(ribbon).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="ShowBom");
        Assert.Equal(Strings.BomPanel,AutomationProperties.GetName(button));
        await Press(button);
        await Until(()=>Tree(window).OfType<BomToolboxView>().Any(v=>v.IsVisible));
        var panel=Tree(window).OfType<BomToolboxView>().Single(v=>v.IsVisible);
        var grid=Tree(panel).OfType<DataGrid>().Single(g=>AutomationProperties.GetAutomationId(g)=="BomGrid");
        BomPart Row()=>Assert.IsType<BomPart>(Assert.Single(grid.Items));
        Assert.True(grid.IsVisible);Assert.Equal(2,Row().Quantity);Assert.Equal(bolt.DisplayName,Row().Name);
        Assert.Equal(string.Format(Strings.DeliverySummary,1,2),Tree(panel).OfType<TextBlock>().Single(t=>AutomationProperties.GetAutomationId(t)=="BomSummary").Text);
        await document.Session.ExecuteAsync(new InsertStandardPartCommand(bolt,RigidTransform3d.Translate(40,0,0)));
        await Until(()=>grid.Items.Count==1&&Row().Quantity==3);
        grid.SelectedIndex=0;await HiddenDesktop.Settle(50);
        Assert.Equal(3,document.Selection.Items.Length);
        Assert.Equal(3,document.Selection.Items.Select(i=>i.Path).Distinct().Count());
        // 2026-12-10: a column for each custom property of the listed parts, after the three; a value changed is shown at once.
        string[] Headers()=>grid.Columns.Select(c=>c.Header as string??"").ToArray();
        string Cell(string header)=>(grid.Columns.Single(c=>(string)c.Header==header).GetCellContent(grid.Items[0]) as TextBlock)?.Text??"";
        await Until(()=>Headers().Contains("Part number")&&Headers().Contains("Description"));
        Assert.Equal(3+main.Bom.PropertyColumns.Length,grid.Columns.Count);
        await Until(()=>Cell("Part number")==bolt.DisplayName);
        var part=Row().DefinitionId;var list=document.Session.Snapshot.CustomProperties.Of(part);
        await document.Session.ExecuteAsync(CustomPropertyCommands.Replace(part,list.IndexOf(list.Single(p=>p.Name=="Part number")),new("Part number",CustomPropertyType.Text,"B-8-30")));
        await Until(()=>Cell("Part number")=="B-8-30");
    });
}
