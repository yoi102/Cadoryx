using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Drawings;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    // Boundaries and hatch clipping both come from original BRep booleans.
    // A sampled closed projection is never used to classify material or holes.
    private static DrawingProjectionResult ProjectSection(IReadOnlyList<Shape> shapes,
        DrawingProjection projection,Vector3d normal,double offset,
        IReadOnlyList<SectionHatchPattern> patterns,CancellationToken token)
    {
        var strokes=ImmutableArray.CreateBuilder<DrawingStroke>();
        var sections=new List<Shape>();
        var up=Math.Abs(normal.Z)<.9?Vector3d.UnitZ:new Vector3d(0,1,0);
        var u=up.Cross(normal).Normalized();var v=normal.Cross(u).Normalized();
        var origin=normal*offset;
        ModelPoint World(double x,double y)
        {var p=origin+u*x+v*y;return new(p.X,p.Y,p.Z);}
        try
        {
            using var nativeOrigin = new global::OCCT.gp_Pnt(origin.X, origin.Y, origin.Z);
            using var nativeNormal = new global::OCCT.gp_Dir(normal.X, normal.Y, normal.Z);
            using var sectionPlane = new global::OCCT.gp_Pln(nativeOrigin, nativeNormal);
            for(int index=0;index<shapes.Count;index++)
            {
                token.ThrowIfCancellationRequested();var shape=shapes[index];
                // Preserve all exact section edges. Only actual solid subshapes
                // contribute material, including solids inside mixed compounds.
                // Open sheet/wire components can never become filled regions.
                sections.Add(TechnicalDrawing.CreateSection(shape, sectionPlane, false));
                var pattern=patterns[index];if(!pattern.Enabled)continue;
                double spacing=pattern.SpacingMm;
                var solids=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
                if(solids.Length==0)continue;
                try
                {
                    var b=shape.GetBoundingBox();var points=new List<Point2d>();
                    foreach(double x in new[]{b.Minimum.X,b.Maximum.X})
                    foreach(double y in new[]{b.Minimum.Y,b.Maximum.Y})
                    foreach(double z in new[]{b.Minimum.Z,b.Maximum.Z})
                    {var p=new Vector3d(x,y,z)-origin;points.Add(new(p.Dot(u),p.Dot(v)));}
                    double minX=points.Min(p=>p.X),maxX=points.Max(p=>p.X),minY=points.Min(p=>p.Y),maxY=points.Max(p=>p.Y);
                    double margin=Math.Max(1,Math.Max(maxX-minX,maxY-minY)*.01);
                    using var boundaryMaker=new global::OCCT.BRepBuilderAPI_MakePolygon();
                    foreach(var point in new[]{World(minX-margin,minY-margin),World(maxX+margin,minY-margin),
                        World(maxX+margin,maxY+margin),World(minX-margin,maxY+margin)})
                    {
                        using var nativePoint = new global::OCCT.gp_Pnt(point.X, point.Y, point.Z);
                        boundaryMaker.Add(nativePoint);
                    }
                    boundaryMaker.Close();using var wire=boundaryMaker.Wire();
                    using var planeMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,false);
                    using var plane=planeMaker.Face();
                    IReadOnlyList<Shape> construction108_1Inputs=solids;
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
                    using var material=new global::OCCT.TopoDS_Shape(construction108_1Value);
                    construction108_1Alias?.Dispose();construction108_1Value?.Dispose();construction108_1Builder?.Dispose();
                    using var region=material.Common(plane);
                    if(region.GetTopologySummary().UniqueCounts.FaceCount==0)continue;
                    if(!NativeBrep.IsValid(region))throw CadMessage.Failure("Kernel.SectionRegionInvalidTopology","Section material region has invalid topology.");
                    double angle=pattern.AngleDegrees*Math.PI/180;
                    double dx=Math.Cos(angle),dy=Math.Sin(angle),nx=-dy,ny=dx;
                    double minQ=points.Min(p=>p.X*nx+p.Y*ny),maxQ=points.Max(p=>p.X*nx+p.Y*ny);
                    double minT=points.Min(p=>p.X*dx+p.Y*dy)-margin,maxT=points.Max(p=>p.X*dx+p.Y*dy)+margin;
                    double first=Math.Ceiling(minQ/spacing),last=Math.Floor(maxQ/spacing);
                    if(!double.IsFinite(first)||!double.IsFinite(last)||last-first+1>4096)
                        throw CadMessage.Failure("Kernel.SectionHatchingTooManyLines","Section hatching exceeds 4096 lines per solid.");
                    var hatchLines=new List<Shape>();
                    try
                    {
                        for(double line=first;line<=last;line++)
                        {
                            token.ThrowIfCancellationRequested();double q=line*spacing;
                            var hatchStart=World(nx*q+dx*minT,ny*q+dy*minT);
                            var hatchEnd=World(nx*q+dx*maxT,ny*q+dy*maxT);
                            using var nativeStart = new global::OCCT.gp_Pnt(hatchStart.X, hatchStart.Y, hatchStart.Z);
                            using var nativeEnd = new global::OCCT.gp_Pnt(hatchEnd.X, hatchEnd.Y, hatchEnd.Z);
                            using var hatchEdgeMaker = new global::OCCT.BRepBuilderAPI_MakeEdge(nativeStart, nativeEnd);
                            hatchLines.Add(hatchEdgeMaker.Edge());
                        }
                        if(hatchLines.Count==0)continue;
                        IReadOnlyList<Shape> construction108_2Inputs=hatchLines;
                        ArgumentNullException.ThrowIfNull(construction108_2Inputs);
                        if(construction108_2Inputs.Count==0)throw new ArgumentException("A compound requires at least one shape.","shapes");
                        using var construction108_2Value=new global::OCCT.TopoDS_Compound();
                        using var construction108_2Builder=new global::OCCT.TopoDS_Builder();
                        construction108_2Builder.MakeCompound(construction108_2Value);
                        using var construction108_2Alias=new global::OCCT.TopoDS_Shape(construction108_2Value);
                        foreach(var construction108_2Child in construction108_2Inputs)
                        {
                            if(construction108_2Child is null)throw new ArgumentException("A shape collection contains null.","shapes");
                            construction108_2Builder.Add(construction108_2Alias,construction108_2Child);
                        }
                        using var candidates=new global::OCCT.TopoDS_Shape(construction108_2Value);
                        construction108_2Alias?.Dispose();construction108_2Value?.Dispose();construction108_2Builder?.Dispose();
                        using var clipped=region.Common(candidates);
                        foreach(var line in TechnicalDrawing.CopyPolylines(clipped,2))
                        {
                            token.ThrowIfCancellationRequested();
                            if(strokes.Count>=100000)throw CadMessage.Failure("Kernel.SectionHatchingStrokeBudget","Section hatching exceeds its stroke budget.");
                            if(line.Points.Count!=2)throw CadMessage.Failure("Kernel.SectionHatchClippingNotStraight","Section hatch clipping did not return straight edges.");
                            strokes.Add(new(DrawingLineKind.SectionHatch,false,[..line.Points.Select(p=>
                                new Point2d(new Vector3d(p.X,p.Y,p.Z).Dot(u),new Vector3d(p.X,p.Y,p.Z).Dot(v)))]));
                        }
                    }
                    finally{foreach(var line in hatchLines)line?.Dispose();}
                }
                finally{foreach(var solid in solids)solid?.Dispose();}
            }
            var contour=Project(sections,projection,token);
            if(contour.Strokes.Length+strokes.Count>100000)
                throw CadMessage.Failure("Kernel.SectionProjectionStrokeBudget","Section projection exceeds its combined stroke budget.");
            return contour with{Strokes=contour.Strokes.AddRange(strokes)};
        }
        finally{foreach(var section in sections)section?.Dispose();}
    }
}
