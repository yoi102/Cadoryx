using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor.Cam;
using Cadoryx.Kernel.Abstractions;
using Xunit;
using static Cadoryx.Tests.Cam.CamOffsetTests;

namespace Cadoryx.Tests.Cam;

/// <summary>Moves, depth passes, coverage and the exported program, without a geometry kernel.</summary>
public sealed class CamPathTests
{
    private static readonly DocumentId Doc=DocumentId.New();
    private static readonly CamHeights Heights=new(20,12,10,-10,10,0);
    internal static CamTool Mill(double d=10,int number=1)=>new(Guid.NewGuid(),"Mill",number,CamToolKind.EndMill,d,30,180,8000,600,200);
    internal static CamTool Drill(double d=6,int number=2)=>new(Guid.NewGuid(),"Drill",number,CamToolKind.Drill,d,60,118,2000,150,120);
    private static CamFaceReference Face(int index=1)=>new(new ExactTopologySelection(Doc,FeatureId.New(),GeometryRevisionId.New(),new(new string('a',64)),new string('b',64),index,HistoryShapeKind.Face,"data-only"));
    internal static CamOperation Operation(CamOperationKind kind,CamTool tool)=>new(Guid.NewGuid(),"Op",kind,tool.Id,[Face()],new(CamHeightKind.StockTop),new(CamHeightKind.Geometry));

    [Fact]
    public void AnIslandStandsOnlyAtThePassesBelowItsTop()
    {
        // Island tops become passes of their own; heights outside the operation or already a pass are not repeated.
        Assert.Equal([7.5,6,5,2.5,0],CamPathBuilder.Levels(10,0,2.5,[6,5,10,0,-1,6]).ToArray());
        Assert.Throws<CadValidationException>(()=>CamPathBuilder.Levels(10,0,2.5,[double.NaN]));
        var tool=Mill();var op=Operation(CamOperationKind.Pocket,tool) with{StepDown=10,StepOver=5,Entry=CamEntry.Plunge};
        List<ImmutableArray<ImmutableArray<CamSegment>>> Offsets(ImmutableArray<CamSegment>[] region)
        {
            var offsets=new List<ImmutableArray<ImmutableArray<CamSegment>>>();
            for(int k=0;;k++){var o=CamOffset.Inward(region,tool.Radius+k*op.StepOver);if(o.IsEmpty)break;offsets.Add(o);}
            return offsets;
        }
        // A 60 x 60 pocket with a 10 x 10 island in the middle up to Z4: cut over it at Z4 (flush), around it at Z0.
        var open=Offsets([Rectangle(0,0,60,60)]);var around=Offsets([Rectangle(0,0,60,60),CamOffset.Reversed(Rectangle(25,25,10,10))]);
        var path=new CamPathBuilder(op,Heights).Pocket([(4,open),(0,around)]).Finish().Build();
        // The tool (radius 5) reaches over the island.
        static bool Over(CamMove m)=>m.Kind==CamMoveKind.Cut&&Enumerable.Range(0,11).Select(k=>m.Plan.At(k/10.0)).Any(p=>Math.Sqrt(Math.Pow(Math.Max(Math.Max(25-p.X,p.X-35),0),2)+Math.Pow(Math.Max(Math.Max(25-p.Y,p.Y-35),0),2))<5-1e-6);
        Assert.Equal([4d,0],path.Moves.Where(m=>m.Kind==CamMoveKind.Cut).Select(m=>m.To.Z).Distinct());
        Assert.Contains(path.Moves,m=>Over(m)&&m.To.Z==4);Assert.True(!path.Moves.Any(m=>Over(m)&&m.To.Z==0),string.Join("; ",path.Moves.Where(m=>Over(m)&&m.To.Z==0).Select(m=>$"{m.From} {m.To} {m.Center} {m.Sweep}")));
        CamPathChecks.Rapids(path,10);
        // The cut over the island is checked at its own height, not hidden under the lower pass.
        Assert.Contains(CamPathChecks.Cuts(path),c=>c.Z==4);
        // Passes go down, stay within the operation and have loops.
        Assert.Throws<CadValidationException>(()=>new CamPathBuilder(op,Heights).Pocket([(0,around),(4,open)]));
        Assert.Throws<CadValidationException>(()=>new CamPathBuilder(op,Heights).Pocket([(10,open)]));
        Assert.Throws<CadValidationException>(()=>new CamPathBuilder(op,Heights).Pocket([(4,new List<ImmutableArray<ImmutableArray<CamSegment>>>())]));
    }

