using System.Collections.Immutable;

namespace Cadoryx.Db.Assemblies;

/// <summary>Screw: the angle also travels Pitch per turn. Cylindrical: an angle and a travel. Planar: two travels in the plane normal to the axis and
/// an angle. Ball: the three components of a rotation vector (about the axis, the reference direction and the one normal to both).</summary>
public enum MechanismJointKind { Revolute=0, Slider=1, Cylindrical=2, Screw=3, Planar=4, Ball=5 }
/// <summary>
/// Gear: follower angle = Ratio · driver angle (negative for an external mesh, −z₁/z₂).
/// RackPinion: a revolute driver moves a slider by Ratio mm/rad (the pitch radius), or a slider driver turns a revolute by 1/Ratio.
/// Cam: a revolute driver lifts a slider by the periodic, linearly interpolated lift table.
/// Belt: follower angle = Ratio · driver angle (d₁/d₂; negative for a crossed belt). Slip and stretch are not modelled.
/// </summary>
public enum MechanismRelationKind { Gear=0, RackPinion=1, Cam=2, Belt=3 }

/// <summary>A further degree of freedom of a joint. Angles are radians and travels millimetres, limited to [Min, Max]; a passive one is solved by the loops.</summary>
public sealed record MechanismCoordinate(Guid Id,double Min,double Max,bool Passive=false);

/// <summary>Motion of one occurrence about/along an assembly-space axis, relative to its stored placement.
/// Angles are radians and travels millimetres; both are limited to [Min, Max].</summary>
public sealed record MechanismJoint(Guid Id,string Name,MechanismJointKind Kind,OccurrencePath Path,Vector3d Origin,Vector3d Axis,double Min,double Max)
{
    /// <summary>The instance the joint is carried by; null for the parent assembly.</summary>
    public OccurrencePath? Base {get;init;}
    /// <summary>The joint's own first coordinate is solved by the loops.</summary>
    public bool Passive {get;init;}
    /// <summary>Screw travel per turn, in millimetres (negative for a left-hand thread).</summary>
    public double Pitch {get;init;}
    /// <summary>The first in-plane direction of a planar joint, or the second rotation direction of a ball joint.</summary>
    public Vector3d? Direction {get;init;}
    /// <summary>The coordinates after the first one.</summary>
    public ImmutableArray<MechanismCoordinate> More {get;init;}=[];
    public bool Equals(MechanismJoint? other)=>other is not null&&Id==other.Id&&Name==other.Name&&Kind==other.Kind&&Path.Equals(other.Path)&&Origin==other.Origin&&Axis==other.Axis&&
        Min==other.Min&&Max==other.Max&&Equals(Base,other.Base)&&Passive==other.Passive&&Pitch==other.Pitch&&Direction==other.Direction&&More.SequenceEqual(other.More);
    public override int GetHashCode()=>HashCode.Combine(Id,Name,Kind,Path,Min,Max);

