using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;

namespace Cadoryx.Tests.Drawings;

public sealed class DrawingAuxiliaryViewTests
{
    /// <summary>Unicode character to glyph number, from every ToUnicode map (bfchar and bfrange) in a PDF's Flate streams.</summary>
    internal static Dictionary<char,int> PdfGlyphs(byte[] pdf)
    {
        var text=System.Text.Encoding.Latin1.GetString(pdf);var glyphs=new Dictionary<char,int>();
        for(int at=text.IndexOf("stream",StringComparison.Ordinal);at>=0;at=text.IndexOf("stream",at+6,StringComparison.Ordinal))
        {
            if(at>=3&&text.AsSpan(at-3,3).SequenceEqual("end"))continue;
            int start=at+6;if(start<text.Length&&text[start]=='\r')start++;if(start<text.Length&&text[start]=='\n')start++;
            int end=text.IndexOf("endstream",start,StringComparison.Ordinal);if(end<0)break;
            string map;
            try
            {
                using var input=new System.IO.Compression.ZLibStream(new MemoryStream(pdf,start,end-start),System.IO.Compression.CompressionMode.Decompress);
                using var reader=new StreamReader(input,System.Text.Encoding.Latin1);map=reader.ReadToEnd();
            }
            catch(InvalidDataException){continue;}
            if(!map.Contains("beginbf",StringComparison.Ordinal))continue;
            static int Hex(string value)=>Convert.ToInt32(value.Trim('<','>'),16);
            foreach(var line in map.Split('\n'))
            {
                var parts=System.Text.RegularExpressions.Regex.Matches(line,"<[0-9A-Fa-f]+>").Select(m=>m.Value).ToArray();
                if(parts.Length==2)glyphs[(char)Hex(parts[1])]=Hex(parts[0]);
                else if(parts.Length==3)
                    for(int glyph=Hex(parts[0]);glyph<=Hex(parts[1]);glyph++)glyphs[(char)(Hex(parts[2])+glyph-Hex(parts[0]))]=glyph;
            }
        }
        return glyphs;
    }

