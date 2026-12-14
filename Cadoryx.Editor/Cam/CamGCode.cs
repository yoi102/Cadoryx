using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.Editor.Cam;

/// <summary>One verified operation in a program.</summary>
public sealed record CamProgramStep(CamOperation Operation,CamTool Tool,CamPath Path);

/// <summary>
/// Post-processor for ISO, GRBL, Fanuc, Haas, and LinuxCNC controls (<see cref="CamPostProcessor"/>, kept with the setup): millimetres, absolute
/// positions, XY plane, arcs with incremental centres (I J), four decimals, a full turn as two half turns. The same input gives the same bytes.
/// The header says what is not verified.
/// Fanuc and Haas read a value without a decimal point in the least input increment (Z5 is 0.005 mm while parameter 3401#0 is 0, the usual
/// setting), so their dimension and feed words always carry one (Z5.0) and their spindle speed is a whole number. Their programs carry the
/// setup's program number (Fanuc O and four digits, Haas NGC O and five), and Z goes home before every tool change: Fanuc with
/// G91 G28 Z0. and back to G90, Haas in machine coordinates with G53 G0 Z0. GRBL has no tool changer (it refuses M6): a change of tool stops the
/// spindle, goes to the next operation's start height and pauses with M0 for the operator.
/// </summary>
public static class CamGCode
{
    public const int Decimals=4;
    private static double Round(double v){v=Math.Round(v,Decimals,MidpointRounding.AwayFromZero);return v==0?0:v;}
    private static string N(double v)=>Round(v).ToString("0.####",CultureInfo.InvariantCulture);
    /// <summary>A value that always has a decimal point, for controls that read a whole number in their least increment.</summary>
    private static string Decimal(double v)=>Round(v).ToString("0.0###",CultureInfo.InvariantCulture);
    /// <summary>Whether the control reads dimension words without a decimal point in its least input increment.</summary>
    public static bool NeedsDecimalPoint(CamPostProcessor post)=>post is CamPostProcessor.Fanuc or CamPostProcessor.Haas;
    private static string Comment(string text)
    {
        var plain=new string([..text.Select(c=>c is >=' ' and <='~' and not ('(' or ')' or '%')?c:'_')]);
        return "("+(plain.Length>100?plain[..100]:plain)+")";
    }

