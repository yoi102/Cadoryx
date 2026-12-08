using System.Globalization;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>2026-12-09: whether a chamfer dimension can give its legs, so one placed by hand is refused rather than drawn as a bare angle.</summary>
public static class DrawingChamfers
{
    /// <summary>True when <paramref name="dimension"/> (the face beside the chamfer, then the chamfer) shows both legs on <paramref name="view"/>.</summary>
    public static bool ShowsLegs(TechnicalDrawingSheet sheet,TechnicalDrawingView view,TechnicalDrawingDimension dimension)=>
        dimension.Kind==DrawingMeasureKind.Angle&&DrawingCallouts.ChamferLegs(sheet,view,dimension) is not null;
}

/// <summary>The text of hole callouts and chamfer dimensions on a drawing page.</summary>
internal static class DrawingCallouts
{
    /// <summary>
    /// A hole callout from the hole proved on the current solid, in the sheet's caption language: the thread (when there is one),
    /// the diameter with THRU or its depth, then the counterbore or countersink, in the ISO 129-1 (and ASME Y14.5) symbols: ⌴ counterbore,
    /// ⌵ countersink, ↧ depth, e.g. "⌀6.6 THRU, ⌴ ⌀11 ↧6.8". A through hole has no symbol, so THRU is written in the caption language.
    /// <paramref name="diameter"/> is the diameter as the dimension writes it (with any tolerance).
    /// </summary>
    internal static string Hole(TechnicalDrawingSheet sheet,DrawingHoleEvidence hole,string diameter)
    {
        string Caption(string en,string zh,string ja)=>sheet.Template?.Language switch
        {DrawingCaptionLanguage.Chinese=>zh,DrawingCaptionLanguage.Japanese=>ja,_=>en};
        double unit=sheet.Unit switch{LengthUnit.Centimeter=>.1,LengthUnit.Meter=>.001,LengthUnit.Inch=>1/25.4,_=>1};
        string Number(double value)=>(value*unit).ToString("0.###",CultureInfo.InvariantCulture);
        string Depth(bool through,double depth)=>through?" "+Caption("THRU","通孔","貫通"):" ↧"+Number(depth);
        var parts=new List<string>();
        if(hole.Thread is {} thread)parts.Add(thread.Designation+Depth(thread.Through,thread.DepthMm));
        parts.Add(diameter+Depth(hole.Through,hole.DepthMm));
        if(hole.Head==HoleHead.Counterbore)
            parts.Add("⌴ ⌀"+Number(hole.HeadDiameterMm)+" ↧"+Number(hole.HeadDepthMm));
        else if(hole.Head==HoleHead.Countersink)
            parts.Add("⌵ ⌀"+Number(hole.HeadDiameterMm)+" x "+(hole.HeadAngle*180/Math.PI).ToString("0.###",CultureInfo.InvariantCulture)+"°");
        return string.Join(", ",parts);
    }

