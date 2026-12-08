using Cadoryx.Db.History;

namespace Cadoryx.Db.Assemblies;

public enum AssemblyConstraintKind { Fixed=0, Coincident=1, Distance=2, ParallelAxes=3, Coaxial=4,
    AngleAxes=5, PlanarMate=6, Tangent=7 }
/// <summary>How the faces of a tangent mate touch (reference face first): a plane with a cylinder, sphere, cone or torus; two cylinder
/// axes; a cylinder axis and a sphere centre (either way round); two sphere centres; a cylinder and a cone along a line (either way
/// round); two cones along a line; a torus seated round a cylinder or leaning on its side (either way round); and the point
/// contacts of <see cref="AssemblyPointContact"/>: a sphere or torus with a cone, a sphere with a torus, two tori.</summary>
public enum TangentContact { PlaneCylinder, PlaneSphere, PlaneCone, AxisAxis, AxisPoint, PointAxis, PointPoint,
    AxisCone, ConeAxis, ConeCone, PlaneTorus, AxisTorus, TorusAxis,
    PointCone, ConePoint, PointTorus, TorusPoint, ConeTorus, TorusCone, TorusTorus }
/// <summary>
/// Which way the faces or axes of a mate point (2026-12-09, after the comparison with other CAD, A2: a mate could not be flipped).
/// <see cref="Either"/> is what every mate written before it means: a plane mate's faces face each other, the axes of a coaxial or
/// parallel mate keep whichever way they start nearer to. <see cref="Aligned"/> points them the same way (a plane mate's faces
/// then lie side by side, facing the same way); <see cref="Opposed"/> points two axes against each other. A plane mate is never
/// <see cref="Opposed"/>: that is spelled <see cref="Either"/>, so a plane mate flipped twice is the mate it was.
/// </summary>
public enum AssemblyMateAlignment { Either=0, Aligned=1, Opposed=2 }
public enum AssemblyConstraintStatus { Disabled=0, Satisfied=1, Unsatisfied=2, MissingInstance=3,
    DefinitionChanged=4, TopologyStale=5, TopologyAnchorUnsupported=6 }

public sealed record AssemblyConstraintEvaluation(AssemblyConstraintStatus Status,double ErrorMm,string Explanation,
    double AngleErrorRad=0);

