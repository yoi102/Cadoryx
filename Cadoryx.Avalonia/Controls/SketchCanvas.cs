using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// DIP-based XY authoring view; owns drawing and pointer gestures, never document state (Cadoryx.wpf/Controls/SketchCanvas.cs). It draws
/// itself in <see cref="Render"/> and takes the pointer's presses, moves, releases and wheel; the gestures, snaps, hit tests and colours are
/// the WPF canvas's. <see cref="Press"/>, <see cref="MoveTo"/> and <see cref="ReleaseAsync"/> are the gestures without an input device.
/// </summary>
public sealed class SketchCanvas : Control
{
    private static readonly IImmutableSolidColorBrush Back=new ImmutableSolidColorBrush(Color.FromRgb(31,40,54));
    private static readonly IImmutableSolidColorBrush GridBrush=new ImmutableSolidColorBrush(Color.FromRgb(46,58,74));
    private SketchEditorViewModel? editor;
    private double scale=8;
    private Vector offset=new(90,350);
    // The clicks of a gesture are kept in sketch millimetres, so that zooming or panning in between keeps them where they were clicked.
    private Point2d? pending;
    private SketchEntityId? pendingId;
    private readonly List<SketchEntityId> dimensionPicks=[];
    private readonly List<(Point2d Position,SketchEntityId? Id)> shapeClicks=[];
    private Point2d? arcMiddle;
    private SketchEntityId? arcMiddleId;
    private readonly List<Point2d> splinePoints=[];
    private SketchEntityId? splineStartId;
    private SketchEntityId? dragging;
    private Point2d? draggedPosition;
    // While a point is dragged, the sketch solved with it at the latest position: the rest follows as it will on release.
    private CadSketch? dragSolution;
    private CancellationTokenSource? dragSolve;
    private bool dragSolving,dragQueued;
    private SketchEntityId? resizingCircle;
    private double? resizedRadius;
    private Point pointer;
    private Point panStart;
    private bool panning;
    private bool initialized;
    private CadSketch? mixedCacheSketch;
    private HashSet<SketchEntityId> mixedCacheIds=[];
    // The pointer of the gesture in progress; WPF's CaptureMouse takes the mouse without an event, Avalonia captures a pointer.
    private IPointer? gesturePointer;
    // The values typed while drawing (2026-12-08); null until the first character, dropped at every click and cancel.
    private SketchTypedInput? typed;

    public SketchCanvas()
    {
        Focusable=true;ClipToBounds=true;
    }
    protected override void OnLoaded(RoutedEventArgs e){base.OnLoaded(e);Attach();}
    protected override void OnUnloaded(RoutedEventArgs e){base.OnUnloaded(e);Detach();}
    protected override void OnDataContextChanged(EventArgs e){base.OnDataContextChanged(e);Detach();if(IsLoaded)Attach();}
    private void Attach()
    {
        if(editor is not null||DataContext is not SketchEditorViewModel vm)return;
        editor=vm;vm.DrawingChanged+=OnChanged;vm.PropertyChanged+=OnPropertyChanged;
        if(!initialized){initialized=true;Fit();}InvalidateVisual();
    }
    private void Detach(){if(editor is not null){editor.DrawingChanged-=OnChanged;editor.PropertyChanged-=OnPropertyChanged;}editor=null;mixedCacheSketch=null;mixedCacheIds.Clear();CancelGesture();}
    private void OnChanged(object? sender,EventArgs e)=>InvalidateVisual();

    /// <summary>The clicks of the gesture in progress that takes typed values (a line, circle or rectangle after its first click, a shape tool's clicks); null when none is.</summary>
    private IReadOnlyList<Point2d>? GestureClicks()
    {
        if(editor is null)return null;
        if(editor.Tool is "Line" or "Circle" or "Rectangle")return pending is {} first?[first]:null;
        return shapeClicks.Count>0&&SketchEditorViewModel.ClicksFor(editor.Tool)>0?shapeClicks.Select(c=>c.Position).ToArray():null;
    }
    /// <summary>The typed input of the gesture in progress, made on demand; null while the gesture takes no typed values.</summary>
    private SketchTypedInput? TypedInput(bool create)
    {
        if(editor is null||GestureClicks() is not {} clicks)return null;
        if(typed is {} current&&current.Tool==editor.Tool&&SketchTypedInput.FieldsFor(editor.Tool,clicks.Count).SequenceEqual(current.Fields))return current;
        return typed=create?SketchTypedInput.For(editor.Tool,clicks.Count):null;
    }
    /// <summary>Where the gesture's next point is: as typed, or the pointer snapped.</summary>
    private (Point2d Position,SketchEntityId? Id) GesturePoint()=>
        typed is {IsTyped:true} input&&GestureClicks() is {} clicks&&TypedInput(false) is not null?(input.Target(clicks,ToWorld(pointer)),null):SnapPoint(pointer);

