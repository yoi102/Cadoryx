using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;
namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    private static Shape BuildRevolve(RevolveRecipe recipe,CancellationToken token,bool canonicalExpressions=false)
    {
        var (point,direction)=recipe.Axis?.InMeridian(recipe.Placement)??(Vector3d.Zero,Vector3d.UnitZ);
        double Radius(Point2d p)=>(p.X-point.X)*direction.Z-(p.Y-point.Z)*direction.X;
        var outer=recipe.Profile.BoundaryCurves.SelectMany(c=>new[]{Radius(c.Start),Radius(c.End)}).ToArray();
        double radialSign=recipe.Axis is not null&&outer.Length>0&&outer.Min()< -1e-7&&outer.Max()<=1e-7?-1:1;
        void CheckFreeformAxis(SketchProfile profile)
        {
            foreach(var edge in profile.BoundaryCurves.Where(c=>c.Expression is not null))
            {
                var kernel=new OcctGeometryKernel();var expression=NativeExpressionCurve(kernel.PrepareExpression(edge.Expression!)).Curve;
                using var nativeEdge=expression.ToEdge(SketchPlane.XY);var bounds=nativeEdge.GetBoundingBox();
                double bound=new[]{new Point2d(bounds.Minimum.X,bounds.Minimum.Y),new(bounds.Minimum.X,bounds.Maximum.Y),
                    new(bounds.Maximum.X,bounds.Minimum.Y),new(bounds.Maximum.X,bounds.Maximum.Y)}.Max(p=>double.Hypot(p.X-point.X,p.Y-point.Z))+1;
                var axisCurve=SketchCurveExpression2d.FromCurve(SketchCurve2d.Segment(new(point.X-bound*direction.X,point.Z-bound*direction.Z),
                    new(point.X+bound*direction.X,point.Z+bound*direction.Z)));
                var hits=expression.InspectIntersections(axisCurve);
                if(hits.HasOverlappingIntervals||hits.Endpoints.Any(h=>h.FirstNormalizedParameter>1e-10&&h.FirstNormalizedParameter<1-1e-10))
                    throw CadMessage.Failure("Kernel.ExpressionTouchesRevolutionAxis","An exact expression cannot touch or cross the revolution axis internally.");
                var middle=expression.Evaluate(.5).Point;
                if(radialSign*Radius(new(middle.X,middle.Y))<=1e-7)
                    throw CadMessage.Failure("Kernel.ExpressionRevolutionOutsideHalfPlane","The exact expression revolution boundary lies outside its radial half-plane.");
            }
            foreach(var edge in profile.BoundaryCurves.Where(c=>c.Freeform is not null))
            {
                var g=edge.Freeform!;double bound=g.Poles.Max(p=>double.Hypot(p.X-point.X,p.Y-point.Z))+1;
                var axisCurve=SketchCurve2d.Segment(new(point.X-bound*direction.X,point.Z-bound*direction.Z),
                    new(point.X+bound*direction.X,point.Z+bound*direction.Z));
                var curve=OcctFreeformSketchGeometry.Create(g);
                var hits=SketchModeling.InspectIntersections(curve,axisCurve);
                if(hits.HasOverlappingIntervals||hits.Endpoints.Any(h=>h.FirstNormalizedParameter>1e-10&&h.FirstNormalizedParameter<1-1e-10))
                    throw CadMessage.Failure("Kernel.FreeformTouchesRevolutionAxis","A copied freeform boundary cannot touch or cross the revolution axis internally.");
                // Exact intersections prove this finite continuous curve stays on one side. Classify that side once.
                if(radialSign*Radius(g.At(.5))<=1e-7)
                    throw CadMessage.Failure("Kernel.FreeformRevolutionOutsideHalfPlane","The copied freeform revolution boundary lies outside its declared radial half-plane.");
            }
        }
        using var axis=global::Cadoryx.NativeOcct.NativePlacement.Axis(point.X,point.Y,point.Z,direction.X,direction.Y,direction.Z);
        // Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09): the profile is first turned about the axis to where the revolution
        // starts (the other way, half way back or by the second angle), then revolved by the whole sweep; a plain revolution starts at zero.
        var (startAngle,sweepAngle)=RevolveEnds.Sweep(recipe);
        Shape Boundary(SketchProfile profile)
        {
            token.ThrowIfCancellationRequested();
            CheckFreeformAxis(profile);
            using var face=OcctSketchProfileGeometry.CreateFace(profile,true,canonicalExpressions);RequireClear(face,token);
            Shape result;
            if(Math.Abs(startAngle)<=1e-15||sweepAngle>=Math.Tau-1e-12)result=face.Revolve(axis,Math.Min(sweepAngle,Math.Tau));
            else
            {
                using var turn=new global::OCCT.gp_Trsf();turn.SetRotation(axis,startAngle);
                using var started=face.Transformed(turn);result=started.Revolve(axis,sweepAngle);
            }
            try
            {
                RequireOutput(result,GuidedOutput.Solid,token);
                if(result.GetTopologySummary().UniqueCounts.SolidCount!=1)
                    throw CadMessage.Failure("Kernel.RevolutionBoundaryNotOneSolid","One revolution boundary must produce exactly one solid.");
                return result;
            }
            catch{result?.Dispose();throw;}
        }
        Shape Region(SketchProfile profile)
        {
            var holes=HoleBoundaries(profile).ToArray();
            ValidatePlanarRegion(OuterBoundary(profile),holes,profile.Islands.Select(i=>OuterBoundary(i.Profile)).ToArray(),token);
            Shape current=Boundary(OuterBoundary(profile));
            try
            {
                foreach(var profileHole in holes)
                {
                    using var hole=Boundary(profileHole);RequireContained(current,hole,token);
                    var next=current.Cut(hole);current?.Dispose();current=next;RequireOutput(current,GuidedOutput.Solid,token);
                }
                if(current.GetTopologySummary().UniqueCounts.SolidCount!=1)
                    throw CadMessage.Failure("Kernel.UnconnectedRegionNeedsIsland","An unconnected material region must be authored as an explicit island.");
                if(profile.Islands.IsEmpty)return current;
                var children=new List<Shape>();
                try
                {
                    foreach(var island in profile.Islands)children.Add(Region(island.Profile));
                    IReadOnlyList<Shape> construction108_1Inputs=new[]{current}.Concat(children).ToArray();
                    ArgumentNullException.ThrowIfNull(construction108_1Inputs);
                    if(construction108_1Inputs.Count==0)throw new ArgumentException("A compound requires at least one shape.","shapes");
                    using var construction108_1Value=new global::OCCT.TopoDS_Compound();
                    using var construction108_1Builder=new global::OCCT.TopoDS_Builder();
                    construction108_1Builder.MakeCompound(construction108_1Value);
                    using var construction108_1Alias=new global::OCCT.TopoDS_Shape(construction108_1Value);
                    foreach(var construction108_1Child in construction108_1Inputs)
                    {
                        if(construction108_1Child is null)throw new ArgumentException("A shape collection contains null.","shapes");
                        construction108_1Builder.Add(construction108_1Alias,construction108_1Child);
                    }
                    var compound=new global::OCCT.TopoDS_Shape(construction108_1Value);
                    construction108_1Alias?.Dispose();construction108_1Value?.Dispose();construction108_1Builder?.Dispose();
                    try{RequireOutput(compound,GuidedOutput.Solid,token);return compound;}
                    catch{compound?.Dispose();throw;}
                }
                finally{foreach(var child in children)child?.Dispose();current?.Dispose();}
            }
            catch{current?.Dispose();throw;}
        }
        using var local=Region(recipe.Profile);
        return AuthoringPlaced(CopyAuthoringShape(local),recipe.Placement);
    }
}