    [Fact]
    public void ContourLengthAndPassesAreAnalytic()
    {
        var tool=Mill();var op=Operation(CamOperationKind.Contour,tool) with{StepDown=4,Entry=CamEntry.Plunge};
        var loops=CamOffset.Inward([CamOffset.Reversed(Rectangle(0,0,40,30))],tool.Radius);
        var path=new CamPathBuilder(op,Heights).Contour(loops).Finish().Build();
        double around=140+Math.Tau*5;
        // Passes at 6, 2 and 0; plunges 2 (retract to top) + 10.
        Assert.Equal([6d,2,0],path.Moves.Where(m=>m.Kind==CamMoveKind.Cut).Select(m=>m.To.Z).Distinct());
        Assert.Equal(3*around,path.Moves.Where(m=>m.Kind==CamMoveKind.Cut).Sum(m=>m.Length),8);
        Assert.Equal(12,path.Moves.Where(m=>m.Kind==CamMoveKind.Plunge).Sum(m=>m.Length),9);
        // Rapids: 20 to 12 down, 0 to 12 and 12 to 20 up.
        Assert.Equal(28,path.RapidLength,9);
        Assert.Equal(60*(3*around/600+12d/200+28d/5000),path.Seconds(tool,5000),6);
        // Climb: the part is on the right, so an outside contour runs clockwise; conventional runs the other way.
        Assert.True(CamGeometry.Area(path.Moves.Where(m=>m.Kind==CamMoveKind.Cut&&m.To.Z==0).Select(m=>m.Plan))<0);
        var other=new CamPathBuilder(op with{Climb=false},Heights).Contour(loops).Finish().Build();
        Assert.True(CamGeometry.Area(other.Moves.Where(m=>m.Kind==CamMoveKind.Cut&&m.To.Z==0).Select(m=>m.Plan))>0);
        CamPathChecks.Rapids(path,10);
    }

    [Theory][InlineData(3)][InlineData(30)]
    public void ARampFollowsTheLoopAtItsAngle(double angle)
    {
        var tool=Mill();var op=Operation(CamOperationKind.Contour,tool) with{StepDown=5,Entry=CamEntry.Ramp,RampAngleDegrees=angle};
        var loops=CamOffset.Inward([Slot(30,9)],tool.Radius);double around=60+Math.Tau*4;
        var path=new CamPathBuilder(op,Heights).Contour(loops).Finish().Build();
        var ramps=path.Moves.Where(m=>m.Kind==CamMoveKind.Plunge&&!m.IsVertical).ToArray();
        Assert.All(ramps,m=>Assert.Equal(Math.Tan(angle*Math.PI/180),(m.From.Z-m.To.Z)/m.Plan.Length,9));
        Assert.Equal(10/Math.Tan(angle*Math.PI/180),ramps.Sum(m=>m.Plan.Length),8);
        Assert.Equal(2*around,path.Moves.Where(m=>m.Kind==CamMoveKind.Cut).Sum(m=>m.Length),8);
        Assert.Equal(0,path.Moves.Min(m=>m.To.Z),12);
        // The ramp and the upper pass lie over the lowest pass: only that one has to be checked.
        var cut=Assert.Single(CamPathChecks.Cuts(path));Assert.Equal(0,cut.Z,12);Assert.Equal(around,CamOffset.Length(cut.Path),7);
        Assert.Throws<CadValidationException>(()=>new CamPathBuilder(op with{RampAngleDegrees=.1},Heights).Contour(CamOffset.Inward([Circle(0,0,5.05)],5)));
    }

    private static CamPath Pocket(ImmutableArray<CamSegment>[] region,CamOperation op,double distance)
    {
        var offsets=new List<ImmutableArray<ImmutableArray<CamSegment>>>();
        for(int k=0;;k++){var o=CamOffset.Inward(region,distance+k*op.StepOver);if(o.IsEmpty)break;offsets.Add(o);}
        return new CamPathBuilder(op,Heights).Pocket(offsets).Finish().Build();
    }

