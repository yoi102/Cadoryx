using System.Collections.Immutable;
using System.Globalization;

namespace Cadoryx.Db.Features;

/// <summary>
/// The standard chosen first in the hole tool (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2; SOLIDWORKS Hole Wizard
/// <c>swWzdHoleStandards_e</c>): ISO metric, Unified inch (ANSI inch) or pipe threads.
/// </summary>
public enum HoleStandard { IsoMetric=0, UnifiedInch=1, Pipe=2 }
/// <summary>The thread series of a size. G, Rp, Rc and R have the 55° Whitworth form; the others the 60° form.</summary>
public enum ThreadSeries { MetricCoarse=0, MetricFine=1, Unc=2, Unf=3, G=4, Rp=5, Rc=6, R=7, Npt=8 }

/// <summary>
/// One thread size. Lengths are mm; inch values are converted with exactly 25.4 mm per inch. <see cref="Size"/> is both the key and
/// the designation written in callouts ("M8", "M8x1", "1/4-20 UNC", "G 1/2", "1/2-14 NPT"). <see cref="PilotMm"/> is the tap drill of a
/// straight thread, and for a tapered thread (Rc, NPT) the pilot's diameter at the opening, from which it narrows 1:16 on the diameter;
/// null for R, which is an external thread only.
/// </summary>
public sealed record ThreadSize(string Catalog,string Size,ThreadSeries Series,double MajorMm,double PitchMm,double? PilotMm)
{
    public HoleStandard Standard=>Series switch{ThreadSeries.MetricCoarse or ThreadSeries.MetricFine=>HoleStandard.IsoMetric,
        ThreadSeries.Unc or ThreadSeries.Unf=>HoleStandard.UnifiedInch,_=>HoleStandard.Pipe};
    /// <summary>Rc, R and NPT narrow 1:16 on the diameter.</summary>
    public bool Tapered=>Series is ThreadSeries.Rc or ThreadSeries.R or ThreadSeries.Npt;
    /// <summary>Whether a hole can carry it (R is external only).</summary>
    public bool Internal=>Series!=ThreadSeries.R;
    /// <summary>Whether a shaft can carry it (Rp and Rc are internal only).</summary>
    public bool External=>Series is not (ThreadSeries.Rp or ThreadSeries.Rc);
    /// <summary>
    /// Whether the thread may be modeled: the ISO metric and Unified threads share the 60° basic profile (ISO 68-1, ASME B1.1) that
    /// the modeled tools sweep along an exact helix. Pipe threads are symbolic only: G, Rp, Rc and R have the rounded 55° Whitworth
    /// form, and a tapered thread would need its profile swept along a helix on a cone, which the sweep does not keep in the axial
    /// plane, so the result would not be the standard form.
    /// </summary>
    public bool CanModel=>Series is ThreadSeries.MetricCoarse or ThreadSeries.MetricFine or ThreadSeries.Unc or ThreadSeries.Unf;
    /// <summary>The basic minor diameter of the 60° form (5H/8 below the major on each side), or of the 55° form (0.640327 P on each side).</summary>
    public double BasicMinorMm=>Series is ThreadSeries.G or ThreadSeries.Rp or ThreadSeries.Rc or ThreadSeries.R?
        MajorMm-2*0.640327*PitchMm:Series==ThreadSeries.Npt?MajorMm-1.6*PitchMm:MajorMm-5*Math.Sqrt(3)/8*PitchMm;
}

