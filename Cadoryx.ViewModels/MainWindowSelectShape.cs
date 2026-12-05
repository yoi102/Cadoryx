using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// Selecting in the 3D view with an outline other than the dragged rectangle (2026-12-05, as Blender's lasso and circle
/// select): a lasso drawn freely, or a circle that selects what it is dragged over.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>
    /// Arms the lasso ("Lasso") or the circle ("Circle") in the active document's views. The same again ends it, as Esc does;
    /// the other one takes its place.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void SelectWithShape(string shape)
    {
        if(ActiveDocument is not {} doc||!Enum.TryParse<CadSelectionShape>(shape,out var wanted)||wanted==CadSelectionShape.None)return;
        if(doc.SelectionShape==wanted){doc.EndSelectionShape();StatusText=Strings.ShapeSelectEnded;return;}
        if(!doc.BeginSelectionShape(wanted)){StatusText=Strings.ShapeSelectUnavailable;return;}
        StatusText=wanted==CadSelectionShape.Lasso?Strings.LassoSelectStatus:Strings.CircleSelectStatus;
        CommandLine.RecordAction(wanted==CadSelectionShape.Lasso?Strings.LassoSelect:Strings.CircleSelect);
    }
}

/// <summary>Walking through the model (2026-12-05, as Blender's walk navigation).</summary>
public partial class MainWindowViewModel
{
    /// <summary>
    /// Begins a walk in the active document's view: the keys move, the mouse turns. The same again ends it and keeps the view;
    /// in the view Enter or a click keeps it and Esc or the right button goes back.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void WalkView()
    {
        if(ActiveDocument is not {} doc)return;
        if(doc.EndWalk(true)){StatusText=Strings.WalkViewKept;return;}
        if(!doc.BeginWalk()){StatusText=Strings.WalkViewUnavailable;return;}
        StatusText=Strings.WalkViewStatus;CommandLine.RecordAction(Strings.WalkView);
    }
}
