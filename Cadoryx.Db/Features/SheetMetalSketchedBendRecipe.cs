using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Db.Features;

/// <summary>
/// Where the bend region of a sketched bend lies against its sketch line, as SOLIDWORKS' sketched bend offers it
/// (<c>swJogPositionType_e</c>). Measured in the flat from the sketch line toward the side that turns, the region of width
/// BA = θ(R + K·T) starts at −BA/2 on the bend centre line; at −(R + T)·tan(θ/2) for material inside, so that the outer face of the turned
/// side passes through the line; at −R·tan(θ/2) for material outside, so that its inner face does; and at 0 for bend outside, so that the
/// bend starts at the line.
/// </summary>
public enum SheetMetalBendPosition { BendCenterline=0, MaterialInside=1, MaterialOutside=2, BendOutside=3 }

/// <summary>A bend line: a drawn straight line of the bend sketch, its ends in sketch coordinates.</summary>
public sealed record SheetMetalBendLine(SketchEntityId Line,Point2d Start,Point2d End)
{
    [JsonIgnore] public double Length=>double.Hypot(End.X-Start.X,End.Y-Start.Y);
    /// <summary>The distance from <paramref name="point"/> to the line's segment.</summary>
    public double DistanceTo(Point2d point)
    {
        double dx=End.X-Start.X,dy=End.Y-Start.Y,length2=dx*dx+dy*dy;
        double t=length2<=0?0:Math.Clamp(((point.X-Start.X)*dx+(point.Y-Start.Y)*dy)/length2,0,1);
        return double.Hypot(Start.X+t*dx-point.X,Start.Y+t*dy-point.Y);
    }
}

/// <summary>
/// A sketched bend (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the drawn straight lines of <see cref="Sketch"/>, which lies
/// on a flat face of a sheet-metal body, are bend lines. Each crosses its wall from edge to edge; the side of the wall that holds
/// <see cref="FixedPoint"/> (sketch coordinates, on the sketch's face) stays, and everything on the other side turns by
/// <see cref="AngleDegrees"/> about a bend of inner radius <see cref="BendRadius"/>, up (toward the side the sketch face looks at) or down,
/// its bend region placed against the line by <see cref="Position"/>. Several lines are bent one after another, from the fixed side out.
/// <see cref="Plane"/> and <see cref="Lines"/> are read from the sketch whenever the feature is rebuilt. The material is kept: the flat
/// pattern of the result, developed with <see cref="KFactor"/>, is the blank of the source.
/// </summary>
public sealed record SheetMetalSketchedBendRecipe(GeometryAssetRef Source,SketchId Sketch,RigidTransform3d Plane,ImmutableArray<SheetMetalBendLine> Lines,
    Point2d FixedPoint,double AngleDegrees,SheetMetalBendDirection Direction,SheetMetalBendPosition Position,double BendRadius,double KFactor)
    :GeometryRecipe,ISheetMetalFeatureRecipe
{
    public const int MaxLines=64;
    public const double MaxBendRadius=10000;
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    /// <summary>The bend angle in radians.</summary>
    public double AngleRadians()=>AngleDegrees*Math.PI/180;
    /// <summary>The width of the bend region in the flat for a sheet of <paramref name="thickness"/>: BA = θ(R + K·T).</summary>
    public double Allowance(double thickness)=>AngleRadians()*(BendRadius+KFactor*thickness);
    /// <summary>Where the bend region starts in the flat, from the sketch line toward the side that turns (see <see cref="SheetMetalBendPosition"/>).</summary>
    public double RegionStart(double thickness)
    {
        double half=Math.Tan(AngleRadians()/2);
        return Position switch
        {
            SheetMetalBendPosition.BendCenterline=>-Allowance(thickness)/2,
            SheetMetalBendPosition.MaterialInside=>-(BendRadius+thickness)*half,
            SheetMetalBendPosition.MaterialOutside=>-BendRadius*half,
            _=>0
        };
    }
    /// <summary>How far the bend line of the flat pattern (the middle of the bend region) lies from the sketch line, toward the side that turns.</summary>
    public double FlatBendLineOffset(double thickness)=>RegionStart(thickness)+Allowance(thickness)/2;

    public override void Validate()
    {
        Source.Validate();CadGuard.Id(Sketch);Plane.Validate();
        if(Lines.IsDefaultOrEmpty)throw CadMessage.Failure("Db.SketchedBendNeedsLines","Draw the bend lines as straight lines in the sketch.");
        if(Lines.Length>MaxLines)throw CadMessage.Failure("Db.SketchedBendTooManyLines","A sketched bend has at most 64 bend lines.");
        foreach(var line in Lines)
        {
            if(line is null)throw CadMessage.Failure("Db.SketchedBendNeedsLines","Draw the bend lines as straight lines in the sketch.");
            CadGuard.Id(line.Line);CadGuard.Finite(line.Start.X,line.Start.Y,line.End.X,line.End.Y);
            if(line.Length<=1e-6)throw CadMessage.Failure("Db.DegenerateSketchLine","Degenerate sketch line.");
        }
        if(Lines.Select(l=>l.Line).Distinct().Count()!=Lines.Length)throw CadMessage.Failure("Db.DuplicateSketchEntityID","Duplicate sketch entity ID.");
        CadGuard.Finite(FixedPoint.X,FixedPoint.Y);
        if(!double.IsFinite(AngleDegrees)||AngleDegrees<=1e-6||AngleDegrees>=180-1e-6)
            throw CadMessage.Failure("Db.SketchedBendAngleRange","The bend angle must be more than 0° and less than 180°.");
        if(!Enum.IsDefined(Direction)||!Enum.IsDefined(Position))throw CadMessage.Failure("Db.SketchedBendUnknownOption","Unknown bend direction or bend position.");
        if(!double.IsFinite(BendRadius)||BendRadius<0||BendRadius>MaxBendRadius)
            throw CadMessage.Failure("Db.SketchedBendRadiusRange","The bend radius must be from 0 to 10000 mm.");
        if(!double.IsFinite(KFactor)||KFactor<0||KFactor>1)throw CadMessage.Failure("Db.SketchedBendKFactorRange","The K-factor must be from 0 to 1.");
        for(int i=0;i<Lines.Length;i++)for(int j=i+1;j<Lines.Length;j++)
            if(SheetMetalSketchedBends.Touch(Lines[i],Lines[j]))
                throw CadMessage.Failure("Db.SketchedBendLinesCross","Bend lines must not cross or touch each other.");
        if(Lines.Any(l=>l.DistanceTo(FixedPoint)<=1e-6))
            throw CadMessage.Failure("Db.SketchedBendFixedPointOnLine","The fixed point lies on a bend line; pick it on the side of the wall that stays.");
    }

    /// <summary>The recipe with the plane and the drawn lines its sketch has now (unchanged when the sketch is gone).</summary>
    public SheetMetalSketchedBendRecipe Refresh(DocumentSnapshot doc)=>
        doc.Sketches.TryGetValue(Sketch,out var sketch)?this with{Plane=sketch.Plane,Lines=SheetMetalSketchedBends.Lines(sketch)}:this;
}

