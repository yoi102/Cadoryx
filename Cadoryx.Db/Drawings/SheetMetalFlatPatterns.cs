using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>The kinds of exact curve on a developed sheet-metal blank.</summary>
public enum FlatPatternCurveKind { Line,Arc,Circle,Spline }

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): one exact curve of a developed sheet-metal blank, in the blank's own
/// millimetres (its top face seen from above: x to the right, y up). A line runs from <see cref="Start"/> to <see cref="End"/>; an arc
/// turns about <see cref="Center"/> by <see cref="Sweep"/> radians (positive counter-clockwise) from <see cref="StartAngle"/>; a circle
/// is whole; a spline is a clamped, possibly rational B-spline of <see cref="Degree"/> on <see cref="Knots"/> (every knot listed) with
/// <see cref="Poles"/> and <see cref="Weights"/>. Nothing is approximated: what the kernel cannot write this way is refused.
/// </summary>
public sealed record FlatPatternCurve(FlatPatternCurveKind Kind,Point2d Start,Point2d End)
{
    public Point2d Center {get;init;}
    public double Radius {get;init;}
    public double StartAngle {get;init;}
    public double Sweep {get;init;}
    public int Degree {get;init;}
    public ImmutableArray<double> Knots {get;init;}=[];
    public ImmutableArray<Point2d> Poles {get;init;}=[];
    public ImmutableArray<double> Weights {get;init;}=[];
    public const int MaximumPoles=4096;

    public static FlatPatternCurve Line(Point2d a,Point2d b)=>new(FlatPatternCurveKind.Line,a,b);
    public static FlatPatternCurve Arc(Point2d center,double radius,double startAngle,double sweep)=>
        new(FlatPatternCurveKind.Arc,Polar(center,radius,startAngle),Polar(center,radius,startAngle+sweep)){Center=center,Radius=radius,StartAngle=startAngle,Sweep=sweep};
    public static FlatPatternCurve Circle(Point2d center,double radius)=>
        new(FlatPatternCurveKind.Circle,Polar(center,radius,0),Polar(center,radius,0)){Center=center,Radius=radius,Sweep=Math.Tau};
    /// <summary>A clamped B-spline: it starts on its first pole and ends on its last.</summary>
    public static FlatPatternCurve Spline(int degree,ImmutableArray<double> knots,ImmutableArray<Point2d> poles,ImmutableArray<double> weights)=>
        new(FlatPatternCurveKind.Spline,poles[0],poles[^1]){Degree=degree,Knots=knots,Poles=poles,Weights=weights};
    private static Point2d Polar(Point2d c,double r,double a)=>new(c.X+r*Math.Cos(a),c.Y+r*Math.Sin(a));

    public bool IsRound=>Kind is FlatPatternCurveKind.Arc or FlatPatternCurveKind.Circle;

    /// <summary>The point at <paramref name="t"/> from 0 (start) to 1 (end).</summary>
    public Point2d At(double t)
    {
        t=Math.Clamp(t,0,1);
        switch(Kind)
        {
            case FlatPatternCurveKind.Line:return new(Start.X+(End.X-Start.X)*t,Start.Y+(End.Y-Start.Y)*t);
            case FlatPatternCurveKind.Arc or FlatPatternCurveKind.Circle:return Polar(Center,Radius,StartAngle+Sweep*t);
        }
        int p=Degree,n=Poles.Length;double a=Knots[p],b=Knots[n];double u=a+(b-a)*t;
        int k=p;while(k<n-1&&u>=Knots[k+1])k++;
        var x=new double[p+1];var y=new double[p+1];var w=new double[p+1];
        for(int j=0;j<=p;j++){double weight=Weights[k-p+j];x[j]=Poles[k-p+j].X*weight;y[j]=Poles[k-p+j].Y*weight;w[j]=weight;}
        for(int r=1;r<=p;r++)
            for(int j=p;j>=r;j--)
            {
                int i=k-p+j;double span=Knots[i+p-r+1]-Knots[i];double alpha=span<=0?0:(u-Knots[i])/span;
                x[j]=(1-alpha)*x[j-1]+alpha*x[j];y[j]=(1-alpha)*y[j-1]+alpha*y[j];w[j]=(1-alpha)*w[j-1]+alpha*w[j];
            }
        return new(x[p]/w[p],y[p]/w[p]);
    }

    /// <summary>A polyline through the curve for drawing it on paper, within <paramref name="chordMm"/> of a round curve.</summary>
    public IEnumerable<Point2d> Points(double chordMm)
    {
        if(Kind==FlatPatternCurveKind.Line){yield return Start;yield return End;yield break;}
        int n;
        if(IsRound)
        {
            double step=chordMm>=Radius?Math.PI/4:2*Math.Acos(1-chordMm/Radius);
            n=Math.Clamp((int)Math.Ceiling(Math.Abs(Sweep)/Math.Max(step,1e-6)),4,1024);
        }
        else n=Math.Clamp((Poles.Length-Degree)*Degree*16,16,4000);
        for(int i=0;i<=n;i++)yield return At((double)i/n);
    }

