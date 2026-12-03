using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public sealed partial class WallThicknessViewModel(ExactTopologySelection face,double thickness):ObservableObject
{
    public ExactTopologySelection Face=>face;
    public string Label=>Strings.Face+" #"+face.FullTopologyIndex;
    [ObservableProperty] private double thickness=thickness;
}

/// <summary>Walls of their own thickness, corner style, and a closed hollow body.</summary>
public partial class FaceFeatureEditorViewModel
{
    public ObservableCollection<WallThicknessViewModel> Walls {get;}=[];
    /// <summary>The next faces picked get their own wall thickness instead of being opened.</summary>
    [ObservableProperty] private bool picksWalls;
    [ObservableProperty] private bool sharpCorners,hollow;
    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(RemoveWallCommand))] private WallThicknessViewModel? selectedWall;
    private void LoadOptions(GeometryRecipe recipe)
    {
        if(recipe is ShellRecipe shell){SharpCorners=shell.SharpCorners;foreach(var t in shell.FaceThicknesses)AddWall(new(t.Face,t.Thickness));}
        else if(recipe is SolidOffsetRecipe offset){SharpCorners=offset.SharpCorners;Hollow=offset.Hollow;}
    }
    private void AddWall(WallThicknessViewModel wall){wall.PropertyChanged+=OnRowChanged;Walls.Add(wall);}
    private bool TryPickWall(ExactTopologySelection face)
    {
        if(!IsShell||!PicksWalls)return false;
        var wall=new WallThicknessViewModel(face,Thickness);AddWall(wall);SelectedWall=wall;return true;
    }
    private void ClearWalls(){foreach(var wall in Walls)wall.PropertyChanged-=OnRowChanged;Walls.Clear();SelectedWall=null;}
    private bool CanRemoveWall=>CanEdit&&SelectedWall is not null;
    [RelayCommand(CanExecute=nameof(CanRemoveWall))] private void RemoveWall()
    {
        if(SelectedWall is not {} wall)return;
        wall.PropertyChanged-=OnRowChanged;Walls.Remove(wall);SelectedWall=Walls.FirstOrDefault();Edited();
    }
    private ImmutableArray<ShellFaceThickness> WallThicknesses=>Walls.Select(w=>new ShellFaceThickness(w.Face,w.Thickness)).ToImmutableArray();
}
