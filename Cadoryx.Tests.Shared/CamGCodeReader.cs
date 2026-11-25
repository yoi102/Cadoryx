using System.Globalization;
using System.Text.RegularExpressions;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor.Cam;

namespace Cadoryx.Tests;

/// <summary>An independent reader for the exported program: modal words, arcs by centre, tool changes. Anything it does not know fails.</summary>
internal sealed class CamGCodeReader
{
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
    /// <summary>The motion count at every operation comment.</summary>
    public List<int> Starts {get;}=[];
    public bool Ended {get;private set;}

    public static CamGCodeReader Read(string text)
    {
        var r=new CamGCodeReader();
        var lines=text.Split("\r\n");
        if(lines[0]!="%"||lines[^1]!=""||lines[^2]!="%")throw new FormatException("Program frame.");
        double x=double.NaN,y=double.NaN,z=double.NaN,feed=double.NaN,spindle=0;int tool=0,pending=0;bool running=false,modes=false;
        foreach(var line in lines[1..^2])
        {
            if(r.Ended)throw new FormatException("Words after the program end.");
            if(line.Length==0||line.Any(c=>c>'~'))throw new FormatException("Line: "+line);
            if(line[0]=='('){if(line[^1]!=')'||line[1..^1].AsSpan().ContainsAny('(',')'))throw new FormatException("Comment: "+line);r.Comments.Add(line[1..^1]);if(line.StartsWith("(OPERATION ",StringComparison.Ordinal))r.Starts.Add(r.Motions.Count);continue;}
            var words=Regex.Matches(line,@"([A-Z])(-?\d+(?:\.\d{1,4})?)( |$)");
            if(string.Concat(words.Select(w=>w.Value))!=line)throw new FormatException("Line: "+line);
            int motion=-1;double? nx=null,ny=null,nz=null,i=null,j=null;bool length=false;
            foreach(Match w in words)
            {
                double v=double.Parse(w.Groups[2].Value,CultureInfo.InvariantCulture);
                switch(w.Groups[1].Value[0])
                {
                    case 'G' when v is 0 or 1 or 2 or 3:motion=(int)v;break;
                    case 'G' when v==90:modes=true;break;
                    case 'G' when v is 17 or 21 or 40 or 49 or 80 or 94 or 54:break;
                    case 'G' when v==43:length=true;break;
                    case 'H':if((int)v!=tool||!length)throw new FormatException("Length offset of another tool.");break;
                    case 'X':nx=v;break;case 'Y':ny=v;break;case 'Z':nz=v;break;case 'I':i=v;break;case 'J':j=v;break;
                    case 'F':feed=v;break;case 'S':spindle=v;break;case 'T':pending=(int)v;break;
                    case 'M' when v==6:if(running)throw new FormatException("Tool change with a running spindle.");tool=pending;r.ToolChanges.Add(tool);x=y=double.NaN;break;
                    case 'M' when v==3:running=true;break;
                    case 'M' when v==5:running=false;break;
                    case 'M' when v==30:r.Ended=true;break;
                    default:throw new FormatException("Word: "+w.Value);
                }
            }
            if(motion<0){if(nx is not null||ny is not null||nz is not null)throw new FormatException("Motion without its word: "+line);continue;}
            if(!modes||!running)throw new FormatException("Motion before the modes or the spindle.");
            var from=new Vector3d(x,y,z);x=nx??x;y=ny??y;z=nz??z;
            if(motion is 2 or 3&&(i is null||j is null||nx is null||ny is null))throw new FormatException("Incomplete arc.");
            if(motion!=0&&!(feed>0))throw new FormatException("Feed motion without a feed.");
            // Positioning after a tool change: first Z alone, then X and Y together.
            if(double.IsNaN(from.X)){if(motion!=0||nz is not null&&nx is not null)throw new FormatException("First move of a tool.");continue;}
            r.Motions.Add(new(motion,from,new(x,y,z),i??0,j??0,feed,spindle,tool));
        }
        if(!r.Ended)throw new FormatException("No program end.");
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
