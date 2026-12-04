using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>
/// 2026-12-04, third batch (ODA Viewer's markups): the red-line marks of a review. Here the sheet's geometry, the outlines of the
/// marks, the document's markup (tools, adding, removing) and the file the marks are kept in; drawing them with the mouse is in the
/// window tests.
/// </summary>
public sealed class ViewMarkupTests
{
    // A view from the front: the sheet's right is the model's +X and its up the model's +Z, through (5, 0, 7).
    private static readonly CadCamera Front=new(new(5,-100,7),new(5,0,7),Vector3d.UnitZ,1.5,80,45,0.1,1000,false,true);

    [Fact]
    public void TheSheetFacesItsViewAndMapsItsPointsBothWays()
    {
        var frame=ViewMarkupFrame.Facing(Front);
        Assert.Equal(new Vector3d(5,0,7),frame.Origin);Assert.Equal(0,(frame.Right-new Vector3d(1,0,0)).Length,12);
        Assert.Equal(0,(frame.Up-Vector3d.UnitZ).Length,12);Assert.Equal(0,(frame.Normal-new Vector3d(0,-1,0)).Length,12);
        var world=frame.ToWorld(new(10,-3));Assert.Equal(new Vector3d(15,0,4),world);
        Assert.Equal(new Point2d(10,-3),frame.ToSheet(world));
        // A line of sight from the eye's side meets the sheet where it crosses it; one that runs along the sheet does not.
        var met=frame.Meet(new(15,-50,4),new(0,1,0));Assert.Equal(10,met!.Value.X,12);Assert.Equal(-3,met.Value.Y,12);
        Assert.Null(frame.Meet(new(0,-50,0),new(1,0,0)));
        // Seen at an angle the point still lies on the sheet.
        var oblique=frame.Meet(new(15,-50,54),new Vector3d(0,1,-1).Normalized());Assert.Equal(10,oblique!.Value.X,9);Assert.Equal(-3,oblique.Value.Y,9);
    }

    [Fact]
    public void EachMarkHasItsOutline()
    {
        var rectangle=Assert.Single(ViewMarkupGeometry.Outline(new(ViewMarkupKind.Rectangle,[new(0,0),new(40,20)])));
        Assert.Equal(new Point2d[]{new(0,0),new(40,0),new(40,20),new(0,20),new(0,0)},rectangle);

        var circle=Assert.Single(ViewMarkupGeometry.Outline(new(ViewMarkupKind.Circle,[new(10,10),new(13,14)])));
        Assert.Equal(73,circle.Count);Assert.Equal(circle[0],circle[^1]);
        Assert.All(circle,p=>Assert.Equal(5,Math.Sqrt(Math.Pow(p.X-10,2)+Math.Pow(p.Y-10,2)),9));

        // A cloud's arcs bulge outward: every point is on or outside its rectangle, it passes through the four corners, and it closes.
        foreach(var (a,b) in new[]{(new Point2d(0,0),new Point2d(60,30)),(new Point2d(60,30),new Point2d(0,0)),(new Point2d(-5,8),new Point2d(3,2))})
        {
            var cloud=Assert.Single(ViewMarkupGeometry.Outline(new(ViewMarkupKind.Cloud,[a,b])));
            double left=Math.Min(a.X,b.X),right=Math.Max(a.X,b.X),bottom=Math.Min(a.Y,b.Y),top=Math.Max(a.Y,b.Y);
            Assert.Equal(cloud[0],cloud[^1]);Assert.True(cloud.Count>=4*2*8);
            Assert.All(cloud,p=>Assert.False(p.X>left+1e-9&&p.X<right-1e-9&&p.Y>bottom+1e-9&&p.Y<top-1e-9,$"{p} is inside the cloud's rectangle."));
            foreach(var corner in new Point2d[]{new(left,bottom),new(right,bottom),new(right,top),new(left,top)})
                Assert.Contains(cloud,p=>Math.Abs(p.X-corner.X)<1e-9&&Math.Abs(p.Y-corner.Y)<1e-9);
            // The bumps stay close: none reaches farther out than a third of the shorter side.
            double reach=Math.Min(right-left,top-bottom)/3;
            Assert.All(cloud,p=>Assert.True(p.X>=left-reach&&p.X<=right+reach&&p.Y>=bottom-reach&&p.Y<=top+reach));
        }

        Point2d[] stroke=[new(0,0),new(1,2),new(3,3)];
        Assert.Equal(stroke,Assert.Single(ViewMarkupGeometry.Outline(new(ViewMarkupKind.Freehand,[..stroke]))));
        Assert.Empty(ViewMarkupGeometry.Outline(new(ViewMarkupKind.Text,[new(1,1)],"看这里")));
    }

