using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Point2d=Cadoryx.Db.Features.Point2d;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// Edge flange (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5; WPF: EdgeFlangeToolWindowTests) in the real main window: the
/// sheet-metal group's button starts the tool, its edges and values are in the Properties panel while it runs, a click on an edge of the
/// sheet in the view takes it and another click lets it go, Enter makes one flange on each edge with the sheet's bend radius and K-factor
/// and reliefs of half its thickness, Esc ends without them; the model tree shows the feature, and editing it opens the tool with its values,
/// which Enter applies; edges selected in the view are offered Edge flange in the view's menu, which starts the tool with them.
/// </summary>
public sealed class EdgeFlangeToolPanelTests
{
    private const double T=2,R=1,K=.44;
    /// <summary>A flat 100 × 60 plate, 2 mm thick, of a sheet with inner bend radius 1 and K-factor 0.44.</summary>
    private static SheetMetalRecipe Plate=>new([new Point2d(0,0),new Point2d(100,0),new Point2d(100,60),new Point2d(0,60)],T,R,K,[],RigidTransform3d.Identity);

    /// <summary>The edge of the body named <paramref name="body"/> from <paramref name="a"/> to <paramref name="b"/> (either way), as the view picks it.</summary>
    private static (OccurrencePath Path,BodyId Body,int Index,string Fingerprint) Edge(PanelSession session,string body,Vector3d a,Vector3d b)
    {
        var document=session.Document;var found=session.Body(body);int index;string fingerprint;
        var low=new Vector3d(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Min(a.Z,b.Z));var high=new Vector3d(Math.Max(a.X,b.X),Math.Max(a.Y,b.Y),Math.Max(a.Z,b.Z));
        using(var shape=OcctGeometryBridge.ReadShape(found.Geometry,document.Session.Assets))
        using(var map=TopologySnapshot.Create(shape))
        {
            index=map.Topology.Single(t=>
            {
                if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)return false;
                using var sub=map.CopySubshape(t.Selection);var box=sub.GetBoundingBox();
                return Near(box.Minimum,low)&&Near(box.Maximum,high);
            }).Selection.Index;
            fingerprint=map.Fingerprint;
        }
        var path=document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==found.PartId).Path;
        return(path,found.Id,index,fingerprint);
    }
    private static bool Near(ModelPoint p,Vector3d q)=>Math.Abs(p.X-q.X)<1e-4&&Math.Abs(p.Y-q.Y)<1e-4&&Math.Abs(p.Z-q.Z)<1e-4;
    private static ModelPick Pick((OccurrencePath Path,BodyId Body,int Index,string Fingerprint) edge)=>
        new(edge.Path,edge.Body,edge.Index,edge.Fingerprint,null,null,TopologyKind.Edge);
    private static IEnumerable<ModelTreeItemViewModel> Rows(IEnumerable<ModelTreeItemViewModel> rows)
    {
        foreach(var row in rows.ToArray())
        {
            yield return row;
            if(row.Children.Count>0&&!row.IsExpanded)row.IsExpanded=true;
            foreach(var child in Rows(row.Children))yield return child;
        }
    }

    [AvaloniaFact]
    public async Task EdgesPickedInTheViewGetFlangesWithTheSheetsValuesAndTheFeatureIsEditedInTheSameTool()
    {
        await using var session=await PanelSession.OpenAsync();
        var document=session.Document;var tool=document.EdgeFlangeTool;
        await document.Session.ExecuteAsync(new AddBodyCommand(Plate,"Plate"));await PanelSession.Settle();
        // The sheet-metal group's Edge flange starts the tool; the view waits for edges.
        var button=Shell.ShellUi.ById<Button>(session.Window,"SheetMetalEdgeFlange");
        Assert.Same(tool.StartCommand,button.Command);
        button.Command!.Execute(null);
        await PanelSession.Until(()=>document.IsEdgeFlangeToolActive&&document.IsModelPickPending,"the tool to wait for a pick");
        Assert.False(document.ModelPickTakesVertices);
        await PanelSession.Settle();
        var view=session.View<PropertiesToolboxView>();
        var form=PanelSession.Named<EdgeFlangeToolView>(view,"EdgeFlangeTool");
        Assert.Same(tool,form.DataContext);
        Assert.True(PanelSession.Shown(form));Assert.False(PanelSession.Shown(PanelSession.Named<StackPanel>(view,"SelectionProperties")));
        Assert.Equal(Strings.EdgeFlange,PanelSession.Named<TextBlock>(form,"TitleText").Text);
        Assert.True(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(form,"NameField")));

        // The plate's front edge on its top face, then its back edge: both are taken, with the sheet's values.
        var front=Edge(session,"Plate",new(0,0,T),new(100,0,T));var back=Edge(session,"Plate",new(0,60,T),new(100,60,T));
        document.ReceiveModelPick(Pick(front));
        await PanelSession.Until(()=>tool.Edges.Count==1&&document.IsModelPickPending,()=>"the front edge: "+tool.Status);
        Assert.Equal((R,K,1.0,1.0),(tool.BendRadius,tool.KFactor,tool.ReliefWidth,tool.ReliefDepth));
        Assert.Equal(100,tool.Edges[0].Length,9);
        Assert.Equal(string.Format(Strings.EdgeFlangeBodyFormat,"Plate",T),tool.BodyText);
        document.ReceiveModelPick(Pick(back));
        await PanelSession.Until(()=>tool.Edges.Count==2&&document.IsModelPickPending,()=>"the back edge: "+tool.Status);
        // Another click on the front edge lets it go; one more takes it again.
        document.ReceiveModelPick(Pick(front));
        await PanelSession.Until(()=>tool.Edges.Count==1&&document.IsModelPickPending,()=>"the front edge to go: "+tool.Status);
        Assert.Equal(back.Index,tool.Edges[0].Index);
        document.ReceiveModelPick(Pick(front));
        await PanelSession.Until(()=>tool.Edges.Count==2&&document.IsModelPickPending,()=>"the front edge again: "+tool.Status);
        await PanelSession.Settle();
        Assert.Equal(2,PanelSession.Named<ItemsControl>(form,"EdgeList").ItemCount);
        Assert.True(PanelSession.Shown(PanelSession.Named<Button>(form,"ClearButton")));

        // Enter (here with the keyboard in the name box) makes them and ends the tool.
        tool.Length=15;
        await session.PressAsync(PanelSession.Named<TextBox>(form,"NameInput"),Key.Enter);
        await PanelSession.Until(()=>!document.IsEdgeFlangeToolActive,()=>"Enter to make the flanges: "+tool.Status);
        await tool.Applying;await tool.Running;
        var feature=Assert.Single(document.Session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalEdgeFlangeRecipe);
        var recipe=(SheetMetalEdgeFlangeRecipe)feature.Recipe;
        Assert.False(feature.IsStale);Assert.Equal(Strings.EdgeFlange+" 1",feature.Name);
        Assert.Equal(2,recipe.Edges.Length);Assert.Equal((15.0,90.0,R,K),(recipe.Length,recipe.AngleDegrees,recipe.BendRadius,recipe.KFactor));
        Assert.Equal((EdgeFlangeLengthMeasure.OuterVirtualSharp,EdgeFlangePosition.MaterialInside,false),(recipe.LengthMeasure,recipe.Position,recipe.Flip));
        Assert.Equal((1.0,1.0),(recipe.ReliefWidth,recipe.ReliefDepth));
        var flanged=document.Session.Snapshot.Bodies[feature.OutputBodyId];
        Assert.Equal(feature.Id,flanged.Producer);Assert.True(flanged.Geometry.VolumeMm3>100*60*T);
        Assert.False(document.IsModelPickPending);Assert.False(PanelSession.Shown(form));
        Assert.Equal(string.Format(Strings.EdgeFlangeMadeFormat,feature.Name),document.ToolStatus);Assert.Equal(document.ToolStatus,session.Main.StatusText);

        // The model tree shows it with its edges, length and angle; editing it opens the tool with its values, without a name box.
        var tree=session.Main.ModelTree;
        await PanelSession.Until(()=>Rows(tree.Items).Any(r=>r.Feature==feature.Id),"the feature's row in the tree");
        var row=Rows(tree.Items).Single(r=>r.Feature==feature.Id);
        Assert.Equal(string.Format(Strings.EdgeFlangeTreeFormat,2,15.0,90.0),row.Kind);
        Assert.True(tree.EditFeature(row));
        await PanelSession.Until(()=>document.IsEdgeFlangeToolActive&&tool.IsEditing,"the tool to open the feature");
        await PanelSession.Settle();
        Assert.Equal((15.0,2),(tool.Length,tool.Edges.Count));
        Assert.Equal(string.Format(Strings.EdgeFlangeEditTitleFormat,feature.Name),PanelSession.Named<TextBlock>(form,"TitleText").Text);
        Assert.False(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(form,"NameField")));
        Assert.False(document.IsModelPickPending);
        // A longer flange at 60°, applied with Enter: the same feature is recomputed in place.
        tool.Length=25;tool.Angle=60;
        await session.PressAsync(PanelSession.Named<CheckBox>(form,"FlipInput"),Key.Enter);
        await PanelSession.Until(()=>!document.IsEdgeFlangeToolActive,()=>"Enter to apply: "+tool.Status);
        await tool.Applying;
        var edited=document.Session.Snapshot.Features[feature.Id];var changed=(SheetMetalEdgeFlangeRecipe)edited.Recipe;
        Assert.False(edited.IsStale);Assert.Equal((25.0,60.0,2),(changed.Length,changed.AngleDegrees,changed.Edges.Length));
        Assert.Equal(recipe.Edges,changed.Edges);
        Assert.Single(document.Session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalEdgeFlangeRecipe);

        // Edges selected in the view: the view's menu offers Edge flange for edges of a sheet-metal body only, and starts the tool with
        // them; Esc ends it without a feature.
        await document.Session.ExecuteAsync(new AddBodyCommand(new SheetMetalRecipe([new Point2d(0,0),new Point2d(100,0),new Point2d(100,60),new Point2d(0,60)],T,R,K,[],
            RigidTransform3d.Translate(0,0,50)),"Second"));
        await session.AddBoxAsync("Block",200);
        var pane=session.Window.GetVisualDescendants().OfType<ViewportPane>().Single(p=>!p.IsSecondary&&ReferenceEquals(p.DataContext,document));
        MenuItem MenuRow()=>pane.ReviewMenu.Items.OfType<MenuItem>().Single(r=>Equals(r.Tag,"EdgeFlange"));
        ModelSubshape Selected((OccurrencePath Path,BodyId Body,int Index,string Fingerprint) edge)=>
            new(edge.Path,edge.Body,edge.Index,edge.Fingerprint,TopologyKind.Edge,OcctGeometryKernel.HistoryAdapterVersion);
        var block=Edge(session,"Block",new(200,0,20),new(240,0,20));
        document.ReceivePreselection([Selected(block)]);pane.ArrangeReviewMenu(default);
        Assert.False(document.CanEdgeFlangeSelectedEdges);Assert.False(MenuRow().IsVisible);
        var second=Edge(session,"Second",new(0,0,50+T),new(100,0,50+T));
        document.ReceivePreselection([Selected(second)]);pane.ArrangeReviewMenu(default);
        Assert.True(document.CanEdgeFlangeSelectedEdges);Assert.True(MenuRow().IsVisible&&MenuRow().IsEnabled);
        Assert.Equal("ViewportEdgeFlange",AutomationProperties.GetAutomationId(MenuRow()));Assert.Equal(Strings.EdgeFlange,MenuRow().Header);
        MenuRow().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await PanelSession.Until(()=>document.IsEdgeFlangeToolActive&&tool.Edges.Count==1&&document.IsModelPickPending,()=>"the tool with the selected edge: "+tool.Status);
        Assert.Equal(second.Index,tool.Edges[0].Index);Assert.False(tool.IsEditing);
        Assert.Equal(string.Format(Strings.EdgeFlangeBodyFormat,"Second",T),tool.BodyText);
        // An edge of another body is refused while the tool holds edges of this one.
        document.ReceiveModelPick(Pick((front.Path,flanged.Id,front.Index,front.Fingerprint)));
        await PanelSession.Until(()=>document.IsModelPickPending&&tool.Status==Strings.EdgeFlangeOtherBody,()=>"the other body's edge to be refused: "+tool.Status);
        Assert.Single(tool.Edges);
        await session.PressAsync(PanelSession.Named<TextBox>(form,"NameInput"),Key.Escape);
        await PanelSession.Until(()=>!document.IsEdgeFlangeToolActive,"Esc to end the tool");
        await tool.Running;
        Assert.Single(document.Session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalEdgeFlangeRecipe);
        Assert.False(document.IsModelPickPending);Assert.False(PanelSession.Shown(form));Assert.Equal(Strings.Ready,session.Main.StatusText);
    }
}
