using System.Collections.ObjectModel;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.History;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

/// <summary>One of the face sets of a face fillet or full round that clicked faces go to.</summary>
public sealed record FaceBlendSetChoice(int Index,string Label);
/// <summary>A face of a face fillet or full round in the editor's list, with the set it is in.</summary>
public sealed record FaceBlendRow(ExactTopologySelection Face,int Set,string Label);

/// <summary>
/// The face fillet and the full round (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09): faces clicked in the main view or in
/// this editor's view go to the set chosen. A face fillet takes two sets and a radius and rounds where they meet; a full round takes one side
/// face, the centre face and the other side face, and the next set is chosen after each click.
/// </summary>
public partial class FaceFeatureEditorViewModel
{
    public bool IsFaceFillet=>Kind==FaceFeatureKind.FaceFillet;
    public bool IsFullRound=>Kind==FaceFeatureKind.FullRound;
    public bool UsesBlendSets=>IsFaceFillet||IsFullRound;
    public ObservableCollection<ExactTopologySelection> FirstBlendFaces {get;}=[];
    /// <summary>The centre face of a full round.</summary>
    public ObservableCollection<ExactTopologySelection> CentreBlendFaces {get;}=[];
    public ObservableCollection<ExactTopologySelection> SecondBlendFaces {get;}=[];
    /// <summary>The faces of all sets in one list, each with its set's name.</summary>
    public ObservableCollection<FaceBlendRow> BlendRows {get;}=[];
    public IReadOnlyList<FaceBlendSetChoice> BlendSets=>IsFullRound?
        [new(0,Strings.FullRoundFirstSide),new(1,Strings.FullRoundCentre),new(2,Strings.FullRoundSecondSide)]:
        [new(0,Strings.FaceBlendFirstSet),new(2,Strings.FaceBlendSecondSet)];
    /// <summary>The set the next clicked face goes to: 0 first, 1 centre (full round), 2 second.</summary>
    [ObservableProperty] private int activeBlendSet;
    [ObservableProperty] private double blendRadius=1;
    [ObservableProperty] private FaceBlendRow? selectedBlendRow;
    private IEnumerable<ExactTopologySelection> BlendFaces=>FirstBlendFaces.Concat(CentreBlendFaces).Concat(SecondBlendFaces);
    private ObservableCollection<ExactTopologySelection> BlendSet(int index)=>index switch{1=>CentreBlendFaces,2=>SecondBlendFaces,_=>FirstBlendFaces};
    partial void OnSelectedBlendRowChanged(FaceBlendRow? value)=>RemoveFaceCommand.NotifyCanExecuteChanged();
    private string BlendSetLabel(int set)=>set switch{1=>Strings.FullRoundCentre,2=>IsFullRound?Strings.FullRoundSecondSide:Strings.FaceBlendSecondSet,_=>IsFullRound?Strings.FullRoundFirstSide:Strings.FaceBlendFirstSet};
    private void RefreshBlendRows()
    {
        BlendRows.Clear();
        foreach(var set in new[]{0,1,2})foreach(var face in BlendSet(set))BlendRows.Add(new(face,set,BlendSetLabel(set)+" · "+Strings.Face+" #"+face.FullTopologyIndex));
    }

    private void HookBlendSets()
    {foreach(var set in new[]{FirstBlendFaces,CentreBlendFaces,SecondBlendFaces})set.CollectionChanged+=(_,_)=>{RefreshBlendRows();Edited();OnPropertyChanged(nameof(Faces));};}
    private void AddBlendFace(ExactTopologySelection face)
    {
        var set=BlendSet(ActiveBlendSet);
        // A full round has one face in each set: a click replaces the set's face and moves on to the next set.
        if(IsFullRound){set.Clear();set.Add(face);if(ActiveBlendSet<2)ActiveBlendSet++;}
        else set.Add(face);
        SelectedBlendRow=BlendRows.LastOrDefault(r=>r.Face==face);
    }
    private void LoadBlend(GeometryRecipe recipe)
    {
        switch(recipe)
        {
            case FaceFilletRecipe fillet:
                BlendRadius=fillet.Radius;foreach(var face in fillet.FirstFaces)FirstBlendFaces.Add(face);foreach(var face in fillet.SecondFaces)SecondBlendFaces.Add(face);ActiveBlendSet=2;break;
            case FullRoundFilletRecipe round:
                foreach(var face in round.FirstSide)FirstBlendFaces.Add(face);foreach(var face in round.Centre)CentreBlendFaces.Add(face);foreach(var face in round.SecondSide)SecondBlendFaces.Add(face);
                ActiveBlendSet=2;break;
        }
        RefreshBlendRows();
    }
    private void ClearBlendSets(){FirstBlendFaces.Clear();CentreBlendFaces.Clear();SecondBlendFaces.Clear();SelectedBlendRow=null;ActiveBlendSet=0;}
    private bool RemoveBlendFace()
    {
        if(SelectedBlendRow is not {} row)return false;
        BlendSet(row.Set).Remove(row.Face);SelectedBlendRow=null;return true;
    }
    private GeometryRecipe BuildBlend(GeometryAssetRef geometry)=>IsFaceFillet?
        new FaceFilletRecipe(geometry,[..FirstBlendFaces],[..SecondBlendFaces],BlendRadius):
        new FullRoundFilletRecipe(geometry,[..FirstBlendFaces],[..CentreBlendFaces],[..SecondBlendFaces]);
}