/// <summary>
/// Versioned thread tables (2026-12-09). Common workshop choices, not a tolerance-compliance catalog: a tap drill is the usual drill
/// for the size, not a class of fit. Every value was checked against FreeCAD 1.1 (<c>lib/_PartDesign.pyd</c>, the thread tables of
/// <c>PartDesign::Hole</c>) and SOLIDWORKS 2025 (Toolbox <c>swbrowser.sldedb</c>, tables <c>ISO_DATA_HW_TapDrills</c>,
/// <c>ISO_DATA_HW_TappedHole</c>, <c>AI_DATA_HW_TapDrills</c>, <c>AI_DATA_HW_TappedHole</c>, <c>ISO_DATA_HW_PipeTapDrills</c>,
/// <c>ISO_DATA_HW_StraightPipeTap</c> and <c>AI_DATA_HW_PipeTapDrills</c>, read only); the values not confirmed by both are listed
/// with each table. A file stores the catalog name with each size, so a later table with other values gets a new name.
/// </summary>
public static class ThreadCatalogs
{
    /// <summary>
    /// ISO metric threads (ISO 261/262): coarse M1.6–M64 and the fine pitches ISO 262 selects from M8 to M64; tap drills as ISO 2306
    /// (nominal minus pitch, FreeCAD's table). FreeCAD agrees on every size. SOLIDWORKS agrees except M10x1.25 and M12x1.25 (it drills
    /// 8.8 and 10.8 where 8.75 and 10.75 are kept), and its rows "M18", "M33", "M39", "M45", "M60" without a pitch, which give fine-pitch
    /// drills (its rows with the coarse pitch agree); SOLIDWORKS has no M18x1.5, M33x2, M45x3, M52x4 or M60x4 drill to compare.
    /// </summary>
    public const string Metric="iso-metric-thread-tap-drill-common-v1";
    /// <summary>
    /// Unified inch threads (ASME B1.1): UNC and UNF from #2 to 1", with the usual number, letter or fraction tap drill (75 % thread).
    /// SOLIDWORKS (<c>AI_DATA_HW_TapDrills</c>) agrees on every major diameter, pitch and drill to its four decimals. FreeCAD agrees on
    /// the diameters and pitches but lists metric drills instead (up to 0.17 mm apart), so the drills are confirmed by SOLIDWORKS only.
    /// </summary>
    public const string Inch="unified-inch-thread-tap-drill-common-v1";
    /// <summary>
    /// Pipe threads 1/16 to 2: G (ISO 228-1, parallel), Rp, Rc and R (ISO 7-1; Rc and R taper 1:16) and NPT (ASME B1.20.1, taper 1:16).
    /// Major diameters and pitches agree with FreeCAD and SOLIDWORKS. G and Rp tap drills are FreeCAD's (SOLIDWORKS has none; Rp uses
    /// the G drill, not checked separately). The Rc pilot opens at the ISO 7-1 minor diameter at the gauge plane, computed as the
    /// major minus 2 × 0.640327 P; SOLIDWORKS's minor column agrees except three entries with a mistyped digit (1/8, 1/2, 2), its Rc
    /// drills are inconsistent (smaller, and above the minor at 1 1/2) and FreeCAD has no Rc table, so the Rc pilots are not
    /// confirmed by a second table. The NPT pilot opens at SOLIDWORKS's taper-reamed tap drill; FreeCAD lists no NPT drill, so these
    /// are confirmed by SOLIDWORKS only.
    /// </summary>
    public const string Pipe="pipe-thread-tap-drill-common-v1";
    public const double Inch25=25.4;
    private static double In(double inches)=>inches*Inch25;
    private static ThreadSize M(string size,double d,double p,double drill,bool fine=false)=>new(Metric,size,fine?ThreadSeries.MetricFine:ThreadSeries.MetricCoarse,d,p,drill);
    private static ThreadSize U(string size,ThreadSeries series,double major,int tpi,double drill)=>new(Inch,size+(series==ThreadSeries.Unc?" UNC":" UNF"),series,In(major),In(1.0/tpi),In(drill));
    private static readonly ImmutableArray<ThreadSize> MetricSizes=
    [
        M("M1.6",1.6,.35,1.25),M("M2",2,.4,1.6),M("M2.5",2.5,.45,2.05),M("M3",3,.5,2.5),M("M3.5",3.5,.6,2.9),M("M4",4,.7,3.3),
        M("M5",5,.8,4.2),M("M6",6,1,5),M("M8",8,1.25,6.8),M("M10",10,1.5,8.5),M("M12",12,1.75,10.2),M("M14",14,2,12),M("M16",16,2,14),
        M("M18",18,2.5,15.5),M("M20",20,2.5,17.5),M("M22",22,2.5,19.5),M("M24",24,3,21),M("M27",27,3,24),M("M30",30,3.5,26.5),
        M("M33",33,3.5,29.5),M("M36",36,4,32),M("M39",39,4,35),M("M42",42,4.5,37.5),M("M45",45,4.5,40.5),M("M48",48,5,43),
        M("M52",52,5,47),M("M56",56,5.5,50.5),M("M60",60,5.5,54.5),M("M64",64,6,58),
        M("M8x1",8,1,7,true),M("M10x1",10,1,9,true),M("M10x1.25",10,1.25,8.75,true),M("M12x1.25",12,1.25,10.75,true),M("M12x1.5",12,1.5,10.5,true),
        M("M14x1.5",14,1.5,12.5,true),M("M16x1.5",16,1.5,14.5,true),M("M18x1.5",18,1.5,16.5,true),M("M18x2",18,2,16,true),
        M("M20x1.5",20,1.5,18.5,true),M("M20x2",20,2,18,true),M("M22x1.5",22,1.5,20.5,true),M("M22x2",22,2,20,true),M("M24x2",24,2,22,true),
        M("M27x2",27,2,25,true),M("M30x2",30,2,28,true),M("M33x2",33,2,31,true),M("M36x3",36,3,33,true),M("M39x3",39,3,36,true),
        M("M42x3",42,3,39,true),M("M45x3",45,3,42,true),M("M48x3",48,3,45,true),M("M52x4",52,4,48,true),M("M56x4",56,4,52,true),
        M("M60x4",60,4,56,true),M("M64x4",64,4,60,true)
    ];
    // Drills: numbers #50 .070, #47 .0785, #45 .082, #43 .089, #42 .0935, #38 .1015, #37 .104, #36 .1065, #33 .113, #29 .136, #25 .1495,
    // #21 .159, #16 .177, #14 .182, #7 .201, #3 .213; letters F .257, I .272, Q .332, U .368; the rest exact fractions.
    private static readonly ImmutableArray<ThreadSize> InchSizes=
    [
        U("#2-56",ThreadSeries.Unc,.086,56,.070),U("#3-48",ThreadSeries.Unc,.099,48,.0785),U("#4-40",ThreadSeries.Unc,.112,40,.089),
        U("#5-40",ThreadSeries.Unc,.125,40,.1015),U("#6-32",ThreadSeries.Unc,.138,32,.1065),U("#8-32",ThreadSeries.Unc,.164,32,.136),
        U("#10-24",ThreadSeries.Unc,.190,24,.1495),U("#12-24",ThreadSeries.Unc,.216,24,.177),U("1/4-20",ThreadSeries.Unc,.25,20,.201),
        U("5/16-18",ThreadSeries.Unc,.3125,18,.257),U("3/8-16",ThreadSeries.Unc,.375,16,5/16.0),U("7/16-14",ThreadSeries.Unc,.4375,14,.368),
        U("1/2-13",ThreadSeries.Unc,.5,13,27/64.0),U("9/16-12",ThreadSeries.Unc,.5625,12,31/64.0),U("5/8-11",ThreadSeries.Unc,.625,11,17/32.0),
        U("3/4-10",ThreadSeries.Unc,.75,10,21/32.0),U("7/8-9",ThreadSeries.Unc,.875,9,49/64.0),U("1-8",ThreadSeries.Unc,1,8,7/8.0),
        U("#2-64",ThreadSeries.Unf,.086,64,.070),U("#3-56",ThreadSeries.Unf,.099,56,.082),U("#4-48",ThreadSeries.Unf,.112,48,.0935),
        U("#5-44",ThreadSeries.Unf,.125,44,.104),U("#6-40",ThreadSeries.Unf,.138,40,.113),U("#8-36",ThreadSeries.Unf,.164,36,.136),
        U("#10-32",ThreadSeries.Unf,.190,32,.159),U("#12-28",ThreadSeries.Unf,.216,28,.182),U("1/4-28",ThreadSeries.Unf,.25,28,.213),
        U("5/16-24",ThreadSeries.Unf,.3125,24,.272),U("3/8-24",ThreadSeries.Unf,.375,24,.332),U("7/16-20",ThreadSeries.Unf,.4375,20,25/64.0),
        U("1/2-20",ThreadSeries.Unf,.5,20,29/64.0),U("9/16-18",ThreadSeries.Unf,.5625,18,33/64.0),U("5/8-18",ThreadSeries.Unf,.625,18,37/64.0),
        U("3/4-16",ThreadSeries.Unf,.75,16,11/16.0),U("7/8-14",ThreadSeries.Unf,.875,14,13/16.0),U("1-12",ThreadSeries.Unf,1,12,59/64.0)
    ];
    private static IEnumerable<ThreadSize> PipeRows()
    {
        // Size, major (mm, ISO 228-1 / ISO 7-1), threads per inch, G tap drill (FreeCAD), NPT outside diameter (in), NPT threads per
        // inch, NPT taper-reamed tap drill (in, SOLIDWORKS).
        (string Size,double Major,int Tpi,double GDrill,double NptOd,double NptTpi,double NptDrill)[] rows=
        [
            ("1/16",7.723,28,6.6,.3125,27,.242),("1/8",9.728,28,8.8,.405,27,.332),("1/4",13.157,19,11.8,.54,18,.438),
            ("3/8",16.662,19,15.25,.675,18,.562),("1/2",20.955,14,19,.84,14,.703),("3/4",26.441,14,24.5,1.05,14,.906),
            ("1",33.249,11,30.75,1.315,11.5,1.141),("1 1/4",41.910,11,39.5,1.66,11.5,1.484),("1 1/2",47.803,11,45.5,1.9,11.5,1.719),
            ("2",59.614,11,57,2.375,11.5,2.188)
        ];
        foreach(var r in rows)
        {
            double pitch=In(1.0/r.Tpi);
            yield return new(Pipe,"G "+r.Size,ThreadSeries.G,r.Major,pitch,r.GDrill);
            yield return new(Pipe,"Rp "+r.Size,ThreadSeries.Rp,r.Major,pitch,r.GDrill);
            yield return new(Pipe,"Rc "+r.Size,ThreadSeries.Rc,r.Major,pitch,Math.Round(r.Major-2*0.640327*pitch,3));
            yield return new(Pipe,"R "+r.Size,ThreadSeries.R,r.Major,pitch,null);
            yield return new(Pipe,r.Size+"-"+r.NptTpi.ToString("0.#",CultureInfo.InvariantCulture)+" NPT",ThreadSeries.Npt,In(r.NptOd),In(1/r.NptTpi),In(r.NptDrill));
        }
    }
    private static readonly ImmutableArray<ThreadSize> PipeSizes=[..PipeRows()];
    public static ImmutableArray<ThreadSize> All {get;}=[..MetricSizes,..InchSizes,..PipeSizes];
    public static IEnumerable<ThreadSize> Of(HoleStandard standard)=>All.Where(s=>s.Standard==standard);
    public static ThreadSize Find(string catalog,string size)=>All.FirstOrDefault(s=>s.Catalog==catalog&&s.Size==size)??
        throw CadMessage.Failure("Db.UnknownThreadCatalogSize",$"The thread size {size} is not in the catalog {catalog}.",size,catalog);
    public static bool TryFind(string? catalog,string? size,out ThreadSize found)
    {found=All.FirstOrDefault(s=>s.Catalog==catalog&&s.Size==size)!;return found is not null;}
    /// <summary>The straight threads a cylindrical face of this diameter can carry: by its major diameter on a shaft, by its tap drill in a hole.</summary>
    public static IEnumerable<ThreadSize> Fitting(double diameterMm,bool external)=>All.Where(s=>!s.Tapered&&(external?s.External:s.Internal)&&
        Math.Abs(ThreadFeatureRecipe.FaceDiameter(s,external)-diameterMm)<=ThreadFeatureRecipe.DiameterTolerance);
}

