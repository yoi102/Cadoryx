using OCCT;

namespace Cadoryx.NativeOcct;

/// <summary>Application placement construction; returns the SWIG native value itself.</summary>
public static class NativePlacement
{
    public static gp_Trsf TranslationAndRotation(double x,double y,double z,
        double axisX=0,double axisY=0,double axisZ=1,double angle=0)
    {
        double axisSquared = axisX * axisX + axisY * axisY + axisZ * axisZ;
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z) ||
            !double.IsFinite(angle) || !double.IsFinite(axisSquared) || axisSquared <= 0)
            throw new ArgumentOutOfRangeException(nameof(angle), "Transform values must be finite and the rotation axis must be non-zero.");
        var transform=new gp_Trsf();
        try
        {
            // SetRotation then SetTranslationPart preserves native Form/scale.
            // Do not reconstruct a native transform from its twelve coefficients.
            if(angle!=0)
            {
                using var origin=new gp_Pnt(0,0,0);
                using var direction=new gp_Dir(axisX,axisY,axisZ);
                using var axis=new gp_Ax1(origin,direction);
                transform.SetRotation(axis,angle);
            }
            using var translation=new gp_Vec(x,y,z);
            transform.SetTranslationPart(translation);
            return transform;
        }
        catch {transform?.Dispose();throw;}
    }

    public static gp_Trsf PlaneMirror(double x,double y,double z,double nx,double ny,double nz)
    {
        using var origin=new gp_Pnt(x,y,z);
        using var normal=new gp_Dir(nx,ny,nz);
        using var plane=new gp_Ax2(origin,normal);
        var transform=new gp_Trsf();
        try {transform.SetMirror(plane);return transform;}
        catch {transform?.Dispose();throw;}
    }

    public static gp_Ax1 Axis(double x,double y,double z,double nx,double ny,double nz)
    {
        using var origin=new gp_Pnt(x,y,z);
        using var direction=new gp_Dir(nx,ny,nz);
        return new gp_Ax1(origin,direction);
    }
}