/// <summary>Definition IDs and exact paths bind an instance without silently selecting a replacement.
/// Optional topology provenance is diagnostic until a geometric mate solver is implemented. A plane mate keeps its moving face
/// <see cref="OffsetMm"/> out along the reference face's normal (negative: behind it), and a plane, coaxial or parallel mate points
/// its faces or axes as <see cref="Alignment"/> says (both 2026-12-09; zero and <see cref="AssemblyMateAlignment.Either"/> are what
/// older files mean).</summary>
public sealed record AssemblyConstraint(AssemblyConstraintId Id,string Name,AssemblyConstraintKind Kind,
    OccurrencePath PrimaryPath,DefinitionId PrimaryDefinitionId,
    OccurrencePath? SecondaryPath=null,DefinitionId? SecondaryDefinitionId=null,
    Vector3d PrimaryLocalPoint=default,Vector3d SecondaryLocalPoint=default,
    double TargetDistanceMm=0,RigidTransform3d? FixedWorld=null,
    TopologyReference? PrimaryTopology=null,TopologyReference? SecondaryTopology=null,
    bool IsEnabled=true,int SchemaVersion=1,
    Vector3d PrimaryLocalAxis=default,Vector3d SecondaryLocalAxis=default,double TargetAngleRad=0,
    AssemblyDatumReference? PrimaryDatum=null,AssemblyDatumReference? SecondaryDatum=null,
    double OffsetMm=0,AssemblyMateAlignment Alignment=AssemblyMateAlignment.Either)
{
    /// <summary>Whether this mate can be flipped: a plane mate, or two axes kept coaxial or parallel.</summary>
    public bool CanFlip=>Kind is AssemblyConstraintKind.PlanarMate or AssemblyConstraintKind.Coaxial or AssemblyConstraintKind.ParallelAxes;
    /// <summary>Whether the mate carries an offset or a direction older readers do not know (written with the mate-options capability).</summary>
    public bool HasMateOptions=>OffsetMm!=0||Alignment!=AssemblyMateAlignment.Either;
    /// <summary>
    /// The direction the moving face or axis is kept to, for the reference one <paramref name="reference"/> and the moving one
    /// <paramref name="moving"/> now (both in world): a plane mate's faces face each other unless aligned; two axes point the way
    /// their alignment says, or keep whichever way they start nearer to.
    /// </summary>
    public Vector3d TargetDirection(Vector3d reference,Vector3d moving)=>Alignment switch
    {
        AssemblyMateAlignment.Aligned=>reference,
        AssemblyMateAlignment.Opposed=>reference*-1,
        _=>Kind==AssemblyConstraintKind.PlanarMate||reference.Dot(moving)<0?reference*-1:reference
    };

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
        (AssemblyDatumGeometry.PlaneFace,AssemblyDatumGeometry.TorusFace)=>TangentContact.PlaneTorus,
        (AssemblyDatumGeometry.CylinderFace,AssemblyDatumGeometry.CylinderFace)=>TangentContact.AxisAxis,
        (AssemblyDatumGeometry.CylinderFace,AssemblyDatumGeometry.SphereFace)=>TangentContact.AxisPoint,
        (AssemblyDatumGeometry.SphereFace,AssemblyDatumGeometry.CylinderFace)=>TangentContact.PointAxis,
        (AssemblyDatumGeometry.SphereFace,AssemblyDatumGeometry.SphereFace)=>TangentContact.PointPoint,
        (AssemblyDatumGeometry.CylinderFace,AssemblyDatumGeometry.ConeFace)=>TangentContact.AxisCone,
        (AssemblyDatumGeometry.ConeFace,AssemblyDatumGeometry.CylinderFace)=>TangentContact.ConeAxis,
        (AssemblyDatumGeometry.ConeFace,AssemblyDatumGeometry.ConeFace)=>TangentContact.ConeCone,
        (AssemblyDatumGeometry.CylinderFace,AssemblyDatumGeometry.TorusFace)=>TangentContact.AxisTorus,
        (AssemblyDatumGeometry.TorusFace,AssemblyDatumGeometry.CylinderFace)=>TangentContact.TorusAxis,
        (AssemblyDatumGeometry.SphereFace,AssemblyDatumGeometry.ConeFace)=>TangentContact.PointCone,
        (AssemblyDatumGeometry.ConeFace,AssemblyDatumGeometry.SphereFace)=>TangentContact.ConePoint,
        (AssemblyDatumGeometry.SphereFace,AssemblyDatumGeometry.TorusFace)=>TangentContact.PointTorus,
        (AssemblyDatumGeometry.TorusFace,AssemblyDatumGeometry.SphereFace)=>TangentContact.TorusPoint,
        (AssemblyDatumGeometry.ConeFace,AssemblyDatumGeometry.TorusFace)=>TangentContact.ConeTorus,
        (AssemblyDatumGeometry.TorusFace,AssemblyDatumGeometry.ConeFace)=>TangentContact.TorusCone,
        (AssemblyDatumGeometry.TorusFace,AssemblyDatumGeometry.TorusFace)=>TangentContact.TorusTorus,
        _=>null
    };

    /// <summary>
    /// The distance a tangent mate keeps. From a plane: the radius of the cylinder or sphere out along the normal (a cone keeps no
    /// distance: its apex lies on the plane; a torus keeps its tube radius lying flat, or both radii standing on its edge, whichever
    /// is nearer its present lean). Between round faces (cylinder axes, sphere centres): the sum of the radii, or their
    /// difference when the smaller one already lies wholly inside the larger (so equal radii touch from outside, except a ball
    /// sitting in a bore as wide as itself, which keeps its centre on the axis: zero). A cone against a cylinder keeps the centre
    /// of its middle circle the cylinder radius plus (outside) or minus (inside a bore it starts in) <see cref="ConeLean"/> from the
    /// axis. Cones touching each other and a torus seated on a cylinder keep no distance (zero), as does a pair that cannot touch.
    /// A torus is seated on a cylinder when it fits it and starts round it (centre within its middle circle of the axis, axes
    /// within 45°); otherwise it leans on the side. Point contacts keep what <see cref="AssemblyPointContact.Start"/> says.
    /// </summary>
    public static double TangentDistance(AssemblyDatumReference primary,AssemblyDatumReference secondary,RigidTransform3d primaryWorld,RigidTransform3d secondaryWorld)
    {
        var contact=ContactOf(primary.Geometry,secondary.Geometry);
        if(contact is TangentContact.AxisTorus or TangentContact.TorusAxis&&!Seated(contact.Value,primary,secondary,primaryWorld,secondaryWorld)||
           contact is {} point&&AssemblyPointContact.Covers(point,0))
            return AssemblyPointContact.Start(contact!.Value,primary,secondary,primaryWorld,secondaryWorld).Distance;
        if(contact is null or TangentContact.PlaneCone or TangentContact.ConeCone or TangentContact.AxisTorus or TangentContact.TorusAxis)return 0;
        if(contact is TangentContact.PlaneCylinder or TangentContact.PlaneSphere)return secondary.RadiusMm;
        if(contact==TangentContact.PlaneTorus)
            return Math.Abs(primaryWorld.Rotation.Rotate(primary.LocalAxis).Dot(secondaryWorld.Rotation.Rotate(secondary.LocalAxis)))>=Math.Sqrt(.5)?
                secondary.MinorRadiusMm:secondary.RadiusMm+secondary.MinorRadiusMm;
        if(contact is TangentContact.AxisCone or TangentContact.ConeAxis)
        {
            var (cylinder,cone,cylinderWorld,coneWorld)=contact==TangentContact.AxisCone?
                (primary,secondary,primaryWorld,secondaryWorld):(secondary,primary,secondaryWorld,primaryWorld);
            var axis=cylinderWorld.Rotation.Rotate(cylinder.LocalAxis);
            var middle=coneWorld.Apply(cone.LocalPoint+cone.LocalAxis*(cone.RadiusMm/Math.Tan(cone.HalfAngleRad)))-cylinderWorld.Apply(cylinder.LocalPoint);
            double lean=ConeLean(cone),from=(middle-axis*middle.Dot(axis)).Length;
            return from<cylinder.RadiusMm&&ConeFitsInside(cylinder,cone)?cylinder.RadiusMm-lean:cylinder.RadiusMm+lean;
        }
        double apart=Separation(contact.Value,primaryWorld.Apply(primary.LocalPoint),primaryWorld.Rotation.Rotate(primary.LocalAxis),
            secondaryWorld.Apply(secondary.LocalPoint),secondaryWorld.Rotation.Rotate(secondary.LocalAxis));
        double small=Math.Min(primary.RadiusMm,secondary.RadiusMm),large=Math.Max(primary.RadiusMm,secondary.RadiusMm);
        // A ball as wide as the bore it sits in touches it all round: its centre is on the axis.
        if(contact is TangentContact.AxisPoint or TangentContact.PointAxis&&large-small<=1e-9&&apart<small)return 0;
        bool inside=large-small>1e-9&&apart+small<=large+1e-9;
        return inside?Math.Abs(primary.RadiusMm-secondary.RadiusMm):primary.RadiusMm+secondary.RadiusMm;
    }

    /// <summary>
    /// The angle between the axes two touching cones keep: the sum of their half-angles touching from outside, or the difference
    /// when one starts nearer to lying inside the other (unequal half-angles only). Zero for every other pair.
    /// </summary>
    public static double TangentAngle(AssemblyDatumReference primary,AssemblyDatumReference secondary,RigidTransform3d primaryWorld,RigidTransform3d secondaryWorld)
    {
        var contact=ContactOf(primary.Geometry,secondary.Geometry);
        if(contact is TangentContact.PointCone or TangentContact.ConePoint or TangentContact.ConeTorus or TangentContact.TorusCone)
            return AssemblyPointContact.Start(contact.Value,primary,secondary,primaryWorld,secondaryWorld).Angle;
        if(contact!=TangentContact.ConeCone)return 0;
        double a=primary.HalfAngleRad,b=secondary.HalfAngleRad;
        double now=Math.Acos(Math.Clamp(primaryWorld.Rotation.Rotate(primary.LocalAxis).Dot(secondaryWorld.Rotation.Rotate(secondary.LocalAxis)),-1,1));
        return Math.Abs(a-b)>1e-6&&Math.Abs(now-Math.Abs(a-b))<Math.Abs(now-(a+b))?Math.Abs(a-b):a+b;
    }

    /// <summary>Whether a cone can lean inside a bore along a line: near that line its section must curve at least as tightly as
    /// the bore, so its middle radius may be at most the bore radius times the cosine of the half-angle.</summary>
    public static bool ConeFitsInside(AssemblyDatumReference cylinder,AssemblyDatumReference cone)=>
        cone.RadiusMm<=cylinder.RadiusMm*Math.Cos(cone.HalfAngleRad)-1e-9;
    /// <summary>How far a cone's middle circle centre stands off a line of the cone, square to the axis that line runs along.</summary>
    public static double ConeLean(AssemblyDatumReference cone)=>cone.RadiusMm*Math.Cos(cone.HalfAngleRad);
    /// <summary>Whether a torus fits a cylinder (its inner or outer radius is the cylinder radius).</summary>
    public static bool RingFits(AssemblyDatumReference cylinder,AssemblyDatumReference ring)=>
        Math.Abs(ring.RadiusMm-ring.MinorRadiusMm-cylinder.RadiusMm)<=1e-6*Math.Max(1,cylinder.RadiusMm)||
        Math.Abs(ring.RadiusMm+ring.MinorRadiusMm-cylinder.RadiusMm)<=1e-6*Math.Max(1,cylinder.RadiusMm);
    /// <summary>Whether a torus starts seated round a cylinder: it fits, its centre is within its middle circle of the axis and
    /// the axes are within 45° of each other.</summary>
    private static bool Seated(TangentContact contact,AssemblyDatumReference primary,AssemblyDatumReference secondary,RigidTransform3d primaryWorld,RigidTransform3d secondaryWorld)
    {
        var (cylinder,ring,cylinderWorld,ringWorld)=contact==TangentContact.AxisTorus?
            (primary,secondary,primaryWorld,secondaryWorld):(secondary,primary,secondaryWorld,primaryWorld);
        var axis=cylinderWorld.Rotation.Rotate(cylinder.LocalAxis);
        var offset=ringWorld.Apply(ring.LocalPoint)-cylinderWorld.Apply(cylinder.LocalPoint);
        return RingFits(cylinder,ring)&&(offset-axis*offset.Dot(axis)).Length<ring.RadiusMm&&
            Math.Abs(axis.Dot(ringWorld.Rotation.Rotate(ring.LocalAxis)))>=Math.Sqrt(.5);
    }
    /// <summary>Whether a torus touching a plane at this distance lies flat (its tube radius) rather than stands on its edge.</summary>
    public static bool TorusLying(double target,AssemblyDatumReference torus)=>
        Math.Abs(target-torus.MinorRadiusMm)<Math.Abs(target-torus.RadiusMm-torus.MinorRadiusMm);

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

    /// <summary>How many residual rows a tangent mate of this contact gives (a torus on a plane: its datum says flat or on edge).</summary>
    public static int TangentRows(TangentContact contact,double target,AssemblyDatumReference? secondary=null)=>contact switch
    {
        TangentContact.AxisAxis=>4,TangentContact.PlaneCylinder or TangentContact.PlaneCone=>2,
        TangentContact.AxisPoint or TangentContact.PointAxis when target==0=>3,
        TangentContact.AxisCone or TangentContact.ConeAxis or TangentContact.ConeCone=>3,
        TangentContact.PlaneTorus=>secondary is not null&&TorusLying(target,secondary)?4:2,
        TangentContact.AxisTorus or TangentContact.TorusAxis when target==0=>6,
        _=>1
    };
    /// <summary>The residual rows of this tangent mate (zero for other relations).</summary>
    public int TangentRowCount=>Contact is {} contact?TangentRows(contact,TargetDistanceMm,SecondaryDatum):0;
    /// <summary>The residuals of this tangent mate for the world points and directions of its datums.</summary>
    public double[] TangentResidual(Vector3d pointA,Vector3d axisA,Vector3d pointB,Vector3d axisB)=>
        TangentResidual(Contact??throw new InvalidOperationException("Not a tangent mate."),pointA,axisA,pointB,axisB,TargetDistanceMm,PrimaryDatum,SecondaryDatum,TargetAngleRad);

    /// <summary>
    /// The residuals of a tangent mate (all zero when the faces touch) for world points and directions of both datums. A plane is a
    /// point and its outward normal; a cylinder a point on its axis and the axis; a sphere its centre; a cone its apex and its
    /// axis into the opening, which lies on the plane along a line when the apex is on the plane and the axis leans out by the
    /// half-angle; a torus its centre and axis. A cone touches a cylinder along a line when its apex is one cylinder radius from
    /// the axis and its axis leans from the cylinder's by the half-angle, out from it (or in, inside a bore), in the plane through
    /// the axis and the apex. Two cones touch along a line when their axes are the kept angle apart and the second apex lies on the
    /// shared line. A torus lies flat with its axis along the normal, or stands with its axis in the plane; it is seated round a
    /// cylinder with the axes in line. Faces touching at a point (<see cref="AssemblyPointContact"/>) give one row.
    /// </summary>
    public static double[] TangentResidual(TangentContact contact,Vector3d pointA,Vector3d axisA,Vector3d pointB,Vector3d axisB,double target,
        AssemblyDatumReference? primary,AssemblyDatumReference? secondary,double targetAngle)
    {
        if(AssemblyPointContact.Covers(contact,target))
            return[AssemblyPointContact.Evaluate(contact,pointA,axisA,pointB,axisB,target,targetAngle,primary!,secondary!).Residual];
        var between=pointB-pointA;
        return contact switch
        {
            TangentContact.PlaneCylinder=>[axisA.Dot(axisB),between.Dot(axisA)-target],
            TangentContact.PlaneSphere=>[between.Dot(axisA)-target],
            TangentContact.PlaneCone=>[between.Dot(axisA),axisB.Dot(axisA)-Math.Sin(secondary!.HalfAngleRad)],
            TangentContact.AxisAxis=>[..Cross(axisA,axisB),Separation(contact,pointA,axisA,pointB,axisB)-target],
            // A ball seated in a bore of its own size: the centre on the axis (a smooth residual, unlike a distance of zero).
            TangentContact.AxisPoint when target==0=>Vector(between-axisA*between.Dot(axisA)),
            TangentContact.PointAxis when target==0=>Vector(between-axisB*between.Dot(axisB)),
            TangentContact.AxisCone=>CylinderCone(pointA,axisA,primary!.RadiusMm,pointB,axisB,secondary!.HalfAngleRad,target>=primary.RadiusMm?1:-1),
            TangentContact.ConeAxis=>CylinderCone(pointB,axisB,secondary!.RadiusMm,pointA,axisA,primary!.HalfAngleRad,target>=secondary.RadiusMm?1:-1),
            TangentContact.ConeCone=>ConeCone(pointA,axisA,primary!.HalfAngleRad,pointB,axisB,secondary!.HalfAngleRad,targetAngle),
            TangentContact.PlaneTorus=>TorusLying(target,secondary!)?[..Cross(axisB,axisA),between.Dot(axisA)-target]:[axisB.Dot(axisA),between.Dot(axisA)-target],
            TangentContact.AxisTorus=>[..Cross(axisA,axisB),..Vector(between-axisA*between.Dot(axisA))],
            TangentContact.TorusAxis=>[..Cross(axisA,axisB),..Vector(between-axisB*between.Dot(axisB))],
            _=>[Separation(contact,pointA,axisA,pointB,axisB)-target]
        };
        static double[] Cross(Vector3d a,Vector3d b)=>Vector(a.Cross(b));
        static double[] Vector(Vector3d v)=>[v.X,v.Y,v.Z];
        static double[] CylinderCone(Vector3d point,Vector3d axis,double radius,Vector3d apex,Vector3d coneAxis,double half,double side)
        {
            var offset=apex-point;var radial=offset-axis*offset.Dot(axis);double distance=radial.Length;
            var outward=distance>1e-12?radial*(1/distance):Square(axis);
            return[distance-radius,coneAxis.Dot(outward)-side*Math.Sin(half),coneAxis.Dot(axis.Cross(outward))];
        }
        static double[] ConeCone(Vector3d apexA,Vector3d axisA,double halfA,Vector3d apexB,Vector3d axisB,double halfB,double angle)
        {
            // The shared line lies halfA from the first axis in the plane of both axes: towards the second axis, or away from it
            // when the first cone lies inside the second.
            double now=Math.Acos(Math.Clamp(axisA.Dot(axisB),-1,1));
            double turn=angle<halfA+halfB-1e-9&&halfA<halfB?-halfA:halfA;
            var line=Math.Sin(now)>1e-9?(axisA*Math.Sin(now-turn)+axisB*Math.Sin(turn))*(1/Math.Sin(now)):
                axisA*Math.Cos(halfA)+Square(axisA)*Math.Sin(halfA);
            line=line.Normalized();
            var across=axisA-line*axisA.Dot(line);across=across.Length>1e-12?across.Normalized():Square(line);
            var offset=apexB-apexA;
            return[axisA.Dot(axisB)-Math.Cos(angle),offset.Dot(across),offset.Dot(line.Cross(across))];
        }
        static Vector3d Square(Vector3d axis)=>(Math.Abs(axis.X)<.9?new Vector3d(1,0,0).Cross(axis):new Vector3d(0,1,0).Cross(axis)).Normalized();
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
            Kind!=AssemblyConstraintKind.AngleAxes&&TargetAngleRad!=0&&Contact is not (TangentContact.ConeCone or
                TangentContact.PointCone or TangentContact.ConePoint or TangentContact.ConeTorus or TangentContact.TorusCone)||
            !double.IsFinite(OffsetMm)||Math.Abs(OffsetMm)>1e7||OffsetMm!=0&&Kind!=AssemblyConstraintKind.PlanarMate||!Enum.IsDefined(Alignment)||
            Alignment!=AssemblyMateAlignment.Either&&!CanFlip||Kind==AssemblyConstraintKind.PlanarMate&&Alignment==AssemblyMateAlignment.Opposed)
            throw CadMessage.Failure("Db.InvalidAssemblyConstraint","Invalid assembly constraint.");
        if(Kind==AssemblyConstraintKind.Fixed)
        {
            if(FixedWorld is not {} world||SecondaryPath is not null||SecondaryDefinitionId is not null||TargetDistanceMm!=0)
                throw CadMessage.Failure("Db.FixedConstraintRequiresInstanceWorld","Fixed constraint requires one instance and a world pose.");
            world.Validate();
        }
        else if(SecondaryPath is null||SecondaryDefinitionId is not {} secondary||
                SecondaryPath.DocumentId!=document||SecondaryPath.Slots.IsEmpty||SecondaryPath.Slots.Length>128||
                PrimaryPath.Equals(SecondaryPath)||
                FixedWorld is not null||Kind is not (AssemblyConstraintKind.Distance or AssemblyConstraintKind.Tangent)&&TargetDistanceMm!=0)
            throw CadMessage.Failure("Db.PairConstraintRequiresTwoDistinct","Pair constraint requires two distinct instance paths.");
        else CadGuard.Id(secondary);
        if(Kind is AssemblyConstraintKind.ParallelAxes or AssemblyConstraintKind.Coaxial or
            AssemblyConstraintKind.AngleAxes or AssemblyConstraintKind.PlanarMate or AssemblyConstraintKind.Tangent)
        {
            if(PrimaryLocalAxis.Length<1e-10||SecondaryLocalAxis.Length<1e-10||
               Math.Abs(PrimaryLocalAxis.Length-1)>1e-8||Math.Abs(SecondaryLocalAxis.Length-1)>1e-8)
                throw CadMessage.Failure("Db.AssemblyAxesUnitDirections","Assembly axes must be unit directions.");
        }
        else if(PrimaryLocalAxis!=Vector3d.Zero||SecondaryLocalAxis!=Vector3d.Zero)
            throw CadMessage.Failure("Db.PointRelationsCannotContainAxis","Point relations cannot contain axis directions.");
        foreach(var reference in new[]{PrimaryTopology,SecondaryTopology}.OfType<TopologyReference>())
        {
            reference.Validate();
            if(reference.DocumentId!=document||reference.Policy!=TopologyRebindPolicy.ExactRevision)
                throw CadMessage.Failure("Db.AssemblyTopologyProvenanceExactLocal","Assembly topology provenance must be exact and local.");
        }
        if(Kind==AssemblyConstraintKind.Fixed&&SecondaryTopology is not null)
            throw CadMessage.Failure("Db.FixedConstraintNoSecondTopology","Fixed constraint has no second topology anchor.");
        if(Kind==AssemblyConstraintKind.Fixed&&(PrimaryDatum is not null||SecondaryDatum is not null)||
           PrimaryDatum is not null&&PrimaryTopology is not null||
           SecondaryDatum is not null&&SecondaryTopology is not null)
            throw CadMessage.Failure("Db.AssemblyDatumLegacyTopologyAnchors","Assembly datum and legacy topology anchors cannot overlap.");
        if(Kind==AssemblyConstraintKind.PlanarMate&&
            (PrimaryDatum is {} planeA&&planeA.Geometry!=AssemblyDatumGeometry.PlaneFace||
             SecondaryDatum is {} planeB&&planeB.Geometry!=AssemblyDatumGeometry.PlaneFace)||
           Kind==AssemblyConstraintKind.Coaxial&&
            (PrimaryDatum is {} axialA&&axialA.Geometry==AssemblyDatumGeometry.PlaneFace||
             SecondaryDatum is {} axialB&&axialB.Geometry==AssemblyDatumGeometry.PlaneFace)||
           Kind is AssemblyConstraintKind.ParallelAxes or AssemblyConstraintKind.Coaxial or AssemblyConstraintKind.AngleAxes&&
            (PrimaryDatum?.Geometry==AssemblyDatumGeometry.SphereFace||SecondaryDatum?.Geometry==AssemblyDatumGeometry.SphereFace)||
           Kind==AssemblyConstraintKind.Tangent&&PrimaryDatum is not null&&Contact is null)
            throw CadMessage.Failure("Db.SelectedAnalyticDatumKindNot","The selected analytic datum kind does not match the relation.");
        foreach(var datum in new[]{PrimaryDatum,SecondaryDatum}.OfType<AssemblyDatumReference>())datum.Validate(document);
        if(PrimaryDatum is {} first&&(!first.Path.Equals(PrimaryPath)||first.DefinitionId!=PrimaryDefinitionId||
            first.LocalPoint!=PrimaryLocalPoint||PrimaryLocalAxis!=Vector3d.Zero&&first.LocalAxis!=PrimaryLocalAxis)||
           SecondaryDatum is {} secondDatum&&(!secondDatum.Path.Equals(SecondaryPath)||
            secondDatum.DefinitionId!=SecondaryDefinitionId||secondDatum.LocalPoint!=SecondaryLocalPoint||
            SecondaryLocalAxis!=Vector3d.Zero&&secondDatum.LocalAxis!=SecondaryLocalAxis))
            throw CadMessage.Failure("Db.AssemblyDatumNotMatchRelation","Assembly datum does not match its relation endpoint.");
        if(Contact is {} touching)ValidateTangentTarget(touching);
    }

    /// <summary>Rejects a tangent mate whose kept distance (or cone angle) is not one its faces can touch at.</summary>
    private void ValidateTangentTarget(TangentContact contact)
    {
        static bool Near(double value,double expected)=>Math.Abs(value-expected)<=1e-9*Math.Max(1,Math.Abs(expected));
        if(AssemblyPointContact.Covers(contact,TargetDistanceMm))
        {
            if(!AssemblyPointContact.Admissible(contact,TargetDistanceMm,TargetAngleRad,PrimaryDatum!,SecondaryDatum!))
                throw contact is TangentContact.AxisTorus or TangentContact.TorusAxis?
                    CadMessage.Failure("Db.RingOnCylinderRadii","A ring leans on a cylinder at the sum of the radii from outside, or their difference inside a bore."):
                    CadMessage.Failure("Db.RoundFacesTouchRadii","The round faces touch at the sum of their radii from outside or the difference from inside only.");
            return;
        }
        switch(contact)
        {
            case TangentContact.PlaneCone:
                if(TargetDistanceMm!=0)throw CadMessage.Failure("Db.ConeLiesPlaneApexNo","A cone lies on a plane with its apex on it: no distance.");
                break;
            case TangentContact.AxisCone or TangentContact.ConeAxis:
            {
                var (cylinder,cone)=contact==TangentContact.AxisCone?(PrimaryDatum!,SecondaryDatum!):(SecondaryDatum!,PrimaryDatum!);
                double lean=ConeLean(cone);
                if(!Near(TargetDistanceMm,cylinder.RadiusMm+lean)&&!(ConeFitsInside(cylinder,cone)&&Near(TargetDistanceMm,cylinder.RadiusMm-lean)))
                    throw CadMessage.Failure("Db.ConeTouchesCylinderOutsideInside","A cone touches a cylinder from outside or from inside its bore only.");
                break;
            }
            case TangentContact.ConeCone:
            {
                double a=PrimaryDatum!.HalfAngleRad,b=SecondaryDatum!.HalfAngleRad;
                if(TargetDistanceMm!=0||!Near(TargetAngleRad,a+b)&&!(Math.Abs(a-b)>1e-6&&Near(TargetAngleRad,Math.Abs(a-b))))
                    throw CadMessage.Failure("Db.TwoConesTouchTheirAxes","Two cones touch with their axes the sum or the difference of their half-angles apart.");
                break;
            }
            case TangentContact.PlaneTorus:
                if(!Near(TargetDistanceMm,SecondaryDatum!.MinorRadiusMm)&&!Near(TargetDistanceMm,SecondaryDatum.RadiusMm+SecondaryDatum.MinorRadiusMm))
                    throw CadMessage.Failure("Db.TorusRestsPlaneLyingFlat","A torus rests on a plane lying flat or standing on its edge only.");
                break;
            case TangentContact.AxisTorus or TangentContact.TorusAxis:
            {
                // Seated (no distance; a ring leaning on the side keeps one and is checked above).
                var (cylinder,ring)=contact==TangentContact.AxisTorus?(PrimaryDatum!,SecondaryDatum!):(SecondaryDatum!,PrimaryDatum!);
                if(!RingFits(cylinder,ring))
                    throw CadMessage.Failure("Db.RingNotFitCylinderInner","The ring does not fit the cylinder: its inner or outer radius must equal the cylinder radius.");
                break;
            }
            default:
                if(TargetDistanceMm<0||TargetDistanceMm==0&&!(contact is TangentContact.AxisPoint or TangentContact.PointAxis&&
                    PrimaryDatum is {} seatA&&SecondaryDatum is {} seatB&&Math.Abs(seatA.RadiusMm-seatB.RadiusMm)<=1e-9))
                    throw CadMessage.Failure("Db.SelectedAnalyticDatumKindNot","The selected analytic datum kind does not match the relation.");
                break;
        }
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
            var r=TangentResidual(pointA,axisA,pointB,axisB);
            static double Norm(IEnumerable<double> values)=>Math.Sqrt(values.Sum(x=>x*x));
            if(AssemblyPointContact.Covers(contact,TargetDistanceMm))
            {
                bool inside=AssemblyPointContact.Inside(contact,TargetDistanceMm,TargetAngleRad,PrimaryDatum!,SecondaryDatum!);
                return Math.Abs(r[0])<=1e-7
                    ?new(AssemblyConstraintStatus.Satisfied,Math.Abs(r[0]),inside?"The faces touch at a point, one inside the other.":"The faces touch at a point.")
                    :new(AssemblyConstraintStatus.Unsatisfied,Math.Abs(r[0]),"The round faces are not the touching distance apart.");
            }
            var (gap,tilt)=contact switch
            {
                TangentContact.PlaneCylinder=>(Math.Abs(r[1]),Math.Asin(Math.Min(1,Math.Abs(r[0])))),
                TangentContact.PlaneCone=>(Math.Abs(r[0]),Math.Abs(Math.Asin(Math.Clamp(axisB.Dot(axisA),-1,1))-SecondaryDatum!.HalfAngleRad)),
                TangentContact.AxisAxis=>(Math.Abs(r[3]),Math.Asin(Math.Min(1,axisA.Cross(axisB).Length))),
                TangentContact.AxisCone or TangentContact.ConeAxis=>(Math.Abs(r[0]),Norm(r.Skip(1))),
                TangentContact.ConeCone=>(Norm(r.Skip(1)),Math.Abs(r[0])),
                TangentContact.PlaneTorus=>(Math.Abs(r[^1]),Norm(r.SkipLast(1))),
                TangentContact.AxisTorus or TangentContact.TorusAxis=>(Norm(r.Skip(3)),Norm(r.Take(3))),
                _=>(Norm(r),0d)
            };
            string touching=contact switch
            {
                TangentContact.PlaneCylinder=>"The cylinder touches the plane.",
                TangentContact.PlaneSphere=>"The sphere touches the plane.",
                TangentContact.PlaneCone=>"The cone lies on the plane along a line.",
                TangentContact.AxisAxis=>"The cylinders touch along a line.",
                TangentContact.PointPoint=>"The spheres touch.",
                TangentContact.AxisCone or TangentContact.ConeAxis=>"The cone touches the cylinder along a line.",
                TangentContact.ConeCone=>"The cones touch along a line.",
                TangentContact.PlaneTorus=>"The torus rests on the plane.",
                TangentContact.AxisTorus or TangentContact.TorusAxis=>"The ring is seated round the cylinder.",
                _=>"The sphere touches the cylinder."
            };
            string apart=contact switch
            {
                TangentContact.PlaneCylinder=>"The cylinder is tilted to the plane or not one radius away.",
                TangentContact.PlaneSphere=>"The sphere centre is not one radius from the plane.",
                TangentContact.PlaneCone=>"The cone apex is off the plane or the cone does not lean onto it.",
                TangentContact.AxisAxis=>"The cylinder axes are not parallel or not the touching distance apart.",
                TangentContact.AxisCone or TangentContact.ConeAxis=>"The cone does not lean against the cylinder along a line.",
                TangentContact.ConeCone=>"The cone axes are not the touching angle apart or the cones share no line.",
                TangentContact.PlaneTorus=>"The torus does not rest on the plane.",
                TangentContact.AxisTorus or TangentContact.TorusAxis=>"The ring is not in line with the cylinder.",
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
            var angular=Kind==AssemblyConstraintKind.AngleAxes?Math.Abs(Math.Acos(dot)-TargetAngleRad):
                Math.Acos(Math.Clamp(directionB.Dot(TargetDirection(directionA,directionB)),-1,1));
            double radial=0;
            if(Kind==AssemblyConstraintKind.Coaxial)
            {
                var between=b.WorldTransform.Apply(SecondaryLocalPoint)-a.WorldTransform.Apply(PrimaryLocalPoint);
                radial=(between-directionA*between.Dot(directionA)).Length;
            }
            else if(Kind==AssemblyConstraintKind.PlanarMate)
            {
                var between=b.WorldTransform.Apply(SecondaryLocalPoint)-a.WorldTransform.Apply(PrimaryLocalPoint);
                radial=Math.Abs(between.Dot(directionA)-OffsetMm);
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
