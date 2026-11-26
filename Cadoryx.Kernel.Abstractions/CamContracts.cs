using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>A directed line (no sweep) or circular arc (signed sweep, counterclockwise positive, at most one turn) in the setup XY plane.</summary>
public readonly record struct CamSegment(Point2d Start,Point2d End,Point2d Center=default,double Sweep=0)
{
    public bool IsArc=>Sweep!=0;
    public double Radius=>IsArc?Math.Sqrt((Start.X-Center.X)*(Start.X-Center.X)+(Start.Y-Center.Y)*(Start.Y-Center.Y)):0;
    public double StartAngle=>Math.Atan2(Start.Y-Center.Y,Start.X-Center.X);
    public double Length=>IsArc?Radius*Math.Abs(Sweep):Math.Sqrt((End.X-Start.X)*(End.X-Start.X)+(End.Y-Start.Y)*(End.Y-Start.Y));
    public Point2d At(double t)
    {
        if(t<=0)return Start;
        if(t>=1)return End;
        if(!IsArc)return new(Start.X+(End.X-Start.X)*t,Start.Y+(End.Y-Start.Y)*t);
        double a=StartAngle+Sweep*t,r=Radius;return new(Center.X+r*Math.Cos(a),Center.Y+r*Math.Sin(a));
    }
    /// <summary>Unit direction of travel.</summary>
    public Point2d Tangent(double t)
    {
        if(!IsArc){double l=Length;return new((End.X-Start.X)/l,(End.Y-Start.Y)/l);}
        double a=StartAngle+Sweep*t,s=Math.Sign(Sweep);return new(-Math.Sin(a)*s,Math.Cos(a)*s);
    }
    public CamSegment Reversed()=>new(End,Start,Center,-Sweep);
    public CamSegment Part(double from,double to)=>new(At(from),At(to),Center,IsArc?Sweep*(to-from):0);
    /// <summary>The signed contribution to the area on the left of a closed loop.</summary>
    public double AreaTerm
    {
        get
        {
            double chord=(Start.X*End.Y-Start.Y*End.X)/2;
            return IsArc?chord+Radius*Radius*(Sweep-Math.Sin(Sweep))/2:chord;
        }
    }
}

/// <summary>One closed boundary loop of a horizontal face or sketch region, the region on its left.
/// Walls: material stands above the region just outside the loop; null when the pieces of the loop disagree.</summary>
/// <param name="Top">For an inner loop with a wall (an island) of a face of the body: the highest point of the body over the region inside the loop; otherwise null.</param>
/// <param name="OpenBelowTop">For such an island: the volume inside its outline, between the face and <paramref name="Top"/>, that is not body
/// (zero for a straight prism; over lower steps or slopes otherwise), in mm³.</param>
public sealed record CamBoundaryLoop(ImmutableArray<CamSegment> Segments,bool IsOuter,bool? HasWall,double? Top=null,double OpenBelowTop=0);
/// <summary>The measured chord error is the largest deviation found at sample points of curves replaced by polylines; zero for lines and arcs only.</summary>
public sealed record CamBoundary(double Z,ImmutableArray<CamBoundaryLoop> Loops,bool IsApproximate,double MeasuredChordError);
public sealed record CamPlanarFace(ExactTopologySelection Face,double Z,bool FacesUp,double AreaMm2,Point2d Center);
/// <summary>A complete vertical cylindrical hole. A through hole is free above and below it along its axis (tested at points).</summary>
public sealed record CamHole(ExactTopologySelection Face,Point2d Center,double Diameter,double TopZ,double BottomZ,bool Through);
public sealed record CamBodyFeatures(Bounds3d Bounds,ImmutableArray<CamPlanarFace> Faces,ImmutableArray<CamHole> Holes);

/// <summary>Cutting at one lowest height: the tool axis travels over these segments.</summary>
public sealed record CamCut(double Z,ImmutableArray<CamSegment> Path);
/// <summary>A drill at a point: full diameter down to the shoulder, then the cone to the tip.</summary>
public sealed record CamDrillStroke(Point2d At,double ShoulderZ,double TipZ);
public sealed record CamGougeRequest(GeometryAssetRef Body,RigidTransform3d Frame,double ToolRadius,ImmutableArray<CamCut> Cuts,ImmutableArray<CamDrillStroke> Strokes);
/// <summary>The tool may come within the radial tolerance of the body's wall and within the axial tolerance of its floor.
/// Every piece is checked on a triangulation of the stated deflection; the wall faces are those near the part, measured on the exact surfaces (smallest distance minus radius).</summary>
public sealed record CamGougeReport(bool IsClear,string? Reason,double SmallestExcessMm,int WallFaces,int MeshTriangles,double MeshDeflectionMm);

/// <summary>Native side of the 2.5-axis machining: body features in setup coordinates, exact boundaries and the check of the finished path.</summary>
public interface ICamKernel
{
    /// <summary>Bounds, horizontal planar faces and vertical holes of the body, in setup coordinates.</summary>
    Task<CamBodyFeatures> InspectCamBodyAsync(DocumentSnapshot snapshot,BodyId body,RigidTransform3d frame,IAssetStore assets,CancellationToken token=default);
    Task<CamBoundary> CamFaceBoundaryAsync(DocumentSnapshot snapshot,BodyId body,ExactTopologySelection face,RigidTransform3d frame,double chordTolerance,IAssetStore assets,CancellationToken token=default);
    Task<CamBoundary> CamProfileBoundaryAsync(SketchProfile profile,RigidTransform3d plane,RigidTransform3d frame,double chordTolerance,CancellationToken token=default);
    /// <summary>An exact selection of one face slot of the current body.</summary>
    Task<ExactTopologySelection> SelectCamFaceAsync(DocumentSnapshot snapshot,BodyId body,int fullTopologyIndex,IAssetStore assets,CancellationToken token=default);
    /// <summary>The face of the current body that a semantic box face has provably become; nothing when there is not exactly one.</summary>
    Task<ExactTopologySelection?> ResolveCamOriginAsync(DocumentSnapshot snapshot,BodyId body,TopologyReference origin,IAssetStore assets,CancellationToken token=default);
    Task<CamGougeReport> CheckCamGougeAsync(CamGougeRequest request,IAssetStore assets,CancellationToken token=default);
}
