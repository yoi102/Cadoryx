using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// The assembly's workflow of 2026-12-09 (docs/CAD_WORKFLOW_COMPARISON.md A1–A3) in the real main window (Cadoryx.wpf: AssemblyMateOptionsView,
/// ComponentInsertionView and the model tree's mate rows; WPF tests: AssemblyWorkflowWindowTests): after the one-step mate its flip and
/// distance are at the top of the Properties panel, Enter applies the distance and Esc shows the mate as it is; the mates are rows of the
/// model tree with a menu; Insert component shows what it inserts in the Properties panel, places it, and ends with Esc wherever the keyboard is.
/// </summary>
public sealed class AssemblyWorkflowPanelTests
{
    /// <summary>The block (40 × 30 × 20 mm) and a second instance of its part 60 mm along X, mated right face to left face.</summary>
    private static async Task<(OccurrencePath First,OccurrencePath Second,AssemblyConstraintId Mate)> MateAsync(PanelSession session)
    {
        await session.AddBoxAsync("Block");
        var document=session.Document;var snapshot=document.Session.Snapshot;var body=session.Body("Block");
        var first=snapshot.EnumerateOccurrences().Single().Path;var slot=ComponentSlotId.New();
        await document.Session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(new(snapshot.Id,[]),body.PartId,slot,"Second",RigidTransform3d.Translate(60,0,0)));
        var second=new OccurrencePath(snapshot.Id,[slot]);
        int right,left;string fingerprint;
        using(var shape=OcctGeometryBridge.ReadShape(body.Geometry,document.Session.Assets))
        using(var map=TopologySnapshot.Create(shape))
        {
            int Face(bool right)=>map.Topology.Single(t=>
            {
                if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;
                using var face=map.CopySubshape(t.Selection);var box=face.GetBoundingBox();
                return right?box.Minimum.X>39.5:box.Maximum.X<0.5;
            }).Selection.Index;
            right=Face(true);left=Face(false);fingerprint=map.Fingerprint;
        }
        var editor=document.AssemblyConstraints;
        editor.StartMateCommand.Execute(null);
        await editor.ReceiveDatumPickAsync(first,body.Id,right,fingerprint);
        await editor.ReceiveDatumPickAsync(second,body.Id,left,fingerprint);
        var mate=Assert.Single(document.Session.Snapshot.AssemblyConstraints.Values).Id;
        await PanelSession.Settle();
        return (first,second,mate);
    }
    private static double SecondX(PanelSession session,OccurrencePath second)=>session.Document.Scene.Items.First(i=>i.Path.Equals(second)).WorldTransform.Translation.X;

    [AvaloniaFact]
    public async Task AfterTheMateItsFlipAndDistanceAreAtTheTopOfThePropertiesPanelAndEnterKeepsTheDistance()
    {
        await using var session=await PanelSession.OpenAsync();
        var (first,second,mate)=await MateAsync(session);
        var document=session.Document;var options=document.AssemblyConstraints.Options;
        await PanelSession.Until(()=>options.IsVisible,"the mate's options");
        Assert.Equal(40,SecondX(session,second),6);
        var view=session.View<PropertiesToolboxView>();
        var strip=PanelSession.Named<AssemblyMateOptionsView>(view,"MateOptions");
        Assert.Same(options,strip.DataContext);
        Assert.True(PanelSession.Shown(strip));
        // What applies to a plane mate is shown, the angle is not.
        Assert.True(PanelSession.Shown(PanelSession.Named<Button>(strip,"FlipButton")));
        Assert.True(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(strip,"DistanceField")));
        Assert.False(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(strip,"AngleField")));
        Assert.Equal(Strings.AssemblyMateFacesOpposed,PanelSession.Named<TextBlock>(strip,"DirectionText").Text);

        // A value alone changes nothing; Enter applies it and solves, one step.
        int steps=document.Session.UndoNames.Count;
        var distance=PanelSession.Named<NumericUpDown>(strip,"DistanceInput");
        Assert.Same(options.ApplyDistanceCommand,strip.CommandFor(distance));
        distance.Value=5;
        await PanelSession.Settle();
        Assert.True(options.HasDistanceChange);Assert.Equal(steps,document.Session.UndoNames.Count);
        await session.PressAsync(distance,Key.Enter);
        await PanelSession.Until(()=>document.Session.UndoNames.Count==steps+1,"Enter to keep the faces 5 mm apart");
        Assert.Equal(5,document.Session.Snapshot.AssemblyConstraints[mate].OffsetMm);Assert.Equal(Strings.AssemblyOffsetStep,document.Session.UndoNames[0]);
        await PanelSession.Until(()=>Math.Abs(SecondX(session,second)-45)<1e-6,()=>$"the second block at x = 45 (it is at {SecondX(session,second)})");

        // Esc shows the mate as it is again.
        distance.Value=9;
        await PanelSession.Settle();
        await session.PressAsync(distance,Key.Escape);
        Assert.Equal(5,options.DistanceMm);Assert.Equal(steps+1,document.Session.UndoNames.Count);

        // The flip is one click and one step.
        await session.ClickAsync(PanelSession.Named<Button>(strip,"FlipButton"));
        await PanelSession.Until(()=>document.Session.Snapshot.AssemblyConstraints[mate].Alignment==AssemblyMateAlignment.Aligned,"the flip");
        await PanelSession.Until(()=>PanelSession.Named<TextBlock>(strip,"DirectionText").Text==Strings.AssemblyMateFacesAligned,"the faces to face the same way");
        Assert.Equal(Strings.AssemblyFlipStep,document.Session.UndoNames[0]);

        // Selecting a body puts its properties in place of the mate's.
        var block=document.Scene.Items.First(i=>i.Path.Equals(first));
        document.Selection.Replace([new Cadoryx.Editor.SelectionTarget(block.Path,block.BodyId,block.Geometry.Revision)]);
        await PanelSession.Until(()=>!options.IsVisible,"the mate's options to go");
        await PanelSession.Settle();
        Assert.False(PanelSession.Shown(strip));Assert.True(PanelSession.Shown(PanelSession.Named<StackPanel>(view,"SelectionProperties")));
    }

    [AvaloniaFact]
    public async Task TheMatesAreRowsOfTheTreeWhoseMenuFlipsAndSuppressesThem()
    {
        await using var session=await PanelSession.OpenAsync();
        var (_,_,mate)=await MateAsync(session);
        var document=session.Document;var tree=session.Main.ModelTree;var view=session.View<ModelTreeToolboxView>();
        await PanelSession.Until(()=>tree.Items.Any(r=>r.IsMateGroup),"the mates' group");
        var group=tree.Items.Single(r=>r.IsMateGroup);
        Assert.Equal(Strings.AssemblyMatesGroup,group.Name);Assert.Equal("Magnet",group.Icon);
        group.IsExpanded=true;
        await PanelSession.Settle();
        var row=Assert.Single(group.Children);Assert.Equal(mate,row.Mate);
        var panel=view.GetVisualDescendants().OfType<Panel>().First(p=>p.Name=="Row"&&ReferenceEquals(p.DataContext,row));

        // A click on the row selects the mate and shows its options.
        document.AssemblyConstraints.SelectMate(null);
        await session.ClickAsync(PanelSession.Named<TextBlock>(panel,"RowName"));
        await PanelSession.Until(()=>document.AssemblyConstraints.SelectedConstraint?.Id==mate,"the mate to be selected");
        await PanelSession.Until(()=>document.AssemblyConstraints.Options.IsVisible,"the mate's options");

        // Its menu: flip, suppress, rename, delete.
        await session.ClickAsync(PanelSession.Named<TextBlock>(panel,"RowName"),button:MouseButton.Right);
        var menu=panel.ContextMenu!;
        await PanelSession.Until(()=>menu.IsOpen,"the mate's menu to open");
        var items=menu.Items.OfType<MenuItem>().ToArray();
        Assert.Equal([Strings.AssemblyMateFlip,Strings.AssemblySuppressMate,Strings.Rename,Strings.Delete],items.Select(i=>i.Header as string));
        items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await PanelSession.Until(()=>document.Session.Snapshot.AssemblyConstraints[mate].Alignment==AssemblyMateAlignment.Aligned,"the flip from the menu");
        menu.Close();
        await PanelSession.Settle();

        // Suppressed from the menu: the row shows it, and its menu offers to restore it.
        row=Assert.Single(tree.Items.Single(r=>r.IsMateGroup).Children);
        panel=view.GetVisualDescendants().OfType<Panel>().First(p=>p.Name=="Row"&&ReferenceEquals(p.DataContext,row));
        var shown=new ContextMenu();
        Assert.True(view.FillRowMenu(shown,row));
        shown.Items.OfType<MenuItem>().Single(i=>(string?)i.Header==Strings.AssemblySuppressMate).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await PanelSession.Until(()=>!document.Session.Snapshot.AssemblyConstraints[mate].IsEnabled,"the mate to be suppressed");
        await PanelSession.Until(()=>tree.Items.Single(r=>r.IsMateGroup).Children.Single().IsSuppressed,"the row to show it suppressed");
        row=tree.Items.Single(r=>r.IsMateGroup).Children.Single();
        Assert.True(view.FillRowMenu(shown,row));
        Assert.Contains(shown.Items.OfType<MenuItem>(),i=>(string?)i.Header==Strings.AssemblyRestoreMate);
    }

    [AvaloniaFact]
    public async Task InsertComponentShowsWhatItInsertsInThePropertiesPanelPlacesItAndEndsWithEsc()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");
        var document=session.Document;var insertion=document.ComponentInsertion;
        // The assembly tab's button runs the command.
        var button=Shell.ShellUi.ById<Button>(session.Window,"InsertComponent");
        Assert.Same(insertion.StartCommand,button.Command);
        button.Command!.Execute(null);
        await PanelSession.Until(()=>document.IsInsertingComponent&&document.IsModelPickPending,"the command to wait for a click");
        // What it asks for is in the status bar, and only as long as it waits (2026-12-16).
        Assert.NotNull(document.ToolPrompt);Assert.Equal(document.ToolPrompt,session.Main.StatusText);
        await PanelSession.Settle();
        var view=session.View<PropertiesToolboxView>();
        var form=PanelSession.Named<ComponentInsertionView>(view,"ComponentInsertion");
        Assert.Same(insertion,form.DataContext);
        Assert.True(PanelSession.Shown(form));Assert.False(PanelSession.Shown(PanelSession.Named<StackPanel>(view,"SelectionProperties")));
        var list=PanelSession.Named<ListBox>(form,"ChoiceList");
        var choice=Assert.IsType<ComponentChoice>(Assert.Single(list.Items));
        Assert.Same(choice,list.SelectedItem);Assert.Equal(document.Session.Snapshot.Definitions[session.Body("Block").PartId].Name,choice.Name);

        // A click beside the model gives the view's point on the work plane: one more instance there, and the command goes on.
        int steps=document.Session.UndoNames.Count;
        insertion.PlaceAt(new Vector3d(100,0,0));
        await PanelSession.Until(()=>document.Session.Snapshot.EnumerateOccurrences().Count()==2,"the component to be placed");
        Assert.Equal(steps+1,document.Session.UndoNames.Count);
        Assert.Contains(document.Session.Snapshot.EnumerateOccurrences(),o=>Math.Abs(o.WorldTransform.Translation.X-100)<1e-9);
        await PanelSession.Until(()=>document.IsModelPickPending,"the next click to be waited for");
        Assert.Equal(string.Format(Strings.InsertComponentPlacedFormat,choice.Name),PanelSession.Named<TextBlock>(form,"StatusText").Text);
        // The status bar says it too while the next click is awaited (2026-12-16: the words of the next pick covered it at once).
        Assert.Equal(string.Format(Strings.InsertComponentPlacedFormat,choice.Name),session.Main.StatusText);

        // Esc ends it with the keyboard in the panel's list.
        await session.PressAsync(list,Key.Escape);
        await PanelSession.Until(()=>!document.IsInsertingComponent,"Esc to end the command");
        await insertion.Running;
        await PanelSession.Settle();
        Assert.False(document.IsModelPickPending);Assert.False(PanelSession.Shown(form));Assert.Equal(Strings.Ready,session.Main.StatusText);
    }

    /// <summary>
    /// A8 (WPF: TheBillOfMaterialsPanelOpensFromTheAssemblyTabAndSelectsTheRowsInstances): the assembly tab's button opens the bill of
    /// materials beside the model; two bolts of one specification are one row of two, a third is counted at once, and the row chosen
    /// selects the three.
    /// </summary>
    [AvaloniaFact]
    public async Task TheBillOfMaterialsPanelOpensFromTheAssemblyTabAndSelectsTheRowsInstances()
    {
        await using var session=await PanelSession.OpenAsync();
        var document=session.Document;var bolt=new StandardPartSpec(StandardPartKind.HexBolt,"M8",30);
        await document.Session.ExecuteAsync(new Cadoryx.Commands.InsertStandardPartCommand(bolt,RigidTransform3d.Identity));
        await document.Session.ExecuteAsync(new Cadoryx.Commands.InsertStandardPartCommand(bolt,RigidTransform3d.Translate(20,0,0)));
        Assert.False(session.Main.Bom.IsOpen);
        var button=Shell.ShellUi.ById<Button>(session.Window,"ShowBom");
        Assert.Same(session.Main.ShowBomCommand,button.Command);Assert.Equal(Strings.BomPanel,AutomationProperties.GetName(button));
        button.Command!.Execute(null);
        await PanelSession.Until(()=>session.Main.Bom.IsOpen,"the panel to open");
        await PanelSession.Settle();
        var view=session.View<BomToolboxView>();
        Assert.True(PanelSession.Shown(view));Assert.Same(session.Main.Bom,view.DataContext);
        var grid=PanelSession.Named<DataGrid>(view,"BomGrid");
        BomPart Row()=>Assert.IsType<BomPart>(Assert.Single(grid.ItemsSource!.Cast<object>()));
        Assert.True(PanelSession.Shown(grid));Assert.Equal(2,Row().Quantity);Assert.Equal(bolt.DisplayName,Row().Name);
        Assert.Equal(string.Format(Strings.DeliverySummary,1,2),PanelSession.Named<TextBlock>(view,"SummaryText").Text);
        Assert.False(PanelSession.Shown(PanelSession.Named<TextBlock>(view,"EmptyText")));
        await document.Session.ExecuteAsync(new Cadoryx.Commands.InsertStandardPartCommand(bolt,RigidTransform3d.Translate(40,0,0)));
        await PanelSession.Until(()=>Row().Quantity==3,"the third bolt to be counted");
        grid.SelectedIndex=0;await PanelSession.Settle();
        Assert.Equal(3,document.Selection.Items.Length);
        Assert.Equal(3,document.Selection.Items.Select(i=>i.Path).Distinct().Count());
        // 2026-12-10: a column for each custom property of the listed parts, after the three; a value changed is shown at once.
        string[] Headers()=>grid.Columns.Select(c=>c.Header as string??"").ToArray();
        string[] Cells()=>grid.GetVisualDescendants().OfType<TextBlock>().Where(t=>t.Tag is not null).Select(t=>t.Text??"").ToArray();
        await PanelSession.Until(()=>Headers().Contains("Part number")&&Headers().Contains("Description"),()=>string.Join(", ",Headers()));
        Assert.Equal(3+session.Main.Bom.PropertyColumns.Length,grid.Columns.Count);
        await PanelSession.Until(()=>Cells().Contains(bolt.DisplayName),()=>string.Join(", ",Cells()));
        var part=Row().DefinitionId;int index=document.Session.Snapshot.CustomProperties.Of(part).IndexOf(document.Session.Snapshot.CustomProperties.Of(part).Single(p=>p.Name=="Part number"));
        await document.Session.ExecuteAsync(Cadoryx.Commands.CustomPropertyCommands.Replace(part,index,new("Part number",CustomPropertyType.Text,"B-8-30")));
        await PanelSession.Until(()=>Cells().Contains("B-8-30")&&!Cells().Contains(bolt.DisplayName),()=>string.Join(", ",Cells()));
    }
}
