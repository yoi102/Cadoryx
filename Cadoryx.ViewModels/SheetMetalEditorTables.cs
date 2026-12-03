using System.Collections.ObjectModel;
using Cadoryx.Db;
using Cadoryx.Editor;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// The base outline as a table of points with the bulge of each edge to the next point (2026-12-01: typed as one line of
/// x,y[,b] numbers). The text stays what the editor stores and checks, and is still there for pasting.
/// </summary>
public partial class SheetMetalEditorViewModel
{
    public ObservableCollection<CoordinateRow> OutlinePoints {get;}=[];
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemoveOutlinePointCommand),nameof(MoveOutlinePointUpCommand),nameof(MoveOutlinePointDownCommand))] private CoordinateRow? selectedOutlinePoint;
    private CoordinateTable? outlineTable;
    private CoordinateTable OutlineTable=>outlineTable??=new(OutlinePoints,
        text=>
        {
            try{var (points,bulges)=ParseShape(text);return points.Select((p,i)=>new CoordinateRow{X=p.X,Y=p.Y,Bulge=bulges.IsDefaultOrEmpty?0:bulges[i]}).ToArray();}
            catch(CadValidationException){return null;}
        },
        rows=>string.Join("; ",rows.Select(r=>r.Bulge==0?FormattableString.Invariant($"{r.X:0.######},{r.Y:0.######}"):
            FormattableString.Invariant($"{r.X:0.######},{r.Y:0.######},{r.Bulge:0.#########}"))),
        text=>Outline=text);
    partial void OnOutlineChanged(string value)=>OutlineTable.Load(value);
    /// <summary>A point after the selected one (or at the end), halfway to the next point, so the outline stays a simple polygon.</summary>
    [RelayCommand] private void AddOutlinePoint()
    {
        int at=SelectedOutlinePoint is {} selected?OutlinePoints.IndexOf(selected)+1:OutlinePoints.Count;
        var before=at>0?OutlinePoints[at-1]:null;var after=OutlinePoints.Count>0?OutlinePoints[at%OutlinePoints.Count]:null;
        var row=before is null||after is null?new CoordinateRow():new CoordinateRow{X=(before.X+after.X)/2,Y=(before.Y+after.Y)/2};
        OutlineTable.Insert(at,row);SelectedOutlinePoint=row;
    }
    /// <summary>The place of the selected point in the table; -1 without one.</summary>
    private int SelectedOutlinePointIndex=>SelectedOutlinePoint is {} row?OutlinePoints.IndexOf(row):-1;
    private bool CanRemoveOutlinePoint=>SelectedOutlinePointIndex>=0&&OutlinePoints.Count>3;
    private bool CanMoveOutlinePointUp=>SelectedOutlinePointIndex>0;
    private bool CanMoveOutlinePointDown=>SelectedOutlinePointIndex is var at&&at>=0&&at<OutlinePoints.Count-1;
    private void NotifyOutlinePointCommands(){RemoveOutlinePointCommand.NotifyCanExecuteChanged();MoveOutlinePointUpCommand.NotifyCanExecuteChanged();MoveOutlinePointDownCommand.NotifyCanExecuteChanged();}
    /// <summary>Removes the selected point; an outline keeps at least three.</summary>
    [RelayCommand(CanExecute=nameof(CanRemoveOutlinePoint))] private void RemoveOutlinePoint()
    {
        if(SelectedOutlinePoint is not {} row||OutlinePoints.Count<=3)return;
        int at=OutlinePoints.IndexOf(row);OutlineTable.Remove(row);SelectedOutlinePoint=OutlinePoints[Math.Min(at,OutlinePoints.Count-1)];
    }
    [RelayCommand(CanExecute=nameof(CanMoveOutlinePointUp))] private void MoveOutlinePointUp(){if(SelectedOutlinePoint is {} row)OutlineTable.Move(row,-1);}
    [RelayCommand(CanExecute=nameof(CanMoveOutlinePointDown))] private void MoveOutlinePointDown(){if(SelectedOutlinePoint is {} row)OutlineTable.Move(row,1);}
}