    /// <summary>The smallest box around the curve: exact for lines, arcs and circles, a spline's extremes found to rounding.</summary>
    public (Point2d Minimum,Point2d Maximum) Bounds()
    {
        double minX=Math.Min(Start.X,End.X),maxX=Math.Max(Start.X,End.X),minY=Math.Min(Start.Y,End.Y),maxY=Math.Max(Start.Y,End.Y);
        void Take(Point2d p){minX=Math.Min(minX,p.X);maxX=Math.Max(maxX,p.X);minY=Math.Min(minY,p.Y);maxY=Math.Max(maxY,p.Y);}
        if(IsRound)
        {
            double from=Math.Min(StartAngle,StartAngle+Sweep),to=Math.Max(StartAngle,StartAngle+Sweep);
            for(int q=(int)Math.Ceiling(from/(Math.PI/2)-1e-12);q*Math.PI/2<=to+1e-12;q++)Take(Polar(Center,Radius,q*Math.PI/2));
        }
        else if(Kind==FlatPatternCurveKind.Spline)
        {
            const int samples=512;var values=Enumerable.Range(0,samples+1).Select(i=>(double)i/samples).ToArray();
            foreach(var axis in new Func<Point2d,double>[]{p=>p.X,p=>-p.X,p=>p.Y,p=>-p.Y})
            {
                // Every sampled local maximum is refined by golden sections between its neighbours.
                for(int i=0;i<=samples;i++)
                {
                    double here=axis(At(values[i]));
                    if(i>0&&axis(At(values[i-1]))>here||i<samples&&axis(At(values[i+1]))>here)continue;
                    double lo=values[Math.Max(0,i-1)],hi=values[Math.Min(samples,i+1)];const double g=.6180339887498949;
                    for(int step=0;step<120&&hi-lo>1e-15;step++)
                    {
                        double c=hi-g*(hi-lo),d=lo+g*(hi-lo);
                        if(axis(At(c))>=axis(At(d)))hi=d;else lo=c;
                    }
                    Take(At((lo+hi)/2));
                }
            }
        }
        return(new(minX,minY),new(maxX,maxY));
    }

    /// <summary>The curve as seen in <paramref name="orientation"/>.</summary>
    public FlatPatternCurve Transformed(FlatPatternOrientation orientation)
    {
        if(orientation.IsIdentity)return this;
        var p=orientation.Apply;
        return Kind switch
        {
            FlatPatternCurveKind.Line=>Line(p(Start),p(End)),
            FlatPatternCurveKind.Circle=>Circle(p(Center),Radius),
            FlatPatternCurveKind.Arc=>Arc(p(Center),Radius,orientation.Angle(StartAngle),orientation.Flipped?-Sweep:Sweep),
            _=>this with{Start=p(Start),End=p(End),Poles=[..Poles.Select(p)]}
        };
    }

    /// <summary>The nearest point of the curve to <paramref name="point"/>.</summary>
    public Point2d Nearest(Point2d point)
    {
        switch(Kind)
        {
            case FlatPatternCurveKind.Line:
            {
                double dx=End.X-Start.X,dy=End.Y-Start.Y,length=dx*dx+dy*dy;
                double t=length<=0?0:Math.Clamp(((point.X-Start.X)*dx+(point.Y-Start.Y)*dy)/length,0,1);return At(t);
            }
            case FlatPatternCurveKind.Circle:return Polar(Center,Radius,Math.Atan2(point.Y-Center.Y,point.X-Center.X));
            case FlatPatternCurveKind.Arc:
            {
                double angle=Math.Atan2(point.Y-Center.Y,point.X-Center.X);double along=(angle-StartAngle)/Sweep;
                for(int turn=-2;turn<=2;turn++){double t=(angle+turn*Math.Tau-StartAngle)/Sweep;if(t is >=0 and <=1){along=t;break;}}
                if(along is >=0 and <=1)return At(along);
                return Distance(Start,point)<=Distance(End,point)?Start:End;
            }
        }
        return Points(.01).MinBy(p=>Distance(p,point));
    }
    internal static double Distance(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y);

    public void Validate()
    {
        static bool Finite(Point2d p)=>double.IsFinite(p.X)&&double.IsFinite(p.Y)&&Math.Abs(p.X)<=1e9&&Math.Abs(p.Y)<=1e9;
        bool valid=Enum.IsDefined(Kind)&&Finite(Start)&&Finite(End)&&!Knots.IsDefault&&!Poles.IsDefault&&!Weights.IsDefault&&Kind switch
        {
            FlatPatternCurveKind.Line=>Distance(Start,End)>1e-9,
            FlatPatternCurveKind.Arc=>Finite(Center)&&Radius is >1e-9 and <=1e9&&double.IsFinite(StartAngle)&&Math.Abs(StartAngle)<=1e3&&
                Math.Abs(Sweep) is >1e-12 and <=Math.Tau+1e-12,
            FlatPatternCurveKind.Circle=>Finite(Center)&&Radius is >1e-9 and <=1e9,
            _=>Degree is >=1 and <=25&&Poles.Length is >=2 and <=MaximumPoles&&Knots.Length==Poles.Length+Degree+1&&Weights.Length==Poles.Length&&
                Poles.All(Finite)&&Weights.All(w=>double.IsFinite(w)&&w>0)&&Knots.All(double.IsFinite)&&
                Knots.Zip(Knots.Skip(1)).All(k=>k.First<=k.Second)&&Knots[Degree]<Knots[Poles.Length]&&
                Knots.Take(Degree+1).All(k=>k==Knots[0])&&Knots.Skip(Poles.Length).All(k=>k==Knots[^1])
        };
        if(!valid)throw CadMessage.Failure("Db.InvalidFlatPatternCurve","Invalid flat pattern curve.");
    }
}