    /// <summary>
    /// The two legs of a chamfer, measured on the view as drawn: the chamfer face is seen edge-on as a line, and the drawn edge
    /// along that line through the face is its width. That width is split along the two faces it joins: the neighbouring face of
    /// the angle dimension (its first datum) and the face drawn on from the chamfer's other end (square to the first when nothing
    /// is drawn there). Null when the faces are not seen edge-on, no drawn edge lies along the chamfer, or (2026-12-09) the first
    /// face does not meet it.
    /// </summary>
    internal static (double AlongFirst,double AlongOther)? ChamferLegs(TechnicalDrawingSheet sheet,TechnicalDrawingView view,TechnicalDrawingDimension dimension)
    {
        if(dimension.Second is not {} chamfer||view.Kind==DrawingViewKind.Detail||view.Strokes.IsDefaultOrEmpty)return null;
        var neighbour=dimension.First;
        var chamferSource=view.Sources.FirstOrDefault(s=>s.Path.Equals(chamfer.Path)&&s.Body==chamfer.BodyId);
        var neighbourSource=view.Sources.FirstOrDefault(s=>s.Path.Equals(neighbour.Path)&&s.Body==neighbour.BodyId);
        if(chamferSource is null||neighbourSource is null)return null;
        // A face seen edge-on has its normal square to the view direction, so the normal keeps its full length on the page.
        Point2d? EdgeOn(Vector3d normal)
        {
            var p=DrawingPageLayout.ProjectDatum(view,normal);double length=double.Hypot(p.X,p.Y);
            return Math.Abs(length-1)>1e-6?null:new Point2d(-p.Y/length,p.X/length);
        }
        if(EdgeOn(chamferSource.WorldTransform.Rotation.Rotate(chamfer.LocalAxis)) is not {} along||
           EdgeOn(neighbourSource.WorldTransform.Rotation.Rotate(neighbour.LocalAxis)) is not {} first)return null;
        var through=DrawingPageLayout.ProjectDatum(view,chamferSource.WorldTransform.Apply(chamfer.LocalPoint));
        var firstPoint=DrawingPageLayout.ProjectDatum(view,neighbourSource.WorldTransform.Apply(neighbour.LocalPoint));
        var all=view.Strokes.SelectMany(s=>s.Points).ToArray();
        double size=Math.Max(all.Max(p=>p.X)-all.Min(p=>p.X),all.Max(p=>p.Y)-all.Min(p=>p.Y));
        double tolerance=1e-5*Math.Max(1,size);
        double Off(Point2d p)=>Math.Abs((p.X-through.X)*along.Y-(p.Y-through.Y)*along.X);
        double At(Point2d p)=>(p.X-through.X)*along.X+(p.Y-through.Y)*along.Y;
        var segments=new List<(Point2d A,Point2d B)>();
        foreach(var stroke in view.Strokes)
        {
            int count=stroke.Points.Length;
            for(int i=0;i+1<count||stroke.Closed&&i<count&&count>2;i++)segments.Add((stroke.Points[i],stroke.Points[(i+1)%count]));
        }
        var spans=segments.Where(s=>Off(s.A)<=tolerance&&Off(s.B)<=tolerance)
            .Select(s=>(From:Math.Min(At(s.A),At(s.B)),To:Math.Max(At(s.A),At(s.B))));
        // Joined drawn segments along the line; the one through the face's own point is the chamfer.
        double from=0,to=0;bool found=false;
        foreach(var (start,end) in spans.OrderBy(s=>s.From))
        {
            if(found&&start<=to+tolerance){to=Math.Max(to,end);continue;}
            if(found&&from-tolerance<=0&&0<=to+tolerance)break;
            (from,to,found)=(start,end,true);
        }
        if(!found||from-tolerance>0||0>to+tolerance||to-from<=tolerance)return null;
        Point2d End(double at)=>new(through.X+along.X*at,through.Y+along.Y*at);
        // The end on the first face's line is shared with it; the other end turns onto the other face.
        double OffFirst(Point2d p)=>Math.Abs((p.X-firstPoint.X)*first.Y-(p.Y-firstPoint.Y)*first.X);
        var (shared,far)=OffFirst(End(from))<=OffFirst(End(to))?(End(from),End(to)):(End(to),End(from));
        // 2026-12-09: the first face must meet the chamfer; a face picked elsewhere gives no legs.
        if(OffFirst(shared)>tolerance)return null;
        var width=new Point2d(far.X-shared.X,far.Y-shared.Y);
        Point2d other=new(-first.Y,first.X);
        foreach(var (a,b) in segments)
        {
            Point2d? next=double.Hypot(a.X-far.X,a.Y-far.Y)<=tolerance?b:double.Hypot(b.X-far.X,b.Y-far.Y)<=tolerance?a:null;
            if(next is not {} n)continue;
            double length=double.Hypot(n.X-far.X,n.Y-far.Y);if(length<=tolerance)continue;
            var direction=new Point2d((n.X-far.X)/length,(n.Y-far.Y)/length);
            if(Math.Abs(direction.X*along.Y-direction.Y*along.X)<1e-6)continue; // The chamfer line itself.
            if(Math.Abs(direction.X*first.Y-direction.Y*first.X)<1e-6)continue; // Parallel to the first face: no corner.
            other=direction;break;
        }
        // width = a·first + b·other.
        double determinant=first.X*other.Y-first.Y*other.X;
        if(Math.Abs(determinant)<1e-9)return null;
        double legA=(width.X*other.Y-width.Y*other.X)/determinant,legB=(first.X*width.Y-first.Y*width.X)/determinant;
        return(Math.Abs(legA),Math.Abs(legB));
    }
}
