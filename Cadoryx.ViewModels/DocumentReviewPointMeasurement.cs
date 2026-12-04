using System.Collections.ObjectModel;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public partial class DocumentReviewViewModel
{
    [ObservableProperty] private ViewportMeasurementMode viewportMeasurementMode=ViewportMeasurementMode.Body;
    public ObservableCollection<ViewportMeasurementPick> MeasurementPicks {get;}=[];
    public event EventHandler? MeasurementOverlayChanged;
    public ViewportMeasurementResult? PointMeasurementResult {get;private set;}
    [RelayCommand] private void StartViewportMeasurement(string? mode)
    {
        if(!Enum.TryParse<ViewportMeasurementMode>(mode,out var requested)||!Enum.IsDefined(requested)||!CanStartViewportReview())return;
        EndViewportReview();document.Selection.Replace([]);ViewportMeasurementMode=requested;
        MeasurementPicks.Clear();PointMeasurementResult=null;GeometryMeasurementResult=null;Result=null;Rows.Clear();IsViewportMeasurement=true;
        MeasurementStatus=PointMeasurementHint();MeasurementOverlayChanged?.Invoke(this,EventArgs.Empty);
    }
    private string PointMeasurementHint()=>R(ViewportMeasurementMode switch
    {ViewportMeasurementMode.Distance=>"MeasureDistanceHint",ViewportMeasurementMode.ThreePointAngle=>"MeasureVertexAngleHint",ViewportMeasurementMode.PlaneAngle=>"MeasurePlaneAngleHint",
     ViewportMeasurementMode.Geometry=>"MeasureGeometryHint",ViewportMeasurementMode.AlignView=>"AlignViewHint",_=>"ViewportMeasurementHint"});
    /// <summary>The edge or face measured last while <see cref="ViewportMeasurementMode.Geometry"/> is on.</summary>
    public ViewportGeometryMeasurement? GeometryMeasurementResult {get;private set;}
    /// <summary>
    /// An edge or a face was clicked while their dimensions are measured (2026-12-04): its kind, its length or area, and the
    /// radius and diameter of a circle, cylinder or sphere. The next click measures another one.
    /// </summary>
    public void AcceptViewportGeometry(ViewportGeometryMeasurement measured)
    {
        if(!IsViewportMeasurement||ViewportMeasurementMode!=ViewportMeasurementMode.Geometry||disposed||document.IsDetached)return;
        try{ArgumentNullException.ThrowIfNull(measured);measured.Validate();GeometryMeasurementResult=measured;RefreshGeometryMeasurementResult();}
        catch(Exception error){MeasurementStatus=error is Cadoryx.Db.CadValidationException?R(error.Message):CadMessageText.Of(error);}
    }
    private void RefreshGeometryMeasurementResult()
    {
        if(GeometryMeasurementResult is not {} measured)return;
        Rows.Clear();var settings=document.Session.Snapshot.Settings;
        double factor=Cadoryx.Db.DocumentSettings.MillimetersPerUnit(settings.DisplayUnit);
        string unit=settings.DisplayUnit switch{Cadoryx.Db.LengthUnit.Centimeter=>"cm",Cadoryx.Db.LengthUnit.Meter=>"m",Cadoryx.Db.LengthUnit.Inch=>"in",_=>"mm"};
        string Number(double value)=>value.ToString("F"+settings.DecimalPlaces);
        void Length(string key,double millimeters)=>Rows.Add(new(R(key),Number(millimeters/factor)+" "+unit));
        void Angle(string key,double degrees)=>Rows.Add(new(R(key),Number(degrees)+"°"));
        Rows.Add(new(R("MeasuredObject"),R("MeasuredKind"+measured.Kind+(measured.IsArc?"Arc":""))));
        if(measured.IsEdge)Length("MeasuredLength",measured.Size);
        else Rows.Add(new(R("MeasuredArea"),Number(measured.Size/(factor*factor))+" "+unit+"²"));
        switch(measured.Kind)
        {
            case MeasuredShapeKind.Circle or MeasuredShapeKind.Cylinder or MeasuredShapeKind.Sphere when measured.Radius is {} radius:
                Length("MeasuredRadius",radius);Length("MeasuredDiameter",radius*2);
                if(measured.IsArc)Angle("MeasuredArcAngle",measured.AngleDegrees!.Value);
                break;
            case MeasuredShapeKind.Ellipse or MeasuredShapeKind.Torus when measured.Radius is {} major&&measured.SecondRadius is {} minor:
                Length("MeasuredMajorRadius",major);Length("MeasuredMinorRadius",minor);break;
            case MeasuredShapeKind.Cone when measured.AngleDegrees is {} half:
                Angle("MeasuredHalfAngle",half);break;
        }
        MeasurementStatus=R("MeasurementPickAgain");
    }
    partial void OnViewportMeasurementModeChanged(ViewportMeasurementMode value)=>NotifyViewportReview();
    public void RejectViewportMeasurementPick(string message)=>MeasurementStatus=R(message);
    public void AcceptViewportPoint(ViewportMeasurementPick pick)
    {
        if(!IsViewportMeasurement||ViewportMeasurementMode==ViewportMeasurementMode.Body||disposed||document.IsDetached)return;
        try
        {
            pick.Point.Validate();pick.PlaneNormal?.Validate();
            // Facing a plane measures nothing: the first flat face clicked turns the view, and the picking is over.
            if(ViewportMeasurementMode==ViewportMeasurementMode.AlignView)
            {
                if(pick.PlaneNormal is not {} facing)throw new Cadoryx.Db.CadValidationException(R("AlignViewPlanarOnly"));
                EndViewportReview();document.AlignViewTo(pick.Point,facing);return;
            }
            if(ViewportMeasurementMode==ViewportMeasurementMode.PlaneAngle&&pick.PlaneNormal is null)
                throw new Cadoryx.Db.CadValidationException(R("MeasurePlanarFacesOnly"));
            if(PointMeasurementResult is not null){MeasurementPicks.Clear();PointMeasurementResult=null;Rows.Clear();}
            MeasurementPicks.Add(pick);
            int needed=ViewportMeasurement.RequiredPicks(ViewportMeasurementMode);
            if(MeasurementPicks.Count==needed)
            {
                try{PointMeasurementResult=ViewportMeasurement.Evaluate(ViewportMeasurementMode,MeasurementPicks);}
                catch{MeasurementPicks.RemoveAt(MeasurementPicks.Count-1);throw;}
                RefreshPointMeasurementResult();
            }
            else MeasurementStatus=PointMeasurementHint()+$" ({MeasurementPicks.Count}/{needed})";
        }
        catch(Exception error){MeasurementStatus=CadMessageText.Of(error);}
        MeasurementOverlayChanged?.Invoke(this,EventArgs.Empty);
    }
    private void RefreshPointMeasurementResult()
    {
        if(PointMeasurementResult is not {} result)return;
        Rows.Clear();var settings=document.Session.Snapshot.Settings;
        double factor=Cadoryx.Db.DocumentSettings.MillimetersPerUnit(settings.DisplayUnit);
        string unit=settings.DisplayUnit switch{Cadoryx.Db.LengthUnit.Centimeter=>"cm",Cadoryx.Db.LengthUnit.Meter=>"m",Cadoryx.Db.LengthUnit.Inch=>"in",_=>"mm"};
        string value=(result.IsAngle?result.Value:result.Value/factor).ToString("F"+settings.DecimalPlaces)+(result.IsAngle?"°":" "+unit);
        Rows.Add(new(R(result.IsAngle?"MeasuredAngle":"ExactDistance"),value));
        if(result.SupplementaryAngle is {} supplement)Rows.Add(new(R("SupplementaryAngle"),supplement.ToString("F"+settings.DecimalPlaces)+"°"));
        MeasurementStatus=R("MeasurementPickAgain");
    }
}
