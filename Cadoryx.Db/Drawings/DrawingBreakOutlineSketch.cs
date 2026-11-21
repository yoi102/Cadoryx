using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>
/// A broken-out section outline clicked corner by corner on a drawn view of the page: each click (in page millimetres) becomes a
/// corner in the view's projection coordinates, and clicking within a few millimetres of the first corner (once there are three)
/// closes the outline. <see cref="Text"/> is the outline as the drawing window writes it ("x,y; x,y; ..."). Corners are kept in
/// projection coordinates and mapped through the view as it is drawn now, so a refreshed view keeps them in place.
/// </summary>
public sealed class DrawingBreakOutlineSketch(Guid viewId,double closeDistanceMm=2)
{
    private readonly List<Point2d> corners=[];
    public Guid ViewId {get;}=viewId;
    public IReadOnlyList<Point2d> Corners=>corners;
    public bool IsClosed {get;private set;}
    public string Text=>string.Join("; ",corners.Select(p=>FormattableString.Invariant($"{p.X:0.###},{p.Y:0.###}")));

    /// <summary>The sketch's view on a sheet, when the sheet has it drawn.</summary>
    public TechnicalDrawingView? ViewOn(TechnicalDrawingSheet sheet)=>
        sheet.Views.FirstOrDefault(v=>v.Id==ViewId) is {Strokes.IsDefaultOrEmpty:false} view?view:null;

    /// <summary>Adds the corner clicked at a page point of the shown sheet; true once the outline is closed. A repeated click, or a
    /// click on a sheet without the sketch's view, adds nothing.</summary>
    public bool Click(TechnicalDrawingSheet sheet,Point2d page)
    {
        if(IsClosed||ViewOn(sheet) is not {} view||DrawingPageLayout.PageToView(view,page) is not {} corner)return IsClosed;
        if(corners.Count>=3&&DrawingPageLayout.ViewToPage(view,corners[0]) is {} first&&
           double.Hypot(first.X-page.X,first.Y-page.Y)<=closeDistanceMm)
            return IsClosed=true;
        if(corners.Count>0&&double.Hypot(corners[^1].X-corner.X,corners[^1].Y-corner.Y)<1e-9)return false;
        if(corners.Count>=TechnicalDrawingView.MaximumBreakCorners)return false;
        corners.Add(corner);return false;
    }

    /// <summary>The outline drawn so far on the page of a sheet (closed back to the first corner once it is closed); empty when
    /// the sheet does not show the sketch's view.</summary>
    public IReadOnlyList<Point2d> PagePoints(TechnicalDrawingSheet sheet)
    {
        if(ViewOn(sheet) is not {} view)return[];
        var points=corners.Select(c=>DrawingPageLayout.ViewToPage(view,c)!.Value).ToList();
        if(IsClosed&&points.Count>0)points.Add(points[0]);
        return points;
    }
}
