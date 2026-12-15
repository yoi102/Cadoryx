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
    /// <summary>"Edges", "Faces" or "FullRound" (a drop-down list writes nothing chosen here for a moment while its window is made).</summary>
    [ObservableProperty] private string filletType="Edges";
    /// <summary>The face fillet or full round chosen instead: the window closes and the face editor of that kind opens.</summary>
    public event EventHandler<FaceFeatureKind>? FaceBlendRequested;
    partial void OnFilletTypeChanged(string value)
    {
        // Only the two kinds made in the face editor are a request (2026-12-16). Everything but "Edges" was one: Avalonia's ComboBox
        // clears its SelectedValue when it gets its items, which writes null here before the window is shown and "Edges" again after it,
        // and that null asked for a full round. The main window kept the request and opened the full-round editor after every new
        // fillet, kept or cancelled.
        FaceFeatureKind? kind=value switch{"Faces"=>FaceFeatureKind.FaceFillet,"FullRound"=>FaceFeatureKind.FullRound,_=>null};
        if(kind is not {} blend||!CanChooseFilletType)return;
        FaceBlendRequested?.Invoke(this,blend);
        CancelCommand.Execute(null);
    }
}
