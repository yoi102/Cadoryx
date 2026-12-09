using System.Collections.Immutable;
using Cadoryx.Db.Features;

namespace Cadoryx.Db;

public enum StandardPartKind { HexBolt=0, HexNut=1, Washer=2, SpurGear=3, Rack=4 }

/// <summary>
/// A request for a library part. Size is the metric thread designation (M3–M24) for fasteners.
/// Gears and racks use Module, Teeth, Width (face width) and Bore (gear only, 0 = solid).
/// Length is the bolt shank length. Threads are represented by their nominal diameter (no helical geometry).
/// </summary>
public sealed record StandardPartSpec(StandardPartKind Kind,string Size="M8",double Length=30,double Module=2,int Teeth=20,double Width=10,double Bore=0)
{
    public string DisplayName=>Kind switch
    {
        StandardPartKind.HexBolt=>$"ISO 4017 {Size}×{Length:0.##}",
        StandardPartKind.HexNut=>$"ISO 4032 {Size}",
        StandardPartKind.Washer=>$"ISO 7089 {Size}",
        StandardPartKind.SpurGear=>$"Spur gear m{Module:0.###} z{Teeth}",
        _=>$"Rack m{Module:0.###} ×{Teeth}"
    };
}

/// <summary>Nominal ISO metric coarse dimensions (mm): s across flats, k head height, m nut height, washer d1/d2/h.</summary>
public sealed record MetricFastenerSize(string Name,double D,double AcrossFlats,double HeadHeight,double NutHeight,double WasherInner,double WasherOuter,double WasherThickness);

public static class StandardParts
{
    public static ImmutableArray<MetricFastenerSize> Fasteners {get;}=
    [
        new("M3",3,5.5,2,2.4,3.2,7,0.5),new("M4",4,7,2.8,3.2,4.3,9,0.8),new("M5",5,8,3.5,4.7,5.3,10,1),
        new("M6",6,10,4,5.2,6.4,12,1.6),new("M8",8,13,5.3,6.8,8.4,16,1.6),new("M10",10,16,6.4,8.4,10.5,20,2),
        new("M12",12,18,7.5,10.8,13,24,2.5),new("M16",16,24,10,14.8,17,30,3),new("M20",20,30,12.5,18,21,37,3),
        new("M24",24,36,15,21.5,25,44,4)
    ];
    public static IReadOnlyList<StandardPartKind> Kinds {get;}=Enum.GetValues<StandardPartKind>();
    /// <summary>
    /// 2026-12-09 (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2): the fastener size a hole of this diameter is made for: an ISO 273 close,
    /// normal or loose clearance of a size listed here, or else its coarse tap drill (17.5 mm is the M16 normal clearance before it is the
    /// M20 tap drill, 21 mm the M20 close clearance before the M24 tap drill). Null when the diameter is neither.
    /// </summary>
    public static string? SizeForHole(double diameterMm)
    {
        const double tolerance=1e-6;
        foreach(var size in Fasteners)
            if(ClearanceCatalogs.All.FirstOrDefault(c=>c.Catalog==ClearanceCatalogs.Metric&&c.Size==size.Name) is {} clearance&&
                new[]{clearance.CloseMm,clearance.NormalMm,clearance.LooseMm}.Any(d=>Math.Abs(d-diameterMm)<=tolerance))return size.Name;
        foreach(var size in Fasteners)
            if(ThreadCatalogs.All.FirstOrDefault(t=>t.Catalog==ThreadCatalogs.Metric&&t.Size==size.Name) is {PilotMm:{} drill}&&Math.Abs(drill-diameterMm)<=tolerance)
                return size.Name;
        return null;
    }

    public static MetricFastenerSize Fastener(string size)=>Fasteners.FirstOrDefault(f=>string.Equals(f.Name,size,StringComparison.OrdinalIgnoreCase))
        ??throw CadMessage.Failure("Db.UnknownMetricSizeUse",$"Unknown metric size '{size}'. Use one of {string.Join(", ",Fasteners.Select(f=>f.Name))}.",size,string.Join(", ",Fasteners.Select(f=>f.Name)));

    public static void Validate(StandardPartSpec spec)
    {
        if(spec is null||!Enum.IsDefined(spec.Kind))throw CadMessage.Failure("Db.ChooseStandardPartKind","Choose a standard part kind.");
        switch(spec.Kind)
        {
            case StandardPartKind.HexBolt:
                _=Fastener(spec.Size);
                if(!double.IsFinite(spec.Length)||spec.Length is < 2 or > 1000)throw CadMessage.Failure("Db.BoltLength21000Mm","Bolt length must be 2 to 1000 mm.");
                break;
            case StandardPartKind.HexNut or StandardPartKind.Washer:_=Fastener(spec.Size);break;
            default:
                if(!double.IsFinite(spec.Module)||spec.Module is < 0.1 or > 50||!double.IsFinite(spec.Width)||spec.Width is <= 0 or > 2000)
                    throw CadMessage.Failure("Db.Module0150Mm","Module must be 0.1 to 50 mm and the face width positive.");
                if(spec.Kind==StandardPartKind.SpurGear&&(spec.Teeth is < 8 or > 200||!double.IsFinite(spec.Bore)||spec.Bore<0||
                    spec.Bore>=2*(spec.Module*spec.Teeth/2-1.25*spec.Module)*0.9))
                    throw CadMessage.Failure("Db.SpurGearNeeds8200","A spur gear needs 8 to 200 teeth and a bore well inside its root circle.");
                if(spec.Kind==StandardPartKind.Rack&&spec.Teeth is < 1 or > 1000)throw CadMessage.Failure("Db.RackNeeds11000Teeth","A rack needs 1 to 1000 teeth.");
                break;
        }
    }