    /// <summary>The first coordinate (it carries the joint's identity) and the others.</summary>
    public IEnumerable<MechanismCoordinate> Coordinates=>More.Prepend(new(Id,Min,Max,Passive));
    /// <summary>Which of the coordinates of a kind are angles, in order.</summary>
    public static ImmutableArray<bool> Rotary(MechanismJointKind kind)=>kind switch
    {
        MechanismJointKind.Slider=>[false],MechanismJointKind.Cylindrical=>[true,false],MechanismJointKind.Planar=>[false,false,true],
        MechanismJointKind.Ball=>[true,true,true],_=>[true]
    };
    /// <summary>Anything older readers do not know.</summary>
    public bool IsExtended=>Kind>MechanismJointKind.Slider||Base is not null||Passive;
    public void Validate(DocumentId document)
    {
        if(Id==Guid.Empty||!Enum.IsDefined(Kind)||Path is null||Path.DocumentId!=document||Path.Slots.IsEmpty)
            throw CadMessage.Failure("Db.MechanismJointNeedsIdentityKind","A mechanism joint needs an identity, a kind and a concrete instance path.");
        CadGuard.Name(Name);Origin.Validate();Axis.Validate();
        if(Math.Abs(Axis.Length-1)>1e-8)throw CadMessage.Failure("Db.MechanismAxisUnitDirection","A mechanism axis must be a unit direction.");
        if(Base is not null&&(Base.DocumentId!=document||Base.Slots.IsEmpty||Base.Equals(Path)))throw CadMessage.Failure("Db.JointInvalidCarrier",$"Joint '{Name}' has an invalid carrier.",Name);
        if(!double.IsFinite(Pitch)||(Kind==MechanismJointKind.Screw)!=(Pitch!=0)||Math.Abs(Pitch)>1e5)throw CadMessage.Failure("Db.ScrewJointScrewJointPitch","A screw joint, and only a screw joint, has a pitch.");
        bool directed=Kind is MechanismJointKind.Planar or MechanismJointKind.Ball;
        if((Direction is not null)!=directed||Direction is {} d&&(Math.Abs(d.Length-1)>1e-8||Math.Abs(d.Dot(Axis))>1e-8))
            throw CadMessage.Failure("Db.PlanarBallJointNeedsReference","A planar or ball joint needs a reference direction normal to its axis.");
        var rotary=Rotary(Kind);
        if(More.IsDefault||More.Length!=rotary.Length-1||More.Any(c=>c is null||c.Id==Guid.Empty||c.Id==Id)||More.Select(c=>c.Id).Distinct().Count()!=More.Length)
            throw CadMessage.Failure("Db.MechanismJointCoordinatesNotFit","Mechanism joint coordinates do not fit its kind.");
        foreach(var (c,angle) in Coordinates.Zip(rotary))
        {
            double bound=angle?64*Math.PI:1e6;
            if(!double.IsFinite(c.Min)||!double.IsFinite(c.Max)||c.Min>c.Max||c.Min< -bound||c.Max>bound)throw CadMessage.Failure("Db.MechanismJointLimitsInvalid","Mechanism joint limits are invalid.");
        }
    }
    /// <summary>Assembly-space motion of the joint itself, for its coordinate values in order.</summary>
    public RigidTransform3d Motion(IReadOnlyList<double> values)
    {
        RigidTransform3d Turn(double angle)=>About(angle==0?Quaterniond.Identity:Quaterniond.FromAxisAngle(Axis,angle));
        RigidTransform3d About(Quaterniond rotation)=>new(Origin-rotation.Rotate(Origin),rotation);
        RigidTransform3d Along(Vector3d v)=>RigidTransform3d.Translate(v.X,v.Y,v.Z);
        switch(Kind)
        {
            case MechanismJointKind.Slider:return Along(Axis*values[0]);
            case MechanismJointKind.Cylindrical:return Along(Axis*values[1])*Turn(values[0]);
            case MechanismJointKind.Screw:return Along(Axis*(Pitch*values[0]/(2*Math.PI)))*Turn(values[0]);
            case MechanismJointKind.Planar:return Along(Direction!.Value*values[0]+Axis.Cross(Direction.Value)*values[1])*Turn(values[2]);
            case MechanismJointKind.Ball:
                var vector=Axis*values[0]+Direction!.Value*values[1]+Axis.Cross(Direction.Value)*values[2];
                return About(vector.Length<1e-300?Quaterniond.Identity:Quaterniond.FromAxisAngle(vector/vector.Length,vector.Length));
            default:return Turn(values[0]);
        }
    }
    public RigidTransform3d Motion(IReadOnlyDictionary<Guid,double> values)=>Motion(Coordinates.Select(c=>values[c.Id]).ToArray());
}
public sealed record CamPoint(double AngleDegrees,double Lift);
public sealed record MechanismRelation(Guid Id,string Name,MechanismRelationKind Kind,Guid Driver,Guid Follower,double Ratio,ImmutableArray<CamPoint> Cam=default)
{
    public ImmutableArray<CamPoint> Cam {get;init;}=Cam.IsDefault?[]:Cam;
    public double Evaluate(bool driverIsRotary,double value)
    {
        switch(Kind)
        {
            case MechanismRelationKind.Gear or MechanismRelationKind.Belt:return Ratio*value;
            case MechanismRelationKind.RackPinion:return driverIsRotary?Ratio*value:value/Ratio;
            default:
            {
                double degrees=((value*180/Math.PI)%360+360)%360;
                var points=Cam.OrderBy(p=>p.AngleDegrees).ToArray();
                for(int i=0;i<points.Length;i++)
                {
                    var a=points[i];var b=i+1<points.Length?points[i+1]:points[0] with{AngleDegrees=points[0].AngleDegrees+360};
                    double d=degrees<a.AngleDegrees?degrees+360:degrees;
                    if(d>=a.AngleDegrees&&d<=b.AngleDegrees)
                        return a.Lift+(b.Lift-a.Lift)*(b.AngleDegrees==a.AngleDegrees?0:(d-a.AngleDegrees)/(b.AngleDegrees-a.AngleDegrees));
                }
                return points[^1].Lift;
            }
        }
    }
}

