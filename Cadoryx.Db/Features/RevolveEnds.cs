namespace Cadoryx.Db.Features;

/// <summary>What the first direction of a revolution stops at instead of an angle.</summary>
public enum RevolveLimitKind { Vertex, PlanarFace }

/// <summary>
/// The vertex or flat face a revolution turns up to (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09), frozen where it was
/// picked, in the coordinates of the part: the point clicked (the vertex, or a point on the face) and, for a face, its plane's normal. The
/// revolution stops where the plane of its profile passes through the point; a face must lie in a plane that holds the axis, and then the
/// half of that plane the clicked point is on is the one the profile stops in.
/// </summary>
public sealed record RevolveLimit(RevolveLimitKind Kind,Vector3d Point,Vector3d Normal)
{
    public void Validate()
    {
        if(!Enum.IsDefined(Kind))throw CadMessage.Failure("Db.InvalidRevolutionLimit","Invalid revolution limit.");
        DatumConstructions.Coordinate(Point);Normal.Validate();
        if(Kind==RevolveLimitKind.PlanarFace?Math.Abs(Normal.Length-1)>1e-9:Normal!=Vector3d.Zero)
            throw CadMessage.Failure("Db.InvalidRevolutionLimit","Invalid revolution limit.");
    }
}

/// <summary>
/// The two directions, mid-plane and "up to" ends of a revolution (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09). A revolution
/// turns its profile about the axis from where the profile is drawn: by its angle (as before), the other way, half each way, by a second
/// angle the other way as well, or up to the angle at which the profile's plane passes through a picked vertex or lies in a picked flat face's
/// plane. The angles are found exactly from the frozen point and plane; a face whose plane does not hold the axis gives no one angle and is
/// refused.
/// </summary>
public static class RevolveEnds
{
    private const double Clearance=1e-7;
    /// <summary>A revolution by its angle in the direction it has always turned: what files before 0.7.26 hold.</summary>
    public static bool IsPlain(RevolveRecipe recipe)=>recipe.Side==ExtrusionSide.Positive&&recipe.Limit is null&&recipe.SecondAngleRadians==0;
    public static void Validate(RevolveRecipe recipe)
    {
        if(!Enum.IsDefined(recipe.Side))throw CadMessage.Failure("Db.InvalidRevolutionSide","Invalid revolution direction.");
        CadGuard.Finite(recipe.SecondAngleRadians);
        if(recipe.Side==ExtrusionSide.TwoSides)
        {
            CadGuard.Positive(recipe.SecondAngleRadians);
            if(recipe.AngleRadians+recipe.SecondAngleRadians>Math.Tau+1e-10)
                throw CadMessage.Failure("Db.RevolutionDirectionsExceedFullTurn","The two directions of the revolution together exceed a full turn.");
        }
        else if(recipe.SecondAngleRadians!=0)throw CadMessage.Failure("Db.InvalidRevolutionSide","Invalid revolution direction.");
        if(recipe.Limit is {} limit)
        {
            limit.Validate();
            if(recipe.Side is not (ExtrusionSide.Positive or ExtrusionSide.Negative))
                throw CadMessage.Failure("Db.RevolutionLimitOneDirection","A revolution up to a face or vertex turns one way only: choose that end with an angle, or reverse it.");
        }
    }

    /// <summary>The axis in the coordinates of the part, and the direction from it towards the profile, square to it.</summary>
    public static (Vector3d Point,Vector3d Direction,Vector3d Radial) Frame(RevolveRecipe recipe)
    {
        var (point,direction)=recipe.Axis?.InMeridian(recipe.Placement)??(Vector3d.Zero,Vector3d.UnitZ);
        // The profile lies in the placement's XZ meridian plane; its radial direction there is (dZ,0,-dX), on the side the profile is on.
        var radial=new Vector3d(direction.Z,0,-direction.X)*RevolveProfileValidation.RadialSign(recipe);
        var place=recipe.Placement;
        return (place.Apply(point),place.Rotation.Rotate(direction).Normalized(),place.Rotation.Rotate(radial).Normalized());
    }

    /// <summary>
    /// The angle the first direction turns up to its limit, in (0, 2π]: the vertex's half-plane about the axis, measured the way the
    /// revolution turns (positive about the axis, or the other way when reversed). Refused when the point lies on the axis, in the
    /// profile's own half-plane, or when a face's plane does not hold the axis.
    /// </summary>
    public static double LimitAngle(RevolveRecipe recipe)
    {
        var limit=recipe.Limit??throw CadMessage.Failure("Db.InvalidRevolutionLimit","Invalid revolution limit.");
        var (point,direction,radial)=Frame(recipe);
        if(limit.Kind==RevolveLimitKind.PlanarFace&&(Math.Abs(limit.Normal.Dot(direction))>1e-9||Math.Abs(limit.Normal.Dot(point-limit.Point))>Clearance))
            throw CadMessage.Failure("Db.RevolutionFaceMustHoldAxis","The face's plane must hold the revolution axis: only then does the revolution stop at one angle. Pick a flat face through the axis, or a vertex.");
        var offset=limit.Point-point;var across=offset-direction*offset.Dot(direction);
        if(across.Length<=Clearance)
            throw CadMessage.Failure("Db.RevolutionLimitOnAxis","The point the revolution turns up to lies on its axis: pick one away from the axis.");
        double sign=recipe.Side==ExtrusionSide.Negative?-1:1;
        double angle=Math.Atan2(sign*across.Dot(direction.Cross(radial)),across.Dot(radial));
        if(angle<0)angle+=Math.Tau;
        if(angle<=1e-9)throw CadMessage.Failure("Db.RevolutionLimitInProfilePlane","The point the revolution turns up to lies in the profile's own plane, where the revolution starts.");
        return angle;
    }

    /// <summary>Where the revolution starts, measured positive about the axis from the profile, and how far it turns from there (at most a full turn).</summary>
    public static (double Start,double Sweep) Sweep(RevolveRecipe recipe)
    {
        double first=recipe.Limit is null?recipe.AngleRadians:LimitAngle(recipe);
        return recipe.Side switch
        {
            ExtrusionSide.Negative=>(-first,first),
            ExtrusionSide.Symmetric=>(-first/2,first),
            ExtrusionSide.TwoSides=>(-recipe.SecondAngleRadians,first+recipe.SecondAngleRadians),
            _=>(0,first)
        };
    }
}