/// <summary>A closed loop of the blank's top face: the outline, or a hole or cutout in it.</summary>
public sealed record FlatPatternLoop(bool Outer,ImmutableArray<FlatPatternCurve> Curves);

/// <summary>
/// The centre line of one bend region of the blank (from <see cref="Start"/> to <see cref="End"/>), with the bend it opens: up when
/// the flange turns toward the viewer of the top face. <see cref="EndInnerRadius"/> differs from <see cref="InnerRadius"/> on a
/// conical bend. <see cref="Allowance"/> is BA = θ(R + K·T) at the start.
/// </summary>
public sealed record FlatPatternBend(Point2d Start,Point2d End,SheetMetalBendDirection Direction,double AngleDegrees,double InnerRadius,
    double EndInnerRadius,double Allowance,double KFactor)
{
    public double Length=>FlatPatternCurve.Distance(Start,End);
    public bool IsConical=>Math.Abs(EndInnerRadius-InnerRadius)>1e-12;
    public FlatPatternBend Transformed(FlatPatternOrientation orientation)=>orientation.IsIdentity?this:this with
    {
        Start=orientation.Apply(Start),End=orientation.Apply(End),
        // Seen from the other face, a flange that rose toward the viewer now turns away.
        Direction=orientation.Flipped?Direction==SheetMetalBendDirection.Up?SheetMetalBendDirection.Down:SheetMetalBendDirection.Up:Direction
    };
    public void Validate()
    {
        static bool Finite(Point2d p)=>double.IsFinite(p.X)&&double.IsFinite(p.Y)&&Math.Abs(p.X)<=1e9&&Math.Abs(p.Y)<=1e9;
        if(!Finite(Start)||!Finite(End)||Length<=1e-9||!Enum.IsDefined(Direction)||AngleDegrees is not (>0 and <=180)||
           InnerRadius is not (>=0 and <=1e9)||EndInnerRadius is not (>=0 and <=1e9)||Allowance is not (>=0 and <=1e9)||KFactor is not (>=0 and <=1))
            throw CadMessage.Failure("Db.InvalidFlatPatternBend","Invalid flat pattern bend.");
    }
}

/// <summary>
/// How a flat-pattern view shows the blank: seen from its top face, or with <see cref="Flipped"/> from its bottom face (mirrored
/// left to right), then turned counter-clockwise by <see cref="QuarterTurns"/> quarter turns.
/// </summary>
public readonly record struct FlatPatternOrientation(int QuarterTurns,bool Flipped)
{
    public bool IsIdentity=>QuarterTurns==0&&!Flipped;
    public Point2d Apply(Point2d p)
    {
        double x=Flipped?-p.X:p.X,y=p.Y;
        return(QuarterTurns&3)switch{1=>new(-y,x),2=>new(-x,-y),3=>new(y,-x),_=>new(x,y)};
    }
    public double Angle(double angle)=>(Flipped?Math.PI-angle:angle)+(QuarterTurns&3)*Math.PI/2;
    /// <summary>Turned by <paramref name="quarters"/> more quarter turns counter-clockwise (negative: clockwise).</summary>
    public FlatPatternOrientation Turned(int quarters)=>this with{QuarterTurns=((QuarterTurns+quarters)%4+4)%4};
    /// <summary>Seen from the other face, mirrored about the vertical of the sheet.</summary>
    public FlatPatternOrientation Flip()=>new((4-QuarterTurns)%4,!Flipped);
    public void Validate(){if(QuarterTurns is <0 or >3)throw CadMessage.Failure("Db.InvalidFlatPatternOrientation","A flat pattern turns in quarter turns from 0 to 3.");}
}