public sealed record MechanismFrame(double DriverValue,ImmutableDictionary<Guid,double> Values,ImmutableDictionary<OccurrencePath,RigidTransform3d> Motions);

public sealed partial record MechanismBook(ImmutableArray<MechanismJoint> Joints,ImmutableArray<MechanismRelation> Relations)
{
    public static MechanismBook Empty {get;}=new([],[]);
    public ImmutableArray<MechanismLoop> Loops {get;init;}=[];
    public bool IsEmpty=>Joints.IsDefaultOrEmpty&&Relations.IsDefaultOrEmpty&&Loops.IsDefaultOrEmpty;
    /// <summary>Joint kinds, carriers, belts or loops older readers do not know.</summary>
    public bool IsExtended=>!Loops.IsDefaultOrEmpty||!Joints.IsDefault&&Joints.Any(j=>j.IsExtended)||!Relations.IsDefault&&Relations.Any(r=>r.Kind==MechanismRelationKind.Belt);

    /// <summary>Structural validation kept by every snapshot; a joint whose instance was deleted is stale, not invalid.</summary>
    public void ValidateStructure(DocumentId document)=>Validate(document,null);
    public void Validate(DocumentSnapshot document)=>Validate(document.Id,document.EnumerateOccurrences().Select(o=>o.Path).ToHashSet());
    public IEnumerable<MechanismJoint> StaleJoints(DocumentSnapshot document)
    {var paths=document.EnumerateOccurrences().Select(o=>o.Path).ToHashSet();return Joints.Where(j=>!paths.Contains(j.Path)||j.Base is not null&&!paths.Contains(j.Base));}
    private void Validate(DocumentId document,HashSet<OccurrencePath>? occurrences)
    {
        if(Joints.IsDefault||Relations.IsDefault||Joints.Length>256||Relations.Length>256)throw CadMessage.Failure("Db.InvalidMechanismCollections","Invalid mechanism collections.");
        var coordinates=new HashSet<Guid>();
        foreach(var joint in Joints)
        {
            joint.Validate(document);
            if(joint.Coordinates.Any(c=>!coordinates.Add(c.Id)))throw CadMessage.Failure("Db.DuplicateMechanismJoint","Duplicate mechanism joint.");
            if(occurrences is not null&&(!occurrences.Contains(joint.Path)||joint.Base is not null&&!occurrences.Contains(joint.Base)))
                throw CadMessage.Failure("Db.MechanismJointRefersMissingInstance",$"Mechanism joint '{joint.Name}' refers to a missing instance.",joint.Name);
        }
        if(Joints.Select(j=>j.Path).Distinct().Count()!=Joints.Length)throw CadMessage.Failure("Db.InstanceCarriesMostMechanismJoint","Each instance carries at most one mechanism joint.");
        foreach(var joint in Joints)
        {
            // A carrier must not be moved by the joint it carries, directly or through other joints.
            var seen=new HashSet<OccurrencePath>();var queue=new Queue<OccurrencePath>(Carriers(joint));
            while(queue.TryDequeue(out var path))
            {
                if(path.Equals(joint.Path)||IsInside(path,joint.Path))throw CadMessage.Failure("Db.JointWouldCarryItself",$"Joint '{joint.Name}' would carry itself.",joint.Name);
                if(!seen.Add(path))continue;
                foreach(var other in Joints.Where(j=>j.Path.Equals(path)))foreach(var c in Carriers(other))queue.Enqueue(c);
            }
        }
        var followers=new HashSet<Guid>();var ids=new HashSet<Guid>();
        foreach(var relation in Relations)
        {
            if(relation.Id==Guid.Empty||!ids.Add(relation.Id)||!Enum.IsDefined(relation.Kind)||!coordinates.Contains(relation.Driver)||
                !coordinates.Contains(relation.Follower)||relation.Driver==relation.Follower||!followers.Add(relation.Follower)||
                !double.IsFinite(relation.Ratio))
                throw CadMessage.Failure("Db.MechanismRelationNeedsTwoExisting","A mechanism relation needs two existing, distinct joints and drives a follower only once.");
            CadGuard.Name(relation.Name);bool driver=IsRotary(relation.Driver),follower=IsRotary(relation.Follower);
            bool valid=relation.Kind switch
            {
                MechanismRelationKind.Gear or MechanismRelationKind.Belt=>driver&&follower&&relation.Ratio!=0&&Math.Abs(relation.Ratio)<=1000,
                MechanismRelationKind.RackPinion=>driver!=follower&&relation.Ratio>0&&relation.Ratio<=1e5,
                _=>driver&&!follower&&relation.Cam.Length is >= 2 and <= 720&&
                    relation.Cam.All(p=>p is not null&&double.IsFinite(p.AngleDegrees)&&p.AngleDegrees is >= 0 and < 360&&double.IsFinite(p.Lift)&&Math.Abs(p.Lift)<=1e5)&&
                    relation.Cam.Select(p=>p.AngleDegrees).Distinct().Count()==relation.Cam.Length
            };
            if(!valid)throw CadMessage.Failure("Db.MechanismRelationNotFitJoint",$"Mechanism relation '{relation.Name}' does not fit its joint kinds or parameters.",relation.Name);
            if(relation.Kind!=MechanismRelationKind.Cam&&!relation.Cam.IsEmpty)throw CadMessage.Failure("Db.CamRelationCarriesLiftTable","Only a cam relation carries a lift table.");
        }
        ValidateLoops(document,occurrences);
        _=Order();
    }
    private IEnumerable<OccurrencePath> Carriers(MechanismJoint joint)=>joint.Base is {} carrier?Prefixes(carrier):Prefixes(joint.Path).Where(p=>!p.Equals(joint.Path));
    private static IEnumerable<OccurrencePath> Prefixes(OccurrencePath path)=>Enumerable.Range(1,path.Slots.Length).Select(n=>new OccurrencePath(path.DocumentId,path.Slots.Take(n)));
    private static bool IsInside(OccurrencePath path,OccurrencePath outer)=>path.Slots.Length>outer.Slots.Length&&path.Slots.Take(outer.Slots.Length).SequenceEqual(outer.Slots);

