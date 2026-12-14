using System.Globalization;
using System.Text.RegularExpressions;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor.Cam;

namespace Cadoryx.Tests;

/// <summary>
/// An independent reader for the exported program: modal words, arcs by centre, tool changes, the program number, Z going home (Fanuc G91 G28 Z0.,
/// Haas G53 G0 Z0.) and the drilling cycles G81 and G83 with G98 or G99, which it turns into the moves a control makes. Anything it does not
/// know fails.
/// </summary>
internal sealed class CamGCodeReader
{
    /// <summary>
    /// How far above the depth already drilled the reader lets G83 come down at rapid before the next peck: the control's setting (Fanuc
    /// parameter 5115, Haas setting 22), set here as the path stands for it.
    /// </summary>
    public const double PeckClearance=0.5;
    internal sealed record Motion(int Code,Vector3d From,Vector3d To,double I,double J,double Feed,double Spindle,int Tool)
    {
        public double Radius=>Math.Sqrt(I*I+J*J);
        public double EndRadius=>Math.Sqrt(Math.Pow(To.X-From.X-I,2)+Math.Pow(To.Y-From.Y-J,2));
        public double Sweep
        {
            get
            {
                if(Code is not (2 or 3))return 0;
                double a=Math.Atan2(-J,-I),b=Math.Atan2(To.Y-From.Y-J,To.X-From.X-I),turn=(b-a)*(Code==3?1:-1);
                turn-=Math.Floor(turn/Math.Tau)*Math.Tau;
                return turn*(Code==3?1:-1);
            }
        }
    }
    public List<Motion> Motions {get;}=[];
    public List<string> Comments {get;}=[];
    public List<int> ToolChanges {get;}=[];
    /// <summary>For every tool change, whether Z had gone home (to the machine's reference) before it.</summary>
    public List<bool> ToolChangesFromHome {get;}=[];
    /// <summary>The motion count at every operation comment.</summary>
    public List<int> Starts {get;}=[];
    /// <summary>The program number (O word), when the program has one.</summary>
    public int? ProgramNumber {get;private set;}
    public int HomeReturns {get;private set;}
    /// <summary>The blocks that started or repeated a drilling cycle.</summary>
    public int CycleBlocks {get;private set;}
    public bool Ended {get;private set;}

