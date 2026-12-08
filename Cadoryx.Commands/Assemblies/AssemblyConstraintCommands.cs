using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.History;

namespace Cadoryx.Commands.Assemblies;

/// <summary>Exact-path assembly anchors. Pair adjustment changes translation only and is never a global mate solver.</summary>
public static class AssemblyConstraintCommands
{
    public static ICadDocumentCommand AddFixed(AssemblyConstraintId id,string name,OccurrencePath path)=>
        new EditDocumentCommand(CommandText.Of("AssemblyFix","Fix assembly instance"),document=>
    {
        CadGuard.Id(id);CadGuard.Name(name);
        if(document.AssemblyConstraints.ContainsKey(id))throw CadMessage.Failure("Commands.ConstraintIDUse","Constraint ID is already in use.");
        var occurrence=Resolve(document,path);
        var constraint=new AssemblyConstraint(id,name,AssemblyConstraintKind.Fixed,path,occurrence.DefinitionId,
            FixedWorld:occurrence.WorldTransform);
        return document with{AssemblyConstraints=document.AssemblyConstraints.Add(id,constraint)};
    });

    public static ICadDocumentCommand AddPair(AssemblyConstraintId id,string name,AssemblyConstraintKind kind,
        OccurrencePath primary,OccurrencePath secondary,Vector3d primaryLocalPoint,Vector3d secondaryLocalPoint,
        double targetDistanceMm)=>new EditDocumentCommand(CommandText.Of("AssemblyAddRelationStep","Add assembly relation"),document=>
    {
        CadGuard.Id(id);CadGuard.Name(name);primaryLocalPoint.Validate();secondaryLocalPoint.Validate();
        if(document.AssemblyConstraints.ContainsKey(id))throw CadMessage.Failure("Commands.ConstraintIDUse","Constraint ID is already in use.");
        if(kind is not (AssemblyConstraintKind.Coincident or AssemblyConstraintKind.Distance))
            throw CadMessage.Failure("Commands.CoincidentDistancePairsSupported","Only coincident and distance pairs are supported.");
        var a=Resolve(document,primary);var b=Resolve(document,secondary);
        var constraint=new AssemblyConstraint(id,name,kind,primary,a.DefinitionId,secondary,b.DefinitionId,
            primaryLocalPoint,secondaryLocalPoint,targetDistanceMm);
        constraint.Validate(document.Id);
        return document with{AssemblyConstraints=document.AssemblyConstraints.Add(id,constraint)};
    });

    public static ICadDocumentCommand Remove(AssemblyConstraintId id)=>new EditDocumentCommand(CommandText.Of("AssemblyRemove","Remove assembly relation"),document=>
        document.AssemblyConstraints.ContainsKey(id)?document with
            {AssemblyConstraints=document.AssemblyConstraints.Remove(id)}:throw CadMessage.Failure("Commands.ConstraintDoesNotExist","Constraint does not exist."));

    /// <summary>Creates a relation between two independently picked analytic BRep datums.</summary>
    public static ICadDocumentCommand AddDatumPair(AssemblyConstraintId id,string name,AssemblyConstraintKind kind,
        AssemblyDatumReference primary,AssemblyDatumReference secondary,double target=0)=>
        new VerifiedDatumCommand(new EditDocumentCommand(CommandText.Of("AssemblyAddDatumRelation","Add geometric assembly relation"),document=>
    {
        if(document.AssemblyConstraints.ContainsKey(id)||kind==AssemblyConstraintKind.Fixed)
            throw new CadValidationException("Invalid geometric relation identity or kind.");
        primary.Validate(document.Id);secondary.Validate(document.Id);
        var a=Resolve(document,primary.Path);var b=Resolve(document,secondary.Path);
        if(!primary.IsCurrent(document,primary.Path,a.DefinitionId)||
           !secondary.IsCurrent(document,secondary.Path,b.DefinitionId))
            throw CadMessage.Failure("Commands.PickedBRepDatumStale","A picked BRep datum is stale; reselect it.");
        bool axis=kind is AssemblyConstraintKind.ParallelAxes or AssemblyConstraintKind.Coaxial or
            AssemblyConstraintKind.AngleAxes or AssemblyConstraintKind.PlanarMate or AssemblyConstraintKind.Tangent;
        var relation=new AssemblyConstraint(id,name,kind,primary.Path,a.DefinitionId,
            secondary.Path,b.DefinitionId,primary.LocalPoint,secondary.LocalPoint,
            TargetDistanceMm:kind switch{AssemblyConstraintKind.Distance=>target,AssemblyConstraintKind.Tangent=>AssemblyConstraint.TangentDistance(primary,secondary,a.WorldTransform,b.WorldTransform),_=>0},SchemaVersion:2,
            PrimaryLocalAxis:axis?primary.LocalAxis:Vector3d.Zero,
            SecondaryLocalAxis:axis?secondary.LocalAxis:Vector3d.Zero,
            TargetAngleRad:kind switch{AssemblyConstraintKind.AngleAxes=>target,
                AssemblyConstraintKind.Tangent=>AssemblyConstraint.TangentAngle(primary,secondary,a.WorldTransform,b.WorldTransform),_=>0},
            PrimaryDatum:primary,SecondaryDatum:secondary);
        relation.Validate(document.Id);
        return document with{AssemblyConstraints=document.AssemblyConstraints.Add(id,relation)};
    }),[primary,secondary]);