    [Theory][InlineData(0,5.0)][InlineData(1,5.0)][InlineData(2,4.0)][InlineData(3,5.0)]
    public void APocketIsCoveredExceptWhereTheToolCannotReach(int shape,double stepOver)
    {
        ImmutableArray<CamSegment>[] region=shape switch
        {
            0=>[Rectangle(0,0,57,43)],1=>[Rectangle(0,0,60,50),Circle(33,24,9,false)],
            2=>[Polygon((0,0),(20,0),(20,16),(40,16),(40,0),(60,0),(60,30),(40,30),(40,24),(20,24),(20,30),(0,30))],
            _=>[Polygon((0,0),(70,0),(35,60))]
        };
        var tool=Mill();var op=Operation(CamOperationKind.Pocket,tool) with{StepOver=stepOver,StepDown=20,Entry=CamEntry.Plunge};
        var path=Pocket(region,op,tool.Radius);var cuts=path.Moves.Where(m=>m.Kind==CamMoveKind.Cut).Select(m=>m.Plan).ToArray();
        // Swept discs on a fine grid: inside the region everything within reach is covered, and nothing outside the region is touched.
        var first=CamOffset.Inward(region,tool.Radius);double covered=0,reachable=0,cell=.1;
        var all=region.SelectMany(l=>l).Select(CamGeometry.Bounds).ToArray();
        for(double x=all.Min(b=>b.MinX)-6+cell/2;x<all.Max(b=>b.MaxX)+6;x+=cell)
            for(double y=all.Min(b=>b.MinY)-6+cell/2;y<all.Max(b=>b.MaxY)+6;y+=cell)
            {
                var p=new Point2d(x,y);
                double swept=cuts.Min(s=>CamGeometry.Project(s,p).Distance);
                if(swept<=tool.Radius)covered+=cell*cell;
                if(swept<tool.Radius-1e-9){Assert.True(Inside(region,p),$"outside at {x} {y}");}
                // Reachable: in the offset region or within the radius of its boundary.
                if(Inside(first,p)||first.SelectMany(l=>l).Min(s=>CamGeometry.Project(s,p).Distance)<=tool.Radius-1e-9)
                {reachable+=cell*cell;Assert.True(swept<=tool.Radius+1e-9,$"uncut at {x} {y}: {swept}");}
            }
        double left=CamOffset.Area(region)-covered;
        double exact=CamService.Unreached(region,first,tool.Radius,default)!.Value;
        Assert.InRange(left,exact-6,exact+6);
        if(shape==0)Assert.Equal((4-Math.PI)*25,exact,6);
        // An equilateral-ish corner leaves r²(cot(a/2) - (pi-a)/2).
        if(shape==3)
        {
            double a=Math.Atan2(60,35),c=Math.PI-2*a;double Corner(double angle)=>25*(1/Math.Tan(angle/2)-(Math.PI-angle)/2);
            Assert.Equal(2*Corner(a)+Corner(c),exact,1e-4);
        }
        CamPathChecks.Rapids(path,10);Assert.NotEmpty(CamPathChecks.Cuts(path));
    }
    private static bool Inside(IEnumerable<ImmutableArray<CamSegment>> loops,Point2d p)
    {
        double turn=0;
        foreach(var s in loops.SelectMany(l=>l))
        {
            int n=s.IsArc?96:1;
            for(int i=0;i<n;i++)
            {
                var a=s.At((double)i/n);var b=s.At((i+1d)/n);
                turn+=Math.Atan2((a.X-p.X)*(b.Y-p.Y)-(a.Y-p.Y)*(b.X-p.X),(a.X-p.X)*(b.X-p.X)+(a.Y-p.Y)*(b.Y-p.Y));
            }
        }
        return turn>Math.PI;
    }