/// <summary>
/// 2026-12-10: the developed blank of a sheet-metal body, kept by a flat-pattern view as its exact cache: the loops of its top face
/// and the centre lines of its bend regions, in the blank's own millimetres. The model keeps its folded state.
/// </summary>
public sealed record SheetMetalFlatPattern(double ThicknessMm,double KFactor,ImmutableArray<FlatPatternLoop> Loops,ImmutableArray<FlatPatternBend> Bends)
{
    public const int MaximumCurves=100000,MaximumBends=702;
    /// <summary>2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the forming tools' instances on the blank (see <see cref="FlatPatternForm"/>).</summary>
    public ImmutableArray<FlatPatternForm> Forms {get;init;}=[];
    public SheetMetalFlatPattern Oriented(FlatPatternOrientation orientation)=>orientation.IsIdentity?this:this with
    {
        Loops=[..Loops.Select(l=>l with{Curves=[..l.Curves.Select(c=>c.Transformed(orientation))]})],
        Bends=[..Bends.Select(b=>b.Transformed(orientation))],
        Forms=Forms.IsDefault?Forms:[..Forms.Select(f=>f.Transformed(orientation))]
    };
    /// <summary>The smallest box around the outline.</summary>
    public (Point2d Minimum,Point2d Maximum) Extent()
    {
        double minX=double.PositiveInfinity,minY=double.PositiveInfinity,maxX=double.NegativeInfinity,maxY=double.NegativeInfinity;
        foreach(var curve in Loops.Where(l=>l.Outer).SelectMany(l=>l.Curves))
        {
            var (a,b)=curve.Bounds();minX=Math.Min(minX,a.X);minY=Math.Min(minY,a.Y);maxX=Math.Max(maxX,b.X);maxY=Math.Max(maxY,b.Y);
        }
        return(new(minX,minY),new(maxX,maxY));
    }
    public void Validate()
    {
        if(!double.IsFinite(ThicknessMm)||ThicknessMm is <=0 or >1e6||KFactor is not (>=0 and <=1)||Loops.IsDefaultOrEmpty||Bends.IsDefault||
           Bends.Length>MaximumBends||Loops.Count(l=>l is {Outer:true})!=1||Loops.Any(l=>l is null||l.Curves.IsDefaultOrEmpty)||
           Loops.Sum(l=>l.Curves.Length)>MaximumCurves||Forms.IsDefault||Forms.Length>FlatPatternForm.MaximumForms)
            throw CadMessage.Failure("Db.InvalidFlatPattern","Invalid flat pattern.");
        foreach(var curve in Loops.SelectMany(l=>l.Curves))(curve??throw CadMessage.Failure("Db.InvalidFlatPattern","Invalid flat pattern.")).Validate();
        foreach(var bend in Bends)(bend??throw CadMessage.Failure("Db.InvalidFlatPattern","Invalid flat pattern.")).Validate();
        foreach(var form in Forms)(form??throw CadMessage.Failure("Db.InvalidFlatPattern","Invalid flat pattern.")).Validate();
    }
}

/// <summary>2026-12-10: a bend table of a flat-pattern view: one row for each bend, tagged A, B, C… on its line; top left at <see cref="PositionMm"/>.</summary>
public sealed record DrawingBendTable(Guid Id,Guid ViewId,string Name,Point2d PositionMm)
{
    public const double WidthMm=120,RowMm=7;
    public static double HeightMm(int rows)=>RowMm*(rows+2);
    public void Validate()
    {
        if(Id==Guid.Empty||ViewId==Guid.Empty||!double.IsFinite(PositionMm.X)||!double.IsFinite(PositionMm.Y))
            throw CadMessage.Failure("Db.InvalidBendTable","Invalid bend table.");
        CadGuard.Name(Name);if(Name.Length>96||Name.Any(char.IsControl))throw CadMessage.Failure("Db.InvalidBendTable","Invalid bend table.");
    }
}

/// <summary>What a size on a flat-pattern view measures.</summary>
public enum DrawingFlatSizeKind { OverallWidth,OverallHeight,Length,Horizontal,Vertical,Radius,Diameter }

/// <summary>A line of a flat-pattern view: curve <see cref="Index"/> of loop <see cref="Loop"/>, or with a negative loop the bend line <see cref="Index"/>.</summary>
public readonly record struct DrawingFlatPick(int Loop,int Index)
{
    public bool IsBend=>Loop<0;
    public static DrawingFlatPick Bend(int index)=>new(-1,index);
}

/// <summary>
/// 2026-12-10: a size on a flat-pattern view, measured on the exact developed blank (never on the folded body, never on the drawn
/// polyline): the overall width or height of the blank, or what one or two picked lines give; <see cref="TextPositionMm"/> is on paper.
/// </summary>
public sealed record DrawingFlatSize(Guid Id,Guid ViewId,DrawingFlatSizeKind Kind,DrawingFlatPick? First,DrawingFlatPick? Second,
    Point2d TextPositionMm,double Value,string? StaleReason=null)
{
    public void Validate()
    {
        bool picks=Kind switch
        {
            DrawingFlatSizeKind.OverallWidth or DrawingFlatSizeKind.OverallHeight=>First is null&&Second is null,
            DrawingFlatSizeKind.Radius or DrawingFlatSizeKind.Diameter=>First is not null&&Second is null,
            _=>First is not null&&Second is not null
        };
        if(Id==Guid.Empty||ViewId==Guid.Empty||!Enum.IsDefined(Kind)||!picks||!double.IsFinite(Value)||Value<0||
           !double.IsFinite(TextPositionMm.X)||!double.IsFinite(TextPositionMm.Y)||Math.Abs(TextPositionMm.X)>1e6||Math.Abs(TextPositionMm.Y)>1e6||
           First is {} a&&(a.Index<0||a.Loop<-1)||Second is {} b&&(b.Index<0||b.Loop<-1)||StaleReason is {Length:>2048})
            throw CadMessage.Failure("Db.InvalidFlatSize","Invalid flat pattern size.");
    }
}

/// <summary>2026-12-10: flat-pattern views of sheet-metal bodies: their lines, notes, sizes and the rules they keep.</summary>
public static class SheetMetalFlatViews
{
    /// <summary>The chord tolerance of the drawn polylines of arcs and splines, in model millimetres.</summary>
    public const double ChordMm=.005;
    public const int MaximumBendTables=16,MaximumSizes=2000;

