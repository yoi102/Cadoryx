using Cadoryx.Db;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// G8 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09): the origin and axis of a joint or a loop are picked on an edge of the model in the main
/// view, as a revolve's axis is (a straight edge: its start and its direction; a round edge: its centre and its axis), instead of being typed
/// as six numbers. The numbers stay in the table and can still be typed.
/// </summary>
public partial class MechanismEditorViewModel
{
    /// <summary>The main view waits for an edge for the selected joint or loop.</summary>
    [ObservableProperty] private bool isPicking;
    private bool CanPickJointAxis=>CanEdit&&SelectedJoint is not null;
    private bool CanPickLoopAxis=>CanEdit&&SelectedLoop is not null;
    partial void OnSelectedJointChanged(MechanismJointViewModel? value)=>PickJointAxisCommand.NotifyCanExecuteChanged();
    partial void OnSelectedLoopChanged(MechanismLoopViewModel? value)=>PickLoopAxisCommand.NotifyCanExecuteChanged();

    [RelayCommand(CanExecute=nameof(CanPickJointAxis))] private Task PickJointAxisAsync()=>SelectedJoint is {} joint?PickAxisAsync((point,axis)=>
    {
        joint.OriginX=point.X;joint.OriginY=point.Y;joint.OriginZ=point.Z;joint.AxisX=axis.X;joint.AxisY=axis.Y;joint.AxisZ=axis.Z;
    }):Task.CompletedTask;
    [RelayCommand(CanExecute=nameof(CanPickLoopAxis))] private Task PickLoopAxisAsync()=>SelectedLoop is {} loop?PickAxisAsync((point,axis)=>
    {
        loop.OriginX=point.X;loop.OriginY=point.Y;loop.OriginZ=point.Z;loop.AxisX=axis.X;loop.AxisY=axis.Y;loop.AxisZ=axis.Z;
    }):Task.CompletedTask;

    private async Task PickAxisAsync(Action<Vector3d,Vector3d> apply)
    {
        var hint=L("MechanismPickAxisHint","Click a straight or round edge of the model for the origin and the axis; Esc gives it up.");
        IsPicking=true;Status=hint;
        (Vector3d Point,Vector3d Direction)? picked;
        try{picked=await document.PickModelAxisAsync(hint);}
        catch(Exception error){if(!disposed)Status=CadMessageText.Of(error);return;}
        finally{IsPicking=false;}
        if(disposed)return;
        if(picked is not {} axis){if(Status==hint)Status="";return;}
        apply(Round(axis.Point),Round(axis.Direction));ClearStudy();
        Status=L("MechanismAxisPicked","The origin and the axis are those of the picked edge.");
    }
    /// <summary>The picked numbers as the table shows them: noise below a millionth of a millimetre is dropped.</summary>
    private static Vector3d Round(Vector3d v)=>new(Math.Round(v.X,6),Math.Round(v.Y,6),Math.Round(v.Z,6));
}
