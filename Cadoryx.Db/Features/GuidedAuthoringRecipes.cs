using System.Collections.Immutable;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Db.Features;

public enum GuidedOutput { Solid=0, Sheet=1 }
public enum SweepCorner { Transformed=0, RightCorner=1, RoundCorner=2 }

/// <summary>Authored order and direction are authoritative. Native code must not reorder this open chain.</summary>
public sealed record SweepPath(ImmutableArray<SketchBoundaryCurve> Curves,RigidTransform3d Placement)
{
    public SketchPathReference? Source {get;init;}
    public void Validate()
    {
        Placement.Validate();
        if(Curves.IsDefaultOrEmpty||Curves.Length>256)throw CadMessage.Failure("Db.SweepNeedsBoundedOpenPath","A sweep needs one bounded open path.");
        for(int i=0;i<Curves.Length;i++)
        {
            var c=Curves[i]??throw CadMessage.Failure("Db.MissingSweepCurve","Missing sweep curve.");
            CadGuard.Finite(c.Start.X,c.Start.Y,c.End.X,c.End.Y);
            if(c.SplineControls.IsDefault||c.SplineKnots is not null&&c.SplineControls.IsEmpty)throw CadMessage.Failure("Db.UninitializedPathSpline","Uninitialized path spline.");
            if((c.Middle is null?0:1)+(c.BezierControl is null?0:1)+(c.SplineControls.IsEmpty?0:1)+(c.Ellipse is null?0:1)+(c.Freeform is null?0:1)+(c.Expression is null?0:1)>1)
                throw CadMessage.Failure("Db.PathEdgeNeedsCurveDefinition","A path edge needs one curve definition.");
            if(c.Expression is {} expression)
            {
                expression.Validate();
                if(Distance(c.Start,expression.At(0))>1e-7||Distance(c.End,expression.At(1))>1e-7||Distance(c.Start,c.End)<=1e-7||
                    double.Hypot(expression.Evaluate(0).First.X,expression.Evaluate(0).First.Y)<=1e-10||
                    double.Hypot(expression.Evaluate(1).First.X,expression.Evaluate(1).First.Y)<=1e-10)
                    throw CadMessage.Failure("Db.ExpressionPathRetainExactInterval","An expression path must retain its exact interval and nonzero endpoint tangents.");
            }
            else if(c.Freeform is {} freeform)
            {
                freeform.Validate();
                if(Distance(c.Start,freeform.At(0))>1e-7||Distance(c.End,freeform.At(1))>1e-7||Distance(c.Start,c.End)<=1e-7||
                   double.Hypot(freeform.Evaluate(0).Derivative.X,freeform.Evaluate(0).Derivative.Y)<=1e-10||
                   double.Hypot(freeform.Evaluate(1).Derivative.X,freeform.Evaluate(1).Derivative.Y)<=1e-10)
                    throw CadMessage.Failure("Db.FreeformPathMatchIntervalNonzero","A freeform path must match its interval and have nonzero endpoint tangents.");
            }
            else if(c.Ellipse is {} ellipse)
            {
                ellipse.Validate();
                if(Distance(c.Start,ellipse.At(0))>1e-7||Distance(c.End,ellipse.At(1))>1e-7||Distance(c.Start,c.End)<=1e-7)
                    throw CadMessage.Failure("Db.FiniteConicPathMatchInterval","A finite conic path must match its interval and remain open.");
            }
            else if(c.Middle is {} m)_=SketchArcGeometry.Through(c.Start,m,c.End);
            else if(c.BezierControl is {} b)
            {
                CadGuard.Finite(b.X,b.Y);
                if(Distance(c.Start,c.End)<=1e-7||Distance(c.Start,b)<=1e-7||Distance(b,c.End)<=1e-7)
                    throw CadMessage.Failure("Db.PathBezierNeedsDistinctEndpoints","A path Bezier needs distinct endpoints and nonzero endpoint tangents.");
            }
            else if(!c.SplineControls.IsEmpty)
            {
                c.SplineDefinition.Validate();
                foreach(var p in c.SplineControls)CadGuard.Finite(p.X,p.Y);
                if(Distance(c.Start,c.End)<=1e-7||Distance(c.SplineControls[0],c.SplineControls[1])<=1e-7||
                    Distance(c.SplineControls[^2],c.SplineControls[^1])<=1e-7)
                    throw CadMessage.Failure("Db.PathSplineNeedsDistinctEndpoints","A path spline needs distinct endpoints and nonzero endpoint tangents.");
                if(c.SplineControls[0]!=c.Start||c.SplineControls[^1]!=c.End)
                    throw CadMessage.Failure("Db.PathSplineEndpointsDifferControls","Path spline endpoints differ from its controls.");
            }
            else if(Distance(c.Start,c.End)<=1e-7)throw CadMessage.Failure("Db.ZeroLengthPathEdge","Zero length path edge.");
            if(i>0&&Distance(Curves[i-1].End,c.Start)>1e-7)
                throw CadMessage.Failure("Db.PathOrderDirectionGapChoose","Path order/direction has a gap. Choose the directed chain explicitly.");
        }
        if(Distance(Curves[0].Start,Curves[^1].End)<=1e-7)
            throw CadMessage.Failure("Db.SweepContractRequiresOpenPath","This sweep contract requires an open path.");
    }
    private static double Distance(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y);
}