    [Fact]
    public void PecksReturnOnlyIntoTheDrilledColumn()
    {
        var tool=Drill();var op=Operation(CamOperationKind.Drill,tool) with{StepDown=4};
        var path=new CamPathBuilder(op,Heights).Drill([new(new(5,5),0,-1.8),new(new(15,5),0,-1.8)],10).Finish().Build();
        // Pecks counted from the retract height 12, as G83 counts them from R: at 8, 4, 0 and -1.8; each starts half a millimetre above the last depth.
        Assert.Equal([8d,4,0,-1.8],path.Moves.Where(m=>m.Kind==CamMoveKind.Plunge).Take(4).Select(m=>m.To.Z));
        Assert.Equal([12d,8.5,4.5,0.5],path.Moves.Where(m=>m.Kind==CamMoveKind.Plunge).Take(4).Select(m=>m.From.Z));
        CamPathChecks.Rapids(path,10);
        // The same rapid without the drilled column, a sideways rapid in the stock, and a torn path are refused.
        var down=new CamMove(CamMoveKind.Rapid,new(0,0,12),new(0,0,5));
        Assert.Throws<CadValidationException>(()=>CamPathChecks.Rapids(new([down]),10));
        Assert.Throws<CadValidationException>(()=>CamPathChecks.Rapids(new([new(CamMoveKind.Plunge,new(0,0,12),new(0,0,5)),new(CamMoveKind.Rapid,new(0,0,5),new(3,0,12))]),10));
        Assert.Throws<CadValidationException>(()=>CamPathChecks.Rapids(new([new(CamMoveKind.Cut,new(0,0,5),new(3,0,5)),new(CamMoveKind.Cut,new(4,0,5),new(5,0,5))]),10));
        CamPathChecks.Rapids(new([new(CamMoveKind.Plunge,new(0,0,12),new(0,0,5)),new(CamMoveKind.Rapid,new(0,0,5),new(0,0,12))]),10);
    }

    [Fact]
    public void TheProgramReadsBackAsThePath()
    {
        var mill=Mill();var drill=Drill();var region=new[]{Rectangle(-3.33333,0,57.123456,43.7),Circle(20,20,8.1,false)};
        var pocket=Operation(CamOperationKind.Pocket,mill) with{StepOver=3.7,StepDown=3.3,RampAngleDegrees=4,Name="Tasche (größe) %1"};
        var contour=Operation(CamOperationKind.Contour,mill) with{StepDown=6,Entry=CamEntry.Plunge};
        var holes=Operation(CamOperationKind.Drill,drill) with{StepDown=3};
        var setup=new CamSetup(Guid.NewGuid(),"Setup",BodyId.New(),RigidTransform3d.Identity,new(1,1,1,0),10,2,[pocket,contour,holes]);
        CamProgramStep[] steps=
        [
            new(pocket,mill,Pocket(region,pocket,mill.Radius)),
            new(contour,mill,new CamPathBuilder(contour,Heights).Contour(CamOffset.Inward([Circle(1.23456789,2,30,false)],mill.Radius)).Finish().Build()),
            new(holes,drill,new CamPathBuilder(holes,Heights).Drill([new(new(1d/3,2d/3),1,-1)],10).Finish().Build())
        ];
        var text=CamGCode.Write("模型",setup,10,steps);
        Assert.Equal(text,CamGCode.Write("模型",setup,10,steps));Assert.All(text,c=>Assert.True(c is '\r' or '\n' or (>=' ' and <='~')));
        var read=CamGCodeReader.Read(text);
        Assert.Equal([1,2],read.ToolChanges);
        Assert.Contains(read.Comments,c=>c.StartsWith("NOT VERIFIED: MACHINE LIMITS, FIXTURES",StringComparison.Ordinal));Assert.Contains(read.Comments,c=>c.Contains("REAL CONTROL OR MACHINE"));
        Assert.Contains("G90 G17 G21",text);
        for(int i=0;i<steps.Length;i++)
        {
            var written=steps[i].Path.Moves;int count=0;var position=Round(written[0].From);
            foreach(var m in written.SelectMany(CamGCode.Pieces))if(Round(m.To)!=position){count++;position=Round(m.To);}
            int from=read.Starts[i],to=i+1<steps.Length?read.Starts[i+1]:read.Motions.Count,extra=to-from-count;
            // Two positioning lines stand before an operation; after a tool change they are not motions between known points.
            Assert.Equal(i==1?2:0,extra);Assert.All(read.Motions.GetRange(from,extra),m=>Assert.Equal(0,m.Code));
            Assert.InRange(CamGCodeReader.Compare(read.Motions.GetRange(from+extra,count),written,steps[i].Tool.Feed,steps[i].Tool.PlungeFeed),0,1.6e-4);
        }
        Assert.Throws<CadValidationException>(()=>CamGCode.Write("x",setup,10,[]));
        static Vector3d Round(Vector3d p)=>new(Math.Round(p.X,4,MidpointRounding.AwayFromZero),Math.Round(p.Y,4,MidpointRounding.AwayFromZero),Math.Round(p.Z,4,MidpointRounding.AwayFromZero));
    }

