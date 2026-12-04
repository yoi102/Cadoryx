using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.NativeOcct.Exchange;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, "打开文件非常的慢": a body is meshed for display once, by the view itself and not inside the display call; a face
/// with many holes is meshed and drawn; and a scene of a few bodies with much geometry is shown body by body.
/// </summary>
public sealed partial class EditorWindowTests
{
    /// <summary>A 50 × 40 × 2 plate with twenty square holes, written as a STEP file: its two large faces have 21 wires each.</summary>
    private static void WriteHoledPlate(string path)
    {
        static OCCT.TopoDS_Wire Rectangle(double x0,double y0,double x1,double y1,bool clockwise)
        {
            (double X,double Y)[] corners=clockwise?[(x0,y0),(x0,y1),(x1,y1),(x1,y0)]:[(x0,y0),(x1,y0),(x1,y1),(x0,y1)];
            using var polygon=new OCCT.BRepBuilderAPI_MakePolygon();
            foreach(var c in corners){using var point=new OCCT.gp_Pnt(c.X,c.Y,0);polygon.Add(point);}
            polygon.Close();return polygon.Wire();
        }
        using var outer=Rectangle(0,0,50,40,clockwise:false);using var maker=new OCCT.BRepBuilderAPI_MakeFace(outer,true);
        for(int c=0;c<5;c++)for(int r=0;r<4;r++){using var hole=Rectangle(c*10+3,r*10+3,c*10+7,r*10+7,clockwise:true);maker.Add(hole);}
        using var face=maker.Face();using var up=new OCCT.gp_Vec(0,0,2);using var direction=new OCCT.BRepPrimAPI_MakePrism(face,up,false,false);
        using var plate=direction.Shape();NativeShapeExchange.WriteStep(plate,path);
    }

    [ViewportFact]
    public Task ABodyIsMeshedOnceByTheViewAndAHoledPlateIsDrawnWithItsHoles()=>InMainWindow(_=>{},async (window,main,provider)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        var host=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible);
        // The box was meshed by the view, once; selecting it and showing it in another display mode makes its picture anew, not its mesh.
        Assert.Equal(1,viewport.TessellatedShapeCount);
        document.Selection.Replace([new SelectionTarget(item.Path,item.BodyId,item.Geometry.Revision)]);await HiddenDesktop.Settle(200);
        document.Selection.Replace([]);await HiddenDesktop.Settle(200);
        main.SetDisplayCommand.Execute("Wireframe");await HiddenDesktop.Settle(200);main.SetDisplayCommand.Execute("Shaded");await HiddenDesktop.Settle(200);
        Assert.Equal(1,viewport.TessellatedShapeCount);
        // Another body is another mesh; the first one stays.
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(80,0,0)),"Second"));
        await Until(()=>viewport.VisibleBodyCount==2);await HiddenDesktop.Settle(200);
        Assert.Equal(2,viewport.TessellatedShapeCount);Assert.Equal(0,viewport.UnmeshedFaceCount);

        // An imported plate with twenty holes: every face has its mesh, and the holes are holes in the picture.
        using var files=new TestFiles();string path=files.PathFor("plate.step");WriteHoledPlate(path);
        int before=main.Documents.Count;await main.OpenPathAsync(path);
        Assert.Equal(before+1,main.Documents.Count);var plate=main.ActiveDocument!;
        await Until(()=>Tree(window).OfType<OcctViewportHost>().Any(h=>h.IsVisible&&h.Viewport is {} v&&!ReferenceEquals(v,viewport)&&v.VisibleBodyCount==1),()=>main.StatusText);
        var plateHost=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible);var plateView=plateHost.Viewport!;
        Assert.Equal(1,plateView.TessellatedShapeCount);Assert.Equal(0,plateView.UnmeshedFaceCount);
        main.SetViewCommand.Execute("Top");await HiddenDesktop.Settle(300);main.FitViewCommand.Execute(null);await HiddenDesktop.Settle(600);
        var camera=plateView.CaptureCamera();var (w,h)=Size(plateHost);
        // The middle of a hole (25, 25 is the middle of the hole in the third column and the third row) shows what is behind the plate;
        // the bridge between two holes (30, 25) shows the plate.
        var hole=plateView.WorldToScreen(new Vector3d(25,25,2));var bridge=plateView.WorldToScreen(new Vector3d(30,25,2));
        var picture=Picture(plateHost);
        int At((int X,int Y) point)=>picture.Pixels[point.Y*picture.Width+point.X];
        int corner=picture.Pixels[4*picture.Width+4];
        var (hr,hg,hb)=Rgb(At(hole));var (br,bg,bb)=Rgb(At(bridge));var (cr,cg,cb)=Rgb(corner);
        Assert.True(Math.Abs(hr-br)+Math.Abs(hg-bg)+Math.Abs(hb-bb)>40,$"The hole ({hr},{hg},{hb}) looks like the plate ({br},{bg},{bb}); the background is ({cr},{cg},{cb}), the view {w}×{h}, the eye at {camera.Eye}.");
    });

    [ViewportFact]
    public Task ASceneOfAFewBodiesWithMuchGeometryIsShownBodyByBody()=>InMainWindow(_=>{},async (window,main,provider)=>
    {
        var (document,_,viewport)=await ToolBox(window,main);
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(80,0,0)),"Second"));
        await Until(()=>viewport.VisibleBodyCount==2);
        using var files=new TestFiles();string saved=files.PathFor("saved.cadoryx"),first=files.PathFor("first.cadoryx"),second=files.PathFor("second.cadoryx");
        await document.Session.SaveAsync(new CadDocumentStorage(),saved);File.Copy(saved,first);File.Copy(saved,second);
        var timings=new List<ProgressiveSceneTiming>();void Timed(ProgressiveSceneTiming timing){if(!timing.IsSecondary)timings.Add(timing);}
        long usual=ViewportPane.ProgressiveGeometryBytes;ViewportPane.SceneLoadTimed+=Timed;
        try
        {
            async Task<Cadoryx.Rendering.Occt.OcctViewport> Open(string path)
            {
                int before=main.Documents.Count;await main.OpenPathAsync(path);Assert.True(before+1==main.Documents.Count,$"{main.Documents.Count} documents after opening {Path.GetFileName(path)}: {main.StatusText}");
                await Until(()=>Tree(window).OfType<OcctViewportHost>().Any(h=>h.IsVisible&&h.Viewport is {} v&&!ReferenceEquals(v,viewport)&&v.VisibleBodyCount==2),()=>main.StatusText);
                await HiddenDesktop.Settle(200);
                return Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible).Viewport!;
            }
            // Two small boxes are far below the limit: the scene is shown in one piece, as it always was.
            Assert.Equal(4L<<20,usual);
            var whole=await Open(first);
            Assert.Empty(timings);Assert.Equal(2,whole.VisibleBodyCount);
            // With the limit below what the two boxes weigh, the same file is shown body by body, and the load says when it is done.
            ViewportPane.ProgressiveGeometryBytes=1;
            var stepwise=await Open(second);
            await Until(()=>timings.Count==1,()=>main.StatusText);
            Assert.Equal(2,timings[0].VisibleInstances);Assert.Equal(2,stepwise.VisibleBodyCount);Assert.Equal(2,stepwise.TessellatedShapeCount);
            Assert.DoesNotContain(Tree(window).OfType<ViewportPane>(),pane=>pane.IsSceneLoading);
        }
        finally{ViewportPane.ProgressiveGeometryBytes=usual;ViewportPane.SceneLoadTimed-=Timed;}
    });
}
