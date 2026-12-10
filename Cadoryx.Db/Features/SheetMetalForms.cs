using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db.Drawings;

namespace Cadoryx.Db.Features;

/// <summary>A line, or an arc of radius <see cref="Radius"/> about <see cref="Center"/>, of a sheet section in its (u, z) plane; an arc turns counter-clockwise there when <see cref="Ccw"/>.</summary>
public readonly record struct FormSegment(Point2d Start,Point2d End,Point2d? Center=null,double Radius=0,bool Ccw=true)
{
    public bool IsArc=>Center is not null;
    public FormSegment Reversed()=>this with{Start=End,End=Start,Ccw=!Ccw};
}

/// <summary>
/// The two skins of a bent strip of sheet: <see cref="Reference"/> follows the sharp polyline given (the picked face's skin) with an arc at
/// each corner, <see cref="Offset"/> lies the thickness away on the material's side with concentric arcs; both run the same way.
/// </summary>
public sealed record SheetSection(ImmutableArray<FormSegment> Reference,ImmutableArray<FormSegment> Offset,Point2d ReferenceStart,Point2d ReferenceEnd,
    Point2d OffsetStart,Point2d OffsetEnd)
{
    /// <summary>The closed section: the reference skin, the end cap, the offset skin backwards and the start cap.</summary>
    public ImmutableArray<FormSegment> Loop()=>[..Reference,new(ReferenceEnd,OffsetEnd),..Offset.Reverse().Select(s=>s.Reversed()),new(OffsetStart,ReferenceStart)];
}

/// <summary>How a closed section becomes a solid in the instance frame (X, Y on the face, Z its outward normal): revolved a whole turn about Z
/// with u the radius in the XZ plane, or extruded along X from <see cref="FormPiece.From"/> to <see cref="FormPiece.To"/> with u along Y, or along Y with u along X.</summary>
public enum FormPieceKind{Revolved,AlongX,AlongY}
public sealed record FormPiece(FormPieceKind Kind,ImmutableArray<FormSegment> Loop,double From=0,double To=0)
{
    /// <summary>The exact volume: for a revolved section 2π times its first moment about the axis (Pappus), otherwise its area times the length.</summary>
    public double Volume
    {
        get{var (area,moment)=SheetMetalForms.Measure(Loop);return Kind==FormPieceKind.Revolved?2*Math.PI*Math.Abs(moment):Math.Abs(area)*(To-From);}
    }
}

/// <summary>
/// What one instance of a forming tool is in its own frame: the solid pieces that replace the sheet under its footprint (a circle of radius
/// <see cref="HalfX"/>, or the rectangle ±<see cref="HalfX"/> by ±<see cref="HalfY"/>, cut through the thickness), the cut lines made before
/// forming, the hole pierced before an extruded hole is formed, and the clearance it keeps from the face's outline, bends, holes and other forms.
/// </summary>
public sealed record FormShape(SheetMetalFormTool Tool,ImmutableArray<FormPiece> Pieces,bool Round,double HalfX,double HalfY,
    ImmutableArray<(Point2d From,Point2d To)> Cuts,double PierceRadius,double Clearance)
{
    /// <summary>The largest size of the footprint.</summary>
    public double Size=>2*Math.Max(HalfX,HalfY);
    /// <summary>The footprint's outline in the instance frame: a circle, or the rectangle's four sides counter-clockwise.</summary>
    public ImmutableArray<FlatPatternCurve> Outline()=>Round?[FlatPatternCurve.Circle(new(0,0),HalfX)]:
    [
        FlatPatternCurve.Line(new(-HalfX,-HalfY),new(HalfX,-HalfY)),FlatPatternCurve.Line(new(HalfX,-HalfY),new(HalfX,HalfY)),
        FlatPatternCurve.Line(new(HalfX,HalfY),new(-HalfX,HalfY)),FlatPatternCurve.Line(new(-HalfX,HalfY),new(-HalfX,-HalfY)),
    ];
    /// <summary>The centre mark: two short lines crossing at the centre along the instance's axes.</summary>
    public ImmutableArray<FlatPatternCurve> Mark()
    {
        double arm=Math.Min(5,Math.Min(HalfX,HalfY)/2);
        return [FlatPatternCurve.Line(new(-arm,0),new(arm,0)),FlatPatternCurve.Line(new(0,-arm),new(0,arm))];
    }
    /// <summary>The area of the footprint.</summary>
    public double FootprintArea=>Round?Math.PI*HalfX*HalfX:4*HalfX*HalfY;
    /// <summary>The area the footprint fills in the blank, the pierced hole left out.</summary>
    public double FlatArea=>FootprintArea-Math.PI*PierceRadius*PierceRadius;
    /// <summary>The exact volume of the formed material (the pieces do not overlap).</summary>
    public double Volume=>Pieces.Sum(p=>p.Volume);
}