    /// <summary>The blank as the view shows it, or null while the view has none.</summary>
    public static SheetMetalFlatPattern? Shown(TechnicalDrawingView view)=>view.FlatPattern?.Oriented(view.FlatOrientation);

    /// <summary>The lines a flat-pattern view draws: each curve of the blank as a visible line, each bend line up or down.</summary>
    public static ImmutableArray<DrawingStroke> Strokes(SheetMetalFlatPattern shown)
    {
        var strokes=ImmutableArray.CreateBuilder<DrawingStroke>();
        foreach(var curve in shown.Loops.SelectMany(l=>l.Curves))strokes.Add(CurveStroke(curve,DrawingLineKind.Sharp));
        foreach(var bend in shown.Bends)
            strokes.Add(new(bend.Direction==SheetMetalBendDirection.Up?DrawingLineKind.BendUp:DrawingLineKind.BendDown,false,[bend.Start,bend.End]));
        // 2026-12-10 (step 4): a form's footprint outline and centre mark as phantom lines, the cuts made before forming as visible lines.
        foreach(var form in shown.Forms.IsDefault?[]:shown.Forms)
        {
            foreach(var curve in form.Outline.Concat(form.Mark))strokes.Add(CurveStroke(curve,DrawingLineKind.FormOutline));
            foreach(var curve in form.Cuts)strokes.Add(CurveStroke(curve,DrawingLineKind.Sharp));
        }
        return strokes.ToImmutable();
    }
    private static DrawingStroke CurveStroke(FlatPatternCurve curve,DrawingLineKind kind)
    {
        var points=curve.Points(ChordMm).ToImmutableArray();
        if(curve.Kind==FlatPatternCurveKind.Circle)points=points.RemoveAt(points.Length-1);
        return new(kind,false,points,curve.Kind==FlatPatternCurveKind.Circle);
    }

    /// <summary>The tag of the bend at <paramref name="index"/>: A to Z, then AA, AB…</summary>
    public static string Tag(int index)=>index<26?((char)('A'+index)).ToString():Tag(index/26-1)+(char)('A'+index%26);

    private static string Number(double value,double unit)=>(Math.Abs(value*unit)<5e-7?0:value*unit).ToString("0.###",CultureInfo.InvariantCulture);
    public static double UnitScale(LengthUnit unit)=>unit switch{LengthUnit.Centimeter=>.1,LengthUnit.Meter=>.001,LengthUnit.Inch=>1/25.4,_=>1};
    public static string Caption(DrawingCaptionLanguage language,string en,string zh,string ja)=>language switch
    {DrawingCaptionLanguage.Chinese=>zh,DrawingCaptionLanguage.Japanese=>ja,_=>en};
    public static string Direction(SheetMetalBendDirection direction,DrawingCaptionLanguage language)=>direction==SheetMetalBendDirection.Up?
        Caption(language,"UP","向上","上曲げ"):Caption(language,"DOWN","向下","下曲げ");
    public static string Radius(FlatPatternBend bend,double unit=1)=>"R"+Number(bend.InnerRadius,unit)+(bend.IsConical?"–"+Number(bend.EndInnerRadius,unit):"");
    public static string Angle(FlatPatternBend bend)=>bend.AngleDegrees.ToString("0.###",CultureInfo.InvariantCulture)+"°";
    /// <summary>The note at a bend line: its direction, angle and inner radius ("UP 90° R2", "向上 90° R2").</summary>
    public static string Note(FlatPatternBend bend,DrawingCaptionLanguage language,double unit=1)=>
        $"{Direction(bend.Direction,language)} {Angle(bend)} {Radius(bend,unit)}";

    /// <summary>The bend table's rows: tag, direction, angle, inner radius, bend length and allowance, in the sheet's unit.</summary>
    public static ImmutableArray<string[]> Rows(SheetMetalFlatPattern shown,DrawingCaptionLanguage language,double unit)=>
        [..shown.Bends.Select((b,i)=>new[]{Tag(i),Direction(b.Direction,language),Angle(b),Radius(b,unit),Number(b.Length,unit),Number(b.Allowance,unit)})];
    public static string[] Headings(DrawingCaptionLanguage language)=>
        [Caption(language,"Tag","标记","記号"),Caption(language,"Direction","方向","方向"),Caption(language,"Angle","角度","角度"),
         Caption(language,"Inner R","内半径","内R"),Caption(language,"Bend length","折弯长度","曲げ長さ"),Caption(language,"BA","展开量","曲げ代")];
    public static readonly double[] ColumnsMm=[12,22,18,24,24,20];

    /// <summary>The line of the blank under <paramref name="point"/> (view millimetres) within <paramref name="reach"/>, bends before curves.</summary>
    public static DrawingFlatPick? Pick(SheetMetalFlatPattern shown,Point2d point,double reach)
    {
        DrawingFlatPick? best=null;double nearest=reach;
        for(int i=0;i<shown.Bends.Length;i++)
        {
            double d=FlatPatternCurve.Distance(FlatPatternCurve.Line(shown.Bends[i].Start,shown.Bends[i].End).Nearest(point),point);
            if(d<nearest){nearest=d;best=DrawingFlatPick.Bend(i);}
        }
        for(int l=0;l<shown.Loops.Length;l++)
            for(int c=0;c<shown.Loops[l].Curves.Length;c++)
            {
                double d=FlatPatternCurve.Distance(shown.Loops[l].Curves[c].Nearest(point),point);
                if(d<nearest){nearest=d;best=new(l,c);}
            }
        return best;
    }

