using System.Collections.Immutable;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>
/// <see cref="Auxiliary"/> looks along its own direction (stored in SectionNormal) without cutting, as auxiliary views elsewhere.
/// <see cref="BrokenOut"/> (appended, as files store the number): a view along <c>SectionNormal</c> with the material inside a circle
/// (<c>DetailCenter</c>, <c>DetailRadius</c>, in projected millimetres) or inside the polygon <c>BreakBoundary</c> when it has one,
/// cut away down to the plane at <c>SectionOffsetMm</c>, its cut face hatched.
/// </summary>
public enum DrawingViewKind { Front,Top,Right,Isometric,Section,Detail,Auxiliary,BrokenOut }
public enum DrawingLineKind { Sharp,Smooth,Sewn,Outline,Isoparameter,SectionHatch }
/// <summary>Horizontal and vertical sizes and ordinates are measured along the axes of their view.</summary>
public enum DrawingMeasureKind { Length,Angle,Radius,Diameter,Horizontal,Vertical,OrdinateX,OrdinateY }
public enum DrawingStandard { ISO,GB,ASME }

/// <summary>Persisted 2D geometry is a cache. Source identity, not the polyline order, controls refresh.</summary>
public sealed record DrawingStroke(DrawingLineKind Kind,bool Hidden,ImmutableArray<Point2d> Points,bool Closed=false)
{
    public void Validate()
    {
        if(!Enum.IsDefined(Kind)||Points.IsDefault||Points.Length is <2 or >4096||
           Points.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Y)||Math.Abs(p.X)>1e9||Math.Abs(p.Y)>1e9))
            throw new CadValidationException("Invalid drawing polyline.");
        if(Kind==DrawingLineKind.SectionHatch&&(Hidden||Closed||Points.Length!=2))
            throw new CadValidationException("A section hatch must be one visible straight segment.");
    }
}

public sealed record DrawingSource(OccurrencePath Path,BodyId Body,FeatureId? Feature,
    GeometryRevisionId Revision,AssetId Asset,RigidTransform3d WorldTransform)
{
    public void Validate(DocumentId document)
    {
        if(Path is null||Path.DocumentId!=document||Path.Slots.Length is <1 or >128)
            throw new CadValidationException("Invalid drawing occurrence path.");
        CadGuard.Id(Body);CadGuard.Id(Revision);Asset.Validate();WorldTransform.Validate();
        if(Feature is {} feature)CadGuard.Id(feature);
    }
}