public sealed record AuthoringSection(SketchProfile Profile,RigidTransform3d Placement)
{
    public SketchProfileReference? Source {get;init;}
    public void Validate(){Profile.Validate();Placement.Validate();}
    public static void RequireSingleBoundary(SketchProfile p)
    {
        p.Validate();
        if(!p.Holes.IsEmpty||!p.PolygonHoles.IsEmpty||!p.MixedHoles.IsEmpty||!p.SplineHoles.IsEmpty||!p.Islands.IsEmpty)
            throw CadMessage.Failure("Db.LoftCorrespondenceChannelContainsBoundary","Each loft correspondence channel contains one boundary; author holes as explicit child channels.");
    }
}

public enum SweepOrientation { FollowPath=0, KeepParallel=1 }
/// <summary>Another section at the end of path edge <paramref name="AfterEdge"/> (0-based).</summary>
public sealed record SweepStation(int AfterEdge,AuthoringSection Section);
public enum SweepSupportKind { Cylinder=0, Cone=1, Sphere=2, Freeform=3 }
/// <summary>
/// A copied B-spline surface (a Bézier, B-spline, revolved or extruded face written exactly as one), poles row by row along U. Weights are empty when
/// it is not rational. It is never periodic: a closed surface has its seam where the copy was cut.
/// </summary>
public sealed record SweepSupportSurface(int UDegree,int VDegree,ImmutableArray<double> UKnots,ImmutableArray<int> UMultiplicities,
    ImmutableArray<double> VKnots,ImmutableArray<int> VMultiplicities,int UCount,ImmutableArray<Vector3d> Poles)
{
    public const int MaximumPoles=65536;
    public ImmutableArray<double> Weights {get;init;}=[];
    [System.Text.Json.Serialization.JsonIgnore] public int VCount=>UCount==0?0:Poles.Length/UCount;
    public void Validate()
    {
        if(UKnots.IsDefault||VKnots.IsDefault||UMultiplicities.IsDefault||VMultiplicities.IsDefault||Poles.IsDefault||Weights.IsDefault||
           UDegree is <1 or >25||VDegree is <1 or >25||UCount<2||Poles.Length>MaximumPoles||Poles.Length%UCount!=0||VCount<2||!Weights.IsEmpty&&Weights.Length!=Poles.Length)
            throw CadMessage.Failure("Db.InvalidCopiedSupportSurfaceTables","Invalid copied support surface tables.");
        static void Knots(ImmutableArray<double> knots,ImmutableArray<int> multiplicities,int degree,int count)
        {
            if(knots.Length<2||knots.Length!=multiplicities.Length)throw CadMessage.Failure("Db.InvalidSupportSurfaceKnots","Invalid support surface knots.");
            long total=0;
            for(int i=0;i<knots.Length;i++)
            {
                CadGuard.Finite(knots[i]);
                if(i>0&&knots[i]<=knots[i-1]||multiplicities[i]<1||multiplicities[i]>(i==0||i==knots.Length-1?degree+1:degree))
                    throw CadMessage.Failure("Db.SupportSurfaceKnotsIncreaseValid","Support surface knots must increase with valid multiplicities.");
                total+=multiplicities[i];
            }
            if(total!=count+degree+1)throw CadMessage.Failure("Db.SupportSurfaceKnotMultiplicitiesNot","Support surface knot multiplicities do not match the poles.");
        }
        Knots(UKnots,UMultiplicities,UDegree,UCount);Knots(VKnots,VMultiplicities,VDegree,VCount);
        foreach(var p in Poles)CadGuard.Finite(p.X,p.Y,p.Z);foreach(var w in Weights)CadGuard.Positive(w);
    }
    public bool Equals(SweepSupportSurface? other)=>other is not null&&UDegree==other.UDegree&&VDegree==other.VDegree&&UCount==other.UCount&&
        UKnots.SequenceEqual(other.UKnots)&&UMultiplicities.SequenceEqual(other.UMultiplicities)&&VKnots.SequenceEqual(other.VKnots)&&
        VMultiplicities.SequenceEqual(other.VMultiplicities)&&Poles.SequenceEqual(other.Poles)&&Weights.SequenceEqual(other.Weights);
    public override int GetHashCode()=>HashCode.Combine(UDegree,VDegree,UCount,Poles.Length,Poles.IsEmpty?default:Poles[0]);
}
/// <summary>
/// A cylinder, cone (radius at the frame, growing along Z with the half angle) or sphere around the frame's Z axis or origin; or a copied freeform
/// surface placed by the frame (its radius and half angle are zero).
/// </summary>
public sealed record SweepSupport(SweepSupportKind Kind,RigidTransform3d Frame,double Radius,double HalfAngle=0)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public SweepSupportSurface? Surface {get;init;}
    public static SweepSupport FromSurface(SweepSupportSurface surface,RigidTransform3d frame)=>new(SweepSupportKind.Freeform,frame,0){Surface=surface};
    public void Validate()
    {
        Frame.Validate();
        if(!Enum.IsDefined(Kind))throw CadMessage.Failure("Db.InvalidSweepSupportSurface","Invalid sweep support surface.");
        if(Kind==SweepSupportKind.Freeform)
        {
            if(Surface is null||Radius!=0||HalfAngle!=0)throw CadMessage.Failure("Db.FreeformSupportCopiedSurfaceWithout","A freeform support is a copied surface without radius or angle.");
            Surface.Validate();return;
        }
        CadGuard.Positive(Radius);CadGuard.Finite(HalfAngle);
        if(Surface is not null||(Kind==SweepSupportKind.Cone)!=(HalfAngle!=0)||Math.Abs(HalfAngle)>=Math.PI/2-1e-6)throw CadMessage.Failure("Db.InvalidSweepSupportSurface","Invalid sweep support surface.");
    }
    /// <summary>The distance to the surface (signed, outward), and its outward normal. Analytic surfaces only.</summary>
    public (double Distance,Vector3d Normal) At(Vector3d point)
    {
        if(Kind==SweepSupportKind.Freeform)throw new InvalidOperationException("A freeform support is measured by the kernel.");
        var p=Frame.Inverse().Apply(point);double r=double.Hypot(p.X,p.Y);
        if(Kind==SweepSupportKind.Sphere)return(p.Length-Radius,Frame.Rotation.Rotate(p.Length>0?p.Normalized():Vector3d.UnitZ));
        double c=Math.Cos(HalfAngle),s=Math.Sin(HalfAngle);
        var radial=r>0?new Vector3d(p.X/r,p.Y/r,0):new Vector3d(1,0,0);
        return((r-Radius)*c-p.Z*s,Frame.Rotation.Rotate(new Vector3d(radial.X*c,radial.Y*c,-s)));
    }
}
/// <summary>
/// How a sweep differs from carrying one fixed section along the path. EndScale grows the section evenly along the path (by its length on
/// lines and arcs, by its parameter on other curves); TwistAngle turns it evenly along a straight path; a guide turns it towards another path, and
/// with GuideScales also keeps it touching that path. At most one of these, except that KeepParallel goes with EndScale.
/// </summary>
public sealed record SweepOptions
{
    public SweepOrientation Orientation {get;init;}
    public double EndScale {get;init;}=1;
    public double TwistAngle {get;init;}
    public SweepPath? Guide {get;init;}
    public bool GuideScales {get;init;}
    /// <summary>The path lies on this surface and the section keeps its angle to it. A copy: it does not follow the body it was taken from.</summary>
    public SweepSupport? Support {get;init;}
    public ImmutableArray<SweepStation> Stations {get;init;}=[];
    public bool IsDefault=>Orientation==SweepOrientation.FollowPath&&EndScale==1&&TwistAngle==0&&Guide is null&&!GuideScales&&Stations.IsEmpty&&Support is null;
    public void Validate(SweepRecipe sweep)
    {
        if(!Enum.IsDefined(Orientation)||Stations.IsDefault||Stations.Length>64)throw CadMessage.Failure("Db.InvalidSweepOptions","Invalid sweep options.");
        CadGuard.Positive(EndScale);CadGuard.Finite(TwistAngle);
        if(EndScale is <1e-3 or >1e3)throw CadMessage.Failure("Db.EndScaleBetween0001","The end scale must be between 0.001 and 1000.");
        if(Math.Abs(TwistAngle)>20*Math.PI)throw CadMessage.Failure("Db.SweepTwistsMostTenTurns","A sweep twists at most ten turns.");
        if(GuideScales&&Guide is null)throw CadMessage.Failure("Db.ChooseGuideSectionShouldKeep","Choose the guide the section should keep touching.");
        if((Orientation==SweepOrientation.KeepParallel?1:0)+(TwistAngle!=0?1:0)+(Guide is null?0:1)+(Support is null?0:1)>1||EndScale!=1&&(TwistAngle!=0||Guide is not null||Support is not null||!Stations.IsEmpty)||
           !Stations.IsEmpty&&(TwistAngle!=0||Guide is not null||Support is not null))
            throw CadMessage.Failure("Db.ChooseKeepParallelTwistGuide","Choose one of keep parallel, twist, guide, support and more sections; an end scale goes with keep parallel only.");
        Support?.Validate();
        if(TwistAngle!=0&&sweep.Path.Curves.Length!=1)throw CadMessage.Failure("Db.TwistNeedsStraightPath","A twist needs one straight path.");
        Guide?.Validate();
        if(Stations.IsEmpty)return;
        AuthoringSection.RequireSingleBoundary(sweep.Section.Profile);
        int previous=-1;
        foreach(var s in Stations)
        {
            if(s is null||s.Section is null||s.AfterEdge<=previous||s.AfterEdge>=sweep.Path.Curves.Length)throw CadMessage.Failure("Db.SweepSectionsFollowPathEnd","Sweep sections follow the path, one at the end of an edge.");
            s.Section.Validate();AuthoringSection.RequireSingleBoundary(s.Section.Profile);previous=s.AfterEdge;
        }
    }
    public bool SameAs(SweepOptions? other)=>other is not null&&Orientation==other.Orientation&&EndScale==other.EndScale&&TwistAngle==other.TwistAngle&&GuideScales==other.GuideScales&&Support==other.Support&&
        (Guide is null?other.Guide is null:other.Guide is not null&&Guide.Placement==other.Guide.Placement&&SketchMixedProfile.SameLoop(Guide.Curves,other.Guide.Curves))&&
        Stations.Length==other.Stations.Length&&Stations.Zip(other.Stations).All(s=>s.First.AfterEdge==s.Second.AfterEdge&&s.First.Section.Placement==s.Second.Section.Placement&&
            SketchProfileReference.SameProfile(s.First.Section.Profile,s.Second.Section.Profile));
}
public sealed record SweepRecipe(AuthoringSection Section,SweepPath Path,GuidedOutput Output=GuidedOutput.Solid,
    SweepCorner Corner=SweepCorner.Transformed) : GeometryRecipe
{
    /// <summary>Null for a fixed section that follows the path.</summary>
    public SweepOptions? Options {get;init;}
    public override void Validate()
    {
        if(Section is null||Path is null||!Enum.IsDefined(Output)||!Enum.IsDefined(Corner))
            throw CadMessage.Failure("Db.InvalidSweepPayload","Invalid sweep payload.");
        Section.Validate();Path.Validate();Options?.Validate(this);
        if(Output==GuidedOutput.Sheet)AuthoringSection.RequireSingleBoundary(Section.Profile);
    }
}