/// <summary>
/// The geometry of the forming tools (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), in the frame of one instance: its origin on
/// the picked face, Z the face's outward normal, the sheet at Z from −T to 0. Each tool is a strip of sheet of thickness T bent at sharp
/// corners of a polyline drawn on the picked face's skin (<see cref="Section"/>): at each corner the skin inside the turn has the corner's
/// inner radius and the other skin that radius plus T about the same centre, so both skins stay T apart and meet the flat sheet square to it
/// at the edge of the footprint. Sizes are those of that skin's sharp corners: a dimple's diameter at its mouth and depth of its floor, an
/// extruded hole's bore and the height of its collar end, a louver's or bridge's length, width and height. Values that cannot be formed are
/// refused with the reason.
/// </summary>
public static class SheetMetalForms
{
    /// <summary>The ramp angle of a lanced bridge, from the face.</summary>
    public const double BridgeRampRadians=Math.PI/4;
    private const double Tolerance=1e-9;
    private static string N(double value)=>value.ToString("0.###",CultureInfo.InvariantCulture);
    private static Point2d Add(Point2d p,double x,double y)=>new(p.X+x,p.Y+y);
    private static (double X,double Y) Left((double X,double Y) d)=>(-d.Y,d.X);

    /// <summary>The length from a sharp corner to where its arc meets the straight sides: the reference skin's radius times tan(φ/2), φ the turn.</summary>
    public static double TangentLength(double turnRadians,bool turnsLeft,double innerRadius,double t,bool materialLeft)=>
        (turnsLeft!=materialLeft?innerRadius:innerRadius+t)*Math.Tan(Math.Abs(turnRadians)/2);

    /// <summary>
    /// The skins of a strip of thickness <paramref name="t"/> whose reference skin follows the sharp polyline <paramref name="points"/> with the
    /// inner radius <paramref name="radii"/>[i] at corner i (the first and last values are not used); the material lies left of the polyline's
    /// direction when <paramref name="materialLeft"/>. Refused when the arcs of two corners would overlap.
    /// </summary>
    public static SheetSection Section(IReadOnlyList<Point2d> points,IReadOnlyList<double> radii,double t,bool materialLeft)
    {
        int n=points.Count;
        if(n<2||radii.Count!=n||!(t>0))throw new ArgumentException("A sheet section needs two points or more, a radius at each and a positive thickness.");
        var d=new (double X,double Y)[n-1];var length=new double[n-1];
        for(int k=0;k<n-1;k++)
        {
            double dx=points[k+1].X-points[k].X,dy=points[k+1].Y-points[k].Y;length[k]=Math.Sqrt(dx*dx+dy*dy);
            if(length[k]<=Tolerance)throw new ArgumentException("A sheet section has two points at the same place.");
            d[k]=(dx/length[k],dy/length[k]);
        }
        (double X,double Y) Material(int k)=>materialLeft?Left(d[k]):(-Left(d[k]).X,-Left(d[k]).Y);
        var tin=new Point2d[n];var tout=new Point2d[n];var center=new Point2d?[n];var refRadius=new double[n];var offRadius=new double[n];var ccw=new bool[n];var tau=new double[n];
        tin[0]=tout[0]=points[0];tin[n-1]=tout[n-1]=points[n-1];
        for(int i=1;i<n-1;i++)
        {
            var a=d[i-1];var b=d[i];double cross=a.X*b.Y-a.Y*b.X,dot=a.X*b.X+a.Y*b.Y,turn=Math.Atan2(Math.Abs(cross),dot);
            if(turn<1e-12){tin[i]=tout[i]=points[i];continue;}
            if(radii[i]<0||!double.IsFinite(radii[i]))throw new ArgumentException("A corner radius must be finite and not negative.");
            bool left=cross>0,inner=left!=materialLeft;
            refRadius[i]=inner?radii[i]:radii[i]+t;offRadius[i]=inner?radii[i]+t:radii[i];ccw[i]=left;
            tau[i]=refRadius[i]*Math.Tan(turn/2);
            tin[i]=Add(points[i],-a.X*tau[i],-a.Y*tau[i]);tout[i]=Add(points[i],b.X*tau[i],b.Y*tau[i]);
            (double X,double Y) toward=left?Left(a):(-Left(a).X,-Left(a).Y);
            center[i]=Add(tin[i],toward.X*refRadius[i],toward.Y*refRadius[i]);
        }
        for(int k=0;k<n-1;k++)
            if(length[k]-tau[k]-tau[k+1]<-1e-9)
                throw CadMessage.Failure("Db.SheetMetalFormRadiiTooLarge","The bend radii of the form do not fit its size; use smaller radii or a larger form.");
        var reference=ImmutableArray.CreateBuilder<FormSegment>();var offset=ImmutableArray.CreateBuilder<FormSegment>();
        Point2d Shift(Point2d p,int k){var m=Material(k);return Add(p,m.X*t,m.Y*t);}
        for(int k=0;k<n-1;k++)
        {
            Point2d from=tout[k],to=tin[k+1];
            if(FlatPatternCurve.Distance(from,to)>Tolerance)reference.Add(new(from,to));
            var offFrom=Shift(from,k);var offTo=Shift(to,k);
            if(FlatPatternCurve.Distance(offFrom,offTo)>Tolerance)offset.Add(new(offFrom,offTo));
            int i=k+1;
            if(i<n-1&&center[i] is {} c)
            {
                if(refRadius[i]>Tolerance)reference.Add(new(tin[i],tout[i],c,refRadius[i],ccw[i]));
                if(offRadius[i]>Tolerance)offset.Add(new(Shift(tin[i],i-1),Shift(tout[i],i),c,offRadius[i],ccw[i]));
            }
        }
        return new(reference.ToImmutable(),offset.ToImmutable(),points[0],points[n-1],Shift(points[0],0),Shift(points[n-1],n-2));
    }