/// <summary>One clearance size: the hole diameters for a close, a normal and a loose fit.</summary>
public sealed record ClearanceSize(string Catalog,string Size,HoleStandard Standard,double NominalMm,double CloseMm,double NormalMm,double LooseMm)
{
    public double Diameter(ClearanceFit fit)=>fit switch{ClearanceFit.Close=>CloseMm,ClearanceFit.Normal=>NormalMm,ClearanceFit.Loose=>LooseMm,
        _=>throw CadMessage.Failure("Db.UnsupportedCommonMetricClearanceDesignation","Unsupported common metric clearance designation.")};
}

/// <summary>Versioned clearance hole tables (2026-12-09). Common workshop choices, not a tolerance-compliance catalog.</summary>
public static class ClearanceCatalogs
{
    /// <summary>
    /// ISO 273 fine, medium and coarse series as close, normal and loose, M1.6–M64. FreeCAD (<c>PartDesign::Hole</c>'s metric table)
    /// agrees on every value; SOLIDWORKS (<c>ISO_DATA_HW_ScrewClearances</c>) agrees except the loose M12, M14 and M16 (15, 17 and 19
    /// there, 14.5, 16.5 and 18.5 here and in ISO 273) and has no M60. M3–M16 equal the older common catalog.
    /// </summary>
    public const string Metric="iso-273-clearance-common-v1";
    /// <summary>
    /// Inch clearance holes #2 to 1": SOLIDWORKS's close, normal and loose drills (<c>AI_DATA_HW_ScrewClearances</c>; close and normal are
    /// the usual close-fit and free-fit drills). FreeCAD instead lists ASME B18.2.8 values rounded to 0.1 mm, one drill step larger
    /// (its close is about this normal, its normal about this loose), so only SOLIDWORKS confirms these; FreeCAD has no #12 or 9/16.
    /// </summary>
    public const string Inch="inch-clearance-common-v1";
    private static double In(double inches)=>inches*ThreadCatalogs.Inch25;
    private static ClearanceSize M(double d,double close,double normal,double loose)=>
        new(Metric,"M"+d.ToString("0.#",CultureInfo.InvariantCulture),HoleStandard.IsoMetric,d,close,normal,loose);
    private static ClearanceSize U(string size,double d,double close,double normal,double loose)=>
        new(Inch,size,HoleStandard.UnifiedInch,In(d),In(close),In(normal),In(loose));
    public static ImmutableArray<ClearanceSize> All {get;}=
    [
        M(1.6,1.7,1.8,2),M(2,2.2,2.4,2.6),M(2.5,2.7,2.9,3.1),M(3,3.2,3.4,3.6),M(3.5,3.7,3.9,4.2),M(4,4.3,4.5,4.8),M(5,5.3,5.5,5.8),
        M(6,6.4,6.6,7),M(8,8.4,9,10),M(10,10.5,11,12),M(12,13,13.5,14.5),M(14,15,15.5,16.5),M(16,17,17.5,18.5),M(18,19,20,21),
        M(20,21,22,24),M(22,23,24,26),M(24,25,26,28),M(27,28,30,32),M(30,31,33,35),M(33,34,36,38),M(36,37,39,42),M(39,40,42,45),
        M(42,43,45,48),M(45,46,48,52),M(48,50,52,56),M(52,54,56,62),M(56,58,62,66),M(60,62,66,70),M(64,66,70,74),
        U("#2",.086,.089,.096,.1065),U("#3",.099,.104,.110,.120),U("#4",.112,.116,.1285,.136),U("#5",.125,.1285,.136,.154),
        U("#6",.138,.144,.1495,.1695),U("#8",.164,.1695,.177,.1935),U("#10",.190,.196,.201,.221),U("#12",.216,.221,.228,.246),
        U("1/4",.25,.257,.266,9/32.0),U("5/16",.3125,.323,.332,11/32.0),U("3/8",.375,.386,.397,13/32.0),
        U("7/16",.4375,29/64.0,15/32.0,31/64.0),U("1/2",.5,33/64.0,17/32.0,35/64.0),U("9/16",.5625,37/64.0,19/32.0,39/64.0),
        U("5/8",.625,41/64.0,21/32.0,43/64.0),U("3/4",.75,49/64.0,25/32.0,51/64.0),U("7/8",.875,57/64.0,29/32.0,59/64.0),
        U("1",1,1+1/64.0,1+1/32.0,1+3/64.0)
    ];
    public static IEnumerable<ClearanceSize> Of(HoleStandard standard)=>All.Where(s=>s.Standard==standard);
    public static ClearanceSize Find(string catalog,string size)=>All.FirstOrDefault(s=>s.Catalog==catalog&&s.Size==size)??
        throw CadMessage.Failure("Db.UnknownClearanceCatalogSize",$"The clearance size {size} is not in the catalog {catalog}.",size,catalog);
}

