namespace Cadoryx.Db.Assemblies;

/// <summary>
/// Tangent mates whose faces touch at single points: a sphere or a torus against a cone, a sphere against a torus, two tori, and a
/// torus leaning on the side of a cylinder (not seated round it). Spheres, cylinders and tori are offsets of a centre, an axis and
/// a middle circle by their (tube) radius, so they touch where those cores are the sum of the radii apart (from outside) or the
/// difference (one inside the other: a ball in a toroidal groove, a ring in a bore, a thin ring in a thick one's tube). A cone is
/// measured by the signed distance to its surface, outward positive, so a sphere or ring touches it where that distance is its
/// radius (outside) or minus its radius (inside the cone, as in a countersink). One residual row: the faces stay free to roll and
/// slide on each other.
/// </summary>
public static class AssemblyPointContact
{
    private enum CoreKind { Point, Line, Circle, Cone }
    private readonly record struct Core(CoreKind Kind,Vector3d Point,Vector3d Axis,double Radius,double Half)
    {
        /// <summary>The distance (signed, for a cone) from a point to this core and the direction it grows fastest in.</summary>
        public (double Value,Vector3d Gradient) Measure(Vector3d x)
        {
            var v=x-Point;
            switch(Kind)
            {
                case CoreKind.Point:{double d=v.Length;return(d,d>1e-12?v/d:Any(Axis));}
                case CoreKind.Line:{var w=v-Axis*v.Dot(Axis);double d=w.Length;return(d,d>1e-12?w/d:Any(Axis));}
                case CoreKind.Circle:
                {
                    var w=v-Axis*v.Dot(Axis);double rho=w.Length;var out_=rho>1e-12?w/rho:Any(Axis);
                    var d=x-(Point+out_*Radius);double length=d.Length;return(length,length>1e-12?d/length:out_);
                }
                default:
                {
                    double h=v.Dot(Axis);var w=v-Axis*h;double rho=w.Length;var out_=rho>1e-12?w/rho:Any(Axis);
                    double s=Math.Sin(Half),c=Math.Cos(Half);
                    // Beyond the apex the nearest point of the cone is the apex itself.
                    if(rho*s+h*c<0){double d=v.Length;return(d,d>1e-12?v/d:Axis*-1);}
                    return(rho*c-h*s,out_*c-Axis*s);
                }
            }
        }
        public Vector3d At(double t)
        {
            var u=Any(Axis);var w=Axis.Cross(u);
            return Point+(u*Math.Cos(t)+w*Math.Sin(t))*Radius;
        }
    }

    /// <summary>Whether this contact is one of the point contacts (a torus and a cylinder: only when it keeps a distance).</summary>
    public static bool Covers(TangentContact contact,double target)=>contact is TangentContact.PointCone or TangentContact.ConePoint or
        TangentContact.PointTorus or TangentContact.TorusPoint or TangentContact.ConeTorus or TangentContact.TorusCone or TangentContact.TorusTorus||
        contact is TangentContact.AxisTorus or TangentContact.TorusAxis&&target>0;

    private static bool HasCone(TangentContact contact)=>contact is TangentContact.PointCone or TangentContact.ConePoint or
        TangentContact.ConeTorus or TangentContact.TorusCone;

    /// <summary>The radius of the face that is not a cone (a cone touches at that radius from its surface).</summary>
    private static double Offset(AssemblyDatumReference datum)=>datum.Geometry switch
    {
        AssemblyDatumGeometry.TorusFace=>datum.MinorRadiusMm,
        AssemblyDatumGeometry.ConeFace=>0,
        _=>datum.RadiusMm
    };