    /// <summary>
    /// The diameter of the hole pierced in the blank before an extruded hole is formed. The flat ring from the pierced hole's edge to the
    /// footprint's edge (radius r_f = d/2 + T + R) becomes the collar's bend and straight wall, measured on the neutral line:
    /// D_p = 2·r_f − 2·(BA + L), with the bend allowance BA = (π/2)·(R + K·T) and the straight length L = h − R − T going down
    /// (the collar's bore is the picked skin) or L = h − R going up (its bore is the other skin). So D_p = d + 4T + 4R − π(R + K·T) − 2h
    /// down and d + 2T + 4R − π(R + K·T) − 2h up; d is the bore, h the collar's height from the picked face, R the bend radius, K the K-factor.
    /// </summary>
    public static double PierceDiameter(double bore,double height,double t,double bendRadius,double kFactor,bool down)
    {
        double footprint=bore/2+t+bendRadius,straight=height-bendRadius-(down?t:0),allowance=Math.PI/2*(bendRadius+kFactor*t);
        return 2*footprint-2*(allowance+straight);
    }

    /// <summary>
    /// The signed area of a closed loop of lines and arcs in (u, z) and its first moment ∬u dA, by Green's theorem: A = ½∮(u dz − z du)
    /// and ∬u dA = ½∮u² dz, integrated exactly along each line and arc. Both are positive for a counter-clockwise loop.
    /// </summary>
    public static (double Area,double Moment) Measure(IEnumerable<FormSegment> loop)
    {
        double area=0,moment=0;
        foreach(var s in loop)
        {
            if(!s.IsArc)
            {
                double u0=s.Start.X,z0=s.Start.Y,u1=s.End.X,z1=s.End.Y;
                area+=(u0*z1-u1*z0)/2;moment+=(z1-z0)*(u0*u0+u0*u1+u1*u1)/6;continue;
            }
            var c=s.Center!.Value;double r=s.Radius;
            double from=Math.Atan2(s.Start.Y-c.Y,s.Start.X-c.X),to=Math.Atan2(s.End.Y-c.Y,s.End.X-c.X);
            double sweep=s.Ccw?to-from:from-to;sweep=(sweep%Math.Tau+Math.Tau)%Math.Tau;if(sweep<1e-15)sweep=Math.Tau;
            double end=from+(s.Ccw?sweep:-sweep);
            double A(double p)=>c.X*r*Math.Sin(p)-c.Y*r*Math.Cos(p)+r*r*p;
            double M(double p){double sin=Math.Sin(p);return c.X*c.X*r*sin+2*c.X*r*r*(p/2+Math.Sin(2*p)/4)+r*r*r*(sin-sin*sin*sin/3);}
            area+=(A(end)-A(from))/2;moment+=(M(end)-M(from))/2;
        }
        return (area,moment);
    }

