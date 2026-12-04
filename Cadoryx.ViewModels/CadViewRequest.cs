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
    /// <summary>Arm (true) or end (false) the zoom window: the next left drag frames what it surrounds.</summary>
    public sealed record ZoomWindow(bool Armed):CadViewRequest;
    /// <summary>Parallel (false) or perspective (true) projection.</summary>
    public sealed record Projection(bool Perspective):CadViewRequest;
    /// <summary>Write the view to an image file; the view that did it sets <see cref="Done"/>.</summary>
    public sealed record SaveImage(string Path):CadViewRequest {public bool Done {get;set;}}
    /// <summary>Put the view on the clipboard; the view that did it sets <see cref="Done"/>.</summary>
    public sealed record CopyImage:CadViewRequest {public bool Done {get;set;}}
}