    public static string Write(string documentName,CamSetup setup,double stockTop,IReadOnlyList<CamProgramStep> steps,CamPostProcessor post=CamPostProcessor.GenericIso)
    {
        if(steps.Count==0)throw CadMessage.Failure("Commands.GeneratedOperationExport","There is no generated operation to export.");
        var text=new StringBuilder();
        void Line(string s)=>text.Append(s).Append("\r\n");
        bool isGrbl=post==CamPostProcessor.Grbl;
        bool usesCannedDrill=post is CamPostProcessor.Fanuc or CamPostProcessor.Haas or CamPostProcessor.LinuxCnc;
        Func<double,string> V=NeedsDecimalPoint(post)?Decimal:N;
        string Spindle(double rpm)=>NeedsDecimalPoint(post)?Math.Round(rpm,MidpointRounding.AwayFromZero).ToString("0",CultureInfo.InvariantCulture):N(rpm);
        if(!isGrbl)Line("%");
        if(!(setup.Program is >=1 and <=CamSetup.MaxProgramNumber))throw CadMessage.Failure("CamProgramNumberRange","The program number must be between 1 and 9999.");
        if(post==CamPostProcessor.Fanuc)Line("O"+setup.Program.ToString("D4",CultureInfo.InvariantCulture));
        else if(post==CamPostProcessor.Haas)Line("O"+setup.Program.ToString("D5",CultureInfo.InvariantCulture));
        Line(Comment("CADORYX "+documentName+" - "+setup.Name));
        string dialectLabel=post switch
        {
            CamPostProcessor.Grbl=>"GRBL 1.1 POST, MM, 2.5 AXIS, TOOL TIP POSITIONS, G54 = SETUP FRAME",
            CamPostProcessor.Fanuc=>"FANUC 0I/31I POST, MM, 2.5 AXIS, TOOL TIP POSITIONS, G54 = SETUP FRAME",
            CamPostProcessor.Haas=>"HAAS NGC POST, MM, 2.5 AXIS, TOOL TIP POSITIONS, G54 = SETUP FRAME",
            CamPostProcessor.LinuxCnc=>"LINUXCNC POST, MM, 2.5 AXIS, TOOL TIP POSITIONS, G54 = SETUP FRAME",
            _=>"GENERIC ISO POST, MM, 2.5 AXIS, TOOL TIP POSITIONS, G54 = SETUP FRAME"
        };
        Line(Comment(dialectLabel));
        Line(Comment("CHECKED: TOOL AGAINST THE FINISHED PART; RAPIDS ABOVE THE STOCK TOP Z"+N(stockTop)));
        Line(Comment("NOT VERIFIED: MACHINE LIMITS, FIXTURES, CLAMPS, TOOL HOLDERS, TOOL LENGTHS"));
        Line(Comment("NOT VERIFIED: CUTTING DATA, THIS PROGRAM ON ANY REAL CONTROL OR MACHINE"));
        foreach(var tool in steps.Select(s=>s.Tool).DistinctBy(t=>t.Id).OrderBy(t=>t.Number))
            Line(Comment($"T{tool.Number} {tool.Name} D{N(tool.Diameter)}{(tool.Kind==CamToolKind.Drill?" DRILL TIP "+N(tool.TipAngleDegrees):" FLAT END MILL")}"));
        Line(post switch
        {
            CamPostProcessor.Grbl=>"G90 G17 G21 G94",
            CamPostProcessor.LinuxCnc=>"G90 G17 G21 G40 G49 G64 P0.01 G80 G94",
            _=>"G90 G17 G21 G40 G49 G80 G94"
        });
        Line("G54");
        CamTool? current=null;
        foreach(var step in steps)
        {
            var moves=step.Path.Moves;var first=moves[0].From;
            Line(Comment($"OPERATION {step.Operation.Name}"));
            if(current!=step.Tool)
            {
                if(current is not null)Line("M5");
                // Z goes home before the changer moves; the length offset is cancelled there, where cancelling it moves nothing towards the part.
                // The first change homes too: where Z is when the program starts is not known.
                if(post==CamPostProcessor.Fanuc){Line("G91 G28 Z0.");Line("G90");}
                else if(post==CamPostProcessor.Haas)Line("G53 G0 Z0.");
                if(current is not null&&!isGrbl)Line("G49");
                if(!isGrbl)Line($"T{step.Tool.Number} M6");
                else if(current is not null)
                {
                    // GRBL cannot change tools: lift with the spindle stopped, then wait for the operator to load the tool and set its length.
                    Line($"G0 Z{V(first.Z)}");
                    Line(Comment($"TOOL CHANGE: LOAD T{step.Tool.Number} {step.Tool.Name} D{N(step.Tool.Diameter)}, SET Z ZERO, THEN RESUME"));
                    Line("M0");
                }
                Line($"S{Spindle(step.Tool.SpindleRpm)} M3");
                // The length offset moves to the safe height before anything moves sideways.
                if(!isGrbl)Line($"G0 G43 H{step.Tool.Number} Z{V(first.Z)}");
                current=step.Tool;
            }
            Line($"G0 Z{V(first.Z)}");
            Line($"G0 X{V(first.X)} Y{V(first.Y)}");
            if(usesCannedDrill&&step.Operation.Kind==CamOperationKind.Drill&&TryEmitCannedDrill(step,Line,V))continue;
            var at=new Vector3d(Round(first.X),Round(first.Y),Round(first.Z));double feed=double.NaN;
            foreach(var m in moves)
                foreach(var piece in Pieces(m))Emit(piece);
            void Emit(CamMove m)
            {
                var to=new Vector3d(Round(m.To.X),Round(m.To.Y),Round(m.To.Z));
                // A move shorter than the resolution is absorbed by the next one; a rounded-away arc must not become a full circle.
                if(to==at)return;
                bool arc=m.Sweep!=0&&(to.X!=at.X||to.Y!=at.Y);
                var words=new StringBuilder(m.Kind==CamMoveKind.Rapid?"G0":arc?m.Sweep>0?"G3":"G2":"G1");
                if(arc||to.X!=at.X)words.Append(" X").Append(V(to.X));
                if(arc||to.Y!=at.Y)words.Append(" Y").Append(V(to.Y));
                if(to.Z!=at.Z)words.Append(" Z").Append(V(to.Z));
                if(arc)words.Append(" I").Append(V(m.Center.X-at.X)).Append(" J").Append(V(m.Center.Y-at.Y));
                if(m.Kind!=CamMoveKind.Rapid)
                {
                    double f=m.Kind==CamMoveKind.Plunge?step.Tool.PlungeFeed:step.Tool.Feed;
                    if(f!=feed){words.Append(" F").Append(V(f));feed=f;}
                }
                Line(words.ToString());at=to;
            }
        }
        Line("M5");
        if(post==CamPostProcessor.Fanuc){Line("G91 G28 Z0.");Line("G90");}
        else if(post==CamPostProcessor.Haas)Line("G53 G0 Z0.");
        if(!isGrbl)Line("G49");
        Line(post is CamPostProcessor.Grbl or CamPostProcessor.LinuxCnc?"M2":"M30");
        if(!isGrbl)Line("%");
        return text.ToString();
    }

    /// <summary>
    /// How far above the depth already drilled G83 comes down at rapid before its next peck. The control sets it (Fanuc parameter 5115, Haas
    /// setting 22, a fixed small distance on LinuxCNC); the path stands for it with this distance.
    /// </summary>
    public const double PeckClearance=0.5;
    /// <summary>The depths of the pecks of G83 from R down to Z: R less one, two... pecks, the last one ending at Z.</summary>
    public static IEnumerable<double> PeckDepths(double r,double z,double peck)
    {
        for(int k=1;r-k*peck>z+1e-9;k++)yield return r-k*peck;
        yield return z;
    }