/// <summary>Reading the bend lines of a sketch, and the parameters of a sketched bend.</summary>
public static class SheetMetalSketchedBends
{
    /// <summary>The drawn (not construction) straight lines of <paramref name="sketch"/>, in its order.</summary>
    public static ImmutableArray<SheetMetalBendLine> Lines(CadSketch sketch)
    {
        var points=sketch.Points.ToDictionary(p=>p.Id,p=>p.Position);
        return [..sketch.Lines.Where(l=>!l.IsConstruction&&points.ContainsKey(l.Start)&&points.ContainsKey(l.End)).Select(l=>new SheetMetalBendLine(l.Id,points[l.Start],points[l.End]))];
    }
    /// <summary>Whether the feature's sketch still exists and has drawn straight lines: without them the feature cannot be rebuilt.</summary>
    public static bool HasLines(DocumentSnapshot doc,SheetMetalSketchedBendRecipe recipe)=>
        doc.Sketches.TryGetValue(recipe.Sketch,out var sketch)&&!Lines(sketch).IsEmpty;
    /// <summary>The lines in the order they are bent: nearest the fixed point first.</summary>
    public static ImmutableArray<SheetMetalBendLine> Ordered(SheetMetalSketchedBendRecipe recipe)=>
        [..recipe.Lines.Select((l,i)=>(l,i)).OrderBy(x=>x.l.DistanceTo(recipe.FixedPoint)).ThenBy(x=>x.i).Select(x=>x.l)];
    /// <summary>Whether two segments meet: cross, touch or overlap.</summary>
    public static bool Touch(SheetMetalBendLine a,SheetMetalBendLine b)
    {
        const double tolerance=1e-9;
        static double Cross(Point2d o,Point2d p,Point2d q)=>(p.X-o.X)*(q.Y-o.Y)-(p.Y-o.Y)*(q.X-o.X);
        static bool Within(Point2d o,Point2d p,Point2d q)=>Math.Min(o.X,p.X)-1e-9<=q.X&&q.X<=Math.Max(o.X,p.X)+1e-9&&Math.Min(o.Y,p.Y)-1e-9<=q.Y&&q.Y<=Math.Max(o.Y,p.Y)+1e-9;
        double scale=Math.Max(1,Math.Max(a.Length,b.Length));
        double d1=Cross(b.Start,b.End,a.Start)/scale,d2=Cross(b.Start,b.End,a.End)/scale,d3=Cross(a.Start,a.End,b.Start)/scale,d4=Cross(a.Start,a.End,b.End)/scale;
        if((d1>tolerance&&d2<-tolerance||d1<-tolerance&&d2>tolerance)&&(d3>tolerance&&d4<-tolerance||d3<-tolerance&&d4>tolerance))return true;
        return Math.Abs(d1)<=tolerance&&Within(b.Start,b.End,a.Start)||Math.Abs(d2)<=tolerance&&Within(b.Start,b.End,a.End)||
               Math.Abs(d3)<=tolerance&&Within(a.Start,a.End,b.Start)||Math.Abs(d4)<=tolerance&&Within(a.Start,a.End,b.End);
    }

    /// <summary>The fields a parameter can drive: the angle (radians, as every angle parameter), the bend radius and the K-factor.</summary>
    public static IEnumerable<string> Keys=>["Angle","BendRadius","KFactor"];
    public static bool Has(string property)=>property is "Angle" or "BendRadius" or "KFactor";
    public static double Read(SheetMetalSketchedBendRecipe r,string property)=>property switch
    {
        "Angle"=>r.AngleRadians(),"BendRadius"=>r.BendRadius,"KFactor"=>r.KFactor,
        _=>throw CadMessage.Failure("Db.UnsupportedParameterFeatureField","Unsupported parameter feature field.")
    };
    public static SheetMetalSketchedBendRecipe Write(SheetMetalSketchedBendRecipe r,string property,double value)=>property switch
    {
        "Angle"=>r with{AngleDegrees=value*180/Math.PI},"BendRadius"=>r with{BendRadius=value},"KFactor"=>r with{KFactor=value},
        _=>throw CadMessage.Failure("Db.UnsupportedParameterField","Unsupported parameter field.")
    };
}
