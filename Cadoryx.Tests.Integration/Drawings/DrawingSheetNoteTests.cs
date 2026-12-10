using ACadSharp.Entities;
using ACadSharp.IO;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Dwg;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Drawings;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Drawings;

/// <summary>2026-12-10: sheet notes with leaders (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 3).</summary>
public sealed class DrawingSheetNoteTests
{
    private sealed class Fixture : IAsyncDisposable
    {
        internal MemoryAssetStore Assets {get;}=new();internal OcctGeometryKernel Kernel {get;}=new();
        internal CadDocumentSession Session {get;}
        internal Guid Sheet {get;private set;}internal Guid View {get;private set;}
        internal Fixture(){Session=new(DocumentSnapshot.Create("Notes"),Assets,Kernel,new InlineSessionDispatcher());}
        /// <summary>A box 10 x 20 x 30 mm from the origin, drawn from the top at 1:1 with its centre at (100, 75) on the sheet.</summary>
        internal async Task Init()
        {
            await Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Part"));
            var sheet=DrawingSheetTemplate.Create("Notes");Sheet=sheet.Id;View=Guid.NewGuid();
            await Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
            await Session.ExecuteAsync(TechnicalDrawingCommands.AddView(Sheet,View,"Top",DrawingViewKind.Top,new(100,75),1));
        }
        internal TechnicalDrawingSheet Drawing=>Session.Snapshot.DrawingSheets[Sheet];
        /// <summary>Where the model point (x, y) of the top view is on the sheet.</summary>
        internal Point2d Page(double x,double y)=>DrawingViewMap.Create(Drawing.Views.Single(v=>v.Id==View))!.ToPage(new(x,y));
        internal Task<DrawingLeaderEndPick> Pick(Point2d page)=>DrawingSheetNoteCommands.PickLeaderEndAsync(Session.Snapshot,Kernel,Assets,Drawing,page,default);
        internal static DrawingNoteLeader Leader(DrawingLeaderEndPick pick,DrawingLeaderArrowhead arrowhead,Point2d? bend=null)=>
            new(Guid.NewGuid(),pick.ViewId,pick.Pick.Target,pick.Pick.End,pick.Pick.U,pick.Pick.V,pick.Pick.Point,arrowhead,bend);
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }

    private static string? Key(Exception error)=>(error.Data[CadMessage.DataKey] as CadMessage)?.Key;
    private static void Near(Vector3d expected,Vector3d actual)
    {Assert.Equal(expected.X,actual.X,6);Assert.Equal(expected.Y,actual.Y,6);Assert.Equal(expected.Z,actual.Z,6);}

    [Fact] public async Task ALeaderEndsOnTheFaceEdgeOrVertexUnderTheClick()
    {
        await using var f=new Fixture();await f.Init();
        // Inside the outline the face in front: the top of the box, at the point clicked.
        var face=await f.Pick(f.Page(4,7));
        Assert.Equal(DrawingLeaderEnd.Face,face.Pick.End);Assert.Equal(f.View,face.ViewId);Near(new(4,7,30),face.Pick.Point);
        // On a drawn line the edge in front (the top one of the two edges the right side shows), at the point clicked.
        var edge=await f.Pick(f.Page(10,5));
        Assert.Equal(DrawingLeaderEnd.Edge,edge.Pick.End);Near(new(10,5,30),edge.Pick.Point);
        // Near a corner the vertex in front.
        var corner=f.Page(10,20);var vertex=await f.Pick(new(corner.X-.3,corner.Y+.3));
        Assert.Equal(DrawingLeaderEnd.Vertex,vertex.Pick.End);Near(new(10,20,30),vertex.Pick.Point);
        // Beside the view there is nothing to end on.
        var beside=await Assert.ThrowsAnyAsync<Exception>(()=>f.Pick(new(20,20)));
        Assert.Equal("Commands.LeaderEndOutsideViews",Key(beside));
        // The kernel proves the ends again from what was kept.
        foreach(var pick in new[]{face,edge,vertex})
            Near(pick.Pick.Point,await f.Kernel.EvaluateDrawingLeaderEndAsync(f.Session.Snapshot,pick.Pick.Target,pick.Pick.End,pick.Pick.U,pick.Pick.V,f.Assets));
    }