    [Fact]
    public void ADragMakesAMarkAndAClickDoesNot()
    {
        Point2d[] drag=[new(0,0),new(4,1),new(9,6)];
        Assert.Equal(new ViewMarkupShape(ViewMarkupKind.Rectangle,[new(0,0),new(9,6)]),ViewMarkupGeometry.FromDrag(ViewMarkupKind.Rectangle,drag));
        Assert.Equal(new ViewMarkupShape(ViewMarkupKind.Circle,[new(0,0),new(9,6)]),ViewMarkupGeometry.FromDrag(ViewMarkupKind.Circle,drag));
        Assert.Equal(new ViewMarkupShape(ViewMarkupKind.Freehand,[..drag]),ViewMarkupGeometry.FromDrag(ViewMarkupKind.Freehand,drag));
        // One point, a rectangle without width, a circle without radius, the text tool: no mark.
        Assert.Null(ViewMarkupGeometry.FromDrag(ViewMarkupKind.Rectangle,[new(0,0)]));
        Assert.Null(ViewMarkupGeometry.FromDrag(ViewMarkupKind.Rectangle,[new(0,0),new(0,5)]));
        Assert.Null(ViewMarkupGeometry.FromDrag(ViewMarkupKind.Cloud,[new(0,0),new(5,0)]));
        Assert.Null(ViewMarkupGeometry.FromDrag(ViewMarkupKind.Circle,[new(2,2),new(2,2)]));
        Assert.Null(ViewMarkupGeometry.FromDrag(ViewMarkupKind.Text,drag));
    }

    [Fact]
    public void AMarkThatCannotBeDrawnIsRefused()
    {
        foreach(var wrong in new ViewMarkupShape[]
        {
            new(ViewMarkupKind.Rectangle,[new(0,0)]),new(ViewMarkupKind.Rectangle,[new(0,0),new(1,1),new(2,2)]),new(ViewMarkupKind.Circle,[new(0,0),new(double.NaN,1)]),
            new(ViewMarkupKind.Freehand,[new(0,0)]),new(ViewMarkupKind.Text,[new(0,0)],""),new(ViewMarkupKind.Text,[new(0,0)],"   "),
            new(ViewMarkupKind.Text,[new(0,0)],new string('x',ViewMarkupShape.MaximumTextLength+1)),new(ViewMarkupKind.Rectangle,[new(0,0),new(1,1)],"text"),
            new((ViewMarkupKind)42,[new(0,0),new(1,1)]),new(ViewMarkupKind.Circle,default),new(ViewMarkupKind.Rectangle,[new(0,0),new(2e9,1)]),
        })
            Assert.Throws<CadValidationException>(wrong.Validate);
        new ViewMarkupShape(ViewMarkupKind.Text,[new(0,0)],"注意这个孔").Validate();
    }

    [Fact]
    public void TheDocumentsMarkupStartsToolsOnASheetAndKeepsTheMarks()
    {
        var markup=new ViewMarkupViewModel();int changes=0;markup.Changed+=(_,_)=>changes++;
        // Without a view to give the sheet its camera no tool starts.
        Assert.False(markup.StartTool(ViewMarkupKind.Rectangle));Assert.Null(markup.Tool);Assert.Null(markup.Sheet);Assert.Equal(0,changes);
        // A view answers with its camera: the sheet faces it and the tool is on.
        var asked=new List<ViewMarkupKind>();markup.ToolRequested+=(_,kind)=>{asked.Add(kind);markup.Begin(kind,Front);};
        Assert.True(markup.StartTool(ViewMarkupKind.Rectangle));
        Assert.Equal(ViewMarkupKind.Rectangle,markup.Tool);Assert.Equal(Front,markup.Sheet!.Camera);Assert.False(markup.HasMarks);Assert.Equal(1,changes);

        markup.Add(new(ViewMarkupKind.Rectangle,[new(0,0),new(10,5)]));
        Assert.True(markup.AddText(new(2,2)," 孔距不对 \r\n请核对 "));Assert.False(markup.AddText(new(2,2),"  "));Assert.False(markup.AddText(new(2,2),null));
        Assert.Equal(2,markup.Count);Assert.Equal("孔距不对  请核对",markup.Sheet!.Shapes[1].Text);
        // With marks on the sheet another tool draws on the same sheet without asking a view again; the same tool again ends it.
        Assert.True(markup.StartTool(ViewMarkupKind.Cloud));Assert.Equal(new[]{ViewMarkupKind.Rectangle},asked);Assert.Equal(Front,markup.Sheet.Camera);
        Assert.True(markup.StartTool(ViewMarkupKind.Cloud));Assert.Null(markup.Tool);Assert.Equal(2,markup.Count);
        // The last mark goes first; an empty sheet has none to remove.
        Assert.True(markup.RemoveLast());Assert.Equal(ViewMarkupKind.Rectangle,Assert.Single(markup.Sheet!.Shapes).Kind);
        Assert.True(markup.RemoveLast());Assert.False(markup.RemoveLast());Assert.False(markup.HasMarks);
        // An empty sheet takes the camera of the view the next tool starts in.
        var other=Front with{Eye=new(105,0,7),Target=new(5,0,7)};
        markup.ToolRequested+=(_,_)=>{};asked.Clear();
        var second=new ViewMarkupViewModel();second.ToolRequested+=(_,kind)=>second.Begin(kind,other);
        Assert.True(second.StartTool(ViewMarkupKind.Circle));Assert.Equal(other,second.Sheet!.Camera);
        // Clearing forgets the sheet and ends the tool.
        second.Add(new(ViewMarkupKind.Circle,[new(0,0),new(3,4)]));Assert.True(second.Clear());Assert.Null(second.Sheet);Assert.Null(second.Tool);Assert.False(second.Clear());
        // A mark needs a sheet, and an invalid one is refused without changing anything.
        Assert.Throws<InvalidOperationException>(()=>second.Add(new(ViewMarkupKind.Circle,[new(0,0),new(3,4)])));
        Assert.Throws<CadValidationException>(()=>markup.Add(new(ViewMarkupKind.Circle,[new(1,1),new(1,1)])));Assert.Equal(0,markup.Count);
    }