public sealed record TechnicalDrawingView(Guid Id,string Name,DrawingViewKind Kind,Guid? ParentView,
    Point2d CenterMm,double Scale,ImmutableArray<DrawingSource> Sources,
    ImmutableArray<DrawingStroke> Strokes,string? StaleReason=null,
    Vector3d? SectionNormal=null,double SectionOffsetMm=0)
{
    /// <summary>Detail coordinates and radius are in the parent projection's model units.</summary>
    public Point2d? DetailCenter {get;init;}
    public double DetailRadius {get;init;}
    public DrawingSectionHatching? Hatching {get;init;}
    /// <summary>
    /// A broken-out view's break outline as a closed polygon in projected millimetres (3 to 256 corners, not crossing itself);
    /// empty for the circle of <c>DetailCenter</c> and <c>DetailRadius</c>, which then only describe the polygon's extent.
    /// </summary>
    public ImmutableArray<Point2d> BreakBoundary {get;init;}=[];
    public const int MaximumBreakCorners=256;
    /// <summary>Stretches of the projection left out of the drawing (an interrupted view); sizes are unaffected.</summary>
    public ImmutableArray<DrawingViewGap> Gaps {get;init;}=[];

    /// <summary>Rejects a break polygon that is too small, too large, not finite or crossing itself.</summary>
    public static void ValidateBreakBoundary(IReadOnlyList<Point2d> corners)
    {
        if(corners.Count is <3 or >MaximumBreakCorners||corners.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Y)||Math.Abs(p.X)>1e9||Math.Abs(p.Y)>1e9))
            throw new CadValidationException("A break outline needs 3 to 256 finite corners.");
        double area=0;
        for(int i=0;i<corners.Count;i++){var a=corners[i];var b=corners[(i+1)%corners.Count];area+=a.X*b.Y-b.X*a.Y;}
        if(Math.Abs(area)/2<1e-6)throw new CadValidationException("The break outline encloses no area.");
        int n=corners.Count;
        double size=Math.Max(1,corners.Max(p=>Math.Max(Math.Abs(p.X),Math.Abs(p.Y))));double eps=1e-9*size;
        double Cross(Point2d o,Point2d a,Point2d b)=>(a.X-o.X)*(b.Y-o.Y)-(a.Y-o.Y)*(b.X-o.X);
        int Side(Point2d o,Point2d a,Point2d b){double c=Cross(o,a,b);return Math.Abs(c)<=eps*size?0:Math.Sign(c);}
        bool Within(Point2d a,Point2d b,Point2d p)=>
            Math.Min(a.X,b.X)-eps<=p.X&&p.X<=Math.Max(a.X,b.X)+eps&&Math.Min(a.Y,b.Y)-eps<=p.Y&&p.Y<=Math.Max(a.Y,b.Y)+eps;
        // Any contact counts, touching included: a corner lying on another edge or edges overlapping make no valid face.
        bool Meet(Point2d p,Point2d q,Point2d r,Point2d s)
        {
            int d1=Side(p,q,r),d2=Side(p,q,s),d3=Side(r,s,p),d4=Side(r,s,q);
            if(d1*d2<0&&d3*d4<0)return true;
            return d1==0&&Within(p,q,r)||d2==0&&Within(p,q,s)||d3==0&&Within(r,s,p)||d4==0&&Within(r,s,q);
        }
        for(int i=0;i<n;i++)
        {
            var (a,b,c)=(corners[i],corners[(i+1)%n],corners[(i+2)%n]);
            if(double.Hypot(b.X-a.X,b.Y-a.Y)<=eps)throw new CadValidationException("The break outline repeats a corner.");
            // Neighbours share only their corner: turning straight back along the same line overlaps them.
            if(Side(a,b,c)==0&&(c.X-b.X)*(b.X-a.X)+(c.Y-b.Y)*(b.Y-a.Y)<0)throw new CadValidationException("The break outline crosses itself.");
            for(int j=i+2;j<n;j++)
            {
                if(i==0&&j==n-1)continue; // The last edge neighbours the first.
                if(Meet(a,b,corners[j],corners[(j+1)%n]))throw new CadValidationException("The break outline crosses itself.");
            }
        }
    }

    /// <summary>
    /// Reads typed corners "x,y; x,y; x,y" (invariant numbers; spaces may stand for the comma). Blank text means no outline
    /// (the circle) and returns null; anything else that is not a valid outline is refused.
    /// </summary>
    public static ImmutableArray<Point2d>? ParseBreakOutline(string? text)
    {
        if(string.IsNullOrWhiteSpace(text))return null;
        var corners=new List<Point2d>();
        foreach(var item in text.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var parts=item.Split([',',' ','\t'],StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length!=2||!double.TryParse(parts[0],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var x)||
               !double.TryParse(parts[1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var y))
                throw new CadValidationException("Write the break outline as x,y; x,y; x,y.");
            corners.Add(new(x,y));
        }
        ValidateBreakBoundary(corners);return[..corners];
    }

    /// <summary>The centre and reach of a break polygon, stored in <c>DetailCenter</c> and <c>DetailRadius</c>.</summary>
    public static (Point2d Center,double Radius) BreakExtent(IReadOnlyList<Point2d> corners)
    {
        var center=new Point2d((corners.Min(p=>p.X)+corners.Max(p=>p.X))/2,(corners.Min(p=>p.Y)+corners.Max(p=>p.Y))/2);
        return(center,Math.Max(0.001,corners.Max(p=>double.Hypot(p.X-center.X,p.Y-center.Y))));
    }

    public void Validate(DocumentId document)
    {
        if(Gaps.IsDefault)throw new CadValidationException("Invalid drawing view gaps.");
        if(!Gaps.IsEmpty)
        {
            if(Kind is DrawingViewKind.Detail or DrawingViewKind.Isometric)throw new CadValidationException("A detail or pictorial view cannot be interrupted.");
            DrawingViewGap.Validate(Gaps,Scale);
        }
        if(BreakBoundary.IsDefault)throw new CadValidationException("Invalid drawing view.");
        if(!BreakBoundary.IsEmpty)
        {
            if(Kind!=DrawingViewKind.BrokenOut)throw new CadValidationException("Only a broken-out view has a break outline.");
            ValidateBreakBoundary(BreakBoundary);
        }
        if(Id==Guid.Empty||!Enum.IsDefined(Kind)||ParentView==Id||
           !double.IsFinite(CenterMm.X)||!double.IsFinite(CenterMm.Y)||
           !double.IsFinite(Scale)||Scale is <0.0001 or >10000||
           Sources.IsDefaultOrEmpty||Sources.Length>256||Strokes.IsDefault||Strokes.Length>100000||
           !double.IsFinite(SectionOffsetMm)||Math.Abs(SectionOffsetMm)>1e9||
           !double.IsFinite(DetailRadius))
            throw new CadValidationException("Invalid drawing view.");
        if(StaleReason is {Length:>2048})throw new CadValidationException("Drawing diagnostic is too long.");
        CadGuard.Name(Name);
        if(Hatching is not null)
        {
            if(Kind is not (DrawingViewKind.Section or DrawingViewKind.BrokenOut))throw new CadValidationException("Only a base section view owns hatch settings.");
            Hatching.Validate();
        }
        if(Kind is DrawingViewKind.Section or DrawingViewKind.Auxiliary or DrawingViewKind.BrokenOut)
        {
            if(SectionNormal is not {} normal||Math.Abs(normal.Length-1)>1e-8)
                throw new CadValidationException(Kind==DrawingViewKind.Section?"A section view needs a unit cutting normal.":"An auxiliary or broken-out view needs a unit viewing direction.");
            normal.Validate();
            if(Kind==DrawingViewKind.Auxiliary&&SectionOffsetMm!=0)throw new CadValidationException("An auxiliary view does not cut the model.");
        }
        else if(SectionNormal is not null)throw new CadValidationException("Only section and auxiliary views may have a direction.");
        if(Kind is DrawingViewKind.Detail or DrawingViewKind.BrokenOut)
        {
            if(Kind==DrawingViewKind.Detail&&ParentView is null||DetailCenter is not {} focus||
               !double.IsFinite(focus.X)||!double.IsFinite(focus.Y)||
               Math.Abs(focus.X)>1e9||Math.Abs(focus.Y)>1e9||DetailRadius is <0.001 or >1e9)
                throw new CadValidationException("A detail view needs a parent and a finite crop circle.");
        }
        else if(DetailCenter is not null||DetailRadius!=0)
            throw new CadValidationException("Only detail views may have a crop circle.");
        foreach(var source in Sources)
        {
            if(source is null)throw new CadValidationException("Null drawing source.");
            source.Validate(document);
        }
        if(Sources.Select(s=>(s.Path,s.Body)).Distinct().Count()!=Sources.Length)
            throw new CadValidationException("Duplicate drawing source.");
        foreach(var line in Strokes)line.Validate();
        if(Kind is not (DrawingViewKind.Section or DrawingViewKind.Detail or DrawingViewKind.BrokenOut)&&
            Strokes.Any(line=>line.Kind==DrawingLineKind.SectionHatch))
            throw new CadValidationException("Section hatching needs a section view or its detail view.");
    }
}