    /// <summary>
    /// Which face can enclose the other, if either: the cone round a sphere or ring, the torus round a smaller ball, the bore round
    /// a ring, the thicker torus round the thinner one. Null when neither can.
    /// </summary>
    private static bool? PrimaryEncloses(TangentContact contact,AssemblyDatumReference primary,AssemblyDatumReference secondary)=>contact switch
    {
        TangentContact.ConePoint or TangentContact.ConeTorus=>true,
        TangentContact.PointCone or TangentContact.TorusCone=>false,
        TangentContact.TorusPoint=>secondary.RadiusMm<primary.MinorRadiusMm-1e-9?true:null,
        TangentContact.PointTorus=>primary.RadiusMm<secondary.MinorRadiusMm-1e-9?false:null,
        TangentContact.AxisTorus=>RingFitsInBore(primary,secondary)?true:null,
        TangentContact.TorusAxis=>RingFitsInBore(secondary,primary)?false:null,
        TangentContact.TorusTorus=>RingFitsInTube(primary,secondary)?true:RingFitsInTube(secondary,primary)?false:null,
        _=>null
    };
    /// <summary>A ring can lie inside a bore against its wall only when it fits in it lying flat: its middle circle always reaches
    /// at least its major radius from the axis, so the major plus the tube radius must be less than the bore radius.</summary>
    private static bool RingFitsInBore(AssemblyDatumReference bore,AssemblyDatumReference ring)=>
        ring.RadiusMm+ring.MinorRadiusMm<bore.RadiusMm-1e-9;
    /// <summary>A thin ring can lie inside a thick ring's tube only when its middle circle can come within the difference of the
    /// tube radii of the thick ring's middle circle all round: coaxial (the difference of the major radii) or standing across the
    /// tube (its own major radius).</summary>
    private static bool RingFitsInTube(AssemblyDatumReference thick,AssemblyDatumReference thin)=>
        thick.MinorRadiusMm>thin.MinorRadiusMm+1e-6&&
        Math.Min(Math.Abs(thick.RadiusMm-thin.RadiusMm),thin.RadiusMm)<thick.MinorRadiusMm-thin.MinorRadiusMm-1e-9;

    /// <summary>Whether one face can touch the other from inside.</summary>
    public static bool CanBeInside(TangentContact contact,AssemblyDatumReference primary,AssemblyDatumReference secondary)=>
        PrimaryEncloses(contact,primary,secondary) is not null;

    /// <summary>The distance and angle a point contact keeps from outside or from inside (the angle is π inside a cone).</summary>
    public static (double Distance,double Angle) Target(TangentContact contact,bool inside,AssemblyDatumReference primary,AssemblyDatumReference secondary)
    {
        inside&=CanBeInside(contact,primary,secondary);
        if(HasCone(contact))
            return(Offset(primary.Geometry==AssemblyDatumGeometry.ConeFace?secondary:primary),inside?Math.PI:0);
        double a=Offset(primary),b=Offset(secondary);
        return(inside?Math.Abs(a-b):a+b,0);
    }

    /// <summary>Whether a kept distance and angle say the faces touch from inside.</summary>
    public static bool Inside(TangentContact contact,double target,double angle,AssemblyDatumReference primary,AssemblyDatumReference secondary)
    {
        if(HasCone(contact))return angle>Math.PI/2;
        if(!CanBeInside(contact,primary,secondary))return false;
        double a=Offset(primary),b=Offset(secondary);
        return Math.Abs(target-Math.Abs(a-b))<Math.Abs(target-(a+b));
    }

    /// <summary>Whether the kept distance and angle are ones the faces can touch at.</summary>
    public static bool Admissible(TangentContact contact,double target,double angle,AssemblyDatumReference primary,AssemblyDatumReference secondary)
    {
        static bool Near(double value,double expected)=>Math.Abs(value-expected)<=1e-9*Math.Max(1,Math.Abs(expected));
        if(HasCone(contact))
            return Near(target,Target(contact,false,primary,secondary).Distance)&&(angle==0||angle==Math.PI);
        if(angle!=0)return false;
        return Near(target,Target(contact,false,primary,secondary).Distance)||
            CanBeInside(contact,primary,secondary)&&Near(target,Target(contact,true,primary,secondary).Distance);
    }

    /// <summary>Touching from inside or outside, judged from where the parts are now: inside when the enclosed face's core lies
    /// within the enclosing face.</summary>
    public static (double Distance,double Angle) Start(TangentContact contact,AssemblyDatumReference primary,AssemblyDatumReference secondary,
        RigidTransform3d primaryWorld,RigidTransform3d secondaryWorld)
    {
        bool inside=false;
        if(PrimaryEncloses(contact,primary,secondary) is {} primaryEncloses)
        {
            var (outer,inner,outerWorld,innerWorld)=primaryEncloses?(primary,secondary,primaryWorld,secondaryWorld):(secondary,primary,secondaryWorld,primaryWorld);
            var container=CoreOf(outer,outerWorld.Apply(outer.LocalPoint),outerWorld.Rotation.Rotate(outer.LocalAxis));
            var element=CoreOf(inner,innerWorld.Apply(inner.LocalPoint),innerWorld.Rotation.Rotate(inner.LocalAxis));
            inside=Extreme(container,element,true).Value<Offset(outer);
        }
        return Target(contact,inside,primary,secondary);
    }