    public IEnumerable<MechanismCoordinate> Coordinates=>Joints.SelectMany(j=>j.Coordinates);
    public bool IsRotary(Guid coordinate)
    {
        foreach(var joint in Joints)
        {
            int index=0;
            foreach(var c in joint.Coordinates){if(c.Id==coordinate)return MechanismJoint.Rotary(joint.Kind)[index];index++;}
        }
        throw CadMessage.Failure("Db.MechanismCoordinateNoLongerExists","Mechanism coordinate no longer exists.");
    }
    /// <summary>The joint's name, with the number of the coordinate when it has several.</summary>
    public string Label(Guid coordinate)
    {
        var joint=Joints.First(j=>j.Coordinates.Any(c=>c.Id==coordinate));
        return joint.More.IsEmpty?joint.Name:$"{joint.Name} [{joint.Coordinates.Select(c=>c.Id).ToList().IndexOf(coordinate)+1}]";
    }
    /// <summary>Coordinates whose values are inputs: neither driven by a relation nor solved by a loop.</summary>
    public IEnumerable<MechanismCoordinate> Drivers=>Coordinates.Where(c=>!c.Passive&&Relations.All(r=>r.Follower!=c.Id));

    private IReadOnlyList<MechanismRelation> Order()
    {
        var ordered=new List<MechanismRelation>();var known=Drivers.Concat(PassiveCoordinates).Select(c=>c.Id).ToHashSet();var pending=Relations.ToList();
        while(pending.Count>0)
        {
            var ready=pending.Where(r=>known.Contains(r.Driver)).ToArray();
            if(ready.Length==0)throw CadMessage.Failure("Db.MechanismRelationsFormCycle","Mechanism relations form a cycle.");
            foreach(var r in ready){ordered.Add(r);known.Add(r.Follower);pending.Remove(r);}
        }
        return ordered;
    }