/// <summary>All channels use the same authored station order. Parent is an explicit hole/island relation, never an inferred index.</summary>
public sealed record LoftChannel(Guid Id,Guid? Parent,ImmutableArray<SketchProfile> Profiles)
{
    public ImmutableArray<SketchProfileReference?> Sources {get;init;}=[];
}
public enum LoftSpacing { ChordLength=0, Centripetal=1, Uniform=2 }
/// <summary>Points a loft starts or ends in, and how its smooth surfaces are spaced between sections.</summary>
public sealed record LoftOptions(Vector3d? StartPoint=null,Vector3d? EndPoint=null,LoftSpacing Spacing=LoftSpacing.ChordLength)
{
    /// <summary>How the surfaces leave the first and reach the last section, in that section's own frame: Z along its normal, the length in mm.</summary>
    public Vector3d? StartTangent {get;init;}
    public Vector3d? EndTangent {get;init;}
    public LoftContinuity Continuity {get;init;}
    /// <summary>
    /// Curves from a corner of the first section through the same corner of every section to the last; a corner without one follows a straight line
    /// (with an end tangent, the curve that leaves along it).
    /// </summary>
    public ImmutableArray<SweepPath> Guides {get;init;}=[];
    public bool IsDefault=>StartPoint is null&&EndPoint is null&&Spacing==LoftSpacing.ChordLength&&!IsExact;
    /// <summary>The surfaces are written down exactly from the section curves instead of by the native loft.</summary>
    public bool IsExact=>StartTangent is not null||EndTangent is not null||Continuity!=LoftContinuity.Default||!Guides.IsEmpty;
    /// <summary>Guides together with end tangents or through more than two sections (written from 0.7.23 on).</summary>
    public bool CombinesGuides(LoftRecipe loft)=>!Guides.IsEmpty&&(StartTangent is not null||EndTangent is not null||loft.Stations.Length>2);
    public bool Equals(LoftOptions? other)=>other is not null&&StartPoint==other.StartPoint&&EndPoint==other.EndPoint&&Spacing==other.Spacing&&StartTangent==other.StartTangent&&EndTangent==other.EndTangent&&
        Continuity==other.Continuity&&Guides.Length==other.Guides.Length&&Guides.Zip(other.Guides).All(g=>g.First.Placement==g.Second.Placement&&SketchMixedProfile.SameLoop(g.First.Curves,g.Second.Curves));
    public override int GetHashCode()=>HashCode.Combine(StartPoint,EndPoint,Spacing,StartTangent,EndTangent,Continuity,Guides.Length);
    internal void Validate(LoftRecipe loft)
    {
        if(!Enum.IsDefined(Continuity)||Guides.IsDefault||Guides.Length>64||Guides.Any(g=>g is null))throw CadMessage.Failure("Db.InvalidLoftOptions","Invalid loft options.");
        if(!IsExact)return;
        if(loft.Ruled||StartPoint is not null||EndPoint is not null||loft.Stations.Length<2)
            throw CadMessage.Failure("Db.EndTangentsContinuityGuidesNeed","End tangents, continuity and guides need a smooth loft between at least two sections.");
        foreach(var tangent in new[]{StartTangent,EndTangent})
            if(tangent is {} t){CadGuard.Finite(t.X,t.Y,t.Z);if(t.Z<=1e-6||t.Length>1e6)throw CadMessage.Failure("Db.EndTangentPointsForwardOut","An end tangent points forward out of its section.");}
        if(Guides.IsEmpty)return;
        // Between sections the guided surfaces are joined edge to edge (G0); a continuity choice cannot be kept there.
        if(Continuity!=LoftContinuity.Default||loft.Channels.Length!=1)
            throw CadMessage.Failure("Db.LoftGuidesRunThroughSections","Loft guides run through the sections of one boundary, with the standard continuity.");
        foreach(var g in Guides)
        {
            g.Validate();
            if(g.Curves.Length!=1||g.Curves[0].Expression is not null)throw CadMessage.Failure("Db.LoftGuideLineArcEllipse","A loft guide is one line, arc, ellipse, Bézier or spline.");
        }
    }
}
/// <summary>Default: the native loft. Tangent: every section is passed with one tangent. Curvature: and with one curvature.</summary>
public enum LoftContinuity { Default=0, Tangent=1, Curvature=2 }
public sealed record LoftRecipe(ImmutableArray<RigidTransform3d> Stations,ImmutableArray<LoftChannel> Channels,
    GuidedOutput Output=GuidedOutput.Solid,bool Ruled=false) : GeometryRecipe
{
    public LoftOptions? Options {get;init;}
    public override void Validate()
    {
        if(!Enum.IsDefined(Output)||Stations.IsDefault||Stations.Length is <1 or >128||Stations.Length+(Options?.StartPoint is null?0:1)+(Options?.EndPoint is null?0:1)<2||Channels.IsDefaultOrEmpty||Channels.Length>64)
            throw CadMessage.Failure("Db.InvalidOrderedLoftSections","Invalid ordered loft sections.");
        foreach(var s in Stations)s.Validate();
        var ids=new HashSet<Guid>();
        foreach(var c in Channels)
        {
            if(c is null||c.Id==Guid.Empty||c.Parent==Guid.Empty||c.Parent==c.Id||!ids.Add(c.Id)||c.Profiles.IsDefault||c.Profiles.Length!=Stations.Length||
                c.Sources.IsDefault||!c.Sources.IsEmpty&&c.Sources.Length!=Stations.Length)
                throw CadMessage.Failure("Db.LoftCorrespondenceIdentityStationCount","Loft correspondence identity or station count differs.");
            foreach(var profile in c.Profiles)AuthoringSection.RequireSingleBoundary(profile);
        }
        if(Channels.Count(c=>c.Parent is null)!=1||Output==GuidedOutput.Sheet&&Channels.Length!=1)
            throw CadMessage.Failure("Db.LoftNeedsRootBoundarySheet","Loft needs one root boundary; sheet output needs a single channel.");
        var map=Channels.ToDictionary(c=>c.Id);
        foreach(var c in Channels)
        {
            var seen=new HashSet<Guid>{c.Id};var parent=c.Parent;
            while(parent is {} p)
            {
                if(!map.TryGetValue(p,out var next)||!seen.Add(p)||seen.Count>12)
                    throw CadMessage.Failure("Db.LoftChannelParentMissingCyclic","Loft channel parent is missing, cyclic or too deep.");
                parent=next.Parent;
            }
        }
        // This initial ordered section contract rejects reversed station progress. It never sorts sections.
        var axis=Stations[0].Rotation.Rotate(Vector3d.UnitZ);double previous=0;
        for(int i=1;i<Stations.Length;i++)
        {
            double progress=(Stations[i].Translation-Stations[0].Translation).Dot(axis);
            if(progress-previous<=1e-6||Stations[i].Rotation.Rotate(Vector3d.UnitZ).Dot(axis)<=1e-7)
                throw CadMessage.Failure("Db.LoftSectionOrderNormalReverses","Loft section order or normal reverses the authored progression.");
            previous=progress;
        }
        if(Options is not {} options)return;
        options.Validate(this);
        if(!Enum.IsDefined(options.Spacing)||Ruled&&options.Spacing!=LoftSpacing.ChordLength)throw CadMessage.Failure("Db.SectionSpacingBelongsSmoothLoft","Section spacing belongs to a smooth loft.");
        if((options.StartPoint is not null||options.EndPoint is not null)&&Channels.Length!=1)throw CadMessage.Failure("Db.LoftEndsPointBoundary","A loft that ends in a point has one boundary.");
        if(options.StartPoint is {} start){CadGuard.Finite(start.X,start.Y,start.Z);if((start-Stations[0].Translation).Dot(axis)>=-1e-6)throw CadMessage.Failure("Db.StartPointLieBeforeFirst","The start point must lie before the first section.");}
        if(options.EndPoint is {} end){CadGuard.Finite(end.X,end.Y,end.Z);if((end-Stations[0].Translation).Dot(axis)-previous<=1e-6)throw CadMessage.Failure("Db.EndPointLieBeyondLast","The end point must lie beyond the last section.");}
    }
}
