using System.Collections.ObjectModel;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public sealed record SketchCornerJoinItem(SketchEntityId Point,SketchOffsetJoin Join,string Label);

/// <summary>Corners of the next loop or region offset that are connected differently from the rest.</summary>
public partial class SketchEditorViewModel
{
    public ObservableCollection<SketchCornerJoinItem> CornerJoins {get;}=[];
    public bool HasCornerJoins=>CornerJoins.Count>0;
    /// <summary>The selected points get the connection that is picked now; a point set before is changed.</summary>
    [RelayCommand] private void SetCornerJoin()
    {
        if(!CanEdit)return;
        var points=SelectedEntities.Where(id=>Sketch.Points.Any(p=>p.Id==id)).ToArray();
        if(points.Length==0){Status=Text("SketchCornerJoinHint","Select the corner points first.");return;}
        foreach(var point in points)
        {
            var item=new SketchCornerJoinItem(point,OffsetJoin,$"{Entities.Single(e=>e.Id==point).Label} · {OffsetJoins.Single(j=>j.Key==OffsetJoin).Label}");
            var old=CornerJoins.FirstOrDefault(c=>c.Point==point);
            if(old is null)CornerJoins.Add(item);else CornerJoins[CornerJoins.IndexOf(old)]=item;
        }
        OnPropertyChanged(nameof(HasCornerJoins));
    }
    [RelayCommand] private void ClearCornerJoins(){CornerJoins.Clear();OnPropertyChanged(nameof(HasCornerJoins));}
    private Dictionary<SketchEntityId,SketchOffsetJoin>? AnalyticCorners()=>CornerJoins.Count==0?null:CornerJoins.ToDictionary(c=>c.Point,c=>c.Join);
    private Dictionary<SketchEntityId,SketchRegionAuthorJoin>? RegionCorners()=>CornerJoins.Count==0?null:CornerJoins.ToDictionary(c=>c.Point,c=>(SketchRegionAuthorJoin)c.Join);
    /// <summary>Points that were removed, or undone, cannot stay corners.</summary>
    private void DropMissingCorners()
    {
        foreach(var gone in CornerJoins.Where(c=>!Sketch.Points.Any(p=>p.Id==c.Point)).ToArray())CornerJoins.Remove(gone);
        OnPropertyChanged(nameof(HasCornerJoins));
    }
}
