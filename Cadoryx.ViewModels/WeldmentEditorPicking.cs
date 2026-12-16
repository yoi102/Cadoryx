using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// G8 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09): the path's points are picked on edges of the model in the main view (the nearer end of
/// a straight edge, the centre of a round one) instead of typed. Each pick adds a point after the selected one and the next edge can be
/// clicked at once; Esc ends. A new weldment's example path is replaced by the first pick. The table and the text stay and can be typed.
/// </summary>
public partial class WeldmentEditorViewModel
{
    private const string ExamplePath="0,0,0; 1000,0,0; 1000,0,600";
    /// <summary>The main view waits for edges whose points join the path.</summary>
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(PickPathPointsCommand))] private bool isPickingPoints;
    private bool CanPickPathPoints=>CanEdit&&!IsPickingPoints;

    [RelayCommand(CanExecute=nameof(CanPickPathPoints))] private async Task PickPathPointsAsync()
    {
        if(!CanPickPathPoints)return;
        var hint=L("WeldmentPickPointsHint","Click edges of the model for the path: the nearer end of a straight edge, the centre of a round one. Esc ends.");
        bool replace=Path==ExamplePath&&editing is null;
        IsPickingPoints=true;Status=hint;
        // One point after the other: what is asked for stands between two clicks too.
        using var waiting=document.HoldToolPrompt();
        try
        {
            while(CanEdit)
            {
                PickedModelPoint? picked;
                try{picked=await document.PickModelPointAsync(hint);}
                catch(Exception error){if(!disposed)Status=CadMessageText.Of(error);return;}
                if(picked is not {} point||!CanEdit)return;
                var snapshot=document.Session.Snapshot;
                var at=document.SelectedTargetPart is {} part?point.In(snapshot,part):point.Local;
                at=new(Math.Round(at.X,6),Math.Round(at.Y,6),Math.Round(at.Z,6));
                if(replace){replace=false;Path=FormatPath([at]);SelectedPathPoint=PathPoints[0];}
                else
                {
                    int index=SelectedPathPoint is {} selected?PathPoints.IndexOf(selected)+1:PathPoints.Count;
                    var row=new CoordinateRow{X=at.X,Y=at.Y,Z=at.Z};PathTable.Insert(index,row);SelectedPathPoint=row;
                }
                Status=string.Format(CultureInfo.CurrentCulture,L("WeldmentPointPickedFormat","Point {0}: ({1:0.###}, {2:0.###}, {3:0.###}) mm. Click the next edge, or press Esc."),
                    PathPoints.IndexOf(SelectedPathPoint!)+1,at.X,at.Y,at.Z);
            }
        }
        finally{IsPickingPoints=false;}
    }
}
