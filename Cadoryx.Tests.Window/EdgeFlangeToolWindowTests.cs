using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (Avalonia: EdgeFlangeToolPanelTests) in the real main window: the advanced
/// tab's Edge flange starts the tool, its edges and values are in the Properties panel in place of the selection's, an edge of the plate
/// clicked in the view is taken and clicked again let go, Enter makes the flanges, which the view draws; editing the feature opens the tool
/// with its values and Enter applies them; edges selected in the view are offered Edge flange in the view's menu, and Esc ends the tool.
/// </summary>
public sealed partial class EditorWindowTests
{
    /// <summary>A flat 100 × 60 plate, 2 mm thick, of a sheet with inner bend radius 1 and K-factor 0.44.</summary>
    private static SheetMetalRecipe EdgeFlangePlate=>new([new Point2d(0,0),new Point2d(100,0),new Point2d(100,60),new Point2d(0,60)],2,1,.44,[],RigidTransform3d.Identity);

    [ViewportFact]
    public Task TheEdgeFlangeToolTakesEdgesClickedInTheViewAndItsFeatureIsEditedInIt()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        await document.Session.ExecuteAsync(new AddBodyCommand(EdgeFlangePlate,"Plate"));
        await Until(()=>viewport.VisibleBodyCount==1);
        main.SetViewCommand.Execute("Axonometric");await Until(()=>!pane.IsCameraAnimationActive);viewport.FitAll();await HiddenDesktop.Settle(100);
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.AdvancedTab.IsSelected=true;await HiddenDesktop.Settle(80);
        var tool=document.EdgeFlangeTool;
        await Press(Tree(ribbon).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="SheetMetalEdgeFlange"));
        await Until(()=>document.IsEdgeFlangeToolActive&&document.IsModelPickPending,()=>document.ToolStatus);
        // What it asks for is in the status bar, and only as long as it waits (2026-12-16).
        Assert.NotNull(document.ToolPrompt);Assert.Equal(document.ToolPrompt,main.StatusText);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var form=Tree(properties).OfType<EdgeFlangeToolView>().Single();
        Assert.True(form.IsVisible);Assert.False(((FrameworkElement)properties.FindName("SelectionProperties")).IsVisible);

        // The middle of the plate's front top edge: taken, with the sheet's bend radius and K-factor and reliefs of half its thickness;
        // clicked again it goes, and a third click takes it again.
        var front=new Vector3d(50,0,2);
        await ClickAt(host,front);
        await Until(()=>tool.Edges.Count==1,()=>tool.Status+" / "+document.ToolStatus);
        Assert.Equal(100,tool.Edges[0].Length,9);Assert.Equal((1.0,.44,1.0),(tool.BendRadius,tool.KFactor,tool.ReliefWidth));
        await Until(()=>document.IsModelPickPending);
        await ClickAt(host,front);
        await Until(()=>tool.Edges.Count==0&&document.IsModelPickPending,()=>tool.Status+" / "+document.ToolStatus);
        await ClickAt(host,front);
        await Until(()=>tool.Edges.Count==1&&document.IsModelPickPending,()=>tool.Status+" / "+document.ToolStatus);
        // Enter, with the keyboard in the name box, makes the flange; the view draws the flanged body in the plate's place.
        tool.Length=15;
        var name=(TextBox)form.FindName("NameInput");name.Focus();RaiseKey(name,Key.Enter,preview:true);
        await Until(()=>!document.IsEdgeFlangeToolActive,()=>tool.Status);await tool.Applying;await tool.Running;await HiddenDesktop.Settle(80);
        var feature=Assert.Single(document.Session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalEdgeFlangeRecipe);
        Assert.False(feature.IsStale);Assert.Equal(15,((SheetMetalEdgeFlangeRecipe)feature.Recipe).Length);
        Assert.Single(((SheetMetalEdgeFlangeRecipe)feature.Recipe).Edges);
        Assert.False(document.IsModelPickPending);Assert.False(form.IsVisible);
        Assert.Equal(string.Format(Strings.EdgeFlangeMadeFormat,feature.Name),main.StatusText);
        await Until(()=>viewport.VisibleBodyCount==1);
        Assert.True(document.Session.Snapshot.Bodies[feature.OutputBodyId].Geometry.VolumeMm3>100*60*2);

        // Editing it opens the tool with its values; Enter, with the keyboard on Flip, applies a new angle to the same feature.
        document.EditFeature(feature.Id);
        await Until(()=>document.IsEdgeFlangeToolActive&&tool.IsEditing);await HiddenDesktop.Settle(80);
        Assert.True(form.IsVisible);Assert.Equal(15,tool.Length);Assert.Single(tool.Edges);
        Assert.False(((FrameworkElement)form.FindName("NameField")).IsVisible);
        tool.Angle=60;
        var flip=(CheckBox)form.FindName("FlipInput");flip.Focus();RaiseKey(flip,Key.Enter,preview:true);
        await Until(()=>!document.IsEdgeFlangeToolActive,()=>tool.Status);await tool.Applying;
        var edited=document.Session.Snapshot.Features[feature.Id];
        Assert.False(edited.IsStale);Assert.Equal(60,((SheetMetalEdgeFlangeRecipe)edited.Recipe).AngleDegrees);

        // An edge of the flanged body selected in the view: the view's menu offers Edge flange, which starts the tool with it; Esc ends it.
        var body=document.Session.Snapshot.Bodies[edited.OutputBodyId];int index;string fingerprint;
        using(var shape=Cadoryx.Kernel.Occt.OcctGeometryBridge.ReadShape(body.Geometry,document.Session.Assets))
        using(var map=Cadoryx.NativeOcct.Topology.TopologySnapshot.Create(shape))
        {
            // The plate's back top edge, which the flange left as it was.
            index=map.Topology.Single(t=>
            {
                if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)return false;
                using var sub=map.CopySubshape(t.Selection);var box=sub.GetBoundingBox();
                return Math.Abs(box.Minimum.X)<1e-4&&Math.Abs(box.Minimum.Y-60)<1e-4&&Math.Abs(box.Minimum.Z-2)<1e-4&&Math.Abs(box.Maximum.X-100)<1e-4&&Math.Abs(box.Maximum.Y-60)<1e-4&&Math.Abs(box.Maximum.Z-2)<1e-4;
            }).Selection.Index;
            fingerprint=map.Fingerprint;
        }
        var path=document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==body.PartId).Path;
        document.ReceivePreselection([new ModelSubshape(path,body.Id,index,fingerprint,Cadoryx.Db.History.TopologyKind.Edge,Cadoryx.Kernel.Occt.OcctGeometryKernel.HistoryAdapterVersion)]);
        var (w,h)=(host.ActualWidth,host.ActualHeight);
        pane.OpenReviewMenu(host.PointToScreen(new Point(w-20,h-20)));await HiddenDesktop.Settle(150);
        var row=pane.ReviewMenu.Items.OfType<MenuItem>().Single(r=>Equals(r.Tag,"EdgeFlange"));
        Assert.Equal(Visibility.Visible,row.Visibility);Assert.Equal("ViewportEdgeFlange",AutomationProperties.GetAutomationId(row));
        pane.ReviewMenu.IsOpen=false;
        row.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(()=>document.IsEdgeFlangeToolActive&&tool.Edges.Count==1&&document.IsModelPickPending,()=>tool.Status+" / "+document.ToolStatus);
        Assert.Equal(index,tool.Edges[0].Index);Assert.False(tool.IsEditing);
        name.Focus();RaiseKey(name,Key.Escape,preview:true);
        await Until(()=>!document.IsEdgeFlangeToolActive);await tool.Running;await HiddenDesktop.Settle(80);
        Assert.Single(document.Session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalEdgeFlangeRecipe);
        Assert.False(document.IsModelPickPending);Assert.False(form.IsVisible);Assert.Equal(Strings.Ready,main.StatusText);
        Assert.Equal(Strings.EdgeFlange,(string)row.Header);
    });
}