    /// <summary>Recipes in part coordinates; more than one recipe means the bodies are fused into one.</summary>
    public static ImmutableArray<GeometryRecipe> Recipes(StandardPartSpec spec)
    {
        Validate(spec);
        switch(spec.Kind)
        {
            case StandardPartKind.HexBolt:
            {
                var f=Fastener(spec.Size);
                return [new ExtrudeRecipe(new SketchProfile(Hexagon(f.AcrossFlats)),f.HeadHeight,RigidTransform3d.Identity),
                        new CylinderRecipe(f.D/2,spec.Length,RigidTransform3d.Translate(0,0,-spec.Length))];
            }
            case StandardPartKind.HexNut:
            {
                var f=Fastener(spec.Size);
                return [new ExtrudeRecipe(new SketchProfile(Hexagon(f.AcrossFlats),Holes:[new(new(0,0),f.D/2)]),f.NutHeight,RigidTransform3d.Identity)];
            }
            case StandardPartKind.Washer:
            {
                var f=Fastener(spec.Size);
                return [new ExtrudeRecipe(SketchProfile.FromCircle(new(0,0),f.WasherOuter/2) with{Holes=[new(new(0,0),f.WasherInner/2)]},f.WasherThickness,RigidTransform3d.Identity)];
            }
            case StandardPartKind.SpurGear:
            {
                var outline=GearOutline(spec.Module,spec.Teeth);
                var profile=spec.Bore>0?new SketchProfile(outline,Holes:[new(new(0,0),spec.Bore/2)]):new SketchProfile(outline);
                return [new ExtrudeRecipe(profile,spec.Width,RigidTransform3d.Identity)];
            }
            default:
                return [new ExtrudeRecipe(new SketchProfile(RackOutline(spec.Module,spec.Teeth)),spec.Width,RigidTransform3d.Identity)];
        }
    }

    public static ImmutableArray<Point2d> Hexagon(double acrossFlats)
    {
        double r=acrossFlats/Math.Sqrt(3);
        return [..Enumerable.Range(0,6).Select(i=>new Point2d(r*Math.Cos(Math.PI/3*i),r*Math.Sin(Math.PI/3*i)))];
    }

    /// <summary>Involute spur gear outline (20° pressure angle, addendum m, dedendum 1.25m), counter-clockwise.</summary>
    public static ImmutableArray<Point2d> GearOutline(double module,int teeth,double pressureAngleDegrees=20)
    {
        double alpha=pressureAngleDegrees*Math.PI/180,r=module*teeth/2,rb=r*Math.Cos(alpha),ra=r+module,rf=r-1.25*module;
        static double Inv(double a)=>Math.Tan(a)-a;
        double half=Math.PI/(2*teeth)+Inv(alpha);
        double start=Math.Max(rb,rf);
        double Phi(double rho)=>half-Inv(Math.Acos(Math.Min(1,rb/rho)));
        if(Phi(ra)<=1e-6)throw CadMessage.Failure("Db.TeethWouldPointedUseMore","The teeth would be pointed; use more teeth.");
        const int flank=8,tip=3,root=4;
        var points=new List<Point2d>();
        Point2d P(double rho,double theta)=>new(rho*Math.Cos(theta),rho*Math.Sin(theta));
        double pitch=2*Math.PI/teeth;
        for(int i=0;i<teeth;i++)
        {
            double c=i*pitch;
            if(rf<start)points.Add(P(rf,c-Phi(start)));
            for(int k=0;k<=flank;k++){double rho=start+(ra-start)*k/flank;points.Add(P(rho,c-Phi(rho)));}
            for(int k=1;k<tip;k++){double a=c-Phi(ra)+2*Phi(ra)*k/tip;points.Add(P(ra,a));}
            for(int k=flank;k>=0;k--){double rho=start+(ra-start)*k/flank;points.Add(P(rho,c+Phi(rho)));}
            if(rf<start)points.Add(P(rf,c+Phi(start)));
            double from=c+Phi(start),to=c+pitch-Phi(start);
            if(to<=from)throw CadMessage.Failure("Db.ToothCountTooHighPressure","The tooth count is too high for this pressure angle; the root gap closes.");
            for(int k=1;k<root;k++)points.Add(P(rf,from+(to-from)*k/root));
        }
        return [..points];
    }

    /// <summary>Straight-flank rack (20°), pitch line at y = 0, base 2·m below the root line, counter-clockwise.</summary>
    public static ImmutableArray<Point2d> RackOutline(double module,int teeth,double pressureAngleDegrees=20)
    {
        double p=Math.PI*module,ha=module,hf=1.25*module,t=Math.Tan(pressureAngleDegrees*Math.PI/180);
        double baseY=-hf-2*module;
        var points=new List<Point2d>{new(0,baseY),new(teeth*p,baseY)};
        for(int i=teeth-1;i>=0;i--)
        {
            double c=i*p+p/2;
            // Pitch-line tooth thickness is p/2; flanks lean by tan(α).
            points.Add(new(c+p/4+hf*t,-hf));points.Add(new(c+p/4-ha*t,ha));points.Add(new(c-p/4+ha*t,ha));points.Add(new(c-p/4-hf*t,-hf));
        }
        // Close the root at both ends.
        points.Insert(2,new(teeth*p,-hf));points.Add(new(0,-hf));
        return [..points.Distinct()];
    }
}
