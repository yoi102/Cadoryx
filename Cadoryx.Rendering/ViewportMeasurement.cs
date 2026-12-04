using Cadoryx.Db;

namespace Cadoryx.Rendering;

/// <summary>
/// <see cref="Geometry"/> (2026-12-04, as FreeCAD's measure tool reads what is picked): one click on an edge gives its length, on
/// a face its area, each with the radius and diameter of a circle, cylinder or sphere.
/// <see cref="AlignView"/> (2026-12-04, FreeCAD's "Align to selection", the "Normal to" of other CAD programs): one click on a flat
/// face turns the view to look straight at it; nothing is measured.
/// </summary>
public enum ViewportMeasurementMode { Body, Distance, ThreePointAngle, PlaneAngle, Geometry, AlignView }
public sealed record ViewportMeasurementPick(Vector3d Point,Vector3d? PlaneNormal=null);
/// <summary>The exact curve of a measured edge or surface of a measured face, as far as its dimensions go.</summary>
public enum MeasuredShapeKind { Line, Circle, Ellipse, Curve, Plane, Cylinder, Sphere, Cone, Torus, Surface }
/// <summary>
/// What one picked edge or face measures, in mm, mm² and degrees: <see cref="Size"/> is an edge's length or a face's area;
/// <see cref="Radius"/> the radius of a circle, cylinder or sphere, or the major radius of an ellipse or torus;
/// <see cref="SecondRadius"/> the minor radius of an ellipse or torus; <see cref="AngleDegrees"/> the angle an arc spans (360 for a
/// whole circle) or a cone's half angle.
/// </summary>
public sealed record ViewportGeometryMeasurement(MeasuredShapeKind Kind,bool IsEdge,double Size,double? Radius=null,double? SecondRadius=null,double? AngleDegrees=null)
{
    /// <summary>An arc that is not a whole circle.</summary>
    public bool IsArc=>Kind==MeasuredShapeKind.Circle&&AngleDegrees is {} angle&&angle<360-1e-9;
    public void Validate()
    {
        if(!Enum.IsDefined(Kind)||IsEdge!=Kind is MeasuredShapeKind.Line or MeasuredShapeKind.Circle or MeasuredShapeKind.Ellipse or MeasuredShapeKind.Curve)
            throw new CadValidationException("MeasurePickEdgeOrFace");
        CadGuard.Finite(Size);
        foreach(var value in new[]{Radius,SecondRadius,AngleDegrees})if(value is {} number)CadGuard.Finite(number);
        if(Size<0||Radius<0||SecondRadius<0||AngleDegrees<0)throw new CadValidationException("MeasurePickEdgeOrFace");
    }
}
public sealed record ViewportMeasurementResult(double Value,bool IsAngle,IReadOnlyList<Vector3d> Points,double? SupplementaryAngle=null);
public static class ViewportMeasurement
{
    public static int RequiredPicks(ViewportMeasurementMode mode)=>mode switch
    {ViewportMeasurementMode.Distance or ViewportMeasurementMode.PlaneAngle=>2,ViewportMeasurementMode.ThreePointAngle=>3,ViewportMeasurementMode.Geometry or ViewportMeasurementMode.AlignView=>1,_=>throw CadMessage.Failure("Ui.ChoosePointOrPlaneMeasurement","Choose a point or plane measurement.")};
    public static ViewportMeasurementResult Evaluate(ViewportMeasurementMode mode,IReadOnlyList<ViewportMeasurementPick> picks)
    {
        if(picks.Count!=RequiredPicks(mode))throw CadMessage.Failure("Ui.MeasurementNeedsAllPicks","Measurement needs the complete ordered pick sequence.");
        foreach(var pick in picks){pick.Point.Validate();pick.PlaneNormal?.Validate();}
        var points=picks.Select(pick=>pick.Point).ToArray();
        if(mode==ViewportMeasurementMode.Distance)
        {double length=(points[1]-points[0]).Length;CadGuard.Finite(length);return new(length,false,points);}
        if(mode==ViewportMeasurementMode.ThreePointAngle)
        {
            var a=points[0]-points[1];var b=points[2]-points[1];
            if(a.Length<1e-9||b.Length<1e-9)throw CadMessage.Failure("Ui.AngleVertexDiffers","The angle vertex must differ from both endpoints.");
            return new(Math.Acos(Math.Clamp(a.Normalized().Dot(b.Normalized()),-1,1))*180/Math.PI,true,points);
        }
        if(picks[0].PlaneNormal is not {} first||picks[1].PlaneNormal is not {} second)
            throw CadMessage.Failure("Ui.SelectTwoPlanarFaces","Select two planar faces.");
        double angle=Math.Acos(Math.Clamp(Math.Abs(first.Normalized().Dot(second.Normalized())),0,1))*180/Math.PI;
        return new(angle,true,points,180-angle);
    }
}