    /// <summary>The heights of <see cref="TwoToolProgram"/>: safe 15, retract 5 above the stock top 0, holes down to -12.</summary>
    private static readonly CamHeights PlateHeights=new(15,5,0,-20,0,-12);
    /// <summary>
    /// Whole-number positions and a two-tool program (a pocket with a mill, then two pecked holes with a drill, as the path builder drills
    /// them), as the dialect checks use them.
    /// </summary>
    private static (CamSetup Setup,CamProgramStep[] Steps) TwoToolProgram()
    {
        var mill=Mill(10,1) with{SpindleRpm=8000.4};var drill=Drill(6,2);
        var pocket=Operation(CamOperationKind.Pocket,mill);var holes=Operation(CamOperationKind.Drill,drill) with{StepDown=2};
        var setup=new CamSetup(Guid.NewGuid(),"Setup",BodyId.New(),RigidTransform3d.Identity,new(1,1,1,0),15,5,[pocket,holes]);
        CamPath Pocket()=>new([
            new(CamMoveKind.Rapid,new(0,0,15),new(10,20,15)),new(CamMoveKind.Plunge,new(10,20,15),new(10,20,-2)),
            new(CamMoveKind.Cut,new(10,20,-2),new(30,20,-2)),new(CamMoveKind.Rapid,new(30,20,-2),new(30,20,15))]);
        var drilled=new CamPathBuilder(holes,PlateHeights).Drill([new(new(40,20),0,-12),new(new(55,20),0,-12)],0).Finish().Build();
        return (setup,[new(pocket,mill,Pocket()),new(holes,drill,drilled)]);
    }

    [Theory]
    [InlineData(CamPostProcessor.Fanuc)]
    [InlineData(CamPostProcessor.Haas)]
    public void FanucAndHaasWordsCarryADecimalPoint(CamPostProcessor post)
    {
        // Z5 is 0.005 mm on these controls while parameter 3401#0 is 0: every dimension and feed word needs its decimal point.
        var (setup,steps)=TwoToolProgram();
        var text=CamGCode.Write("Plate",setup,0,steps,post);
        Assert.True(CamGCode.NeedsDecimalPoint(post));
        var code=text.Split("\r\n").Where(l=>l.Length>0&&l[0]!='(').ToArray();
        var words=code.SelectMany(l=>System.Text.RegularExpressions.Regex.Matches(l,@"(?<=^| )([XYZIJRQF])(-?[0-9.]+)(?= |$)")).ToArray();
        Assert.NotEmpty(words);
        Assert.All(words,w=>Assert.Matches(@"^-?\d+\.\d*$",w.Groups[2].Value));
        Assert.Contains("G0 Z15.0",code);Assert.Contains("G0 X10.0 Y20.0",code);
        // Back to R between the holes (G99), where the path travels; the next hole repeats the cycle.
        Assert.Contains("G99 G83 X40.0 Y20.0 Z-12.0 R5.0 Q2.0 F120.0",code);Assert.Contains("X55.0 Y20.0",code);
        // Spindle speeds are whole numbers (a decimal point in S is refused).
        Assert.Contains("S8000 M3",code);Assert.Contains("S2000 M3",code);
        Assert.Contains("T2 M6",code);
    }

