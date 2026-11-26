using System.Collections.Immutable;

namespace Cadoryx.Db.Features;

/// <summary>Standard section of a structural member. Width/Height/Wall meanings are listed per kind.</summary>
public enum StructuralProfileKind
{
    /// <summary>Rectangular (square) hollow section: outer Width × Height, wall thickness Wall.</summary>
    RectangularTube=0,
    /// <summary>Circular hollow section: outer diameter Width, wall thickness Wall.</summary>
    RoundTube=1,
    /// <summary>L angle: legs Width (horizontal) and Height (vertical), thickness Wall.</summary>
    Angle=2,
    /// <summary>C/U channel: web Height, flanges Width, thickness Wall.</summary>
    Channel=3,
    /// <summary>I/H beam: flange Width, overall Height, flange and web thickness Wall.</summary>
    IBeam=4,
    /// <summary>Flat bar Width × Height (Wall unused).</summary>
    FlatBar=5,
    /// <summary>Round bar of diameter Width (Height and Wall unused).</summary>
    RoundBar=6
}

/// <summary>
/// A weldment structural member: one section swept along a 3D polyline. Each segment is a straight prism of the section,
/// centred on its centroid; at every interior vertex (and at the closing vertex of a closed path) neighbouring segments are
/// mitred on the bisecting plane, so they meet without overlap. The section's height axis follows global Z (global X for
/// vertical segments).
/// </summary>
public sealed record StructuralMemberRecipe(StructuralProfileKind Kind,double Width,double Height,double Wall,
    ImmutableArray<Vector3d> Path,bool Closed=false):GeometryRecipe
{
    public const int MaxPoints=256;
    /// <summary>Rotation of the section about the member axis, in degrees (0 = height axis along global Z).</summary>
    public double RotationDegrees {get;init;}
    public override void Validate()
    {
        if(!Enum.IsDefined(Kind)||Path.IsDefault||Path.Length<2||Path.Length>MaxPoints||Closed&&Path.Length<3)
            throw CadMessage.Failure("Db.StructuralMemberNeedsSectionKind","A structural member needs a section kind and a path of 2–256 points (3 for a closed path).");
        foreach(var p in Path)p.Validate();
        CadGuard.Finite(Width,Height,Wall);
        if(!double.IsFinite(RotationDegrees)||Math.Abs(RotationDegrees)>360)throw CadMessage.Failure("Db.SectionRotationBetween360360","The section rotation must be between −360° and 360°.");
        bool sizes=Kind switch
        {
            StructuralProfileKind.RectangularTube=>Height>1e-4&&Wall>1e-4&&2*Wall<Math.Min(Width,Height),
            StructuralProfileKind.RoundTube=>Height==0&&Wall>1e-4&&2*Wall<Width,
            StructuralProfileKind.Angle=>Height>1e-4&&Wall>1e-4&&Wall<Math.Min(Width,Height),
            StructuralProfileKind.Channel or StructuralProfileKind.IBeam=>Height>1e-4&&Wall>1e-4&&Wall<Width&&2*Wall<Height,
            StructuralProfileKind.FlatBar=>Height>1e-4&&Wall==0,
            _=>Height==0&&Wall==0
        };
        if(!sizes||Width is <= 1e-4 or > 10_000||Height>10_000)throw CadMessage.Failure("Db.SectionSizesOutRangeKind","The section sizes are out of range for this kind.");
        var segments=Segments();
        foreach(var (a,b) in segments)if((b-a).Length<=1e-6)throw CadMessage.Failure("Db.StructuralMemberPathZeroLength","A structural member path has a zero-length segment.");
        for(int i=0;i<segments.Length;i++)
        {
            if(!Closed&&i==segments.Length-1)break;
            var d1=Direction(segments[i]);var d2=Direction(segments[(i+1)%segments.Length]);
            if(d1.Dot(d2)<=-1+1e-9)throw CadMessage.Failure("Db.StructuralMemberPathTurnsBack","A structural member path turns back on itself.");
        }
    }
    /// <summary>Path segments in order (including the closing one for a closed path).</summary>
    public ImmutableArray<(Vector3d Start,Vector3d End)> Segments()=>
        Enumerable.Range(0,Closed?Path.Length:Path.Length-1).Select(i=>(Path[i],Path[(i+1)%Path.Length])).ToImmutableArray();
    public static Vector3d Direction((Vector3d Start,Vector3d End) segment)=>(segment.End-segment.Start).Normalized();
    /// <summary>Section area in mm².</summary>
    public double SectionArea=>Kind switch
    {
        StructuralProfileKind.RectangularTube=>Width*Height-(Width-2*Wall)*(Height-2*Wall),
        StructuralProfileKind.RoundTube=>Math.PI/4*(Width*Width-(Width-2*Wall)*(Width-2*Wall)),
        StructuralProfileKind.Angle=>Width*Wall+(Height-Wall)*Wall,
        StructuralProfileKind.Channel=>Height*Wall+2*(Width-Wall)*Wall,
        StructuralProfileKind.IBeam=>2*Width*Wall+(Height-2*Wall)*Wall,
        StructuralProfileKind.FlatBar=>Width*Height,
        _=>Math.PI/4*Width*Width
    };
    /// <summary>Total centre-line length, which with mitred joints gives the exact volume SectionArea × Length.</summary>
    public double Length=>Segments().Sum(s=>(s.End-s.Start).Length);
}

/// <summary>
/// A fillet weld between two bodies that touch: an equal-leg triangular bead of leg <see cref="Leg"/> is laid in the open corner
/// along every straight or circular edge where a planar face of one body meets a face of the other. The bodies stay in the document;
/// the weld is a separate body.
/// </summary>
public sealed record FilletWeldRecipe(ImmutableArray<GeometryAssetRef> Inputs,double Leg):GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>Inputs.IsDefault?[]:Inputs;
    public override void Validate()
    {
        if(Inputs.IsDefault||Inputs.Length!=2||Inputs[0]==Inputs[1])throw CadMessage.Failure("Db.FilletWeldJoinsExactlyTwo","A fillet weld joins exactly two different bodies.");
        foreach(var input in Inputs)input.Validate();
        if(!double.IsFinite(Leg)||Leg is <= 1e-3 or > 1000)throw CadMessage.Failure("Db.WeldLegBetween0001","The weld leg must be between 0.001 and 1000 mm.");
    }
    /// <summary>Throat thickness a of an equal-leg fillet in a 90° corner (a = z / √2).</summary>
    public double Throat=>Leg/Math.Sqrt(2);
    /// <summary>ISO 2553 style designation, e.g. "a3.5 ◣ z5 ○" (fillet symbol, throat and leg, weld all around).</summary>
    public string Symbol(bool allAround)=>string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"a{Throat:0.##} ◣ z{Leg:0.##}{(allAround?" ○":"")}");
}
