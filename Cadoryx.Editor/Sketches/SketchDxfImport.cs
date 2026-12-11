using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Editor.Sketches;

/// <summary>What a DXF file holds in a form a sketch can take exactly, in millimetres, and what was left out.</summary>
public sealed record SketchDxfContent(ImmutableArray<SketchDxfEntity> Entities,ImmutableArray<(string Type,int Count)> Skipped,string Unit)
{
    public string SkippedText=>string.Join(", ",Skipped.Select(s=>$"{s.Type} × {s.Count}"));
}
public abstract record SketchDxfEntity;
public sealed record DxfLine(Point2d A,Point2d B):SketchDxfEntity;
public sealed record DxfCircle(Point2d Center,double Radius):SketchDxfEntity;
public sealed record DxfArc(Point2d Start,Point2d Middle,Point2d End):SketchDxfEntity;
public sealed record DxfEllipse(SketchEllipseGeometry Geometry):SketchDxfEntity;
public sealed record DxfSpline(SketchFreeformGeometry Geometry):SketchDxfEntity;
public sealed record DxfPoint(Point2d Position):SketchDxfEntity;

/// <summary>
/// Reads the model entities of an ASCII DXF file: lines, circles, arcs, polylines with bulges, ellipses, splines and points in the XY plane.
/// Everything else (text, dimensions, hatches, block inserts, 3D) is counted and left out, not approximated.
/// </summary>
public static partial class SketchDxfImport
{
    public const int MaximumEntities=5000;
    private const double Join=1e-6;

    /// <summary>Computes the positive angular span from <paramref name="from"/> to <paramref name="to"/> in O(1), avoiding infinite loops on huge angles.</summary>
    public static double PositiveAngleSpan(double from,double to)
    {
        if(to>from)return to-from;
        double rem=(from-to)%Math.Tau;
        double span=Math.Tau-rem;
        return span<=0||span>Math.Tau?Math.Tau:span;
    }

    public static double NormalizeLargeAngle(double angle)
    {
        if(Math.Abs(angle)<=1e6)return angle;
        double rem=angle%Math.Tau;
        return rem<0?rem+Math.Tau:rem;
    }

