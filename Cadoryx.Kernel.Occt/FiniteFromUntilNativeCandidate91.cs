using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using OcctSharp.OwnedValues;
using OcctSharp;
using OcctSharp.Values;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

// Native construction and material proof. The production adapter supplies
// document identity, exact member selection, asset leases and replay guards.
internal static partial class FiniteFromUntilNativeCandidate91
{
    public static NativeFiniteSpanMaterial Build(Shape source,Shape profile,Shape support,
        Shape from,Shape until,Axis3 plane,Direction3d direction,bool addMaterial,CancellationToken token=default,
        Shape? fromGraph=null,Shape? untilGraph=null)
    {
        token.ThrowIfCancellationRequested();
        using var unit=new global::OCCT.gp_Dir(direction.X,direction.Y,direction.Z);var components=(X: unit.X(), Y: unit.Y(), Z: unit.Z());
        direction=new(components.X,components.Y,components.Z);
        Shape[] originals=new[]{source,profile,support,from,until}.Concat(new[]{fromGraph,untilGraph}.OfType<Shape>()).ToArray();
        var bytes=originals.Select(s=>BrepReferenceSnapshot.Capture(s).CopyBrepBytes()).ToArray();
        double area=Area(profile),areaBudget=Math.Max(1e-7,area*1e-9);
        if(!double.IsFinite(area)||area<=1e-8)throw new InvalidDataException("Empty complete material profile.");
        RequireCovered(profile,support,areaBudget);

        // A private enclosing backwards prism makes the complete authored span
        // independent of which part of it already belongs to the real source.
        // Its span is still constructed by native FromUntil, with all original
        // finite cap/domain proofs below. Booleans only verify the author plan.
        using var footprint=CreateScaffoldFootprint(profile,plane);
        using var backwards=new global::OCCT.gp_Vec(-direction.X,-direction.Y,-direction.Z);
        using var scaffold=footprint.Extrude(backwards);RequireValid(scaffold);
        var scaffoldFaces=scaffold.GetFaces();
        try
        {
            var starts=scaffoldFaces.Where(f=>f.GetFaceSurfaceSnapshot().SurfaceType==SurfaceGeometryType.Plane&&
                Math.Abs(IntersectionArea(f,profile)-area)<=areaBudget).ToArray();
            if(starts.Length!=1)throw new InvalidDataException("Private native span scaffold needs one exact complete profile support.");
            double scaffoldArea=Area(footprint);
            if(Math.Abs(Volume(scaffold)-scaffoldArea*Math.Abs(plane.Normal.X*direction.X+plane.Normal.Y*direction.Y+plane.Normal.Z*direction.Z))>
                Math.Max(1e-6,scaffoldArea*1e-9))throw new InvalidDataException("Private scaffold does not preserve its complete enclosing domain.");
            using var authored=BuildWholeSpan(scaffold,profile,starts[0],from,until,plane,direction,true,token,fromGraph,untilGraph);
            token.ThrowIfCancellationRequested();
            using var plan=LimitedFeaturePlan.Create(source,profile,support,new()
            {Limit=LocalFeatureLimit.FromUntil,AddMaterial=addMaterial,Direction=new(direction.X,direction.Y,direction.Z)},from:from,until:until);
            using var built=plan.Build();
            if(!built.Diagnostics.AlgorithmDone||!built.Diagnostics.ShapeIsValid)
                throw new InvalidDataException("Native FromUntil on original source failed: "+built.Diagnostics.Message);
            Shape? result=null;Shape? changed=null;
            try
            {
                using(var copy=RepairSnapshot.Create(built.RequireShape()))result=copy.CopyShape();
                RequireValid(result);
                changed=addMaterial?Cut(result,source):Cut(source,result);RequireValid(changed);
                double before=Volume(source),after=Volume(result),amount=Volume(changed),budget=Math.Max(1e-6,before*1e-9);
                using var nested=Common(source,result);
                if(amount<=budget||Math.Abs(Volume(nested)-Math.Min(before,after))>budget||
                    Math.Abs((addMaterial?after-before:before-after)-amount)>budget)
                    throw new InvalidDataException("Original-source native result is not the authored nested change.");
                using var intended=addMaterial?Cut(authored.Material,source):Common(authored.Material,source);
                using var unexpected=Cut(changed,intended);using var missing=Cut(intended,changed);
                if(Volume(unexpected)>budget||Volume(missing)>budget||Math.Abs(Volume(intended)-amount)>budget)
                    throw new InvalidDataException("Native changed material differs from the complete span's exact Boolean relation to the original source.");
                for(int i=0;i<originals.Length;i++)
                    if(!bytes[i].SequenceEqual(BrepReferenceSnapshot.Capture(originals[i]).CopyBrepBytes()))
                        throw new InvalidDataException("Native partial-overlap authoring changed an original input.");
                token.ThrowIfCancellationRequested();var output=new NativeFiniteSpanMaterial(result,changed);result=null;changed=null;return output;
            }
            finally{changed?.Dispose();result?.Dispose();}
        }
        finally{foreach(var face in scaffoldFaces)face.Dispose();}
    }

