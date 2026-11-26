using System.Collections.Immutable;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Db.Features;

public enum SheetMetalBendDirection { Up=0, Down=1 }

/// <summary>An edge flange on outer-boundary edge <see cref="Edge"/> (from point Edge to Edge+1).
/// <see cref="Length"/> is the flat length after the bend; the bend uses the part's inner radius. <see cref="StartInset"/> and
/// <see cref="EndInset"/> stop the flange short of the edge ends (end reliefs), e.g. so flanges on both sides of a reflex corner clear.</summary>
public sealed record SheetMetalFlange(int Edge,double Length,double AngleDegrees=90,SheetMetalBendDirection Direction=SheetMetalBendDirection.Up,
    double StartInset=0,double EndInset=0)
{
    /// <summary>Inner bend radius where the flange starts and where it ends, along the outline; without one, that of the part. Different radii make a
    /// conical bend.</summary>
    public double? StartRadius {get;init;}
    public double? EndRadius {get;init;}
    public bool HasRadii=>StartRadius is not null||EndRadius is not null;
    public bool HasInsets=>StartInset!=0||EndInset!=0;
}

/// <summary>A circular outline edge: centre, radius and signed sweep (positive = counter-clockwise from the edge start).</summary>
public sealed record SheetMetalArc(Point2d Center,double Radius,double Angle,Point2d Middle)
{
    public double Length=>Radius*Math.Abs(Angle);
}

/// <summary>Bend-table row: allowance (developed arc length at the neutral fibre), setback and deduction, in mm.</summary>
public sealed record SheetMetalBend(int Flange,int Edge,double AngleDegrees,double InnerRadius,double KFactor,double Allowance,double Setback,double Deduction,double FlatWidth)
{
    /// <summary>Inner radius and allowance at the far end of the edge; the same as at the start for a cylindrical bend.</summary>
    public double EndRadius {get;init;}=InnerRadius;
    public double EndAllowance {get;init;}=Allowance;
    public bool IsConical=>EndRadius!=InnerRadius;
}

/// <summary>
/// A bend in its edge frame, from x = 0 to <see cref="Length"/>: its inner radius runs from <see cref="Start"/> to <see cref="End"/>, so the bend
/// turns about an axis tilted by <see cref="Tilt"/> from the edge, and opens flat into a sector of <see cref="FlatTurn"/> about the point
/// <see cref="FlatApex"/> on the edge line. Without a tilt it is an ordinary cylindrical bend.
/// </summary>
public readonly record struct SheetMetalCone(double Start,double End,double Length,double Thickness,double KFactor,double AngleDegrees)
{
    public bool IsConical=>Start!=End;
    public double Slope=>(End-Start)/Length;
    public double Tilt=>Math.Atan(Slope);
    /// <summary>The turn about the tilted axis that gives the angle between plate and wall.</summary>
    public double Turn
    {
        get
        {
            double angle=AngleDegrees*Math.PI/180;if(!IsConical)return angle;
            double s=Math.Sin(Tilt),c=Math.Cos(Tilt);
            return Math.Acos(Math.Clamp((Math.Cos(angle)-s*s)/(c*c),-1,1));
        }
    }
    /// <summary>Whether the wall can reach the angle: a wall turned half round about a tilted axis is still off the plate by twice the tilt.</summary>
    public bool Reaches=>!IsConical||AngleDegrees*Math.PI/180<Math.PI-2*Math.Abs(Tilt)-1e-9;
    public double FlatTurn=>Turn*Math.Sin(Tilt);
    public double FlatApex=>-(Start+KFactor*Thickness)/Slope;
    public double AllowanceAt(double x)=>Turn*Math.Cos(Tilt)*(Start+Slope*x+KFactor*Thickness);
    public double Volume=>Turn*Math.Cos(Tilt)*((Start+End)/2+Thickness/2)*Length*Thickness;
    /// <summary>Flat area of the bend alone.</summary>
    public double FlatArea=>IsConical?Math.Abs(FlatTurn)/2*Math.Abs((Length-FlatApex)*(Length-FlatApex)-FlatApex*FlatApex):Turn*(Start+KFactor*Thickness)*Length;
}