    /// <summary>Characters typed on the canvas while a gesture is in progress go to its value being typed.</summary>
    internal bool TypeText(string text)
    {
        if(TypedInput(true) is not {} input||!input.Type(text))return false;
        InvalidateVisual();return true;
    }
    /// <summary>Backspace, Tab, Esc and Enter of the typed values; false when there is nothing typed for the key to act on.</summary>
    internal bool TypedKey(Key key)
    {
        if(TypedInput(key==Key.Tab) is not {} input)return false;
        bool handled=key switch
        {
            Key.Back=>input.Backspace(),Key.Tab=>input.Next(),Key.Escape=>input.Clear(),
            Key.Enter=>input.IsTyped&&ConfirmTyped(),
            _=>false
        };
        if(handled)InvalidateVisual();
        return handled;
    }
    /// <summary>Places the gesture's next point as typed (Enter, or a click while something is typed).</summary>
    private bool ConfirmTyped()
    {
        if(editor is null||typed is not {IsTyped:true} input||GestureClicks() is not {} clicks)return false;
        if(input.Error is {} error){editor.Status=error;return true;}
        var target=input.Target(clicks,ToWorld(pointer));typed=null;
        switch(editor.Tool)
        {
            case "Line":
            {
                // A typed angle that is not a whole number of quarter turns stays as typed instead of snapping to an axis.
                bool infer=input.ValueOf(1) is not {} angle||Math.Abs(angle/90-Math.Round(angle/90))<1e-9;
                var end=editor.DrawLine(pending!.Value,target,pendingId,null,input.ValueOf(0),infer);
                if(end is {} next){pending=editor.Sketch.Points.Single(p=>p.Id==next).Position;pendingId=next;}
                else{pending=null;pendingId=null;}
                break;
            }
            case "Rectangle":
            {
                var start=pending!.Value;editor.Mutate(d=>d.AddRectangle(start,target,editor.Construction));pending=null;pendingId=null;break;
            }
            case "Circle":
            {
                var center=pending!.Value;var centerId=pendingId;
                editor.Mutate(d=>d.AddCircle(center,double.Hypot(target.X-center.X,target.Y-center.Y),centerId,editor.Construction));pending=null;pendingId=null;break;
            }
            default:
            {
                shapeClicks.Add((target,null));
                if(shapeClicks.Count>=SketchEditorViewModel.ClicksFor(editor.Tool))
                {
                    var all=shapeClicks.ToArray();shapeClicks.Clear();
                    editor.ApplyShape(all.Select(c=>c.Position).ToArray(),all.Select(c=>c.Id).ToArray());
                }
                break;
            }
        }
        InvalidateVisual();return true;
    }
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if(!e.Handled&&e.Text is {} text&&TypeText(text))e.Handled=true;
    }
    private void OnPropertyChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName is nameof(SketchEditorViewModel.Tool) or nameof(SketchEditorViewModel.SplineControlCount))CancelGesture();
        InvalidateVisual();
    }
    /// <summary>The editor the canvas draws, once it is loaded.</summary>
    internal SketchEditorViewModel? Editor=>editor;
    /// <summary>Millimetres per device-independent pixel times one: the zoom.</summary>
    internal double Scale=>scale;
    public Point ToScreen(Point2d point)=>new(offset.X+point.X*scale,offset.Y-point.Y*scale);
    public Point2d ToWorld(Point point)=>new((point.X-offset.X)/scale,(offset.Y-point.Y)/scale);
    private double ActualWidth=>Bounds.Width;
    private double ActualHeight=>Bounds.Height;
    public void Fit()
    {
        var sketch=editor?.Sketch;if(sketch is null||sketch.Points.IsEmpty&&sketch.Ellipses.IsEmpty&&sketch.Freeforms.IsEmpty&&sketch.ExpressionCurves.IsEmpty){scale=8;offset=new(80,Math.Max(100,ActualHeight-80));InvalidateVisual();return;}
        var fitPoints=sketch.Points.Select(p=>p.Position).Concat(sketch.Ellipses.SelectMany(e=>
            Enumerable.Range(0,97).Select(i=>e.Geometry.At(i/96d)))).Concat(sketch.Freeforms.SelectMany(e=>
            Enumerable.Range(0,129).Select(i=>e.Geometry.At(i/128d)))).Concat(sketch.ExpressionCurves.SelectMany(e=>
            Enumerable.Range(0,129).Select(i=>e.Geometry.At(i/128d)))).ToArray();
        double minX=fitPoints.Min(p=>p.X),maxX=fitPoints.Max(p=>p.X),minY=fitPoints.Min(p=>p.Y),maxY=fitPoints.Max(p=>p.Y);
        foreach(var c in sketch.Circles){var p=sketch.Points.Single(p=>p.Id==c.Center).Position;minX=Math.Min(minX,p.X-c.Radius);maxX=Math.Max(maxX,p.X+c.Radius);minY=Math.Min(minY,p.Y-c.Radius);maxY=Math.Max(maxY,p.Y+c.Radius);}
        var locations=sketch.Points.ToDictionary(p=>p.Id,p=>p.Position);
        foreach(var arc in sketch.Arcs)
        {
            var g=SketchArcGeometry.Through(locations[arc.Start],locations[arc.Middle],locations[arc.End]);
            for(int i=0;i<=64;i++){var p=g.At(i/64d);minX=Math.Min(minX,p.X);maxX=Math.Max(maxX,p.X);minY=Math.Min(minY,p.Y);maxY=Math.Max(maxY,p.Y);}
        }
        scale=Math.Clamp(Math.Min(Math.Max(100,ActualWidth-100)/Math.Max(10,maxX-minX),Math.Max(100,ActualHeight-100)/Math.Max(10,maxY-minY)),0.01,5000);
        offset=new(ActualWidth/2-(minX+maxX)/2*scale,ActualHeight/2+(minY+maxY)/2*scale);InvalidateVisual();
    }
    public override void Render(DrawingContext dc)
    {
        base.Render(dc);double width=ActualWidth,height=ActualHeight;
        dc.DrawRectangle(Back,null,new Rect(Bounds.Size));if(editor is null)return;
        var grid=new Pen(GridBrush,1);double step=editor.GridStep;
        if(!double.IsFinite(step)||step<=0)step=1;
        step*=Math.Pow(10,Math.Max(0,Math.Ceiling(Math.Log10(24/(scale*step)))));
        double pixel=step*scale;
        if(double.IsFinite(pixel)&&pixel>=1)
        {
            for(double x=((offset.X%pixel)+pixel)%pixel;x<width;x+=pixel)dc.DrawLine(grid,new(x,0),new(x,height));
            for(double y=((offset.Y%pixel)+pixel)%pixel;y<height;y+=pixel)dc.DrawLine(grid,new(0,y),new(width,y));
        }
        dc.DrawLine(new Pen(Brushes.IndianRed,1),new(0,offset.Y),new(width,offset.Y));dc.DrawLine(new Pen(Brushes.SeaGreen,1),new(offset.X,0),new(offset.X,height));
        var solvedDrag=dragging is not null?dragSolution:null;
        var s=solvedDrag??editor.Sketch;var points=s.Points.ToDictionary(p=>p.Id,p=>solvedDrag is null&&p.Id==dragging&&draggedPosition is {} pos?pos:p.Position);
        if(!ReferenceEquals(mixedCacheSketch,s))
        {
            mixedCacheSketch=s;
            mixedCacheIds=SketchMixedLoops.Find(s).Where(loop=>loop.Length>1).SelectMany(loop=>loop).ToHashSet();
        }
        var conflicts=editor.TroubledConstraints.ToHashSet();
        var targets=s.Constraints.Where(c=>conflicts.Contains(c.Id)).SelectMany(SketchConstraintEditing.Targets).ToHashSet();
        // Blue what can still move, white what is fully defined (black on light sketchers), red for conflicts.
        IBrush ColorFor(SketchEntityId id)=>targets.Contains(id)?Brushes.OrangeRed:editor.SelectedEntities.Contains(id)?Brushes.Gold:
            editor.IsFullyDefined(id)?Brushes.WhiteSmoke:Brushes.LightSkyBlue;
        IPen PenFor(SketchEntityId id,bool construction)=>new Pen(ColorFor(id),2,construction?DashStyle.Dash:null);
        IPen Closing(SketchEntityId id)=>new Pen(ColorFor(id),1,DashStyle.Dot);
        foreach(var l in s.Lines)dc.DrawLine(PenFor(l.Id,l.IsConstruction),ToScreen(points[l.Start]),ToScreen(points[l.End]));
        foreach(var c in s.Circles)
        {
            var center=ToScreen(points[c.Center]);var radius=c.Id==resizingCircle&&resizedRadius is {} preview?preview:c.Radius;
            dc.DrawEllipse(null,PenFor(c.Id,c.IsConstruction),center,radius*scale,radius*scale);
            if(editor.Tool=="Select"&&editor.CanEdit)
            {
                var handle=new Point(center.X+radius*scale,center.Y);
                dc.DrawEllipse(editor.SelectedEntities.Contains(c.Id)?Brushes.Gold:Brushes.White,new Pen(Brushes.SteelBlue,1),handle,5,5);
            }
        }
        foreach(var arc in s.Arcs)
        {
            DrawArc(dc,SketchArcGeometry.Through(points[arc.Start],points[arc.Middle],points[arc.End]),PenFor(arc.Id,arc.IsConstruction));
            if(!arc.IsConstruction&&!mixedCacheIds.Contains(arc.Id))dc.DrawLine(Closing(arc.Id),ToScreen(points[arc.End]),ToScreen(points[arc.Start]));
        }
        foreach(var bezier in s.Beziers)
        {
            DrawBezier(dc,points[bezier.Start],points[bezier.Control],points[bezier.End],PenFor(bezier.Id,bezier.IsConstruction));
            if(!bezier.IsConstruction&&!mixedCacheIds.Contains(bezier.Id))dc.DrawLine(Closing(bezier.Id),ToScreen(points[bezier.End]),ToScreen(points[bezier.Start]));
        }
        foreach(var spline in s.Splines)
        {
            var controls=spline.Controls.Select(id=>points[id]).ToImmutableArray();
            DrawSpline(dc,controls,PenFor(spline.Id,spline.IsConstruction),spline.Knots);
            if(!spline.IsConstruction&&!mixedCacheIds.Contains(spline.Id))dc.DrawLine(Closing(spline.Id),ToScreen(controls[^1]),ToScreen(controls[0]));
        }
        foreach(var freeform in s.Freeforms)
        {
            DrawCurve(dc,freeform.Geometry.At,128,PenFor(freeform.Id,freeform.IsConstruction));
            if(!freeform.IsConstruction&&freeform.Endpoints is null)dc.DrawLine(Closing(freeform.Id),ToScreen(freeform.Geometry.At(1)),ToScreen(freeform.Geometry.At(0)));
        }
        foreach(var expression in s.ExpressionCurves)
        {
            DrawCurve(dc,expression.Geometry.At,128,PenFor(expression.Id,expression.IsConstruction));
            if(!expression.IsConstruction&&!mixedCacheIds.Contains(expression.Id))dc.DrawLine(Closing(expression.Id),ToScreen(expression.Geometry.At(1)),ToScreen(expression.Geometry.At(0)));
        }
        foreach(var ellipse in s.Ellipses)
        {
            DrawCurve(dc,ellipse.Geometry.At,96,PenFor(ellipse.Id,ellipse.IsConstruction));
            if(!ellipse.IsConstruction&&ellipse.Endpoints is null&&Math.Abs(Math.Abs(ellipse.Geometry.SweepAngle)-Math.Tau)>1e-10)
                dc.DrawLine(Closing(ellipse.Id),ToScreen(ellipse.Geometry.At(1)),ToScreen(ellipse.Geometry.At(0)));
        }
        foreach(var p in s.Points){double r=editor.SelectedEntities.Contains(p.Id)?5:3.5;dc.DrawEllipse(ColorFor(p.Id),null,ToScreen(points[p.Id]),r,r);}
        dimensionLabels.Clear();
        foreach(var c in s.Constraints.Where(c=>c.IsEnabled||c.IsReference))
        {
            // A reference dimension (2026-12-09) shows, grey and in brackets, the value the geometry has.
            var value=SketchConstraintEditing.Value(SketchReferenceDimensions.Current(s,c));
            if(value is null||SketchRelationAuthoring.DimensionAnchor(s,c,id=>points[id]) is not {} at)continue;
            var anchor=ToScreen(at);
            string prefix=c switch{RadiusConstraint=>"R ",OffsetXConstraint=>"X ",OffsetYConstraint=>"Y ",EllipseAxisConstraint {Axis:EllipseAxis.Major}=>"A ",EllipseAxisConstraint=>"B ",_=>""};
            // With its unit (2026-12-06: "45" stood beside an angle, "20" beside a length).
            string unit=c is AngleConstraint?"°":" mm";
            // The value can be double-clicked to be typed again (P4, 2026-12-09); the selected one is drawn gold.
            var label=new FormattedText(c.IsReference?"("+prefix+value.Value.ToString("G6",CultureInfo.CurrentCulture)+unit+")":prefix+value.Value.ToString("G6",CultureInfo.CurrentCulture)+unit,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,Typeface.Default,12,
                conflicts.Contains(c.Id)?Brushes.OrangeRed:editor.SelectedConstraint?.Id==c.Id?Brushes.Gold:c.IsReference?Brushes.Silver:Brushes.LightGreen);
            var labelAt=anchor+new Vector(6,-22);dc.DrawText(label,labelAt);dimensionLabels.Add((c.Id,new Rect(labelAt,new Size(label.Width,label.Height))));
        }
        if(pending is {} firstWorld)
        {
            var first=ToScreen(firstWorld);var pen=new Pen(Brushes.White,1,DashStyle.Dash);var end=ToScreen(GesturePoint().Position);
            if(editor.Tool=="Circle"){double radius=Distance(end,first);dc.DrawEllipse(null,pen,first,radius,radius);}
            else if(editor.Tool=="ArcSegment"&&arcMiddle is {} middleWorld)
            {
                try
                {
                    DrawArc(dc,SketchArcGeometry.Through(firstWorld,middleWorld,ToWorld(end)),pen);
                    dc.DrawLine(pen,end,first);
                }
                catch(CadValidationException){var middle=ToScreen(middleWorld);dc.DrawLine(pen,first,middle);dc.DrawLine(pen,middle,end);}
            }
            else if(editor.Tool=="BezierSegment"&&arcMiddle is {} control)
            {
                DrawBezier(dc,firstWorld,control,ToWorld(end),pen);
                dc.DrawLine(pen,end,first);
            }
            else if(editor.Tool=="Rectangle")dc.DrawRectangle(null,pen,new Rect(new Point(Math.Min(first.X,end.X),Math.Min(first.Y,end.Y)),new Point(Math.Max(first.X,end.X),Math.Max(first.Y,end.Y))));
            else if(editor.Tool=="Line")
            {
                // Show the horizontal / vertical the line will snap to, as the sketcher will add that relation.
                var snapped=GesturePoint();bool infer=typed is not {IsTyped:true} input||input.ValueOf(1) is not {} angle||Math.Abs(angle/90-Math.Round(angle/90))<1e-9;
                var (target,relation)=infer?SketchEditorViewModel.InferLine(firstWorld,snapped.Position,snapped.Id is not null):(snapped.Position,null);
                var at=ToScreen(target);dc.DrawLine(pen,first,at);
                if(relation is not null)Text(dc,relation=="Horizontal"?"—":"|",at+new Vector(10,-18),Brushes.LightGreen);
            }
            else dc.DrawLine(pen,first,end);
        }
        if(shapeClicks.Count>0)
        {
            // Shape tools in progress: the clicks so far joined to the pointer.
            var pen=new Pen(Brushes.White,1,DashStyle.Dash);
            var trail=shapeClicks.Select(c=>ToScreen(c.Position)).Append(ToScreen(GesturePoint().Position)).ToArray();
            for(int i=1;i<trail.Length;i++)dc.DrawLine(pen,trail[i-1],trail[i]);
            if(editor.Tool is "CenterArc" or "Polygon")
            {double radius=Distance(trail[1],trail[0]);dc.DrawEllipse(null,new Pen(Brushes.Gray,1,DashStyle.Dot),trail[0],radius,radius);}
            // 2026-12-08: the circle through three points, the ellipse and the moved, turned or scaled selection show before the last click.
            var clicked=shapeClicks.Select(c=>c.Position).Append(GesturePoint().Position).ToArray();
            try
            {
                if(editor.Tool=="ThreePointCircle"&&clicked.Length==3)
                {
                    var (center,radius)=SketchShapes.CircleThrough(clicked[0],clicked[1],clicked[2]);
                    dc.DrawEllipse(null,pen,ToScreen(center),radius*scale,radius*scale);
                }
                else if(editor.Tool=="Ellipse"&&clicked.Length==3)DrawCurve(dc,SketchShapes.CenterEllipse(clicked[0],clicked[1],clicked[2]).At,96,pen);
            }
            catch(CadValidationException){}
            if(SketchEditorViewModel.TransformFor(editor.Tool,clicked) is {} map)DrawTransformed(dc,s,points,map,pen);
        }
        if(editor.Tool=="SplineRegion"&&splinePoints.Count>0)
        {
            var proposed=splinePoints.Append(SnapPoint(pointer).Position).ToImmutableArray();
            var pen=new Pen(Brushes.White,1,DashStyle.Dash);
            if(proposed.Length>=4)
            {
                try{DrawSpline(dc,proposed,pen,CubicSplineKnotVector.From(CubicSplineDefinition.Uniform(proposed)));dc.DrawLine(pen,ToScreen(proposed[^1]),ToScreen(proposed[0]));}
                catch(CadValidationException){for(int i=1;i<proposed.Length;i++)dc.DrawLine(pen,ToScreen(proposed[i-1]),ToScreen(proposed[i]));}
            }
            else for(int i=1;i<proposed.Length;i++)dc.DrawLine(pen,ToScreen(proposed[i-1]),ToScreen(proposed[i]));
        }
        // The values of the gesture in progress beside the pointer (2026-12-08): the typed ones as typed, the others as the pointer gives
        // them; with nothing typed yet, how to type them.
        if(GestureClicks() is {} gesture&&(TypedInput(false)??SketchTypedInput.For(editor.Tool,gesture.Count)) is {} values)
        {
            var at=pointer+new Vector(18,16);
            Text(dc,values.Describe(gesture,ToWorld(pointer)),at,values.Error is null?Brushes.Gold:Brushes.OrangeRed);
            if(!values.IsTyped)Text(dc,Cadoryx.Lang.Strings.Strings.SketchTypedHint,at+new Vector(0,16),Brushes.Gray);
        }
        var world=ToWorld(pointer);Text(dc,$"X {world.X:F3}   Y {world.Y:F3} mm",new(12,Math.Max(0,height-26)),Brushes.LightGray);
    }
    // Where each dimension value was drawn, for a click on it (P4, 2026-12-09).
    private readonly List<(SketchConstraintId Id,Rect Bounds)> dimensionLabels=[];
    private SketchConstraintId? LabelAt(Point at)
    {
        for(int index=dimensionLabels.Count-1;index>=0;index--)
        {
            var bounds=dimensionLabels[index].Bounds;
            if(at.X>=bounds.X-3&&at.X<=bounds.X+bounds.Width+3&&at.Y>=bounds.Y-3&&at.Y<=bounds.Y+bounds.Height+3)return dimensionLabels[index].Id;
        }
        return null;
    }
    /// <summary>Where the value of a dimension is drawn on the canvas (its top left corner), or null when it has none or is off the canvas.</summary>
    public Point? DimensionLabelPoint(SketchConstraintId id)
    {
        if(editor?.Sketch is not {} s||s.Constraints.FirstOrDefault(c=>c.Id==id) is not {} constraint||!constraint.IsEnabled&&!constraint.IsReference)return null;
        var positions=s.Points.ToDictionary(p=>p.Id,p=>p.Position);
        if(SketchConstraintEditing.Value(SketchReferenceDimensions.Current(s,constraint)) is null||SketchRelationAuthoring.DimensionAnchor(s,constraint,p=>positions[p]) is not {} at)return null;
        var label=ToScreen(at)+new Vector(6,-22);
        return label.X>=0&&label.Y>=-20&&label.X<=Bounds.Width&&label.Y<=Bounds.Height?label:null;
    }
    /// <summary>In the select tool a click on a dimension's value selects the dimension, and a double click opens the value to be typed.</summary>
    internal bool PressLabel(Point at,int clicks)
    {
        if(editor is not {CanEdit:true,Tool:"Select"}||LabelAt(at) is not {} label)return false;
        Focus();CancelGesture();
        if(clicks>=2)editor.EditDimension(label);else editor.SelectDimension(label);
        InvalidateVisual();return true;
    }
    private static void Text(DrawingContext dc,string text,Point at,IBrush brush)=>
        dc.DrawText(new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,Typeface.Default,12,brush),at);
    private void DrawArc(DrawingContext dc,SketchArcGeometry arc,IPen pen)=>DrawCurve(dc,arc.At,64,pen);
    private void DrawBezier(DrawingContext dc,Point2d start,Point2d control,Point2d end,IPen pen)
    {
        var geometry=new StreamGeometry();
        using(var context=geometry.Open())
        {
            context.BeginFigure(ToScreen(start),false);
            for(int i=1;i<=64;i++)context.LineTo(ToScreen(SketchBezierGeometry.At(start,control,end,i/64d)));
            context.EndFigure(false);
        }
        dc.DrawGeometry(null,pen,geometry);
    }
    private void DrawSpline(DrawingContext dc,ImmutableArray<Point2d> controls,IPen pen,CubicSplineKnotVector? knots=null)
    {
        var geometry=new StreamGeometry();
        using(var context=geometry.Open())
        {
            context.BeginFigure(ToScreen(controls[0]),false);
            for(int i=1;i<=64;i++)context.LineTo(ToScreen(SketchSplineGeometry.At(controls,i/64d,knots)));
            context.EndFigure(false);
        }
        dc.DrawGeometry(null,pen,geometry);
    }
    /// <summary>A curve as <paramref name="segments"/> straight pieces from its parameter 0 to 1.</summary>
    private void DrawCurve(DrawingContext dc,Func<double,Point2d> at,int segments,IPen pen)
    {
        var geometry=new StreamGeometry();
        using(var context=geometry.Open())
        {
            context.BeginFigure(ToScreen(at(0)),false);
            for(int i=1;i<=segments;i++)context.LineTo(ToScreen(at(i/(double)segments)));
            context.EndFigure(false);
        }
        dc.DrawGeometry(null,pen,geometry);
    }
    /// <summary>Where the selected geometry would go: its lines, circles, arcs, Beziers, splines, ellipses and points carried by <paramref name="map"/>.</summary>
    private void DrawTransformed(DrawingContext dc,CadSketch s,IReadOnlyDictionary<SketchEntityId,Point2d> points,SketchSimilarity map,IPen pen)
    {
        if(editor is null)return;var selected=editor.SelectedEntities.ToHashSet();
        Point2d P(SketchEntityId id)=>map.Apply(points[id]);
        foreach(var l in s.Lines.Where(l=>selected.Contains(l.Id)))dc.DrawLine(pen,ToScreen(P(l.Start)),ToScreen(P(l.End)));
        foreach(var c in s.Circles.Where(c=>selected.Contains(c.Id))){double r=c.Radius*map.Factor*scale;dc.DrawEllipse(null,pen,ToScreen(P(c.Center)),r,r);}
        foreach(var a in s.Arcs.Where(a=>selected.Contains(a.Id)))
            try{DrawArc(dc,SketchArcGeometry.Through(P(a.Start),P(a.Middle),P(a.End)),pen);}catch(CadValidationException){}
        foreach(var b in s.Beziers.Where(b=>selected.Contains(b.Id)))DrawBezier(dc,P(b.Start),P(b.Control),P(b.End),pen);
        foreach(var b in s.Splines.Where(b=>selected.Contains(b.Id)&&b.Controls.Length>=4))
            try{DrawSpline(dc,b.Controls.Select(P).ToImmutableArray(),pen,b.Knots);}catch(CadValidationException){}
        foreach(var e in s.Ellipses.Where(e=>selected.Contains(e.Id)))
            DrawCurve(dc,(e.Geometry with{Center=map.Apply(e.Geometry.Center),Cosine=map.ApplyVector(e.Geometry.Cosine),Sine=map.ApplyVector(e.Geometry.Sine)}).At,96,pen);
        foreach(var p in s.Points.Where(p=>selected.Contains(p.Id)))dc.DrawEllipse(null,pen,ToScreen(P(p.Id)),3.5,3.5);
    }
    private static double Distance(Point a,Point b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
    private (Point2d Position,SketchEntityId? Id) SnapPoint(Point screen)
    {
        var position=ToWorld(screen);if(editor is null||!editor.Snap)return(position,null);
        var point=editor.Sketch.Points.OrderBy(p=>Distance(ToScreen(p.Position),screen)).FirstOrDefault();
        if(point is not null&&Distance(ToScreen(point.Position),screen)<=9)return(point.Position,point.Id);
        double grid=editor.GridStep;if(double.IsFinite(grid)&&grid>0)position=new(Math.Round(position.X/grid)*grid,Math.Round(position.Y/grid)*grid);
        return(position,null);
    }
    /// <summary>The point within 9 px of <paramref name="at"/> (unless <paramref name="geometryOnly"/>), else the nearest curve within 7 px.</summary>
    internal SketchEntityId? Hit(Point at,bool geometryOnly=false)
    {
        if(editor is null)return null;var s=editor.Sketch;var p=s.Points.OrderBy(p=>Distance(ToScreen(p.Position),at)).FirstOrDefault();
        if(!geometryOnly&&p is not null&&Distance(ToScreen(p.Position),at)<9)return p.Id;
        var points=s.Points.ToDictionary(p=>p.Id,p=>ToScreen(p.Position));
        SketchEntityId? nearest=null;double distance=7;
        void Consider(SketchEntityId id,double candidate)
        {if(candidate<distance){nearest=id;distance=candidate;}}
        void Curve(SketchEntityId id,Func<double,Point2d> evaluate,int segments)
        {
            var a=ToScreen(evaluate(0));
            for(int i=1;i<=segments;i++)
            {var b=ToScreen(evaluate(i/(double)segments));Consider(id,DistanceToSegment(at,a,b));a=b;}
        }
        foreach(var c in s.Circles)Consider(c.Id,Math.Abs(Distance(at,points[c.Center])-c.Radius*scale));
        foreach(var arc in s.Arcs)
        {
            var g=SketchArcGeometry.Through(s.Points.Single(p=>p.Id==arc.Start).Position,
                s.Points.Single(p=>p.Id==arc.Middle).Position,s.Points.Single(p=>p.Id==arc.End).Position);
            Curve(arc.Id,g.At,64);
        }
        foreach(var bezier in s.Beziers)
        {
            var start=s.Points.Single(p=>p.Id==bezier.Start).Position;
            var control=s.Points.Single(p=>p.Id==bezier.Control).Position;
            var end=s.Points.Single(p=>p.Id==bezier.End).Position;
            Curve(bezier.Id,t=>SketchBezierGeometry.At(start,control,end,t),64);
        }
        foreach(var spline in s.Splines)
        {
            var controls=spline.Controls.Select(id=>s.Points.Single(p=>p.Id==id).Position).ToImmutableArray();
            Curve(spline.Id,t=>SketchSplineGeometry.At(controls,t,spline.Knots),64);
        }
        foreach(var ellipse in s.Ellipses)
            Curve(ellipse.Id,ellipse.Geometry.At,96);
        foreach(var freeform in s.Freeforms)
            Curve(freeform.Id,freeform.Geometry.At,128);
        foreach(var expression in s.ExpressionCurves)
            Curve(expression.Id,expression.Geometry.At,128);
        foreach(var line in s.Lines)Consider(line.Id,DistanceToSegment(at,points[line.Start],points[line.End]));
        return nearest;
    }
    private static double DistanceToSegment(Point at,Point a,Point b)
    {
        var v=new Vector(b.X-a.X,b.Y-a.Y);var w=new Vector(at.X-a.X,at.Y-a.Y);
        double t=v.SquaredLength==0?0:Math.Clamp(Vector.Dot(w,v)/v.SquaredLength,0,1);
        return (w-t*v).Length;
    }
    /// <summary>The first line within 7 px of <paramref name="at"/>.</summary>
    internal SketchEntityId? HitLine(Point at)
    {
        if(editor is null)return null;
        var s=editor.Sketch;var points=s.Points.ToDictionary(p=>p.Id,p=>ToScreen(p.Position));
        foreach(var l in s.Lines)
        {
            var a=points[l.Start];var v=new Vector(points[l.End].X-a.X,points[l.End].Y-a.Y);var w=new Vector(at.X-a.X,at.Y-a.Y);
            double t=Math.Clamp(Vector.Dot(w,v)/v.SquaredLength,0,1);
            if((w-t*v).Length<7)return l.Id;
        }
        return null;
    }
    private void CapturePointer()=>gesturePointer?.Capture(this);
    private void ReleasePointer(){if(gesturePointer is {} held&&ReferenceEquals(held.Captured,this))held.Capture(null);}
    private bool IsPointerCaptured=>gesturePointer is {} held&&ReferenceEquals(held.Captured,this);
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point=e.GetCurrentPoint(this);
        var button=point.Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed=>MouseButton.Left,PointerUpdateKind.MiddleButtonPressed=>MouseButton.Middle,
            PointerUpdateKind.RightButtonPressed=>MouseButton.Right,PointerUpdateKind.XButton1Pressed=>MouseButton.XButton1,
            PointerUpdateKind.XButton2Pressed=>MouseButton.XButton2,_=>MouseButton.None
        };
        gesturePointer=e.Pointer;
        if(button==MouseButton.Left&&PressLabel(point.Position,e.ClickCount)){e.Handled=true;return;}
        Press(point.Position,button,e.KeyModifiers);
        if(button is MouseButton.Left or MouseButton.Middle)e.Handled=true;
    }
    /// <summary>A press of <paramref name="button"/> at <paramref name="position"/>: the step of the current tool's gesture.</summary>
    internal void Press(Point position,MouseButton button,KeyModifiers modifiers)
    {
        Focus();pointer=position;
        if(button==MouseButton.Middle){panning=true;panStart=pointer;CapturePointer();return;}
        if(button!=MouseButton.Left||editor is not {CanEdit:true})return;
        // With values typed, the click places the point as typed (the pointer gives only what is not typed).
        if(typed is {IsTyped:true}&&TypedInput(false) is not null&&ConfirmTyped())return;
        typed=null;
        if(editor.Tool is "Fillet" or "Chamfer")
        {
            CancelGesture();editor.Select(HitLine(pointer),true);InvalidateVisual();return;
        }
        if(editor.Tool is "FilletCorners" or "ChamferCorners")
        {
            CancelGesture();var id=Hit(pointer);
            if(id is {} point&&editor.Sketch.Points.Any(p=>p.Id==point))editor.Select(point,true);
            InvalidateVisual();return;
        }
        if(editor.Tool=="OffsetRegions")
        {
            CancelGesture();var id=Hit(pointer,true);if(id is not null)editor.Select(id,true);
            InvalidateVisual();return;
        }
        if(editor.Tool is "TrimCurve" or "ExtendCurve" or "OffsetCurve" or "OffsetLoop")
        {
            CancelGesture();editor.EditCurve(Hit(pointer,true),ToWorld(pointer));InvalidateVisual();return;
        }
        if(editor.Tool=="Dimension")
        {
            // A circle or arc (radius); two points (distance); a line, then empty space (length) or a second line (angle).
            pending=null;pendingId=null;
            if(Hit(pointer) is not {} picked)
            {
                if(dimensionPicks.Count==1)editor.AddDimension(dimensionPicks);
                dimensionPicks.Clear();InvalidateVisual();return;
            }
            dimensionPicks.Add(picked);editor.Select(picked,dimensionPicks.Count>1);
            if(dimensionPicks.Count==1&&editor.Sketch.Lines.Any(l=>l.Id==picked))
                editor.Status=Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("DimensionLineHint",Cadoryx.Lang.Strings.Strings.Culture)??
                    "Click empty space for the length, or another line for the angle.";
            else if(editor.AddDimension(dimensionPicks)||dimensionPicks.Count>=2)dimensionPicks.Clear();
            InvalidateVisual();return;
        }
        if(editor.Tool is "TrimLine" or "ExtendLine")
        {
            CancelGesture();editor.EditLine(HitLine(pointer),ToWorld(pointer));InvalidateVisual();return;
        }
        if(editor.Tool=="Mirror"){CancelGesture();editor.MirrorSelection(HitLine(pointer));InvalidateVisual();return;}
        if(editor.Tool=="Split"){CancelGesture();editor.SplitAt(HitLine(pointer),ToWorld(pointer));InvalidateVisual();return;}
        if(SketchEditorViewModel.ClicksFor(editor.Tool) is >0 and var needed)
        {
            // Shape tools collect their clicks (each snapped), then build the shape on the last one. Move, rotate and scale need
            // something selected first: their first click says so instead of starting.
            if(shapeClicks.Count==0&&SketchEditorViewModel.IsTransformTool(editor.Tool)&&editor.SelectedEntities.Count==0)
            {editor.Status=CadMessageText.Of(CadMessage.Failure("Commands.SelectSketchGeometryToTransform","Select the sketch geometry to move, rotate or scale first."));return;}
            var snapped=SnapPoint(pointer);shapeClicks.Add(snapped);
            if(shapeClicks.Count>=needed)
            {
                var clicks=shapeClicks.ToArray();shapeClicks.Clear();
                editor.ApplyShape(clicks.Select(c=>c.Position).ToArray(),clicks.Select(c=>c.Id).ToArray());
            }
            InvalidateVisual();return;
        }
        if(editor.Tool=="Select")
        {
            bool control=(modifiers&KeyModifiers.Control)!=0;
            if(!control)
            {
                var circle=editor.Sketch.Circles.FirstOrDefault(c=>
                {
                    var center=ToScreen(editor.Sketch.Points.Single(p=>p.Id==c.Center).Position);
                    return Distance(new Point(center.X+c.Radius*scale,center.Y),pointer)<9;
                });
                if(circle is not null)
                {
                    editor.Select(circle.Id);resizingCircle=circle.Id;resizedRadius=null;CapturePointer();
                    InvalidateVisual();return;
                }
            }
            var id=Hit(pointer);editor.Select(id,control);
            if(!control&&id is {} point&&editor.Sketch.Points.Any(p=>p.Id==point)){dragging=point;draggedPosition=null;CapturePointer();}
        }
        else
        {
            var snap=SnapPoint(pointer);
            if(editor.Tool=="SplineRegion")
            {
                if(splinePoints.Count==0)splineStartId=snap.Id;
                splinePoints.Add(snap.Position);
                if(splinePoints.Count==Math.Clamp(editor.SplineControlCount,4,CubicSplineDefinition.MaximumControls))
                {
                    try{editor.Mutate(d=>d.AddSpline(splinePoints,editor.Construction,splineStartId,snap.Id));}
                    catch(CadValidationException ex){editor.Status=CadMessageText.Of(ex);}
                    splinePoints.Clear();splineStartId=null;
                }
            }
            else if(editor.Tool=="Point")editor.Mutate(d=>d.AddPoint(snap.Position,editor.Construction));
            else if(editor.Tool is "ArcSegment" or "BezierSegment")
            {
                if(pending is null){pending=snap.Position;pendingId=snap.Id;}
                else if(arcMiddle is null){arcMiddle=snap.Position;arcMiddleId=snap.Id;}
                else
                {
                    var start=pending.Value;var middle=arcMiddle.Value;
                    try
                    {
                        if(editor.Tool=="BezierSegment")editor.Mutate(d=>d.AddBezier(start,middle,snap.Position,pendingId,arcMiddleId,snap.Id,editor.Construction));
                        else editor.Mutate(d=>d.AddArc(start,middle,snap.Position,pendingId,arcMiddleId,snap.Id,editor.Construction));
                    }
                    catch(CadValidationException ex){editor.Status=CadMessageText.Of(ex);}
                    pending=null;pendingId=null;arcMiddle=null;arcMiddleId=null;
                }
            }
            else if(pending is null){pending=snap.Position;pendingId=snap.Id;}
            else
            {
                var start=pending.Value;var startId=pendingId;
                if(editor.Tool=="Line")
                {
                    // Lines chain from the last end until Esc, or until one ends on an existing point.
                    var end=editor.DrawLine(start,snap.Position,startId,snap.Id);
                    if(end is {} next&&snap.Id is null)
                    {pending=editor.Sketch.Points.Single(p=>p.Id==next).Position;pendingId=next;InvalidateVisual();return;}
                }
                else if(editor.Tool=="Rectangle")editor.Mutate(d=>d.AddRectangle(start,snap.Position,editor.Construction));
                else if(editor.Tool=="Circle")editor.Mutate(d=>d.AddCircle(start,double.Hypot(start.X-snap.Position.X,start.Y-snap.Position.Y),startId,editor.Construction));
                pending=null;pendingId=null;
            }
        }
        InvalidateVisual();
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);MoveTo(e.GetPosition(this));
    }
    /// <summary>The sketch a drag shows at the moment: solved for the latest position, or null before the first solve and when not dragging.</summary>
    internal CadSketch? DragShown=>dragging is not null?dragSolution:null;
    /// <summary>The pointer moved to <paramref name="position"/>: pans, drags a point, resizes a circle or moves the rubber band.</summary>
    internal void MoveTo(Point position)
    {
        pointer=position;
        if(panning){offset+=new Vector(pointer.X-panStart.X,pointer.Y-panStart.Y);panStart=pointer;}
        else if(dragging is not null){draggedPosition=SnapPoint(pointer).Position;SolveDrag();}
        else if(resizingCircle is {} id&&editor is {} vm)
        {
            var circle=vm.Sketch.Circles.Single(c=>c.Id==id);
            var center=vm.Sketch.Points.Single(p=>p.Id==circle.Center).Position;
            var world=ToWorld(pointer);
            double radius=Math.Max(0.001,double.Hypot(world.X-center.X,world.Y-center.Y));
            if(vm.Snap&&double.IsFinite(vm.GridStep)&&vm.GridStep>0)
                radius=Math.Max(0.001,Math.Round(radius/vm.GridStep)*vm.GridStep);
            resizedRadius=radius;
        }
        InvalidateVisual();
    }
    protected override async void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        try{await ReleaseAsync(e.InitialPressMouseButton);}
        catch(Exception ex){if(editor is {} vm)vm.Status=CadMessageText.Of(ex);}
    }
    /// <summary>The release of <paramref name="button"/>: ends a pan, keeps a circle's new radius or a dragged point's new place.</summary>
    internal async Task ReleaseAsync(MouseButton button)
    {
        if(button==MouseButton.Middle){panning=false;ReleasePointer();return;}
        if(button==MouseButton.Left&&resizingCircle is {} circle)
        {
            var radius=resizedRadius;resizingCircle=null;resizedRadius=null;ReleasePointer();
            if(radius is {} value&&editor is {CanEdit:true})
            {
                editor.ResizeCircle(circle,value);await editor.PreviewCommand.ExecuteAsync(null);
            }
            InvalidateVisual();return;
        }
        if(button==MouseButton.Left&&dragging is {} point)
        {
            var position=draggedPosition;dragging=null;draggedPosition=null;EndDragSolve();ReleasePointer();
            if(position is {} value&&editor is {CanEdit:true})
            {
                try{await editor.DragPointAsync(point,value);}
                catch(CadValidationException ex){editor.Status=CadMessageText.Of(ex);}
            }
        }
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);dragging=null;draggedPosition=null;EndDragSolve();resizingCircle=null;resizedRadius=null;panning=false;InvalidateVisual();
    }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);Zoom(e.GetPosition(this),e.Delta.Y);e.Handled=true;
    }
    /// <summary>Zooms about <paramref name="at"/> by 1.15 per notch of the wheel (WPF: one notch is a delta of 120, Avalonia's is 1).</summary>
    internal void Zoom(Point at,double notches)
    {
        var before=ToWorld(at);scale=Math.Clamp(scale*Math.Pow(1.15,notches),0.01,5000);
        offset=new(at.X-before.X*scale,at.Y+before.Y*scale);InvalidateVisual();
    }
    /// <summary>Solves the dragged sketch for the latest pointer position, one solve at a time; moves during a solve only update the position it takes next.</summary>
    private async void SolveDrag()
    {
        if(dragSolving){dragQueued=true;return;}
        if(dragging is not {} point||editor is not {} vm)return;
        dragSolving=true;
        try
        {
            do
            {
                dragQueued=false;
                if(dragging!=point||draggedPosition is not {} target)break;
                using var cancel=new CancellationTokenSource();dragSolve=cancel;
                try
                {
                    var solved=await vm.SolveDragAsync(point,target,cancel.Token);
                    if(cancel.IsCancellationRequested||dragging!=point)break;
                    dragSolution=solved;InvalidateVisual();
                    // A point its relations hold elsewhere does not follow the cursor: say why, instead of leaving the user guessing.
                    var reached=solved?.Points.FirstOrDefault(p=>p.Id==point)?.Position;
                    if(reached is not {} at||Math.Sqrt((at.X-target.X)*(at.X-target.X)+(at.Y-target.Y)*(at.Y-target.Y))*scale>1)vm.Status=Cadoryx.Lang.Strings.Strings.SketchDragHeld;
                }
                finally{if(ReferenceEquals(dragSolve,cancel))dragSolve=null;}
            }
            while(dragQueued);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){vm.Status=CadMessageText.Of(ex);}
        finally{dragSolving=false;}
    }
    private void EndDragSolve(){dragSolve?.Cancel();dragSolve=null;dragSolution=null;dragQueued=false;}
    /// <summary>Gives up the gesture in progress; true when there was one.</summary>
    public bool CancelGesture()
    {
        bool active=pending is not null||dragging is not null||resizingCircle is not null||panning||splinePoints.Count>0||dimensionPicks.Count>0||shapeClicks.Count>0;dimensionPicks.Clear();shapeClicks.Clear();pending=null;pendingId=null;arcMiddle=null;arcMiddleId=null;splinePoints.Clear();splineStartId=null;dragging=null;draggedPosition=null;EndDragSolve();resizingCircle=null;resizedRadius=null;panning=false;typed=null;
        if(IsPointerCaptured)ReleasePointer();InvalidateVisual();return active;
    }
}
