using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.AI.Contracts;
using Cadoryx.CommandLine;
using Cadoryx.Commands;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Sketches;

/// <summary>Corners of one loop connected differently, and how region offsets take part in a solve.</summary>
public sealed class SketchCornerJoinTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private const double RoundLoss=1-Math.PI/4,BevelLoss=.5;
    private static Point2d P(CadSketch s,SketchEntityId id)=>s.Points.Single(p=>p.Id==id).Position;

    /// <summary>A 40 × 30 rectangle of lines, drawn either way round, whose top side is a Bezier when asked.</summary>
    private static (SketchDraft Draft,SketchEntityId[] Corners,SketchEntityId[] Sides) Box(bool clockwise,bool curvedTop,DefinitionId? part=null)
    {
        var d=new SketchDraft(CadSketch.Create(part??DefinitionId.New(),"Corners",RigidTransform3d.Identity),Kernel);
        var at=new[]{new Point2d(0,0),new(40,0),new(40,30),new(0,30)};if(clockwise)at=[at[0],at[3],at[2],at[1]];
        var corners=at.Select(p=>{d.AddPoint(p);return d.Value.Points[^1].Id;}).ToArray();var sides=new SketchEntityId[4];
        for(int i=0;i<4;i++)
        {
            var a=at[i];var b=at[(i+1)%4];
            if(curvedTop&&a.Y==30&&b.Y==30)
            {d.AddBezier(a,new(20,36),b,corners[i],null,corners[(i+1)%4]);sides[i]=d.Value.Beziers[^1].Id;}
            else{d.AddLine(a,b,corners[i],corners[(i+1)%4]);sides[i]=d.Value.Lines[^1].Id;}
        }
        return(d,corners,sides);
    }
    private static double Area(CadSketch s,SketchRegionReference r)
    {
        var profile=!r.MixedCurveIds.IsDefaultOrEmpty?SketchProfileBuilder.Mixed(s,r.MixedCurveIds):SketchProfileBuilder.Polygon(s,r.PolygonLineIds);
        var points=profile.BoundaryCurves.IsEmpty?profile.Points.ToArray():[];
        if(points.Length==0)
        {
            // Lines and quarter arcs: the polygon of the ends plus each arc's segment.
            double extra=0;points=profile.BoundaryCurves.Select(c=>c.Start).ToArray();double sign=Math.Sign(Shoelace(points));
            foreach(var c in profile.BoundaryCurves)if(c.Middle is {} m)
            {var g=SketchArcGeometry.Through(c.Start,m,c.End);extra+=g.Radius*g.Radius*(g.SweepAngle-Math.Sin(g.SweepAngle))/2;}
            return Math.Abs(Shoelace(points)+extra);
        }
        return Math.Abs(Shoelace(points));
        static double Shoelace(Point2d[] p)=>Enumerable.Range(0,p.Length).Sum(i=>p[i].X*p[(i+1)%p.Length].Y-p[(i+1)%p.Length].X*p[i].Y)/2;
    }

    [Theory][InlineData(false,2)][InlineData(true,2)][InlineData(false,-2)][InlineData(true,-2)]
    public void EachCornerOfALineLoopTakesItsOwnConnection(bool clockwise,double distance)
    {
        var (d,corners,sides)=Box(clockwise,false);
        var offset=d.OffsetLoop(sides[2],distance,SketchOffsetJoin.Miter,new Dictionary<SketchEntityId,SketchOffsetJoin>{[corners[0]]=SketchOffsetJoin.Round,[corners[2]]=SketchOffsetJoin.Bevel});
        // Towards the inside no corner opens, so every connection is the same trimmed corner.
        double expected=(40+2*distance)*(30+2*distance)-(distance>0?distance*distance*(RoundLoss+BevelLoss):0);
        Assert.Equal(expected,Area(d.Value,offset.Reference),9);
        if(distance<0)return;
        var arc=Assert.Single(d.Value.Arcs);var g=SketchArcGeometry.Through(P(d.Value,arc.Start),P(d.Value,arc.Middle),P(d.Value,arc.End));
        // The round is at the corner that was named.
        Assert.InRange(double.Hypot(g.Center.X-P(d.Value,corners[0]).X,g.Center.Y-P(d.Value,corners[0]).Y),0,1e-9);Assert.Equal(2,g.Radius,9);
        var bevel=d.Value.Lines.Skip(4).Single(l=>Math.Abs(P(d.Value,l.Start).X-P(d.Value,l.End).X)>1e-9&&Math.Abs(P(d.Value,l.Start).Y-P(d.Value,l.End).Y)>1e-9);
        var middle=new Point2d((P(d.Value,bevel.Start).X+P(d.Value,bevel.End).X)/2,(P(d.Value,bevel.Start).Y+P(d.Value,bevel.End).Y)/2);
        Assert.Equal(P(d.Value,corners[2]).X+1,middle.X,9);Assert.Equal(P(d.Value,corners[2]).Y+1,middle.Y,9);
        d.Undo();Assert.Empty(d.Value.Arcs);
    }

    [Fact]
    public void RegionsTakeTheCornersOfEachOfTheirBoundaries()
    {
        var (d,corners,sides)=Box(false,false);
        // A square hole: growing the material shrinks it, and shrinking the material opens its corners.
        var hole=new[]{new Point2d(10,10),new(20,10),new(20,20),new(10,20)};var holePoints=hole.Select(p=>{d.AddPoint(p);return d.Value.Points[^1].Id;}).ToArray();
        for(int i=0;i<4;i++)d.AddLine(hole[i],hole[(i+1)%4],holePoints[i],holePoints[(i+1)%4]);
        var joins=new Dictionary<SketchEntityId,SketchOffsetJoin>{[corners[1]]=SketchOffsetJoin.Round,[holePoints[3]]=SketchOffsetJoin.Bevel};
        var grown=d.OffsetRegions([sides[0],d.Value.Lines[^1].Id],1,SketchOffsetJoin.Miter,joins);
        Assert.Equal(42*32-RoundLoss,Area(d.Value,grown.Boundaries[0].Created),9);Assert.Equal(64,Area(d.Value,grown.Boundaries[1].Created),9);
        d.Undo();
        var shrunk=d.OffsetRegions([sides[0],d.Value.Lines[^1].Id],-1,SketchOffsetJoin.Miter,joins);
        Assert.Equal(38*28,Area(d.Value,shrunk.Boundaries[0].Created),9);Assert.Equal(144-BevelLoss,Area(d.Value,shrunk.Boundaries[1].Created),9);
    }

    [Fact]
    public void APointThatIsNoCornerIsRefused()
    {
        var (d,corners,sides)=Box(false,false);d.AddPoint(new(5,5));var loose=d.Value.Points[^1].Id;d.AddCircle(new(100,0),4);
        var wrong=new Dictionary<SketchEntityId,SketchOffsetJoin>{[loose]=SketchOffsetJoin.Round};var before=d.Value;
        foreach(var act in new Action[]{()=>d.OffsetLoop(sides[0],1,SketchOffsetJoin.Miter,wrong),()=>d.OffsetRegions([sides[0]],1,SketchOffsetJoin.Miter,wrong),()=>d.OffsetLoop(d.Value.Circles[0].Id,1,SketchOffsetJoin.Miter,wrong),
            ()=>d.OffsetExpressionRegions([sides[0]],1,SketchRegionAuthorJoin.Miter,Kernel,new Dictionary<SketchEntityId,SketchRegionAuthorJoin>{[loose]=SketchRegionAuthorJoin.Round})})
            Assert.Equal("OffsetCornerMissing",Assert.Throws<CadValidationException>(act).Data[SketchCurveFailure.ResourceKey]);
        Assert.Same(before,d.Value);Assert.NotEmpty(corners);
    }

    private static (SketchDraft Draft,Guid Group,SketchEntityId[] Corners) Curved(bool clockwise,double distance,DefinitionId? part=null,params (int Corner,SketchRegionAuthorJoin Join)[] joins)
    {
        var (d,corners,sides)=Box(clockwise,true,part);
        var group=d.OffsetExpressionRegions([sides[0]],distance,SketchRegionAuthorJoin.Miter,Kernel,joins.ToDictionary(j=>corners[j.Corner],j=>j.Join));
        return(d,group,corners);
    }
    private static double Filled(CadSketch s,Guid group)
    {
        var g=s.RegionOffsets.Single(x=>x.Id==group);
        return Kernel.OffsetExpressionRegions(g.Sources.Select(l=>l.Select(v=>new ExactExpressionRegionSource(v.Entity,v.Geometry,v.Reversed){CornerJoin=(ExactExpressionRegionJoin?)v.CornerJoin}).ToImmutableArray()).ToImmutableArray(),
            g.Distance,(ExactExpressionRegionJoin)g.Join).FilledArea;
    }

    [Theory][InlineData(false)][InlineData(true)]
    public void ExactRegionsKeepEveryCornersConnection(bool clockwise)
    {
        // The two lower corners are right angles; which of them corner 0 and the other is, depends on the direction.
        var plain=Curved(clockwise,1.5);double all=Filled(plain.Draft.Value,plain.Group);
        int right=clockwise?3:1;
        foreach(var (corner,join,loss) in new[]{(0,SketchRegionAuthorJoin.Round,RoundLoss),(0,SketchRegionAuthorJoin.Bevel,BevelLoss),(right,SketchRegionAuthorJoin.Round,RoundLoss),(right,SketchRegionAuthorJoin.Bevel,BevelLoss)})
        {
            var (d,group,corners)=Curved(clockwise,1.5,null,(corner,join));var s=d.Value;
            Assert.Equal(all-loss*2.25,Filled(s,group),6);
            var bridge=Assert.Single(s.RegionOffsets[0].Loops[0].Outputs,o=>o.Role!=SketchRegionAuthorRole.Parallel);
            Assert.Equal(join==SketchRegionAuthorJoin.Round?SketchRegionAuthorRole.RoundBridge:SketchRegionAuthorRole.BevelBridge,bridge.Role);
            // It bridges the named corner: both its ends are the distance away from it.
            foreach(var id in new[]{bridge.Endpoints.Start,bridge.Endpoints.End})Assert.Equal(1.5,double.Hypot(P(s,id).X-P(s,corners[corner]).X,P(s,id).Y-P(s,corners[corner]).Y),7);
            Assert.Equal(1,s.RegionOffsets[0].Sources[0].Count(v=>v.CornerJoin is not null));
            Kernel.ConfirmExpressionRegions(s);
            // Claiming another connection than the stored outputs have is found out by the replay.
            var g=s.RegionOffsets[0];var loop=g.Sources[0];int slot=Enumerable.Range(0,loop.Length).Single(i=>loop[i].CornerJoin is not null);
            var forged=s with{RegionOffsets=[g with{Sources=[loop.SetItem(slot,loop[slot] with{CornerJoin=null})]}]};
            Assert.ThrowsAny<Exception>(()=>Kernel.ConfirmExpressionRegions(forged));
        }
        var mixed=Curved(clockwise,1.5,null,(0,SketchRegionAuthorJoin.Round),(right,SketchRegionAuthorJoin.Bevel));
        Assert.Equal(all-(RoundLoss+BevelLoss)*2.25,Filled(mixed.Draft.Value,mixed.Group),6);
    }

    [Fact]
    public async Task CornersSurviveEditsSolvingParametersStorageAndUndo()
    {
        using var files=new TestFiles();var(initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var solver=new ManagedSketchConstraintSolver(Kernel,Kernel);
        await using var session=new CadDocumentSession(initial,assets,Kernel,new InlineSessionDispatcher());
        var (d,group,corners)=Curved(false,1.5,part,(0,SketchRegionAuthorJoin.Round),(1,SketchRegionAuthorJoin.Bevel));
        // A distance edit and a moved corner keep the connections.
        d.ChangeRegionDistance(group,2);double at2=Filled(d.Value,group);var plain=Curved(false,2);Assert.Equal(Filled(plain.Draft.Value,plain.Group)-(RoundLoss+BevelLoss)*4,at2,6);
        Assert.Equal(new SketchRegionAuthorJoin?[]{SketchRegionAuthorJoin.Bevel,null,null,SketchRegionAuthorJoin.Round},d.Value.RegionOffsets[0].Sources[0].Select(v=>v.CornerJoin));
        d.Change(s=>s with{Constraints=[..corners.Select((c,i)=>(SketchConstraint)new FixPointConstraint(SketchConstraintId.New(),c,i is 1 or 2?new(P(s,c).X+6,P(s,c).Y):P(s,c)))]});
        await session.ExecuteAsync(new UpsertSketchCommand(d.Value,solver));var sketch=session.Snapshot.Sketches[d.Value.Id];
        Assert.Equal(d.Value.RegionOffsets[0].Sources[0].Select(v=>v.CornerJoin),sketch.RegionOffsets[0].Sources[0].Select(v=>v.CornerJoin));
        var round=sketch.RegionOffsets[0].Loops[0].Outputs.Single(o=>o.Role==SketchRegionAuthorRole.RoundBridge);var bevel=sketch.RegionOffsets[0].Loops[0].Outputs.Single(o=>o.Role==SketchRegionAuthorRole.BevelBridge);
        Assert.Equal(2,double.Hypot(P(sketch,round.Endpoints.Start).X,P(sketch,round.Endpoints.Start).Y),6);Assert.Equal(46,P(sketch,bevel.Endpoints.Start).X,6);

        var path=files.PathFor("corners.cadoryx");var storage=new CadDocumentStorage(datumResolver:Kernel);await session.SaveAsync(storage,path);var manifest=CadoryxArchive.Manifest(path);
        Assert.Equal("0.7.15",manifest.ApplicationVersion);Assert.Contains("cadoryx.region-corner-joins.1",manifest.RequiredCapabilities);Assert.Contains(manifest.Sections,x=>x.Kind=="sketch-region-corners"&&x.Required);
        using(var loaded=await storage.LoadAsync(path,assets))
        {
            var actual=loaded.Snapshot.Sketches[sketch.Id];Assert.True(SketchRegionAuthorModel.SameTable(sketch,actual));Kernel.ConfirmExpressionRegions(actual);
        }
        // Without its declaration or its section the file is refused; one without corners has neither.
        var bad=files.PathFor("bad.cadoryx");File.Copy(path,bad);CadoryxArchive.RewriteManifest(bad,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove("cadoryx.region-corner-joins.1")});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(bad,assets));
        var slot=files.PathFor("slot.cadoryx");File.Copy(path,slot);
        CadoryxArchive.RewriteSection(slot,"sketch-region-corners",bytes=>System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(bytes).Replace("lot\": 0","lot\": 9").Replace("lot\":0","lot\":9")));
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(slot,assets));
        var simple=files.PathFor("simple.cadoryx");await storage.SaveAsync(initial,assets,simple);Assert.DoesNotContain(CadoryxArchive.Manifest(simple).Sections,x=>x.Kind=="sketch-region-corners");

        var before=session.Snapshot;var target=SketchRegionParameterTargets.All(before).Single();var parameter=new CadParameter(Guid.NewGuid(),"d",ParameterDimension.Length,"1 mm");
        await session.ExecuteAsync(new SetParametersCommand(new([parameter],[new(Guid.NewGuid(),parameter.Id,target)])));
        Assert.Equal(1,session.Snapshot.Sketches[sketch.Id].RegionOffsets[0].Distance);Assert.Equal(2,session.Snapshot.Sketches[sketch.Id].RegionOffsets[0].Sources[0].Count(v=>v.CornerJoin is not null));
        await session.UndoAsync();Assert.Same(before,session.Snapshot);
    }

    [Theory][InlineData(false)][InlineData(true)]
    public async Task TheEditorSetsShowsAndClearsCorners(bool curved)
    {
        var(initial,part)=TestDocuments.SinglePart();await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,Kernel,new CadMessageLog());
        try
        {
            var (d,corners,sides)=Box(false,curved,part);
            await using var editor=new SketchEditorViewModel(document,Kernel,new ManagedSketchConstraintSolver(Kernel,Kernel),d.Value,true);
            editor.SetCornerJoinCommand.Execute(null);Assert.False(editor.HasCornerJoins);Assert.NotEqual("",editor.Status);
            editor.Select(corners[0]);editor.Select(corners[1],true);editor.OffsetJoin=SketchOffsetJoin.Bevel;editor.SetCornerJoinCommand.Execute(null);Assert.Equal(2,editor.CornerJoins.Count);
            // Setting it again replaces it.
            editor.Select(corners[0]);editor.OffsetJoin=SketchOffsetJoin.Round;editor.SetCornerJoinCommand.Execute(null);
            Assert.Equal([SketchOffsetJoin.Round,SketchOffsetJoin.Bevel],editor.CornerJoins.Select(c=>c.Join));Assert.All(editor.CornerJoins,c=>Assert.NotEqual("",c.Label));
            editor.OffsetJoin=SketchOffsetJoin.Miter;editor.OffsetDistance=1;editor.Tool="OffsetLoop";editor.EditCurve(sides[0],new(5,0));
            Assert.False(editor.HasCornerJoins,editor.Status);
            if(curved)
            {
                Assert.Equal([SketchRegionAuthorRole.BevelBridge,SketchRegionAuthorRole.RoundBridge],editor.Sketch.RegionOffsets[0].Loops[0].Outputs.Select(o=>o.Role).Where(r=>r!=SketchRegionAuthorRole.Parallel).Order().Reverse());
                editor.UndoCommand.Execute(null);
            }
            else{Assert.Single(editor.Sketch.Arcs);Assert.Equal(4+6-1,editor.Sketch.Lines.Length);editor.UndoCommand.Execute(null);}
            // Regions too; and a corner that is undone or removed goes away.
            editor.Select(corners[3]);editor.OffsetJoin=SketchOffsetJoin.Bevel;editor.SetCornerJoinCommand.Execute(null);
            editor.Select(sides[0]);editor.OffsetJoin=SketchOffsetJoin.Miter;editor.Tool="OffsetRegions";editor.ApplyRegionOffsetCommand.Execute(null);Assert.False(editor.HasCornerJoins,editor.Status);
            editor.UndoCommand.Execute(null);editor.Select(corners[2]);editor.SetCornerJoinCommand.Execute(null);editor.DeleteEntitiesCommand.Execute(null);Assert.False(editor.HasCornerJoins);
            editor.UndoCommand.Execute(null);editor.Select(corners[2]);editor.SetCornerJoinCommand.Execute(null);editor.ClearCornerJoinsCommand.Execute(null);Assert.False(editor.HasCornerJoins);
        }
        finally{document.Detach();}
    }

    [Theory][InlineData(false,false)][InlineData(true,false)][InlineData(false,true)][InlineData(true,true)]
    public async Task TheAgentAndTheCommandLineOffsetAnyExactLoop(bool curved,bool commandLine)
    {
        var(initial,part)=TestDocuments.SinglePart();await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        var (d,corners,sides)=Box(false,curved,part);await session.ExecuteAsync(new UpsertSketchCommand(d.Value,new ManagedSketchConstraintSolver()));
        var document=new CadDocumentViewModel(session,Kernel,new CadMessageLog());
        try
        {
            async Task<JsonElement?> Call(object cornersArgument)
            {
                var args=new Dictionary<string,object>{["action"]="offset_sketch_loop",["sketchId"]=d.Value.Id.ToString(),["revision"]=session.Snapshot.Sketches[d.Value.Id].Revision.ToString("D"),
                    ["seeds"]=new[]{sides[0].ToString()},["distanceMm"]=1.5,["join"]="Miter",["corners"]=cornersArgument};
                string text;
                if(commandLine)
                {
                    var result=await new CadCommandLineService().ExecuteAsync("SKETCH_OFFSET "+JsonSerializer.Serialize(args),new CadCommandContext(document));if(!result.Success)return null;text=result.Message;
                }
                else
                {
                    args["documentId"]=session.Snapshot.Id.ToString();args["stateId"]=session.Snapshot.StateId.ToString();
                    text=await new CadAgentToolset(new CadCommandLineService(),document).ExecuteAsync(new AiToolCall(Guid.NewGuid().ToString("N"),"cad_edit",JsonSerializer.Serialize(args)),default);
                }
                using var json=JsonDocument.Parse(text);return json.RootElement.GetProperty("success").GetBoolean()?json.RootElement.Clone():null;
            }
            var before=session.Snapshot;
            foreach(object bad in new object[]{"Round",new[]{new{point="x",join="Round"}},new[]{new{point=corners[0].ToString(),join="Wavy"}},new[]{new{point=sides[0].ToString(),join="Round"}},
                new[]{new{point=corners[0].ToString(),join="Round"},new{point=corners[0].ToString(),join="Bevel"}}})
            {Assert.Null(await Call(bad));Assert.Same(before,session.Snapshot);}
            var done=await Call(new[]{new{point=corners[0].ToString(),join="Round"}});Assert.NotNull(done);var s=session.Snapshot.Sketches[d.Value.Id];
            Assert.Equal(curved,done.Value.GetProperty("associated").GetBoolean());Assert.Single(done.Value.GetProperty("boundaries").EnumerateArray());
            if(curved)
            {
                var group=s.RegionOffsets.Single(g=>g.Id==done.Value.GetProperty("regionGroupId").GetGuid());Assert.Equal(1.5,group.Distance);
                Assert.Single(group.Loops[0].Outputs,o=>o.Role==SketchRegionAuthorRole.RoundBridge);Assert.Equal(SketchRegionAuthorJoin.Round,group.Sources[0].Single(v=>v.CornerJoin is not null).CornerJoin);
                // The result follows its sources, as one made in the editor does.
                var draft=new SketchDraft(s,Kernel);draft.MovePoint(corners[1],new(44,0));draft.MovePoint(corners[2],new(44,30));Assert.NotEqual(Filled(s,group.Id),Filled(draft.Value,group.Id));
            }
            else{Assert.Empty(s.RegionOffsets);Assert.Single(s.Arcs);}
            await session.UndoAsync();Assert.Same(before,session.Snapshot);
        }
        finally{document.Detach();}
    }

    [Fact]
    public async Task TheSolveSaysHowRegionOffsetsTookPartInIt()
    {
        var solver=new ManagedSketchConstraintSolver(Kernel,Kernel);
        async Task<SketchRegionRoute> Route(CadSketch s){var report=await solver.SolveAsync(s);Assert.True(report.Succeeded,report.Diagnostic);return report.RegionRoute;}
        Assert.Equal(SketchRegionRoute.None,await Route(Box(false,false).Draft.Value));
        Assert.Equal(SketchRegionRoute.NativeCorners,await Route(Curved(false,1).Draft.Value));
        var natural=SketchRegionNaturalChartTests.Capsule(false,.1);Assert.Equal(SketchRegionRoute.Natural,await Route(natural));
        // An unrelated native offset beside the natural one.
        var beside=new SketchDraft(natural,Kernel);beside.AddLine(new(30,10),new(38,10));var first=beside.Value.Lines[^1];beside.AddLine(new(38,10),new(38,14),first.End);beside.AddLine(new(38,14),new(30,10),beside.Value.Lines[^1].End,first.Start);
        beside.OffsetExpressionRegions([first.Id],.1,SketchRegionAuthorJoin.Round,Kernel);Assert.Equal(SketchRegionRoute.Mixed,await Route(beside.Value));
        // An offset of the natural offset is natural too, however often, and moves with the first sources.
        var nested=new SketchDraft(natural,Kernel);
        for(int i=0;i<3;i++)nested.OffsetExpressionRegions([nested.Value.RegionOffsets[^1].Loops[0].Outputs[0].Curve],.05,SketchRegionAuthorJoin.Miter,Kernel);
        Assert.Equal(SketchRegionRoute.Natural,await Route(nested.Value));
        var sources=nested.Value.Lines.SelectMany(l=>new[]{l.Start,l.End}).Concat(nested.Value.Arcs.SelectMany(a=>new[]{a.Start,a.Middle,a.End})).ToHashSet();
        var grown=nested.Value with{Constraints=nested.Value.Constraints.AddRange(sources.Select(id=>(SketchConstraint)new FixPointConstraint(SketchConstraintId.New(),id,new(2+1.15*P(nested.Value,id).X,-1+1.15*P(nested.Value,id).Y))))};
        var report=await solver.SolveAsync(grown);Assert.True(report.Succeeded,report.Diagnostic);Assert.Equal(0,report.DegreesOfFreedom);
        Kernel.ConfirmExpressionRegions(report.Solution!);SketchAssociativeEndpoints.RequireSolved(report.Solution!);
        for(int i=0;i<4;i++)
        {
            // Each straight side stays exactly its distances away from the source line.
            var line=nested.Value.Lines[0];var side=report.Solution!.RegionOffsets[i].Loops[0].Outputs.Select(o=>o.Curve).Select(c=>report.Solution.ExpressionCurves.Single(e=>e.Id==c).Geometry)
                .OrderBy(g=>Math.Abs(Away(g.At(.5)))).First();
            double Away(Point2d q){var a=P(report.Solution!,line.Start);var b=P(report.Solution!,line.End);return((b.X-a.X)*(q.Y-a.Y)-(b.Y-a.Y)*(q.X-a.X))/double.Hypot(b.X-a.X,b.Y-a.Y);}
            Assert.Equal(.1+.05*i,Math.Abs(Away(side.At(.5))),6);
        }
        // A loop with real corners made of one of its curves and drawn lines is native, and cannot be proved beside it.
        var on=new SketchDraft(natural,Kernel);var output=natural.RegionOffsets[0].Loops[0].Outputs[0];var from=output.Endpoints.Start;var to=output.Endpoints.End;
        var a0=P(natural,from);var b0=P(natural,to);Point2d Out(Point2d q,double k)=>new(q.X+k*(b0.Y-a0.Y)/double.Hypot(b0.X-a0.X,b0.Y-a0.Y),q.Y-k*(b0.X-a0.X)/double.Hypot(b0.X-a0.X,b0.Y-a0.Y));
        var frozenOthers=on.Value with{ExpressionCurves=on.Value.ExpressionCurves.Select(e=>e.Id==output.Curve?e:e with{IsConstruction=true}).ToImmutableArray()};
        on=new SketchDraft(frozenOthers,Kernel);on.AddLine(b0,Out(b0,4),to);var up=on.Value.Lines[^1];on.AddLine(Out(b0,4),Out(a0,4),up.End);var across=on.Value.Lines[^1];on.AddLine(Out(a0,4),a0,across.End,from);
        on.OffsetExpressionRegions([up.Id],.05,SketchRegionAuthorJoin.Miter,Kernel);
        var shared=await solver.SolveAsync(on.Value);Assert.Equal(SketchRegionRoute.NativeSharedGeometry,shared.RegionRoute);
        // The editor says so; a frozen one takes no part.
        var(initial,part)=TestDocuments.SinglePart();await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,Kernel,new CadMessageLog());
        try
        {
            await using var editor=new SketchEditorViewModel(document,Kernel,solver,on.Value with{PartId=part},true);
            for(int i=0;i<300&&!editor.HasDiagnostics;i++)await Task.Delay(20);
            Assert.Contains("made from a curve of another",editor.DiagnosticText);
        }
        finally{document.Detach();}
        on.FreezeRegion(on.Value.RegionOffsets[1].Id,"test");Assert.Equal(SketchRegionRoute.Natural,await Route(on.Value));
    }
}
