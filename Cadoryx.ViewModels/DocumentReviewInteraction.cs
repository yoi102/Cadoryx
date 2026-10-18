using Cadoryx.Editor;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public partial class DocumentReviewViewModel
{
    [ObservableProperty] private bool isViewportSection;
    [ObservableProperty] private bool isViewportMeasurement;
    [ObservableProperty] private bool highlightWhileHover=true;
    [ObservableProperty] private CadSelectionLevel selectionLevel;
    partial void OnSelectionLevelChanging(CadSelectionLevel value)
    {if(!Enum.IsDefined(value))throw new ArgumentOutOfRangeException(nameof(value));}
    partial void OnSelectionLevelChanged(CadSelectionLevel value)=>document.Selection.Replace([]);
    private long viewportPickSequence;
    public bool HasViewportReview=>IsViewportSection||IsViewportMeasurement;
    public string ViewportReviewHint=>IsViewportSection?R("ViewportSectionHint"):PointMeasurementHint();
    public double SectionMinimum=>SectionRange().Min;
    public double SectionMaximum=>SectionRange().Max;
    private (double Min,double Max) SectionRange()
    {
        if(SceneEnvelope.Measure(Filter(document.Scene).Items) is not {} bounds)return (-100,100);
        var (min,max)=SectionAxis switch
        {SectionAxis.X=>(bounds.Min.X,bounds.Max.X),SectionAxis.Y=>(bounds.Min.Y,bounds.Max.Y),_=>(bounds.Min.Z,bounds.Max.Z)};
        double margin=Math.Max((max-min)*.05,.01);
        return (Math.Max(-1e9,min-margin),Math.Min(1e9,max+margin));
    }
    private bool CanStartViewportReview()=>!disposed&&!document.IsDetached&&!document.IsClosingRequested&&
        !document.IsWorking&&!document.IsViewportConstructing&&document.PreviewScene is null;
    [RelayCommand] private void ToggleViewportSection()
    {
        if(IsViewportSection){EndViewportReview();return;}
        if(!CanStartViewportReview())return;
        EndViewportReview();IsViewportSection=true;
        if(SectionPlanes.Count==0)AddViewportSection("Z");else LoadActiveSectionPlane();
    }
    [RelayCommand] private void ToggleViewportMeasurement()
    {
        if(IsViewportMeasurement){EndViewportReview();return;}
        if(!CanStartViewportReview()||inspector is null)return;
        EndViewportReview();document.Selection.Replace([]);ViewportMeasurementMode=ViewportMeasurementMode.Body;IsViewportMeasurement=true;
        MeasurementStatus=R("ViewportMeasurementHint");
    }
    [RelayCommand] public void EndViewportReview()
    {
        viewportPickSequence++;pending?.Cancel();IsViewportMeasurement=false;IsViewportSection=false;
        MeasurementPicks.Clear();PointMeasurementResult=null;MeasurementOverlayChanged?.Invoke(this,EventArgs.Empty);
    }
    public async Task StopViewportReviewAsync()
    {
        EndViewportReview();
        if(measurementTask is {} running)await running;
    }
    partial void OnIsViewportSectionChanged(bool value)=>NotifyViewportReview();
    partial void OnIsViewportMeasurementChanged(bool value)=>NotifyViewportReview();
    private void NotifyViewportReview()
    {
        OnPropertyChanged(nameof(HasViewportReview));OnPropertyChanged(nameof(ViewportReviewHint));
        SectionChanged?.Invoke(this,EventArgs.Empty);
    }
    public void UpdateInteractiveSection()
    {
        OnPropertyChanged(nameof(SectionMinimum));OnPropertyChanged(nameof(SectionMaximum));
        if(IsViewportSection&&!synchronizingSectionPlanes)ApplySection();
    }
    public void MoveViewportSection(double offset)
    {
        if(!IsViewportSection||ActiveSectionPlane is null||!double.IsFinite(offset))return;
        SectionOffsetMm=Math.Clamp(offset,SectionMinimum,SectionMaximum);
    }
    /// <summary>Ordinary viewport clicks select one body, then a second body for exact minimum distance.</summary>
    public async Task AcceptViewportMeasurementAsync(IReadOnlyList<SelectionTarget> picked)
    {
        if(!IsViewportMeasurement||disposed||document.IsDetached||document.IsClosingRequested)return;
        long request=++viewportPickSequence;
        if(picked.Count!=1){document.Selection.Replace([]);MeasurementStatus=R("ViewportMeasurementHint");return;}
        var current=document.Selection.Items;
        var next=current.Length==1&&current[0]!=picked[0]?new[]{current[0],picked[0]}:new[]{picked[0]};
        document.Selection.Replace(next);
        if(measurementTask is {IsCompleted:false} running)await running;
        if(request!=viewportPickSequence||!IsViewportMeasurement||disposed||document.IsDetached)return;
        await MeasureAsync();
    }
}