    public static SketchDxfContent Read(string text)
    {
        if(text.StartsWith("AutoCAD Binary DXF",StringComparison.Ordinal))throw CadMessage.Failure("Commands.SaveDXFFileASCII","Save the DXF file as ASCII; binary DXF is not read.");
        var lines=text.Split('\n');if(lines.Length>20_000_000)throw CadMessage.Failure("Commands.DXFFileTooLarge","The DXF file is too large.");
        var pairs=new List<(int Code,string Value)>(lines.Length/2);
        for(int i=0;i+1<lines.Length;i+=2)
        {
            if(!int.TryParse(lines[i].AsSpan().Trim(),NumberStyles.Integer,CultureInfo.InvariantCulture,out int code))
            {
                if(lines[i].AsSpan().Trim().IsEmpty&&i+2>=lines.Length)break;
                throw CadMessage.Failure("Commands.LineDXFFileGroup",$"Line {i+1} of the DXF file is not a group code.",i+1);
            }
            pairs.Add((code,lines[i+1].TrimEnd('\r')));
        }
        var (unit,factor)=Units(pairs);
        var entities=ImmutableArray.CreateBuilder<SketchDxfEntity>();var skipped=new SortedDictionary<string,int>(StringComparer.Ordinal);
        int at=pairs.FindIndex(p=>p is (2,"ENTITIES"));if(at<0)throw CadMessage.Failure("Commands.DXFFileENTITIESSection","The DXF file has no ENTITIES section.");
        at++;
        List<(int Code,string Value)> Next()
        {
            var group=new List<(int,string)>{pairs[at++]};
            while(at<pairs.Count&&pairs[at].Code!=0)group.Add(pairs[at++]);
            return group;
        }
        while(at<pairs.Count&&pairs[at] is not (0,"ENDSEC"))
        {
            if(pairs[at].Code!=0){at++;continue;}
            var group=Next();string type=group[0].Value.Trim();
            if(type=="POLYLINE")
            {
                // The vertices follow as entities of their own up to SEQEND.
                var vertices=new List<List<(int Code,string Value)>>();
                while(at<pairs.Count&&pairs[at] is (0,"VERTEX"))vertices.Add(Next());
                if(at<pairs.Count&&pairs[at] is (0,"SEQEND"))Next();
                int flags=Integer(group,70);
                if((flags&~(1|128))!=0||!InPlane(group)||vertices.Any(v=>(Integer(v,70)&~0)!=0&&(Integer(v,70)&(16|64|128))!=0)){Skip(type);continue;}
                Polyline(vertices.Select(v=>(Point(v,10,factor),Number(v,42))).ToArray(),(flags&1)!=0);
                CheckLimit();continue;
            }
            if(Integer(group,67)==1){Skip(type+" (paper)");continue;}
            if(!InPlane(group)){Skip(type+" (3D)");continue;}
            switch(type)
            {
                case "LINE":Line(Point(group,10,factor),Point(group,11,factor));break;
                case "POINT":entities.Add(new DxfPoint(Point(group,10,factor)));break;
                case "CIRCLE":entities.Add(new DxfCircle(Point(group,10,factor),Positive(group,40)*factor));break;
                case "ARC":
                {
                    var c=Point(group,10,factor);double r=Positive(group,40)*factor,from=Number(group,50)*Math.PI/180,to=Number(group,51)*Math.PI/180;
                    double span=PositiveAngleSpan(from,to),start=NormalizeLargeAngle(from);
                    Point2d On(double a)=>new(c.X+r*Math.Cos(a),c.Y+r*Math.Sin(a));
                    if(span>=Math.Tau-1e-12)entities.Add(new DxfCircle(c,r));else entities.Add(new DxfArc(On(start),On(start+span/2),On(start+span)));
                    break;
                }
                case "ELLIPSE":
                {
                    var c=Point(group,10,factor);var major=Point(group,11,factor);double ratio=Positive(group,40),from=Has(group,41)?Number(group,41):0,to=Has(group,42)?Number(group,42):Math.Tau;
                    double span=PositiveAngleSpan(from,to),start=NormalizeLargeAngle(from);
                    var geometry=new SketchEllipseGeometry(c,major,new(-major.Y*ratio,major.X*ratio),start,Math.Min(Math.Tau,span));geometry.Validate();entities.Add(new DxfEllipse(geometry));break;
                }
                case "LWPOLYLINE":
                {
                    if(Number(group,38)!=0){Skip(type+" (3D)");break;}
                    var vertices=new List<(Point2d Point,double Bulge)>();
                    foreach(var (code,value) in group)
                        if(code==10)vertices.Add((new(Parse(value)*factor,0),0));
                        else if(code==20&&vertices.Count>0)vertices[^1]=(new(vertices[^1].Point.X,Parse(value)*factor),vertices[^1].Bulge);
                        else if(code==42&&vertices.Count>0)vertices[^1]=(vertices[^1].Point,Parse(value));
                    Polyline([..vertices],(Integer(group,70)&1)!=0);break;
                }
                case "SPLINE":Spline(group);break;
                default:Skip(type);break;
            }
            if(entities.Count>MaximumEntities)throw CadMessage.Failure("Commands.SketchTakesDXFEntities",$"A sketch takes up to {MaximumEntities} DXF entities.",MaximumEntities);
        }
        return new(entities.ToImmutable(),[..skipped.Select(s=>(s.Key,s.Value))],unit);

        void CheckLimit(){if(entities.Count>MaximumEntities)throw CadMessage.Failure("Commands.SketchTakesDXFEntities",$"A sketch takes up to {MaximumEntities} DXF entities.",MaximumEntities);}
        void Skip(string type)=>skipped[type]=skipped.GetValueOrDefault(type)+1;
        void Line(Point2d a,Point2d b){if(double.Hypot(a.X-b.X,a.Y-b.Y)<=Join)Skip("LINE (no length)");else{entities.Add(new DxfLine(a,b));CheckLimit();}}
        void Polyline((Point2d Point,double Bulge)[] v,bool closed)
        {
            for(int i=0;i<(closed?v.Length:v.Length-1);i++)
            {
                var a=v[i].Point;var b=v[(i+1)%v.Length].Point;double bulge=v[i].Bulge;
                if(double.Hypot(a.X-b.X,a.Y-b.Y)<=Join)continue;
                if(Math.Abs(bulge)<1e-12){Line(a,b);continue;}
                // The bulge is the tangent of a quarter of the included angle: the arc's middle lies that fraction of half the chord aside.
                entities.Add(new DxfArc(a,new((a.X+b.X)/2+bulge*(b.Y-a.Y)/2,(a.Y+b.Y)/2-bulge*(b.X-a.X)/2),b));
                CheckLimit();
            }
        }
        void Spline(List<(int Code,string Value)> group)
        {
            int degree=Integer(group,71);var knots=group.Where(g=>g.Code==40).Select(g=>Parse(g.Value)).ToArray();var weights=group.Where(g=>g.Code==41).Select(g=>Parse(g.Value)).ToArray();
            var poles=new List<Point2d>();
            foreach(var (code,value) in group){if(code==10)poles.Add(new(Parse(value)*factor,0));else if(code==20&&poles.Count>0)poles[^1]=new(poles[^1].X,Parse(value)*factor);}
            if(group.Any(g=>g.Code==30&&Parse(g.Value)!=0)||degree<1||knots.Length!=poles.Count+degree+1||weights.Length!=0&&weights.Length!=poles.Count){Skip("SPLINE (incomplete)");return;}
            var distinct=new List<double>();var multiplicities=new List<int>();
            foreach(double k in knots){if(distinct.Count>0&&Math.Abs(k-distinct[^1])<=1e-12*Math.Max(1,Math.Abs(k)))multiplicities[^1]++;else{distinct.Add(k);multiplicities.Add(1);}}
            var geometry=new SketchFreeformGeometry(SketchFreeformKind.BSpline,[..poles],[..weights],[..distinct],[..multiplicities],degree,false,knots[degree],knots[poles.Count]);
            try{geometry.Validate();}catch(CadValidationException){Skip("SPLINE (unsupported)");return;}
            entities.Add(new DxfSpline(geometry));
        }
    }

