using System.Globalization;
using System.Text.Json.Serialization;

namespace Cadoryx.Db.Features;

public enum ThreadHand { Right=0,Left=1 }
public enum ThreadHoleRepresentation { Symbolic=0,Modeled=1 }
/// <summary>
/// Explicit thread intent; symbolic intent does not add helical faces to the BRep. 2026-12-09 (docs/CAD_WORKFLOW_COMPARISON.md 5.5
/// step 2): a size of the newer tables (<see cref="ThreadCatalogs"/>: ISO metric coarse and fine, UNC/UNF, pipe threads) names its
/// <see cref="Catalog"/> and <see cref="Size"/> and leaves <see cref="NominalMm"/> zero; without a catalog the record is the common
/// metric coarse M3–M16 thread of <see cref="MetricThreadHoles"/>, read and recomputed as before.
/// </summary>
public sealed record MetricThreadSpec(int NominalMm,double PitchMm,ThreadHand Hand=ThreadHand.Right,
    bool Through=true,double DepthMm=0,ThreadHoleRepresentation Representation=ThreadHoleRepresentation.Symbolic,string? Profile=null)
{
    /// <summary>The newer table of the size (<see cref="ThreadCatalogs.Metric"/>, <see cref="ThreadCatalogs.Inch"/> or <see cref="ThreadCatalogs.Pipe"/>).</summary>
    public string? Catalog {get;init;}
    /// <summary>The size in <see cref="Catalog"/>, which is also its designation ("M8x1", "1/4-20 UNC", "G 1/2").</summary>
    public string? Size {get;init;}
    /// <summary>The catalog row of a newer size; null for the common metric coarse table.</summary>
    [JsonIgnore] public ThreadSize? Entry=>Catalog is null?null:ThreadCatalogs.Find(Catalog,Size??"");
    [JsonIgnore] public double MajorDiameterMm=>Entry?.MajorMm??NominalMm;
    /// <summary>The tap drill (for a tapered thread the pilot's diameter at the opening).</summary>
    [JsonIgnore] public double PilotDiameterMm=>Entry is {} entry?entry.PilotMm??throw CadMessage.Failure("Db.ThreadSizeShaftOnly","This thread size is for shafts only; choose an internal size.")
        :MetricThreadHoles.Size(NominalMm).PilotDiameterMm;
    /// <summary>Rc and NPT: the pilot narrows 1:16 on the diameter from its opening.</summary>
    [JsonIgnore] public bool Tapered=>Entry?.Tapered==true;
    public void Validate()
    {
        if(Catalog is not null||Size is not null)
        {
            ThreadCatalogs.TryFind(Catalog,Size,out var entry);
            if(entry is null||NominalMm!=0||!Enum.IsDefined(Hand)||!Enum.IsDefined(Representation)||!double.IsFinite(PitchMm)||Math.Abs(PitchMm-entry.PitchMm)>1e-12||
                !double.IsFinite(DepthMm)||(Through?DepthMm!=0:DepthMm is <=1e-6 or >1_000_000)||
                (Representation==ThreadHoleRepresentation.Symbolic?Profile is not null:!entry.CanModel||Profile is not (MetricThreadHoles.ModeledProfile or MetricThreadHoles.ExternalProfile))||
                Representation==ThreadHoleRepresentation.Modeled&&!Through&&(DepthMm<PitchMm||DepthMm/PitchMm>64))
                throw CadMessage.Failure("Db.InvalidCatalogThread","Invalid thread specification for its catalog size.");
            return;
        }
        var size=MetricThreadHoles.Size(NominalMm);
        if(!Enum.IsDefined(Hand)||!Enum.IsDefined(Representation)||!double.IsFinite(PitchMm)||Math.Abs(PitchMm-size.PitchMm)>1e-12||
            !double.IsFinite(DepthMm)||(Through?DepthMm!=0:DepthMm is <=1e-6 or >1_000_000)||
            (Representation==ThreadHoleRepresentation.Symbolic?Profile is not null:Profile!=MetricThreadHoles.ModeledProfile)||
            Representation==ThreadHoleRepresentation.Modeled&&!Through&&(DepthMm<PitchMm||DepthMm/PitchMm>64))
            throw CadMessage.Failure("Db.InvalidCommonMetricCoarseThread","Invalid common metric coarse thread specification.");
    }
    public void ValidateForHole(double pilotDiameter,bool holeThrough,double holeDepth,HoleHead head,MetricClearanceSpec? clearance,double toleranceMm=1e-10)
    {
        Validate();
        if(Entry is {Internal:false}||Profile==MetricThreadHoles.ExternalProfile)
            throw CadMessage.Failure("Db.ThreadSizeShaftOnly","This thread size is for shafts only; choose an internal size.");
        if(!double.IsFinite(toleranceMm)||toleranceMm is <0 or >1e-6||!double.IsFinite(pilotDiameter)||!double.IsFinite(holeDepth)||(holeThrough?holeDepth!=0:holeDepth is <=1e-6 or >1_000_000)||
            clearance is not null||head!=HoleHead.Plain||Math.Abs(pilotDiameter-PilotDiameterMm)>toleranceMm||
            Through!=holeThrough||!Through&&DepthMm>holeDepth+toleranceMm)
            throw CadMessage.Failure("Db.ThreadIntentRequiresExplicitPlain","Thread intent requires its explicit plain pilot hole, matching through mode and sufficient drilled depth.");
    }
    public string Designation=>(Catalog is not null?Size??"":
        "M"+NominalMm.ToString(CultureInfo.InvariantCulture)+" x "+PitchMm.ToString("0.###",CultureInfo.InvariantCulture))+(Hand==ThreadHand.Left?" LH":"");
}
public readonly record struct MetricThreadSize(int NominalMm,double PitchMm,double PilotDiameterMm);
/// <summary>Versioned common workshop pilot choices. Not a complete standards or tolerance-compliance catalog.</summary>
public static class MetricThreadHoles
{
    public const string Catalog="metric-coarse-thread-pilot-common-v1";
    public const string ModeledProfile="metric-basic-60-internal-v1";
    /// <summary>2026-12-09: the same 60° basic profile (ISO 68-1, ASME B1.1) cut from a shaft by a thread feature.</summary>
    public const string ExternalProfile="iso-basic-60-external-v1";
    private static readonly MetricThreadSize[] Values=[new(3,.5,2.5),new(4,.7,3.3),new(5,.8,4.2),new(6,1,5),
        new(8,1.25,6.8),new(10,1.5,8.5),new(12,1.75,10.2),new(16,2,14)];
    public static IReadOnlyList<MetricThreadSize> Sizes=>Array.AsReadOnly(Values);
    public static MetricThreadSize Size(int nominal)=>Values.SingleOrDefault(s=>s.NominalMm==nominal) is {NominalMm:>0} size?size:
        throw CadMessage.Failure("Db.UnsupportedCommonMetricCoarseThread","Unsupported common metric coarse thread size.");
    public static MetricThreadSpec Create(int nominal,ThreadHand hand=ThreadHand.Right,bool through=true,double depthMm=0,
        ThreadHoleRepresentation representation=ThreadHoleRepresentation.Symbolic)
    {
        var spec=new MetricThreadSpec(nominal,Size(nominal).PitchMm,hand,through,depthMm,representation,
            representation==ThreadHoleRepresentation.Modeled?ModeledProfile:null);spec.Validate();return spec;
    }
    /// <summary>
    /// A size of the newer tables. A coarse metric size that the common table also has (M3–M16 but M14) is written in that table's
    /// form, so that a file that needs nothing else newer stays readable by the previous release.
    /// </summary>
    public static MetricThreadSpec Create(ThreadSize size,ThreadHand hand=ThreadHand.Right,bool through=true,double depthMm=0,
        ThreadHoleRepresentation representation=ThreadHoleRepresentation.Symbolic,bool external=false)
    {
        if(!external&&size.Series==ThreadSeries.MetricCoarse&&Values.FirstOrDefault(v=>v.NominalMm==size.MajorMm) is {NominalMm:>0} common&&
            Math.Abs(common.PilotDiameterMm-(size.PilotMm??0))<1e-12)
            return Create(common.NominalMm,hand,through,depthMm,representation);
        var spec=new MetricThreadSpec(0,size.PitchMm,hand,through,depthMm,representation,
            representation==ThreadHoleRepresentation.Modeled?external?ExternalProfile:ModeledProfile:null){Catalog=size.Catalog,Size=size.Size};
        spec.Validate();return spec;
    }
    /// <summary>The catalog row of any thread, the common metric coarse ones included.</summary>
    public static ThreadSize Row(MetricThreadSpec spec)=>spec.Entry??ThreadCatalogs.Find(ThreadCatalogs.Metric,"M"+spec.NominalMm.ToString(CultureInfo.InvariantCulture));
}