    /// <summary>
    /// The holes of a drilling step as one canned cycle (G81 one stroke, G83 pecks), when the cycle moves the tool exactly as the path does, so
    /// that the program does what the backplot shows: the cycle starts at the height of the path's first point, rapids to R (the height every
    /// hole is plunged from), pecks from R down by the peck depth with a rapid back to R and down to <see cref="PeckClearance"/> above the depth
    /// reached, and returns to R between holes (G99), where the path travels; after G80 the tool goes to the path's last height. A path that
    /// moves otherwise (another R, other depths, other moves) is written move by move.
    /// </summary>
    private static bool TryEmitCannedDrill(CamProgramStep step,Action<string> line,Func<double,string> V)
    {
        var moves=step.Path.Moves;
        var holes=new List<(double X,double Y,double Z)>();double r=double.NaN;
        foreach(var m in moves)
        {
            if(m.Kind==CamMoveKind.Cut||m.Sweep!=0)return false;
            if(m.Kind!=CamMoveKind.Plunge)continue;
            if(!m.IsVertical)return false;
            double x=Round(m.To.X),y=Round(m.To.Y),z=Round(m.To.Z);
            if(holes.Count>0&&holes[^1].X==x&&holes[^1].Y==y)holes[^1]=(x,y,Math.Min(holes[^1].Z,z));
            else{if(double.IsNaN(r))r=Round(m.From.Z);holes.Add((x,y,z));}
        }
        if(holes.Count==0)return false;
        double peck=step.Operation.StepDown;
        bool isPeck=peck>1e-6;
        if(isPeck)peck=Round(peck);
        if(holes.Any(h=>!(r-h.Z>1e-9))||isPeck&&(!(peck>0)||holes.Any(h=>(r-h.Z)/peck>5000)))return false;
        // The moves the cycle makes, as the control makes them from the rounded words.
        var expected=new List<CamMove>();var at=moves[0].From;at=new(Round(at.X),Round(at.Y),Round(at.Z));
        void Go(CamMoveKind kind,Vector3d to){if(to!=at)expected.Add(new(kind,at,to));at=to;}
        foreach(var (x,y,z) in holes)
        {
            Go(CamMoveKind.Rapid,new(x,y,at.Z));Go(CamMoveKind.Rapid,new(x,y,r));
            if(!isPeck)Go(CamMoveKind.Plunge,new(x,y,z));
            else
            {
                double reached=double.NaN;
                foreach(double depth in PeckDepths(r,z,peck))
                {
                    if(!double.IsNaN(reached)){Go(CamMoveKind.Rapid,new(x,y,r));if(reached+PeckClearance<r)Go(CamMoveKind.Rapid,new(x,y,reached+PeckClearance));}
                    Go(CamMoveKind.Plunge,new(x,y,depth));reached=depth;
                }
            }
            Go(CamMoveKind.Rapid,new(x,y,r));
        }
        double last=Round(moves[^1].To.Z);
        Go(CamMoveKind.Rapid,new(at.X,at.Y,last));
        var actual=moves.Where(m=>m.Length>0).ToList();
        const double tolerance=1e-3;
        if(actual.Count!=expected.Count||actual.Zip(expected).Any(p=>p.First.Kind!=p.Second.Kind||(p.First.From-p.Second.From).Length>tolerance||(p.First.To-p.Second.To).Length>tolerance))
            return false;
        string feed=V(step.Tool.PlungeFeed);
        for(int i=0;i<holes.Count;i++)
        {
            var h=holes[i];
            if(i==0)line(isPeck?$"G99 G83 X{V(h.X)} Y{V(h.Y)} Z{V(h.Z)} R{V(r)} Q{V(peck)} F{feed}":$"G99 G81 X{V(h.X)} Y{V(h.Y)} Z{V(h.Z)} R{V(r)} F{feed}");
            // Z and R stay as they were in the cycle; a hole of another depth says its own.
            else line($"X{V(h.X)} Y{V(h.Y)}"+(h.Z!=holes[i-1].Z?$" Z{V(h.Z)}":""));
        }
        line("G80");
        if(last!=r)line($"G0 Z{V(last)}");
        return true;
    }
    /// <summary>Arcs of more than half a turn are split, so that their end never coincides with their start.</summary>
    public static IEnumerable<CamMove> Pieces(CamMove m)
    {
        if(Math.Abs(m.Sweep)<=Math.PI+1e-9){yield return m;yield break;}
        var plan=m.Plan;int n=(int)Math.Ceiling(Math.Abs(m.Sweep)/Math.PI-1e-9);var from=m.From;
        for(int i=1;i<=n;i++)
        {
            var p=plan.At((double)i/n);var to=i==n?m.To:new Vector3d(p.X,p.Y,m.From.Z+(m.To.Z-m.From.Z)*i/n);
            yield return m with{From=from,To=to,Sweep=m.Sweep/n};from=to;
        }
    }
}
