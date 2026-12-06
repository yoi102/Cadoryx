using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;
namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    private static SketchCurve2d DirectedCurve(SketchBoundaryCurve edge)
    {
        if(edge.Expression is not null)throw CadMessage.Failure("Kernel.UseExpressionChain","Use the expression chain for an expression path.");
        if(edge.Freeform is {} freeform)return OcctFreeformSketchGeometry.Create(freeform);
        if(edge.Ellipse is {} ellipse)
        {
            var p=ellipse.Principal();return SketchCurve2d.EllipticArc(new(ellipse.Center.X,ellipse.Center.Y),
                p.MajorRadius,p.MinorRadius,p.StartAngle,p.SweepAngle,p.AxisAngle);
        }
        if(edge.BezierControl is {} control)return SketchCurve2d.Bezier([new(edge.Start.X,edge.Start.Y),new(control.X,control.Y),new(edge.End.X,edge.End.Y)]);
        if(!edge.SplineControls.IsEmpty)
        {
            var definition=edge.SplineDefinition;definition.Validate();
            return SketchCurve2d.BSpline(edge.SplineControls.Select(p=>new SketchPoint2d(p.X,p.Y)).ToArray(),
                definition.Knots,definition.Multiplicities,SketchSplineGeometry.Degree);
        }
        if(edge.Middle is {} middle)
        {
            var a=SketchArcGeometry.Through(edge.Start,middle,edge.End);
            return SketchCurve2d.CircularArc(new(a.Center.X,a.Center.Y),a.Radius,a.StartAngle,a.SweepAngle);
        }
        return SketchCurve2d.Segment(new(edge.Start.X,edge.Start.Y),new(edge.End.X,edge.End.Y));
    }
    private static Shape AuthoringPlaced(Shape source,RigidTransform3d frame)
    {using(source)using(var transform=OcctGeometryBridge.ToNative(frame))return source.Transformed(transform);}
    private static Shape CopyAuthoringShape(Shape source)
    {using var transform=OcctGeometryBridge.ToNative(RigidTransform3d.Identity);return source.Transformed(transform);}
    private const double GuidedCurveTolerance=1e-10;
    private static Shape PrepareGuidedWire(Shape source,CancellationToken token,GuidedModelingRecorder? recorder=null,string scope="wire",Guid? channel=null,int? station=null)
    {
        token.ThrowIfCancellationRequested();
        // This is a bounded conversion of the native author curve, not a fit of
        // display samples. The source recipe and original topology stay intact.
        using var prepared=GuidedSweepPlan.PrepareOffsetCurves(source,GuidedCurveTolerance,64,11);
        if(prepared.Diagnostics.ApproximationError is not {} error||!double.IsFinite(error)||error<0||error>GuidedCurveTolerance)
            throw CadMessage.Failure("Kernel.GuidedCurveApproximationBound","Guided curve preparation did not meet its declared approximation bound.");
        var wire=prepared.RequireShape();RequireClear(wire,token);
        recorder?.Record(GuidedModelingOperation.CurvePreparation,scope,channel,station,[source],wire,prepared.Diagnostics,GuidedCurveTolerance,64,11,
            nativeOptions:new GuidedCurveOptions(GuidedCurveTolerance,64,11));
        return CopyAuthoringShape(wire);
    }
    /// <summary>The native options of a guided curve preparation as its stage records them.</summary>
    internal sealed record GuidedCurveOptions(double Tolerance,int MaximumSegments,int MaximumDegree);
    private static double AuthoringMeasure(Shape shape,MassPropertyKind property)
    {
        var parts=shape.GetSubShapes(property==MassPropertyKind.Area?global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE:global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
        try{return parts.Sum(p=>Math.Abs(p.InspectProperties(property).Mass));}
        finally{foreach(var part in parts)part?.Dispose();}
    }
    private static void RequireClear(Shape shape,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!shape.GetValidationReport(geometryChecks:true,exact:true).IsValid)
            throw CadMessage.Failure("Kernel.GuidedAuthoringInvalidBRep","Guided authoring produced an invalid BRep.");
        if(!shape.GetSelfInterferenceReport().IsClear)
            throw CadMessage.Failure("Kernel.GuidedAuthoringSelfInterference","Guided authoring has native self-interference or an unclassified fault.");
        token.ThrowIfCancellationRequested();
    }
    private static void RequireOutput(Shape shape,GuidedOutput output,CancellationToken token)
    {
        RequireClear(shape,token);var counts=shape.GetTopologySummary().UniqueCounts;
        if(output==GuidedOutput.Solid?(counts.SolidCount<1||AuthoringMeasure(shape,MassPropertyKind.Volume)<=1e-9):
            (counts.SolidCount!=0||counts.FaceCount==0||AuthoringMeasure(shape,MassPropertyKind.Area)<=1e-9))
            throw CadMessage.Failure("Kernel.GuidedOutputKindMismatch","Guided authoring output differs from the explicitly requested solid or sheet.");
    }
    private static Shape SectionWire(SketchProfile profile,RigidTransform3d frame,CancellationToken token)
    {
        AuthoringSection.RequireSingleBoundary(profile);
        using var face=OcctSketchProfileGeometry.CreateFace(profile,false);RequireClear(face,token);
        if(profile.BoundaryCurves.Any(c=>c.Expression is not null))
            return AuthoringPlaced(GuidedExpressionChain(profile.BoundaryCurves,true).BuildWire(SketchPlane.XY),frame);
        var wires=face.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_WIRE);
        try
        {
            if(wires.Length!=1)throw CadMessage.Failure("Kernel.ChannelNeedsOneSectionBoundary","A channel requires exactly one section boundary.");
            using var transform=OcctGeometryBridge.ToNative(frame);return wires[0].Transformed(transform);
        }
        finally{foreach(var wire in wires)wire?.Dispose();}
    }
    private static SketchProfile OuterBoundary(SketchProfile p)=>p with{Holes=[],PolygonHoles=[],MixedHoles=[],SplineHoles=[],Islands=[]};
    private static IEnumerable<SketchProfile> HoleBoundaries(SketchProfile p)=>p.Holes.Select(c=>SketchProfile.FromCircle(c.Center,c.Radius))
        .Concat(p.PolygonHoles.Select(points=>new SketchProfile(points)))
        .Concat(p.MixedHoles.Select(curves=>new SketchProfile([]){BoundaryCurves=curves}))
        .Concat(p.SplineHoles.Select(spline=>new SketchProfile([]){Spline=spline}));
    private static bool HasLinePrimitive(SketchBoundaryCurve edge)
    {
        if(edge.Expression is {} expression)
        {
            // Offset, reversal and finite continuation of a line remain a line.
            // A canonical circle or a sampled straight-looking spline is not this proof.
            while(expression.Basis is {} basis)expression=basis;
            edge=expression.Primitive!;
        }
        return edge.Middle is null&&edge.BezierControl is null&&edge.SplineControls.IsEmpty&&
            edge.Ellipse is null&&edge.Freeform is null;
    }
    private static bool IsPrismSweep(SweepRecipe recipe)=>recipe.Options is null or {IsDefault:true}&&recipe.Path.Curves.Length==1&&HasLinePrimitive(recipe.Path.Curves[0]);
    private static bool IsPrismLoftChannel(LoftRecipe recipe,LoftChannel channel)=>recipe.Options is null or {IsDefault:true}&&recipe.Ruled&&recipe.Stations.Length==2&&
        recipe.Stations[0].Rotation==recipe.Stations[1].Rotation&&SketchProfileReference.SameProfile(channel.Profiles[0],channel.Profiles[1]);
    private static Shape BuildSweep(SweepRecipe recipe,CancellationToken token,GuidedModelingRecorder? recorder=null)
    {
        var options=recipe.Options is {IsDefault:false} chosen?chosen:null;
        var (localPath,ends)=DirectedPath(recipe.Path);var first=ends[0].Start;var last=ends[^1].End;var start=recipe.Path.Placement.Apply(new(first.Point.X,first.Point.Y,0));
        var tangent=recipe.Path.Placement.Rotation.Rotate(new(first.FirstDerivative.X,first.FirstDerivative.Y,0)).Normalized();
        if((recipe.Section.Placement.Translation-start).Length>1e-6||
            recipe.Section.Placement.Rotation.Rotate(Vector3d.UnitZ).Dot(tangent)<1-1e-7)
            throw CadMessage.Failure("Kernel.SectionOriginAtPathStart","Place the section origin at the authored path start with its normal in the forward tangent direction.");
        if(options is not null)RequireSweepStations(recipe,options,ends);
        using var spine=AuthoringPlaced(CopyAuthoringShape(localPath),recipe.Path.Placement);RequireClear(spine,token);
        Vector3d? straightDelta=IsPrismSweep(recipe)?
            recipe.Path.Placement.Rotation.Rotate(new(last.Point.X-first.Point.X,last.Point.Y-first.Point.Y,0)):null;
        using var preparedSpine=straightDelta is null?PrepareGuidedWire(spine,token,recorder,"sweep-spine"):null;
        Shape CheckedBoundary(Shape result)
        {
            RequireOutput(result,recipe.Output,token);
            if(recipe.Output==GuidedOutput.Solid&&result.GetTopologySummary().UniqueCounts.SolidCount!=1)
                throw CadMessage.Failure("Kernel.SweepSplitIntoSolids","A single sweep boundary unexpectedly split into multiple solids.");
            return CopyAuthoringShape(result);
        }
        using var guide=options?.Guide is {} guidePath?AuthoringPlaced(CopyAuthoringShape(DirectedPath(guidePath).Wire),guidePath.Placement):
            options is {TwistAngle:not 0}?TwistGuide(recipe,first,last,options.TwistAngle):null;
        if(guide is not null)RequireClear(guide,token);
        // A straight guide beside a straight path is an even scale, which is exact; the native contact law is not always.
        double? evenScale=options?.GuideScales==true?StraightGuideScale(recipe,options.Guide!,start,first,last):null;
        double endScale=evenScale??options?.EndScale??1;
        using var preparedGuide=guide is null||evenScale is not null?null:PrepareGuidedWire(guide,token,recorder,"sweep-guide");
        using var supportFace=options?.Support is {} support?OcctSweepSupport.Face(preparedSpine!,support,token):null;
        int boundary=0;
        Shape SweepBoundary(SketchProfile p)
        {
            string scope=$"sweep-boundary[{boundary++}]";
            using var wire=SectionWire(p,recipe.Section.Placement,token);
            if(straightDelta is {} delta)
            {
                // A fixed section swept along one proven line is exactly a prism.
                // Use the authored world displacement, including any permitted obliqueness.
                using var direction=new global::OCCT.gp_Vec(delta.X,delta.Y,delta.Z);
                if(recipe.Output==GuidedOutput.Sheet)
                {using var sheet=wire.Extrude(direction);recorder?.Record(GuidedModelingOperation.Prism,scope,null,null,[wire],sheet);return CheckedBoundary(sheet);}
                using var face=AuthoringPlaced(OcctSketchProfileGeometry.CreateFace(p,false,canonicalExpressions:true),recipe.Section.Placement);
                RequireClear(face,token);using var solid=face.Extrude(direction);
                recorder?.Record(GuidedModelingOperation.Prism,scope,null,null,[face],solid);return CheckedBoundary(solid);
            }
            using var preparedSection=PrepareGuidedWire(wire,token,recorder,scope+"/section");
            var sections=new List<GuidedSweepSection>();var owned=new List<Shape>();
            try
            {
            if(options is {Stations.IsEmpty:false})
            {
                var vertices=SpineVertices(preparedSpine!);owned.AddRange(vertices);
                sections.Add(new(preparedSection,vertices[0]));
                foreach(var station in options.Stations)
                {
                    using var stationWire=SectionWire(station.Section.Profile,station.Section.Placement,token);
                    var prepared=PrepareGuidedWire(stationWire,token,recorder,$"{scope}/station[{station.AfterEdge}]");owned.Add(prepared);
                    sections.Add(new(prepared,vertices[station.AfterEdge+1]));
                }
            }
            else sections.Add(new(preparedSection,WithContact:false,WithCorrection:false));
            var normal=recipe.Section.Placement.Rotation.Rotate(Vector3d.UnitZ);var sectionX=recipe.Section.Placement.Rotation.Rotate(new Vector3d(1,0,0));
            using var plan=GuidedSweepPlan.Create(preparedSpine!,sections,new()
            {
                Frame=supportFace is not null?GuidedSweepFrame.SupportSurface:preparedGuide is not null?GuidedSweepFrame.AuxiliarySpine:options?.Orientation==SweepOrientation.KeepParallel?GuidedSweepFrame.FixedFrame:GuidedSweepFrame.CorrectedFrenet,
                FrameOrigin=new(start.X,start.Y,start.Z),FrameDirection=new(normal.X,normal.Y,normal.Z),FrameXDirection=new(sectionX.X,sectionX.Y,sectionX.Z),
                // Equal parameters on both paths; equal lengths leave an error that grows with the guide (probed).
                CurvilinearEquivalence=preparedGuide is not null&&options!.GuideScales,Contact=preparedGuide is not null&&options!.GuideScales?GuidedSweepContact.ContactOnBorder:GuidedSweepContact.None,
                Transition=(GuidedSweepTransition)recipe.Corner,
                SolidPolicy=recipe.Output==GuidedOutput.Solid?SweepSolidPolicy.RequireSolid:SweepSolidPolicy.Shell,
                Tolerance3d=GuidedCurveTolerance,ToleranceBoundary=GuidedCurveTolerance,
                // A copied freeform support gives a frame law with many pieces; the approximation needs more of its own.
                MaximumSegments=options?.Support?.Kind==SweepSupportKind.Freeform?512:64
            },supportFace??preparedGuide,endScale!=1?Cadoryx.NativeOcct.Surfaces.ScalarLawDefinition.Linear(new(0,1),1,endScale):null);
            using var built=plan.Build();
            if(built.Diagnostics.ApproximationError is not {} error||!double.IsFinite(error)||error<0||error>1e-7)
                throw CadMessage.Failure("Kernel.GuidedSweepApproximationExceeded",FormattableString.Invariant($"Guided sweep exceeded its native surface approximation bound (estimated {built.Diagnostics.ApproximationError:G3} mm, allowed 1e-7 mm)."),(object?)built.Diagnostics.ApproximationError??"");
            recorder?.Record(GuidedModelingOperation.Sweep,scope,null,null,[preparedSpine!,preparedSection],built.RequireShape(),built.Diagnostics,
                plan.Options.Tolerance3d,plan.Options.MaximumSegments,plan.Options.MaximumDegree,plan.Options.ToleranceBoundary,plan.Options.ToleranceAngular,plan.Options);
            if(options?.Support is {} on)OcctSweepSupport.Confirm(built.RequireShape(),preparedSpine!,wire,on,token);
            if(options?.GuideScales==true)RequireTouches(built.RequireShape(),guide!,token);
            return CheckedBoundary(built.RequireShape());
            }
            finally{foreach(var shape in owned)shape?.Dispose();}
        }
        Shape Region(SketchProfile profile)
        {
            var holes=HoleBoundaries(profile).ToArray();ValidatePlanarRegion(OuterBoundary(profile),holes,profile.Islands.Select(i=>OuterBoundary(i.Profile)).ToArray(),token);
            Shape current=SweepBoundary(OuterBoundary(profile));
            try
            {
                foreach(var p in holes)
                {
                    using var hole=SweepBoundary(p);RequireContained(current,hole,token);
                    var next=current.Cut(hole);
                    try{recorder?.Record(GuidedModelingOperation.BooleanCut,"sweep-material",null,null,[current,hole],next);}catch{next?.Dispose();throw;}
                    current?.Dispose();current=next;
                }
                if(profile.Islands.IsEmpty){RequireOutput(current,recipe.Output,token);return current;}
                var pieces=new List<Shape>{current};
                try
                {
                    foreach(var island in profile.Islands)pieces.Add(Region(island.Profile));
                    IReadOnlyList<Shape> construction108_1Inputs=pieces;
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
                    var composed=new global::OCCT.TopoDS_Shape(construction108_1Value);
                    construction108_1Alias?.Dispose();construction108_1Value?.Dispose();construction108_1Builder?.Dispose();
                    try{RequireOutput(composed,recipe.Output,token);recorder?.Record(GuidedModelingOperation.Compound,"sweep-islands",null,null,pieces,composed);return composed;}catch{composed?.Dispose();throw;}
                }
                finally{foreach(var piece in pieces.Skip(1))piece?.Dispose();current?.Dispose();}
            }
            catch{current?.Dispose();throw;}
        }
        return Region(recipe.Section.Profile);
    }
    /// <summary>The wire of a directed path in its own plane, with both ends of every edge.</summary>
    private static (Shape Wire,(SketchEvaluation Start,SketchEvaluation End)[] Ends) DirectedPath(SweepPath path)
    {
        if(path.Curves.Any(c=>c.Expression is not null))
        {
            var expressions=GuidedExpressionChain(path.Curves,false);
            if(expressions.IsClosed)throw CadMessage.Failure("Kernel.SweepExpressionPathOpen","A sweep expression path must remain open.");
            return(expressions.BuildWire(SketchPlane.XY),expressions.Curves.Select(c=>(c.Evaluate(0),c.Evaluate(1))).ToArray());
        }
        var curves=path.Curves.Select(DirectedCurve).ToArray();var chain=SketchCurveChain2d.Create(curves,requireClosed:false);
        if(chain.IsClosed||!chain.Curves.Select((c,i)=>ReferenceEquals(c,curves[i])).All(x=>x))
            throw CadMessage.Failure("Kernel.PathPreparationChangedOrder","Native path preparation attempted to change the authored direction/order.");
        return(chain.BuildWire(SketchPlane.XY),curves.Select(c=>(c.Evaluate(0),c.Evaluate(1))).ToArray());
    }
    private static void RequireSweepStations(SweepRecipe recipe,SweepOptions options,(SketchEvaluation Start,SketchEvaluation End)[] ends)
    {
        if(options.TwistAngle!=0&&!HasLinePrimitive(recipe.Path.Curves[0]))throw CadMessage.Failure("Kernel.TwistNeedsStraightPath","A twist needs one straight path.");
        Vector3d Direction(SketchEvaluation e)=>recipe.Path.Placement.Rotation.Rotate(new(e.FirstDerivative.X,e.FirstDerivative.Y,0)).Normalized();
        foreach(var station in options.Stations)
        {
            var end=ends[station.AfterEdge].End;var tangent=Direction(end);
            if(station.AfterEdge+1<ends.Length&&Direction(ends[station.AfterEdge+1].Start).Dot(tangent)<1-1e-7)
                throw CadMessage.Failure("Kernel.InnerSectionNeedsSmoothPath","A section inside the path needs the path to be smooth there.");
            if((station.Section.Placement.Translation-recipe.Path.Placement.Apply(new(end.Point.X,end.Point.Y,0))).Length>1e-6||
               station.Section.Placement.Rotation.Rotate(Vector3d.UnitZ).Dot(tangent)<1-1e-7)
                throw CadMessage.Failure("Kernel.SectionOriginsAtPathEnds","Place each section origin at its end of the path edge with its normal in the forward tangent direction.");
        }
    }
    /// <summary>A helix around a straight path that turns evenly by the twist (counter-clockwise seen against the travel when positive).</summary>
    private static Shape TwistGuide(SweepRecipe recipe,SketchEvaluation first,SketchEvaluation last,double angle)
    {
        var a=recipe.Path.Placement.Apply(new(first.Point.X,first.Point.Y,0));var b=recipe.Path.Placement.Apply(new(last.Point.X,last.Point.Y,0));
        double length=(b-a).Length;var direction=(b-a).Normalized();var x=recipe.Section.Placement.Rotation.Rotate(new Vector3d(1,0,0));
        using var origin=new global::OCCT.gp_Pnt(a.X,a.Y,a.Z);using var axis=new global::OCCT.gp_Dir(direction.X,direction.Y,direction.Z);using var zero=new global::OCCT.gp_Dir(x.X,x.Y,x.Z);
        using var frame=new global::OCCT.gp_Ax2(origin,axis,zero);using var frame3=new global::OCCT.gp_Ax3(frame);
        using var cylinder=global::OCCT.Handle_Geom_CylindricalSurface.Create(frame3,length);
        using var start=new global::OCCT.gp_Pnt2d(0,0);using var slope=new global::OCCT.gp_Dir2d(angle,length);using var line=global::OCCT.Handle_Geom2d_Line.Create(start,slope);
        using var curve=line.AsGeom2d_Curve();using var surface=cylinder.AsGeom_Surface();
        using var made=new global::OCCT.BRepBuilderAPI_MakeEdge(curve,surface,0,double.Hypot(angle,length));
        using var edge=made.Edge();global::OCCT.BRepLib.BuildCurves3d(edge);
        using var wire=new global::OCCT.BRepBuilderAPI_MakeWire(edge);using var result=wire.Wire();return new Shape(result);
    }
    private static double? StraightGuideScale(SweepRecipe recipe,SweepPath guide,Vector3d start,SketchEvaluation first,SketchEvaluation last)
    {
        if(recipe.Path.Curves.Length!=1||!HasLinePrimitive(recipe.Path.Curves[0])||guide.Curves.Length!=1||!HasLinePrimitive(guide.Curves[0]))return null;
        var end=recipe.Path.Placement.Apply(new(last.Point.X,last.Point.Y,0));var (_,ends)=DirectedPath(guide);
        var a=guide.Placement.Apply(new(ends[0].Start.Point.X,ends[0].Start.Point.Y,0))-start;var b=guide.Placement.Apply(new(ends[0].End.Point.X,ends[0].End.Point.Y,0))-end;
        var axis=(end-start).Normalized();
        if(a.Length<=1e-6||b.Length<=1e-6||Math.Abs(a.Dot(axis))>1e-7||Math.Abs(b.Dot(axis))>1e-7||a.Normalized().Dot(b.Normalized())<1-1e-12)return null;
        return b.Length/a.Length;
    }
    private static Shape[] SpineVertices(Shape spine)
    {
        using var wire=global::OCCT.TopoDSFunctions.Wire(spine);var result=new List<Shape>();
        using(var explorer=new global::OCCT.BRepTools_WireExplorer(wire))for(;explorer.More();explorer.Next())result.Add(new Shape(explorer.CurrentVertex()));
        using var start=new global::OCCT.TopoDS_Vertex();using var end=new global::OCCT.TopoDS_Vertex();global::OCCT.TopExp.Vertices(wire,start,end);
        result.Add(new Shape(end));return result.ToArray();
    }
    private static void RequireTouches(Shape result,Shape guide,CancellationToken token)
    {
        var faces=result.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SHELL);var edges=guide.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        try
        {
            foreach(var shape in edges)
            {
                using var edge=global::OCCT.TopoDSFunctions.Edge(shape);using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(edge);
                for(int i=0;i<=16;i++)
                {
                    token.ThrowIfCancellationRequested();
                    using var p=curve.Value(curve.FirstParameter()+(curve.LastParameter()-curve.FirstParameter())*i/16);
                    using var maker=new global::OCCT.BRepBuilderAPI_MakeVertex(p);using var vertex=new Shape(maker.Vertex());
                    if(faces.Min(f=>f.DistanceTo(vertex).Distance)>1e-6)throw CadMessage.Failure("Kernel.SectionLeavesGuide","The section does not stay on the guide here; use a guide that starts on the section and spans the whole path.");
                }
            }
        }
        finally{foreach(var f in faces)f?.Dispose();foreach(var e in edges)e?.Dispose();}
    }
    private static void RequireContained(Shape parent,Shape child,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();using var common=parent.Common(child);
        double childVolume=AuthoringMeasure(child,MassPropertyKind.Volume);
        double commonVolume=AuthoringMeasure(common,MassPropertyKind.Volume);
        if(childVolume<=1e-9||Math.Abs(childVolume-commonVolume)>Math.Max(1e-6,childVolume*1e-7))
            throw CadMessage.Failure("Kernel.GuidedHoleNotContained","A guided hole/island is not contained along the entire authored volume.");
    }
    private static void ValidatePlanarRegion(SketchProfile root,IReadOnlyList<SketchProfile> holes,IReadOnlyList<SketchProfile> islands,CancellationToken token)
    {
        var faces=new List<Shape>();var wires=new List<Shape>();
        try
        {
            foreach(var p in new[]{root}.Concat(holes).Concat(islands))
            {
                faces.Add(OcctSketchProfileGeometry.CreateFace(p,false));RequireClear(faces[^1],token);
                wires.Add(SectionWire(p,RigidTransform3d.Identity,token));
            }
            void Inside(int parent,int child)
            {
                using var common=faces[parent].Common(faces[child]);
                double area=AuthoringMeasure(faces[child],MassPropertyKind.Area);
                if(wires[parent].DistanceTo(wires[child]).Distance<=1e-7||
                    Math.Abs(AuthoringMeasure(common,MassPropertyKind.Area)-area)>Math.Max(1e-7,area*1e-8))
                    throw CadMessage.Failure("Kernel.SectionChildOutsideParent","A section child must be strictly inside its author-selected parent boundary.");
            }
            for(int i=1;i<=holes.Count;i++)
            {
                Inside(0,i);
                for(int j=1;j<i;j++)
                {
                    using var common=faces[i].Common(faces[j]);
                    if(wires[i].DistanceTo(wires[j]).Distance<=1e-7||AuthoringMeasure(common,MassPropertyKind.Area)>1e-8)
                        throw CadMessage.Failure("Kernel.SectionHolesOverlap","Section holes touch or overlap.");
                }
            }
            for(int i=holes.Count+1;i<faces.Count;i++)
            {
                for(int j=holes.Count+1;j<i;j++)
                {
                    using var common=faces[i].Common(faces[j]);
                    if(wires[i].DistanceTo(wires[j]).Distance<=1e-7||AuthoringMeasure(common,MassPropertyKind.Area)>1e-8)
                        throw CadMessage.Failure("Kernel.SectionIslandsOverlap","Section islands touch or overlap.");
                }
                int parents=0;
                for(int j=1;j<=holes.Count;j++)
                {
                    using var common=faces[j].Common(faces[i]);double area=AuthoringMeasure(faces[i],MassPropertyKind.Area);
                    if(wires[j].DistanceTo(wires[i]).Distance>1e-7&&Math.Abs(AuthoringMeasure(common,MassPropertyKind.Area)-area)<Math.Max(1e-7,area*1e-8))parents++;
                }
                if(parents!=1)throw CadMessage.Failure("Kernel.FixedProfileIslandOneHole","A fixed-profile island must belong strictly to exactly one hole.");
            }
        }
        finally{foreach(var face in faces)face?.Dispose();foreach(var wire in wires)wire?.Dispose();}
    }
    private static Shape BuildLoft(LoftRecipe recipe,CancellationToken token,GuidedModelingRecorder? recorder=null)
    {
        var built=new Dictionary<Guid,Shape>();
        try
        {
            for(int station=0;station<recipe.Stations.Length;station++)
            {
                foreach(var parent in recipe.Channels)
                {
                    var children=recipe.Channels.Where(c=>c.Parent==parent.Id).Select(c=>c.Profiles[station]).ToArray();
                    ValidatePlanarRegion(parent.Profiles[station],children,[],token);
                }
            }
            foreach(var channel in recipe.Channels)
            {
                var wires=new List<Shape>();
                var faces=new List<Shape>();
                try
                {
                    for(int i=0;i<recipe.Stations.Length;i++)
                    {
                        wires.Add(SectionWire(channel.Profiles[i],recipe.Stations[i],token));
                        faces.Add(AuthoringPlaced(OcctSketchProfileGeometry.CreateFace(channel.Profiles[i],false),recipe.Stations[i]));
                    }
                    IReadOnlyList<Shape> construction108_2Inputs=faces;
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
                    using var filledSections=new global::OCCT.TopoDS_Shape(construction108_2Value);
                    construction108_2Alias?.Dispose();construction108_2Value?.Dispose();construction108_2Builder?.Dispose();
                    RequireClear(filledSections,token);
                    IReadOnlyList<Shape> construction108_3Inputs=wires;
                    ArgumentNullException.ThrowIfNull(construction108_3Inputs);
                    if(construction108_3Inputs.Count==0)throw new ArgumentException("A compound requires at least one shape.","shapes");
                    using var construction108_3Value=new global::OCCT.TopoDS_Compound();
                    using var construction108_3Builder=new global::OCCT.TopoDS_Builder();
                    construction108_3Builder.MakeCompound(construction108_3Value);
                    using var construction108_3Alias=new global::OCCT.TopoDS_Shape(construction108_3Value);
                    foreach(var construction108_3Child in construction108_3Inputs)
                    {
                        if(construction108_3Child is null)throw new ArgumentException("A shape collection contains null.","shapes");
                        construction108_3Builder.Add(construction108_3Alias,construction108_3Child);
                    }
                    using var input=new global::OCCT.TopoDS_Shape(construction108_3Value);
                    construction108_3Alias?.Dispose();construction108_3Value?.Dispose();construction108_3Builder?.Dispose();
                    RequireClear(input,token);
                    if(IsPrismLoftChannel(recipe,channel))
                    {
                        // Equal directed profiles in equally oriented planes have exact
                        // straight rulings. Avoid rebuilding their offset curves as splines.
                        var delta=recipe.Stations[1].Translation-recipe.Stations[0].Translation;
                        using var direction=new global::OCCT.gp_Vec(delta.X,delta.Y,delta.Z);
                        using var face=recipe.Output==GuidedOutput.Solid?
                            AuthoringPlaced(OcctSketchProfileGeometry.CreateFace(channel.Profiles[0],false,canonicalExpressions:true),recipe.Stations[0]):null;
                        using var prism=(face??wires[0]).Extrude(direction);RequireOutput(prism,recipe.Output,token);
                        if(recipe.Output==GuidedOutput.Solid&&prism.GetTopologySummary().UniqueCounts.SolidCount!=1)
                            throw CadMessage.Failure("Kernel.LoftChannelSplitIntoSolids","A single loft channel unexpectedly split into multiple solids.");
                        recorder?.Record(GuidedModelingOperation.Prism,"loft-channel",channel.Id,null,[face??wires[0]],prism);
                        built.Add(channel.Id,CopyAuthoringShape(prism));continue;
                    }
                    if(recipe.Options is {IsExact:true} exact)
                    {
                        var guides=exact.Guides.Select(g=>AuthoringPlaced(CopyAuthoringShape(DirectedPath(g).Wire),g.Placement)).ToArray();
                        try
                        {
                            using var written=OcctExactLoft.Build(recipe,wires,guides,token);RequireOutput(written,recipe.Output,token);
                            if(recipe.Output==GuidedOutput.Solid&&written.GetTopologySummary().UniqueCounts.SolidCount!=1)
                                throw CadMessage.Failure("Kernel.LoftChannelSplitIntoSolids","A single loft channel unexpectedly split into multiple solids.");
                            recorder?.Record(GuidedModelingOperation.ExactLoft,"loft-channel",channel.Id,null,[..wires,..guides],written);
                            built.Add(channel.Id,CopyAuthoringShape(written));continue;
                        }
                        finally{foreach(var g in guides)g?.Dispose();}
                    }
                    var preparedWires=new List<Shape>();
                    try
                    {
                        static Shape Vertex(Vector3d p)
                        {using var at=new global::OCCT.gp_Pnt(p.X,p.Y,p.Z);using var maker=new global::OCCT.BRepBuilderAPI_MakeVertex(at);return new Shape(maker.Vertex());}
                        if(recipe.Options?.StartPoint is {} startPoint)preparedWires.Add(Vertex(startPoint));
                        for(int i=0;i<wires.Count;i++)preparedWires.Add(PrepareGuidedWire(wires[i],token,recorder,"loft-section",channel.Id,i));
                        if(recipe.Options?.EndPoint is {} endPoint)preparedWires.Add(Vertex(endPoint));
                        var options=new GuidedLoftOptions{Parameterization=(LoftParameterization)(recipe.Options?.Spacing??LoftSpacing.ChordLength),Solid=recipe.Output==GuidedOutput.Solid,
                            Ruled=recipe.Ruled,CorrectCompatibility=true,Tolerance=GuidedCurveTolerance};
                        using var result=GuidedLoft.Build(preparedWires,options);
                        var shape=result.RequireShape();RequireOutput(shape,recipe.Output,token);
                        if(recipe.Output==GuidedOutput.Solid&&shape.GetTopologySummary().UniqueCounts.SolidCount!=1)
                            throw CadMessage.Failure("Kernel.LoftChannelSplitIntoSolids","A single loft channel unexpectedly split into multiple solids.");
                        recorder?.Record(GuidedModelingOperation.Loft,"loft-channel",channel.Id,null,preparedWires,shape,result.Diagnostics,
                            options.Tolerance,degree:options.MaximumDegree,nativeOptions:options);
                        built.Add(channel.Id,CopyAuthoringShape(shape));
                    }
                    finally{foreach(var wire in preparedWires)wire?.Dispose();}
                }
                finally{foreach(var wire in wires)wire?.Dispose();foreach(var face in faces)face?.Dispose();}
            }
            foreach(var channel in recipe.Channels.Where(c=>c.Parent is not null))RequireContained(built[channel.Parent!.Value],built[channel.Id],token);
            foreach(var group in recipe.Channels.Where(c=>c.Parent is not null).GroupBy(c=>c.Parent))
            {
                var siblings=group.ToArray();
                for(int i=0;i<siblings.Length;i++)for(int j=0;j<i;j++)
                {
                    IReadOnlyList<Shape> construction108_4Inputs=[built[siblings[i].Id],built[siblings[j].Id]];
                    ArgumentNullException.ThrowIfNull(construction108_4Inputs);
                    if(construction108_4Inputs.Count==0)throw new ArgumentException("A compound requires at least one shape.","shapes");
                    using var construction108_4Value=new global::OCCT.TopoDS_Compound();
                    using var construction108_4Builder=new global::OCCT.TopoDS_Builder();
                    construction108_4Builder.MakeCompound(construction108_4Value);
                    using var construction108_4Alias=new global::OCCT.TopoDS_Shape(construction108_4Value);
                    foreach(var construction108_4Child in construction108_4Inputs)
                    {
                        if(construction108_4Child is null)throw new ArgumentException("A shape collection contains null.","shapes");
                        construction108_4Builder.Add(construction108_4Alias,construction108_4Child);
                    }
                    using var pair=new global::OCCT.TopoDS_Shape(construction108_4Value);
                    construction108_4Alias?.Dispose();construction108_4Value?.Dispose();construction108_4Builder?.Dispose();
                    RequireClear(pair,token);
                }
            }
            Shape Compose(Guid id)
            {
                Shape current=CopyAuthoringShape(built[id]);
                try
                {
                    foreach(var child in recipe.Channels.Where(c=>c.Parent==id))
                    {
                        using var remove=Compose(child.Id);token.ThrowIfCancellationRequested();
                        var next=current.Cut(remove);
                        try{recorder?.Record(GuidedModelingOperation.BooleanCut,"loft-material",id,null,[current,remove],next);}catch{next?.Dispose();throw;}
                        current?.Dispose();current=next;
                    }
                    RequireOutput(current,recipe.Output,token);return current;
                }
                catch{current?.Dispose();throw;}
            }
            return Compose(recipe.Channels.Single(c=>c.Parent is null).Id);
        }
        finally{foreach(var shape in built.Values)shape?.Dispose();}
    }
}
