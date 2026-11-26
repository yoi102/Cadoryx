using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Drawings;
using Cadoryx.NativeOcct.Topology;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// Broken-out sections: the hidden-line projection of the model with a pocket (round, or the prism of a polygon outline) cut on
/// the viewer's side down to the depth plane, plus the hatching of the material that the plane cuts inside the outline.
/// </summary>
public sealed partial class OcctGeometryKernel : IBrokenOutDrawingKernel
{
    public Task<DrawingProjectionResult> ProjectBrokenOutAsync(IReadOnlyList<GeometryInstance> instances,Vector3d direction,double depthMm,
        Point2d center,double radius,IAssetStore assets,CancellationToken token=default,IReadOnlyList<SectionHatchPattern>? sectionHatchPatterns=null,
        IReadOnlyList<Point2d>? boundary=null)
    {
        if(!double.IsFinite(direction.X)||!double.IsFinite(direction.Y)||!double.IsFinite(direction.Z)||Math.Abs(direction.Length-1)>1e-8)
            throw CadMessage.Failure("Kernel.BrokenOutNeedsUnitDirection","A broken-out view needs a unit viewing direction.");
        if(!double.IsFinite(depthMm)||Math.Abs(depthMm)>1e9||!double.IsFinite(center.X)||!double.IsFinite(center.Y)||
           Math.Abs(center.X)>1e9||Math.Abs(center.Y)>1e9||!double.IsFinite(radius)||radius is <0.001 or >1e9)
            throw CadMessage.Failure("Kernel.BrokenOutNeedsDepthAndCircle","A broken-out view needs a finite depth and break circle.");
        var outline=boundary?.ToArray();if(outline is not null)TechnicalDrawingView.ValidateBreakBoundary(outline);
        var inputs=ReviewInputs(instances,1,256);
        var patterns=sectionHatchPatterns?.ToArray()??inputs.Select((_,index)=>new SectionHatchPattern(index%2==0?45:135,2.5)).ToArray();
        if(patterns.Length!=inputs.Length)throw CadMessage.Failure("Kernel.BrokenOutHatchPatternsInvalid","Invalid source-aligned section hatch patterns.");
        return Run(()=>
        {
            var shapes=new List<Shape>();var pocketed=new List<Shape>();var cores=new List<Shape>();
            try
            {
                foreach(var input in inputs){token.ThrowIfCancellationRequested();shapes.Add(WorldShape(input,assets));}
                // The same projected axes as section and auxiliary views, so the circle is placed where it is drawn.
                var up=Math.Abs(direction.Z)<.9?Vector3d.UnitZ:new Vector3d(0,1,0);
                var u=up.Cross(direction).Normalized();var v=direction.Cross(u).Normalized();
                var onPlane=direction*depthMm+u*center.X+v*center.Y;
                double reach=1;
                foreach(var shape in shapes)
                {
                    var b=shape.GetBoundingBox();
                    foreach(double x in new[]{b.Minimum.X,b.Maximum.X})foreach(double y in new[]{b.Minimum.Y,b.Maximum.Y})foreach(double z in new[]{b.Minimum.Z,b.Maximum.Z})
                        reach=Math.Max(reach,(new Vector3d(x,y,z)-onPlane).Length+1);
                }
                var axis=Vector3d.UnitZ.Cross(direction);double angle=Math.Acos(Math.Clamp(direction.Z,-1,1));
                var turn=axis.Length<1e-12?(direction.Z>0?Quaterniond.Identity:Quaterniond.FromAxisAngle(new Vector3d(1,0,0),Math.PI)):
                    Quaterniond.FromAxisAngle(axis.Normalized(),angle);
                Shape Cylinder(Vector3d start,double height)
                {
                    if(outline is not null)return Prism(start-onPlane,height);
                    using var maker=new global::OCCT.BRepPrimAPI_MakeCylinder(radius,height);using var cylinder=maker.Shape();
                    using var placement=OcctGeometryBridge.ToNative(new(start,turn));return cylinder.Transformed(placement);
                }
                // A polygon outline: the same prism shape, its corners placed in the projected plane like the circle's centre.
                Shape Prism(Vector3d shift,double height)
                {
                    using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon();
                    foreach(var corner in outline!)
                    {
                        var p=direction*depthMm+u*corner.X+v*corner.Y+shift;
                        using var point=new global::OCCT.gp_Pnt(p.X,p.Y,p.Z);polygon.Add(point);
                    }
                    polygon.Close();using var wire=polygon.Wire();
                    using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);
                    if(!faceMaker.IsDone())throw CadMessage.Failure("Kernel.BrokenOutOutlineNotFlat","The break outline does not make a flat face.");
                    using var face=faceMaker.Face();var along=direction*height;
                    using var vector=new global::OCCT.gp_Vec(along.X,along.Y,along.Z);return face.Extrude(vector);
                }
                // Removed: the material in front of the plane (towards the viewer). Hatched: what the plane cuts in the circle.
                using var pocket=Cylinder(onPlane,reach);using var through=Cylinder(onPlane-direction*reach,2*reach);
                foreach(var shape in shapes)
                {
                    token.ThrowIfCancellationRequested();
                    pocketed.Add(shape.Cut(pocket));cores.Add(shape.Common(through));
                }
                var projection=new DrawingProjection(new(0,0,0),new(direction.X,direction.Y,direction.Z),
                    Math.Abs(direction.Z)<.9?new(0,0,1):new(0,1,0));
                DrawingNativeStarted?.Invoke();
                var visible=Project(pocketed,projection,token);
                DrawingStroke[] hatch=[];
                // A plane that meets no material inside the circle (the pocket is all air) has nothing to hatch.
                if(cores.Any(c=>c.GetTopologySummary().UniqueCounts.SolidCount>0))
                    try{hatch=[..ProjectSection(cores,projection,direction,depthMm,patterns,token).Strokes.Where(s=>s.Kind==DrawingLineKind.SectionHatch)];}
                    catch(CadValidationException) when(!token.IsCancellationRequested){}
                if(visible.Strokes.Length+hatch.Length>100000)throw CadMessage.Failure("Kernel.BrokenOutStrokeBudgetExceeded","Broken-out projection exceeds its stroke budget.");
                return visible with{Strokes=visible.Strokes.AddRange(hatch)};
            }
            finally{foreach(var shape in shapes.Concat(pocketed).Concat(cores))shape?.Dispose();}
        },token);
    }
}
