using CommunityToolkit.Mvvm.Input;
using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// Small view and selection commands taken from FreeCAD and Blender (2026-12-04, second look; the keys and the commands were read
/// from the installed programs): the picture turned by a quarter, the opposite side, one remembered view, and the selection inverted.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>
    /// Turns the picture of the active view by a quarter about the line of sight: "Left" counter-clockwise, "Right" clockwise
    /// (FreeCAD's "Rotate left" and "Rotate right", Shift+Left and Shift+Right).
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void RollView(string direction)
    {
        if(ActiveDocument is not {} doc)return;
        bool left=direction!="Right";
        doc.RollView(left?90:-90);
        CommandLine.RecordAction(left?Strings.ViewRollLeft:Strings.ViewRollRight);
    }

    /// <summary>Looks at the model from the opposite side: half a turn about the vertical (Blender's keypad 9).</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void OppositeView()
    {
        if(ActiveDocument is not {} doc)return;
        doc.OrbitView(180,0);
        CommandLine.RecordAction(Strings.ViewOpposite);
    }

    /// <summary>Remembers the active view as it is (FreeCAD's "Store working view", Shift+End): one view a document, until it is closed.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void StoreView()
    {
        if(ActiveDocument is not {} doc)return;
        StatusText=doc.StoreWorkingView()?Strings.WorkingViewStored:Strings.WorkingViewNoView;
    }

    /// <summary>Goes back to the remembered view (FreeCAD's "Recall working view", End).</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void RecallView()
    {
        if(ActiveDocument is not {} doc)return;
        StatusText=doc.RecallWorkingView()?Strings.WorkingViewRecalled:Strings.WorkingViewNone;
    }

    /// <summary>
    /// The next click on a flat face turns the active view to look straight at it (FreeCAD's "Align to selection", the "Normal to"
    /// of other CAD programs). Esc gives the picking up.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void AlignView()
    {
        if(ActiveDocument is not {} doc)return;
        doc.Review.StartViewportMeasurementCommand.Execute(nameof(Cadoryx.Rendering.ViewportMeasurementMode.AlignView));
        if(doc.Review is {IsViewportMeasurement:true,ViewportMeasurementMode:Cadoryx.Rendering.ViewportMeasurementMode.AlignView})StatusText=Strings.AlignViewHint;
    }

    /// <summary>Selects every visible body that is not selected and lets go of those that are (Blender's Ctrl+I).</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void InvertSelection()=>ActiveDocument?.InvertBodySelection();

    /// <summary>
    /// The active view turns about the vertical by itself until the command is given again, Esc is pressed or a mouse button goes
    /// down in the view (FreeCAD's "Turntable").
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void ToggleTurntable()
    {
        if(ActiveDocument is not {} doc)return;
        doc.SetTurntable(!doc.IsTurntable);
        StatusText=doc.IsTurntable?Strings.TurntableOnStatus:Strings.TurntableOffStatus;
    }

    /// <summary>Selects what was selected before (FreeCAD's "Selection back"); Alt+Left.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void SelectionBack(){if(ActiveDocument is {} doc&&!doc.SelectionBack())StatusText=Strings.SelectionBackNone;}

    /// <summary>Selects what was selected after the selection gone back to (FreeCAD's "Selection forward"); Alt+Right.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void SelectionForward(){if(ActiveDocument is {} doc&&!doc.SelectionForward())StatusText=Strings.SelectionForwardNone;}

    /// <summary>
    /// A box is drawn around what is selected and its size is told in the status bar (FreeCAD's "Bounding box" of the selection).
    /// A setting of the application, saved at once, for every view.
    /// </summary>
    public bool ShowSelectionBounds=>_applicationSettings.Viewport.ShowSelectionBounds;
    [RelayCommand]
    private void ToggleSelectionBounds()
    {
        _applicationSettings.Viewport.ShowSelectionBounds=!_applicationSettings.Viewport.ShowSelectionBounds;
        VisualEffectsChanged(_applicationSettings.Viewport.ShowSelectionBounds?Strings.SelectionBoundsOnStatus:Strings.SelectionBoundsOffStatus);
    }
}