    private static Shape CreateScaffoldFootprint(Shape profile,Axis3 plane)
    {
        // A native whole-shape enclosure chooses only this disposable support.
        // It never approximates authored curves or replaces a finite limit.
        var bounds=profile.GetBoundingBox();var o=plane.Origin;var x=plane.XDirection;var y=plane.YDirection;
        var coordinates=(from px in new[]{bounds.Minimum.X,bounds.Maximum.X}
                         from py in new[]{bounds.Minimum.Y,bounds.Maximum.Y}
                         from pz in new[]{bounds.Minimum.Z,bounds.Maximum.Z}
                         select (X:(px-o.X)*x.X+(py-o.Y)*x.Y+(pz-o.Z)*x.Z,
                                 Y:(px-o.X)*y.X+(py-o.Y)*y.Y+(pz-o.Z)*y.Z)).ToArray();
        double left=coordinates.Min(p=>p.X)-1,right=coordinates.Max(p=>p.X)+1,
            bottom=coordinates.Min(p=>p.Y)-1,top=coordinates.Max(p=>p.Y)+1;
        if(new[]{left,right,bottom,top}.Any(v=>!double.IsFinite(v))||left>=right||bottom>=top)
            throw new InvalidDataException("No finite private support enclosure.");
        SketchPoint2d[] points=[new(left,bottom),new(right,bottom),new(right,top),new(left,top)];
        var loop=SketchCurveChain2d.Create(Enumerable.Range(0,4).Select(i=>SketchCurve2d.Segment(points[i],points[(i+1)%4])).ToArray(),true,1e-7);
        return SketchProfile2d.Create(loop,[],1e-7).CreateFace(new(new(o.X,o.Y,o.Z),new(x.X,x.Y,x.Z),new(y.X,y.Y,y.Z)));
    }

