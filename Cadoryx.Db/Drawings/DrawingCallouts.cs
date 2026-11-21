using System.Globalization;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>The text of hole callouts and chamfer dimensions on a drawing page.</summary>
internal static class DrawingCallouts
{
    /// <summary>
    /// A hole callout from the hole proved on the current solid, in the sheet's caption language: the thread (when there is one),
    /// the diameter with THRU or its depth, then the counterbore or countersink, e.g. "⌀6.6 THRU, CBORE ⌀11 DEPTH 6.8".
    /// <paramref name="diameter"/> is the diameter as the dimension writes it (with any tolerance).
    /// </summary>
    internal static string Hole(TechnicalDrawingSheet sheet,DrawingHoleEvidence hole,string diameter)
    {
        string Caption(string en,string zh,string ja)=>sheet.Template?.Language switch
        {DrawingCaptionLanguage.Chinese=>zh,DrawingCaptionLanguage.Japanese=>ja,_=>en};
        double unit=sheet.Unit switch{LengthUnit.Centimeter=>.1,LengthUnit.Meter=>.001,LengthUnit.Inch=>1/25.4,_=>1};
        string Number(double value)=>(value*unit).ToString("0.###",CultureInfo.InvariantCulture);
        string Depth(bool through,double depth)=>through?" "+Caption("THRU","通孔","貫通"):" "+Caption("DEPTH","深","深さ")+" "+Number(depth);
        var parts=new List<string>();
        if(hole.Thread is {} thread)parts.Add(thread.Designation+Depth(thread.Through,thread.DepthMm));
        parts.Add(diameter+Depth(hole.Through,hole.DepthMm));
        if(hole.Head==HoleHead.Counterbore)
            parts.Add(Caption("CBORE","沉孔","座ぐり")+" ⌀"+Number(hole.HeadDiameterMm)+" "+Caption("DEPTH","深","深さ")+" "+Number(hole.HeadDepthMm));
        else if(hole.Head==HoleHead.Countersink)
            parts.Add(Caption("CSK","沉头","皿")+" ⌀"+Number(hole.HeadDiameterMm)+" x "+(hole.HeadAngle*180/Math.PI).ToString("0.###",CultureInfo.InvariantCulture)+"°");
        return string.Join(", ",parts);
    }

    /// <summary>
    /// The length of a chamfer along its neighbouring face (the first datum of the angle dimension), measured on the view as drawn:
    /// the chamfer face is seen edge-on as a line, and the drawn edge along that line through the face gives its width. Null when
    /// the faces are not seen edge-on or no drawn edge lies along the chamfer.
    /// </summary>
    internal static double? ChamferLength(TechnicalDrawingSheet sheet,TechnicalDrawingView view,TechnicalDrawingDimension dimension)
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
           EdgeOn(neighbourSource.WorldTransform.Rotation.Rotate(neighbour.LocalAxis)) is not {} neighbourAlong)return null;
        var through=DrawingPageLayout.ProjectDatum(view,chamferSource.WorldTransform.Apply(chamfer.LocalPoint));
        var all=view.Strokes.SelectMany(s=>s.Points).ToArray();
        double size=Math.Max(all.Max(p=>p.X)-all.Min(p=>p.X),all.Max(p=>p.Y)-all.Min(p=>p.Y));
        double tolerance=1e-5*Math.Max(1,size);
        double Off(Point2d p)=>Math.Abs((p.X-through.X)*along.Y-(p.Y-through.Y)*along.X);
        double At(Point2d p)=>(p.X-through.X)*along.X+(p.Y-through.Y)*along.Y;
        var spans=new List<(double From,double To)>();
        foreach(var stroke in view.Strokes)
        {
            int count=stroke.Points.Length;
            for(int i=0;i+1<count||stroke.Closed&&i<count&&count>2;i++)
            {
                var a=stroke.Points[i];var b=stroke.Points[(i+1)%count];
                if(Off(a)>tolerance||Off(b)>tolerance)continue;
                spans.Add((Math.Min(At(a),At(b)),Math.Max(At(a),At(b))));
            }
        }
        // Joined drawn segments along the line; the one through the face's own point is the chamfer.
        double from=0,to=0;bool found=false;
        foreach(var (start,end) in spans.OrderBy(s=>s.From))
        {
            if(found&&start<=to+tolerance){to=Math.Max(to,end);continue;}
            if(found&&from-tolerance<=0&&0<=to+tolerance)break;
            (from,to,found)=(start,end,true);
        }
        if(!found||from-tolerance>0||0>to+tolerance)return null;
        double leg=(to-from)*Math.Abs(along.X*neighbourAlong.X+along.Y*neighbourAlong.Y);
        return leg>tolerance?leg:null;
    }
}