    private static Core CoreOf(AssemblyDatumReference datum,Vector3d point,Vector3d axis)=>datum.Geometry switch
    {
        AssemblyDatumGeometry.SphereFace=>new(CoreKind.Point,point,axis,0,0),
        AssemblyDatumGeometry.CylinderFace=>new(CoreKind.Line,point,axis,0,0),
        AssemblyDatumGeometry.TorusFace=>new(CoreKind.Circle,point,axis,datum.RadiusMm,0),
        AssemblyDatumGeometry.ConeFace=>new(CoreKind.Cone,point,axis,0,datum.HalfAngleRad),
        _=>throw CadMessage.Failure("Db.PointContactNeedsSphereCylinder","A point contact needs a sphere, cylinder, cone or torus.")
    };

    /// <summary>The least (or greatest) measure from the other core over the element (a point, or every point of a circle), the
    /// point it is reached at and the direction the measure grows fastest when that point moves.</summary>
    private static (double Value,Vector3d Gradient) Extreme(Core other,Core element,bool max)
    {
        if(element.Kind==CoreKind.Point)return other.Measure(element.Point);
        double Score(double t){double value=other.Measure(element.At(t)).Value;return max?-value:value;}
        const int samples=96;double step=2*Math.PI/samples;
        var scores=new double[samples];
        for(int i=0;i<samples;i++)scores[i]=Score(step*i);
        // Every sample no worse than its neighbours brackets a valley; refine each (a ring touching at two places has two nearly
        // equal ones, and the best sample need not lie in the deeper) and keep the deepest.
        double bestT=0,bestScore=double.PositiveInfinity;
        for(int i=0;i<samples;i++)
        {
            double before=scores[(i+samples-1)%samples],after=scores[(i+1)%samples];
            // Not a valley, or a flat stretch (a ring coaxial with the other face measures the same all round: any point will do).
            if(scores[i]>before||scores[i]>after||scores[i]==before&&scores[i]==after)continue;
            double t=Refine(step*i-step,step*i+step);double s=Score(t);
            if(s<bestScore){bestScore=s;bestT=t;}
        }
        return other.Measure(element.At(bestT));
        double Refine(double lo,double hi)
        {
            // Golden-section search inside the bracket.
            const double ratio=0.6180339887498949;
            double x1=hi-ratio*(hi-lo),x2=lo+ratio*(hi-lo),f1=Score(x1),f2=Score(x2);
            for(int i=0;i<90&&hi-lo>1e-15;i++)
            {
                if(f1<f2){hi=x2;x2=x1;f2=f1;x1=hi-ratio*(hi-lo);f1=Score(x1);}
                else{lo=x1;x1=x2;f1=f2;x2=lo+ratio*(hi-lo);f2=Score(x2);}
            }
            return f1<f2?x1:x2;
        }
    }

    /// <summary>
    /// The residual of a point contact (zero when the faces touch) and the direction to move the second part in to make it grow:
    /// the least measure from outside, the greatest from inside (plus the radius inside a cone), less the kept distance.
    /// </summary>
    public static (double Residual,Vector3d Push) Evaluate(TangentContact contact,Vector3d pointA,Vector3d axisA,Vector3d pointB,Vector3d axisB,
        double target,double angle,AssemblyDatumReference primary,AssemblyDatumReference secondary)
    {
        bool inside=Inside(contact,target,angle,primary,secondary);
        var coreA=CoreOf(primary,pointA,axisA);var coreB=CoreOf(secondary,pointB,axisB);
        // The element runs over its points; the other core is measured from them. A sphere is always the element (one point), a
        // cone never is; inside, the enclosed face is the element.
        bool secondaryElement=primary.Geometry==AssemblyDatumGeometry.SphereFace?false:
            secondary.Geometry==AssemblyDatumGeometry.SphereFace?true:
            primary.Geometry is AssemblyDatumGeometry.ConeFace or AssemblyDatumGeometry.CylinderFace?true:
            secondary.Geometry is AssemblyDatumGeometry.ConeFace or AssemblyDatumGeometry.CylinderFace?false:
            !inside||PrimaryEncloses(contact,primary,secondary)==true;
        var (value,gradient)=secondaryElement?Extreme(coreA,coreB,inside):Extreme(coreB,coreA,inside);
        double residual=HasCone(contact)&&inside?value+target:value-target;
        return(residual,secondaryElement?gradient:gradient*-1);
    }

    private static Vector3d Any(Vector3d axis)=>(Math.Abs(axis.X)<.9?new Vector3d(1,0,0).Cross(axis):new Vector3d(0,1,0).Cross(axis)).Normalized();
}