    [Fact] public async Task ANoteWithLeadersIsDrawnMovesWithItsViewFollowsTheModelAndIsSavedAndExported()
    {
        await using var f=new Fixture();await f.Init();using var files=new TestFiles();
        var empty=files.PathFor("no-notes.cadoryx");await f.Session.SaveAsync(new CadDocumentStorage(),empty);
        Assert.DoesNotContain(DrawingLeaderNotesCapability.Name,CadoryxArchive.Manifest(empty).RequiredCapabilities);
        Assert.NotEqual("0.7.27",CadoryxArchive.Manifest(empty).ApplicationVersion);
        var note=Guid.NewGuid();var free=Guid.NewGuid();
        await f.Session.ExecuteAsync(DrawingSheetNoteCommands.AddNote(f.Sheet,note,"2 HOLES\r\n⌀2 THRU",new(150,40),3.5,DrawingNoteBorder.Rectangle));
        await f.Session.ExecuteAsync(DrawingSheetNoteCommands.AddNote(f.Sheet,free,"BREAK ALL EDGES",new(150,150),
            DrawingSheetNotes.DefaultTextHeightMm(f.Drawing.Standard)));
        Assert.Equal("2 HOLES\n⌀2 THRU",f.Drawing.SheetNotes[0].Text);
        var dot=Fixture.Leader(await f.Pick(f.Page(5,10)),DrawingLeaderArrowhead.Dot);
        var arrow=Fixture.Leader(await f.Pick(f.Page(10,5)),DrawingLeaderArrowhead.FilledArrow,new(130,60));
        await f.Session.ExecuteAsync(DrawingSheetNoteCommands.AddLeader(f.Sheet,note,dot));
        await f.Session.ExecuteAsync(DrawingSheetNoteCommands.AddLeader(f.Sheet,note,arrow));
        var placed=f.Drawing.SheetNotes[0];Assert.Equal(2,placed.Leaders.Length);Assert.False(placed.IsStale);Assert.Equal(f.View,placed.ViewId);

        // Drawn: both lines of text, the border, each leader from its shoulder to its end, a dot and a closed arrowhead.
        var page=DrawingPageLayout.Create(f.Drawing,1,1);
        Assert.Equal(["2 HOLES","⌀2 THRU"],page.Labels.Where(l=>l.Note==note).Select(l=>l.Text));
        Assert.Equal(4,page.Lines.Count(l=>l.Note==note&&l.Leader is null));
        var disc=Assert.Single(page.Fills,p=>p.Centre is not null);Assert.Equal(dot.Id,disc.Leader);
        Assert.Equal(f.Page(5,10).X,disc.Centre!.Value.X,6);Assert.Equal(f.Page(5,10).Y,disc.Centre!.Value.Y,6);
        var head=Assert.Single(page.Fills,p=>p.Centre is null);Assert.Equal(arrow.Id,head.Leader);
        Assert.Equal(3,head.Points.Length);Assert.Equal(f.Page(10,5).X,head.Points[0].X,6);Assert.Equal(f.Page(10,5).Y,head.Points[0].Y,6);
        // The bent leader runs shoulder, bend, end: three segments; the straight one two.
        Assert.Equal(3,page.Lines.Count(l=>l.Leader==arrow.Id));Assert.Equal(2,page.Lines.Count(l=>l.Leader==dot.Id));
        Assert.Contains(page.Lines,l=>l.Leader==arrow.Id&&l.B==new Point2d(130,60));

        // Moving the view moves the note with leaders and its bends; the note without leaders stays.
        var view=f.Drawing.Views.Single();
        await f.Session.ExecuteAsync(TechnicalDrawingCommands.EditView(f.Sheet,f.View,new(110,80),1));
        Assert.Equal(new Point2d(160,45),f.Drawing.SheetNotes[0].PositionMm);Assert.Equal(new Point2d(140,65),f.Drawing.SheetNotes[0].Leaders[1].BendMm);
        Assert.Equal(new Point2d(150,150),f.Drawing.SheetNotes[1].PositionMm);
        await f.Session.UndoAsync();Assert.Equal(new Point2d(150,40),f.Drawing.SheetNotes[0].PositionMm);

        // Edits are single undoable steps.
        await f.Session.ExecuteAsync(DrawingSheetNoteCommands.EditNote(f.Sheet,note,"2 HOLES\n⌀2 THRU ALL",5,DrawingNoteBorder.Circle));
        Assert.Equal(DrawingNoteBorder.Circle,f.Drawing.SheetNotes[0].Border);Assert.Equal(5,f.Drawing.SheetNotes[0].TextHeightMm);
        await f.Session.ExecuteAsync(DrawingSheetNoteCommands.MoveNote(f.Sheet,note,new(155,35)));
        await f.Session.ExecuteAsync(DrawingSheetNoteCommands.EditLeader(f.Sheet,note,arrow.Id,DrawingLeaderArrowhead.OpenArrow,null));
        Assert.Equal(2,DrawingPageLayout.Create(f.Drawing,1,1).Lines.Count(l=>l.Leader==arrow.Id&&l.Arrow));
        for(int i=0;i<3;i++)await f.Session.UndoAsync();
        Assert.Equal(placed.Text,f.Drawing.SheetNotes[0].Text);Assert.Equal(placed.PositionMm,f.Drawing.SheetNotes[0].PositionMm);
        Assert.Equal(DrawingLeaderArrowhead.FilledArrow,f.Drawing.SheetNotes[0].Leaders[1].Arrowhead);
        var empty1=await Assert.ThrowsAnyAsync<Exception>(()=>f.Session.ExecuteAsync(DrawingSheetNoteCommands.EditNote(f.Sheet,note," \n ",3.5,DrawingNoteBorder.None)));
        Assert.Equal("Db.SheetNoteNeedsText",Key(empty1));

        // Saved with its leaders, declared to older readers, written as 0.7.27.
        var path=files.PathFor("notes.cadoryx");await f.Session.SaveAsync(new CadDocumentStorage(),path);
        Assert.Contains(DrawingLeaderNotesCapability.Name,CadoryxArchive.Manifest(path).RequiredCapabilities);
        Assert.Equal("0.7.27",CadoryxArchive.Manifest(path).ApplicationVersion);
        using(var loaded=await new CadDocumentStorage().LoadAsync(path,f.Assets))
        {
            var back=loaded.Snapshot.DrawingSheets[f.Sheet].SheetNotes;Assert.Equal(2,back.Length);
            Assert.Equal(f.Drawing.SheetNotes[0] with{Leaders=[]},back[0] with{Leaders=[]});
            // An occurrence path compares by reference: the leaders compare with their paths written out.
            static object Plain(DrawingNoteLeader l)=>(l with{Target=l.Target with{Path=null!}},l.Target.Path.ToString());
            Assert.Equal(f.Drawing.SheetNotes[0].Leaders.Select(Plain),back[0].Leaders.Select(Plain));Assert.Equal(f.Drawing.SheetNotes[1] with{Leaders=[]},back[1] with{Leaders=[]});
        }
        // Without the declaration the notes are refused, not dropped.
        var undeclared=files.PathFor("undeclared.cadoryx");File.Copy(path,undeclared);
        CadoryxArchive.RewriteManifest(undeclared,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(DrawingLeaderNotesCapability.Name)});
        await Assert.ThrowsAsync<InvalidDataException>(()=>new CadDocumentStorage().LoadAsync(undeclared,f.Assets));

