using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

/// <summary>
/// The kinds of fillet behind the one fillet button (2026-12-06: one 圆角 button; step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5,
/// 2026-12-09): edges are rounded here; a fillet between two sets of faces and a full round are made in the face editor, which this window
/// gives way to when one of them is chosen.
/// </summary>
public partial class ContourLocalEditorViewModel
{
    public IReadOnlyList<GuidedChoice<string>> FilletTypes {get;}=
        [new("Edges",Strings.FilletTypeEdges),new("Faces",Strings.FilletTypeFaces),new("FullRound",Strings.FilletTypeFullRound)];
    /// <summary>Only a new fillet chooses its kind; a fillet of edges being edited stays one.</summary>
    public bool CanChooseFilletType=>IsFillet&&editing is null;
    /// <summary>"Edges", "Faces" or "FullRound".</summary>
    [ObservableProperty] private string filletType="Edges";
    /// <summary>The face fillet or full round chosen instead: the window closes and the face editor of that kind opens.</summary>
    public event EventHandler<FaceFeatureKind>? FaceBlendRequested;
    partial void OnFilletTypeChanged(string value)
    {
        if(value=="Edges"||!CanChooseFilletType)return;
        FaceBlendRequested?.Invoke(this,value=="Faces"?FaceFeatureKind.FaceFillet:FaceFeatureKind.FullRound);
        CancelCommand.Execute(null);
    }
}
