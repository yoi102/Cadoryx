using System.Windows;
using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using MahApps.Metro.Controls;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Tests;

/// <summary>
/// Geometry an editor names by number is picked by clicking in the editor's own 3D view (window messages to the view, never the user's mouse):
/// the pick appears in the typed field or list and the recipe confirmed stores it.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static Shape Quad(params (double X,double Y,double Z)[] corners)
    {
        using var polygon=new OCCT.BRepBuilderAPI_MakePolygon();foreach(var c in corners){using var point=new OCCT.gp_Pnt(c.X,c.Y,c.Z);polygon.Add(point);}polygon.Close();
        using var wire=polygon.Wire();using var maker=new OCCT.BRepBuilderAPI_MakeFace(wire,true);return maker.Face();
    }
    private static Shape Sewn(params Shape[] faces)
    {
        using var sewing=OCCT.Handle_BRepBuilderAPI_Sewing.Create(1e-6);foreach(var face in faces)using(face)sewing.Add(face);
        sewing.Perform();return sewing.SewedShape();
    }
    private static Shape Cube(){using var maker=new OCCT.BRepPrimAPI_MakeBox(10,10,10);return maker.Shape();}
    private static Shape Lid(){using var cube=Cube();var faces=cube.GetSubShapes(OCCT.TopAbs_ShapeEnum.TopAbs_FACE);var lid=faces.Single(f=>f.GetBoundingBox().Minimum.Z>9.999);foreach(var f in faces)if(!ReferenceEquals(f,lid))f.Dispose();return lid;}
    /// <summary>The sloping sides of a truncated pyramid: free boundaries of 80 mm (bottom, number 0) and 40 mm (top, z 10, number 1).</summary>
    private static Shape Lampshade()=>Sewn(Quad((0,0,0),(20,0,0),(15,5,10),(5,5,10)),Quad((20,0,0),(20,20,0),(15,15,10),(15,5,10)),
        Quad((20,20,0),(0,20,0),(5,15,10),(15,15,10)),Quad((0,20,0),(0,0,0),(5,5,10),(5,15,10)));
    /// <summary>A 40 × 30 × 10 slab whose top is a cubic Bézier face with 4 × 4 control points.</summary>
    private static Shape Slab()
    {
        var poles=Enumerable.Range(0,16).Select(i=>new ModelPoint(40d/3*(i/4),10*(i%4),i is 5 or 6 or 9 or 10?13:10)).ToArray();
        using var top=Cadoryx.NativeOcct.Surfaces.FreeformAuthoring.CreateSurfaceFace(Cadoryx.NativeOcct.Surfaces.FreeformSurfaceDefinition.Bezier(4,4,poles,null,null));
        using var sewing=OCCT.Handle_BRepBuilderAPI_Sewing.Create(1e-6);sewing.Add(top);
        foreach(var quad in new[]{Quad((0,0,0),(40,0,0),(40,30,0),(0,30,0)),Quad((0,0,0),(40,0,0),(40,0,10),(0,0,10)),Quad((40,0,0),(40,30,0),(40,30,10),(40,0,10)),
            Quad((40,30,0),(0,30,0),(0,30,10),(40,30,10)),Quad((0,30,0),(0,0,0),(0,0,10),(0,30,10))})using(quad)sewing.Add(quad);
        sewing.Perform();using var sewn=sewing.SewedShape();using var shell=OCCT.TopoDSFunctions.Shell(sewn);using var builder=new OCCT.BRepBuilderAPI_MakeSolid(shell);return builder.Solid();
    }
    /// <summary>A document of imported bodies, in order.</summary>
    private static async Task<CadDocumentViewModel> Imported(params (Shape Shape,string Name)[] bodies)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Picking"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        foreach(var (shape,name) in bodies)
            using(shape){using var stored=OcctGeometryBridge.StoreShape(shape,session.Assets);await session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),name));}
        return new(session,Kernel,new CadMessageLog());
    }
    private static CadBody Body(CadDocumentViewModel document,string name)=>document.Session.Snapshot.Bodies.Values.Single(b=>b.Name==name);
    private static T Recipe<T>(CadDocumentViewModel document) where T:GeometryRecipe=>document.Session.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<T>().Single();
    private static async Task ClickAt(OcctViewportHost host,Vector3d point){var (x,y)=host.Viewport!.WorldToScreen(point);await Click(host,x,y);}
    private static async Task Look(OcctViewportHost host,CadProjection projection){host.Viewport!.SetProjection(projection);host.Viewport.FitAll();await HiddenDesktop.Settle(50);}

    [ViewportFact]
    public Task TheFaceAReplaceFaceSwapsIsPickedInTheSurfaceWindow()
    {
        SoftwareOpenGl.Load();
        return Show(async ()=>{var d=await Imported((Cube(),"Cube"),(Quad((-5,-5,13),(15,-5,13),(15,15,13),(-5,15,13)),"New top"));return(new SurfaceEditorWindow(new(d,Kernel,SurfaceEditOperation.ReplaceFace)),d);},async (window,document)=>
        {
            var surface=(SurfaceEditorWindow)window;var editor=surface.Editor;var host=await Ready(window,surface.Host);
            editor.SelectedBody=editor.Bodies.Single(b=>b.Body==Body(document,"Cube").Id);editor.SelectedTool=editor.Bodies.Single(b=>b.Body==Body(document,"New top").Id);
            await editor.PicksLoaded;await HiddenDesktop.Settle(50);Assert.Equal(1,host.Viewport!.VisibleBodyCount);
            await Look(host,CadProjection.Top);var (w,h)=Size(host);
            int top;
            using(var shape=OcctGeometryBridge.ReadShape(Body(document,"Cube").Geometry,document.Session.Assets))
            using(var adjacency=shape.GetTopologyAdjacency(OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
                top=Enumerable.Range(0,adjacency.Ancestors.Count).Single(f=>adjacency.Ancestors[f].GetBoundingBox().Minimum.Z>9.99);
            Assert.Equal(-1,editor.ReplaceFaceIndex);
            await Click(host,w/2,h/2);await Until(()=>editor.ReplaceFaceIndex==top,()=>editor.Status);
            Assert.Equal(top,Find<NumericUpDown>(window,"ReplaceFaceIndexInput").Value);Assert.Single(editor.PickedMembers);
            await Press(Find<Button>(window,"PreviewButton"));await Until(()=>editor.CanConfirm,()=>editor.Status);
            await Press(Find<Button>(window,"ConfirmButton"));await Until(()=>!window.IsLoaded);
            var recipe=Recipe<SurfaceEditRecipe>(document);Assert.Equal(top,recipe.Option);
            Assert.Equal(1300,document.Session.Snapshot.Bodies.Values.Single(b=>b.Producer is {} p&&document.Session.Snapshot.Features[p].Recipe is SurfaceEditRecipe).Geometry.VolumeMm3,3);
        });
    }

    [ViewportFact]
    public Task TheFixedFaceOfAnUnfoldIsPickedInTheSurfaceWindow()
    {
        SoftwareOpenGl.Load();
        var bracket=new SheetMetalRecipe([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,0.44,[new(0,20),new(2,20)],RigidTransform3d.Identity);
        return Show(async ()=>{var d=await Document((bracket,"Bracket"));return(new SurfaceEditorWindow(new(d,Kernel,SurfaceEditOperation.Unfold)),d);},async (window,document)=>
        {
            var surface=(SurfaceEditorWindow)window;var editor=surface.Editor;var host=await Ready(window,surface.Host);
            await editor.PicksLoaded;await HiddenDesktop.Settle(50);await Look(host,CadProjection.Bottom);var (w,h)=Size(host);
            // Seen from below, the middle of the view is a face of the base; 7 is some other planar face.
            editor.UnfoldFixedFace=7;
            await Click(host,w/2,h/2);await Until(()=>editor.UnfoldFixedFace!=7,()=>editor.Status);
            var picked=Assert.Single(editor.PickedMembers);
            using(var shape=OcctGeometryBridge.ReadShape(Body(document,"Bracket").Geometry,document.Session.Assets))
            using(var map=TopologySnapshot.Create(shape))
            using(var face=map.CopySubshape(map.Select(picked.FullTopologyIndex)))
            {
                var bounds=face.GetBoundingBox();
                Assert.Equal(OCCT.GeomAbs_SurfaceType.GeomAbs_Plane,face.GetFaceSurfaceSnapshot().SurfaceType);
                Assert.True(bounds.Maximum.Z-bounds.Minimum.Z<1e-6&&bounds.Minimum.X<50&&bounds.Maximum.X>50&&bounds.Minimum.Y<30&&bounds.Maximum.Y>30,"The picked face is not the base under the middle.");
            }
            Assert.Equal(editor.UnfoldFixedFace,Find<NumericUpDown>(window,"UnfoldFixedFaceInput").Value);
            int number=editor.UnfoldFixedFace;
            await Press(Find<Button>(window,"PreviewButton"));await Until(()=>editor.CanConfirm,()=>editor.Status);
            await Press(Find<Button>(window,"ConfirmButton"));await Until(()=>!window.IsLoaded);
            Assert.Equal(number,Recipe<SurfaceEditRecipe>(document).Option);
        });
    }

    [ViewportFact]
    public Task TheFreeBoundaryAFillCapsIsPickedByAnEdgeInTheSurfaceWindow()
    {
        SoftwareOpenGl.Load();
        return Show(async ()=>{var d=await Imported((Lampshade(),"Shade"));return(new SurfaceEditorWindow(new(d,Kernel,SurfaceEditOperation.Fill)),d);},async (window,document)=>
        {
            var surface=(SurfaceEditorWindow)window;var editor=surface.Editor;var host=await Ready(window,surface.Host);
            await editor.PicksLoaded;await HiddenDesktop.Settle(50);await Look(host,CadProjection.Axonometric);
            Assert.Equal(0,editor.BoundaryIndex);Assert.Equal(4,editor.PickedMembers.Count);
            await ClickAt(host,new(10,5,10));await Until(()=>editor.BoundaryIndex==1,()=>editor.Status);
            Assert.Equal(1,Find<NumericUpDown>(window,"BoundaryIndexInput").Value);Assert.Equal(4,editor.PickedMembers.Count);
            await Press(Find<Button>(window,"PreviewButton"));await Until(()=>editor.CanConfirm,()=>editor.Status);
            await Press(Find<Button>(window,"ConfirmButton"));await Until(()=>!window.IsLoaded);
            Assert.Equal(1,Recipe<SurfaceEditRecipe>(document).Option);
        });
    }

    [ViewportFact]
    public Task TheControlPointADeformMovesIsPickedByItsMarkerInTheSurfaceWindow()
    {
        SoftwareOpenGl.Load();
        return Show(async ()=>{var d=await Imported((Lid(),"Lid"));return(new SurfaceEditorWindow(new(d,Kernel,SurfaceEditOperation.Deform)),d);},async (window,document)=>
        {
            var surface=(SurfaceEditorWindow)window;var editor=surface.Editor;var host=await Ready(window,surface.Host);
            await editor.PicksLoaded;await HiddenDesktop.Settle(50);await Look(host,CadProjection.Axonometric);
            var grid=editor.ControlPoints!;Assert.Equal(4,host.Viewport!.ControlPointMarkerCount);Assert.Equal(0,host.Viewport.ChosenControlPoint);
            await ClickAt(host,grid.Points[3]);await Until(()=>editor.DeformPole==3,()=>editor.Status);
            Assert.Equal(3,host.Viewport.ChosenControlPoint);Assert.Equal(3,Find<NumericUpDown>(window,"DeformPoleInput").Value);
            Assert.Contains("3",Find<TextBlock>(window,"ControlPointPosition").Text);
            // The typed number moves the orange marker.
            editor.DeformPole=1;await HiddenDesktop.Settle(20);Assert.Equal(1,host.Viewport.ChosenControlPoint);
            await ClickAt(host,grid.Points[2]);await Until(()=>editor.DeformPole==2,()=>editor.Status);
            editor.DeformDistance=3;
            await Press(Find<Button>(window,"PreviewButton"));await Until(()=>editor.CanConfirm,()=>editor.Status);
            await Press(Find<Button>(window,"ConfirmButton"));await Until(()=>!window.IsLoaded);
            Assert.Equal(2,Recipe<SurfaceEditRecipe>(document).Option);Assert.Equal(13,document.Session.Snapshot.Bodies.Values.Single().Geometry.Bounds.Max.Z,4);
        });
    }

    [ViewportFact]
    public Task TheControlPointAFaceMoveTakesIsPickedByItsMarkerInTheFaceWindow()
    {
        SoftwareOpenGl.Load();
        return Show(async ()=>{var d=await Imported((Slab(),"Slab"));return(new FaceFeatureEditorWindow(new(d,Kernel,FaceFeatureKind.OffsetFaces)),d);},async (window,document)=>
        {
            var face=(FaceFeatureEditorWindow)window;var editor=face.Editor;var host=await Ready(window,face.Host);
            editor.SelectedSource=editor.Sources.Single();editor.MoveKind=FaceMoveKind.ControlPoint;editor.MoveZ=8;
            await HiddenDesktop.Settle(50);await Look(host,CadProjection.Top);var (w,h)=Size(host);
            await Click(host,w/2,h/2);await Until(()=>editor.ClosingFaces.Count==1,()=>editor.Status);
            await editor.ControlPointsLoaded;await HiddenDesktop.Settle(50);
            var grid=editor.ControlPoints!;Assert.Equal(16,host.Viewport!.ControlPointMarkerCount);
            // A border point would move a neighbouring face and is refused; an inner one is taken, and the face stays the only pick.
            editor.ControlPoint=6;await HiddenDesktop.Settle(20);Assert.Equal(6,host.Viewport.ChosenControlPoint);
            await ClickAt(host,grid.Points[0]);await Until(()=>editor.Status.Length>0&&editor.Status!=editor.Hint);Assert.Equal(6,editor.ControlPoint);
            await ClickAt(host,grid.Points[5]);await Until(()=>editor.ControlPoint==5,()=>editor.Status);
            Assert.Single(editor.ClosingFaces);Assert.Equal(5,host.Viewport.ChosenControlPoint);Assert.Equal(5,Find<NumericUpDown>(window,"ControlPointInput").Value);
            await Press(Find<Button>(window,"PreviewButton"));await Until(()=>editor.CanConfirm,()=>editor.Status);
            await Press(Find<Button>(window,"ConfirmButton"));await Until(()=>!window.IsLoaded);
            Assert.Equal(FaceMove.ControlPoint(5,new(0,0,8)),Recipe<FaceOffsetRecipe>(document).Move);
        });
    }

    [ViewportFact]
    public Task AFlangeIsAddedByPickingASideEdgeOfTheBaseInTheSheetMetalWindow()
    {
        SoftwareOpenGl.Load();
        return Show(async ()=>{var d=await Document();return(new SheetMetalEditorWindow(new(d,Kernel)),d);},async (window,document)=>
        {
            var sheet=(SheetMetalEditorWindow)window;var editor=sheet.Editor;var host=await Ready(window,sheet.Host);var grid=Find<DataGrid>(window,"SheetFlangeGrid");
            for(int i=3;i>=1;i--){grid.SelectedIndex=i;await Press(Find<Button>(window,"RemoveFlangeButton"));}
            await editor.PicksLoaded;await HiddenDesktop.Settle(50);Assert.Equal(1,host.Viewport!.VisibleBodyCount);
            await Look(host,CadProjection.Top);
            // Outline 0,0; 100,0; 100,60; 0,60: the edge at y = 60 is edge 2.
            await ClickAt(host,new(50,60,0));await Until(()=>editor.Flanges.Count==2,()=>editor.Status);
            Assert.Equal(2,editor.SelectedFlange!.Edge);Assert.Equal(2,grid.Items.Count);
            // Clicking an edge that has a flange selects its row.
            await ClickAt(host,new(50,0,0));await Until(()=>editor.SelectedFlange?.Edge==0,()=>editor.Status);Assert.Equal(2,editor.Flanges.Count);
            await Press(Find<Button>(window,"PreviewButton"));await Until(()=>editor.CanConfirm,()=>editor.Status);
            await Press(Find<Button>(window,"ConfirmButton"));await Until(()=>!window.IsLoaded);
            Assert.Equal([0,2],Recipe<SheetMetalRecipe>(document).Flanges.Select(f=>f.Edge));
        });
    }

    [ViewportFact]
    public Task TheFaceASweepSupportCopiesIsPickedInTheGuidedWindow()
    {
        SoftwareOpenGl.Load();
        return Show(async ()=>{var d=await Imported((Slab(),"Slab"));return(new GuidedEditorWindow(new(d,Kernel,GuidedEditorKind.Sweep)),d);},async (window,document)=>
        {
            var guided=(GuidedEditorWindow)window;var editor=guided.Editor;var host=await Ready(window,guided.Host);
            editor.SelectedSupportBody=editor.SupportBodies.Single(b=>b.Value==Body(document,"Slab").Id);await editor.PicksLoaded;await HiddenDesktop.Settle(50);
            Assert.Equal(1,host.Viewport!.VisibleBodyCount);await Look(host,CadProjection.Top);var (w,h)=Size(host);
            await Click(host,w/2,h/2);await Until(()=>editor.SelectedSupportFace is not null,()=>editor.Status);
            int top;
            using(var shape=OcctGeometryBridge.ReadShape(Body(document,"Slab").Geometry,document.Session.Assets))
            using(var map=TopologySnapshot.Create(shape))
                top=map.Topology.Single(t=>{if(t.Kind!=OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;using var f=map.CopySubshape(t.Selection);return f.GetBoundingBox().Minimum.Z>9.5;}).Selection.Index;
            Assert.Contains("#"+top+" ",editor.SelectedSupportFace!.Label);Assert.Equal(editor.SelectedSupportFace,Find<ComboBox>(window,"SupportFacePicker").SelectedItem);
            Assert.Equal(SweepSupportKind.Freeform,editor.SupportKind);Assert.Equal(top,Assert.Single(editor.PickedMembers).FullTopologyIndex);
        });
    }
}