    /// <summary>Adds the content to a sketch; line and arc ends that meet within 1e-6 mm share a point.</summary>
    public static int Apply(SketchDraft draft,SketchDxfContent content,bool construction=false)
    {
        if(content.Entities.IsEmpty)throw content.Skipped.IsEmpty?CadMessage.Failure("Commands.DxfNothingUsable","The DXF file holds nothing a sketch can take exactly."):
            CadMessage.Failure("Commands.DxfNothingUsableLeftOut","The DXF file holds nothing a sketch can take exactly. Left out: "+content.SkippedText,content.SkippedText);
        draft.Change(s=>
        {
            var points=s.Points.ToBuilder();var lines=s.Lines.ToBuilder();var arcs=s.Arcs.ToBuilder();var circles=s.Circles.ToBuilder();
            var ellipses=s.Ellipses.ToBuilder();var freeforms=s.Freeforms.ToBuilder();var constraints=s.Constraints.ToBuilder();
            var grid=new Dictionary<(long,long),List<(Point2d Position,SketchEntityId Id)>>();
            var far=new List<(Point2d Position,SketchEntityId Id)>();
            SketchEntityId Own(Point2d p){var id=SketchEntityId.New();points.Add(new(id,p){Origin=SketchPointOrigin.CurveGenerated});return id;}
            // Only points of this import are shared, so an existing sketch is not changed.
            SketchEntityId At(Point2d p)
            {
                double sx=Math.Floor(p.X/(4*Join)),sy=Math.Floor(p.Y/(4*Join));
                if(!double.IsFinite(sx)||!double.IsFinite(sy)||Math.Abs(sx)>4e18||Math.Abs(sy)>4e18)
                {
                    foreach(var n in far)if(double.Hypot(n.Position.X-p.X,n.Position.Y-p.Y)<=Join)return n.Id;
                    var fid=Own(p);far.Add((p,fid));return fid;
                }
                long gx=(long)sx,gy=(long)sy;
                for(long x=gx-1;x<=gx+1;x++)for(long y=gy-1;y<=gy+1;y++)
                    if(grid.TryGetValue((x,y),out var near))foreach(var n in near)if(double.Hypot(n.Position.X-p.X,n.Position.Y-p.Y)<=Join)return n.Id;
                var id=Own(p);if(!grid.TryGetValue((gx,gy),out var cell))grid[(gx,gy)]=cell=[];cell.Add((p,id));return id;
            }
            foreach(var entity in content.Entities)
                switch(entity)
                {
                    case DxfLine line:var a=At(line.A);var b=At(line.B);if(a!=b)lines.Add(new(SketchEntityId.New(),a,b,construction));break;
                    case DxfArc arc:_=SketchArcGeometry.Through(arc.Start,arc.Middle,arc.End);arcs.Add(new(SketchEntityId.New(),At(arc.Start),Own(arc.Middle),At(arc.End),construction));break;
                    case DxfCircle circle:var id=SketchEntityId.New();circles.Add(new(id,Own(circle.Center),circle.Radius,construction));constraints.Add(new RadiusConstraint(SketchConstraintId.New(),id,circle.Radius));break;
                    case DxfEllipse ellipse:ellipses.Add(new(SketchEntityId.New(),ellipse.Geometry,construction));break;
                    case DxfSpline spline:freeforms.Add(new(SketchEntityId.New(),spline.Geometry,construction));break;
                    case DxfPoint point:points.Add(new(SketchEntityId.New(),point.Position,construction){Origin=SketchPointOrigin.Independent});break;
                }
            return s with{Points=points.ToImmutable(),Lines=lines.ToImmutable(),Arcs=arcs.ToImmutable(),Circles=circles.ToImmutable(),Ellipses=ellipses.ToImmutable(),Freeforms=freeforms.ToImmutable(),Constraints=constraints.ToImmutable()};
        });
        return content.Entities.Length;
    }

