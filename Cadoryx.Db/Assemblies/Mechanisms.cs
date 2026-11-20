using System.Collections.Immutable;

namespace Cadoryx.Db.Assemblies;

public enum MechanismJointKind { Revolute=0, Slider=1 }
/// <summary>
/// Gear: follower angle = Ratio · driver angle (negative for an external mesh, −z₁/z₂).
/// RackPinion: a revolute driver moves a slider by Ratio mm/rad (the pitch radius), or a slider driver turns a revolute by 1/Ratio.
/// Cam: a revolute driver lifts a slider by the periodic, linearly interpolated lift table.
/// </summary>
public enum MechanismRelationKind { Gear=0, RackPinion=1, Cam=2 }

/// <summary>Motion of one occurrence about/along an assembly-space axis, relative to its stored placement.
/// Revolute values are radians and slider values millimetres; both are limited to [Min, Max].</summary>
public sealed record MechanismJoint(Guid Id,string Name,MechanismJointKind Kind,OccurrencePath Path,Vector3d Origin,Vector3d Axis,double Min,double Max)
{
    public void Validate(DocumentId document)
    {
        if(Id==Guid.Empty||!Enum.IsDefined(Kind)||Path is null||Path.DocumentId!=document||Path.Slots.IsEmpty)
            throw new CadValidationException("A mechanism joint needs an identity, a kind and a concrete instance path.");
        CadGuard.Name(Name);Origin.Validate();Axis.Validate();
        if(Math.Abs(Axis.Length-1)>1e-8)throw new CadValidationException("A mechanism axis must be a unit direction.");
        if(!double.IsFinite(Min)||!double.IsFinite(Max)||Min>Max||Kind==MechanismJointKind.Revolute&&(Min< -64*Math.PI||Max>64*Math.PI)||
            Kind==MechanismJointKind.Slider&&(Min< -1e6||Max>1e6))
            throw new CadValidationException("Mechanism joint limits are invalid.");
    }
    /// <summary>Assembly-space motion applied before the occurrence's own world placement.</summary>
    public RigidTransform3d Motion(double value)=>Kind==MechanismJointKind.Slider?
        RigidTransform3d.Translate(Axis.X*value,Axis.Y*value,Axis.Z*value):
        RigidTransform3d.Translate(Origin.X,Origin.Y,Origin.Z)*new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(Axis,value))*
        RigidTransform3d.Translate(-Origin.X,-Origin.Y,-Origin.Z);
}
public sealed record CamPoint(double AngleDegrees,double Lift);
public sealed record MechanismRelation(Guid Id,string Name,MechanismRelationKind Kind,Guid Driver,Guid Follower,double Ratio,ImmutableArray<CamPoint> Cam=default)
{
    public ImmutableArray<CamPoint> Cam {get;init;}=Cam.IsDefault?[]:Cam;
    public double Evaluate(MechanismJoint driver,double value)
    {
        switch(Kind)
        {
            case MechanismRelationKind.Gear:return Ratio*value;
            case MechanismRelationKind.RackPinion:return driver.Kind==MechanismJointKind.Revolute?Ratio*value:value/Ratio;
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

public sealed record MechanismBook(ImmutableArray<MechanismJoint> Joints,ImmutableArray<MechanismRelation> Relations)
{
    public static MechanismBook Empty {get;}=new([],[]);
    public bool IsEmpty=>Joints.IsDefaultOrEmpty&&Relations.IsDefaultOrEmpty;

    /// <summary>Structural validation kept by every snapshot; a joint whose instance was deleted is stale, not invalid.</summary>
    public void ValidateStructure(DocumentId document)=>Validate(document,null);
    public void Validate(DocumentSnapshot document)=>Validate(document.Id,document.EnumerateOccurrences().Select(o=>o.Path).ToHashSet());
    public IEnumerable<MechanismJoint> StaleJoints(DocumentSnapshot document)
    {var paths=document.EnumerateOccurrences().Select(o=>o.Path).ToHashSet();return Joints.Where(j=>!paths.Contains(j.Path));}
    private void Validate(DocumentId document,HashSet<OccurrencePath>? occurrences)
    {
        if(Joints.IsDefault||Relations.IsDefault||Joints.Length>256||Relations.Length>256)throw new CadValidationException("Invalid mechanism collections.");
        var joints=new Dictionary<Guid,MechanismJoint>();
        foreach(var joint in Joints)
        {
            joint.Validate(document);
            if(!joints.TryAdd(joint.Id,joint))throw new CadValidationException("Duplicate mechanism joint.");
            if(occurrences is not null&&!occurrences.Contains(joint.Path))throw new CadValidationException($"Mechanism joint '{joint.Name}' refers to a missing instance.");
        }
        if(Joints.Select(j=>j.Path).Distinct().Count()!=Joints.Length)throw new CadValidationException("Each instance carries at most one mechanism joint.");
        var followers=new HashSet<Guid>();var ids=new HashSet<Guid>();
        foreach(var relation in Relations)
        {
            if(relation.Id==Guid.Empty||!ids.Add(relation.Id)||!Enum.IsDefined(relation.Kind)||!joints.TryGetValue(relation.Driver,out var driver)||
                !joints.TryGetValue(relation.Follower,out var follower)||relation.Driver==relation.Follower||!followers.Add(relation.Follower)||
                !double.IsFinite(relation.Ratio))
                throw new CadValidationException("A mechanism relation needs two existing, distinct joints and drives a follower only once.");
            CadGuard.Name(relation.Name);
            bool valid=relation.Kind switch
            {
                MechanismRelationKind.Gear=>driver.Kind==MechanismJointKind.Revolute&&follower.Kind==MechanismJointKind.Revolute&&relation.Ratio!=0&&Math.Abs(relation.Ratio)<=1000,
                MechanismRelationKind.RackPinion=>driver.Kind!=follower.Kind&&relation.Ratio>0&&relation.Ratio<=1e5,
                _=>driver.Kind==MechanismJointKind.Revolute&&follower.Kind==MechanismJointKind.Slider&&relation.Cam.Length is >= 2 and <= 720&&
                    relation.Cam.All(p=>p is not null&&double.IsFinite(p.AngleDegrees)&&p.AngleDegrees is >= 0 and < 360&&double.IsFinite(p.Lift)&&Math.Abs(p.Lift)<=1e5)&&
                    relation.Cam.Select(p=>p.AngleDegrees).Distinct().Count()==relation.Cam.Length
            };
            if(!valid)throw new CadValidationException($"Mechanism relation '{relation.Name}' does not fit its joint kinds or parameters.");
            if(relation.Kind!=MechanismRelationKind.Cam&&!relation.Cam.IsEmpty)throw new CadValidationException("Only a cam relation carries a lift table.");
        }
        _=Order();
    }

    /// <summary>Joints whose values are inputs (not driven by any relation).</summary>
    public IEnumerable<MechanismJoint> Drivers=>Joints.Where(j=>Relations.All(r=>r.Follower!=j.Id));

    private IReadOnlyList<MechanismRelation> Order()
    {
        var ordered=new List<MechanismRelation>();var known=Drivers.Select(j=>j.Id).ToHashSet();var pending=Relations.ToList();
        while(pending.Count>0)
        {
            var ready=pending.Where(r=>known.Contains(r.Driver)).ToArray();
            if(ready.Length==0)throw new CadValidationException("Mechanism relations form a cycle.");
            foreach(var r in ready){ordered.Add(r);known.Add(r.Follower);pending.Remove(r);}
        }
        return ordered;
    }

    /// <summary>Propagates driver values through the relations and checks every joint limit.</summary>
    public ImmutableDictionary<Guid,double> Solve(IReadOnlyDictionary<Guid,double> inputs)
    {
        var joints=Joints.ToDictionary(j=>j.Id);var values=new Dictionary<Guid,double>();
        foreach(var driver in Drivers)values[driver.Id]=inputs.TryGetValue(driver.Id,out var v)?v:0;
        foreach(var relation in Order())values[relation.Follower]=relation.Evaluate(joints[relation.Driver],values[relation.Driver]);
        foreach(var (id,value) in values)
        {
            var joint=joints[id];
            if(!double.IsFinite(value)||value<joint.Min-1e-9||value>joint.Max+1e-9)
                throw new CadValidationException($"Joint '{joint.Name}' leaves its limits ({value:0.###} outside [{joint.Min:0.###}, {joint.Max:0.###}]).");
        }
        return values.ToImmutableDictionary();
    }

    /// <summary>Per-occurrence motion. Nested joints compose outer-to-inner: world = M_parent · M_child · W₀.</summary>
    public ImmutableDictionary<OccurrencePath,RigidTransform3d> Motions(IReadOnlyDictionary<Guid,double> values,IEnumerable<OccurrencePath> occurrences)
    {
        var byPath=Joints.ToDictionary(j=>j.Path);var result=ImmutableDictionary.CreateBuilder<OccurrencePath,RigidTransform3d>();
        foreach(var path in occurrences)
        {
            var motion=RigidTransform3d.Identity;bool moved=false;
            for(int length=path.Slots.Length;length>=1;length--)
            {
                var prefix=new OccurrencePath(path.DocumentId,path.Slots.Take(length).ToImmutableArray());
                if(byPath.TryGetValue(prefix,out var joint)&&values.TryGetValue(joint.Id,out var value)){motion=joint.Motion(value)*motion;moved=true;}
            }
            if(moved)result[path]=motion;
        }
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
            if(!occurrences.TryGetValue(joint.Path,out var occurrence))throw new CadValidationException($"Joint '{joint.Name}' refers to a missing instance.");
            var placement=OccurrencePlacement.Resolve(doc,joint.Path);
            if(!placement.CanMoveIndependently)throw new CadValidationException($"Joint '{joint.Name}' moves a shared sub-assembly instance; make it unique first.");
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

    /// <summary>Uniform sweep of one driver joint; other drivers stay at their given values.</summary>
    public ImmutableArray<MechanismFrame> Sweep(DocumentSnapshot document,Guid driver,double from,double to,int steps,IReadOnlyDictionary<Guid,double>? others=null)
    {
        Validate(document);
        if(Drivers.All(j=>j.Id!=driver))throw new CadValidationException("Choose a driving joint (one not driven by a relation).");
        if(steps is < 1 or > 10000||!double.IsFinite(from)||!double.IsFinite(to))throw new CadValidationException("Choose 1 to 10000 finite sweep steps.");
        var paths=document.EnumerateOccurrences().Select(o=>o.Path).ToArray();
        var frames=ImmutableArray.CreateBuilder<MechanismFrame>(steps+1);
        for(int i=0;i<=steps;i++)
        {
            double value=from+(to-from)*i/steps;
            var inputs=new Dictionary<Guid,double>(others??new Dictionary<Guid,double>()){[driver]=value};
            var solved=Solve(inputs);frames.Add(new(value,solved,Motions(solved,paths)));
        }
        return frames.MoveToImmutable();
    }
}