    /// <summary>The clearance an instance keeps from the face's outline, bends, holes and other forms: twice the thickness and a tenth of its size.</summary>
    public static double ClearanceOf(double size,double t)=>2*t+size/10;

    /// <summary>The tool's shape in the instance frame for a sheet of thickness <paramref name="t"/>; refused with the reason when it cannot be formed.</summary>
    public static FormShape Shape(SheetMetalFormRecipe recipe,double t)
    {
        recipe.Validate();CadGuard.Positive(t);
        bool down=recipe.Direction==SheetMetalBendDirection.Down;double sign=down?-1:1;
        switch(recipe.Tool)
        {
            case SheetMetalFormTool.Dimple:
            {
                double r=recipe.Diameter/2,h=recipe.Height,draft=recipe.DraftAngleRadians;
                double floor=r-h*Math.Tan(draft);
                if(floor<=1e-9)throw CadMessage.Failure("Db.SheetMetalFormDimpleNoFloor",
                    $"The dimple's side reaches its axis: at ⌀{N(recipe.Diameter)} mm a depth of {N(h)} mm needs a side draft of less than {N(Math.Atan(r/h)*180/Math.PI)}°.",
                    N(recipe.Diameter),N(h),N(Math.Atan(r/h)*180/Math.PI));
                // The mouth turns from the face (−u) down or up into the side: a right turn going up, left going down; the material is on the left.
                double rim=r+TangentLength(Math.PI/2-draft,down,recipe.DieRadius,t,true);
                if(floor-TangentLength(Math.PI/2-draft,!down,recipe.PunchRadius,t,true)<=1e-6)
                    throw CadMessage.Failure("Db.SheetMetalFormRadiiTooLarge","The bend radii of the form do not fit its size; use smaller radii or a larger form.");
                var section=Section([new(rim,0),new(r,0),new(floor,sign*h),new(0,sign*h)],[0,recipe.DieRadius,recipe.PunchRadius,0],t,true);
                return new(recipe.Tool,[new(FormPieceKind.Revolved,section.Loop())],true,rim,rim,[],0,ClearanceOf(2*rim,t));
            }
            case SheetMetalFormTool.ExtrudedHole:
            {
                double rho=recipe.BendRadius,h=recipe.Height;
                // Going down the picked skin is the bore and the outer skin of the bend; going up the other skin is the bore.
                double wall=down?recipe.Diameter/2:recipe.Diameter/2+t,rim=wall+(down?rho+t:rho);
                if(h<rim-wall-1e-9)throw CadMessage.Failure("Db.SheetMetalFormCollarTooLow",
                    $"The collar of the extruded hole must be at least {N(rim-wall)} mm high (its bend radius, and going down the sheet thickness too).",N(rim-wall));
                double pierce=PierceDiameter(recipe.Diameter,h,t,rho,recipe.KFactor,down);
                if(pierce<=1e-6)throw CadMessage.Failure("Db.SheetMetalFormNoPierce",
                    $"The collar is too high for the hole: the hole pierced before forming would be ⌀{N(pierce)} mm; make the collar lower or the hole wider.",N(pierce));
                var section=Section([new(rim,0),new(wall,0),new(wall,sign*h)],[0,rho,0],t,true);
                return new(recipe.Tool,[new(FormPieceKind.Revolved,section.Loop())],true,rim,rim,[],pierce/2,ClearanceOf(2*rim,t));
            }
            case SheetMetalFormTool.Louver:
            {
                double length=recipe.Length,width=recipe.Width,h=recipe.Height,rho=recipe.BendRadius;
                if(h<=t+1e-9)throw CadMessage.Failure("Db.SheetMetalFormOpeningTooLow",$"The opening height must be more than the sheet thickness ({N(t)} mm).",N(t));
                if(length<=4*t)throw CadMessage.Failure("Db.SheetMetalFormLouverTooShort",
                    $"The louver must be longer than four times the sheet thickness ({N(4*t)} mm), so that its closed ends leave an opening.",N(4*t));
                // The tongue runs from the back (u = W/2) to the front, where its picked skin reaches the height H and its end lies on
                // u = −W/2 (a raised tongue's end leans back by T·sin θ). Its angle θ is the smallest where (W − s − ρ·tan(θ/2))·tan θ = H,
                // ρ the picked skin's radius at the back bend and s = T·sin θ going up, 0 going down.
                double rhoRef=down?rho+t:rho;
                double Lean(double a)=>down?0:t*Math.Sin(a);
                double F(double a)=>(width-Lean(a)-rhoRef*Math.Tan(a/2))*Math.Tan(a)-h;
                double top=0,highest=double.NegativeInfinity;
                for(int i=1;i<=4000;i++){double a=i*(Math.PI/2)/4001;double value=F(a);if(value>highest){highest=value;top=a;}}
                if(highest<=0)throw CadMessage.Failure("Db.SheetMetalFormLouverTooNarrow","The louver is too narrow for its opening height and bend radius; make it wider or lower.");
                double lo=0,hi=top;for(int i=0;i<200;i++){double mid=(lo+hi)/2;if(F(mid)<0)lo=mid;else hi=mid;}
                double angle=(lo+hi)/2,tau=rhoRef*Math.Tan(angle/2);
                Point2d back=new(width/2,0),corner=new(width/2-tau,0),front=new(-width/2+Lean(angle),sign*h);
                var section=Section([back,corner,front],[0,rho,0],t,true);
                // Each end is closed by a web of thickness T: the tongue's section and what lies between it and the sheet.
                ImmutableArray<FormSegment> web=down?
                    [..section.Offset,new(section.OffsetEnd,section.ReferenceEnd),new(section.ReferenceEnd,new(-width/2,0)),new(new(-width/2,0),back),new(back,section.OffsetStart)]:
                    [..section.Reference,new(section.ReferenceEnd,section.OffsetEnd),new(section.OffsetEnd,new(-width/2,-t)),new(new(-width/2,-t),new(width/2,-t)),new(new(width/2,-t),back)];
                double end=length/2;
                return new(recipe.Tool,[new(FormPieceKind.AlongX,section.Loop(),-end+t,end-t),new(FormPieceKind.AlongX,web,-end,-end+t),new(FormPieceKind.AlongX,web,end-t,end)],
                    false,end,width/2,[(new(-end+t,-width/2),new(end-t,-width/2))],0,ClearanceOf(Math.Max(length,width),t));
            }
            case SheetMetalFormTool.LancedBridge:
            {
                double length=recipe.Length,width=recipe.Width,h=recipe.Height,rho=recipe.BendRadius,ramp=BridgeRampRadians;
                if(h<=t+1e-9)throw CadMessage.Failure("Db.SheetMetalFormOpeningTooLow",$"The opening height must be more than the sheet thickness ({N(t)} mm).",N(t));
                // Along +u the material is on the right; the first bend turns left going up, right going down.
                double first=TangentLength(ramp,!down,rho,t,false),second=TangentLength(ramp,down,rho,t,false),run=h/Math.Tan(ramp);
                double needed=2*(first+run+second);
                if(length<needed-1e-9)throw CadMessage.Failure("Db.SheetMetalFormBridgeTooShort",
                    $"The bridge is too short for its height and bend radius: its ramps and bends need {N(needed)} mm; make it longer or lower.",N(needed));
                double end=length/2;
                var section=Section([new(-end,0),new(-end+first,0),new(-end+first+run,sign*h),new(end-first-run,sign*h),new(end-first,0),new(end,0)],[0,rho,rho,rho,rho,0],t,false);
                return new(recipe.Tool,[new(FormPieceKind.AlongY,section.Loop(),-width/2,width/2)],false,end,width/2,
                    [(new(-end,-width/2),new(end,-width/2)),(new(-end,width/2),new(end,width/2))],0,ClearanceOf(Math.Max(length,width),t));
            }
            default:throw CadMessage.Failure("Db.SheetMetalFormUnknownTool","Unknown forming tool.");
        }
    }
}