/// <summary>
/// Sheet-metal part: a polygonal base flange of uniform thickness with edge flanges bent at a constant inner radius.
/// <see cref="Flat"/> evaluates the developed flat pattern instead of the folded part. <see cref="Cutouts"/> and <see cref="RoundCutouts"/>
/// are cut through the base plate; <see cref="CloseCorners"/> extends the walls of 90° flange pairs at convex 90° corners so they meet.
/// </summary>
public sealed record SheetMetalRecipe(ImmutableArray<Point2d> Profile,double Thickness,double BendRadius,double KFactor,
    ImmutableArray<SheetMetalFlange> Flanges,RigidTransform3d Placement,bool Flat=false):GeometryRecipe
{
    public const int MaxFlanges=64;
    /// <summary>Polygonal cut-outs through the base plate, strictly inside the outline.</summary>
    public ImmutableArray<ImmutableArray<Point2d>> Cutouts {get;init;}=[];
    /// <summary>Round cut-outs (holes) through the base plate, strictly inside the outline.</summary>
    public ImmutableArray<CircularSketchRegion> RoundCutouts {get;init;}=[];
    /// <summary>Close every convex corner (turn below 170°) whose two flanges are both 90°, bent the same way and not inset there.
    /// At a square corner the first wall (in outline order) runs on by R + T and the second by R; at any other corner both walls are
    /// mitred on the corner bisector. Only the bends keep a relief.</summary>
    public bool CloseCorners {get;init;}
    /// <summary>Per-edge bulge (tan of a quarter of the included angle, positive = arc turning counter-clockwise from point N to N+1,
    /// as in DXF); empty or 0 means a straight edge. |bulge| ≤ 1, i.e. at most a half circle.</summary>
    public ImmutableArray<double> Bulges {get;init;}=[];
    [System.Text.Json.Serialization.JsonIgnore] public bool HasArcs=>!Bulges.IsDefaultOrEmpty&&Bulges.Any(b=>b!=0);
    public double Bulge(int edge)=>Bulges.IsDefaultOrEmpty?0:Bulges[edge];
    /// <summary>The arc of edge <paramref name="edge"/> in its stored direction, or null for a straight edge.</summary>
    public SheetMetalArc? Arc(int edge)=>ArcThrough(Profile[edge],Profile[(edge+1)%Profile.Length],Bulge(edge));
    public static SheetMetalArc? ArcThrough(Point2d a,Point2d b,double bulge)
    {
        if(bulge==0)return null;
        double dx=b.X-a.X,dy=b.Y-a.Y,c=Math.Sqrt(dx*dx+dy*dy);
        double nx=-dy/c,ny=dx/c,mx=(a.X+b.X)/2,my=(a.Y+b.Y)/2;
        double d=c*(1-bulge*bulge)/(4*bulge),radius=c*(1+bulge*bulge)/(4*Math.Abs(bulge)),sagitta=bulge*c/2;
        return new(new(mx+nx*d,my+ny*d),radius,4*Math.Atan(bulge),new(mx-nx*sagitta,my-ny*sagitta));
    }
    /// <summary>Signed area of the outline including its arc segments (positive when counter-clockwise).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public double OutlineSignedArea=>SignedArea(Profile)+Enumerable.Range(0,Profile.Length).Sum(i=>
        Arc(i) is {} arc?Math.Sign(arc.Angle)*arc.Radius*arc.Radius*(Math.Abs(arc.Angle)-Math.Sin(Math.Abs(arc.Angle)))/2:0);
    /// <summary>The base plate region: the outline with its cut-outs.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public SketchProfile BaseProfile=>HasArcs?
        new SketchProfile([]){BoundaryCurves=[..Enumerable.Range(0,Profile.Length).Select(i=>new SketchBoundaryCurve(Profile[i],Profile[(i+1)%Profile.Length],Arc(i)?.Middle))],
            Holes=RoundCutouts,PolygonHoles=Cutouts}:new(Profile,null,RoundCutouts,Cutouts);
    [System.Text.Json.Serialization.JsonIgnore] public bool HasCutouts=>!Cutouts.IsDefaultOrEmpty||!RoundCutouts.IsDefaultOrEmpty;
    /// <summary>Plate area in mm²: the outline less its cut-outs.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public double BaseArea=>Math.Abs(OutlineSignedArea)-(Cutouts.IsDefault?0:Cutouts.Sum(c=>Math.Abs(SignedArea(c))))-
        (RoundCutouts.IsDefault?0:RoundCutouts.Sum(c=>Math.PI*c.Radius*c.Radius));
    public override void Validate()
    {
        Placement.Validate();
        if(Profile.IsDefault||Profile.Length is < 3 or > 256||Flanges.IsDefault||Flanges.Length>MaxFlanges)
            throw CadMessage.Failure("Db.SheetMetalNeeds3256","Sheet metal needs a 3–256 point base outline and at most 64 flanges.");
        foreach(var p in Profile)CadGuard.Finite(p.X,p.Y);
        if(!double.IsFinite(Thickness)||Thickness is <= 1e-4 or > 1000||!double.IsFinite(BendRadius)||BendRadius is < 0 or > 10000||
            !double.IsFinite(KFactor)||KFactor is < 0 or > 1)
            throw CadMessage.Failure("Db.SheetThicknessInnerBendRadius","Sheet thickness, inner bend radius or K-factor is out of range.");
        if(Bulges.IsDefault||!Bulges.IsEmpty&&Bulges.Length!=Profile.Length||Bulges.Any(b=>!double.IsFinite(b)||Math.Abs(b)>1))
            throw CadMessage.Failure("Db.SheetMetalEdgeBulgesFinite","Sheet metal edge bulges must be one finite value per edge, at most a half circle.");
        if(Math.Abs(OutlineSignedArea)<=1e-9)throw CadMessage.Failure("Db.BaseOutlineEnclosesNoArea","The base outline encloses no area.");
        for(int i=0;i<Profile.Length;i++)
            if(ChordLength(i)<=1e-6)throw CadMessage.Failure("Db.BaseOutlineZeroLengthEdge","The base outline has a zero-length edge.");
        if(Flanges.Select(f=>f.Edge).Distinct().Count()!=Flanges.Length)throw CadMessage.Failure("Db.OutlineEdgeCarriesMostFlange","Each outline edge carries at most one flange.");
        foreach(var flange in Flanges)
        {
            if(flange is null||flange.Edge<0||flange.Edge>=Profile.Length||!Enum.IsDefined(flange.Direction)||
                !double.IsFinite(flange.Length)||flange.Length is <= 1e-6 or > 100_000||
                !double.IsFinite(flange.AngleDegrees)||flange.AngleDegrees is <= 0 or > 180||
                !double.IsFinite(flange.StartInset)||!double.IsFinite(flange.EndInset)||flange.StartInset<0||flange.EndInset<0)
                throw CadMessage.Failure("Db.FlangeInvalidEdgeLengthAngle","A flange has an invalid edge, length, angle, direction or inset.");
            if(FlangeSpan(flange)<=1e-6)throw CadMessage.Failure("Db.FlangeInsetsLeaveNoneEdge","A flange's insets leave none of its edge.");
            if(!flange.HasRadii)continue;
            foreach(double radius in new[]{flange.StartRadius??0,flange.EndRadius??0})
                if(!double.IsFinite(radius)||radius is < 0 or > 10000)throw CadMessage.Failure("Db.FlangeInvalidBendRadius","A flange has an invalid bend radius.");
            if(Bulge(flange.Edge)!=0)throw CadMessage.Failure("Db.FlangeCurvedEdgeTakesBend","A flange on a curved edge takes the bend radius of the part.");
            var bend=Bend(flange);
            if(Math.Abs(bend.Slope)>1)throw CadMessage.Failure("Db.RadiusConicalBendMayChange","The radius of a conical bend may change by at most the length of its edge.");
            if(!bend.Reaches)throw CadMessage.Failure("Db.ConicalBendReachesLess",FormattableString.Invariant($"This conical bend reaches less than {180-2*Math.Abs(bend.Tilt)*180/Math.PI:0.###}°."),180-2*Math.Abs(bend.Tilt)*180/Math.PI);
        }
        if(Cutouts.IsDefault||RoundCutouts.IsDefault)throw CadMessage.Failure("Db.SheetMetalCutOutLists","Sheet metal cut-out lists are missing.");
        if(HasCutouts||HasArcs)
        {
            if(Cutouts.Length+RoundCutouts.Length>64)throw CadMessage.Failure("Db.SheetMetalAllowsMost64","Sheet metal allows at most 64 cut-outs.");
            if(Cutouts.Any(c=>c.Length>256))throw CadMessage.Failure("Db.SheetMetalCutOutMore","A sheet metal cut-out has more than 256 points.");
            BaseProfile.Validate();
        }
    }
    /// <summary>The bend of a flange along its span, in the counter-clockwise sense of the outline.</summary>
    public SheetMetalCone Bend(SheetMetalFlange flange)
    {
        double first=flange.StartRadius??BendRadius,last=flange.EndRadius??BendRadius;
        if(OutlineSignedArea<0)(first,last)=(last,first);
        return new(first,last,FlangeSpan(flange),Thickness,KFactor,flange.AngleDegrees);
    }
    public double ChordLength(int edge)
    {
        var a=Profile[edge];var b=Profile[(edge+1)%Profile.Length];
        return Math.Sqrt((b.X-a.X)*(b.X-a.X)+(b.Y-a.Y)*(b.Y-a.Y));
    }
    /// <summary>Length of the outline edge: the arc length for a curved edge.</summary>
    public double EdgeLength(int edge)
    {
        if(Arc(edge) is {} arc)return arc.Length;
        var a=Profile[edge];var b=Profile[(edge+1)%Profile.Length];
        return Math.Sqrt((b.X-a.X)*(b.X-a.X)+(b.Y-a.Y)*(b.Y-a.Y));
    }
    /// <summary>Length of the edge the flange actually covers once its insets are removed.</summary>
    public double FlangeSpan(SheetMetalFlange flange)=>EdgeLength(flange.Edge)-flange.StartInset-flange.EndInset;
    public static double SignedArea(ImmutableArray<Point2d> points)
    {
        double area=0;for(int i=0;i<points.Length;i++){var a=points[i];var b=points[(i+1)%points.Length];area+=a.X*b.Y-b.X*a.Y;}
        return area/2;
    }
    /// <summary>BA = θ(R + K·T); OSSB = tan(θ/2)(R + T); BD = 2·OSSB − BA.</summary>
    public ImmutableArray<SheetMetalBend> BendTable()=>Flanges.Select((f,i)=>
    {
        if(f.HasRadii)
        {
            // The first end is the one the outline reaches first, as in the recipe.
            var bend=Bend(f);double first=bend.AllowanceAt(0),last=bend.AllowanceAt(bend.Length);if(OutlineSignedArea<0)(first,last)=(last,first);
            double own=f.StartRadius??BendRadius,far=f.EndRadius??BendRadius;
            double back=bend.IsConical||f.AngleDegrees>=180?double.PositiveInfinity:Math.Tan(f.AngleDegrees*Math.PI/360)*(own+Thickness);
            return new SheetMetalBend(i,f.Edge,f.AngleDegrees,own,KFactor,first,back,2*back-first,first+f.Length){EndRadius=far,EndAllowance=last};
        }
        double angle=f.AngleDegrees*Math.PI/180,allowance=angle*(BendRadius+KFactor*Thickness);
        double setback=f.AngleDegrees>=180?double.PositiveInfinity:Math.Tan(angle/2)*(BendRadius+Thickness);
        return new SheetMetalBend(i,f.Edge,f.AngleDegrees,BendRadius,KFactor,allowance,setback,2*setback-allowance,allowance+f.Length);
    }).ToImmutableArray();
    /// <summary>Area of the developed blank (plate, one strip per flange and the corner-closure tabs) in mm².</summary>
    public double FlatArea=>BaseArea+BendTable().Sum(b=>FlatFlangeArea(Flanges[b.Flange],b.FlatWidth))+
        ClosedCorners().Sum(c=>CornerTurn(c) is var turn&&IsRightCorner(turn)?(BendRadius+Thickness)*Flanges[c.First].Length+BendRadius*Flanges[c.Second].Length:
            Math.Tan(turn/2)*(BendRadius+Thickness/2)*(Flanges[c.First].Length+Flanges[c.Second].Length));
    /// <summary>Turning angle at a closed corner (π/2 for a square corner).</summary>
    public double CornerTurn((int First,int Second) corner)
    {
        var (a,b)=CcwEdge(Flanges[corner.First].Edge);var (c,d)=CcwEdge(Flanges[corner.Second].Edge);
        double ux=b.X-a.X,uy=b.Y-a.Y,vx=d.X-c.X,vy=d.Y-c.Y;
        return Math.Atan2(ux*vy-uy*vx,ux*vx+uy*vy);
    }
    /// <summary>Square corners keep the overlap closure (first wall on by R + T, second by R); other convex corners are mitred.</summary>
    public static bool IsRightCorner(double turn)=>Math.Abs(turn-Math.PI/2)<=1e-9;
    private double FlatFlangeArea(SheetMetalFlange flange,double width)=>flange.HasRadii?Bend(flange).FlatArea+flange.Length*FlangeSpan(flange):FlatStripArea(flange,width);
    /// <summary>Flat strip of a flange: a rectangle on a straight edge, an annular sector (radial width BA + L) on a curved one.</summary>
    public double FlatStripArea(SheetMetalFlange flange,double width)
    {
        if(CcwArc(flange.Edge) is not {} arc)return width*FlangeSpan(flange);
        double sweep=FlangeSpan(flange)/arc.Radius,rho=arc.Radius;
        return sweep/2*(arc.Angle>0?(rho+width)*(rho+width)-rho*rho:rho*rho-(rho-width)*(rho-width));
    }
    /// <summary>The arc of an edge as it runs counter-clockwise around the outline (positive angle = convex edge).</summary>
    public SheetMetalArc? CcwArc(int edge)
    {
        var (a,b)=CcwEdge(edge);var bulge=OutlineSignedArea>0?Bulge(edge):-Bulge(edge);
        return ArcThrough(a,b,bulge);
    }
    /// <summary>Outline edge <paramref name="edge"/> as it runs counter-clockwise (material on its left).</summary>
    public (Point2d Start,Point2d End) CcwEdge(int edge)
    {
        var a=Profile[edge];var b=Profile[(edge+1)%Profile.Length];
        return OutlineSignedArea>0?(a,b):(b,a);
    }
    /// <summary>Corners closed by <see cref="CloseCorners"/>, as flange indices: <c>First</c> ends at the corner (counter-clockwise)
    /// and runs on by R + T; <c>Second</c> starts there and runs back by R.</summary>
    public ImmutableArray<(int First,int Second)> ClosedCorners()
    {
        if(!CloseCorners)return [];
        bool ccw=OutlineSignedArea>0;int n=Profile.Length;
        var byEdge=new Dictionary<int,int>();for(int i=0;i<Flanges.Length;i++)byEdge[Flanges[i].Edge]=i;
        var result=ImmutableArray.CreateBuilder<(int,int)>();
        foreach(var (edge,i) in byEdge.OrderBy(x=>x.Key))
        {
            int next=ccw?(edge+1)%n:(edge-1+n)%n;
            if(!byEdge.TryGetValue(next,out int j)||Bulge(edge)!=0||Bulge(next)!=0)continue;
            var f=Flanges[i];var g=Flanges[j];
            if(f.HasRadii||g.HasRadii||f.AngleDegrees!=90||g.AngleDegrees!=90||f.Direction!=g.Direction||(ccw?f.EndInset:f.StartInset)!=0||(ccw?g.StartInset:g.EndInset)!=0)continue;
            var (a,b)=CcwEdge(edge);var (c,d)=CcwEdge(next);
            double ux=b.X-a.X,uy=b.Y-a.Y,vx=d.X-c.X,vy=d.Y-c.Y;
            double cross=ux*vy-uy*vx,dot=ux*vx+uy*vy,norm=Math.Sqrt((ux*ux+uy*uy)*(vx*vx+vy*vy));
            // Convex corners only; a turn near 180° would need an unbounded mitre.
            if(cross>0&&dot/norm>-Math.Cos(Math.PI/180*10))result.Add((i,j));
        }
        return result.ToImmutable();
    }
}