    /// <summary>
    /// The program number is the setup's (Fanuc O and four digits, Haas NGC O and five), and Z goes home before every tool change and at the end:
    /// Fanuc through the current position in incremental mode and back to absolute, Haas in machine coordinates. The length offset is cancelled
    /// only there, at home.
    /// </summary>
    [Theory]
    [InlineData(CamPostProcessor.Fanuc,"O0042",new[]{"G91 G28 Z0.","G90"})]
    [InlineData(CamPostProcessor.Haas,"O00042",new[]{"G53 G0 Z0."})]
    public void FanucAndHaasCarryTheProgramNumberAndGoHomeBeforeEveryToolChange(CamPostProcessor post,string number,string[] home)
    {
        var (setup,steps)=TwoToolProgram();setup=setup with{ProgramNumber=42};
        var lines=CamGCode.Write("Plate",setup,0,steps,post).Split("\r\n");
        Assert.Equal(["%",number],lines[..2]);
        int first=Array.IndexOf(lines,"T1 M6"),second=Array.IndexOf(lines,"T2 M6"),end=Array.IndexOf(lines,"M30");
        Assert.Equal(home,lines[(first-home.Length)..first]);
        Assert.Equal(["M5",..home,"G49"],lines[(second-home.Length-2)..second]);
        Assert.Equal(["M5",..home,"G49"],lines[(end-home.Length-2)..end]);
        Assert.Equal(2,lines.Count(l=>l=="G49"));
        var read=CamGCodeReader.Read(string.Join("\r\n",lines));
        Assert.Equal(42,read.ProgramNumber);Assert.Equal([true,true],read.ToolChangesFromHome);Assert.Equal(3,read.HomeReturns);
        // The number of the first program is written as 1; the generic and the other dialects carry none and do not go home.
        Assert.Equal(post==CamPostProcessor.Fanuc?"O0001":"O00001",CamGCode.Write("Plate",setup with{ProgramNumber=null},0,steps,post).Split("\r\n")[1]);
        var generic=CamGCodeReader.Read(CamGCode.Write("Plate",setup,0,steps,CamPostProcessor.GenericIso));
        Assert.Null(generic.ProgramNumber);Assert.Equal(0,generic.HomeReturns);Assert.False(generic.ToolChangesFromHome[1]);
        Assert.Throws<CadValidationException>(()=>CamGCode.Write("Plate",setup with{ProgramNumber=10_000},0,steps,post));
    }

    /// <summary>
    /// A drilling cycle moves the tool as the path does, so the program drills what the backplot shows: read back with the cycles expanded as a
    /// control runs them (G83 pecks counted from R, back to R between holes with G99), every move is the path's. A path the cycle cannot make is
    /// written move by move and still reads back as the path.
    /// </summary>
    [Theory]
    [InlineData(CamPostProcessor.Fanuc)]
    [InlineData(CamPostProcessor.Haas)]
    [InlineData(CamPostProcessor.LinuxCnc)]
    public void DrillingCyclesDrillAsThePathShows(CamPostProcessor post)
    {
        var (setup,steps)=TwoToolProgram();
        var single=steps[1] with{Operation=steps[1].Operation with{StepDown=0},Path=new CamPathBuilder(steps[1].Operation with{StepDown=0},PlateHeights).Drill([new(new(40,20),0,-12)],0).Finish().Build()};
        // A path that pecks otherwise than G83 would (here once, from the hole top): the cycle would drill other depths, so it is not used.
        var odd=steps[1] with{Path=new([
            new(CamMoveKind.Rapid,new(40,20,15),new(40,20,5)),new(CamMoveKind.Plunge,new(40,20,5),new(40,20,-12)),new(CamMoveKind.Rapid,new(40,20,-12),new(40,20,15))])};
        foreach(var (drilling,cycle,blocks) in new[]{(steps[1],"G83",2),(single,"G81",1),(odd,"",0)})
        {
            var text=CamGCode.Write("Plate",setup,0,[steps[0],drilling],post);
            var read=CamGCodeReader.Read(text);
            Assert.Equal(cycle!="",text.Contains("G99 G8",StringComparison.Ordinal));
            if(cycle!="")Assert.Contains("G99 "+cycle,text,StringComparison.Ordinal);
            Assert.DoesNotContain("G98",text,StringComparison.Ordinal);
            Assert.Equal(blocks,read.CycleBlocks);
            int start=read.Starts[1];
            Assert.InRange(CamGCodeReader.Compare(read.Motions.GetRange(start,read.Motions.Count-start),drilling.Path.Moves,drilling.Tool.Feed,drilling.Tool.PlungeFeed),0,1e-6);
        }
        if(post==CamPostProcessor.LinuxCnc)Assert.Contains("G99 G83 X40 Y20 Z-12 R5 Q2 F120",CamGCode.Write("Plate",setup,0,steps,post).Split("\r\n"));
    }

