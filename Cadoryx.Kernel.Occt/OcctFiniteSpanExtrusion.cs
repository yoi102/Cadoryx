using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.NativeOcct.BoundaryProjection;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt.SurfaceProof;
using Vector3d=Cadoryx.Db.Vector3d;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    private GeometryResult EvaluateFiniteSpanExtrusion(ExtrudeRecipe recipe,Shape source,IAssetStore assets,
        CancellationToken token,bool extractNewBody)
    {
        try{return EvaluateFiniteSpanExtrusionCore(recipe,source,assets,token,extractNewBody);}
        catch(InvalidDataException error)
        {
            throw CadMessage.Failure("Kernel.FromUntilProofRejectedLimits","Finite FromUntil material proof rejected the selected limits: "+error.Message,error.Data[CadMessage.DataKey] as CadMessage??(object)error.Message);
        }
    }

    private GeometryResult EvaluateFiniteSpanExtrusionCore(ExtrudeRecipe recipe,Shape source,IAssetStore assets,
        CancellationToken token,bool extractNewBody)
    {
        var options=recipe.Options!;var first=options.FromSurface!;
        using var accepted=CopyOffsetSolid(source,token);
        using var sourceMap=TopologySnapshot.Create(source);
        ConfirmFaceFeatureMap(sourceMap,[options.SupportFace!]);
        using var fromRoot=OcctGeometryBridge.ReadShape(first.Geometry,assets);
        using var untilRoot=OcctGeometryBridge.ReadShape(options.LimitGeometry!,assets);
        var sourceFaces=source.GetFaces();var fromFaces=fromRoot.GetFaces();var untilFaces=untilRoot.GetFaces();
        try
        {
            var support=ExactFaceMember(source,sourceFaces,options.SupportFace!.FullTopologyIndex);
            var from=ExactFaceMember(fromRoot,fromFaces,first.Selection.FullTopologyIndex);
            var until=ExactFaceMember(untilRoot,untilFaces,options.LimitFace!.FullTopologyIndex);
            // Inspect retained originals before any copied map can clear an
            // alternate evaluator. Contextual projection later retains each
            // complete root and its exact member, including dormant supports.
            foreach(var item in new[]{(Graph:fromRoot,Limit:from),(Graph:untilRoot,Limit:until)})
            {
                var limit=item.Limit;
                if(!limit.GetValidationReport(true,true).IsValid)throw CadMessage.Failure("Kernel.FromUntilLimitInvalid","An original finite FromUntil limit is invalid or self-interfering.");
                var interference=limit.GetSelfInterferenceReport();
                if(!interference.IsClear)throw interference.SelfInterferenceFaultCount==0?
                    CadMessage.Failure("Kernel.FromUntilLimitCheckIncomplete","OCCT could not complete the self-interference check of an original finite FromUntil limit; it is refused."):
                    CadMessage.Failure("Kernel.FromUntilLimitInvalid","An original finite FromUntil limit is invalid or self-interfering.");
                ConfirmOriginalFiniteSpanLimit(item.Graph,limit,token);
            }
            using var fromMap=TopologySnapshot.Create(fromRoot);ConfirmFaceFeatureMap(fromMap,[first.Selection]);
            using var untilMap=TopologySnapshot.Create(untilRoot);ConfirmFaceFeatureMap(untilMap,[options.LimitFace!]);
            // A plane enters the proof as the bilinear patch it is; the original stays what is validated, fingerprinted and checked for changes.
            using var fromPatch=PlanarSpanPatch(from);using var untilPatch=PlanarSpanPatch(until);
            var normal=recipe.Placement.Rotation.Rotate(Vector3d.UnitZ);
            if(Math.Abs(NativePlanarNormal(support).Dot(normal))<1-1e-10)
                throw CadMessage.Failure("Kernel.FromUntilProfileNotPlanar","The complete FromUntil profile must lie in its exact planar support.");
            var direction=normal*(options.Side==ExtrusionSide.Negative?-1:1);
            using var shortPrism=BuildCompleteFiniteSurfaceStartPrism(recipe.Profile,recipe.Placement,
                (outer,holes)=>NativePlanarFaces.Create(outer,holes),token);
            var startFaces=shortPrism.GetFaces();
            try
            {
                var starts=startFaces.Where(f=>FiniteSurfaceIsProfilePlane(f,recipe.Placement,0)).ToArray();
                if(starts.Length==0)throw CadMessage.Failure("Kernel.FromUntilNoStartProfile","No complete FromUntil starting material profile.");
                Shape construction108_1Result;
                if(starts.Length==1)construction108_1Result=starts[0].Clone();
                else
                {
                    IReadOnlyList<Shape> construction108_1Inputs=starts;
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
                    construction108_1Result=new global::OCCT.TopoDS_Shape(construction108_1Value);
                    construction108_1Alias?.Dispose();construction108_1Value?.Dispose();construction108_1Builder?.Dispose();
                }
                var profile = construction108_1Result;
                double area=FiniteSurfaceArea(profile),budget=Math.Max(1e-7,area*1e-9);
                if(area<=1e-8||Math.Abs(area-FiniteSurfaceMeasure(shortPrism,MassPropertyKind.Volume))>budget)
                    throw CadMessage.Failure("Kernel.FromUntilStartOmitsHole","FromUntil starting material omits an authored hole or island.");
                var x=recipe.Placement.Rotation.Rotate(new Vector3d(1,0,0));var y=recipe.Placement.Rotation.Rotate(new Vector3d(0,1,0));
                var origin=recipe.Placement.Translation;
                var plane=new Axis3(new(origin.X,origin.Y,origin.Z),new(normal.X,normal.Y,normal.Z),new(x.X,x.Y,x.Z),new(y.X,y.Y,y.Z));
                if(OcctAnalyticSpan.Routes(from,first.Branch)||OcctAnalyticSpan.Routes(until,options.SurfaceBranch!.Value))
                {
                    using var material=OcctAnalyticSpan.Material(profile,origin,direction,(from,first.Branch),(until,options.SurfaceBranch!.Value),token);
                    using var joined=extractNewBody?null:options.Operation==ExtrusionOperation.Fuse?source.Fuse(material):source.Cut(material);
                    using var analytic=extractNewBody?CopyFiniteSurfaceMaterial(material,token):CopyOffsetSolid(joined!,token);
                    return FinishFiniteSpan(analytic,[(source,sourceMap),(fromRoot,fromMap),(untilRoot,untilMap)],assets,token);
                }
                if(first.Branch!=ExtrusionSurfaceBranch.Near||options.SurfaceBranch!=ExtrusionSurfaceBranch.Near)
                    throw CadMessage.Failure("Kernel.FromUntilNeedsNearBranches","A directionally single-valued finite FromUntil author requires explicit Near branches on both limits.");
                using var built=FiniteFromUntilNativeCandidate91.Build(source,profile,support,fromPatch??from,untilPatch??until,plane,
                    new(direction.X,direction.Y,direction.Z),options.Operation==ExtrusionOperation.Fuse,token,
                    fromGraph:fromPatch??fromRoot,untilGraph:untilPatch??untilRoot);
                using var result=extractNewBody?CopyFiniteSurfaceMaterial(built.Material,token):CopyOffsetSolid(built.Result,token);
                return FinishFiniteSpan(result,[(source,sourceMap),(fromRoot,fromMap),(untilRoot,untilMap)],assets,token);
            }
            finally{foreach(var face in startFaces)face?.Dispose();}
        }
        finally
        {
            foreach(var face in sourceFaces)face?.Dispose();foreach(var face in fromFaces)face?.Dispose();foreach(var face in untilFaces)face?.Dispose();
        }
    }

    private static GeometryResult FinishFiniteSpan(Shape result,IEnumerable<(Shape Shape,TopologySnapshot Map)> originals,IAssetStore assets,CancellationToken token)
    {
        foreach(var item in originals)
        {
            using var check=TopologySnapshot.Create(item.Shape);
            if(check.Fingerprint!=item.Map.Fingerprint)
                throw CadMessage.Failure("Kernel.FromUntilChangedSource","FromUntil construction changed an original source or complete limit graph.");
        }
        token.ThrowIfCancellationRequested();using var stored=OcctGeometryBridge.StoreShape(result,assets,adaptiveVolume:true);
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
            [new("HISTORY.UNSUPPORTED","Native FromUntil aggregate history does not prove a complete original-to-final map; reselect final topology explicitly."),
             new("STYLE.UNSUPPORTED","FromUntil result faces have no proved per-face style correspondence.")]);
    }
    private static void ConfirmOriginalFiniteSpanLimit(Shape originalGraph,Shape exactMember,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool handled=false;
        TryConfirmOriginalAnalyticSpanLimit(originalGraph,exactMember,token,ref handled);
        if(handled)return;
        if(FreeformAuthoring.InspectOriginalSurfaceRepresentation(exactMember).HasAlternateEvaluator)
            throw CadMessage.Failure("Kernel.FromUntilAlternateEvaluator","An original FromUntil surface uses an alternate evaluator.");
        _=FreeformAuthoring.InspectOriginalFacePCurveRepresentations(exactMember);
    }

    // Planes, cylinders, spheres, cones, tori, surfaces of revolution and extrusion and offset surfaces are handled (see OcctAnalyticSpan and the plane patch below); other surfaces go to the coefficient guards.
    static partial void TryConfirmOriginalAnalyticSpanLimit(Shape originalGraph,Shape exactMember,
        CancellationToken token,ref bool handled);
    static partial void TryConfirmOriginalAnalyticSpanLimit(Shape originalGraph,Shape exactMember,CancellationToken token,ref bool handled)
    {
        token.ThrowIfCancellationRequested();
        handled=exactMember.GetFaceSurfaceSnapshot().SurfaceType is global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane or
            global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere||OcctAnalyticSpan.General(exactMember);
    }

    /// <summary>
    /// The plane of a face as a bilinear patch with the same parameters, wider than the face, and the face cut out of it by its own edges and parameter
    /// curves. Null for other surfaces. The four corners are the plane's own points, so nothing is fitted.
    /// </summary>
    private static Shape? PlanarSpanPatch(Shape limit)
    {
        if(limit.GetFaceSurfaceSnapshot().SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane||OcctAnalyticSpan.Is(limit))return null;
        using var copier=new global::OCCT.BRepBuilderAPI_Copy(limit);using var copy=copier.Shape();using var face=global::OCCT.TopoDSFunctions.Face(copy);
        double u1=0,u2=0,v1=0,v2=0;global::OCCT.BRepTools.UVBounds(face,ref u1,ref u2,ref v1,ref v2);
        double margin=Math.Max(u2-u1,v2-v1)*1e-6;u1-=margin;u2+=margin;v1-=margin;v2+=margin;
        using var adaptor=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,false);
        ModelPoint At(double u,double v){using var p=adaptor.Value(u,v);return new(p.X(),p.Y(),p.Z());}
        ModelPoint a=At(u1,v1),b=At(u1,v2),c=At(u2,v1),d=At(u2,v2);double scale=Math.Max(1,new[]{a,b,c,d}.Max(p=>Math.Max(Math.Abs(p.X),Math.Max(Math.Abs(p.Y),Math.Abs(p.Z)))));
        if(Math.Max(Math.Abs(a.X+d.X-b.X-c.X),Math.Max(Math.Abs(a.Y+d.Y-b.Y-c.Y),Math.Abs(a.Z+d.Z-b.Z-c.Z)))>scale*1e-14)throw CadMessage.Failure("Kernel.PlaneNotBilinearPatch","The plane cannot be written as a bilinear patch.");
        var definition=FreeformSurfaceDefinition.BSpline(2,2,[a,b,c,d],[u1,u2],[2,2],[v1,v2],[2,2],1,1);
        using var builder=new global::OCCT.BRep_Builder();var patch=new global::OCCT.TopoDS_Face();
        try
        {
            using(var carrier=FreeformAuthoring.CreateSurfaceFace(definition))using(var carrierFace=global::OCCT.TopoDSFunctions.Face(carrier))using(var surface=global::OCCT.BRep_Tool.Surface(carrierFace))
                builder.MakeFace(patch,surface,global::OCCT.BRep_Tool.Tolerance(face));
            foreach(var part in copy.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
            using(part)using(var edge=global::OCCT.TopoDSFunctions.Edge(part))
            {
                double first=0,last=0;using var curve=global::OCCT.BRep_Tool.CurveOnSurface(edge,face,ref first,ref last);
                if(curve.IsNull())throw CadMessage.Failure("Kernel.PlanarFaceEdgeNoPCurve","An edge of the planar face has no parameter curve.");
                builder.UpdateEdge(edge,curve,patch,global::OCCT.BRep_Tool.Tolerance(edge));
            }
            using(var forward=copy.Oriented(global::OCCT.TopAbs_Orientation.TopAbs_FORWARD))using(var walk=new global::OCCT.TopoDS_Iterator(forward,true,true))
                for(;walk.More();walk.Next()){using var wire=walk.Value();builder.Add(patch,wire);}
            patch.Orientation(copy.Orientation());
            if(!patch.GetValidationReport(true,true).IsValid)throw CadMessage.Failure("Kernel.PlanarFaceInvalidOnPatch","The planar face is not valid on its patch.");
            return patch;
        }
        catch{patch.Dispose();throw;}
    }
}
