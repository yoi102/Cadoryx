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

/// <summary>Supported CNC controller post-processor dialects.</summary>
public enum CamPostProcessor { GenericIso, Grbl, Fanuc, Haas, LinuxCnc }

/// <summary>
/// Post-processor for ISO, GRBL, Fanuc, Haas, and LinuxCNC controls: millimetres, absolute positions, XY plane, arcs with incremental centres (I J),
/// four decimals, a full turn as two half turns. The same input gives the same bytes. The header says what is not verified.
/// Fanuc and Haas read a value without a decimal point in the least input increment (Z5 is 0.005 mm while parameter 3401#0 is 0, the usual
/// setting), so their dimension and feed words always carry one (Z5.0) and their spindle speed is a whole number. GRBL has no tool changer
/// (it refuses M6): a change of tool stops the spindle, goes to the next operation's start height and pauses with M0 for the operator.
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
        if(post is CamPostProcessor.Fanuc or CamPostProcessor.Haas)Line("O0001");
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
                if(current is not null){Line("M5");if(!isGrbl)Line("G49");}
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
        if(post==CamPostProcessor.Haas)Line("G53 G0 Z0.");
        if(!isGrbl)Line("G49");
        Line(post is CamPostProcessor.Grbl or CamPostProcessor.LinuxCnc?"M2":"M30");
        if(!isGrbl)Line("%");
        return text.ToString();
    }

    private static bool TryEmitCannedDrill(CamProgramStep step,Action<string> line,Func<double,string> V)
    {
        var holes=new List<(double X,double Y,double R,double Z)>();
        foreach(var m in step.Path.Moves)
        {
            if(m.Kind!=CamMoveKind.Plunge||!m.IsVertical)continue;
            double x=Round(m.To.X),y=Round(m.To.Y),r=Round(m.From.Z),z=Round(m.To.Z);
            if(holes.Count>0&&holes[^1].X==x&&holes[^1].Y==y)
            {
                var prev=holes[^1];
                holes[^1]=(prev.X,prev.Y,Math.Max(prev.R,r),Math.Min(prev.Z,z));
            }
            else holes.Add((x,y,r,z));
        }
        if(holes.Count==0)return false;
        double peck=step.Operation.StepDown;
        bool isPeck=peck>1e-6;
        for(int i=0;i<holes.Count;i++)
        {
            var h=holes[i];
            if(i==0)
            {
                string cycle=isPeck
                    ?$"G98 G83 X{V(h.X)} Y{V(h.Y)} Z{V(h.Z)} R{V(h.R)} Q{V(peck)} F{V(step.Tool.PlungeFeed)}"
                    :$"G98 G81 X{V(h.X)} Y{V(h.Y)} Z{V(h.Z)} R{V(h.R)} F{V(step.Tool.PlungeFeed)}";
                line(cycle);
            }
            else line($"X{V(h.X)} Y{V(h.Y)} Z{V(h.Z)} R{V(h.R)}");
        }
        line("G80");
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
