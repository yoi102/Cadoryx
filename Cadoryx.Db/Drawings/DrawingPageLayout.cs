using System.Collections.Immutable;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

public sealed record DrawingPageLine(Point2d A,Point2d B,bool Hidden,double WidthMm,bool Centre=false)
{
    /// <summary>The dimension the line belongs to.</summary>
    public Guid? Dimension {get;init;}
    /// <summary>2026-12-09: the model item the line belongs to.</summary>
    public Guid? ModelItem {get;init;}
    /// <summary>2026-12-10: the sheet note the line belongs to, the leader of that note whose path it is part of, and whether it is a side of an open arrowhead.</summary>
    public Guid? Note {get;init;}
    public Guid? Leader {get;init;}
    public bool Arrow {get;init;}
    /// <summary>2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): a narrow phantom line (long dash, two short dashes), the
    /// outline of a formed feature on a flat-pattern view (<see cref="DrawingLineKind.FormOutline"/>).</summary>
    public bool Phantom {get;init;}
}
public sealed record DrawingPageLabel(Point2d Position,string Text,double SizeMm,uint Argb=0xFF202020,double? MaxWidthMm=null)
{
    public Guid? Dimension {get;init;}
    /// <summary>2026-12-09: the model item the text belongs to.</summary>
    public Guid? ModelItem {get;init;}
    /// <summary>2026-12-10: the sheet note the text belongs to.</summary>
    public Guid? Note {get;init;}
    /// <summary>2026-12-10: where <see cref="Position"/> is on the text's baseline: its start (left), middle or end.</summary>
    public DrawingTextAlignment Alignment {get;init;}
}
public sealed record DrawingPageLayout(double WidthMm,double HeightMm,
    ImmutableArray<DrawingPageLine> Lines,ImmutableArray<DrawingPageLabel> Labels)
{
    /// <summary>2026-12-10: filled shapes: the closed arrowheads and dots of sheet notes' leaders.</summary>
    public ImmutableArray<DrawingPageFill> Fills {get;init;}=[];
    public static DrawingPageLayout Create(TechnicalDrawingSheet sheet,int pageNumber,int pageCount)=>Create(sheet,pageNumber,pageCount,null);
    /// <summary>
    /// 2026-12-10: the page with the custom properties of <paramref name="document"/>: the parts list's property columns filled in
    /// and each <c>$PRP:"Name"</c> of a text resolved (see <see cref="DrawingPropertyText"/>), cut to its field.
    /// <paramref name="fileName"/> is the document's file name without extension, for a linked file name.
    /// </summary>
    public static DrawingPageLayout Create(DocumentSnapshot document,TechnicalDrawingSheet sheet,int pageNumber,int pageCount,string? fileName=null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var layout=Create(DrawingPropertyText.WithResolvedNotes(document,sheet,fileName),pageNumber,pageCount,(definition,name)=>CustomPropertyValues.Find(document,definition,name,fileName));
        if(!layout.Labels.Any(l=>DrawingPropertyText.HasLinks(l.Text)))return layout;
        return layout with{Labels=[..layout.Labels.Select(label=>DrawingPropertyText.HasLinks(label.Text)&&
            DrawingPropertyText.Resolve(document,sheet,label.Text,fileName) is var text&&text!=label.Text?
            label with{Text=label.MaxWidthMm is {} width?DrawingTextFit.Clip(text,width):text}:label)]};
    }
    private static DrawingPageLayout Create(TechnicalDrawingSheet sheet,int pageNumber,int pageCount,Func<DefinitionId,string,string?>? property)
    {
        var lines=ImmutableArray.CreateBuilder<DrawingPageLine>();
        var labels=ImmutableArray.CreateBuilder<DrawingPageLabel>();
        var maps=new Dictionary<Guid,DrawingViewMap>();
        string stale=DrawingCaptions.StaleTag(sheet);
        void Add(double x1,double y1,double x2,double y2,double width=.18)=>
            lines.Add(new(new(x1,y1),new(x2,y2),false,width));
        if(sheet.Template is {} template)DrawingManufacturingLayout.Add(sheet,template,pageNumber,pageCount,lines,labels);
        else
        {
        Add(8,8,sheet.WidthMm-8,8,.35);Add(sheet.WidthMm-8,8,sheet.WidthMm-8,sheet.HeightMm-8,.35);
        Add(sheet.WidthMm-8,sheet.HeightMm-8,8,sheet.HeightMm-8,.35);Add(8,sheet.HeightMm-8,8,8,.35);
        double titleTop=sheet.HeightMm-29,titleLeft=Math.Max(10,sheet.WidthMm-105);
        Add(titleLeft,titleTop,sheet.WidthMm-8,titleTop);Add(titleLeft,titleTop,titleLeft,sheet.HeightMm-8);
        Add(titleLeft,sheet.HeightMm-17,sheet.WidthMm-8,sheet.HeightMm-17);
        labels.Add(new(new(titleLeft+3,titleTop+6),sheet.Title,3.3));
        labels.Add(new(new(titleLeft+3,sheet.HeightMm-12),
            $"{sheet.Name}  ·  {pageNumber}/{pageCount}  ·  {sheet.Unit}",2.5));
        labels.Add(new(new(titleLeft+3,titleTop+11),
            $"{sheet.Standard} · {(sheet.Standard==DrawingStandard.ASME?"third-angle":"first-angle")}",2.2));
        if(!string.IsNullOrWhiteSpace(sheet.Author))labels.Add(new(new(10,sheet.HeightMm-11),sheet.Author,2.4));
        }
        foreach(var view in sheet.Views)
        {
            if(DrawingViewMap.Create(view) is not {} map)continue;
            maps[view.Id]=map;Point2d Map(Point2d point)=>map.ToPage(point);
            var origin=view.DetailCenter??default;
            void Stroke(Point2d a,Point2d b,DrawingStroke stroke)
            {
                if(ClipDetail(view,a,b) is not {} segment)return;
                foreach(var (p,q) in map.Keep(segment.A,segment.B))lines.Add(new(Map(p),Map(q),stroke.Hidden||stroke.Kind==DrawingLineKind.BendDown,StrokeWidth(stroke),stroke.Kind==DrawingLineKind.BendUp)
                    {Phantom=stroke.Kind==DrawingLineKind.FormOutline&&!stroke.Hidden});
            }
            foreach(var stroke in view.Strokes)
            {
                var previous=stroke.Points[0];
                for(int i=1;i<stroke.Points.Length;i++)
                {
                    var next=stroke.Points[i];
                    Stroke(previous,next,stroke);
                    previous=next;
                }
                if(stroke.Closed)Stroke(previous,stroke.Points[0],stroke);
            }
            foreach(var line in map.BreakLines())
                for(int i=1;i<line.Length;i++)lines.Add(new(line[i-1],line[i],false,.13));
            if(view.Kind==DrawingViewKind.Detail)
            {
                const int circleSegments=64;
                for(int i=0;i<circleSegments;i++)
                {
                    double a=i*Math.Tau/circleSegments,b=(i+1)*Math.Tau/circleSegments;
                    var radius=view.DetailRadius;
                    lines.Add(new(Map(new(origin.X+radius*Math.Cos(a),origin.Y+radius*Math.Sin(a))),
                        Map(new(origin.X+radius*Math.Cos(b),origin.Y+radius*Math.Sin(b))),false,.13));
                }
            }
            labels.Add(new(new(view.CenterMm.X,Math.Max(10,view.CenterMm.Y+map.HeightMm/2+4)),
                $"{view.Name}  {DrawingScale.Format(view.Scale)}"+(view.StaleReason is null?"":"  "+stale),2.6));
        }
        AddSectionLines(sheet,maps,lines,labels);
        var fills=ImmutableArray.CreateBuilder<DrawingPageFill>();
        foreach(var dimension in sheet.Dimensions)
        {
            int firstLine=lines.Count,firstLabel=labels.Count;
            var view=sheet.Views.First(v=>v.Id==dimension.ViewId);
            maps.TryGetValue(view.Id,out var viewMap);
            if(viewMap is not null&&!DrawingLinearDimensions.IsDirectional(dimension.Kind))
            {
                var projection=view.Kind==DrawingViewKind.Detail?sheet.Views.Single(v=>v.Id==view.ParentView):view;
                // A picked face where the view draws it: its model point and axis.
                (Vector3d Point,Vector3d Axis)? Placed(AssemblyDatumReference datum)
                {
                    var source=view.Sources.FirstOrDefault(s=>s.Path.Equals(datum.Path)&&s.Body==datum.BodyId);
                    if(source is null)return null;
                    var shown=DrawingSectionPaths.Shown(projection,datum,source.WorldTransform);
                    return(shown.Apply(datum.LocalPoint),shown.Rotation.Rotate(datum.LocalAxis));
                }
                Point2d? AnchorPoint(AssemblyDatumReference datum)
                {
                    if(Placed(datum) is not {} placed)return null;
                    var point=ProjectDatum(projection,placed.Point);
                    if(dimension.Kind is DrawingMeasureKind.ArcLength or DrawingMeasureKind.Radius or DrawingMeasureKind.Diameter&&datum.RadiusMm>1e-9)
                    {
                        var text=viewMap.ToView(dimension.TextPositionMm);double reach=double.Hypot(text.X-point.X,text.Y-point.Y);
                        if(reach>1e-9)point=new(point.X+(text.X-point.X)/reach*datum.RadiusMm,point.Y+(text.Y-point.Y)/reach*datum.RadiusMm);
                    }
                    return viewMap.ToPage(point);
                }
                void Arrow(Point2d tip,Point2d dir)
                {
                    var n=new Point2d(-dir.Y,dir.X);
                    fills.Add(new([tip,new(tip.X+dir.X*2.8+n.X*.7,tip.Y+dir.Y*2.8+n.Y*.7),new(tip.X+dir.X*2.8-n.X*.7,tip.Y+dir.Y*2.8-n.Y*.7)]));
                }
                var firstPt=AnchorPoint(dimension.First);
                var secondPt=dimension.Second is {} other?AnchorPoint(other):null;
                if(dimension.Kind==DrawingMeasureKind.Length&&firstPt is {} a&&secondPt is {} b)
                {
                    // 2026-12-14: the dimension line runs the way the length is measured, with the extension lines square to it: square
                    // to two parallel faces (horizontal between faces seen edge-on as vertical lines), as the value is; only a length
                    // measured point to point runs along the line joining its two points (it was always drawn so, slanted between faces
                    // picked at different heights).
                    var u=MeasuredDirection(dimension,Placed,projection)??
                        (double.Hypot(b.X-a.X,b.Y-a.Y) is var spread&&spread>1e-6?new Point2d((b.X-a.X)/spread,(b.Y-a.Y)/spread):new Point2d(1,0));
                    double span=(b.X-a.X)*u.X+(b.Y-a.Y)*u.Y;
                    if(span<0){u=new(-u.X,-u.Y);span=-span;}
                    if(span>1e-6)
                    {
                        var n=new Point2d(-u.Y,u.X);var at=dimension.TextPositionMm;
                        // Each extension line reaches from its point to the dimension line through the text.
                        double offA=(at.X-a.X)*n.X+(at.Y-a.Y)*n.Y,offB=(at.X-b.X)*n.X+(at.Y-b.Y)*n.Y;
                        var p1=new Point2d(a.X+n.X*offA,a.Y+n.Y*offA);
                        var p2=new Point2d(b.X+n.X*offB,b.Y+n.Y*offB);
                        void Extension(Point2d from,Point2d to,double off)
                        {
                            if(Math.Abs(off)<=1e-6)return;double sign=Math.Sign(off);
                            lines.Add(new(new(from.X+n.X*sign,from.Y+n.Y*sign),new(to.X+n.X*1.5*sign,to.Y+n.Y*1.5*sign),false,.13));
                        }
                        Extension(a,p1,offA);Extension(b,p2,offB);
                        double tLabel=(at.X-p1.X)*u.X+(at.Y-p1.Y)*u.Y;
                        bool inside=span>=8;
                        double tMin=Math.Min(0,Math.Min(tLabel,inside?0:-5));
                        double tMax=Math.Max(span,Math.Max(tLabel,inside?span:span+5));
                        lines.Add(new(new(p1.X+u.X*tMin,p1.Y+u.Y*tMin),new(p1.X+u.X*tMax,p1.Y+u.Y*tMax),false,.13));
                        double arrowSign=inside?1:-1;
                        Arrow(p1,new(u.X*arrowSign,u.Y*arrowSign));
                        Arrow(p2,new(-u.X*arrowSign,-u.Y*arrowSign));
                    }
                    else
                    {
                        lines.Add(new(a,dimension.TextPositionMm,false,.13));
                        lines.Add(new(b,dimension.TextPositionMm,false,.13));
                    }
                }
                else
                {
                    void Leader(Point2d? pt)
                    {
                        if(pt is not {} p)return;
                        lines.Add(new(p,dimension.TextPositionMm,false,.13));
                        double d=double.Hypot(dimension.TextPositionMm.X-p.X,dimension.TextPositionMm.Y-p.Y);
                        if(d>2.5)Arrow(p,new((dimension.TextPositionMm.X-p.X)/d,(dimension.TextPositionMm.Y-p.Y)/d));
                    }
                    Leader(firstPt);Leader(secondPt);
                }
            }
            var value=dimension.Kind==DrawingMeasureKind.Angle?"°":sheet.Unit switch
            {LengthUnit.Centimeter=>" cm",LengthUnit.Meter=>" m",LengthUnit.Inch=>" in",_=>" mm"};
            var amount=dimension.Kind==DrawingMeasureKind.Angle?dimension.Value:sheet.Unit switch
            {LengthUnit.Centimeter=>dimension.Value/10,LengthUnit.Meter=>dimension.Value/1000,
             LengthUnit.Inch=>dimension.Value/25.4,_=>dimension.Value};
            // 2026-12-09: an arc length is written after the arc symbol of ISO 129-1.
            var prefix=dimension.Kind switch{DrawingMeasureKind.Radius=>"R",DrawingMeasureKind.Diameter=>"⌀",DrawingMeasureKind.ArcLength=>"⌒",_=>""};
            var conversion=dimension.Kind==DrawingMeasureKind.Angle?1:sheet.Unit switch
            {LengthUnit.Centimeter=>.1,LengthUnit.Meter=>.001,LengthUnit.Inch=>1/25.4,_=>1};
            var tolerance=dimension.Fit is {} fit&&dimension.Value>0&&dimension.StaleReason is null?IsoFits.Text(fit,dimension.Value,conversion):dimension.UpperTolerance==0&&dimension.LowerTolerance==0?"":
                $" +{dimension.UpperTolerance*conversion:0.###}/-{dimension.LowerTolerance*conversion:0.###}";
            var number=prefix+amount.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+tolerance;
            string text=dimension.Hole is {} hole?DrawingCallouts.Hole(sheet,hole,number)+" ("+value.Trim()+")":
                // A chamfer: both legs (along the face the angle is measured from first), then the angle.
                dimension.Chamfer&&DrawingCallouts.ChamferLegs(sheet,view,dimension) is {} legs?
                    (legs.AlongFirst*conversion).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+" x "+
                    (legs.AlongOther*conversion).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+(sheet.Unit switch
                    {LengthUnit.Centimeter=>" cm",LengthUnit.Meter=>" m",LengthUnit.Inch=>" in",_=>" mm"})+", "+number+value:
                number+value;
            text+=dimension.StaleReason is null?"":" "+stale;
            if(viewMap is not null&&DrawingLinearDimensions.IsDirectional(dimension.Kind))
                DrawingLinearDimensions.Add(sheet,dimension,view,viewMap,DrawingLinearDimensions.IsOrdinate(dimension.Kind)?number+(dimension.StaleReason is null?"":" "+stale):text,
                    // The zero of a set of ordinates is drawn once.
                    dimension.Id==sheet.Dimensions.First(d=>d.ViewId==dimension.ViewId&&d.Kind==dimension.Kind&&d.First==dimension.First).Id,lines,labels);
            else labels.Add(new(dimension.TextPositionMm,text,3,dimension.Argb));
            for(int i=firstLine;i<lines.Count;i++)lines[i]=lines[i] with{Dimension=dimension.Id};
            for(int i=firstLabel;i<labels.Count;i++)labels[i]=labels[i] with{Dimension=dimension.Id};
        }
        DrawingModelItemLayout.Add(sheet,maps,lines,labels);
        DrawingAnnotationLayout.Add(sheet,maps,lines,labels,property);
        DrawingHoleTableLayout.Add(sheet,maps,lines,labels);
        DrawingFlatPatternLayout.Add(sheet,maps,lines,labels);
        DrawingSheetNoteLayout.Add(sheet,lines,labels,fills);
        return new(sheet.WidthMm,sheet.HeightMm,lines.ToImmutable(),labels.ToImmutable()){Fills=fills.ToImmutable()};
    }
    /// <summary>
    /// 2026-12-14: the page direction a length between two picked faces is measured along (<see cref="DrawingLinearDimensions.LengthDirection"/>),
    /// or null when it runs point to point or straight out of the page.
    /// </summary>
    private static Point2d? MeasuredDirection(TechnicalDrawingDimension dimension,Func<AssemblyDatumReference,(Vector3d Point,Vector3d Axis)?> placed,
        TechnicalDrawingView projection)
    {
        if(dimension.Second is not {} other||placed(dimension.First) is not {} first||placed(other) is not {} second||
           DrawingLinearDimensions.LengthDirection(dimension.First.Geometry,first.Point,first.Axis,other.Geometry,second.Point,second.Axis) is not {} direction)
            return null;
        var p=ProjectDatum(projection,first.Point);var q=ProjectDatum(projection,first.Point+direction);
        // The page runs down where the projection runs up.
        double dx=q.X-p.X,dy=p.Y-q.Y,length=double.Hypot(dx,dy);
        return length>1e-6?new Point2d(dx/length,dy/length):null;
    }
    private static (Point2d A,Point2d B)? ClipDetail(TechnicalDrawingView view,Point2d a,Point2d b)
    {
        if(view.Kind!=DrawingViewKind.Detail)return(a,b);
        var c=view.DetailCenter!.Value;double radius=view.DetailRadius;
        double dx=b.X-a.X,dy=b.Y-a.Y,x=a.X-c.X,y=a.Y-c.Y;
        double aa=dx*dx+dy*dy;if(aa<=1e-24)return null;
        double bb=2*(x*dx+y*dy),cc=x*x+y*y-radius*radius;
        double discriminant=bb*bb-4*aa*cc;
        var insideA=cc<=0;var insideB=(b.X-c.X)*(b.X-c.X)+(b.Y-c.Y)*(b.Y-c.Y)<=radius*radius;
        if(discriminant<0)return insideA&&insideB?(a,b):null;
        var root=Math.Sqrt(discriminant);
        double begin=Math.Max(0,(-bb-root)/(2*aa)),end=Math.Min(1,(-bb+root)/(2*aa));
        if(end<=begin)return null;
        return(new(a.X+begin*dx,a.Y+begin*dy),new(a.X+end*dx,a.Y+end*dy));
    }
    private static double StrokeWidth(DrawingStroke stroke)=>stroke.Hidden?.13:stroke.Kind switch
    {
        DrawingLineKind.Outline=>.32,
        DrawingLineKind.Sharp=>.23,
        DrawingLineKind.Smooth=>.16,
        DrawingLineKind.Sewn=>.13,
        DrawingLineKind.SectionHatch=>.13,
        DrawingLineKind.FormOutline=>.13,
        _=>.1
    };

    /// <summary>A point on the page (mm) in the projection coordinates of a drawn view, as its strokes are placed; null when the
    /// view has nothing drawn.</summary>
    public static Point2d? PageToView(TechnicalDrawingView view,Point2d page)
    {
        return DrawingViewMap.Create(view)?.ToView(page);
    }
    /// <summary>A projection point of a drawn view on the page (mm); null when the view has nothing drawn.</summary>
    public static Point2d? ViewToPage(TechnicalDrawingView view,Point2d point)
    {
        return DrawingViewMap.Create(view)?.ToPage(point);
    }

    public static Point2d ProjectDatum(TechnicalDrawingView view,Vector3d point)=>DrawingProjectionAxes.Of(view).Project(point);

    /// <summary>
    /// 2026-12-09: the cutting line of each section view on the view it was cut from, as drawings show it: a thin chain line with
    /// thick ends, arrows pointing the way the section is seen and the section's letter at each end. A plane that does not cut
    /// the parent edge-on has no line there and none is drawn.
    /// </summary>
    private static void AddSectionLines(TechnicalDrawingSheet sheet,Dictionary<Guid,DrawingViewMap> maps,
        ImmutableArray<DrawingPageLine>.Builder lines,ImmutableArray<DrawingPageLabel>.Builder labels)
    {
        foreach(var section in sheet.Views.Where(v=>v.Kind==DrawingViewKind.Section&&v.ParentView is not null))
        {
            var parent=sheet.Views.FirstOrDefault(v=>v.Id==section.ParentView);
            if(parent is null||parent.Kind==DrawingViewKind.Detail||!maps.TryGetValue(parent.Id,out var map))continue;
            // 2026-12-10: a stepped or aligned cutting line.
            if(section.SectionPath is not null){DrawingSectionPaths.AddCuttingLine(parent,section,map,lines,labels);continue;}
            if(DrawingSectionLines.Line(parent,section) is not {} line)continue;
            var a=map.ToPage(line.Start);var b=map.ToPage(line.End);
            double dx=b.X-a.X,dy=b.Y-a.Y,length=double.Hypot(dx,dy);if(length<1e-6)continue;
            dx/=length;dy/=length;
            // The page runs down where the projection runs up.
            var sight=new Point2d(line.Sight.X,-line.Sight.Y);
            lines.Add(new(a,b,false,.18,true));
            string letter=DrawingSectionLines.Letter(section.Name);
            foreach(var (end,inward) in new[]{(a,1.0),(b,-1.0)})
            {
                lines.Add(new(end,new(end.X+dx*inward*5,end.Y+dy*inward*5),false,.5));
                var tip=new Point2d(end.X+sight.X*7,end.Y+sight.Y*7);lines.Add(new(end,tip,false,.25));
                foreach(var turn in new[]{.42,-.42})
                {
                    double c=Math.Cos(turn),s=Math.Sin(turn);var back=new Point2d(-sight.X,-sight.Y);
                    lines.Add(new(tip,new(tip.X+(back.X*c-back.Y*s)*2.5,tip.Y+(back.X*s+back.Y*c)*2.5),false,.25));
                }
                labels.Add(new(new(tip.X+sight.X*2-1.5,tip.Y+sight.Y*2+1.5),letter,3.5));
            }
        }
    }
}
