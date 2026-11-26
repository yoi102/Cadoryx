using Cadoryx.Db;

namespace Cadoryx.Rendering;

public enum ViewportMeasurementMode { Body, Distance, ThreePointAngle, PlaneAngle }
public sealed record ViewportMeasurementPick(Vector3d Point,Vector3d? PlaneNormal=null);
public sealed record ViewportMeasurementResult(double Value,bool IsAngle,IReadOnlyList<Vector3d> Points,double? SupplementaryAngle=null);
public static class ViewportMeasurement
{
    public static int RequiredPicks(ViewportMeasurementMode mode)=>mode switch
    {ViewportMeasurementMode.Distance or ViewportMeasurementMode.PlaneAngle=>2,ViewportMeasurementMode.ThreePointAngle=>3,_=>throw CadMessage.Failure("Ui.ChoosePointOrPlaneMeasurement","Choose a point or plane measurement.")};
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