    public static CamGCodeReader Read(string text)
    {
        var r=new CamGCodeReader();
        var lines=text.Split("\r\n");
        if(lines[0]!="%"||lines[^1]!=""||lines[^2]!="%")throw new FormatException("Program frame.");
        double x=double.NaN,y=double.NaN,z=double.NaN,feed=double.NaN,spindle=0;int tool=0,pending=0;bool running=false,modes=false,incremental=false,first=true;
        // The drilling cycle in force: its code (81 or 83, 0 for none), whether it returns to R (G99) or to the initial height (G98), R, Q, Z.
        int cycle=0;bool toR=false;double plane=double.NaN,peck=double.NaN,depth=double.NaN,initial=double.NaN;
        foreach(var line in lines[1..^2])
        {
            if(r.Ended)throw new FormatException("Words after the program end.");
            if(line.Length==0||line.Any(c=>c>'~'))throw new FormatException("Line: "+line);
            if(line[0]=='('){if(line[^1]!=')'||line[1..^1].AsSpan().ContainsAny('(',')'))throw new FormatException("Comment: "+line);r.Comments.Add(line[1..^1]);if(line.StartsWith("(OPERATION ",StringComparison.Ordinal))r.Starts.Add(r.Motions.Count);first=false;continue;}
            var words=Regex.Matches(line,@"([A-Z])(-?\d+(?:\.\d{0,4})?)( |$)");
            if(string.Concat(words.Select(w=>w.Value))!=line)throw new FormatException("Line: "+line);
            int motion=-1,startCycle=0;double? nx=null,ny=null,nz=null,i=null,j=null,nr=null,nq=null;bool length=false,home=false,machine=false,cancel=false,blend=false;bool? retract=null;
            foreach(Match w in words)
            {
                double v=double.Parse(w.Groups[2].Value,CultureInfo.InvariantCulture);
                switch(w.Groups[1].Value[0])
                {
                    case 'O':if(!first||words.Count!=1||r.ProgramNumber is not null||v!=Math.Floor(v)||v<1)throw new FormatException("Program number: "+line);r.ProgramNumber=(int)v;break;
                    case 'G' when v is 0 or 1 or 2 or 3:motion=(int)v;break;
                    case 'G' when v==90:modes=true;incremental=false;break;
                    case 'G' when v==91:incremental=true;break;
                    case 'G' when v==28:home=true;break;
                    case 'G' when v==53:machine=true;break;
                    case 'G' when v is 98 or 99:retract=v==99;break;
                    case 'G' when v is 81 or 83:startCycle=(int)v;break;
                    case 'G' when v==80:cancel=true;break;
                    case 'G' when v is 17 or 21 or 40 or 49 or 94 or 54:break;
                    case 'G' when v==43:length=true;break;
                    // LinuxCNC: path blending within a tolerance (G64 P), only among the modes.
                    case 'G' when v==64:blend=true;break;
                    case 'P':if(!blend)throw new FormatException("P without G64: "+line);break;
                    case 'H':if((int)v!=tool||!length)throw new FormatException("Length offset of another tool.");break;
                    case 'X':nx=v;break;case 'Y':ny=v;break;case 'Z':nz=v;break;case 'I':i=v;break;case 'J':j=v;break;
                    case 'R':nr=v;break;case 'Q':nq=v;break;
                    case 'F':feed=v;break;case 'S':spindle=v;break;case 'T':pending=(int)v;break;
                    case 'M' when v==6:
                        if(running)throw new FormatException("Tool change with a running spindle.");
                        if(cycle!=0)throw new FormatException("Tool change in a drilling cycle.");
                        r.ToolChangesFromHome.Add(double.IsNaN(z));tool=pending;r.ToolChanges.Add(tool);x=y=double.NaN;break;
                    case 'M' when v==3:running=true;break;
                    case 'M' when v==5:running=false;break;
                    case 'M' when v is 30 or 2:r.Ended=true;break;
                    default:throw new FormatException("Word: "+w.Value);
                }
            }
            first=false;
            // G80 ends the cycle on a line of its own; with no cycle in force (the modes at the start) it changes nothing.
            if(cancel&&cycle!=0){if(words.Count!=1)throw new FormatException("G80 with other words: "+line);cycle=0;continue;}
            if(home||machine)
            {
                // Z to the machine's reference: through the current position (G91 Z0.) or in machine coordinates (G53); where that is, is not known.
                if(home&&machine||home&&(!incremental||motion>=0)||machine&&motion!=0||nz!=0||nx is not null||ny is not null||cycle!=0)throw new FormatException("Return home: "+line);
                z=double.NaN;r.HomeReturns++;continue;
            }
            if(incremental&&(motion>=0||startCycle!=0||nx is not null||ny is not null||nz is not null))throw new FormatException("Incremental motion: "+line);
            if(startCycle!=0)
            {
                if(retract is null||nx is null||ny is null||nz is null||nr is null||startCycle==83!=(nq is not null)||!(feed>0)||motion>=0)throw new FormatException("Drilling cycle: "+line);
                if(nq is <=0||!(nr>nz))throw new FormatException("Drilling cycle values: "+line);
                if(!modes||!running||double.IsNaN(x)||double.IsNaN(y)||double.IsNaN(z))throw new FormatException("Drilling cycle before the modes, the spindle or a position.");
                cycle=startCycle;toR=retract.Value;plane=nr.Value;peck=nq??double.NaN;depth=nz.Value;initial=z;
            }
            else if(cycle!=0)
            {
                // A block in the cycle drills the next hole; R, Q and the cycle stay, Z when it is not given.
                if(motion>=0||retract is not null||nq is not null||nx is null&&ny is null)throw new FormatException("Block in a drilling cycle: "+line);
                if(nr is {} again)plane=again;
                if(nz is {} deeper)depth=deeper;
                if(!(plane>depth))throw new FormatException("Drilling cycle values: "+line);
            }
            else if(retract is not null||nr is not null||nq is not null)throw new FormatException("Cycle words without a cycle: "+line);
            if(cycle!=0)
            {
                r.CycleBlocks++;
                double hx=nx??x,hy=ny??y;
                void Go(int code,double tz)
                {
                    var from=new Vector3d(x,y,z);var to=new Vector3d(hx,hy,tz);
                    if(to==from)return;
                    r.Motions.Add(new(code,from,to,0,0,feed,spindle,tool));(x,y,z)=(hx,hy,tz);
                }
                // Over the hole at the current height, at rapid to R; G81 feeds to Z, G83 pecks from R by Q, rapids back to R and down to
                // the clearance above the depth reached before each next peck; then back to R (G99) or to the initial height (G98).
                Go(0,z);Go(0,plane);
                if(cycle==81)Go(1,depth);
                else
                {
                    double reached=double.NaN;
                    for(int k=1;;k++)
                    {
                        double next=plane-k*peck;bool last=!(next>depth+1e-9);if(last)next=depth;
                        if(!double.IsNaN(reached)){Go(0,plane);if(reached+PeckClearance<plane)Go(0,reached+PeckClearance);}
                        Go(1,next);reached=next;
                        if(last)break;
                    }
                }
                Go(0,toR?plane:initial);
                continue;
            }
            if(motion<0){if(nx is not null||ny is not null||nz is not null)throw new FormatException("Motion without its word: "+line);continue;}
            if(!modes||!running)throw new FormatException("Motion before the modes or the spindle.");
            var start=new Vector3d(x,y,z);x=nx??x;y=ny??y;z=nz??z;
            if(motion is 2 or 3&&(i is null||j is null||nx is null||ny is null))throw new FormatException("Incomplete arc.");
            if(motion!=0&&!(feed>0))throw new FormatException("Feed motion without a feed.");
            // Positioning after a tool change: first Z alone, then X and Y together.
            if(double.IsNaN(start.X)){if(motion!=0||nz is not null&&nx is not null)throw new FormatException("First move of a tool.");continue;}
            if(double.IsNaN(start.Z))throw new FormatException("Motion from an unknown height: "+line);
            r.Motions.Add(new(motion,start,new(x,y,z),i??0,j??0,feed,spindle,tool));
        }
        if(!r.Ended)throw new FormatException("No program end.");
        if(cycle!=0)throw new FormatException("Drilling cycle not cancelled.");
        return r;
    }