    private sealed class VerifiedDatumCommand(ICadDocumentCommand inner,
        IReadOnlyList<AssemblyDatumReference> datums) : ICadDocumentCommand
    {
        public string Name=>inner.Name;
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            await AssemblyDatumVerification.VerifyAsync(context,datums,token).ConfigureAwait(false);
            return await inner.PrepareAsync(context,token).ConfigureAwait(false);
        }
    }

    public static ICadDocumentCommand ReselectDatums(AssemblyConstraintId id,
        AssemblyDatumReference primary,AssemblyDatumReference secondary)=>
        new VerifiedDatumCommand(new EditDocumentCommand(CommandText.Of("AssemblyReselectDatumRelation","Reselect assembly BRep datums"),document=>
    {
        var original=Get(document,id);
        if(original.Kind==AssemblyConstraintKind.Fixed||!original.PrimaryPath.Equals(primary.Path)||
           !original.SecondaryPath!.Equals(secondary.Path)||
           original.PrimaryDefinitionId!=primary.DefinitionId||
           original.SecondaryDefinitionId!=secondary.DefinitionId)
            throw CadMessage.Failure("Commands.ReselectionKeepBothExact","Reselection must keep both exact instance identities.");
        bool axis=original.Kind is AssemblyConstraintKind.ParallelAxes or AssemblyConstraintKind.Coaxial or
            AssemblyConstraintKind.AngleAxes or AssemblyConstraintKind.PlanarMate or AssemblyConstraintKind.Tangent;
        var (distance,angle)=original.Kind==AssemblyConstraintKind.Tangent?TangentAgain(document,original,primary,secondary):
            (original.TargetDistanceMm,original.TargetAngleRad);
        var updated=original with{SchemaVersion=2,PrimaryTopology=null,SecondaryTopology=null,
            PrimaryDatum=primary,SecondaryDatum=secondary,
            PrimaryLocalPoint=primary.LocalPoint,SecondaryLocalPoint=secondary.LocalPoint,
            PrimaryLocalAxis=axis?primary.LocalAxis:Vector3d.Zero,
            SecondaryLocalAxis=axis?secondary.LocalAxis:Vector3d.Zero,
            TargetDistanceMm=distance,TargetAngleRad=angle};
        updated.Validate(document.Id);
        return document with{AssemblyConstraints=document.AssemblyConstraints.SetItem(id,updated)};
    }),[primary,secondary]);

    public static ICadDocumentCommand AddAxisPair(AssemblyConstraintId id,string name,AssemblyConstraintKind kind,
        OccurrencePath primary,OccurrencePath secondary,Vector3d primaryPoint,Vector3d secondaryPoint,
        Vector3d primaryAxis,Vector3d secondaryAxis,double targetAngleRad=0)=>
        new EditDocumentCommand(CommandText.Of("AssemblyAddDatumRelation","Add assembly datum relation"),document=>
    {
        CadGuard.Id(id);CadGuard.Name(name);
        if(document.AssemblyConstraints.ContainsKey(id))throw CadMessage.Failure("Commands.ConstraintIDUse","Constraint ID is already in use.");
        if(kind is not (AssemblyConstraintKind.ParallelAxes or AssemblyConstraintKind.Coaxial or
            AssemblyConstraintKind.AngleAxes or AssemblyConstraintKind.PlanarMate))
            throw new CadValidationException("Unsupported datum relation kind.");
        primaryPoint.Validate();secondaryPoint.Validate();
        var a=Resolve(document,primary);var b=Resolve(document,secondary);
        var constraint=new AssemblyConstraint(id,name,kind,primary,a.DefinitionId,secondary,b.DefinitionId,
            primaryPoint,secondaryPoint,PrimaryLocalAxis:primaryAxis.Normalized(),
            SecondaryLocalAxis:secondaryAxis.Normalized(),TargetAngleRad:targetAngleRad);
        constraint.Validate(document.Id);
        return document with{AssemblyConstraints=document.AssemblyConstraints.Add(id,constraint)};
    });

    public static ICadDocumentCommand SetAnchors(AssemblyConstraintId id,Vector3d primaryPoint,Vector3d secondaryPoint)=>
        new EditDocumentCommand(CommandText.Of("AssemblyApplyAnchors","Change assembly anchors"),document=>
    {
        var constraint=Get(document,id);
        if(constraint.Kind==AssemblyConstraintKind.Fixed)throw CadMessage.Failure("Commands.FixedRelationPointPair","Fixed relation has no point pair.");
        if(constraint.PrimaryDatum is not null||constraint.SecondaryDatum is not null)
            throw CadMessage.Failure("Commands.ReselectBRepDatumChanging","Reselect the BRep datum before changing geometric anchors.");
        primaryPoint.Validate();secondaryPoint.Validate();
        var updated=constraint with{PrimaryLocalPoint=primaryPoint,SecondaryLocalPoint=secondaryPoint};
        updated.Validate(document.Id);
        return document with{AssemblyConstraints=document.AssemblyConstraints.SetItem(id,updated)};
    });

    public static ICadDocumentCommand SetAxes(AssemblyConstraintId id,Vector3d primaryAxis,Vector3d secondaryAxis)=>
        new EditDocumentCommand(CommandText.Of("AssemblyApplyAxes","Change assembly axes"),document=>
    {
        var constraint=Get(document,id);
        if(constraint.Kind is not (AssemblyConstraintKind.ParallelAxes or AssemblyConstraintKind.Coaxial or
            AssemblyConstraintKind.AngleAxes or AssemblyConstraintKind.PlanarMate))
            throw CadMessage.Failure("Commands.RelationAxisPair","This relation has no axis pair.");
        if(constraint.PrimaryDatum is not null||constraint.SecondaryDatum is not null)
            throw CadMessage.Failure("Commands.ReselectBRepDatumChangingGeometric","Reselect the BRep datum before changing geometric axes.");
        var updated=constraint with{PrimaryLocalAxis=primaryAxis.Normalized(),
            SecondaryLocalAxis=secondaryAxis.Normalized()};
        updated.Validate(document.Id);
        return document with{AssemblyConstraints=document.AssemblyConstraints.SetItem(id,updated)};
    });

    public static ICadDocumentCommand SetAngle(AssemblyConstraintId id,double angleRad)=>
        new EditDocumentCommand(CommandText.Of("AssemblyApplyAngle","Change assembly datum angle"),document=>
    {
        var constraint=Get(document,id);
        if(constraint.Kind!=AssemblyConstraintKind.AngleAxes||!double.IsFinite(angleRad)||
           angleRad<0||angleRad>Math.PI)
            throw CadMessage.Failure("Commands.AssemblyAngleBetween0","Assembly angle must be between 0 and 180 degrees.");
        var updated=constraint with{TargetAngleRad=angleRad};
        return document with{AssemblyConstraints=document.AssemblyConstraints.SetItem(id,updated)};
    });

    public static ICadDocumentCommand SetEnabled(AssemblyConstraintId id,bool enabled)=>
        new EditDocumentCommand(CommandText.Of("AssemblyToggle","Enable assembly relation"),document=>
    {
        var constraint=Get(document,id);
        return constraint.IsEnabled==enabled?document:document with
            {AssemblyConstraints=document.AssemblyConstraints.SetItem(id,constraint with{IsEnabled=enabled})};
    });

    /// <summary>Renames a relation (2026-12-09, A3: mates are rows of the model tree, renamed there with F2 like any row).</summary>
    public static ICadDocumentCommand Rename(AssemblyConstraintId id,string name)=>
        new EditDocumentCommand(CommandText.Of("AssemblyRenameMateStep","Rename mate"),document=>
    {
        CadGuard.Name(name);var constraint=Get(document,id);
        return constraint.Name==name?document:document with
            {AssemblyConstraints=document.AssemblyConstraints.SetItem(id,constraint with{Name=name})};
    });

    public static ICadDocumentCommand SetDistance(AssemblyConstraintId id,double distanceMm)=>
        new EditDocumentCommand(CommandText.Of("AssemblyApplyDistance","Change assembly distance"),document=>
    {
        var constraint=Get(document,id);
        if(constraint.Kind!=AssemblyConstraintKind.Distance||!double.IsFinite(distanceMm)||distanceMm<0)
            throw CadMessage.Failure("Commands.DistanceTargetFiniteNonnegative","Distance target must be finite and nonnegative.");
        return constraint.TargetDistanceMm==distanceMm?document:document with
            {AssemblyConstraints=document.AssemblyConstraints.SetItem(id,constraint with{TargetDistanceMm=distanceMm})};
    });

    /// <summary>Explicitly reselects full instance paths. Topology anchors require separate face/edge reselection.</summary>
    public static ICadDocumentCommand Retarget(AssemblyConstraintId id,OccurrencePath primary,OccurrencePath? secondary=null)=>
        new EditDocumentCommand(CommandText.Of("AssemblyRetarget","Retarget assembly relation"),document=>
    {
        var constraint=Get(document,id);
        if(constraint.PrimaryTopology is not null||constraint.SecondaryTopology is not null||
           constraint.PrimaryDatum is not null||constraint.SecondaryDatum is not null)
            throw CadMessage.Failure("Commands.ReselectTopologyAnchorsRetargeting","Reselect topology anchors before retargeting this constraint.");
        var a=Resolve(document,primary);
        AssemblyConstraint updated;
        if(constraint.Kind==AssemblyConstraintKind.Fixed)
        {
            if(secondary is not null)throw CadMessage.Failure("Commands.FixedRelationAcceptsInstance","Fixed relation accepts one instance.");
            updated=constraint with{PrimaryPath=primary,PrimaryDefinitionId=a.DefinitionId,FixedWorld=a.WorldTransform};
        }
        else
        {
            if(secondary is null)throw CadMessage.Failure("Commands.PairRelationRequiresSecond","Pair relation requires a second instance.");
            var b=Resolve(document,secondary);
            updated=constraint with{PrimaryPath=primary,PrimaryDefinitionId=a.DefinitionId,
                SecondaryPath=secondary,SecondaryDefinitionId=b.DefinitionId};
        }
        updated.Validate(document.Id);
        return document with{AssemblyConstraints=document.AssemblyConstraints.SetItem(id,updated)};
    });

    public static ICadDocumentCommand SetTopologyAnchor(AssemblyConstraintId id,bool primary,TopologyReference? reference)=>
        new EditDocumentCommand(CommandText.Of("AssemblyApplyAnchors","Set exact assembly anchor"),document=>
    {
        var constraint=Get(document,id);
        if(!primary&&constraint.Kind==AssemblyConstraintKind.Fixed)
            throw CadMessage.Failure("Commands.FixedRelationSecondAnchor","Fixed relation has no second anchor.");
        var updated=primary?constraint with{PrimaryTopology=reference}:constraint with{SecondaryTopology=reference};
        updated.Validate(document.Id);
        return document with{AssemblyConstraints=document.AssemblyConstraints.SetItem(id,updated)};
    });

    /// <summary>Adjusts one relation only. Point pairs translate (a point contact turns too when translating cannot reach it); axis pairs rotate about their anchor,
    /// then coaxial pairs remove radial offset while preserving axial slide.</summary>
    public static ICadDocumentCommand AdjustPair(AssemblyConstraintId id)=>
        new EditDocumentCommand(CommandText.Of("AssemblyAdjust","Adjust assembly pair"),document=>AdjustPairSnapshot(document,id));

    /// <summary>
    /// Flips a plane, coaxial or parallel mate (2026-12-09, A2): a plane mate's faces then lie facing the same way (or face each
    /// other again), two axes point against each other (or the same way again; a mate that kept either way first takes the way
    /// opposite to how the axes point now). The moving part is turned over about its face or axis at once, as other CAD
    /// applications do, because the solver cannot start from exactly half a turn away (no direction there turns it less); the
    /// other relations are left to the solve that follows in the same edit (<see cref="AssemblySolveCommands.AddAndSolve"/>).
    /// A mate whose moving part cannot be moved on its own keeps its place and is left to the solve.
    /// </summary>
    public static ICadDocumentCommand Flip(AssemblyConstraintId id)=>
        new EditDocumentCommand(CommandText.Of("AssemblyFlipStep","Flip mate"),document=>
    {
        var relation=Get(document,id);
        if(!relation.CanFlip)throw CadMessage.Failure("Commands.AssemblyMateCannotFlip","Only a plane, coaxial or parallel mate can be flipped.");
        AssemblyMateAlignment alignment;
        if(relation.Kind==AssemblyConstraintKind.PlanarMate)
            alignment=relation.Alignment==AssemblyMateAlignment.Aligned?AssemblyMateAlignment.Either:AssemblyMateAlignment.Aligned;
        else if(relation.Alignment!=AssemblyMateAlignment.Either)
            alignment=relation.Alignment==AssemblyMateAlignment.Aligned?AssemblyMateAlignment.Opposed:AssemblyMateAlignment.Aligned;
        else
        {
            var a=Resolve(document,relation.PrimaryPath);var b=Resolve(document,relation.SecondaryPath!);
            alignment=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis).Dot(b.WorldTransform.Rotation.Rotate(relation.SecondaryLocalAxis))>=0?
                AssemblyMateAlignment.Opposed:AssemblyMateAlignment.Aligned;
        }
        var updated=relation with{Alignment=alignment};updated.Validate(document.Id);
        var flipped=document with{AssemblyConstraints=document.AssemblyConstraints.SetItem(id,updated)};
        return Placed(flipped,id);
    });

    /// <summary>
    /// Sets how far a plane mate keeps its moving face out along the reference face's normal (2026-12-09, A2; negative: behind
    /// it). The solve that follows in the same edit moves the parts.
    /// </summary>
    public static ICadDocumentCommand SetOffset(AssemblyConstraintId id,double offsetMm)=>
        new EditDocumentCommand(CommandText.Of("AssemblyOffsetStep","Change mate offset"),document=>
    {
        var relation=Get(document,id);
        if(relation.Kind!=AssemblyConstraintKind.PlanarMate||!double.IsFinite(offsetMm)||Math.Abs(offsetMm)>1e7)
            throw CadMessage.Failure("Commands.AssemblyOffsetPlaneMate","Only a plane mate keeps an offset, and it must be a finite length.");
        if(relation.OffsetMm==offsetMm)return document;
        var updated=relation with{OffsetMm=offsetMm};updated.Validate(document.Id);
        return document with{AssemblyConstraints=document.AssemblyConstraints.SetItem(id,updated)};
    });

    /// <summary>The document with the moving part of an enabled mate put where the mate wants it, when it can be moved on its own
    /// and the mate's faces are current; otherwise unchanged (the solve decides).</summary>
    private static DocumentSnapshot Placed(DocumentSnapshot document,AssemblyConstraintId id)
    {
        var relation=Get(document,id);
        if(!relation.IsEnabled||relation.SecondaryPath is not {} second||relation.Evaluate(document).Status!=AssemblyConstraintStatus.Unsatisfied||
           !OccurrencePlacement.Resolve(document,second).CanMoveIndependently)return document;
        try{return AdjustPairSnapshot(document,id,false);}
        catch(CadValidationException){return document;}
    }

    internal static DocumentSnapshot AdjustPairSnapshot(DocumentSnapshot document,AssemblyConstraintId id,bool keepOthers=true)
    {
        var relation=Get(document,id);
        if(!relation.IsEnabled||relation.Kind==AssemblyConstraintKind.Fixed||
           relation.PrimaryTopology is not null||relation.SecondaryTopology is not null)
            throw CadMessage.Failure("Commands.RelationAdjustedPointPair","This relation cannot be adjusted by the point-pair tool.");
        if(relation.Evaluate(document).Status is AssemblyConstraintStatus.MissingInstance or
            AssemblyConstraintStatus.DefinitionChanged or AssemblyConstraintStatus.TopologyStale)
            throw CadMessage.Failure("Commands.ReselectStaleAssemblyPaths","Reselect stale assembly paths before adjusting.");
        var a=Resolve(document,relation.PrimaryPath);
        var second=relation.SecondaryPath!;
        var b=Resolve(document,second);
        if(second.Slots.Length<=relation.PrimaryPath.Slots.Length&&
           relation.PrimaryPath.Slots.Take(second.Slots.Length).SequenceEqual(second.Slots))
            throw CadMessage.Failure("Commands.MovingInstanceContainsReference","The moving instance contains the reference instance.");
        var placement=OccurrencePlacement.Resolve(document,second);
        if(!placement.CanMoveIndependently)
            throw CadMessage.Failure("Commands.MakeSharedParentAssembly","Make the shared parent assembly independent before adjusting this instance.");
        var anchorA=a.WorldTransform.Apply(relation.PrimaryLocalPoint);
        var anchorB=b.WorldTransform.Apply(relation.SecondaryLocalPoint);
        RigidTransform3d nextWorld;
        if(relation.Contact is {} pointContact&&AssemblyPointContact.Covers(pointContact,relation.TargetDistanceMm))
        {
            // Faces touching at a point: slide the moving part (without turning it) along the direction that closes the gap fastest
            // until it touches; repeated, since the nearest points of a ring move as it slides. Only when that leaves the relation
            // unsatisfied (the tolerance Evaluate uses) is the part turned as well.
            nextWorld=b.WorldTransform;
            var axisA=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis);
            double Residual(RigidTransform3d world)=>AssemblyPointContact.Evaluate(pointContact,anchorA,axisA,world.Apply(relation.SecondaryLocalPoint),
                world.Rotation.Rotate(relation.SecondaryLocalAxis),relation.TargetDistanceMm,relation.TargetAngleRad,
                relation.PrimaryDatum!,relation.SecondaryDatum!).Residual;
            for(int step=0;step<100;step++)
            {
                var (residual,push)=AssemblyPointContact.Evaluate(pointContact,anchorA,axisA,nextWorld.Apply(relation.SecondaryLocalPoint),
                    nextWorld.Rotation.Rotate(relation.SecondaryLocalAxis),relation.TargetDistanceMm,relation.TargetAngleRad,
                    relation.PrimaryDatum!,relation.SecondaryDatum!);
                if(Math.Abs(residual)<=1e-10)break;
                nextWorld=nextWorld with{Translation=nextWorld.Translation-push*residual};
            }
            if(Math.Abs(Residual(nextWorld))>1e-7)nextWorld=TurnAndSlide(b.WorldTransform,relation.SecondaryLocalPoint,
                Math.Max(1,relation.SecondaryDatum!.RadiusMm),Residual);
        }
        else if(relation.IsCylinderTangent)
        {
            // Turn the moving cylinder the least amount that makes the axes parallel, then slide it straight out from the
            // reference axis to the touching distance; it stays free to roll round the reference cylinder and slide along it.
            var reference=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis);
            var axis=b.WorldTransform.Rotation.Rotate(relation.SecondaryLocalAxis);
            var rotation=Align(axis,axis.Dot(reference)>=0?reference:reference*-1)*b.WorldTransform.Rotation;
            var translation=anchorB-rotation.Rotate(relation.SecondaryLocalPoint);
            var between=translation+rotation.Rotate(relation.SecondaryLocalPoint)-anchorA;
            var radial=between-reference*between.Dot(reference);
            var outward=radial.Length>1e-9?radial.Normalized():
                (Math.Abs(reference.X)<.9?new Vector3d(1,0,0).Cross(reference):new Vector3d(0,1,0).Cross(reference)).Normalized();
            translation+=outward*(relation.TargetDistanceMm-radial.Length);
            nextWorld=new(translation,rotation);
        }
        else if(relation.Contact==TangentContact.PlaneCone)
        {
            // Lean the cone the least amount so its axis rises from the plane by the half-angle, then slide it along the normal
            // until the apex is on the plane: it lies on the plane along one line and stays free to roll about the apex.
            var normal=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis);
            var axis=b.WorldTransform.Rotation.Rotate(relation.SecondaryLocalAxis);
            var flat=axis-normal*axis.Dot(normal);
            if(flat.Length<1e-9)flat=Math.Abs(normal.X)<.9?new Vector3d(1,0,0).Cross(normal):new Vector3d(0,1,0).Cross(normal);
            double half=relation.SecondaryDatum!.HalfAngleRad;
            var rotation=Align(axis,flat.Normalized()*Math.Cos(half)+normal*Math.Sin(half))*b.WorldTransform.Rotation;
            var translation=anchorB-rotation.Rotate(relation.SecondaryLocalPoint);
            var apex=translation+rotation.Rotate(relation.SecondaryLocalPoint);
            translation-=normal*(apex-anchorA).Dot(normal);
            nextWorld=new(translation,rotation);
        }
        else if(relation.Contact==TangentContact.AxisCone)
        {
            // Lean the cone against the cylinder: its axis in the plane through the cylinder axis and the apex, tilted from the
            // cylinder axis by the half-angle out from it (or in, inside a bore), so one line of the cone runs along the cylinder;
            // then the apex one cylinder radius from the axis. It stays free to slide along and roll round the cylinder.
            var axis=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis);var coneAxis=b.WorldTransform.Rotation.Rotate(relation.SecondaryLocalAxis);
            var cylinder=relation.PrimaryDatum!;double half=relation.SecondaryDatum!.HalfAngleRad;
            double side=relation.TargetDistanceMm>=cylinder.RadiusMm?1:-1;
            var radial=Radial(anchorB-anchorA,axis);var outward=radial.Length>1e-9?radial.Normalized():Square(axis);
            var along=coneAxis.Dot(axis)>=0?axis:axis*-1;
            var rotation=Align(coneAxis,along*Math.Cos(half)+outward*(side*Math.Sin(half)))*b.WorldTransform.Rotation;
            var apex=anchorA+axis*(anchorB-anchorA).Dot(axis)+outward*cylinder.RadiusMm;
            nextWorld=new(apex-rotation.Rotate(relation.SecondaryLocalPoint),rotation);
        }
        else if(relation.Contact==TangentContact.ConeAxis)
        {
            // Lay the cylinder along the line of the cone nearest it, then one cylinder radius out from that line (in, for a bore
            // round the cone), keeping its place along the line.
            var coneAxis=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis);var axis=b.WorldTransform.Rotation.Rotate(relation.SecondaryLocalAxis);
            double half=relation.PrimaryDatum!.HalfAngleRad;var cylinder=relation.SecondaryDatum!;
            double side=relation.TargetDistanceMm>=cylinder.RadiusMm?1:-1;
            var radial=Radial(anchorB-anchorA,coneAxis);var outward=radial.Length>1e-9?radial.Normalized():Square(coneAxis);
            var line=coneAxis*Math.Cos(half)+outward*Math.Sin(half);var normal=outward*Math.Cos(half)-coneAxis*Math.Sin(half);
            var rotation=Align(axis,axis.Dot(line)>=0?line:line*-1)*b.WorldTransform.Rotation;
            var onAxis=anchorA+normal*(side*cylinder.RadiusMm)+line*(anchorB-anchorA).Dot(line);
            nextWorld=new(onAxis-rotation.Rotate(relation.SecondaryLocalPoint),rotation);
        }
        else if(relation.Contact==TangentContact.ConeCone)
        {
            // Turn the moving cone about the reference axis's nearest line until the axes are the kept angle apart (further round
            // from the reference axis, or back across it when the reference cone lies inside), then put its apex on that line.
            var first=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis);var moving=b.WorldTransform.Rotation.Rotate(relation.SecondaryLocalAxis);
            double halfA=relation.PrimaryDatum!.HalfAngleRad,halfB=relation.SecondaryDatum!.HalfAngleRad,angle=relation.TargetAngleRad;
            var radial=Radial(moving,first);var outward=radial.Length>1e-9?radial.Normalized():Square(first);
            var line=first*Math.Cos(halfA)+outward*Math.Sin(halfA);
            double turn=angle<halfA+halfB-1e-9&&halfA<halfB?-angle:angle;
            var rotation=Align(moving,first*Math.Cos(turn)+outward*Math.Sin(turn))*b.WorldTransform.Rotation;
            var apex=anchorA+line*(anchorB-anchorA).Dot(line);
            nextWorld=new(apex-rotation.Rotate(relation.SecondaryLocalPoint),rotation);
        }
        else if(relation.Contact==TangentContact.PlaneTorus)
        {
            // Lay the torus flat (its axis along the normal) or stand it on its edge (its axis in the plane), then slide it along the
            // normal to the kept distance.
            var normal=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis);var axis=b.WorldTransform.Rotation.Rotate(relation.SecondaryLocalAxis);
            Vector3d target;
            if(AssemblyConstraint.TorusLying(relation.TargetDistanceMm,relation.SecondaryDatum!))target=axis.Dot(normal)>=0?normal:normal*-1;
            else{var flat=Radial(axis,normal);target=flat.Length>1e-9?flat.Normalized():Square(normal);}
            var rotation=Align(axis,target)*b.WorldTransform.Rotation;
            var centre=anchorB-normal*((anchorB-anchorA).Dot(normal)-relation.TargetDistanceMm);
            nextWorld=new(centre-rotation.Rotate(relation.SecondaryLocalPoint),rotation);
        }
        else if(relation.Contact is TangentContact.AxisTorus or TangentContact.TorusAxis)
        {
            // A ring seated on a shaft or in a bore: turn the moving part's axis onto the reference axis and bring its centre (or
            // axis) onto it, keeping its place along it.
            var reference=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis);var axis=b.WorldTransform.Rotation.Rotate(relation.SecondaryLocalAxis);
            var rotation=Align(axis,axis.Dot(reference)>=0?reference:reference*-1)*b.WorldTransform.Rotation;
            var point=anchorA+reference*(anchorB-anchorA).Dot(reference);
            nextWorld=new(point-rotation.Rotate(relation.SecondaryLocalPoint),rotation);
        }
        else if(relation.Contact is TangentContact.PlaneSphere or TangentContact.AxisPoint or TangentContact.PointAxis or TangentContact.PointPoint)
        {
            // A sphere has no direction to turn: slide the moving part straight to the touching distance (along the plane normal,
            // straight out from the cylinder axis, or along the line between the centres).
            var direction=b.WorldTransform.Rotation.Rotate(relation.SecondaryLocalAxis);
            var reference=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis);
            var between=anchorB-anchorA;
            Vector3d away;double now;
            static Vector3d Any(Vector3d axis)=>(Math.Abs(axis.X)<.9?new Vector3d(1,0,0).Cross(axis):new Vector3d(0,1,0).Cross(axis)).Normalized();
            switch(relation.Contact)
            {
                case TangentContact.PlaneSphere:away=reference;now=between.Dot(reference);break;
                case TangentContact.AxisPoint:
                {var radial=between-reference*between.Dot(reference);now=radial.Length;away=now>1e-9?radial/now:Any(reference);break;}
                case TangentContact.PointAxis:
                {var radial=between-direction*between.Dot(direction);now=radial.Length;away=now>1e-9?radial/now:Any(direction);break;}
                default:now=between.Length;away=now>1e-9?between/now:new Vector3d(1,0,0);break;
            }
            nextWorld=new(b.WorldTransform.Translation+away*(relation.TargetDistanceMm-now),b.WorldTransform.Rotation);
        }
        else if(relation.Kind==AssemblyConstraintKind.Tangent)
        {
            // Turn the cylinder the least amount that lays its axis parallel to the plane, then slide it along the
            // normal until its axis is one radius out: the line of contact stays free to slide on the plane.
            var normal=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis);
            var axis=b.WorldTransform.Rotation.Rotate(relation.SecondaryLocalAxis);
            var flat=axis-normal*axis.Dot(normal);
            if(flat.Length<1e-9)flat=Math.Abs(normal.X)<.9?new Vector3d(1,0,0).Cross(normal):new Vector3d(0,1,0).Cross(normal);
            var rotation=Align(axis,flat.Normalized())*b.WorldTransform.Rotation;
            var translation=anchorB-rotation.Rotate(relation.SecondaryLocalPoint);
            var moved=translation+rotation.Rotate(relation.SecondaryLocalPoint);
            translation+=normal*(relation.TargetDistanceMm-(moved-anchorA).Dot(normal));
            nextWorld=new(translation,rotation);
        }
        else if(relation.Kind is AssemblyConstraintKind.ParallelAxes or AssemblyConstraintKind.Coaxial or
            AssemblyConstraintKind.AngleAxes or AssemblyConstraintKind.PlanarMate)
        {
            var directionA=a.WorldTransform.Rotation.Rotate(relation.PrimaryLocalAxis);
            var directionB=b.WorldTransform.Rotation.Rotate(relation.SecondaryLocalAxis);
            var targetDirection=relation.Kind==AssemblyConstraintKind.AngleAxes?AngleTarget(directionA,directionB,relation.TargetAngleRad):
                relation.TargetDirection(directionA,directionB);
            var rotation=Align(directionB,targetDirection)*b.WorldTransform.Rotation;
            var translation=anchorB-rotation.Rotate(relation.SecondaryLocalPoint);
            if(relation.Kind==AssemblyConstraintKind.Coaxial)
            {
                var between=anchorB-anchorA;
                translation-=between-directionA*between.Dot(directionA);
            }
            else if(relation.Kind==AssemblyConstraintKind.PlanarMate)
                translation-=directionA*((anchorB-anchorA).Dot(directionA)-relation.OffsetMm);
            nextWorld=new(translation,rotation);
        }
        else
        {
            var direction=anchorB-anchorA;
            Vector3d target;
            if(relation.Kind==AssemblyConstraintKind.Coincident)target=anchorA;
            else
            {
                if(direction.Length<=1e-10)
                    throw CadMessage.Failure("Commands.DistanceDirectionUndefinedPlace","Distance direction is undefined; place the instances apart first.");
                target=anchorA+direction/direction.Length*relation.TargetDistanceMm;
            }
            nextWorld=b.WorldTransform with{Translation=b.WorldTransform.Translation+target-anchorB};
        }
        var parentPath=new OccurrencePath(second.DocumentId,second.Slots.RemoveAt(second.Slots.Length-1));
        var parentWorld=parentPath.Slots.IsEmpty?RigidTransform3d.Identity:Resolve(document,parentPath).WorldTransform;
        var local=parentWorld.Inverse()*nextWorld;local.Validate();
        var owner=(AssemblyDefinition)document.Definitions[placement.OwnerId];
        int index=owner.Children.FindIndex(s=>s.Id==placement.Slot.Id);
        var candidate=document with{Definitions=document.Definitions.SetItem(owner.Id,owner with
            {Children=owner.Children.SetItem(index,placement.Slot with{LocalTransform=local})})};
        if(relation.Evaluate(candidate).Status!=AssemblyConstraintStatus.Satisfied)
            throw CadMessage.Failure("Commands.SingleRelationAdjustmentDid","Single-relation adjustment did not satisfy the selected relation.");
        if(keepOthers)foreach(var other in document.AssemblyConstraints.Values.Where(c=>c.Id!=id&&c.IsEnabled))
            if(other.Evaluate(document).Status==AssemblyConstraintStatus.Satisfied&&
               other.Evaluate(candidate).Status==AssemblyConstraintStatus.Unsatisfied)
                throw CadMessage.Failure("Commands.AdjustmentWouldBreakAnother","Adjustment would break another satisfied assembly relation.");
        return candidate;
    }

    /// <summary>
    /// Turns and slides the moving part from where it started until the residual is zero, by repeated minimum-norm Newton steps (a
    /// turn about the face's anchor counts its angle times <paramref name="length"/>) with step halving. Each step is the smallest
    /// for the residual there; the whole movement need not be. For a contact sliding alone cannot reach, such as a tilted ring inside
    /// another's tube. Returns the best place found when it stops short.
    /// </summary>
    private static RigidTransform3d TurnAndSlide(RigidTransform3d start,Vector3d localAnchor,double length,Func<RigidTransform3d,double> residual)
    {
        // Turn about the anchor (it stays put), then slide.
        RigidTransform3d Move(RigidTransform3d world,Vector3d anchor,Vector3d slide,Vector3d turn)
        {
            double angle=turn.Length;
            if(angle<1e-15)return world with{Translation=world.Translation+slide};
            var q=Quaterniond.FromAxisAngle(turn/angle,angle)*world.Rotation;
            double n=Math.Sqrt(q.X*q.X+q.Y*q.Y+q.Z*q.Z+q.W*q.W);q=new(q.X/n,q.Y/n,q.Z/n,q.W/n);
            return new(anchor-q.Rotate(localAnchor)+slide,q);
        }
        var world=start;double now=residual(world);
        for(int step=0;step<200&&Math.Abs(now)>1e-10;step++)
        {
            var anchor=world.Apply(localAnchor);
            const double h=1e-6;
            var gradient=new double[6];
            for(int i=0;i<6;i++)
            {
                var unit=new Vector3d(i%3==0?h:0,i%3==1?h:0,i%3==2?h:0);
                var plus=i<3?Move(world,anchor,unit,Vector3d.Zero):Move(world,anchor,Vector3d.Zero,unit/length);
                var minus=i<3?Move(world,anchor,unit*-1,Vector3d.Zero):Move(world,anchor,Vector3d.Zero,unit/-length);
                gradient[i]=(residual(plus)-residual(minus))/(2*h);
            }
            double norm=gradient.Sum(g=>g*g);
            if(norm<1e-20)break;
            double scale=-now/norm;bool moved=false;
            for(double fraction=1;fraction>1e-6;fraction/=2)
            {
                var slide=new Vector3d(gradient[0],gradient[1],gradient[2])*(scale*fraction);
                var turn=new Vector3d(gradient[3],gradient[4],gradient[5])*(scale*fraction/length);
                var next=Move(world,anchor,slide,turn);double value=residual(next);
                if(Math.Abs(value)<Math.Abs(now)){world=next;now=value;moved=true;break;}
            }
            if(!moved)break;
        }
        return world;
    }

    private static Vector3d AngleTarget(Vector3d primary,Vector3d secondary,double targetAngle)
    {
        var tangent=secondary-primary*secondary.Dot(primary);
        if(tangent.Length<1e-10)
        {
            var helper=Math.Abs(primary.Z)<0.9?Vector3d.UnitZ:new Vector3d(1,0,0);
            tangent=primary.Cross(helper);
        }
        return primary*Math.Cos(targetAngle)+tangent.Normalized()*Math.Sin(targetAngle);
    }

    private static Quaterniond Align(Vector3d source,Vector3d target)
    {
        double cosine=Math.Clamp(source.Dot(target),-1,1);
        var cross=source.Cross(target);
        double sine=cross.Length;
        if(sine<=1e-12)
        {
            if(cosine>0)return Quaterniond.Identity;
            var helper=Math.Abs(source.Z)<0.9?Vector3d.UnitZ:new Vector3d(1,0,0);
            return Quaterniond.FromAxisAngle(source.Cross(helper),Math.PI);
        }
        return Quaterniond.FromAxisAngle(cross/sine,Math.Atan2(sine,cosine));
    }

    /// <summary>
    /// The tangent distance and cone angle after reselecting faces: a pair of the same kind keeps touching as it did (from inside or
    /// outside, a torus flat or on its edge); any other pair starts from where the parts are now.
    /// </summary>
    private static (double Distance,double Angle) TangentAgain(DocumentSnapshot document,AssemblyConstraint original,AssemblyDatumReference primary,AssemblyDatumReference secondary)
    {
        var contact=AssemblyConstraint.ContactOf(primary.Geometry,secondary.Geometry);
        bool same=original.Contact==contact&&original.PrimaryDatum is not null&&original.SecondaryDatum is not null;
        // A ring stays seated on (or leaning on) its cylinder; a point contact keeps touching from inside or outside.
        if(same&&contact is TangentContact.AxisTorus or TangentContact.TorusAxis&&original.TargetDistanceMm==0&&
           AssemblyConstraint.RingFits(contact==TangentContact.AxisTorus?primary:secondary,contact==TangentContact.AxisTorus?secondary:primary))
            return(0,0);
        if(same&&AssemblyPointContact.Covers(contact!.Value,original.TargetDistanceMm))
            return AssemblyPointContact.Target(contact.Value,AssemblyPointContact.Inside(contact.Value,original.TargetDistanceMm,original.TargetAngleRad,
                original.PrimaryDatum!,original.SecondaryDatum!),primary,secondary);
        if(contact is null or TangentContact.PlaneCylinder or TangentContact.PlaneSphere or TangentContact.PlaneCone)
            return(AssemblyConstraint.TangentDistance(primary,secondary,RigidTransform3d.Identity,RigidTransform3d.Identity),0);
        switch(contact)
        {
            case TangentContact.AxisCone or TangentContact.ConeAxis when same:
            {
                var (cylinder,cone)=contact==TangentContact.AxisCone?(primary,secondary):(secondary,primary);
                var wasCylinder=contact==TangentContact.AxisCone?original.PrimaryDatum!:original.SecondaryDatum!;
                double lean=AssemblyConstraint.ConeLean(cone);
                return(original.TargetDistanceMm<wasCylinder.RadiusMm&&AssemblyConstraint.ConeFitsInside(cylinder,cone)?cylinder.RadiusMm-lean:cylinder.RadiusMm+lean,0);
            }
            case TangentContact.ConeCone when same:
            {
                double was=Math.Abs(original.PrimaryDatum!.HalfAngleRad-original.SecondaryDatum!.HalfAngleRad);
                bool inside=Math.Abs(original.TargetAngleRad-was)<Math.Abs(original.TargetAngleRad-(original.PrimaryDatum.HalfAngleRad+original.SecondaryDatum.HalfAngleRad));
                double a=primary.HalfAngleRad,b=secondary.HalfAngleRad;
                return(0,inside&&Math.Abs(a-b)>1e-6?Math.Abs(a-b):a+b);
            }
            case TangentContact.PlaneTorus when same:
                return(AssemblyConstraint.TorusLying(original.TargetDistanceMm,original.SecondaryDatum!)?secondary.MinorRadiusMm:
                    secondary.RadiusMm+secondary.MinorRadiusMm,0);
            case TangentContact.AxisAxis or TangentContact.AxisPoint or TangentContact.PointAxis or TangentContact.PointPoint
                when original.Contact is TangentContact.AxisAxis or TangentContact.AxisPoint or TangentContact.PointAxis or TangentContact.PointPoint&&
                     original.PrimaryDatum is {} was&&original.SecondaryDatum is {} wasSecond:
            {
                bool inside=Math.Abs(original.TargetDistanceMm-Math.Abs(was.RadiusMm-wasSecond.RadiusMm))<Math.Abs(original.TargetDistanceMm-(was.RadiusMm+wasSecond.RadiusMm));
                return(inside?Math.Abs(primary.RadiusMm-secondary.RadiusMm):primary.RadiusMm+secondary.RadiusMm,0);
            }
        }
        var primaryWorld=Resolve(document,primary.Path).WorldTransform;var secondaryWorld=Resolve(document,secondary.Path).WorldTransform;
        return(AssemblyConstraint.TangentDistance(primary,secondary,primaryWorld,secondaryWorld),
            AssemblyConstraint.TangentAngle(primary,secondary,primaryWorld,secondaryWorld));
    }
    private static Vector3d Radial(Vector3d offset,Vector3d axis)=>offset-axis*offset.Dot(axis);
    private static Vector3d Square(Vector3d axis)=>(Math.Abs(axis.X)<.9?new Vector3d(1,0,0).Cross(axis):new Vector3d(0,1,0).Cross(axis)).Normalized();

    private static AssemblyConstraint Get(DocumentSnapshot document,AssemblyConstraintId id)=>
        document.AssemblyConstraints.TryGetValue(id,out var constraint)?constraint:
            throw CadMessage.Failure("Commands.ConstraintDoesNotExist","Constraint does not exist.");

    private static CadOccurrence Resolve(DocumentSnapshot document,OccurrencePath path)
    {
        if(path.DocumentId!=document.Id||path.Slots.IsEmpty)
            throw CadMessage.Failure("Commands.InstancePathBelongsAnother","Instance path belongs to another document or is root.");
        return document.EnumerateOccurrences().SingleOrDefault(o=>o.Path.Equals(path))??
            throw CadMessage.Failure("Commands.ExactInstancePathLonger","Exact instance path no longer exists.");
    }
}