    /// <summary>The curve or bend line a pick names on <paramref name="shown"/>; refused when the blank no longer has it.</summary>
    public static FlatPatternCurve Entity(SheetMetalFlatPattern shown,DrawingFlatPick pick)
    {
        if(pick.IsBend)return pick.Index<shown.Bends.Length?FlatPatternCurve.Line(shown.Bends[pick.Index].Start,shown.Bends[pick.Index].End):throw Gone();
        if(pick.Loop>=shown.Loops.Length||pick.Index>=shown.Loops[pick.Loop].Curves.Length)throw Gone();
        return shown.Loops[pick.Loop].Curves[pick.Index];
    }
    private static Exception Gone()=>CadMessage.Failure("Db.FlatSizeLineGone","The picked line of the flat pattern is gone; pick it again.");

    /// <summary>Whether a pick names a line of the same kind on both blanks (the same loop and curve count, the same kind of curve).</summary>
    public static bool SameLine(SheetMetalFlatPattern before,SheetMetalFlatPattern after,DrawingFlatPick pick)
    {
        if(pick.IsBend)return before.Bends.Length==after.Bends.Length&&pick.Index<after.Bends.Length;
        if(before.Loops.Length!=after.Loops.Length||pick.Loop>=after.Loops.Length||
           before.Loops[pick.Loop].Curves.Length!=after.Loops[pick.Loop].Curves.Length||pick.Index>=after.Loops[pick.Loop].Curves.Length)return false;
        var a=before.Loops[pick.Loop].Curves[pick.Index].Kind;var b=after.Loops[pick.Loop].Curves[pick.Index].Kind;
        return a==b||a is FlatPatternCurveKind.Arc or FlatPatternCurveKind.Circle&&b is FlatPatternCurveKind.Arc or FlatPatternCurveKind.Circle;
    }

    private static bool Square(FlatPatternCurve line,bool vertical)
    {
        double dx=Math.Abs(line.End.X-line.Start.X),dy=Math.Abs(line.End.Y-line.Start.Y),tolerance=1e-9*Math.Max(1,dx+dy);
        return vertical?dx<=tolerance:dy<=tolerance;
    }

    /// <summary>
    /// The value of <paramref name="size"/> on <paramref name="shown"/>, exactly from the blank's curves: the overall width or height of
    /// the outline; a radius or diameter of an arc or circle; the length of one line or bend line (picked twice); the distance between
    /// two parallel lines, a centre and a line, or two centres; the horizontal or vertical distance between centres and lines square to
    /// it. Anything else is refused rather than measured wrongly.
    /// </summary>
    public static double Measure(SheetMetalFlatPattern shown,DrawingFlatSize size)
    {
        switch(size.Kind)
        {
            case DrawingFlatSizeKind.OverallWidth:{var (a,b)=shown.Extent();return b.X-a.X;}
            case DrawingFlatSizeKind.OverallHeight:{var (a,b)=shown.Extent();return b.Y-a.Y;}
        }
        var first=Entity(shown,size.First!.Value);var second=size.Second is {} s?Entity(shown,s):null;
        if(first.Kind==FlatPatternCurveKind.Spline||second?.Kind==FlatPatternCurveKind.Spline)
            throw CadMessage.Failure("Db.FlatSizeFreeCurve","A size is not given on a free curve of the flat pattern; pick lines, arcs or circles.");
        if(size.Kind is DrawingFlatSizeKind.Radius or DrawingFlatSizeKind.Diameter)
            return first.IsRound?(size.Kind==DrawingFlatSizeKind.Radius?1:2)*first.Radius:
                throw CadMessage.Failure("Db.FlatSizeNeedsArc","A radius or diameter is given on an arc or circle.");
        bool same=size.First==size.Second;
        if(size.Kind==DrawingFlatSizeKind.Length)
        {
            if(same)return first.IsRound?throw CadMessage.Failure("Db.FlatSizeNeedsArc","A radius or diameter is given on an arc or circle."):
                FlatPatternCurve.Distance(first.Start,first.End);
            if(first.IsRound&&second!.IsRound)return FlatPatternCurve.Distance(first.Center,second.Center);
            if(first.IsRound||second!.IsRound)
            {
                var (point,line)=first.IsRound?(first.Center,second!):(second!.Center,first);
                return Across(line,point);
            }
            double cross=Direction(first).X*Direction(second).Y-Direction(first).Y*Direction(second).X;
            if(Math.Abs(cross)>1e-9)throw CadMessage.Failure("Db.FlatSizeLinesNotParallel","Two lines give a distance only when they are parallel.");
            return Across(first,second.Start);
        }
        bool horizontal=size.Kind==DrawingFlatSizeKind.Horizontal;
        double Along(Point2d p)=>horizontal?p.X:p.Y;
        if(same)return first.IsRound?throw CadMessage.Failure("Db.FlatSizeNeedsArc","A radius or diameter is given on an arc or circle."):
            Math.Abs(Along(first.End)-Along(first.Start));
        double Place(FlatPatternCurve c)=>c.IsRound?Along(c.Center):Square(c,horizontal)?Along(c.Start):
            throw CadMessage.Failure("Db.FlatSizeLineNotSquare","A horizontal size needs vertical lines or centres, a vertical size horizontal lines or centres.");
        return Math.Abs(Place(first)-Place(second!));
    }
    private static Point2d Direction(FlatPatternCurve line)
    {
        double dx=line.End.X-line.Start.X,dy=line.End.Y-line.Start.Y,length=double.Hypot(dx,dy);return new(dx/length,dy/length);
    }
    private static double Across(FlatPatternCurve line,Point2d point)
    {
        var d=Direction(line);return Math.Abs((point.X-line.Start.X)*d.Y-(point.Y-line.Start.Y)*d.X);
    }