/// <summary>Dimensions use exact analytic BRep evidence; cached values are checked on refresh.</summary>
public sealed record TechnicalDrawingDimension(Guid Id,Guid ViewId,DrawingMeasureKind Kind,
    AssemblyDatumReference First,AssemblyDatumReference? Second,Point2d TextPositionMm,
    double Value,uint Argb=0xFF202020,string? StaleReason=null)
{
    public double UpperTolerance {get;init;}
    public double LowerTolerance {get;init;}
    /// <summary>On a diameter of a hole: the hole proved on the current solid, written as a hole callout (through or depth,
    /// counterbore, countersink, thread) instead of the bare diameter.</summary>
    public DrawingHoleEvidence? Hole {get;init;}
    /// <summary>On the angle of a chamfer to its neighbouring face: also give the chamfer's length along that face ("2 x 45 deg"),
    /// measured on the drawn view.</summary>
    public bool Chamfer {get;init;}
    /// <summary>An ISO 286 class (H7, g6) or fit (H7/g6) instead of the plain tolerances.</summary>
    public string? Fit {get;init;}
    public void Validate(DocumentId document)
    {
        if(Fit is {} fit)
        {
            if(Kind is not (DrawingMeasureKind.Diameter or DrawingMeasureKind.Length or DrawingMeasureKind.Horizontal or DrawingMeasureKind.Vertical)||UpperTolerance!=0||LowerTolerance!=0)
                throw new CadValidationException("A fit belongs to a size without other tolerances.");
            if(StaleReason is null&&Value>0)IsoFits.Validate(fit,Value);
        }
        if(Id==Guid.Empty||ViewId==Guid.Empty||!Enum.IsDefined(Kind)||
           !double.IsFinite(TextPositionMm.X)||!double.IsFinite(TextPositionMm.Y)||
           !double.IsFinite(Value)||Value<0&&!DrawingLinearDimensions.IsOrdinate(Kind)||Math.Abs(Value)>1e9||
           !double.IsFinite(UpperTolerance)||!double.IsFinite(LowerTolerance)||
           UpperTolerance is <0 or >1e6||LowerTolerance is <0 or >1e6||
           (Kind is DrawingMeasureKind.Length or DrawingMeasureKind.Angle||DrawingLinearDimensions.IsDirectional(Kind))&&Second is null||
           First is null||Kind is DrawingMeasureKind.Radius or DrawingMeasureKind.Diameter && First.RadiusMm<=0||
           // A cone has no single size or point to dimension; a sphere has no direction to measure an angle from.
           First.Geometry==Cadoryx.Db.Assemblies.AssemblyDatumGeometry.ConeFace||Second?.Geometry==Cadoryx.Db.Assemblies.AssemblyDatumGeometry.ConeFace||
           First.Geometry==Cadoryx.Db.Assemblies.AssemblyDatumGeometry.TorusFace||Second?.Geometry==Cadoryx.Db.Assemblies.AssemblyDatumGeometry.TorusFace||
           Kind==DrawingMeasureKind.Angle&&(First.Geometry==Cadoryx.Db.Assemblies.AssemblyDatumGeometry.SphereFace||Second?.Geometry==Cadoryx.Db.Assemblies.AssemblyDatumGeometry.SphereFace))
            throw new CadValidationException("Invalid drawing dimension.");
        if(StaleReason is {Length:>2048})throw new CadValidationException("Dimension diagnostic is too long.");
        First.Validate(document);Second?.Validate(document);
        if(Chamfer&&Kind!=DrawingMeasureKind.Angle)throw new CadValidationException("Only an angle dimension gives a chamfer length.");
        if(Hole is {} hole)
        {
            hole.Validate(document);
            if(Kind!=DrawingMeasureKind.Diameter||!hole.Source.Path.Equals(First.Path)||hole.Source.BodyId!=First.BodyId||
               hole.Source.FullTopologyIndex!=First.FullTopologyIndex||hole.Source.Revision!=First.Revision||Math.Abs(hole.DiameterMm-2*First.RadiusMm)>1e-6)
                throw new CadValidationException("A hole callout belongs to the diameter of the same hole wall.");
        }
    }
}