        // Every output carries the note: the PDF with its symbol as a glyph, the DXF and DWG as plain entities.
        var pdf=files.PathFor("notes.pdf");TechnicalDrawingPdf.Write(f.Session.Snapshot,pdf);
        Assert.True(DrawingAuxiliaryViewTests.PdfGlyphs(File.ReadAllBytes(pdf)).TryGetValue('⌀',out int glyph)&&glyph!=0);
        var dxf=files.PathFor("notes.dxf");TechnicalDrawingDxf.Write(f.Session.Snapshot,dxf);
        var entities=File.ReadAllLines(dxf).Select(l=>l.Trim()).ToArray();
        Assert.Equal(3,entities.Count(l=>l=="POLYLINE"));Assert.Equal(1,entities.Count(l=>l=="SOLID"));
        Assert.Contains("2 HOLES",entities);Assert.Contains(@"\U+23002 THRU",entities);Assert.Contains("BREAK ALL EDGES",entities);
        var dwg=files.PathFor("notes.dwg");TechnicalDrawingDwg.Write(f.Session.Snapshot,dwg);
        using(var reader=new DwgReader(dwg))
        {
            var read=reader.Read();
            Assert.Equal(3,read.Entities.OfType<LwPolyline>().Count());Assert.Single(read.Entities.OfType<Solid>());
            Assert.Single(read.Entities.OfType<LwPolyline>(),p=>p.IsClosed&&p.ConstantWidth>0);
            Assert.Contains(read.Entities.OfType<TextEntity>(),t=>t.Value=="⌀2 THRU");
        }