    [Fact]
    public void TheMarksAreSavedToAFileOfTheirOwnAndLoadedBack()
    {
        var markup=new ViewMarkupViewModel();markup.Begin(ViewMarkupKind.Rectangle,Front with{Perspective=true});
        Assert.Throws<CadValidationException>(()=>new ViewMarkupViewModel().Save());
        markup.Add(new(ViewMarkupKind.Rectangle,[new(0,0),new(10.5,-5.25)]));markup.Add(new(ViewMarkupKind.Circle,[new(1,2),new(4,6)]));
        markup.Add(new(ViewMarkupKind.Cloud,[new(-20,-10),new(20,10)]));markup.Add(new(ViewMarkupKind.Freehand,[new(0,0),new(1,1),new(2,0.5)]));
        markup.AddText(new(3,3),"注意这个孔 \"Ø8\" <核对>");
        string file=markup.Save();
        Assert.Contains("\"format\": \"cadoryx-markup\"",file);Assert.Contains("\"version\": 1",file);Assert.Contains("注意这个孔",file);

        var loaded=new ViewMarkupViewModel();int shown=0;loaded.SheetViewRequested+=(_,_)=>shown++;
        loaded.Begin(ViewMarkupKind.Text,Front);loaded.Load(file);
        // The same camera and marks; loading ends the tool and asks the views to show the sheet's view.
        Assert.Equal(markup.Sheet,loaded.Sheet);Assert.Equal(5,loaded.Count);Assert.Null(loaded.Tool);Assert.Equal(1,shown);
        Assert.True(loaded.Sheet!.Camera.Perspective);Assert.Equal(file,loaded.Save());

        // What is not a markup file, another version, or damaged, is refused with its reason and leaves the marks as they were.
        void Refused(string text,string reason)
        {
            var error=Assert.Throws<CadValidationException>(()=>loaded.Load(text));Assert.Equal(reason,error.Message);
            Assert.Equal(markup.Sheet,loaded.Sheet);Assert.Equal(1,shown);
        }
        Refused("not json","MarkupNotAFile");Refused("{}","MarkupNotAFile");Refused("[1,2]","MarkupNotAFile");
        Refused(file.Replace("\"version\": 1","\"version\": 2"),"MarkupUnknownVersion");
        Refused(file.Replace("\"Rectangle\"","\"Hexagon\""),"MarkupInvalid");
        Refused(file.Replace("\"scale\": 80","\"scale\": \"wide\""),"MarkupInvalid");
        Refused(file.Replace("10.5","1e400"),"MarkupInvalid");
        Refused(file.Replace("\"version\": 1","\"version\": \"one\""),"MarkupInvalid");
        Refused(file.Replace("\"marks\"","\"shapes\""),"MarkupInvalid");
        Refused(file.Replace("\"eye\": [","\"eye\": [0, "),"MarkupInvalid");
    }

    [Fact]
    public void TheSheetHoldsALimitedNumberOfMarks()
    {
        var markup=new ViewMarkupViewModel();markup.Begin(ViewMarkupKind.Rectangle,Front);
        for(int i=0;i<ViewMarkupSheet.MaximumShapes;i++)markup.Add(new(ViewMarkupKind.Rectangle,[new(i,0),new(i+1,1)]));
        var error=Assert.Throws<CadValidationException>(()=>markup.Add(new(ViewMarkupKind.Rectangle,[new(0,0),new(1,1)])));
        Assert.Equal("MarkupTooMany",error.Message);Assert.Equal(ViewMarkupSheet.MaximumShapes,markup.Count);
    }
}