public sealed record TechnicalDrawingSheet(Guid Id,string Name,double WidthMm,double HeightMm,
    LengthUnit Unit,ImmutableArray<TechnicalDrawingView> Views,
    ImmutableArray<TechnicalDrawingDimension> Dimensions,string Title="",string? Author=null)
{
    public DrawingStandard Standard {get;init;}=DrawingStandard.ISO;
    public DrawingSheetTemplate? Template {get;init;}
    public ImmutableArray<DrawingDatumSymbol> DatumSymbols {get;init;}=[];
    public ImmutableArray<DrawingFeatureControlFrame> ControlFrames {get;init;}=[];
    public ImmutableArray<DrawingAssemblyBalloon> Balloons {get;init;}=[];
    public ImmutableArray<DrawingHoleTable> HoleTables {get;init;}=[];
    public ImmutableArray<DrawingWeldSymbol> WeldSymbols {get;init;}=[];
    public ImmutableArray<DrawingSurfaceFinishSymbol> SurfaceFinishSymbols {get;init;}=[];
    public Point2d? PartsTablePositionMm {get;init;}
    public ImmutableArray<DrawingCentreMark> CentreMarks {get;init;}=[];
    public ImmutableArray<DrawingRevision> Revisions {get;init;}=[];
    /// <summary>Top left of the revision table; shown when there are revisions.</summary>
    public Point2d? RevisionTablePositionMm {get;init;}
    public const double RevisionTableWidthMm=120;
    public double RevisionTableHeightMm=>6*(Revisions.Length+1);
    public static TechnicalDrawingSheet A4Landscape(string name)=>
        new(Guid.NewGuid(),name,297,210,LengthUnit.Millimeter,[],[],name);

    public void Validate(DocumentId document)
    {
        if(Id==Guid.Empty||!double.IsFinite(WidthMm)||!double.IsFinite(HeightMm)||
           WidthMm is <50 or >2000||HeightMm is <50 or >2000||!Enum.IsDefined(Unit)||
           Views.IsDefault||Views.Length>128||Dimensions.IsDefault||Dimensions.Length>10000||
           !Enum.IsDefined(Standard))
            throw new CadValidationException("Invalid drawing sheet.");
        CadGuard.Name(Name);CadGuard.Name(Title);
        Template?.Validate(WidthMm,HeightMm);
        if(Template is not null&&(Title.Length>96||Title.Any(char.IsControl)||Author is {Length:>28}))
            throw new CadValidationException("Manufacturing title is limited to 96 printable characters and author to 28.");
        if(Author is {Length:>256})throw new CadValidationException("Drawing author is too long.");
        var ids=new HashSet<Guid>();
        foreach(var view in Views)
        {view.Validate(document);if(!ids.Add(view.Id))throw new CadValidationException("Duplicate drawing view ID.");}
        foreach(var view in Views)if(view.ParentView is {} parent&&(!ids.Contains(parent)||parent==view.Id))
            throw new CadValidationException("Drawing parent view is missing.");
        foreach(var view in Views.Where(v=>v.Kind==DrawingViewKind.Detail))
        {
            var parent=Views.Single(v=>v.Id==view.ParentView);
            if(parent.Kind is not (DrawingViewKind.Section or DrawingViewKind.BrokenOut)&&view.Strokes.Any(s=>s.Kind==DrawingLineKind.SectionHatch))
                throw new CadValidationException("A hatched detail must belong to a section view.");
            if(parent.Kind==DrawingViewKind.Detail||parent.Sources.Length!=view.Sources.Length||
               parent.Sources.Where((source,index)=>
                   !source.Path.Equals(view.Sources[index].Path)||source.Body!=view.Sources[index].Body||
                   source.Feature!=view.Sources[index].Feature||source.Revision!=view.Sources[index].Revision||
                   source.Asset!=view.Sources[index].Asset||source.WorldTransform!=view.Sources[index].WorldTransform).Any())
                throw new CadValidationException("A detail view must share its parent projection sources.");
        }
        if(Views.Any(view=>ParentCycle(view.Id)))throw new CadValidationException("Drawing view hierarchy is cyclic.");
        var dimensions=new HashSet<Guid>();
        foreach(var dimension in Dimensions)
        {
            dimension.Validate(document);
            if(!dimensions.Add(dimension.Id)||!ids.Contains(dimension.ViewId))
                throw new CadValidationException("Invalid drawing dimension owner.");
        }
        if(DatumSymbols.IsDefault||ControlFrames.IsDefault||Balloons.IsDefault||HoleTables.IsDefault||
           DatumSymbols.Length>256||ControlFrames.Length>512||Balloons.Length>512||HoleTables.Length>16)
            throw new CadValidationException("Invalid manufacturing annotation arrays.");
        var annotationIds=new HashSet<Guid>();
        void Owner(Guid id,Guid view)
        {
            if(!annotationIds.Add(id)||!ids.Contains(view))throw new CadValidationException("Invalid manufacturing annotation owner or duplicate ID.");
        }
        foreach(var datum in DatumSymbols){if(datum is null)throw new CadValidationException("Missing datum symbol.");datum.Validate(document);Owner(datum.Id,datum.ViewId);}
        if(DatumSymbols.Select(d=>d.Name).Distinct(StringComparer.Ordinal).Count()!=DatumSymbols.Length)
            throw new CadValidationException("Datum labels must be unique on a sheet.");
        foreach(var frame in ControlFrames)
        {
            if(frame is null)throw new CadValidationException("Missing control frame.");frame.Validate(document);Owner(frame.Id,frame.ViewId);
            DrawingManufacturingRules.Validate(this,frame);
        }
        foreach(var balloon in Balloons){if(balloon is null)throw new CadValidationException("Missing balloon.");balloon.Validate(document);Owner(balloon.Id,balloon.ViewId);}
        if(WeldSymbols.IsDefault||WeldSymbols.Length>512)throw new CadValidationException("Invalid weld symbol array.");
        foreach(var weld in WeldSymbols){if(weld is null)throw new CadValidationException("Missing weld symbol.");weld.Validate(document);Owner(weld.Id,weld.ViewId);}
        if(SurfaceFinishSymbols.IsDefault||SurfaceFinishSymbols.Length>512)throw new CadValidationException("Invalid surface finish symbol array.");
        foreach(var finish in SurfaceFinishSymbols){if(finish is null)throw new CadValidationException("Missing surface finish symbol.");finish.Validate(document);Owner(finish.Id,finish.ViewId);}
        if(CentreMarks.IsDefault||CentreMarks.Length>2048)throw new CadValidationException("Invalid centre line array.");
        foreach(var mark in CentreMarks){if(mark is null)throw new CadValidationException("Missing centre line.");mark.Validate(document);Owner(mark.Id,mark.ViewId);}
        if(Revisions.IsDefault||Revisions.Length>64)throw new CadValidationException("Invalid revision table.");
        foreach(var revision in Revisions)(revision??throw new CadValidationException("Missing revision.")).Validate();
        if(Revisions.Select(r=>r.Mark.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Revisions.Length)throw new CadValidationException("Revision marks must be unique on a sheet.");
        if(RevisionTablePositionMm is {} table0&&(!double.IsFinite(table0.X)||!double.IsFinite(table0.Y)||table0.X<0||table0.Y<0||table0.X+RevisionTableWidthMm>WidthMm||table0.Y+RevisionTableHeightMm>HeightMm))
            throw new CadValidationException("The revision table must fit on the sheet.");
        foreach(var holeTable in HoleTables)
        {
            if(holeTable is null)throw new CadValidationException("Missing hole table.");holeTable.Validate(document);Owner(holeTable.Id,holeTable.ViewId);
            foreach(var row in holeTable.Rows)if(!annotationIds.Add(row.Id))throw new CadValidationException("Duplicate manufacturing hole row ID.");
            var p=holeTable.PositionMm;double height=7*(holeTable.Rows.Length+2);
            var m=Template?.Margins??new DrawingFrameMargins(0,0,0,0);
            if(p.X<m.Left||p.Y<m.Top||p.X+150>WidthMm-m.Right||p.Y+height>HeightMm-m.Bottom||
                Template is not null&&p.X+150>WidthMm-m.Right-180&&p.Y+height>HeightMm-m.Bottom-72)
                throw new CadValidationException("Hole table must fit inside the frame and outside the reserved title block.");
            bool Overlaps(Point2d other,double w,double h)=>p.X<other.X+w-1e-8&&p.X+150>other.X+1e-8&&p.Y<other.Y+h-1e-8&&p.Y+height>other.Y+1e-8;
            if(HoleTables.Any(t=>t.Id!=holeTable.Id&&Overlaps(t.PositionMm,150,7*(t.Rows.Length+2)))||
                Template is {} content&&(content.CustomFields.Any(f=>Overlaps(f.PositionMm,f.WidthMm,f.HeightMm))||
                    content.Notes.Any(n=>Overlaps(n.PositionMm,n.WidthMm,Math.Max(8,n.Text.Split('\n').Length*4+2))))||
                PartsTablePositionMm is {} parts&&Overlaps(parts,70,7*(Balloons.Select(b=>b.ItemNumber).Distinct().Count()+1)))
                throw new CadValidationException("Hole tables must not overlap other tables, custom fields or manufacturing notes.");
        }
        if(Balloons.GroupBy(b=>b.ItemNumber).Any(g=>g.Select(b=>b.Source.DefinitionId).Distinct().Count()!=1)||
           Balloons.GroupBy(b=>b.Source.DefinitionId).Any(g=>g.Select(b=>b.ItemNumber).Distinct().Count()!=1)||
           Balloons.Select(b=>(b.ViewId,b.Source.Path)).Distinct().Count()!=Balloons.Length)
            throw new CadValidationException("Assembly item numbers must identify one explicit definition; one balloon per occurrence per view.");
        if(PartsTablePositionMm is {} table&&(!double.IsFinite(table.X)||!double.IsFinite(table.Y)||table.X<0||table.Y<0||table.X+70>WidthMm||table.Y+7*(Balloons.Select(b=>b.ItemNumber).Distinct().Count()+1)>HeightMm))
            throw new CadValidationException("Parts table must fit on the physical sheet.");
        bool ParentCycle(Guid id)
        {
            var seen=new HashSet<Guid>();
            while(id!=Guid.Empty)
            {
                if(!seen.Add(id))return true;
                id=Views.First(v=>v.Id==id).ParentView??Guid.Empty;
            }
            return false;
        }
    }
}