    /// <summary>Propagates driver values through the relations and loops and checks every joint limit. Loops are followed from the start pose
    /// (home when there is none), so the result stays on that assembly branch.</summary>
    public ImmutableDictionary<Guid,double> Solve(IReadOnlyDictionary<Guid,double> inputs,IReadOnlyDictionary<Guid,double>? start=null)
    {
        Dictionary<Guid,double> values;
        if(Loops.IsEmpty)
        {
            values=[];
            foreach(var driver in Drivers)values[driver.Id]=inputs.TryGetValue(driver.Id,out var v)?v:0;
            foreach(var relation in Order())values[relation.Follower]=relation.Evaluate(IsRotary(relation.Driver),values[relation.Driver]);
        }
        else values=Close(inputs,start);
        foreach(var c in Coordinates)
        {
            double value=values[c.Id];
            if(!double.IsFinite(value)||value<c.Min-1e-9||value>c.Max+1e-9)
                throw CadMessage.Failure("Db.JointLeavesLimitsOutside",$"Joint '{Label(c.Id)}' leaves its limits ({value:0.###} outside [{c.Min:0.###}, {c.Max:0.###}]).",Label(c.Id),value,c.Min,c.Max);
        }
        return values.ToImmutableDictionary();
    }

    private RigidTransform3d Motion(OccurrencePath path,IReadOnlyDictionary<Guid,double> values,Dictionary<OccurrencePath,RigidTransform3d> cache)
    {
        if(cache.TryGetValue(path,out var known))return known;
        var joint=Joints.FirstOrDefault(j=>j.Path.Equals(path));RigidTransform3d result;
        if(joint?.Base is {} carrier)result=Motion(carrier,values,cache)*joint.Motion(values);
        else
        {
            result=path.Slots.Length>1?Motion(new(path.DocumentId,path.Slots.RemoveAt(path.Slots.Length-1)),values,cache):RigidTransform3d.Identity;
            if(joint is not null)result*=joint.Motion(values);
        }
        return cache[path]=result;
    }
    private bool Moves(OccurrencePath path)=>Prefixes(path).Any(p=>Joints.Any(j=>j.Path.Equals(p)));

    /// <summary>Per-occurrence motion. Nested joints compose outer-to-inner and a carried joint follows its carrier: world = M_carrier · M_joint · W₀.</summary>
    public ImmutableDictionary<OccurrencePath,RigidTransform3d> Motions(IReadOnlyDictionary<Guid,double> values,IEnumerable<OccurrencePath> occurrences)
    {
        var cache=new Dictionary<OccurrencePath,RigidTransform3d>();var result=ImmutableDictionary.CreateBuilder<OccurrencePath,RigidTransform3d>();
        foreach(var path in occurrences)if(Moves(path))result[path]=Motion(path,values,cache);
        return result.ToImmutable();
    }

    /// <summary>The document with every jointed instance placed at the solved pose (mechanism data unchanged).</summary>
    public DocumentSnapshot Posed(DocumentSnapshot doc,IReadOnlyDictionary<Guid,double> values,CancellationToken token=default)
    {
        var occurrences=doc.EnumerateOccurrences().ToDictionary(o=>o.Path);
        var motions=Motions(values,Joints.Select(j=>j.Path));
        foreach(var joint in Joints.OrderBy(j=>j.Path.Slots.Length))
        {
            token.ThrowIfCancellationRequested();
            if(!occurrences.TryGetValue(joint.Path,out var occurrence))throw CadMessage.Failure("Db.JointRefersMissingInstance",$"Joint '{joint.Name}' refers to a missing instance.",joint.Name);
            var placement=OccurrencePlacement.Resolve(doc,joint.Path);
            if(!placement.CanMoveIndependently)throw CadMessage.Failure("Db.JointMovesSharedSubAssembly",$"Joint '{joint.Name}' moves a shared sub-assembly instance; make it unique first.",joint.Name);
            var parentPath=new OccurrencePath(joint.Path.DocumentId,joint.Path.Slots.RemoveAt(joint.Path.Slots.Length-1));
            var parentMotion=parentPath.Slots.IsEmpty?RigidTransform3d.Identity:
                Motions(values,[parentPath]).GetValueOrDefault(parentPath,RigidTransform3d.Identity);
            var parentWorld=parentMotion*(occurrence.WorldTransform*placement.Slot.LocalTransform.Inverse());
            var local=parentWorld.Inverse()*(motions[joint.Path]*occurrence.WorldTransform);
            var owner=(AssemblyDefinition)doc.Definitions[placement.OwnerId];
            doc=doc with{Definitions=doc.Definitions.SetItem(owner.Id,owner with{Children=owner.Children.Replace(placement.Slot,placement.Slot with{LocalTransform=local})})};
        }
        return doc;
    }

