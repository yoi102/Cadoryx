using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Ava.EditorsB.EditorHarness;

namespace Cadoryx.Tests.Ava.EditorsB;

/// <summary>
/// Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09; WPF: EditorWindowTests.AFaceFilletChosenInTheFilletWindowOpensTheFaceEditorWithItsSets
/// and AFullRoundTakesItsThreeFacesInTurn): the one fillet window offers the kinds of fillet; a face fillet or full round chosen there
/// closes it and opens the face editor, whose sets take the faces clicked, and one Enter keeps the fillet.
/// </summary>
public sealed class PartBasicsEditorTests
{
    private static ExactTopologySelection Face(EditorHarness h,Func<ModelBounds,bool> where)=>Pick(h,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,HistoryShapeKind.Face,where);
    private static ExactTopologySelection Edge(EditorHarness h,Func<ModelBounds,bool> where)=>Pick(h,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,HistoryShapeKind.Edge,where);
    private static ExactTopologySelection Pick(EditorHarness h,global::OCCT.TopAbs_ShapeEnum kind,HistoryShapeKind picked,Func<ModelBounds,bool> where)
    {
        var snapshot=h.Document.Session.Snapshot;var source=snapshot.Features.Values.Single();
        using var shape=OcctGeometryBridge.ReadShape(source.Result,h.Document.Session.Assets);using var map=TopologySnapshot.Create(shape);
        var row=map.Topology.Single(t=>{if(t.Kind!=kind)return false;using var part=map.CopySubshape(t.Selection);return where(part.GetBoundingBox());});
        return new(snapshot.Id,source.Id,source.Result.Revision,source.Result.AssetId,map.Fingerprint,row.Selection.Index,picked,OcctGeometryKernel.HistoryAdapterVersion);
    }
    private static bool Near(double a,double b)=>Math.Abs(a-b)<1e-5;

    [AvaloniaFact]
    public async Task AFaceFilletChosenInTheFilletWindowOpensTheFaceEditorWithItsSets()
    {
        await using var h=await StartAsync((Block,"Block"));
        var contour=await h.OpenAsync<ContourLocalEditorWindow>(h.Main.ContourFilletCommand);
        var picker=Find<ComboBox>(contour,"FilletTypePicker");
        Assert.True(picker.IsEffectivelyVisible);Assert.Equal("Edges",picker.SelectedValue);Assert.Equal(3,picker.ItemCount);
        var closed=Closed(contour);
        picker.SelectedIndex=1;
        await WaitClosed(closed,()=>"The fillet window did not give way to the face editor.");
        await Until(()=>EditorWindows.Current is FaceFeatureEditorWindow {IsVisible:true,IsLoaded:true},()=>"No face editor: "+h.Main.StatusText);
        var window=(FaceFeatureEditorWindow)EditorWindows.Current!;var editor=window.Editor;
        AssertKeysInsteadOfButtons(window);
        Assert.True(editor.IsFaceFillet);
        Assert.True(Find<ComboBox>(window,"BlendSetPicker").IsEffectivelyVisible);Assert.True(Find<ListBox>(window,"BlendFaceList").IsEffectivelyVisible);
        Assert.True(Find<NumericUpDown>(window,"BlendRadiusInput").IsEffectivelyVisible);Assert.False(Find<ListBox>(window,"ClosingFaceList").IsEffectivelyVisible);
        Assert.Equal(2,Find<ComboBox>(window,"BlendSetPicker").ItemCount);Assert.Equal(0,Find<ComboBox>(window,"BlendSetPicker").SelectedValue);
        // The top goes to the first set; the set chosen in the window takes the front face.
        editor.PickExact(Face(h,b=>Near(b.Minimum.Z,20)&&Near(b.Maximum.Z,20)));
        Find<ComboBox>(window,"BlendSetPicker").SelectedIndex=1;await Settle();Assert.Equal(2,editor.ActiveBlendSet);
        editor.PickExact(Face(h,b=>Near(b.Minimum.Y,0)&&Near(b.Maximum.Y,0)));await Settle();
        Assert.Equal(2,Find<ListBox>(window,"BlendFaceList").ItemCount);Assert.Same(editor.SelectedBlendRow,Find<ListBox>(window,"BlendFaceList").SelectedItem);
        Find<NumericUpDown>(window,"BlendRadiusInput").Value=2;await Settle();Assert.Equal(2,editor.BlendRadius);
        var kept=Closed(window);
        Press(window,PhysicalKey.Enter);
        await WaitClosed(kept,()=>"One Enter did not preview and keep: "+editor.Status);
        var fillet=Assert.Single(h.Document.Session.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<FaceFilletRecipe>());
        Assert.Equal(2,fillet.Radius);Assert.Single(fillet.FirstFaces);Assert.Single(fillet.SecondFaces);
        Assert.Equal(40*30*20-(1-Math.PI/4)*4*40,h.Document.Session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,4);
    }

