namespace Cadoryx.ViewModels;

/// <summary>
/// A view command a document asks its 3D views to carry out (<see cref="CadDocumentViewModel.ViewRequested"/>). Zoom, turn and
/// the pictures go to the view used last; the projection and the zoom window go to every view of the document.
/// </summary>
public abstract record CadViewRequest
{
    private CadViewRequest(){}
    /// <summary>Zoom about the view's centre; a factor above 1 comes closer.</summary>
    public sealed record Zoom(double Factor):CadViewRequest;
    /// <summary>Turn about the target by a step (degrees about the vertical, then about the view's horizontal).</summary>
    public sealed record Orbit(double YawDegrees,double PitchDegrees):CadViewRequest;
    /// <summary>Start (true) or stop (false) turning the view about the vertical by itself.</summary>
    public sealed record Turntable(bool Turning):CadViewRequest;
    /// <summary>Turn the picture about the line of sight; a positive angle turns it counter-clockwise.</summary>
    public sealed record Roll(double Degrees):CadViewRequest;
    /// <summary>Move the camera sideways and up by parts of the height of what it shows.</summary>
    public sealed record Pan(double Right,double Up):CadViewRequest;
    /// <summary>Start a move or a turn steered from the keyboard on what the view's gizmo stands on, if it stands on something.</summary>
    public sealed record StartKeyed(Cadoryx.Rendering.KeyedTransformKind Kind):CadViewRequest;
    /// <summary>Look straight at the plane through a point with a normal; the point comes to the view's centre.</summary>
    public sealed record Align(Cadoryx.Db.Vector3d Point,Cadoryx.Db.Vector3d Normal):CadViewRequest;
    /// <summary>Tell the camera of the view used last; that view sets <see cref="Camera"/>.</summary>
    public sealed record Capture:CadViewRequest {public Cadoryx.Rendering.CadCamera? Camera {get;set;}}
    /// <summary>Go to a camera told before.</summary>
    public sealed record Restore(Cadoryx.Rendering.CadCamera Camera):CadViewRequest;
    /// <summary>Arm (true) or end (false) the zoom window: the next left drag frames what it surrounds.</summary>
    public sealed record ZoomWindow(bool Armed):CadViewRequest;
    /// <summary>Parallel (false) or perspective (true) projection.</summary>
    public sealed record Projection(bool Perspective):CadViewRequest;
    /// <summary>Write the view to an image file; the view that did it sets <see cref="Done"/>.</summary>
    public sealed record SaveImage(string Path):CadViewRequest {public bool Done {get;set;}}
    /// <summary>Put the view on the clipboard; the view that did it sets <see cref="Done"/>.</summary>
    public sealed record CopyImage:CadViewRequest {public bool Done {get;set;}}
    /// <summary>
    /// Write the view, on white as paper is, to a one-page PDF (2026-12-05, FreeCAD's "Export PDF"). The view that did it sets
    /// <see cref="Done"/>; <see cref="Error"/> is why the file could not be written.
    /// </summary>
    public sealed record SavePdf(string Path,string Title):CadViewRequest {public bool Done {get;set;} public Exception? Error {get;set;}}
    /// <summary>
    /// Print the view, on white (FreeCAD's "Print"). The view that took it sets <see cref="Done"/>, and <see cref="Printer"/> to
    /// the printer the page went to; null when the user gave up in the printer dialog.
    /// </summary>
    public sealed record Print(string Title):CadViewRequest {public bool Done {get;set;} public string? Printer {get;set;} public Exception? Error {get;set;}}
    /// <summary>Arm the lasso or the circle for the next selection in every view, or (None) end it (2026-12-05).</summary>
    public sealed record SelectShape(Cadoryx.Rendering.CadSelectionShape Shape):CadViewRequest;
    /// <summary>
    /// Begin a walk through the model in the view used last, or end it: kept where it is, or given up and the view put back
    /// (2026-12-05). The view that began it sets <see cref="Done"/>.
    /// </summary>
    public sealed record Walk(bool Active,bool Keep):CadViewRequest {public bool Done {get;set;}}
}