        // A hole drilled where the dot was takes its point off the face: that leader is stale, the edge's leader follows.
        var body=f.Session.Snapshot.Bodies.Values.Single();
        await f.Session.ExecuteAsync(new AddHoleCommand(body.Id,new(body.Geometry,RigidTransform3d.Translate(0,0,30),new(5,10),2),"Hole"));
        if(f.Drawing.Views.Single().StaleReason is not null)Assert.All(f.Drawing.SheetNotes[0].Leaders,l=>Assert.Equal(DrawingSheetNotes.ViewStale.Text,l.StaleReason));
        await f.Session.ExecuteAsync(TechnicalDrawingCommands.ReselectView(f.Sheet,f.View,null));
        var after=f.Drawing.SheetNotes[0];
        Assert.Equal(DrawingSheetNotes.PointLeftFace.Text,after.Leaders[0].StaleReason);
        Assert.Null(after.Leaders[1].StaleReason);Near(new(10,5,30),after.Leaders[1].PointMm);
        Assert.True(after.IsStale);f.Session.Snapshot.Validate();
        Assert.Contains(DrawingPageLayout.Create(f.Drawing,1,1).Labels,l=>l.Text=="[STALE]");
        // Stale leaders hold up every delivery until they are picked again or removed.
        var refused=Assert.ThrowsAny<Exception>(()=>TechnicalDrawingPdf.Write(f.Session.Snapshot,files.PathFor("stale.pdf")));
        Assert.Equal("IO.RefreshReselectStaleDrawingReferencesBefore",Key(refused));
        Assert.ThrowsAny<Exception>(()=>TechnicalDrawingDxf.Write(f.Session.Snapshot,files.PathFor("stale.dxf")));
        Assert.ThrowsAny<Exception>(()=>TechnicalDrawingDwg.Write(f.Session.Snapshot,files.PathFor("stale.dwg")));
        var again=Fixture.Leader(await f.Pick(f.Page(2,3)),DrawingLeaderArrowhead.FilledArrow) with{Id=dot.Id};
        await f.Session.ExecuteAsync(DrawingSheetNoteCommands.AddLeader(f.Sheet,note,again,replace:true));
        var reselected=f.Drawing.SheetNotes[0].Leaders[0];
        Assert.Null(reselected.StaleReason);Assert.Equal(DrawingLeaderArrowhead.Dot,reselected.Arrowhead);Near(new(2,3,30),reselected.PointMm);
        TechnicalDrawingPdf.Write(f.Session.Snapshot,files.PathFor("reselected.pdf"));
        await f.Session.ExecuteAsync(DrawingSheetNoteCommands.RemoveLeader(f.Sheet,note,arrow.Id));
        Assert.Single(f.Drawing.SheetNotes[0].Leaders);

        // Deleting the view takes the leaders into it away and leaves the notes.
        await f.Session.ExecuteAsync(TechnicalDrawingCommands.DeleteView(f.Sheet,f.View));
        Assert.Equal(2,f.Drawing.SheetNotes.Length);Assert.Empty(f.Drawing.SheetNotes[0].Leaders);
        await f.Session.ExecuteAsync(DrawingSheetNoteCommands.DeleteNote(f.Sheet,free));
        Assert.Single(f.Drawing.SheetNotes);
    }
}