/// <summary>A counterbore or countersink for one fastener and size.</summary>
public sealed record FastenerSeatSize(string Fastener,string Size,HoleHead Head,double DiameterMm,double DepthMm,double AngleDegrees);

/// <summary>
/// Versioned fastener seats (2026-12-09), the counterbores and countersinks the SOLIDWORKS Hole Wizard fills in from the chosen fastener.
/// Values are FreeCAD 1.1's (<c>data/Mod/PartDesign/Resources/Hole/iso4762.json</c>, <c>iso10642.json</c>, <c>iso7046.json</c>). Common
/// workshop choices, not a tolerance-compliance catalog. Checked against SOLIDWORKS's head sizes (Toolbox <c>iso.sldedb</c>, tables
/// <c>SHCS_HEX</c>, <c>FHCS_HEX</c>, <c>FHMS_CR</c>): every ISO 4762 counterbore is wider and deeper than the head it lists (SOLIDWORKS's own
/// counterbore column is narrower, 1.1 times the head), every ISO 10642 countersink is at least its head diameter, and the ISO 7046
/// countersinks equal its head diameters. SOLIDWORKS has no ISO 4762 M3.5, M14, M18, M22, M33, M42, M48, M56 or M64, no ISO 10642 M2,
/// M2.5 or M14 and no ISO 7046 M1.6 or M3.5, so those rows are FreeCAD's only. Inch fasteners have no seat table: type their sizes.
/// </summary>
public static class FastenerSeats
{
    public const string Catalog="fastener-seat-common-v1";
    public const string SocketHeadCapScrew="ISO 4762",HexagonSocketCountersunk="ISO 10642",CrossRecessCountersunk="ISO 7046";
    private static FastenerSeatSize C(string size,double d,double depth)=>new(SocketHeadCapScrew,size,HoleHead.Counterbore,d,depth,0);
    private static FastenerSeatSize K(string fastener,string size,double d)=>new(fastener,size,HoleHead.Countersink,d,0,90);
    public static ImmutableArray<FastenerSeatSize> All {get;}=
    [
        C("M1.6",3.5,1.7),C("M2",4.3,2.1),C("M2.5",5,3),C("M3",6,3.4),C("M3.5",6.5,3.9),C("M4",8,4.4),C("M5",10,5.4),C("M6",11,6.4),
        C("M8",15,8.6),C("M10",18,10.6),C("M12",20,12.6),C("M14",24,14.6),C("M16",26,16.6),C("M18",30,18.6),C("M20",33,20.6),
        C("M22",36,22.8),C("M24",40,24.8),C("M30",50,31),C("M33",54,34),C("M36",58,37),C("M42",69,43),C("M48",78,49),C("M56",90,57),
        C("M64",103,65),
        K(HexagonSocketCountersunk,"M2",4.7),K(HexagonSocketCountersunk,"M2.5",5.9),K(HexagonSocketCountersunk,"M3",6.7),
        K(HexagonSocketCountersunk,"M4",9),K(HexagonSocketCountersunk,"M5",11.2),K(HexagonSocketCountersunk,"M6",13.4),
        K(HexagonSocketCountersunk,"M8",17.9),K(HexagonSocketCountersunk,"M10",22.4),K(HexagonSocketCountersunk,"M12",26.9),
        K(HexagonSocketCountersunk,"M14",30.8),K(HexagonSocketCountersunk,"M16",33.6),K(HexagonSocketCountersunk,"M20",40.3),
        K(CrossRecessCountersunk,"M1.6",3.6),K(CrossRecessCountersunk,"M2",4.4),K(CrossRecessCountersunk,"M2.5",5.5),
        K(CrossRecessCountersunk,"M3",6.3),K(CrossRecessCountersunk,"M3.5",8.2),K(CrossRecessCountersunk,"M4",9.4),
        K(CrossRecessCountersunk,"M5",10.4),K(CrossRecessCountersunk,"M6",12.6),K(CrossRecessCountersunk,"M8",17.3),
        K(CrossRecessCountersunk,"M10",20)
    ];
    /// <summary>The fasteners that have a seat of this head kind.</summary>
    public static IReadOnlyList<string> Fasteners(HoleHead head)=>head switch
    {HoleHead.Counterbore=>[SocketHeadCapScrew],HoleHead.Countersink=>[HexagonSocketCountersunk,CrossRecessCountersunk],_=>[]};
    public static FastenerSeatSize? Find(string fastener,string size)=>All.FirstOrDefault(s=>s.Fastener==fastener&&s.Size==size);
}

