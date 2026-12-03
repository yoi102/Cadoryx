using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>A 3D sketch constraint as a list row, with its description in the window language.</summary>
public sealed record Sketch3DConstraintRow(Sketch3DConstraint Constraint,string Label);

/// <summary>
/// The path as a table of points and the 3D sketch constraints as a list built from choices (2026-12-01: both were typed as
/// one line, the constraints in English keywords with point and segment numbers counted from 0). The text forms stay what
/// the editor stores and checks; the table and the list write them.
/// </summary>
public partial class WeldmentEditorViewModel
{
    public ObservableCollection<CoordinateRow> PathPoints {get;}=[];
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemovePathPointCommand),nameof(MovePathPointUpCommand),nameof(MovePathPointDownCommand))] private CoordinateRow? selectedPathPoint;
    private CoordinateTable? pathTable;
    private CoordinateTable PathTable=>pathTable??=new(PathPoints,
        text=>{try{return ParsePath(text).Select(p=>new CoordinateRow{X=p.X,Y=p.Y,Z=p.Z}).ToArray();}catch(CadValidationException){return null;}},
        rows=>FormatPath(rows.Select(r=>new Vector3d(r.X,r.Y,r.Z)).ToImmutableArray()),
        text=>Path=text);
    partial void OnPathChanged(string value){PathTable.Load(value);RefreshConstraintChoices();}
    partial void OnClosedChanged(bool value)=>RefreshConstraintChoices();

    /// <summary>A point after the selected one (or at the end), 100 mm along X from the point before it.</summary>
    [RelayCommand] private void AddPathPoint()
    {
        int at=SelectedPathPoint is {} selected?PathPoints.IndexOf(selected)+1:PathPoints.Count;
        var before=at>0?PathPoints[at-1]:null;
        var row=new CoordinateRow{X=(before?.X??0)+(before is null?0:100),Y=before?.Y??0,Z=before?.Z??0};
        PathTable.Insert(at,row);SelectedPathPoint=row;
    }
    /// <summary>The place of the selected point in the table; -1 without one.</summary>
    private int SelectedPathPointIndex=>SelectedPathPoint is {} row?PathPoints.IndexOf(row):-1;
    private bool CanRemovePathPoint=>SelectedPathPointIndex>=0&&PathPoints.Count>2;
    private bool CanMovePathPointUp=>SelectedPathPointIndex>0;
    private bool CanMovePathPointDown=>SelectedPathPointIndex is var at&&at>=0&&at<PathPoints.Count-1;
    private void NotifyPathPointCommands(){RemovePathPointCommand.NotifyCanExecuteChanged();MovePathPointUpCommand.NotifyCanExecuteChanged();MovePathPointDownCommand.NotifyCanExecuteChanged();}
    /// <summary>Removes the selected point; a path keeps at least two.</summary>
    [RelayCommand(CanExecute=nameof(CanRemovePathPoint))] private void RemovePathPoint()
    {
        if(SelectedPathPoint is not {} row||PathPoints.Count<=2)return;
        int at=PathPoints.IndexOf(row);PathTable.Remove(row);SelectedPathPoint=PathPoints[Math.Min(at,PathPoints.Count-1)];
    }
    [RelayCommand(CanExecute=nameof(CanMovePathPointUp))] private void MovePathPointUp(){if(SelectedPathPoint is {} row)PathTable.Move(row,-1);}
    [RelayCommand(CanExecute=nameof(CanMovePathPointDown))] private void MovePathPointDown(){if(SelectedPathPoint is {} row)PathTable.Move(row,1);}

    public ObservableCollection<Sketch3DConstraintRow> ConstraintRows {get;}=[];
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemoveConstraintCommand))] private Sketch3DConstraintRow? selectedConstraintRow;
    public IReadOnlyList<ExtrusionChoice<Sketch3DConstraintKind>> ConstraintKinds {get;}=
        Enum.GetValues<Sketch3DConstraintKind>().Select(k=>new ExtrusionChoice<Sketch3DConstraintKind>(k,KindLabel(k))).ToArray();
    [ObservableProperty] private Sketch3DConstraintKind newConstraintKind;
    [ObservableProperty] private ExtrusionChoice<int>? newConstraintFirst,newConstraintSecond;
    [ObservableProperty] private double newConstraintValue;
    private Sketch3DConstraint Probe=>new(NewConstraintKind,0);
    /// <summary>Points for the kinds about points, segments for the others.</summary>
    public IReadOnlyList<ExtrusionChoice<int>> FirstReferences=>Probe.UsesPoints?PointChoices():SegmentChoices();
    public IReadOnlyList<ExtrusionChoice<int>> SecondReferences=>Probe.UsesPointB?PointChoices():Probe.UsesSegmentB?SegmentChoices():[];
    public bool NewConstraintHasSecond=>Probe.UsesPointB||Probe.UsesSegmentB;
    public bool NewConstraintHasValue=>Probe.HasValue;
    public string NewConstraintValueLabel=>NewConstraintKind==Sketch3DConstraintKind.Angle?L("Sketch3DValueDegrees","Value (°)"):L("Sketch3DValueMm","Value (mm)");
    partial void OnNewConstraintKindChanged(Sketch3DConstraintKind value)=>RefreshConstraintChoices();
    partial void OnConstraintsChanged(string value)=>LoadConstraintRows(value);

    private ExtrusionChoice<int>[] PointChoices()=>PathPoints.Select((p,i)=>new ExtrusionChoice<int>(i,
        string.Format(CultureInfo.CurrentCulture,L("Sketch3DPointChoice","Point {0} ({1:0.###}, {2:0.###}, {3:0.###})"),i+1,p.X,p.Y,p.Z))).ToArray();
    private ExtrusionChoice<int>[] SegmentChoices()
    {
        int n=PathPoints.Count,count=Closed?n:n-1;
        return Enumerable.Range(0,Math.Max(0,count)).Select(s=>new ExtrusionChoice<int>(s,
            string.Format(CultureInfo.CurrentCulture,L("Sketch3DSegmentChoice","Segment {0} (point {1} to {2})"),s+1,s+1,(s+1)%n+1))).ToArray();
    }
    private void RefreshConstraintChoices()
    {
        int first=NewConstraintFirst?.Value??0,second=NewConstraintSecond?.Value??1;
        OnPropertyChanged(nameof(FirstReferences));OnPropertyChanged(nameof(SecondReferences));
        OnPropertyChanged(nameof(NewConstraintHasSecond));OnPropertyChanged(nameof(NewConstraintHasValue));OnPropertyChanged(nameof(NewConstraintValueLabel));
        NewConstraintFirst=FirstReferences.FirstOrDefault(c=>c.Value==first)??FirstReferences.FirstOrDefault();
        NewConstraintSecond=SecondReferences.FirstOrDefault(c=>c.Value==second&&c.Value!=NewConstraintFirst?.Value)??SecondReferences.FirstOrDefault(c=>c.Value!=NewConstraintFirst?.Value);
    }
    private void LoadConstraintRows(string text)
    {
        ImmutableArray<Sketch3DConstraint> list;
        try{list=ParseConstraints(text);}catch(CadValidationException){return;}
        ConstraintRows.Clear();foreach(var c in list)ConstraintRows.Add(new(c,Describe(c)));
    }
    /// <summary>Adds the constraint chosen below the list.</summary>
    [RelayCommand] private void AddConstraint()
    {
        if(NewConstraintFirst is not {} first)return;
        int second=-1;
        if(NewConstraintHasSecond){if(NewConstraintSecond is not {} b)return;second=b.Value;}
        var added=new Sketch3DConstraint(NewConstraintKind,first.Value,second,Probe.HasValue?NewConstraintValue:0);
        Constraints=FormatConstraints(ConstraintRows.Select(r=>r.Constraint).Append(added).ToImmutableArray());
    }
    private bool CanRemoveConstraint=>SelectedConstraintRow is not null;
    [RelayCommand(CanExecute=nameof(CanRemoveConstraint))] private void RemoveConstraint()
    {
        if(SelectedConstraintRow is not {} row)return;
        Constraints=FormatConstraints(ConstraintRows.Where(r=>!ReferenceEquals(r,row)).Select(r=>r.Constraint).ToImmutableArray());
    }
    internal static string KindLabel(Sketch3DConstraintKind kind)=>L("Sketch3DKind"+kind,kind.ToString());
    /// <summary>"Segment length: segment 1 = 120 mm", with points and segments counted from 1 as the lists show them.</summary>
    public static string Describe(Sketch3DConstraint c)
    {
        string Point(int i)=>string.Format(CultureInfo.CurrentCulture,L("Sketch3DPointShort","point {0}"),i+1);
        string Segment(int i)=>string.Format(CultureInfo.CurrentCulture,L("Sketch3DSegmentShort","segment {0}"),i+1);
        var parts=new List<string>{c.UsesPoints?Point(c.A):Segment(c.A)};
        if(c.UsesPointB)parts.Add(Point(c.B));else if(c.UsesSegmentB)parts.Add(Segment(c.B));
        var text=KindLabel(c.Kind)+": "+string.Join(", ",parts);
        if(c.HasValue)text+=" = "+c.Value.ToString("0.###",CultureInfo.CurrentCulture)+(c.Kind==Sketch3DConstraintKind.Angle?"°":" mm");
        return text;
    }
}