    private static string ViewStale=>CadMessage.Failure("Db.FlatSizeViewStale","The flat-pattern view is stale.").Message;
    /// <summary>The value of a size on a flat-pattern view as it now is, or the reason it cannot be given.</summary>
    public static DrawingFlatSize Remeasure(TechnicalDrawingView view,DrawingFlatSize size)
    {
        if(view.StaleReason is not null||Shown(view) is not {} shown)return size with{StaleReason=ViewStale};
        try{return size with{Value=Measure(shown,size),StaleReason=null};}
        catch(CadValidationException error){return size with{StaleReason=error.Message};}
    }

    /// <summary>
    /// The sizes and bend tables of <paramref name="after"/> once its flat-pattern views were developed again: a size whose picked
    /// lines are still lines of the same kind is measured again, otherwise it is stale until it is picked again.
    /// </summary>
    public static TechnicalDrawingSheet Refresh(TechnicalDrawingSheet before,TechnicalDrawingSheet after)
    {
        if(after.FlatSizes.IsEmpty)return after;
        return after with{FlatSizes=[..after.FlatSizes.Select(size=>
        {
            var view=after.Views.FirstOrDefault(v=>v.Id==size.ViewId);var old=before.Views.FirstOrDefault(v=>v.Id==size.ViewId);
            if(view is null)return size with{StaleReason=ViewStale};
            if(old?.FlatPattern is {} was&&view.FlatPattern is {} now&&!ReferenceEquals(was,now)&&
               new[]{size.First,size.Second}.OfType<DrawingFlatPick>().Any(p=>!SameLine(was.Oriented(old.FlatOrientation),now.Oriented(view.FlatOrientation),p)))
                return size with{StaleReason=CadMessage.Failure("Db.FlatSizeLineChanged","The picked line of the flat pattern changed; pick it again.").Message};
            return Remeasure(view,size);
        })]};
    }

    /// <summary>Rules a flat-pattern view keeps (called by <see cref="TechnicalDrawingView.Validate"/>).</summary>
    public static void ValidateView(TechnicalDrawingView view)
    {
        bool bendLines=!view.Strokes.IsDefault&&view.Strokes.Any(s=>s is {Kind:DrawingLineKind.BendUp or DrawingLineKind.BendDown or DrawingLineKind.FormOutline});
        if(view.Kind!=DrawingViewKind.FlatPattern)
        {
            if(view.FlatPattern is not null||view.FlatOrientation!=default||bendLines)
                throw CadMessage.Failure("Db.FlatPatternDataNeedsFlatView","Only a flat-pattern view has a developed blank and bend lines.");
            return;
        }
        if(view.Sources.Length!=1||view.ParentView is not null||view.SectionNormal is not null||view.DetailCenter is not null||
           view.DetailRadius!=0||view.Hatching is not null||!view.BreakBoundary.IsDefaultOrEmpty||!view.Gaps.IsDefaultOrEmpty||view.AlignedToParent)
            throw CadMessage.Failure("Db.FlatPatternViewOneBody","A flat-pattern view shows one sheet-metal body by itself: no parent, cut, crop or gaps.");
        view.FlatOrientation.Validate();
        if(view.FlatPattern is null)throw CadMessage.Failure("Db.FlatPatternViewNeedsBlank","A flat-pattern view needs its developed blank.");
        view.FlatPattern.Validate();
        if(view.Strokes.Any(s=>s is {Kind:DrawingLineKind.BendUp or DrawingLineKind.BendDown}&&(s.Hidden||s.Closed||s.Points.Length!=2)))
            throw CadMessage.Failure("Db.BendLineStraightSegment","A bend line must be one visible straight segment.");
        if(view.Strokes.Any(s=>s is {Kind:DrawingLineKind.FormOutline,Hidden:true}))
            throw CadMessage.Failure("Db.FormOutlineVisible","A form outline on a flat pattern is a visible phantom line.");
    }