/// <summary>A hole's counterbore or countersink taken from a fastener seat (detached, the sizes are typed instead).</summary>
public sealed record HoleSeatSpec(string Catalog,string Fastener,string Size)
{
    [System.Text.Json.Serialization.JsonIgnore] public FastenerSeatSize Seat=>Catalog==FastenerSeats.Catalog&&FastenerSeats.Find(Fastener,Size) is {} seat?seat:
        throw CadMessage.Failure("Db.UnknownFastenerSeat",$"There is no {Fastener} seat for {Size}.",Fastener,Size);
    /// <summary>The seat's head sizes as a hole stores them (the countersink angle in radians).</summary>
    public static (HoleHead Head,double Diameter,double Depth,double Angle) Dimensions(FastenerSeatSize seat)=>
        (seat.Head,seat.DiameterMm,seat.Head==HoleHead.Counterbore?seat.DepthMm:0,seat.Head==HoleHead.Countersink?seat.AngleDegrees*Math.PI/180:0);
}

/// <summary>The checks of the 2026-12-09 hole data: fastener seats, slots and tapered pilots.</summary>
public static class HoleStandardRules
{
    /// <summary>A tapered pilot narrows by this much of its length on the diameter (1:16, ISO 7-1 and ASME B1.20.1).</summary>
    public const double TaperPerLength=1.0/16;
    public static void Validate(HoleRecipe hole)
    {
        if(hole.Seat is {} spec)
        {
            var seat=spec.Seat;var (head,diameter,depth,angle)=HoleSeatSpec.Dimensions(seat);
            if(hole.Head!=head||Math.Abs(hole.HeadDiameter-diameter)>1e-10||Math.Abs(hole.HeadDepth-depth)>1e-10||Math.Abs(hole.HeadAngle-angle)>1e-12||
                hole.Standard is {} standard&&standard.Designation!=seat.Size)
                throw CadMessage.Failure("Db.HoleSeatDiffersFastener","The counterbore or countersink differs from its fastener's seat. Detach the fastener to type other sizes.");
        }
        if(!double.IsFinite(hole.SlotLength)||!double.IsFinite(hole.SlotAngle)||
            hole.SlotLength!=0&&(hole.SlotLength<=hole.Diameter+1e-6||hole.SlotLength>1_000_000||hole.Thread is not null)||
            hole.SlotLength==0&&hole.SlotAngle!=0||Math.Abs(hole.SlotAngle)>2*Math.PI)
            throw CadMessage.Failure("Db.InvalidSlotHole","A slot must be longer than it is wide, with a finite angle, and cannot be threaded.");
        if(hole.Thread is {Tapered:true}&&!hole.Through&&hole.Diameter-hole.Depth*TaperPerLength<=1e-3)
            throw CadMessage.Failure("Db.TaperedPilotCloses","The tapered pilot would close before its depth; make it shallower.");
    }
}
