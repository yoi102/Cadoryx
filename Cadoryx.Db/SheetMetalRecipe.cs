using System.Collections.Immutable;

namespace Cadoryx.Db;

public enum SheetMetalBendDirection { Up=0, Down=1 }

/// <summary>An edge flange on outer-boundary edge <see cref="Edge"/> (from point Edge to Edge+1).
/// <see cref="Length"/> is the flat length after the bend; the bend uses the part's inner radius. <see cref="StartInset"/> and
/// <see cref="EndInset"/> stop the flange short of the edge ends (end reliefs), e.g. so flanges on both sides of a reflex corner clear.</summary>
public sealed record SheetMetalFlange(int Edge,double Length,double AngleDegrees=90,SheetMetalBendDirection Direction=SheetMetalBendDirection.Up,
    double StartInset=0,double EndInset=0)
{
    public bool HasInsets=>StartInset!=0||EndInset!=0;
}

/// <summary>Bend-table row: allowance (developed arc length at the neutral fibre), setback and deduction, in mm.</summary>
public sealed record SheetMetalBend(int Flange,int Edge,double AngleDegrees,double InnerRadius,double KFactor,double Allowance,double Setback,double Deduction,double FlatWidth);

/// <summary>
/// Sheet-metal part: a polygonal base flange of uniform thickness with edge flanges bent at a constant inner radius.
/// <see cref="Flat"/> evaluates the developed flat pattern instead of the folded part.
/// </summary>
public sealed record SheetMetalRecipe(ImmutableArray<Point2d> Profile,double Thickness,double BendRadius,double KFactor,
    ImmutableArray<SheetMetalFlange> Flanges,RigidTransform3d Placement,bool Flat=false):GeometryRecipe
{
    public const int MaxFlanges=64;
    public override void Validate()
    {
        Placement.Validate();
        if(Profile.IsDefault||Profile.Length is < 3 or > 256||Flanges.IsDefault||Flanges.Length>MaxFlanges)
            throw new CadValidationException("Sheet metal needs a 3–256 point base outline and at most 64 flanges.");
        foreach(var p in Profile)CadGuard.Finite(p.X,p.Y);
        if(!double.IsFinite(Thickness)||Thickness is <= 1e-4 or > 1000||!double.IsFinite(BendRadius)||BendRadius is < 0 or > 10000||
            !double.IsFinite(KFactor)||KFactor is < 0 or > 1)
            throw new CadValidationException("Sheet thickness, inner bend radius or K-factor is out of range.");
        if(Math.Abs(SignedArea(Profile))<=1e-9)throw new CadValidationException("The base outline encloses no area.");
        for(int i=0;i<Profile.Length;i++)
            if(EdgeLength(i)<=1e-6)throw new CadValidationException("The base outline has a zero-length edge.");
        if(Flanges.Select(f=>f.Edge).Distinct().Count()!=Flanges.Length)throw new CadValidationException("Each outline edge carries at most one flange.");
        foreach(var flange in Flanges)
        {
            if(flange is null||flange.Edge<0||flange.Edge>=Profile.Length||!Enum.IsDefined(flange.Direction)||
                !double.IsFinite(flange.Length)||flange.Length is <= 1e-6 or > 100_000||
                !double.IsFinite(flange.AngleDegrees)||flange.AngleDegrees is <= 0 or > 180||
                !double.IsFinite(flange.StartInset)||!double.IsFinite(flange.EndInset)||flange.StartInset<0||flange.EndInset<0)
                throw new CadValidationException("A flange has an invalid edge, length, angle, direction or inset.");
            if(FlangeSpan(flange)<=1e-6)throw new CadValidationException("A flange's insets leave none of its edge.");
        }
    }
    public double EdgeLength(int edge)
    {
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
        double angle=f.AngleDegrees*Math.PI/180,allowance=angle*(BendRadius+KFactor*Thickness);
        double setback=f.AngleDegrees>=180?double.PositiveInfinity:Math.Tan(angle/2)*(BendRadius+Thickness);
        return new SheetMetalBend(i,f.Edge,f.AngleDegrees,BendRadius,KFactor,allowance,setback,2*setback-allowance,allowance+f.Length);
    }).ToImmutableArray();
    /// <summary>Area of the developed blank (outline plus one strip per flange) in mm².</summary>
    public double FlatArea=>Math.Abs(SignedArea(Profile))+BendTable().Sum(b=>b.FlatWidth*FlangeSpan(Flanges[b.Flange]));
}

/// <summary>Parameter fields: Thickness, BendRadius, KFactor, FlangeN.Length, FlangeN.StartInset and FlangeN.EndInset (mm).</summary>
public static class SheetMetalParameters
{
    public static IEnumerable<string> Keys(SheetMetalRecipe r)=>new[]{"Thickness","BendRadius","KFactor"}.Concat(r.Flanges.SelectMany((_,i)=>new[]{$"Flange{i}.Length",$"Flange{i}.StartInset",$"Flange{i}.EndInset"}));
    public static bool Has(SheetMetalRecipe r,string property)=>Keys(r).Contains(property);
    private static int Index(string property)=>int.Parse(property.AsSpan(6,property.IndexOf('.')-6),System.Globalization.CultureInfo.InvariantCulture);
    public static double Read(SheetMetalRecipe r,string property)=>property switch
    {
        "Thickness"=>r.Thickness,"BendRadius"=>r.BendRadius,"KFactor"=>r.KFactor,
        _ when property.EndsWith(".StartInset",StringComparison.Ordinal)=>r.Flanges[Index(property)].StartInset,
        _ when property.EndsWith(".EndInset",StringComparison.Ordinal)=>r.Flanges[Index(property)].EndInset,
        _=>r.Flanges[Index(property)].Length
    };
    public static SheetMetalRecipe Write(SheetMetalRecipe r,string property,double value)=>property switch
    {
        "Thickness"=>r with{Thickness=value},"BendRadius"=>r with{BendRadius=value},"KFactor"=>r with{KFactor=value},
        _ when property.EndsWith(".StartInset",StringComparison.Ordinal)=>r with{Flanges=r.Flanges.SetItem(Index(property),r.Flanges[Index(property)] with{StartInset=value})},
        _ when property.EndsWith(".EndInset",StringComparison.Ordinal)=>r with{Flanges=r.Flanges.SetItem(Index(property),r.Flanges[Index(property)] with{EndInset=value})},
        _=>r with{Flanges=r.Flanges.SetItem(Index(property),r.Flanges[Index(property)] with{Length=value})}
    };
}