    [Fact]
    public void GrblPausesForEachChangeOfTool()
    {
        var (setup,steps)=TwoToolProgram();
        var lines=CamGCode.Write("Plate",setup,0,steps,CamPostProcessor.Grbl).Split("\r\n");
        Assert.DoesNotContain(lines,l=>l.Contains("M6")||l.Contains("G43"));
        // The first tool is loaded before the start; the second one stops the spindle, lifts, and waits for the operator.
        Assert.Single(lines,l=>l=="M0");
        int pause=Array.IndexOf(lines,"M0");
        Assert.Equal("M5",lines[pause-3]);Assert.Equal("G0 Z15",lines[pause-2]);
        Assert.StartsWith("(TOOL CHANGE: LOAD T2 Drill D6",lines[pause-1]);
        Assert.Equal("S2000 M3",lines[pause+1]);
        Assert.True(Array.FindIndex(lines,l=>l.StartsWith("G1 ",StringComparison.Ordinal))<pause,"The first operation cuts before the pause.");
        Assert.True(Array.FindLastIndex(lines,l=>l.StartsWith("G1 ",StringComparison.Ordinal))>pause,"The second operation cuts after it.");
        // The other dialects keep their own forms.
        Assert.False(CamGCode.NeedsDecimalPoint(CamPostProcessor.Grbl));Assert.False(CamGCode.NeedsDecimalPoint(CamPostProcessor.LinuxCnc));
        Assert.Contains("G0 Z15",CamGCode.Write("Plate",setup,0,steps,CamPostProcessor.GenericIso).Split("\r\n"));
    }

    [Fact]
    public void DataIsValidated()
    {
        var mill=Mill();var drill=Drill();var op=Operation(CamOperationKind.Contour,mill);
        var setup=new CamSetup(Guid.NewGuid(),"Setup",BodyId.New(),RigidTransform3d.Identity,new(1,1,1,0),10,2,[op]);
        new CamBook([mill,drill],[setup]).Validate(Doc);
        void Bad(CamBook book)=>Assert.Throws<CadValidationException>(()=>book.Validate(Doc));
        Bad(new([mill with{Diameter=double.NaN}],[setup]));Bad(new([mill with{TipAngleDegrees=118}],[setup]));Bad(new([mill,drill with{TipAngleDegrees=20}],[setup]));Bad(new([mill,drill with{Number=1}],[setup]));
        Bad(new([drill],[setup]));Bad(new([mill],[setup with{Operations=[op with{Kind=CamOperationKind.Drill}]}]));
        Bad(new([mill],[setup with{SafeHeight=1}]));Bad(new([mill],[setup with{RetractHeight=double.PositiveInfinity}]));Bad(new([mill],[setup with{Stock=new(-1,0,0,0)}]));
        Bad(new([mill],[setup with{Operations=[op with{StepDown=0}]}]));Bad(new([mill],[setup with{Operations=[op with{RampAngleDegrees=double.NaN}]}]));Bad(new([mill],[setup with{Operations=[op with{Faces=[]}]}]));
        Bad(new([mill],[setup with{Operations=[op with{ChordTolerance=0}]}]));Bad(new([mill],[setup with{Operations=[op with{Top=new(CamHeightKind.Face)}]}]));Bad(new([mill],[setup with{Operations=[op,op]}]));
        Bad(new([mill],[setup with{Operations=[op with{Faces=[Face() with{Face=Face().Face with{DocumentId=DocumentId.New()}}]}]}]));
        // The control and the program number of the setup (2026-12-14).
        new CamBook([mill],[setup with{PostProcessor=CamPostProcessor.Haas,ProgramNumber=9999}]).Validate(Doc);
        Bad(new([mill],[setup with{ProgramNumber=0}]));Bad(new([mill],[setup with{ProgramNumber=10_000}]));Bad(new([mill],[setup with{PostProcessor=(CamPostProcessor)9}]));
        Assert.NotEqual(setup,setup with{PostProcessor=CamPostProcessor.Fanuc});Assert.NotEqual(setup,setup with{ProgramNumber=2});Assert.Equal(1,setup.Program);
        Assert.Throws<CadValidationException>(()=>CamPathBuilder.Levels(0,0,1));Assert.Throws<CadValidationException>(()=>CamPathBuilder.Levels(1,double.NaN,1));
        Assert.Equal([7.5,5,2.5,0],CamPathBuilder.Levels(10,0,2.5).ToArray());Assert.Equal([1d],CamPathBuilder.Levels(2,1,5).ToArray());
        Assert.Equal(3/Math.Tan(59*Math.PI/180),drill.TipLength,12);
    }
}