    [Fact]
    public async Task AnAuxiliaryViewProjectsAlongItsOwnDirectionWithoutCutting()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Aux"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Box"));
        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var id=Guid.NewGuid();var direction=new Vector3d(1,1,0).Normalized();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,id,"Aux",DrawingViewKind.Auxiliary,new(100,100),1,sectionNormal:direction));
        var view=session.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id);
        Assert.Null(view.StaleReason);
        Assert.DoesNotContain(view.Strokes,s=>s.Kind==DrawingLineKind.SectionHatch);
        var points=view.Strokes.Where(s=>!s.Hidden).SelectMany(s=>s.Points).ToArray();
        double width=points.Max(p=>p.X)-points.Min(p=>p.X),height=points.Max(p=>p.Y)-points.Min(p=>p.Y);
        // Along (1,1,0)/√2 the 10 x 20 footprint shows (10+20)/√2 wide; the 30 mm height stays.
        Assert.Equal(30/Math.Sqrt(2),Math.Min(width,height),3);
        Assert.Equal(30,Math.Max(width,height),3);

        using var files=new TestFiles();var path=files.PathFor("aux.cadoryx");
        await session.SaveAsync(new Cadoryx.IO.CadDocumentStorage(),path);Assert.Contains("cadoryx.drawing-view-kinds.1",CadoryxArchive.Manifest(path).RequiredCapabilities);
        using(var loaded=await new Cadoryx.IO.CadDocumentStorage().LoadAsync(path,session.Assets))
        {
            var stored=loaded.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id);
            Assert.Equal(DrawingViewKind.Auxiliary,stored.Kind);Assert.Equal(direction,stored.SectionNormal);
        }

        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(
            TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"No direction",DrawingViewKind.Auxiliary,new(50,50),1)));
    }

    [Fact]
    public async Task ABrokenOutSectionCutsARoundPocketAndHatchesOnlyInsideIt()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Broken out"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        // A closed box with a hidden pocket: 40 x 40 x 20 outside, 20 x 20 x 10 hollow inside from z = 5 to 15.
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,40,20,RigidTransform3d.Identity),"Outer"));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,20,10,RigidTransform3d.Translate(10,10,5)),"Inner"));
        var outer=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Outer").Id;var inner=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Inner").Id;
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[outer,inner]));
        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var id=Guid.NewGuid();var center=new Point2d(20,20);
        // Looking down Z, cut a 8 mm circle down to z = 17, inside the 5 mm top wall.
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,id,"Broken",DrawingViewKind.BrokenOut,new(100,100),1,
            sectionNormal:Vector3d.UnitZ,sectionOffsetMm:17,detailCenter:center,detailRadius:8));
        var view=session.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id);
        Assert.Null(view.StaleReason);
        var hatch=view.Strokes.Where(s=>s.Kind==DrawingLineKind.SectionHatch).SelectMany(s=>s.Points).ToArray();
        Assert.NotEmpty(hatch);
        Assert.All(hatch,p=>Assert.True(double.Hypot(p.X-center.X,p.Y-center.Y)<=8+1e-6));
        // The edge of the pocket shows as a visible 8 mm circle.
        Assert.Contains(view.Strokes,s=>!s.Hidden&&s.Kind!=DrawingLineKind.SectionHatch&&s.Points.All(p=>Math.Abs(double.Hypot(p.X-center.X,p.Y-center.Y)-8)<1e-3));

        using var files=new TestFiles();var path=files.PathFor("broken-out.cadoryx");
        await session.SaveAsync(new Cadoryx.IO.CadDocumentStorage(),path);Assert.Contains("cadoryx.drawing-view-kinds.1",CadoryxArchive.Manifest(path).RequiredCapabilities);
        using(var loaded=await new Cadoryx.IO.CadDocumentStorage().LoadAsync(path,session.Assets))
        {
            var stored=loaded.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id);
            Assert.Equal(DrawingViewKind.BrokenOut,stored.Kind);Assert.Equal(center,stored.DetailCenter);Assert.Equal(8,stored.DetailRadius);Assert.Equal(17,stored.SectionOffsetMm);
        }
        // Down to z = 10 the plane is in the hollow: nothing there to hatch.
        var deeper=Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,deeper,"Deeper",DrawingViewKind.BrokenOut,new(200,100),1,
            sectionNormal:Vector3d.UnitZ,sectionOffsetMm:10,detailCenter:center,detailRadius:8));
        Assert.DoesNotContain(session.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==deeper).Strokes,s=>s.Kind==DrawingLineKind.SectionHatch);
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"No circle",
            DrawingViewKind.BrokenOut,new(50,50),1,sectionNormal:Vector3d.UnitZ,sectionOffsetMm:10)));
    }

    [Fact]
    public async Task AutoDimensionAddsOverallSizesAndDiametersOnce()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Auto"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Box"));
        var part=session.Snapshot.Bodies.Values.Single().PartId;
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(3,30,RigidTransform3d.Translate(40,0,0)),"Pin",part));
        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var top=Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,top,"Top",DrawingViewKind.Top,new(100,100),1));
        await session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top));
        var dimensions=session.Snapshot.DrawingSheets[sheet.Id].Dimensions;
        // Seen from above: 10 along X, 20 along Y (both faces square to the view), the pin's 6 mm diameter and its axis 40 mm from
        // the box's left face (it sits on the bottom face's line, so no second position).
        Assert.Equal(new[]{10.0,20.0,40.0},dimensions.Where(d=>d.Kind==DrawingMeasureKind.Length).Select(d=>Math.Round(d.Value,6)).Order());
        Assert.Equal(6,Assert.Single(dimensions,d=>d.Kind==DrawingMeasureKind.Diameter).Value,6);
        Assert.All(dimensions,d=>Assert.Null(d.StaleReason));
        // Running it again finds nothing new and changes nothing; one undo takes them all back.
        var before=session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top)));
        Assert.Same(before,session.Snapshot);
        await session.UndoAsync();Assert.Empty(session.Snapshot.DrawingSheets[sheet.Id].Dimensions);
    }

    [Fact]
    public async Task AutoDimensionPlacesHolesFromTheReferenceFacesAndGivesChamfersTheirAngle()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Holes"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(30,20,10,RigidTransform3d.Identity),"Plate"));
        var part=session.Snapshot.Bodies.Values.Single().PartId;var plate=session.Snapshot.Bodies.Keys.Single();
        // A 45° chamfer on the corner at (30, 20): a 10 mm cube turned 45° about Z, centred on that edge.
        var turn=Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.PI/4);var reach=turn.Rotate(new Vector3d(5,5,0));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,12,new RigidTransform3d(new(30-reach.X,20-reach.Y,-1),turn)),"Corner",part));
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[plate,session.Snapshot.Bodies.Keys.Single(id=>id!=plate)]));
        // A 4 mm hole 10 mm from the left face and 8 mm from the bottom face.
        plate=session.Snapshot.Bodies.Values.Single(b=>b.IsVisible).Id;
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(2,12,RigidTransform3d.Translate(10,8,-1)),"Drill",part));
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[plate,session.Snapshot.Bodies.Values.Single(b=>b.IsVisible&&b.Id!=plate).Id]));

        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var top=Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,top,"Top",DrawingViewKind.Top,new(100,100),1));
        await session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top));
        var dimensions=session.Snapshot.DrawingSheets[sheet.Id].Dimensions;
        Assert.Equal(new[]{8.0,10.0,20.0,30.0},dimensions.Where(d=>d.Kind==DrawingMeasureKind.Length).Select(d=>Math.Round(d.Value,6)).Order());
        Assert.Equal(4,Assert.Single(dimensions,d=>d.Kind==DrawingMeasureKind.Diameter).Value,6);
        Assert.Equal(45,Assert.Single(dimensions,d=>d.Kind==DrawingMeasureKind.Angle).Value,6);
        Assert.All(dimensions,d=>Assert.Null(d.StaleReason));
        // The drilled hole gets a callout, and the chamfer its length along the neighbouring face (half the 10 mm diagonal times √2).
        Assert.True(Assert.Single(dimensions,d=>d.Kind==DrawingMeasureKind.Diameter).Hole is {Through:true,DiameterMm:>3.999999 and <4.000001});
        Assert.True(Assert.Single(dimensions,d=>d.Kind==DrawingMeasureKind.Angle).Chamfer);
        var texts=DrawingPageLayout.Create(session.Snapshot.DrawingSheets[sheet.Id],1,1).Labels.Select(l=>l.Text).ToArray();
        Assert.Contains("⌀4 THRU (mm)",texts);Assert.Contains("7.071 x 7.071 mm, 45°",texts);
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top)));

        // Hole positions from the right and top faces instead: 20 from the right, 12 from the top.
        await session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top,DrawingHoleOrigin.HighFaces));
        var high=session.Snapshot.DrawingSheets[sheet.Id].Dimensions.Except(dimensions).ToArray();
        Assert.Equal(new[]{12.0,20.0},high.Select(d=>Math.Round(d.Value,6)).Order());
        // From the nearest faces: the left (10) and the bottom (8) are nearer than the right and top, and already there.
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top,DrawingHoleOrigin.NearestFaces)));
        // A picked face must be a main face of the view: the chamfer is not.
        var chamferFace=Assert.Single(dimensions,d=>d.Kind==DrawingMeasureKind.Angle).Second!;
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top,references:[chamferFace])));
    }

    [Fact]
    public async Task AChamferOfUnequalLegsGivesBothAndHolesCanBePlacedFromAPickedFace()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Legs"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(30,20,10,RigidTransform3d.Identity),"Plate"));
        var part=session.Snapshot.Bodies.Values.Single().PartId;var plate=session.Snapshot.Bodies.Keys.Single();
        // Cut the corner at (30, 20) along the line from (26, 20) to (30, 14): legs 4 along the top face, 6 along the right face.
        var line=new Vector3d(4,-6,0);var length=line.Length;var along=line*(1/length);
        var turn=Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.Atan2(-6,4));
        var start=new Vector3d(26,20,-1)-along*5;
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(length+10,10,12,new RigidTransform3d(start,turn)),"Corner",part));
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[plate,session.Snapshot.Bodies.Keys.Single(id=>id!=plate)]));
        plate=session.Snapshot.Bodies.Values.Single(b=>b.IsVisible).Id;
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(2,12,RigidTransform3d.Translate(10,8,-1)),"Drill",part));
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[plate,session.Snapshot.Bodies.Values.Single(b=>b.IsVisible&&b.Id!=plate).Id]));

        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var top=Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,top,"Top",DrawingViewKind.Top,new(100,100),1));
        await session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top));
        var dimensions=session.Snapshot.DrawingSheets[sheet.Id].Dimensions;
        // The angle is measured from the right face (its normal leans closest to the chamfer's): atan(4/6).
        var angle=Assert.Single(dimensions,d=>d.Kind==DrawingMeasureKind.Angle);
        Assert.Equal(Math.Atan2(4,6)*180/Math.PI,angle.Value,6);
        var texts=DrawingPageLayout.Create(session.Snapshot.DrawingSheets[sheet.Id],1,1).Labels.Select(l=>l.Text).ToArray();
        Assert.Contains("6 x 4 mm, 33.69°",texts);

        // Hole position from a picked face: the right face (the chamfer angle's first datum) gives 20 across, the other
        // direction keeps its bottom face (already dimensioned), so only the new one is added.
        // Done as the drawing window does: the "picked faces" choice with only the second pick set.
        var right=angle.First;
        var (origin,references,problem)=Cadoryx.ViewModels.DrawingHoleOriginOptions.Resolve(
            Cadoryx.ViewModels.DrawingHoleOriginOptions.All.Single(o=>o.Origin is null),null,right);
        Assert.Null(problem);Assert.Equal(right,Assert.Single(references));
        await session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top,origin,references));
        var added=Assert.Single(session.Snapshot.DrawingSheets[sheet.Id].Dimensions.Except(dimensions));
        Assert.Equal(20,added.Value,6);Assert.Equal(DrawingMeasureKind.Length,added.Kind);
        // Two picks in one direction are refused.
        var left=dimensions.Single(d=>d.Kind==DrawingMeasureKind.Length&&Math.Abs(d.Value-10)<1e-6).First;
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top,references:[right,left])));
    }

    [Fact]
    public async Task ABrokenOutSectionCanBreakAlongAPolygonOutline()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Broken out"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,40,20,RigidTransform3d.Identity),"Outer"));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,20,10,RigidTransform3d.Translate(10,10,5)),"Inner"));
        var outer=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Outer").Id;var inner=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Inner").Id;
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[outer,inner]));
        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        // A 16 x 14 rectangle, typed as it is in the drawing window, cut down to z = 17 inside the top wall.
        var outline=TechnicalDrawingView.ParseBreakOutline("14,12; 30,12; 30 26; 14,26")!.Value;
        var id=Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,id,"Broken",DrawingViewKind.BrokenOut,new(100,100),1,
            sectionNormal:Vector3d.UnitZ,sectionOffsetMm:17,breakBoundary:outline));
        var view=session.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id);
        Assert.Null(view.StaleReason);Assert.Equal(new Point2d(22,19),view.DetailCenter);
        var hatch=view.Strokes.Where(s=>s.Kind==DrawingLineKind.SectionHatch).SelectMany(s=>s.Points).ToArray();
        Assert.NotEmpty(hatch);
        Assert.All(hatch,p=>Assert.True(p.X is >=14-1e-6 and <=30+1e-6&&p.Y is >=12-1e-6 and <=26+1e-6));
        // The straight break edges show, e.g. the left side at x = 14.
        Assert.Contains(view.Strokes,s=>!s.Hidden&&s.Kind!=DrawingLineKind.SectionHatch&&s.Points.All(p=>Math.Abs(p.X-14)<1e-6)&&
            s.Points.Max(p=>p.Y)-s.Points.Min(p=>p.Y)>13.9);

        using var files=new TestFiles();var path=files.PathFor("broken-out-polygon.cadoryx");
        await session.SaveAsync(new Cadoryx.IO.CadDocumentStorage(),path);
        using(var loaded=await new Cadoryx.IO.CadDocumentStorage().LoadAsync(path,session.Assets))
            Assert.True(outline.SequenceEqual(loaded.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id).BreakBoundary));
        // The break can be changed afterwards, back to an 8 mm circle: the view is projected again with a round pocket.
        await session.ExecuteAsync(TechnicalDrawingCommands.EditBreakOutline(sheet.Id,id,null,new(20,20),8));
        var round=session.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id);
        Assert.Null(round.StaleReason);Assert.Empty(round.BreakBoundary);Assert.Equal(8,round.DetailRadius);
        Assert.Contains(round.Strokes,s=>!s.Hidden&&s.Kind!=DrawingLineKind.SectionHatch&&s.Points.All(p=>Math.Abs(double.Hypot(p.X-20,p.Y-20)-8)<1e-3));
        var unchanged=session.Snapshot;
        await session.ExecuteAsync(TechnicalDrawingCommands.EditBreakOutline(sheet.Id,id,null,new(20,20),8));Assert.Same(unchanged,session.Snapshot);
        // Blank text is the circle; a crossing or malformed outline is refused.
        Assert.Null(TechnicalDrawingView.ParseBreakOutline("  "));
        Assert.Throws<CadValidationException>(()=>TechnicalDrawingView.ParseBreakOutline("0,0; 10,10; 10,0; 0,10"));
        Assert.Throws<CadValidationException>(()=>TechnicalDrawingView.ParseBreakOutline("0,0; 10"));
        // A corner lying on another edge, or an edge running back over its neighbour, touches itself.
        Assert.Throws<CadValidationException>(()=>TechnicalDrawingView.ParseBreakOutline("0,0; 10,0; 10,10; 5,0"));
        Assert.Throws<CadValidationException>(()=>TechnicalDrawingView.ParseBreakOutline("0,0; 10,0; 5,0; 5,5"));
        Assert.NotNull(TechnicalDrawingView.ParseBreakOutline("0,0; 10,0; 10,10; 5,4; 0,10"));
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Top",
            DrawingViewKind.Top,new(50,50),1,breakBoundary:outline)));
    }

    [Fact]
    public async Task AutoDimensionStillSizesAPartTurnedOnThePage()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Turned"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,5,new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.PI/6))),"Turned"));
        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var top=Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,top,"Top",DrawingViewKind.Top,new(100,100),1));
        await session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top));
        var dimensions=session.Snapshot.DrawingSheets[sheet.Id].Dimensions;
        // Both sizes of the turned box, and no angles: its sides are pairs of parallel faces, not chamfers.
        Assert.Equal(new[]{10.0,20.0},dimensions.Where(d=>d.Kind==DrawingMeasureKind.Length).Select(d=>Math.Round(d.Value,6)).Order());
        Assert.DoesNotContain(dimensions,d=>d.Kind==DrawingMeasureKind.Angle);
    }

    [Fact]
    public async Task AutoDimensionWritesACounterboredHoleAsOneCallout()
    {
        var kernel=new OcctGeometryKernel();
        var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Counterbore"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(12,10,15,RigidTransform3d.Identity),"Block"));
        var body=session.Snapshot.Bodies.Values.Single();
        await session.ExecuteAsync(new Cadoryx.Commands.Features.AddHoleCommand(body.Id,new(body.Geometry,RigidTransform3d.Translate(0,0,15),new(5,6),
            2,false,6,HoleHead.Counterbore,4,2),"Hole"));
        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var top=Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,top,"Top",DrawingViewKind.Top,new(100,100),1));
        await session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top));
        var dimensions=session.Snapshot.DrawingSheets[sheet.Id].Dimensions;
        // One callout for the hole; its counterbore wall gets no diameter of its own.
        var callout=Assert.Single(dimensions,d=>d.Kind==DrawingMeasureKind.Diameter);
        Assert.Equal(2,callout.Value,6);
        Assert.Equal(HoleHead.Counterbore,callout.Hole!.Head);
        var text=Assert.Single(DrawingPageLayout.Create(session.Snapshot.DrawingSheets[sheet.Id],1,1).Labels.Select(l=>l.Text),t=>t.StartsWith("⌀2 ↧"));
        // ISO 129-1 symbols: counterbore ⌴ and depth ↧.
        Assert.Contains(", ⌴ ⌀4 ↧2 (mm)",text);
        // A callout must belong to the same wall and size as its diameter.
        Assert.Throws<CadValidationException>(()=>(callout with{Hole=callout.Hole with{DiameterMm=3}}).Validate(session.Snapshot.Id));
        // Reselecting the wall (as the window does, without the callout) keeps the callout, proved again.
        await session.ExecuteAsync(TechnicalDrawingCommands.ReselectDimension(sheet.Id,callout with{Hole=null}));
        callout=Assert.Single(session.Snapshot.DrawingSheets[sheet.Id].Dimensions,d=>d.Kind==DrawingMeasureKind.Diameter);
        Assert.Equal(HoleHead.Counterbore,callout.Hole?.Head);
        // In the exported PDF the symbols are real glyphs of the embedded symbol font: its ToUnicode map gives each one a glyph
        // other than 0 (.notdef, an empty box).
        using(var pdfFiles=new TestFiles())
        {
            // The countersink symbol is carried in the title of the exported copy (this hole is counterbored).
            var named=session.Snapshot with{DrawingSheets=session.Snapshot.DrawingSheets.SetItem(sheet.Id,
                session.Snapshot.DrawingSheets[sheet.Id] with{Title="A ⌵"})};
            var pdf=pdfFiles.PathFor("callout.pdf");Cadoryx.IO.Drawings.TechnicalDrawingPdf.Write(named,pdf);
            var glyphs=PdfGlyphs(File.ReadAllBytes(pdf));
            foreach(char symbol in "⌴⌵↧⌀")Assert.True(glyphs.TryGetValue(symbol,out int glyph)&&glyph!=0,$"No glyph for U+{(int)symbol:X4}");
        }
        // Saved and read back with its callout, declared to older readers.
        using var files=new TestFiles();var path=files.PathFor("callout.cadoryx");var storage=new Cadoryx.IO.CadDocumentStorage(holeResolver:kernel);
        await session.SaveAsync(storage,path);
        Assert.Contains("cadoryx.dimension-callouts.1",CadoryxArchive.Manifest(path).RequiredCapabilities);
        using var reopened=await storage.LoadAsync(path,assets);
        var stored=Assert.Single(reopened.Snapshot.DrawingSheets[sheet.Id].Dimensions,d=>d.Kind==DrawingMeasureKind.Diameter);
        Assert.True(stored.Hole!.SameProof(callout.Hole!));
        Assert.Contains(reopened.Snapshot.DrawingSheets[sheet.Id].Dimensions,d=>d.Kind==DrawingMeasureKind.Length);
        Assert.Equal("0.7.13",CadoryxArchive.Manifest(path).ApplicationVersion);
        // The declaration is required on load, even under an older application version: callouts never existed undeclared.
        foreach(var version in new[]{"0.7.13","0.7.12"})
        {
            var undeclared=files.PathFor($"undeclared-{version}.cadoryx");File.Copy(path,undeclared);
            CadoryxArchive.RewriteManifest(undeclared,m=>m with{ApplicationVersion=version,
                RequiredCapabilities=m.RequiredCapabilities.Remove("cadoryx.dimension-callouts.1")});
            await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(undeclared,assets));
        }
        // A declaration with nothing behind it is refused too.
        var extra=files.PathFor("extra.cadoryx");File.Copy(path,extra);
        CadoryxArchive.RewriteManifest(extra,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Add("cadoryx.body-features.1")});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(extra,assets));
    }

    [Fact]
    public async Task ABreakOutlineCanBeClickedOnTheDrawnView()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Outline"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,40,20,RigidTransform3d.Identity),"Block"));
        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var id=Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,id,"Broken",DrawingViewKind.BrokenOut,new(100,100),2,
            sectionNormal:Vector3d.UnitZ,sectionOffsetMm:10,detailCenter:new(20,20),detailRadius:6));
        var view=session.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id);
        // Page and view coordinates map both ways.
        var page=DrawingPageLayout.ViewToPage(view,new(14,12))!.Value;
        Assert.Equal(14,DrawingPageLayout.PageToView(view,page)!.Value.X,9);Assert.Equal(12,DrawingPageLayout.PageToView(view,page)!.Value.Y,9);
        // Click four corners (one twice), then the first corner again: the outline closes.
        var sketch=new DrawingBreakOutlineSketch(view.Id);
        var shown=session.Snapshot.DrawingSheets[sheet.Id];
        Point2d[] corners=[new(14,12),new(30,12),new(30,26),new(14,26)];
        foreach(var corner in corners)Assert.False(sketch.Click(shown,DrawingPageLayout.ViewToPage(view,corner)!.Value));
        Assert.False(sketch.Click(shown,DrawingPageLayout.ViewToPage(view,corners[^1])!.Value));
        Assert.Equal(4,sketch.Corners.Count);
        Assert.True(sketch.Click(shown,DrawingPageLayout.ViewToPage(view,new(14.2,12.1))!.Value));
        Assert.Equal(5,sketch.PagePoints(shown).Count);
        Assert.Equal("14,12; 30,12; 30,26; 14,26",sketch.Text);
        // The clicked outline is the one the view breaks along.
        await session.ExecuteAsync(TechnicalDrawingCommands.EditBreakOutline(sheet.Id,id,TechnicalDrawingView.ParseBreakOutline(sketch.Text),new(20,20),6));
        Assert.True(session.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id).BreakBoundary.SequenceEqual(corners));
    }
}