/// <summary>Parameter fields: Thickness, BendRadius, KFactor, FlangeN.Length, FlangeN.StartInset and FlangeN.EndInset (mm).</summary>
public static class SheetMetalParameters
{
    public static IEnumerable<string> Keys(SheetMetalRecipe r)=>new[]{"Thickness","BendRadius","KFactor"}.Concat(r.Flanges.SelectMany((_,i)=>new[]{$"Flange{i}.Length",$"Flange{i}.StartInset",$"Flange{i}.EndInset"}))
        .Concat(r.Flanges.SelectMany((f,i)=>(f.StartRadius is null?[]:new[]{$"Flange{i}.StartRadius"}).Concat(f.EndRadius is null?[]:new[]{$"Flange{i}.EndRadius"})));
    public static bool Has(SheetMetalRecipe r,string property)=>Keys(r).Contains(property);
    private static int Index(string property)=>int.Parse(property.AsSpan(6,property.IndexOf('.')-6),System.Globalization.CultureInfo.InvariantCulture);
    public static double Read(SheetMetalRecipe r,string property)=>property switch
    {
        "Thickness"=>r.Thickness,"BendRadius"=>r.BendRadius,"KFactor"=>r.KFactor,
        _ when property.EndsWith(".StartInset",StringComparison.Ordinal)=>r.Flanges[Index(property)].StartInset,
        _ when property.EndsWith(".EndInset",StringComparison.Ordinal)=>r.Flanges[Index(property)].EndInset,
        _ when property.EndsWith(".StartRadius",StringComparison.Ordinal)=>r.Flanges[Index(property)].StartRadius??r.BendRadius,
        _ when property.EndsWith(".EndRadius",StringComparison.Ordinal)=>r.Flanges[Index(property)].EndRadius??r.BendRadius,
        _=>r.Flanges[Index(property)].Length
    };
    public static SheetMetalRecipe Write(SheetMetalRecipe r,string property,double value)=>property switch
    {
        "Thickness"=>r with{Thickness=value},"BendRadius"=>r with{BendRadius=value},"KFactor"=>r with{KFactor=value},
        _ when property.EndsWith(".StartInset",StringComparison.Ordinal)=>r with{Flanges=r.Flanges.SetItem(Index(property),r.Flanges[Index(property)] with{StartInset=value})},
        _ when property.EndsWith(".EndInset",StringComparison.Ordinal)=>r with{Flanges=r.Flanges.SetItem(Index(property),r.Flanges[Index(property)] with{EndInset=value})},
        _ when property.EndsWith(".StartRadius",StringComparison.Ordinal)=>r with{Flanges=r.Flanges.SetItem(Index(property),r.Flanges[Index(property)] with{StartRadius=value})},
        _ when property.EndsWith(".EndRadius",StringComparison.Ordinal)=>r with{Flanges=r.Flanges.SetItem(Index(property),r.Flanges[Index(property)] with{EndRadius=value})},
        _=>r with{Flanges=r.Flanges.SetItem(Index(property),r.Flanges[Index(property)] with{Length=value})}
    };
}
