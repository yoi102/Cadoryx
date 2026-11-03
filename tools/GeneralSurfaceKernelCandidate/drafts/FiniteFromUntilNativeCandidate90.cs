using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using OcctSharp;
using OcctSharp.Values;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

// Native author candidate only. Document identity, asset leases, persistent
// history and UI must be supplied by the product before this can be enabled.
internal sealed record NativeFiniteSpanMaterial(Shape Result,Shape Material):IDisposable
{
    public void Dispose(){Material.Dispose();Result.Dispose();}
}

internal static class FiniteFromUntilNativeCandidate90
{
    public static NativeFiniteSpanMaterial Build(Shape source,Shape profile,Shape support,
        Shape from,Shape until,Axis3 plane,Direction3d direction,bool addMaterial,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        Shape[] originals=[source,profile,support,from,until];
        var bytes=originals.Select(s=>BrepReferenceSnapshot.Capture(s).CopyBrepBytes()).ToArray();
        var fromData=SurfaceDataReader.ReadNative(from,new(direction.X,direction.Y,direction.Z));
        var untilData=SurfaceDataReader.ReadNative(until,new(direction.X,direction.Y,direction.Z));
        RequireInjective(fromData);RequireInjective(untilData);
        var first=Heights(fromData,plane,direction);var last=Heights(untilData,plane,direction);
        if(first.Low<=1e-6||last.Low<=first.High+1e-6||last.High>1_000_000)
            throw new InvalidDataException("Whole original surface coefficients do not certify positive ordered From/Until separation.");
        double area=Area(profile);if(!double.IsFinite(area)||area<=1e-8)throw new InvalidDataException("Empty complete material profile.");
        double areaBudget=Math.Max(1e-7,area*1e-9);
        using var fromProjection=CertifiedProjectedFace90.Create(from,plane,direction,token);
        using var untilProjection=CertifiedProjectedFace90.Create(until,plane,direction,token);
        RequireCovered(profile,fromProjection,areaBudget);RequireCovered(profile,untilProjection,areaBudget);
        RequireCovered(profile,support,areaBudget);
        token.ThrowIfCancellationRequested();
        // This is the sole construction path. Boolean operations below only
        // measure the material produced by this exact native FromUntil plan.
        using var plan=LimitedFeaturePlan.Create(source,profile,support,new()
        {Limit=LocalFeatureLimit.FromUntil,AddMaterial=addMaterial,Direction=new(direction.X,direction.Y,direction.Z)},from:from,until:until);
        using var built=plan.Build();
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
            using var envelope=profile.Extrude(vector);
            using var outside=Cut(material,envelope);
            if(Volume(outside)>volumeBudget)throw new InvalidDataException("Native material left the whole profile envelope.");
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
                    using var projected=CertifiedProjectedFace90.Create(face,plane,direction,token);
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
            for(int i=0;i<originals.Length;i++)
                if(!bytes[i].SequenceEqual(BrepReferenceSnapshot.Capture(originals[i]).CopyBrepBytes()))
                    throw new InvalidDataException("Native span construction changed an original input.");
            token.ThrowIfCancellationRequested();var output=new NativeFiniteSpanMaterial(result,material);result=null;material=null;return output;
        }
        finally{material?.Dispose();result?.Dispose();}
    }
    private static void RequireInjective(SurfaceData data)
    {
        // Both evaluator alternatives are proved, rather than guessing a
        // native rational flag from nearly uniform raw weights. This draft
        // still requires pinned native dispatch evidence before product use.
        var polynomial=data.Projection with{Poles=data.Projection.Poles.Select(p=>p with{Weight=1}).ToArray()};
        var other=SurfaceProjectionProof.Certify(polynomial);
        if(!data.ProjectionCertificate.IsProved||!other.IsProved)
            throw new InvalidDataException("Complete directional injectivity is unproved for a possible native evaluator basis.");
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
    {if(!shape.GetValidationReport(true,true).IsValid||!shape.GetSelfInterferenceReport().IsClear)throw new InvalidDataException("Native material is invalid or self-interfering.");}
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