    /// <summary>The largest distance between the read motions and the moves they were written from; fails when they do not correspond one to one.</summary>
    public static double Compare(IReadOnlyList<Motion> read,IReadOnlyList<CamMove> written,double feed,double plungeFeed)
    {
        double worst=0;int at=0;
        static Vector3d Round(Vector3d p)=>new(Math.Round(p.X,4,MidpointRounding.AwayFromZero),Math.Round(p.Y,4,MidpointRounding.AwayFromZero),Math.Round(p.Z,4,MidpointRounding.AwayFromZero));
        var position=Round(written[0].From);
        foreach(var m in written.SelectMany(CamGCode.Pieces))
        {
            if(Round(m.To)==position)continue;
            if(at>=read.Count)throw new FormatException("Fewer motions than moves.");
            var r=read[at++];position=Round(m.To);
            worst=Math.Max(worst,Math.Max((r.To-m.To).Length,(r.From-m.From).Length));
            bool arc=m.Sweep!=0&&r.Code is 2 or 3;
            if(m.Kind==CamMoveKind.Rapid!=(r.Code==0)||m.Kind!=CamMoveKind.Rapid&&r.Feed!=(m.Kind==CamMoveKind.Plunge?plungeFeed:feed))throw new FormatException("Kind or feed of a move.");
            if(m.Sweep!=0&&!arc&&m.Length>1e-3||m.Sweep==0&&r.Code>1)throw new FormatException("Arc of a move.");
            if(!arc)continue;
            worst=Math.Max(worst,Math.Max(Math.Abs(r.Radius-m.Plan.Radius),Math.Abs(r.EndRadius-r.Radius)));
            if(Math.Sign(m.Sweep)!=(r.Code==3?1:-1)||Math.Abs(r.Sweep-m.Sweep)*m.Plan.Radius>1e-3)throw new FormatException("Sweep of an arc.");
        }
        if(at!=read.Count)throw new FormatException("More motions than moves.");
        return worst;
    }
}
