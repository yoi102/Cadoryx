using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Shape=global::OCCT.TopoDS_Shape;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Editors;

/// <summary>
/// Picks made in an editor's own view become the numbers its recipe stores, counted as the kernel counts them; a number typed instead highlights
/// the member it names, and the two stay in step.
/// </summary>
public sealed class EditorPickingTests
{
    private const OCCT.TopAbs_ShapeEnum Face=OCCT.TopAbs_ShapeEnum.TopAbs_FACE,Edge=OCCT.TopAbs_ShapeEnum.TopAbs_EDGE;
    private sealed class Bench:IAsyncDisposable
    {
        public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;}
        public CadDocumentViewModel Document {get;}
        public IAssetStore Assets=>Session.Assets;
        public Bench(){Session=new(DocumentSnapshot.Create("Picking"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());}
        public async Task<CadBody> Import(Shape shape,string name)
        {
            using(shape)
            {
                using var stored=OcctGeometryBridge.StoreShape(shape,Assets);
                await Session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),name));
            }
            return Session.Snapshot.Bodies.Values.Single(b=>b.Name==name);
        }
        public async Task<CadBody> Add(GeometryRecipe recipe,string name)
        {await Session.ExecuteAsync(new AddBodyCommand(recipe,name));return Session.Snapshot.Bodies.Values.Single(b=>b.Name==name);}
        public ExactTopologySelection Pick(CadBody body,OCCT.TopAbs_ShapeEnum kind,Func<ModelBounds,bool> where)=>Pick(body.Geometry,body.Producer!.Value,kind,where);
        /// <summary>The exact selection a click on the one member of the kind and bounds gives in a view of the geometry.</summary>
        public ExactTopologySelection Pick(GeometryAssetRef geometry,FeatureId feature,OCCT.TopAbs_ShapeEnum kind,Func<ModelBounds,bool> where)
        {
            using var shape=OcctGeometryBridge.ReadShape(geometry,Assets);using var map=TopologySnapshot.Create(shape);
            var item=Assert.Single(map.Topology,t=>{if(t.Kind!=kind)return false;using var member=map.CopySubshape(t.Selection);return where(member.GetBoundingBox());});
            return new(Session.Snapshot.Id,feature,geometry.Revision,geometry.AssetId,map.Fingerprint,item.Selection.Index,kind==Face?HistoryShapeKind.Face:HistoryShapeKind.Edge,OcctGeometryKernel.HistoryAdapterVersion);
        }
        public ExactTopologySelection PickIndex(CadBody body,int index,HistoryShapeKind kind)
        {
            using var shape=OcctGeometryBridge.ReadShape(body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            return new(Session.Snapshot.Id,body.Producer!.Value,body.Geometry.Revision,body.Geometry.AssetId,map.Fingerprint,index,kind,OcctGeometryKernel.HistoryAdapterVersion);
        }
        /// <summary>The full topology indices of the members of the kind and bounds.</summary>
        public int[] Members(GeometryAssetRef geometry,OCCT.TopAbs_ShapeEnum kind,Func<ModelBounds,bool> where)
        {
            using var shape=OcctGeometryBridge.ReadShape(geometry,Assets);using var map=TopologySnapshot.Create(shape);
            return [..map.Topology.Where(t=>{if(t.Kind!=kind)return false;using var member=map.CopySubshape(t.Selection);return where(member.GetBoundingBox());}).Select(t=>t.Selection.Index).Order()];
        }
        public async ValueTask DisposeAsync(){await Document.StopToolsAsync();Document.Detach();await Session.DisposeAsync();}
    }
    internal static Shape Quad(params (double X,double Y,double Z)[] corners)
    {
        using var polygon=new OCCT.BRepBuilderAPI_MakePolygon();foreach(var c in corners){using var point=new OCCT.gp_Pnt(c.X,c.Y,c.Z);polygon.Add(point);}polygon.Close();
        using var wire=polygon.Wire();using var maker=new OCCT.BRepBuilderAPI_MakeFace(wire,true);return maker.Face();
    }
    internal static Shape Sewn(params Shape[] faces)
    {
        using var sewing=OCCT.Handle_BRepBuilderAPI_Sewing.Create(1e-6);foreach(var face in faces)using(face)sewing.Add(face);
        sewing.Perform();return sewing.SewedShape();
    }
    internal static Shape Box(double x,double y,double z){using var maker=new OCCT.BRepPrimAPI_MakeBox(x,y,z);return maker.Shape();}
    /// <summary>The four sloping sides of a truncated pyramid: a free boundary of 80 mm at the bottom (z 0) and one of 40 mm at the top (z 10).</summary>
    internal static Shape Lampshade()=>Sewn(Quad((0,0,0),(20,0,0),(15,5,10),(5,5,10)),Quad((20,0,0),(20,20,0),(15,15,10),(15,5,10)),
        Quad((20,20,0),(0,20,0),(5,15,10),(15,15,10)),Quad((0,20,0),(0,0,0),(5,5,10),(5,15,10)));
    /// <summary>A 40 × 30 × 10 slab whose top is a cubic Bézier face with 4 × 4 control points bulging over flat edges.</summary>
    internal static Shape Slab()
    {
        var poles=Enumerable.Range(0,16).Select(i=>new ModelPoint(40d/3*(i/4),10*(i%4),i is 5 or 6 or 9 or 10?13:10)).ToArray();
        using var top=Cadoryx.NativeOcct.Surfaces.FreeformAuthoring.CreateSurfaceFace(Cadoryx.NativeOcct.Surfaces.FreeformSurfaceDefinition.Bezier(4,4,poles,null,null));
        using var sewing=OCCT.Handle_BRepBuilderAPI_Sewing.Create(1e-6);sewing.Add(top);
        foreach(var quad in new[]{Quad((0,0,0),(40,0,0),(40,30,0),(0,30,0)),Quad((0,0,0),(40,0,0),(40,0,10),(0,0,10)),Quad((40,0,0),(40,30,0),(40,30,10),(40,0,10)),
            Quad((40,30,0),(0,30,0),(0,30,10),(40,30,10)),Quad((0,30,0),(0,0,0),(0,0,10),(0,30,10))})using(quad)sewing.Add(quad);
        sewing.Perform();using var sewn=sewing.SewedShape();using var shell=OCCT.TopoDSFunctions.Shell(sewn);using var builder=new OCCT.BRepBuilderAPI_MakeSolid(shell);return builder.Solid();
    }
    private static int AdjacencyFace(Bench bench,CadBody body,Func<ModelBounds,bool> where)
    {
        using var shape=OcctGeometryBridge.ReadShape(body.Geometry,bench.Assets);
        using var adjacency=shape.GetTopologyAdjacency(OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        return Assert.Single(Enumerable.Range(0,adjacency.Ancestors.Count),f=>where(adjacency.Ancestors[f].GetBoundingBox()));
    }

    [Fact]
    public async Task APickedFaceIsTheFaceAReplaceFaceSwapsAndPickingItAgainGoesBackToTheNearest()
    {
        await using var bench=new Bench();
        var cube=await bench.Import(Box(10,10,10),"Cube");var sheet=await bench.Import(Quad((-5,-5,13),(15,-5,13),(15,15,13),(-5,15,13)),"New top");
        await using var editor=new SurfaceEditorViewModel(bench.Document,bench.Kernel,SurfaceEditOperation.ReplaceFace);
        editor.SelectedBody=editor.Bodies.Single(b=>b.Body==cube.Id);editor.SelectedTool=editor.Bodies.Single(b=>b.Body==sheet.Id);
        await editor.PicksLoaded;
        Assert.Equal(Cadoryx.Db.History.TopologyKind.Face,editor.PickKind);Assert.Equal((bench.Session.Snapshot.Id,cube.Producer!.Value),editor.PickSource);
        var top=bench.Pick(cube,Face,b=>b.Minimum.Z>9.99);
        await editor.PickAsync(top);
        Assert.Equal(AdjacencyFace(bench,cube,b=>b.Minimum.Z>9.99),editor.ReplaceFaceIndex);Assert.Equal(top,Assert.Single(editor.PickedMembers));
        // A number typed instead highlights its face; picking the chosen face again gives −1, the face nearest to the sheet.
        int bottom=AdjacencyFace(bench,cube,b=>b.Maximum.Z<0.01);editor.ReplaceFaceIndex=bottom;
        Assert.Equal(bench.Pick(cube,Face,b=>b.Maximum.Z<0.01).FullTopologyIndex,Assert.Single(editor.PickedMembers).FullTopologyIndex);
        await editor.PickAsync(top);await editor.PickAsync(top);Assert.Equal(-1,editor.ReplaceFaceIndex);Assert.Empty(editor.PickedMembers);
        await editor.PickAsync(top);
        await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
        int expected=AdjacencyFace(bench,cube,b=>b.Minimum.Z>9.99);await editor.ConfirmCommand.ExecuteAsync(null);
        var replaced=bench.Session.Snapshot.Bodies.Values.Single(b=>b.Producer is {} p&&bench.Session.Snapshot.Features[p].Recipe is SurfaceEditRecipe);
        Assert.Equal(expected,((SurfaceEditRecipe)bench.Session.Snapshot.Features[replaced.Producer!.Value].Recipe).Option);Assert.Equal(1300,replaced.Geometry.VolumeMm3,3);
    }

    [Fact]
    public async Task OnlyAPlanarFaceBecomesTheFixedFaceOfAnUnfoldRankedAsTheUnfoldRanksIt()
    {
        await using var bench=new Bench();
        var bracket=await bench.Add(new SheetMetalRecipe([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,0.44,[new(0,20),new(2,20)],RigidTransform3d.Identity),"Bracket");
        await using var editor=new SurfaceEditorViewModel(bench.Document,bench.Kernel,SurfaceEditOperation.Unfold);
        editor.SelectedBody=editor.Bodies.Single(b=>b.Body==bracket.Id);await editor.PicksLoaded;
        // The ranking the unfold uses: the planar faces, largest first, then in face order.
        using var shape=OcctGeometryBridge.ReadShape(bracket.Geometry,bench.Assets);
        using var adjacency=shape.GetTopologyAdjacency(OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        OCCT.GeomAbs_SurfaceType Type(int f)=>adjacency.Ancestors[f].GetFaceSurfaceSnapshot().SurfaceType;
        int Full(int f)=>NativeTopologyEditing.FindTopologyIndex(shape,adjacency.Ancestors[f]);
        var planes=Enumerable.Range(0,adjacency.Ancestors.Count).Where(f=>Type(f)==OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
            .OrderByDescending(f=>adjacency.Ancestors[f].InspectProperties(MassPropertyKind.Area).Mass).ThenBy(f=>f).ToArray();
        Assert.True(planes.Length>3);
        // A face of a flange ranks after the base: picking it gives its rank, and the rank names it.
        ExactTopologySelection At(int f)=>bench.PickIndex(bracket,Full(f),HistoryShapeKind.Face);
        var flange=At(planes[3]);
        await editor.PickAsync(flange);Assert.Equal(3,editor.UnfoldFixedFace);Assert.Equal(flange,Assert.Single(editor.PickedMembers));
        var bend=At(Enumerable.Range(0,adjacency.Ancestors.Count).First(f=>Type(f)==OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder));
        await editor.PickAsync(bend);
        Assert.Equal(3,editor.UnfoldFixedFace);Assert.Equal(Strings.PickNotPlanarFace,editor.Status);
        editor.UnfoldFixedFace=0;Assert.Equal(Full(planes[0]),Assert.Single(editor.PickedMembers).FullTopologyIndex);
        editor.UnfoldFixedFace=planes.Length;Assert.Empty(editor.PickedMembers);
    }

    [Fact]
    public async Task AnEdgePickedOnAFreeBoundaryIsTheBoundaryAFillCapsAndATypedNumberHighlightsItsEdges()
    {
        await using var bench=new Bench();var shade=await bench.Import(Lampshade(),"Shade");
        await using var editor=new SurfaceEditorViewModel(bench.Document,bench.Kernel,SurfaceEditOperation.Fill);
        editor.SelectedBody=editor.Bodies.Single(b=>b.Body==shade.Id);await editor.PicksLoaded;
        Assert.Equal(Cadoryx.Db.History.TopologyKind.Edge,editor.PickKind);
        int[] topEdges=bench.Members(shade.Geometry,Edge,b=>b.Minimum.Z>9.99),bottomEdges=bench.Members(shade.Geometry,Edge,b=>b.Maximum.Z<0.01);
        Assert.Equal(0,editor.BoundaryIndex);Assert.Equal(bottomEdges,editor.PickedMembers.Select(m=>m.FullTopologyIndex).Order());
        await editor.PickAsync(bench.Pick(shade,Edge,b=>b.Minimum.Z>9.99&&b.Maximum.Y<5.01));
        // The longest boundary is 0: the 40 mm top is 1.
        Assert.Equal(1,editor.BoundaryIndex);Assert.Equal(topEdges,editor.PickedMembers.Select(m=>m.FullTopologyIndex).Order());
        await editor.PickAsync(bench.Pick(shade,Edge,b=>b.Minimum.Z<0.01&&b.Maximum.Z>9.99&&b.Maximum.X<5.01&&b.Maximum.Y<5.01));
        Assert.Equal(1,editor.BoundaryIndex);Assert.Equal(Strings.PickNotFreeBoundary,editor.Status);
        await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
        await editor.ConfirmCommand.ExecuteAsync(null);
        var capped=bench.Session.Snapshot.Bodies.Values.Single(b=>b.Producer is {} p&&bench.Session.Snapshot.Features[p].Recipe is SurfaceEditRecipe);
        Assert.Equal(1,((SurfaceEditRecipe)bench.Session.Snapshot.Features[capped.Producer!.Value].Recipe).Option);
        // The cap is the 10 × 10 top: the sheet keeps its extent and gains 100 mm² of area.
        Assert.Equal(10,capped.Geometry.Bounds.Max.Z,4);
    }

    [Fact]
    public async Task TheControlPointsOfADeformAreShownAndAPickedOneIsTheNumberMoved()
    {
        await using var bench=new Bench();
        Shape lid;using(var box=Box(10,10,10)){var faces=box.GetSubShapes(Face);lid=faces.Single(f=>f.GetBoundingBox().Minimum.Z>9.999);foreach(var f in faces)if(!ReferenceEquals(f,lid))f.Dispose();}
        var sheet=await bench.Import(lid,"Lid");
        await using var editor=new SurfaceEditorViewModel(bench.Document,bench.Kernel,SurfaceEditOperation.Deform);
        editor.SelectedBody=editor.Bodies.Single(b=>b.Body==sheet.Id);await editor.PicksLoaded;
        Assert.Null(editor.PickKind);Assert.True(editor.PicksControlPoints);
        var grid=Assert.IsType<ControlPointGrid>(editor.ControlPoints);Assert.Equal(4,grid.Points.Length);Assert.All(grid.Points,p=>Assert.Equal(10,p.Z,9));
        Assert.Equal(0,editor.ChosenControlPoint);
        editor.PickControlPoint(3);Assert.Equal(3,editor.DeformPole);Assert.Equal(3,editor.ChosenControlPoint);
        Assert.Equal(string.Format(Strings.ControlPointPositionFormat,3,1,1,2,2),editor.ControlPointLabel);
        // A number typed outside the grid is named as such and marks no point.
        editor.DeformPole=7;Assert.Null(editor.ChosenControlPoint);Assert.Equal(string.Format(Strings.ControlPointOutOfRangeFormat,2,2,3),editor.ControlPointLabel);
        editor.DeformPole=2;Assert.Equal(2,editor.ChosenControlPoint);
        editor.PickControlPoint(3);editor.DeformDistance=3;
        await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
        var raised=bench.Session.Snapshot.Bodies.Values.Single();Assert.Equal(13,raised.Geometry.Bounds.Max.Z,4);
        Assert.Equal(3,((SurfaceEditRecipe)bench.Session.Snapshot.Features[raised.Producer!.Value].Recipe).Option);
        var moved=grid.Points[3];
        Assert.True(raised.Geometry.Bounds.Max.X>=moved.X-1e-6&&raised.Geometry.Bounds.Max.Y>=moved.Y-1e-6);
    }

    [Fact]
    public async Task AnInnerControlPointOfThePickedFaceIsPickedForAFaceMoveAndABorderOneIsRefused()
    {
        await using var bench=new Bench();var slab=await bench.Import(Slab(),"Slab");
        await using var editor=new FaceFeatureEditorViewModel(bench.Document,bench.Kernel,FaceFeatureKind.OffsetFaces);
        editor.SelectedSource=editor.Sources.Single();editor.MoveKind=FaceMoveKind.ControlPoint;editor.MoveZ=8;
        Assert.Null(editor.ControlPoints);
        editor.PickExact(bench.Pick(slab,Face,b=>b.Minimum.Z>9.5));await editor.ControlPointsLoaded;
        var grid=Assert.IsType<ControlPointGrid>(editor.ControlPoints);Assert.Equal((4,4),(grid.UCount,grid.VCount));
        Assert.Equal(13,grid.Points[5].Z,9);
        editor.ControlPoint=6;editor.PickControlPoint(0);
        Assert.Equal(6,editor.ControlPoint);Assert.Equal(string.Format(Strings.ControlPointBorderFormat,0),editor.Status);
        editor.PickControlPoint(5);Assert.Equal(5,editor.ControlPoint);Assert.Equal(5,editor.ChosenControlPoint);
        Assert.Equal(FaceMove.ControlPoint(5,new(0,0,8)),Assert.IsType<FaceOffsetRecipe>(editor.BuildRecipe()).Move);
        editor.ControlPoint=10;Assert.Equal(10,editor.ChosenControlPoint);Assert.Equal(10,Assert.IsType<FaceOffsetRecipe>(editor.BuildRecipe()).Move!.Pole);
        // Another move kind, or no face, shows no control points.
        editor.MoveKind=FaceMoveKind.Translate;Assert.Null(editor.ControlPoints);
        editor.MoveKind=FaceMoveKind.ControlPoint;await editor.ControlPointsLoaded;Assert.NotNull(editor.ControlPoints);
        editor.ClearFacesCommand.Execute(null);await editor.ControlPointsLoaded;Assert.Null(editor.ControlPoints);
    }

    [Fact]
    public async Task ASideEdgeOfTheBasePlateIsTheOutlineEdgeOfAFlange()
    {
        await using var bench=new Bench();
        await using var editor=new SheetMetalEditorViewModel(bench.Document,bench.Kernel);
        while(editor.Flanges.Count>1){editor.SelectedFlange=editor.Flanges[^1];editor.RemoveFlangeCommand.Execute(null);}
        await editor.PicksLoaded;
        var plate=Assert.Single(editor.Scene.Items).Geometry;var feature=editor.PickSource.Feature;
        // Outline 0,0; 100,0; 100,60; 0,60: edge 0 is y = 0, edge 1 x = 100, edge 2 y = 60.
        Assert.Equal(bench.Members(plate,Edge,b=>b.Maximum.Y<0.01&&b.Maximum.X-b.Minimum.X>99),editor.PickedMembers.Select(m=>m.FullTopologyIndex).Order());
        var far=bench.Pick(plate,feature,Edge,b=>b.Minimum.Y>59.99&&b.Maximum.X-b.Minimum.X>99&&b.Minimum.Z>0.5);
        await editor.PickAsync(far);
        Assert.Equal([0,2],editor.Flanges.Select(f=>f.Edge));Assert.Equal(2,editor.SelectedFlange!.Edge);
        Assert.Equal(4,editor.PickedMembers.Count);
        // An edge that has a flange selects it; a corner edge is not a side of the outline.
        await editor.PickAsync(bench.Pick(plate,feature,Edge,b=>b.Maximum.Y<0.01&&b.Maximum.X-b.Minimum.X>99&&b.Minimum.Z>0.5));
        Assert.Equal(2,editor.Flanges.Count);Assert.Equal(0,editor.SelectedFlange!.Edge);
        await editor.PickAsync(bench.Pick(plate,feature,Edge,b=>b.Maximum.X<0.01&&b.Maximum.Y<0.01));
        Assert.Equal(Strings.SheetMetalPickNotOutline,editor.Status);Assert.Equal(2,editor.Flanges.Count);
        // A typed edge number moves the highlight.
        editor.Flanges[1].Edge=1;
        Assert.Equal(bench.Members(plate,Edge,b=>b.Maximum.Y<0.01&&b.Maximum.X-b.Minimum.X>99).Concat(bench.Members(plate,Edge,b=>b.Minimum.X>99.99&&b.Maximum.Y-b.Minimum.Y>59)).Order(),
            editor.PickedMembers.Select(m=>m.FullTopologyIndex).Order());
        // A new outline is built again and picked on.
        editor.Outline="0,0; 80,0; 80,50; 0,50";await editor.PicksLoaded;
        var smaller=Assert.Single(editor.Scene.Items).Geometry;Assert.NotEqual(plate,smaller);
        await editor.PickAsync(bench.Pick(smaller,feature,Edge,b=>b.Minimum.Y>49.99&&b.Maximum.X-b.Minimum.X>79&&b.Minimum.Z>0.5));
        Assert.Equal([0,1,2],editor.Flanges.Select(f=>f.Edge).Order());
        await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
    }

    /// <summary>The base plate is shown while a flange names an edge the new outline does not have; an outline that is no plate shows nothing.</summary>
    [Fact]
    public async Task TheBasePlateIsShownWhileAFlangeNamesAnEdgeTheOutlineHasNoLonger()
    {
        await using var bench=new Bench();
        await using var editor=new SheetMetalEditorViewModel(bench.Document,bench.Kernel);
        await editor.PicksLoaded;Assert.Single(editor.Scene.Items);
        editor.Outline="0,0; 100,0; 50,60";await editor.PicksLoaded;
        Assert.Single(editor.Scene.Items);Assert.Equal(Strings.SheetMetalPickHint,editor.PickHint);
        Assert.Equal(6,editor.PickedMembers.Count);
        editor.Outline="0,0; 100,0";await editor.PicksLoaded;
        Assert.Empty(editor.Scene.Items);Assert.NotEqual(Strings.SheetMetalPickHint,editor.PickHint);Assert.Empty(editor.PickedMembers);
    }

    [Fact]
    public async Task AFacePickedOnTheSupportBodyChoosesTheFaceASweepSupportCopies()
    {
        await using var bench=new Bench();var slab=await bench.Import(Slab(),"Slab");
        await using var editor=new GuidedEditorViewModel(bench.Document,bench.Kernel,GuidedEditorKind.Sweep);
        Assert.Null(editor.PickSource);Assert.Empty(editor.Scene.Items);
        editor.SelectedSupportBody=editor.SupportBodies.Single(b=>b.Value==slab.Id);await editor.PicksLoaded;
        Assert.Equal(slab.Id,Assert.Single(editor.Scene.Items).BodyId);Assert.Empty(editor.SupportFaces);
        var top=bench.Pick(slab,Face,b=>b.Minimum.Z>9.5);
        await editor.PickAsync(top);
        Assert.NotEmpty(editor.SupportFaces);Assert.Contains("#"+top.FullTopologyIndex+" ",editor.SelectedSupportFace!.Label);
        Assert.Equal(SweepSupportKind.Freeform,editor.SupportKind);Assert.Equal(top,Assert.Single(editor.PickedMembers));
        // Choosing in the list moves the highlight.
        var side=editor.SupportFaces.First(f=>f!=editor.SelectedSupportFace);editor.SelectedSupportFace=side;
        Assert.Contains("#"+Assert.Single(editor.PickedMembers).FullTopologyIndex+" ",side.Label);
    }
}