    /// <summary>The mechanism with a solved pose as its new home: axes, loops and limits move with it.</summary>
    public MechanismBook Rebased(IReadOnlyDictionary<Guid,double> values)
    {
        var cache=new Dictionary<OccurrencePath,RigidTransform3d>();
        MechanismJoint Rebase(MechanismJoint j)
        {
            var own=j.Motion(values);var carrier=Motion(j.Path,values,cache)*own.Inverse();
            if(j.Kind==MechanismJointKind.Ball)
            {
                if(j.Coordinates.Any(c=>values[c.Id]!=0)&&j.Coordinates.Any(c=>c.Min>-Math.PI||c.Max<Math.PI))
                    throw CadMessage.Failure("Db.BallJointLimitsCannotKept",$"Ball joint '{j.Name}' has limits, which cannot be kept from a new home position.",j.Name);
                return j with{Origin=carrier.Apply(j.Origin),Axis=carrier.Rotation.Rotate(j.Axis),Direction=carrier.Rotation.Rotate(j.Direction!.Value)};
            }
            // A planar turn is about the place the travel has reached; the other kinds commute with themselves.
            var origin=j.Kind==MechanismJointKind.Planar?own.Apply(j.Origin):j.Origin;
            return j with{Origin=carrier.Apply(origin),Axis=carrier.Rotation.Rotate(j.Axis).Normalized(),Min=j.Min-values[j.Id],Max=j.Max-values[j.Id],
                Direction=j.Direction is {} d?carrier.Rotation.Rotate(d).Normalized():null,
                More=[..j.More.Select(c=>c with{Min=c.Min-values[c.Id],Max=c.Max-values[c.Id]})]};
        }
        return this with{Joints=[..Joints.Select(Rebase)],Loops=[..Loops.Select(l=>
        {
            var motion=Motion(l.First,values,cache);return l with{Origin=motion.Apply(l.Origin),Axis=motion.Rotation.Rotate(l.Axis).Normalized()};
        })]};
    }

    /// <summary>Uniform sweep of one driver coordinate; other drivers stay at their given values.</summary>
    public ImmutableArray<MechanismFrame> Sweep(DocumentSnapshot document,Guid driver,double from,double to,int steps,IReadOnlyDictionary<Guid,double>? others=null)
    {
        Validate(document);
        if(Drivers.All(j=>j.Id!=driver))throw CadMessage.Failure("Db.ChooseDrivingJointNotDriven","Choose a driving joint (one not driven by a relation or solved by a loop).");
        if(steps is < 1 or > 10000||!double.IsFinite(from)||!double.IsFinite(to))throw CadMessage.Failure("Db.Choose110000FiniteSweep","Choose 1 to 10000 finite sweep steps.");
        var paths=document.EnumerateOccurrences().Select(o=>o.Path).ToArray();
        var frames=ImmutableArray.CreateBuilder<MechanismFrame>(steps+1);ImmutableDictionary<Guid,double>? previous=null;
        for(int i=0;i<=steps;i++)
        {
            double value=from+(to-from)*i/steps;
            var inputs=new Dictionary<Guid,double>(others??new Dictionary<Guid,double>()){[driver]=value};
            previous=Solve(inputs,previous);frames.Add(new(value,previous,Motions(previous,paths)));
        }
        return frames.MoveToImmutable();
    }
}
