using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// G8 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09): the lift table of the selected cam relation is a table of angles and lifts, with rows
/// added after the selected one and removed, instead of one line of angle:lift pairs; the line stays in the relation's row.
/// </summary>
public partial class MechanismEditorViewModel
{
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemoveCamPointCommand))] private CoordinateRow? selectedCamPoint;
    private bool CanAddCamPoint=>SelectedRelation is not null;
    private bool CanRemoveCamPoint=>SelectedRelation is {IsCam:true} relation&&SelectedCamPoint is {} row&&relation.CamPoints.Contains(row)&&relation.CamPoints.Count>2;
    partial void OnSelectedRelationChanged(MechanismRelationViewModel? value)
    {SelectedCamPoint=null;AddCamPointCommand.NotifyCanExecuteChanged();RemoveCamPointCommand.NotifyCanExecuteChanged();}

    /// <summary>A row after the selected one (or at the end): halfway to the next angle, or 30° on from the last, with the lift of the row before.</summary>
    [RelayCommand(CanExecute=nameof(CanAddCamPoint))] private void AddCamPoint()
    {
        if(SelectedRelation is not {IsCam:true} relation)return;
        var rows=relation.CamPoints;
        int at=SelectedCamPoint is {} selected&&rows.IndexOf(selected) is >=0 and var index?index+1:rows.Count;
        var before=at>0?rows[at-1]:null;var after=at<rows.Count?rows[at]:null;
        double angle=before is null?0:after is null?Math.Min(before.X+30,360):(before.X+after.X)/2;
        var row=new CoordinateRow{X=Math.Round(angle,6),Y=before?.Y??0};
        relation.CamTable.Insert(at,row);SelectedCamPoint=row;ClearStudy();
    }
    [RelayCommand(CanExecute=nameof(CanRemoveCamPoint))] private void RemoveCamPoint()
    {
        if(SelectedRelation is not {IsCam:true} relation||SelectedCamPoint is not {} row||relation.CamPoints.Count<=2)return;
        int at=relation.CamPoints.IndexOf(row);relation.CamTable.Remove(row);
        SelectedCamPoint=relation.CamPoints[Math.Min(at,relation.CamPoints.Count-1)];ClearStudy();
    }
}
