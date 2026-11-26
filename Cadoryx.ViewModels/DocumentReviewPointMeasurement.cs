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
        MeasurementPicks.Clear();PointMeasurementResult=null;Result=null;Rows.Clear();IsViewportMeasurement=true;
        MeasurementStatus=PointMeasurementHint();MeasurementOverlayChanged?.Invoke(this,EventArgs.Empty);
    }
    private string PointMeasurementHint()=>R(ViewportMeasurementMode switch
    {ViewportMeasurementMode.Distance=>"MeasureDistanceHint",ViewportMeasurementMode.ThreePointAngle=>"MeasureVertexAngleHint",ViewportMeasurementMode.PlaneAngle=>"MeasurePlaneAngleHint",_=>"ViewportMeasurementHint"});
    partial void OnViewportMeasurementModeChanged(ViewportMeasurementMode value)=>NotifyViewportReview();
    public void RejectViewportMeasurementPick(string message)=>MeasurementStatus=R(message);
    public void AcceptViewportPoint(ViewportMeasurementPick pick)
    {
        if(!IsViewportMeasurement||ViewportMeasurementMode==ViewportMeasurementMode.Body||disposed||document.IsDetached)return;
        try
        {
            pick.Point.Validate();pick.PlaneNormal?.Validate();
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