    private static NativeFiniteSpanMaterial BuildWholeSpan(Shape source,Shape profile,Shape support,
        Shape from,Shape until,Axis3 plane,Direction3d direction,bool addMaterial,CancellationToken token,
        Shape? fromGraph,Shape? untilGraph)
    {
        token.ThrowIfCancellationRequested();
        Shape[] originals=[source,profile,support,from,until];
        var bytes=originals.Select(s=>BrepReferenceSnapshot.Capture(s).CopyBrepBytes()).ToArray();
        using var limits=CreateLimitDomainProof(profile,from,until,plane,direction,token,fromGraph,untilGraph);
        limits.ConfirmOrderedDomain(token);
        var last=limits.UntilHeights;
        if(!last.IsValid||last.High<=0)throw new InvalidDataException("Finite limit proof lacks a positive finite envelope bound.");
        double area=Area(profile);if(!double.IsFinite(area)||area<=1e-8)throw new InvalidDataException("Empty complete material profile.");
        double areaBudget=Math.Max(1e-7,area*1e-9);
        using var fromProjection=limits.ProjectLimit(true,token);
        using var untilProjection=limits.ProjectLimit(false,token);
        RequireCovered(profile,fromProjection,areaBudget);RequireCovered(profile,untilProjection,areaBudget);
        RequireCovered(profile,support,areaBudget);
        RequireUnchanged(originals,bytes,"surface/profile proof");
        limits.ConfirmInputState(token);
        token.ThrowIfCancellationRequested();
        // This is the sole construction path. Boolean operations below only
        // measure the material produced by this exact native FromUntil plan.
        using var plan=LimitedFeaturePlan.Create(source,profile,support,new()
        {Limit=LocalFeatureLimit.FromUntil,AddMaterial=addMaterial,Direction=new(direction.X,direction.Y,direction.Z)},from:from,until:until);
        RequireUnchanged(originals,bytes,"plan creation");
        limits.ConfirmInputState(token);
        using var built=plan.Build();
        RequireUnchanged(originals,bytes,"plan build");
        limits.ConfirmInputState(token);
        if(!built.Diagnostics.AlgorithmDone||!built.Diagnostics.ShapeIsValid)
            throw new InvalidDataException("Native FromUntil failed: "+built.Diagnostics.Message);
        Shape? result=null;Shape? material=null;
        try
        {
            using(var copy=RepairSnapshot.Create(built.RequireShape()))result=copy.CopyShape();
            RequireValid(result);
            material=addMaterial?Cut(result,source):Cut(source,result);RequireValid(material);
            double before=Volume(source),after=Volume(result),changed=Volume(material);
            double volumeBudget=Math.Max(1e-6,before*1e-9);
            using var nested=Common(source,result);
            if(changed<=volumeBudget||Math.Abs(Volume(nested)-Math.Min(before,after))>volumeBudget||
                Math.Abs((addMaterial?after-before:before-after)-changed)>volumeBudget)
                throw new InvalidDataException("Native FromUntil material is not the authored nested change.");
            double length=last.High+Math.Max(1,last.High*.01);
            using var vector=new global::OCCT.gp_Vec(direction.X*length,direction.Y*length,direction.Z*length);
            // OCCT prism construction may attach side pcurves to its profile
            // edges. This is verification geometry, so it must own independent
            // topology and geometry rather than mutate the original author.
            using var envelopeSnapshot=RepairSnapshot.Create(profile);
            using var envelopeProfile=envelopeSnapshot.CopyShape();
            using var envelope=envelopeProfile.Extrude(vector);
            using var outside=Cut(material,envelope);
            if(Volume(outside)>volumeBudget)throw new InvalidDataException("Native material left the whole profile envelope.");
            RequireUnchanged(originals,bytes,"material/envelope proof");
            limits.ConfirmInputState(token);
            using var end=profile.Transformed(ShapeTransform.CreateTranslation(direction.X*length,direction.Y*length,direction.Z*length));
            var envelopeFaces=envelope.GetFaces();var materialFaces=material.GetFaces();
            Shape? missingFrom=null;Shape? missingUntil=null;
            try
            {
                using(var copy=RepairSnapshot.Create(profile))missingFrom=copy.CopyShape();
                using(var copy=RepairSnapshot.Create(profile))missingUntil=copy.CopyShape();
                var sides=envelopeFaces.Where(f=>IntersectionArea(f,profile)<=areaBudget&&IntersectionArea(f,end)<=areaBudget).ToArray();
                Shape[] allowed=[..sides,from,until];double fromArea=0,untilArea=0;
                foreach(var face in materialFaces)
                {
                    token.ThrowIfCancellationRequested();double faceArea=Area(face),budget=Math.Max(1e-7,faceArea*1e-9);
                    using var remainder=SubtractDomains(face,allowed,token);
                    if(Area(remainder)>budget)throw new InvalidDataException("Native material boundary is outside original sides/From/Until domains.");
                    double onFrom=IntersectionArea(face,from),onUntil=IntersectionArea(face,until);
                    if(onFrom<=budget&&onUntil<=budget)continue;
                    if(onFrom>budget&&onUntil>budget||Math.Abs(Math.Max(onFrom,onUntil)-faceArea)>budget)
                        throw new InvalidDataException("A native cap is not wholly covered by exactly one original finite limit.");
                    bool fromCap=onFrom>budget;
                    limits.ConfirmCapBranch(face,fromCap,token);
                    using var projected=limits.ProjectCap(material,face,fromCap,token);
                    using var extra=Cut(projected,profile);
                    if(Area(extra)>areaBudget)throw new InvalidDataException("Projected cap exceeds the complete authored material.");
                    if(onFrom>budget){fromArea+=Area(projected);var next=Cut(missingFrom,projected);missingFrom.Dispose();missingFrom=next;}
                    else{untilArea+=Area(projected);var next=Cut(missingUntil,projected);missingUntil.Dispose();missingUntil=next;}
                }
                if(Area(missingFrom)>areaBudget||Area(missingUntil)>areaBudget||
                    Math.Abs(fromArea-area)>areaBudget||Math.Abs(untilArea-area)>areaBudget)
                    throw new InvalidDataException("Native From/Until caps do not each cover the entire material once, including every hole.");
            }
            finally
            {
                missingFrom?.Dispose();missingUntil?.Dispose();
                foreach(var face in envelopeFaces)face.Dispose();foreach(var face in materialFaces)face.Dispose();
            }
            RequireUnchanged(originals,bytes,"complete cap proof");
            limits.ConfirmInputState(token);
            token.ThrowIfCancellationRequested();var output=new NativeFiniteSpanMaterial(result,material);result=null;material=null;return output;
        }
        finally{material?.Dispose();result?.Dispose();}
    }
    private static void RequireUnchanged(Shape[] originals,byte[][] bytes,string stage)
    {
        string[] roles=["source","profile","support","From","Until"];
        for(int i=0;i<originals.Length;i++)
            if(!bytes[i].SequenceEqual(BrepReferenceSnapshot.Capture(originals[i]).CopyBrepBytes()))
                throw new InvalidDataException($"Native span {stage} changed original {roles[i]} input.");
    }
    private static void RequireInjective(Shape original,Direction3d direction,CancellationToken token)
    {
        var certificate=NativeSurfaceEvaluatorProof91.Certify(original,new(direction.X,direction.Y,direction.Z),token);
        if(!certificate.Projection.IsProved)
            throw new InvalidDataException("Complete native evaluator injectivity is unproved: "+certificate.Projection.Basis.Reason);
    }
    private static Interval Heights(SurfaceData data,Axis3 plane,Direction3d d)
    {
        var n=plane.Normal;var o=plane.Origin;
        var denominator=Interval.Point(n.X)*Interval.Point(d.X)+Interval.Point(n.Y)*Interval.Point(d.Y)+Interval.Point(n.Z)*Interval.Point(d.Z);
        return Interval.Hull(data.Definition.Poles.Select(p=>(
            (Interval.Point(p.X)-Interval.Point(o.X))*Interval.Point(n.X)+
            (Interval.Point(p.Y)-Interval.Point(o.Y))*Interval.Point(n.Y)+
            (Interval.Point(p.Z)-Interval.Point(o.Z))*Interval.Point(n.Z))/denominator));
    }
    private static Shape Common(Shape a,Shape b)=>Boolean(a,b,false);
    private static Shape Cut(Shape a,Shape b)=>Boolean(a,b,true);
    private static Shape Boolean(Shape a,Shape b,bool cut)
    {
        using var first=RepairSnapshot.Create(a);using var second=RepairSnapshot.Create(b);
        using var left=first.CopyShape();using var right=second.CopyShape();return cut?left.Cut(right):left.Common(right);
    }
    private static double IntersectionArea(Shape a,Shape b){using var common=Common(a,b);return Area(common);}
    private static void RequireCovered(Shape profile,Shape domain,double budget)
    {using var missing=Cut(profile,domain);if(Area(missing)>budget)throw new InvalidDataException("A finite input does not cover the whole material profile.");}
    private static Shape SubtractDomains(Shape face,IReadOnlyList<Shape> domains,CancellationToken token)
    {
        using var copy=RepairSnapshot.Create(face);var rest=copy.CopyShape();
        try{foreach(var domain in domains){token.ThrowIfCancellationRequested();var next=Cut(rest,domain);rest.Dispose();rest=next;}return rest;}
        catch{rest.Dispose();throw;}
    }
    private static void RequireValid(Shape shape)
    {
        if(!shape.GetValidationReport(true,true).IsValid||!shape.GetSelfInterferenceReport().IsClear)
            throw new InvalidDataException("Native material is invalid or self-interfering.");
        if(shape.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)return;
        var summary=shape.GetTopologySummary();
        if(shape.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPOUND||summary.UniqueCounts.SolidCount<1||summary.UniqueCounts.CompSolidCount!=0||
            summary.UniqueCounts.SolidCount!=summary.OccurrenceCounts.SolidCount)
            throw new InvalidDataException("Native material must contain complete independent solids.");
        var solids=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
        try
        {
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
            using var covered=new global::OCCT.TopoDS_Shape(construction108_1Value);
            construction108_1Alias.Dispose();construction108_1Value.Dispose();construction108_1Builder.Dispose();
            var coverage=covered.GetTopologySummary();
            if(summary.UniqueCounts with{CompoundCount=0}!=coverage.UniqueCounts with{CompoundCount=0}||
                summary.OccurrenceCounts with{CompoundCount=0}!=coverage.OccurrenceCounts with{CompoundCount=0})
                throw new InvalidDataException("Native material has loose or repeated topology outside its complete solids.");
        }
        finally{foreach(var solid in solids)solid.Dispose();}
    }
    private static double Area(Shape shape)=>Measure(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,InspectionPropertyKind.Area);
    private static double Volume(Shape shape)=>Measure(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID,InspectionPropertyKind.Volume);
    private static double Measure(Shape shape,global::OCCT.TopAbs_ShapeEnum kind,InspectionPropertyKind property)
    {
        static double Finite(double value)
        {if(!double.IsFinite(value)||value<0)throw new InvalidDataException("Native material measure is not finite.");return value;}
        if(shape.ShapeType()==kind)return Finite(Math.Abs((property==InspectionPropertyKind.Volume?shape.InspectAdaptiveVolumeProperties(1e-11).Properties.Mass:shape.InspectAdaptiveProperties(property,1e-11).Properties.Mass)));
        var parts=shape.GetSubShapes(kind);try{return Finite(parts.Sum(p=>Finite(Math.Abs((property==InspectionPropertyKind.Volume?p.InspectAdaptiveVolumeProperties(1e-11).Properties.Mass:p.InspectAdaptiveProperties(property,1e-11).Properties.Mass)))));}
        finally{foreach(var part in parts)part.Dispose();}
    }
}