    private static (string Unit,double Factor) Units(List<(int Code,string Value)> pairs)
    {
        int at=pairs.FindIndex(p=>p.Code==9&&p.Value.Trim()=="$INSUNITS");
        int code=at>=0&&at+1<pairs.Count&&int.TryParse(pairs[at+1].Value,NumberStyles.Integer,CultureInfo.InvariantCulture,out int c)?c:0;
        return code switch{1=>("in",25.4),2=>("ft",304.8),4=>("mm",1),5=>("cm",10),6=>("m",1000),13=>("µm",.001),14=>("dm",100),0=>("mm (not stated)",1),
            _=>throw CadMessage.Failure("Commands.DXFLengthUnitSupported",$"The DXF length unit {code} is not supported.",code)};
    }
    private static bool Has(List<(int Code,string Value)> g,int code)=>g.Any(p=>p.Code==code);
    private static double Parse(string value)=>double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out double v)&&double.IsFinite(v)?v:throw CadMessage.Failure("Commands.DXFFileNumber",$"\"{value.Trim()}\" in the DXF file is not a number.",value.Trim());
    private static double Number(List<(int Code,string Value)> g,int code){foreach(var p in g)if(p.Code==code)return Parse(p.Value);return 0;}
    private static double Positive(List<(int Code,string Value)> g,int code){double v=Number(g,code);return v>0?v:throw CadMessage.Failure("Commands.DXFRadiusRatioPositive","A DXF radius or ratio must be positive.");}
    private static int Integer(List<(int Code,string Value)> g,int code){foreach(var p in g)if(p.Code==code)return int.TryParse(p.Value.Trim(),NumberStyles.Integer,CultureInfo.InvariantCulture,out int v)?v:0;return 0;}
    private static Point2d Point(List<(int Code,string Value)> g,int code,double factor)=>new(Number(g,code)*factor,Number(g,code+10)*factor);
    // Entities in another plane or at a height are not sketch geometry. A missing extrusion direction is +Z.
    private static bool InPlane(List<(int Code,string Value)> g)=>g.Where(p=>p.Code is 30 or 31).All(p=>Parse(p.Value)==0)&&Number(g,39)==0&&
        (!Has(g,230)||Number(g,210)==0&&Number(g,220)==0&&Number(g,230)>0);
}
