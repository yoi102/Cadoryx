using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// Plane, Axis and Point (2026-12-09, step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5; WPF: DatumToolWindowTests) in the real main window: the
/// sketch tab's buttons start the tool, its references and values are in the Properties panel while it runs, a vertex and a face picked in
/// the view make a projected point, a base plane and that point from the list a parallel plane, Enter makes the datum and Esc ends without it;
/// the datum is a row of the part's "Datums" row in the model tree.
/// </summary>
public sealed class DatumToolPanelTests
{
    private static ModelPick Pick(PanelSession session,string body,Func<global::OCCT.TopoDS_Shape,bool> wanted,global::OCCT.TopAbs_ShapeEnum kind)
    {
        var document=session.Document;var found=session.Body(body);int index;string fingerprint;
        using(var shape=OcctGeometryBridge.ReadShape(found.Geometry,document.Session.Assets))
        using(var map=TopologySnapshot.Create(shape))
        {
            index=map.Topology.First(t=>{if(t.Kind!=kind)return false;using var sub=map.CopySubshape(t.Selection);return wanted(sub);}).Selection.Index;
            fingerprint=map.Fingerprint;
        }
        var path=document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==found.PartId).Path;
        return new(path,found.Id,index,fingerprint,null,null,kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE?TopologyKind.Face:TopologyKind.Edge,
            kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX);
    }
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
    public async Task PointAndPlaneAreBuiltFromPickedAndListedReferencesShownInThePropertiesPanelAndTheTree()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");
        var document=session.Document;var tool=document.DatumTool;
        // The sketch tab's Point button starts the tool; the view waits for vertices, edges and faces.
        var button=Shell.ShellUi.ById<Button>(session.Window,"DatumPoint");
        Assert.Same(tool.StartPointCommand,button.Command);
        button.Command!.Execute(null);
        await PanelSession.Until(()=>document.IsDatumToolActive&&document.IsModelPickPending&&document.ModelPickTakesVertices,"the tool to wait for a pick");
        // What it asks for is in the status bar, and only as long as it waits (2026-12-16: it stayed there after the tool had ended).
        Assert.NotNull(document.ToolPrompt);Assert.Equal(document.ToolPrompt,session.Main.StatusText);
        await PanelSession.Settle();
        var view=session.View<PropertiesToolboxView>();
        var form=PanelSession.Named<DatumToolView>(view,"DatumTool");
        Assert.Same(tool,form.DataContext);
        Assert.True(PanelSession.Shown(form));Assert.False(PanelSession.Shown(PanelSession.Named<StackPanel>(view,"SelectionProperties")));

        // A corner and the bottom face picked: the corner projected on the face.
        var bounds=session.Body("Block").Geometry.Bounds;var top=bounds.Max;var bottom=new Vector3d(top.X,top.Y,bounds.Min.Z);
        document.ReceiveModelPick(Pick(session,"Block",s=>{var p=s.GetVertexPoint();return Math.Abs(p.X-top.X)<1e-5&&Math.Abs(p.Y-top.Y)<1e-5&&Math.Abs(p.Z-top.Z)<1e-5;},global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX));
        await PanelSession.Until(()=>tool.References.Count==1&&document.IsModelPickPending,"the corner to be taken");
        document.ReceiveModelPick(Pick(session,"Block",s=>s.GetBoundingBox().Maximum.Z<bottom.Z+1e-5,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE));
        await PanelSession.Until(()=>tool.References.Count==2,"the face to be taken");
        await tool.Previewing;await PanelSession.Settle();
        Assert.Equal(DatumConstructionKind.Projection,tool.SelectedKind!.Kind);
        var glyph=Assert.Single(tool.PreviewGlyphs);
        Assert.Equal(DatumGlyphKind.Point,glyph.Kind);Assert.Equal(DatumGlyphState.Preview,glyph.State);
        Assert.True((glyph.Frame.Translation-bottom).Length<1e-5);
        Assert.Equal(2,PanelSession.Named<ItemsControl>(form,"ReferenceList").ItemCount);
        Assert.True(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(form,"KindField")));
        Assert.False(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(form,"OffsetField")));

        // Enter (here with the keyboard in the name box) makes it and ends the tool.
        await session.PressAsync(PanelSession.Named<TextBox>(form,"NameInput"),Key.Enter);
        await PanelSession.Until(()=>!document.IsDatumToolActive,"Enter to make the point");
        await tool.Running;
        var point=Assert.Single(document.Session.Snapshot.Datums.Points.Values);
        Assert.Equal(DatumPointKind.Construction,point.Kind);Assert.True((point.Position-bottom).Length<1e-5);
        Assert.False(document.IsModelPickPending);Assert.False(PanelSession.Shown(form));Assert.Empty(tool.PreviewGlyphs);
        Assert.Contains(document.DatumGlyphs,g=>g.Kind==DatumGlyphKind.Point&&g.State==DatumGlyphState.Current);
        Assert.Equal(string.Format(Strings.DatumToolMadeFormat,point.Name),session.Main.StatusText);

        // The point is a row of the part's datums in the model tree.
        var tree=session.Main.ModelTree;
        await PanelSession.Until(()=>Rows(tree.Items).Any(r=>r.Datum==point.Id),"the point's row in the tree");
        var row=Rows(tree.Items).Single(r=>r.Datum==point.Id);
        Assert.Equal(point.Name,row.Name);Assert.True(tree.CanRename(row));Assert.True(tree.CanDelete(row));
        Assert.Contains(Rows(tree.Items),r=>r.IsDatumGroup&&r.Children.Contains(row));
        var shown=new ContextMenu();
        Assert.True(session.View<ModelTreeToolboxView>().FillRowMenu(shown,row));

        // The Plane button: the XY base plane and the point from the list make a plane parallel to XY through the point; Esc ends without it.
        Shell.ShellUi.ById<Button>(session.Window,"DatumPlane").Command!.Execute(null);
        await PanelSession.Until(()=>document.IsDatumToolActive&&tool.Target==DatumConstructionTarget.Plane,"the plane tool");
        tool.ChosenSource=tool.Sources.Single(s=>s.Reference.Kind==DatumRefKind.BasisPlane&&s.Reference.Basis==DocumentWorkPlaneKind.XY);
        tool.AddSourceCommand.Execute(null);
        tool.ChosenSource=tool.Sources.Single(s=>s.Reference.Datum==point.Id);
        tool.AddSourceCommand.Execute(null);
        tool.Offset=5;
        await PanelSession.Until(()=>tool.SelectedKind?.Kind==DatumConstructionKind.ParallelPoint,"the parallel plane");
        await tool.Previewing;await PanelSession.Settle();
        var plane=Assert.Single(tool.PreviewGlyphs);
        Assert.Equal(DatumGlyphKind.Plane,plane.Kind);Assert.Equal(point.Position.Z+5,plane.Frame.Translation.Z,9);
        Assert.True(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(form,"OffsetField")));
        Assert.True(PanelSession.Shown(PanelSession.Named<CheckBox>(form,"ReverseInput")));
        await session.PressAsync(PanelSession.Named<TextBox>(form,"NameInput"),Key.Escape);
        await PanelSession.Until(()=>!document.IsDatumToolActive,"Esc to end the tool");
        await tool.Running;
        Assert.Empty(document.Session.Snapshot.Datums.Planes);Assert.Empty(tool.PreviewGlyphs);Assert.False(document.IsModelPickPending);
        Assert.Equal(Strings.Ready,session.Main.StatusText);
    }
}