    /// <summary>Rules the bend tables and flat sizes of a sheet keep (called by <see cref="TechnicalDrawingSheet.Validate"/>).</summary>
    public static void ValidateSheet(TechnicalDrawingSheet sheet)
    {
        if(sheet.BendTables.IsDefault||sheet.BendTables.Length>MaximumBendTables||sheet.FlatSizes.IsDefault||sheet.FlatSizes.Length>MaximumSizes)
            throw CadMessage.Failure("Db.InvalidBendTable","Invalid bend table.");
        var ids=new HashSet<Guid>(sheet.Views.Select(v=>v.Id));
        bool Flat(Guid view)=>sheet.Views.Any(v=>v.Id==view&&v.Kind==DrawingViewKind.FlatPattern);
        var flat=sheet.Views.Where(v=>v.Kind==DrawingViewKind.FlatPattern).Select(v=>v.Id).ToHashSet();
        // Sizes and symbols of the folded model are placed from its 3D geometry, which a flat-pattern view does not draw.
        if(flat.Count>0&&(sheet.Dimensions.Any(d=>flat.Contains(d.ViewId))||sheet.DatumSymbols.Any(d=>flat.Contains(d.ViewId))||
           sheet.ControlFrames.Any(f=>flat.Contains(f.ViewId))||sheet.Balloons.Any(b=>flat.Contains(b.ViewId))||sheet.HoleTables.Any(t=>flat.Contains(t.ViewId))||
           sheet.WeldSymbols.Any(w=>flat.Contains(w.ViewId))||sheet.SurfaceFinishSymbols.Any(s=>flat.Contains(s.ViewId))||
           sheet.CentreMarks.Any(c=>flat.Contains(c.ViewId))||sheet.ModelItems.Any(m=>flat.Contains(m.ViewId))))
            throw CadMessage.Failure("Db.FlatPatternViewTools","A flat-pattern view takes only its bend table and sizes picked on its blank.");
        foreach(var table in sheet.BendTables)
        {
            (table??throw CadMessage.Failure("Db.InvalidBendTable","Invalid bend table.")).Validate();
            if(!ids.Add(table.Id))throw CadMessage.Failure("Db.DuplicateFlatPatternItem","Duplicate bend table or flat size ID.");
            if(!Flat(table.ViewId))throw CadMessage.Failure("Db.BendTableNeedsFlatView","A bend table belongs to a flat-pattern view.");
            if(table.PositionMm.X<0||table.PositionMm.Y<0||table.PositionMm.X+DrawingBendTable.WidthMm>sheet.WidthMm||table.PositionMm.Y+DrawingBendTable.HeightMm(0)>sheet.HeightMm)
                throw CadMessage.Failure("Db.BendTableFitSheet","The bend table must fit on the sheet.");
        }
        if(sheet.BendTables.Select(t=>t.ViewId).Distinct().Count()!=sheet.BendTables.Length)
            throw CadMessage.Failure("Db.OneBendTablePerView","A flat-pattern view has one bend table.");
        foreach(var size in sheet.FlatSizes)
        {
            (size??throw CadMessage.Failure("Db.InvalidFlatSize","Invalid flat pattern size.")).Validate();
            if(!ids.Add(size.Id))throw CadMessage.Failure("Db.DuplicateFlatPatternItem","Duplicate bend table or flat size ID.");
            if(!Flat(size.ViewId))throw CadMessage.Failure("Db.FlatSizeNeedsFlatView","A flat size belongs to a flat-pattern view.");
        }
    }

    /// <summary>
    /// Refuses a bend table that leaves the frame (the title block kept clear) or covers another table, a custom field or a note,
    /// with the rows its view now has; checked when the table is placed or moved.
    /// </summary>
    public static void CheckPlace(TechnicalDrawingSheet sheet,DrawingBendTable table)
    {
        var view=sheet.Views.FirstOrDefault(v=>v.Id==table.ViewId);int rows=view?.FlatPattern?.Bends.Length??0;
        var p=table.PositionMm;double width=DrawingBendTable.WidthMm,height=DrawingBendTable.HeightMm(rows);
        var m=sheet.Template?.Margins??new DrawingFrameMargins(0,0,0,0);
        if(p.X<m.Left||p.Y<m.Top||p.X+width>sheet.WidthMm-m.Right||p.Y+height>sheet.HeightMm-m.Bottom||
           sheet.Template is not null&&p.X+width>sheet.WidthMm-m.Right-180&&p.Y+height>sheet.HeightMm-m.Bottom-72)
            throw CadMessage.Failure("Db.BendTableFitInsideFrame","The bend table must fit inside the frame and outside the title block.");
        bool Overlaps(Point2d other,double w,double h)=>p.X<other.X+w-1e-8&&p.X+width>other.X+1e-8&&p.Y<other.Y+h-1e-8&&p.Y+height>other.Y+1e-8;
        if(sheet.HoleTables.Any(t=>Overlaps(t.PositionMm,150,7*(t.Rows.Length+2)))||
           sheet.BendTables.Any(t=>t.Id!=table.Id&&Overlaps(t.PositionMm,width,DrawingBendTable.HeightMm(sheet.Views.FirstOrDefault(v=>v.Id==t.ViewId)?.FlatPattern?.Bends.Length??0)))||
           sheet.Template is {} content&&(content.CustomFields.Any(f=>Overlaps(f.PositionMm,f.WidthMm,f.HeightMm))||
               content.Notes.Any(n=>Overlaps(n.PositionMm,n.WidthMm,Math.Max(8,n.Text.Split('\n').Length*4+2))))||
           sheet.PartsTablePositionMm is {} parts&&Overlaps(parts,70,7*(sheet.PartsTableRows+1)))
            throw CadMessage.Failure("Db.BendTableOverlaps","The bend table must not cover another table, a custom field or a note.");
    }
}
