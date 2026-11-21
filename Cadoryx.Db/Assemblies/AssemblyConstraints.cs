using Cadoryx.Db.History;

namespace Cadoryx.Db.Assemblies;

public enum AssemblyConstraintKind { Fixed=0, Coincident=1, Distance=2, ParallelAxes=3, Coaxial=4,
    AngleAxes=5, PlanarMate=6, Tangent=7 }
/// <summary>How the faces of a tangent mate touch (reference face first): a plane with a cylinder, sphere or cone; two cylinder axes; a
/// cylinder axis and a sphere centre (either way round); two sphere centres.</summary>
public enum TangentContact { PlaneCylinder, PlaneSphere, PlaneCone, AxisAxis, AxisPoint, PointAxis, PointPoint }
public enum AssemblyConstraintStatus { Disabled=0, Satisfied=1, Unsatisfied=2, MissingInstance=3,
    DefinitionChanged=4, TopologyStale=5, TopologyAnchorUnsupported=6 }

public sealed record AssemblyConstraintEvaluation(AssemblyConstraintStatus Status,double ErrorMm,string Explanation,
    double AngleErrorRad=0);

/// <summary>Definition IDs and exact paths bind an instance without silently selecting a replacement.
/// Optional topology provenance is diagnostic until a geometric mate solver is implemented.</summary>
public sealed record AssemblyConstraint(AssemblyConstraintId Id,string Name,AssemblyConstraintKind Kind,
    OccurrencePath PrimaryPath,DefinitionId PrimaryDefinitionId,
    OccurrencePath? SecondaryPath=null,DefinitionId? SecondaryDefinitionId=null,
    Vector3d PrimaryLocalPoint=default,Vector3d SecondaryLocalPoint=default,
    double TargetDistanceMm=0,RigidTransform3d? FixedWorld=null,
    TopologyReference? PrimaryTopology=null,TopologyReference? SecondaryTopology=null,
    bool IsEnabled=true,int SchemaVersion=1,
    Vector3d PrimaryLocalAxis=default,Vector3d SecondaryLocalAxis=default,double TargetAngleRad=0,
    AssemblyDatumReference? PrimaryDatum=null,AssemblyDatumReference? SecondaryDatum=null)
{
    /// <summary>A tangent mate between two cylinders (otherwise between a plane and a cylinder).</summary>
    public bool IsCylinderTangent=>Contact==TangentContact.AxisAxis;
    /// <summary>How the two faces of a tangent mate touch; null for other relations or a pair that cannot touch.</summary>
    public TangentContact? Contact=>Kind!=AssemblyConstraintKind.Tangent?null:
        PrimaryDatum is null?TangentContact.PlaneCylinder:ContactOf(PrimaryDatum.Geometry,SecondaryDatum?.Geometry);

    /// <summary>The tangent pairs: reference face first, moving face second.</summary>
    public static TangentContact? ContactOf(AssemblyDatumGeometry primary,AssemblyDatumGeometry? secondary)=>(primary,secondary) switch
    {
        (AssemblyDatumGeometry.PlaneFace,AssemblyDatumGeometry.CylinderFace)=>TangentContact.PlaneCylinder,
        (AssemblyDatumGeometry.PlaneFace,AssemblyDatumGeometry.SphereFace)=>TangentContact.PlaneSphere,
        (AssemblyDatumGeometry.PlaneFace,AssemblyDatumGeometry.ConeFace)=>TangentContact.PlaneCone,
        (AssemblyDatumGeometry.CylinderFace,AssemblyDatumGeometry.CylinderFace)=>TangentContact.AxisAxis,
        (AssemblyDatumGeometry.CylinderFace,AssemblyDatumGeometry.SphereFace)=>TangentContact.AxisPoint,
        (AssemblyDatumGeometry.SphereFace,AssemblyDatumGeometry.CylinderFace)=>TangentContact.PointAxis,
        (AssemblyDatumGeometry.SphereFace,AssemblyDatumGeometry.SphereFace)=>TangentContact.PointPoint,
        _=>null
    };

    /// <summary>
    /// The distance a tangent mate keeps. From a plane: the radius of the cylinder or sphere out along the normal (a cone keeps no
    /// distance: its apex lies on the plane). Between round faces (cylinder axes, sphere centres): the sum of the radii, or their
    /// difference when the smaller one already lies wholly inside the larger (so equal radii touch from outside, except a ball
    /// sitting in a bore as wide as itself, which keeps its centre on the axis: zero). Zero also when the pair cannot touch.
    /// </summary>
    public static double TangentDistance(AssemblyDatumReference primary,AssemblyDatumReference secondary,RigidTransform3d primaryWorld,RigidTransform3d secondaryWorld)
    {
        var contact=ContactOf(primary.Geometry,secondary.Geometry);
        if(contact is null or TangentContact.PlaneCone)return 0;
        if(contact is TangentContact.PlaneCylinder or TangentContact.PlaneSphere)return secondary.RadiusMm;
        double apart=Separation(contact.Value,primaryWorld.Apply(primary.LocalPoint),primaryWorld.Rotation.Rotate(primary.LocalAxis),
            secondaryWorld.Apply(secondary.LocalPoint),secondaryWorld.Rotation.Rotate(secondary.LocalAxis));
        double small=Math.Min(primary.RadiusMm,secondary.RadiusMm),large=Math.Max(primary.RadiusMm,secondary.RadiusMm);
        // A ball as wide as the bore it sits in touches it all round: its centre is on the axis.
        if(contact is TangentContact.AxisPoint or TangentContact.PointAxis&&large-small<=1e-9&&apart<small)return 0;
        bool inside=large-small>1e-9&&apart+small<=large+1e-9;
        return inside?Math.Abs(primary.RadiusMm-secondary.RadiusMm):primary.RadiusMm+secondary.RadiusMm;
    }

    /// <summary>How far apart two round faces are: axis to axis, axis to centre or centre to centre.</summary>
    private static double Separation(TangentContact contact,Vector3d pointA,Vector3d axisA,Vector3d pointB,Vector3d axisB)
    {
        var between=pointB-pointA;
        return contact switch
        {
            TangentContact.AxisAxis or TangentContact.AxisPoint=>(between-axisA*between.Dot(axisA)).Length,
            TangentContact.PointAxis=>(between-axisB*between.Dot(axisB)).Length,
            _=>between.Length
        };
    }

    /// <summary>How many residual rows <see cref="TangentResidual"/> gives for a contact.</summary>
    public static int TangentRows(TangentContact contact,double target)=>contact switch
    {
        TangentContact.AxisAxis=>4,TangentContact.PlaneCylinder or TangentContact.PlaneCone=>2,
        TangentContact.AxisPoint or TangentContact.PointAxis when target==0=>3,_=>1
    };

    /// <summary>
    /// The residuals of a tangent mate (all zero when the faces touch) for world points and directions of both datums. A plane is a
    /// point and its outward normal; a cylinder a point on its axis and the axis; a sphere its centre; a cone its apex and its
    /// axis into the opening, which lies on the plane along a line when the apex is on the plane and the axis leans out by the
    /// half-angle.
    /// </summary>
    public static double[] TangentResidual(TangentContact contact,Vector3d pointA,Vector3d axisA,Vector3d pointB,Vector3d axisB,double target,double halfAngle)
    {
        var between=pointB-pointA;
        return contact switch
        {
            TangentContact.PlaneCylinder=>[axisA.Dot(axisB),between.Dot(axisA)-target],
            TangentContact.PlaneSphere=>[between.Dot(axisA)-target],
            TangentContact.PlaneCone=>[between.Dot(axisA),axisB.Dot(axisA)-Math.Sin(halfAngle)],
            TangentContact.AxisAxis=>[..Cross(axisA,axisB),Separation(contact,pointA,axisA,pointB,axisB)-target],
            // A ball seated in a bore of its own size: the centre on the axis (a smooth residual, unlike a distance of zero).
            TangentContact.AxisPoint when target==0=>Vector(between-axisA*between.Dot(axisA)),
            TangentContact.PointAxis when target==0=>Vector(between-axisB*between.Dot(axisB)),
            _=>[Separation(contact,pointA,axisA,pointB,axisB)-target]
        };
        static double[] Cross(Vector3d a,Vector3d b)=>Vector(a.Cross(b));
        static double[] Vector(Vector3d v)=>[v.X,v.Y,v.Z];
    }

    public void Validate(DocumentId document)
    {
        CadGuard.Id(Id);CadGuard.Name(Name);CadGuard.Id(PrimaryDefinitionId);
        PrimaryLocalPoint.Validate();SecondaryLocalPoint.Validate();
        PrimaryLocalAxis.Validate();SecondaryLocalAxis.Validate();
        if(SchemaVersion is not (1 or 2)||SchemaVersion==1&&(PrimaryDatum is not null||SecondaryDatum is not null)||
            SchemaVersion==2&&(PrimaryDatum is null||SecondaryDatum is null)||
            !Enum.IsDefined(Kind)||PrimaryPath is null||PrimaryPath.DocumentId!=document||
            PrimaryPath.Slots.IsEmpty||PrimaryPath.Slots.Length>128||!double.IsFinite(TargetDistanceMm)||TargetDistanceMm<0||
            !double.IsFinite(TargetAngleRad)||TargetAngleRad<0||TargetAngleRad>Math.PI||
            Kind!=AssemblyConstraintKind.AngleAxes&&TargetAngleRad!=0)
            throw new CadValidationException("Invalid assembly constraint.");
        if(Kind==AssemblyConstraintKind.Fixed)
        {
            if(FixedWorld is not {} world||SecondaryPath is not null||SecondaryDefinitionId is not null||TargetDistanceMm!=0)
                throw new CadValidationException("Fixed constraint requires one instance and a world pose.");
            world.Validate();
        }
        else if(SecondaryPath is null||SecondaryDefinitionId is not {} secondary||
                SecondaryPath.DocumentId!=document||SecondaryPath.Slots.IsEmpty||SecondaryPath.Slots.Length>128||
                PrimaryPath.Equals(SecondaryPath)||
                FixedWorld is not null||Kind is not (AssemblyConstraintKind.Distance or AssemblyConstraintKind.Tangent)&&TargetDistanceMm!=0)
            throw new CadValidationException("Pair constraint requires two distinct instance paths.");
        else CadGuard.Id(secondary);
        if(Kind is AssemblyConstraintKind.ParallelAxes or AssemblyConstraintKind.Coaxial or
            AssemblyConstraintKind.AngleAxes or AssemblyConstraintKind.PlanarMate or AssemblyConstraintKind.Tangent)
        {
            if(PrimaryLocalAxis.Length<1e-10||SecondaryLocalAxis.Length<1e-10||
               Math.Abs(PrimaryLocalAxis.Length-1)>1e-8||Math.Abs(SecondaryLocalAxis.Length-1)>1e-8)
                throw new CadValidationException("Assembly axes must be unit directions.");
        }
        else if(PrimaryLocalAxis!=Vector3d.Zero||SecondaryLocalAxis!=Vector3d.Zero)
            throw new CadValidationException("Point relations cannot contain axis directions.");
        foreach(var reference in new[]{PrimaryTopology,SecondaryTopology}.OfType<TopologyReference>())
        {
            reference.Validate();
            if(reference.DocumentId!=document||reference.Policy!=TopologyRebindPolicy.ExactRevision)
                throw new CadValidationException("Assembly topology provenance must be exact and local.");
        }
        if(Kind==AssemblyConstraintKind.Fixed&&SecondaryTopology is not null)
            throw new CadValidationException("Fixed constraint has no second topology anchor.");
        if(Kind==AssemblyConstraintKind.Fixed&&(PrimaryDatum is not null||SecondaryDatum is not null)||
           PrimaryDatum is not null&&PrimaryTopology is not null||
           SecondaryDatum is not null&&SecondaryTopology is not null)
            throw new CadValidationException("Assembly datum and legacy topology anchors cannot overlap.");
        if(Kind==AssemblyConstraintKind.PlanarMate&&
            (PrimaryDatum is {} planeA&&planeA.Geometry!=AssemblyDatumGeometry.PlaneFace||
             SecondaryDatum is {} planeB&&planeB.Geometry!=AssemblyDatumGeometry.PlaneFace)||
           Kind==AssemblyConstraintKind.Coaxial&&
            (PrimaryDatum is {} axialA&&axialA.Geometry==AssemblyDatumGeometry.PlaneFace||
             SecondaryDatum is {} axialB&&axialB.Geometry==AssemblyDatumGeometry.PlaneFace)||
           Kind is AssemblyConstraintKind.ParallelAxes or AssemblyConstraintKind.Coaxial or AssemblyConstraintKind.AngleAxes&&
            (PrimaryDatum?.Geometry==AssemblyDatumGeometry.SphereFace||SecondaryDatum?.Geometry==AssemblyDatumGeometry.SphereFace)||
           Kind==AssemblyConstraintKind.Tangent&&
            (PrimaryDatum is not null&&Contact is null||
             (Contact==TangentContact.PlaneCone?TargetDistanceMm!=0:
              TargetDistanceMm<0||TargetDistanceMm==0&&!(Contact is TangentContact.AxisPoint or TangentContact.PointAxis&&
                PrimaryDatum is {} seatA&&SecondaryDatum is {} seatB&&Math.Abs(seatA.RadiusMm-seatB.RadiusMm)<=1e-9))))
            throw new CadValidationException("The selected analytic datum kind does not match the relation.");
        foreach(var datum in new[]{PrimaryDatum,SecondaryDatum}.OfType<AssemblyDatumReference>())datum.Validate(document);
        if(PrimaryDatum is {} first&&(!first.Path.Equals(PrimaryPath)||first.DefinitionId!=PrimaryDefinitionId||
            first.LocalPoint!=PrimaryLocalPoint||PrimaryLocalAxis!=Vector3d.Zero&&first.LocalAxis!=PrimaryLocalAxis)||
           SecondaryDatum is {} secondDatum&&(!secondDatum.Path.Equals(SecondaryPath)||
            secondDatum.DefinitionId!=SecondaryDefinitionId||secondDatum.LocalPoint!=SecondaryLocalPoint||
            SecondaryLocalAxis!=Vector3d.Zero&&secondDatum.LocalAxis!=SecondaryLocalAxis))
            throw new CadValidationException("Assembly datum does not match its relation endpoint.");
    }

    public AssemblyConstraintEvaluation Evaluate(DocumentSnapshot document)=>
        Evaluate(document,document.EnumerateOccurrences().ToDictionary(o=>o.Path));

    public AssemblyConstraintEvaluation Evaluate(DocumentSnapshot document,
        IReadOnlyDictionary<OccurrencePath,CadOccurrence> occurrences)
    {
        Validate(document.Id);
        if(!IsEnabled)return new(AssemblyConstraintStatus.Disabled,0,"Constraint is disabled.");
        if(!occurrences.TryGetValue(PrimaryPath,out var a)||
           SecondaryPath is {} second&&!occurrences.TryGetValue(second,out _))
            return new(AssemblyConstraintStatus.MissingInstance,0,"An exact instance path no longer exists.");
        CadOccurrence? b=SecondaryPath is {} path?occurrences[path]:null;
        if(a.DefinitionId!=PrimaryDefinitionId||b is not null&&b.DefinitionId!=SecondaryDefinitionId)
            return new(AssemblyConstraintStatus.DefinitionChanged,0,"An instance now refers to another definition; reselect it explicitly.");
        if(Kind==AssemblyConstraintKind.Fixed)
        {
            var expected=FixedWorld!.Value;var actual=a.WorldTransform;
            double error=(actual.Translation-expected.Translation).Length;
            var rotation=actual.Rotation;var target=expected.Rotation;
            double dot=Math.Abs(rotation.X*target.X+rotation.Y*target.Y+rotation.Z*target.Z+rotation.W*target.W);
            if(error>1e-7||dot<1-1e-10)
                return new(AssemblyConstraintStatus.Unsatisfied,error,"Fixed world pose has changed.");
        }
        bool Stale(TopologyReference? reference,DefinitionId definition)
        {
            if(reference is null)return false;
            return document.Definitions[definition] is not PartDefinition||
                !document.Features.TryGetValue(reference.FeatureId,out var feature)||feature.PartId!=definition||
                feature.OutputBodyId!=reference.OutputBodyId||feature.Result.Revision!=reference.OriginRevision||feature.IsStale||
                !document.Bodies.TryGetValue(reference.OutputBodyId,out var body)||body.Geometry.Revision!=reference.OriginRevision;
        }
        if(Stale(PrimaryTopology,PrimaryDefinitionId)||b is not null&&Stale(SecondaryTopology,SecondaryDefinitionId!.Value))
            return new(AssemblyConstraintStatus.TopologyStale,0,"An exact topology source is missing or changed; reselect it explicitly.");
        if(PrimaryDatum is {} primaryDatum&&!primaryDatum.IsCurrent(document,PrimaryPath,PrimaryDefinitionId)||
           SecondaryDatum is {} secondaryDatum&&(!secondaryDatum.IsCurrent(document,SecondaryPath!,SecondaryDefinitionId!.Value)))
            return new(AssemblyConstraintStatus.TopologyStale,0,"An exact BRep datum changed; reselect its face or edge.");
        if(PrimaryTopology is not null||SecondaryTopology is not null)
            return new(AssemblyConstraintStatus.TopologyAnchorUnsupported,0,"Topology provenance is recorded but geometric mate solving is not available.");
        if(Kind==AssemblyConstraintKind.Fixed)
            return new(AssemblyConstraintStatus.Satisfied,0,"Fixed world pose is unchanged.");
        if(Contact is {} contact)
        {
            // The residuals say how far the faces are from touching: a gap (mm) and, where the faces must also be turned, a tilt.
            var pointA=a.WorldTransform.Apply(PrimaryLocalPoint);var axisA=a.WorldTransform.Rotation.Rotate(PrimaryLocalAxis);
            var pointB=b!.WorldTransform.Apply(SecondaryLocalPoint);var axisB=b.WorldTransform.Rotation.Rotate(SecondaryLocalAxis);
            var r=TangentResidual(contact,pointA,axisA,pointB,axisB,TargetDistanceMm,SecondaryDatum?.HalfAngleRad??0);
            var (gap,tilt)=contact switch
            {
                TangentContact.PlaneCylinder=>(Math.Abs(r[1]),Math.Asin(Math.Min(1,Math.Abs(r[0])))),
                TangentContact.PlaneCone=>(Math.Abs(r[0]),Math.Abs(Math.Asin(Math.Clamp(axisB.Dot(axisA),-1,1))-SecondaryDatum!.HalfAngleRad)),
                TangentContact.AxisAxis=>(Math.Abs(r[3]),Math.Asin(Math.Min(1,axisA.Cross(axisB).Length))),
                _=>(Math.Sqrt(r.Sum(x=>x*x)),0d)
            };
            string touching=contact switch
            {
                TangentContact.PlaneCylinder=>"The cylinder touches the plane.",
                TangentContact.PlaneSphere=>"The sphere touches the plane.",
                TangentContact.PlaneCone=>"The cone lies on the plane along a line.",
                TangentContact.AxisAxis=>"The cylinders touch along a line.",
                TangentContact.PointPoint=>"The spheres touch.",
                _=>"The sphere touches the cylinder."
            };
            string apart=contact switch
            {
                TangentContact.PlaneCylinder=>"The cylinder is tilted to the plane or not one radius away.",
                TangentContact.PlaneSphere=>"The sphere centre is not one radius from the plane.",
                TangentContact.PlaneCone=>"The cone apex is off the plane or the cone does not lean onto it.",
                TangentContact.AxisAxis=>"The cylinder axes are not parallel or not the touching distance apart.",
                _=>"The round faces are not the touching distance apart."
            };
            return tilt<=1e-7&&gap<=1e-7
                ?new(AssemblyConstraintStatus.Satisfied,gap,touching,tilt)
                :new(AssemblyConstraintStatus.Unsatisfied,gap,apart,tilt);
        }
        if(Kind is AssemblyConstraintKind.ParallelAxes or AssemblyConstraintKind.Coaxial or
            AssemblyConstraintKind.AngleAxes or AssemblyConstraintKind.PlanarMate)
        {
            var directionA=a.WorldTransform.Rotation.Rotate(PrimaryLocalAxis);
            var directionB=b!.WorldTransform.Rotation.Rotate(SecondaryLocalAxis);
            var dot=Math.Clamp(directionA.Dot(directionB),-1,1);
            var angular=Kind switch
            {
                AssemblyConstraintKind.AngleAxes=>Math.Abs(Math.Acos(dot)-TargetAngleRad),
                AssemblyConstraintKind.PlanarMate=>Math.Acos(-dot),
                _=>Math.Acos(Math.Abs(dot))
            };
            double radial=0;
            if(Kind==AssemblyConstraintKind.Coaxial)
            {
                var between=b.WorldTransform.Apply(SecondaryLocalPoint)-a.WorldTransform.Apply(PrimaryLocalPoint);
                radial=(between-directionA*between.Dot(directionA)).Length;
            }
            else if(Kind==AssemblyConstraintKind.PlanarMate)
            {
                var between=b.WorldTransform.Apply(SecondaryLocalPoint)-a.WorldTransform.Apply(PrimaryLocalPoint);
                radial=Math.Abs(between.Dot(directionA));
            }
            return angular<=1e-7&&radial<=1e-7
                ?new(AssemblyConstraintStatus.Satisfied,radial,"Assembly datum relation is satisfied.",angular)
                :new(AssemblyConstraintStatus.Unsatisfied,radial,"Datum angle or offset differs.",angular);
        }
        double distance=(a.WorldTransform.Apply(PrimaryLocalPoint)-b!.WorldTransform.Apply(SecondaryLocalPoint)).Length;
        double residual=Math.Abs(distance-TargetDistanceMm);
        return residual<=1e-7
            ?new(AssemblyConstraintStatus.Satisfied,residual,"Anchor distance is satisfied.")
            :new(AssemblyConstraintStatus.Unsatisfied,residual,"Anchor distance differs from the target.");
    }
}