    [AvaloniaFact]
    public async Task AFullRoundTakesItsThreeFacesInTurnAndEscCancelsIt()
    {
        await using var h=await StartAsync((Block,"Block"));
        var before=h.Document.Session.Snapshot;
        var contour=await h.OpenAsync<ContourLocalEditorWindow>(h.Main.ContourFilletCommand);
        var closed=Closed(contour);
        Find<ComboBox>(contour,"FilletTypePicker").SelectedIndex=2;
        await WaitClosed(closed,()=>"The fillet window did not give way to the face editor.");
        await Until(()=>EditorWindows.Current is FaceFeatureEditorWindow {IsVisible:true,IsLoaded:true},()=>"No face editor: "+h.Main.StatusText);
        var window=(FaceFeatureEditorWindow)EditorWindows.Current!;var editor=window.Editor;
        Assert.True(editor.IsFullRound);
        Assert.False(Find<NumericUpDown>(window,"BlendRadiusInput").IsEffectivelyVisible);Assert.Equal(3,Find<ComboBox>(window,"BlendSetPicker").ItemCount);
        editor.PickExact(Face(h,b=>Near(b.Minimum.Y,0)&&Near(b.Maximum.Y,0)));await Settle();
        Assert.Equal(1,Find<ComboBox>(window,"BlendSetPicker").SelectedValue);
        editor.PickExact(Face(h,b=>Near(b.Minimum.Z,20)&&Near(b.Maximum.Z,20)));
        editor.PickExact(Face(h,b=>Near(b.Minimum.Y,30)&&Near(b.Maximum.Y,30)));await Settle();
        Assert.Equal(3,Find<ListBox>(window,"BlendFaceList").ItemCount);
        var cancelled=Closed(window);
        Press(window,PhysicalKey.Escape);
        await WaitClosed(cancelled,()=>"Esc did not cancel the full round.");
        Assert.Same(before,h.Document.Session.Snapshot);
    }

    /// <summary>
    /// 2026-12-16, found by hand in the published application: after a new fillet of edges, kept or cancelled, the full-round editor
    /// opened. The list of the fillet's kinds writes "nothing chosen" to the view model while the window is made (Avalonia's ComboBox,
    /// when it gets its items), which was taken as the choice of a full round and kept by the main window until the fillet window closed.
    /// The fillet command ends with its window now, and no other editor follows.
    /// </summary>
    [AvaloniaFact]
    public async Task NoOtherEditorFollowsAFilletOfEdgesCancelledOrKept()
    {
        await using var h=await StartAsync((Block,"Block"));
        var before=h.Document.Session.Snapshot;
        async Task NothingFollows(string after)
        {
            // The command goes on for as long as an editor it opened is open.
            await Until(()=>h.Main.ContourFilletCommand.ExecutionTask is null or {IsCompleted:true},
                ()=>$"After the fillet was {after} the fillet command went on with {EditorWindows.Current?.GetType().Name??"no window"} \"{EditorWindows.Current?.Title}\".",10);
            await Settle(300);
            Assert.Null(EditorWindows.Current);Assert.False(h.Main.IsEditorOpen);
        }
        var contour=await h.OpenAsync<ContourLocalEditorWindow>(h.Main.ContourFilletCommand);
        Assert.Equal("Edges",contour.Editor.FilletType);Assert.Equal("Edges",Find<ComboBox>(contour,"FilletTypePicker").SelectedValue);
        var cancelled=Closed(contour);
        Press(contour,PhysicalKey.Escape);
        await WaitClosed(cancelled,()=>"Esc did not cancel the fillet.");
        await NothingFollows("cancelled");
        Assert.Same(before,h.Document.Session.Snapshot);

        contour=await h.OpenAsync<ContourLocalEditorWindow>(h.Main.ContourFilletCommand);
        var editor=contour.Editor;
        if(editor.SelectedSource is null)editor.SelectedSource=Assert.Single(editor.Sources);
        // The upright edge at the origin.
        await editor.PickExactAsync(Edge(h,b=>Near(b.Maximum.X,0)&&Near(b.Maximum.Y,0)&&Near(b.SizeZ,20)));await Settle();
        Assert.True(editor.Programs.Count==1,editor.Status);
        var kept=Closed(contour);
        Press(contour,PhysicalKey.Enter);
        await WaitClosed(kept,()=>"One Enter did not preview and keep the fillet: "+editor.Status);
        await NothingFollows("kept");
        Assert.Equal(before.Features.Count+1,h.Document.Session.Snapshot.Features.Count);
        Assert.True(h.Document.Session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3<40*30*20-1e-3);
    }
}
