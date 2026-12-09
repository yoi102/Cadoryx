using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Db.Features;

/// <summary>How the copies of a feature pattern are laid out (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09).</summary>
public enum FeaturePatternKind { Linear=0, Circular=1, Mirror=2, Sketch=3, Table=4, Fill=5 }
/// <summary>The point of the seeds that is carried to each sketch point, table row or fill position.</summary>
public enum PatternReferenceKind { Centroid=0, Vertex=1 }
/// <summary>Which points of a sketch take a copy: its own points, the centres of its circles and arcs, or both.</summary>
public enum PatternSketchSites { Points=0, Centres=1, Both=2 }
public enum PatternFillGrid { Square=0, Staggered=1, Circular=2 }
/// <summary>What a fill pattern repeats: the seed features, or a cut of a standard shape.</summary>
public enum PatternFillShape { Seeds=0, Circle=1, Square=2, Polygon=3 }

/// <summary>
/// The second direction of a linear feature pattern: its own direction, count (the seed's row counted) and spacing. Symmetric repeats it to
/// both sides of the seed; SeedOnly repeats only the seed along it, not the whole first row.
/// </summary>
public sealed record PatternSecondDirection(Vector3d Direction,int Count,double Spacing,ImmutableArray<Guid> CopyIds,bool Symmetric=false,bool SeedOnly=false)
{
    public void Validate()
    {
        Direction.Validate();CadGuard.Finite(Spacing);
        if(Math.Abs(Direction.Length-1)>1e-9||Count<2||Count>256||CopyIds.IsDefault||CopyIds.Length!=Count||CopyIds.Any(id=>id==Guid.Empty)||
            CopyIds.Distinct().Count()!=Count||Math.Abs(Spacing)<1e-7||Math.Abs(Spacing)>1_000_000)
            throw CadMessage.Failure("Db.FeaturePatternSecondDirectionInvalid","The second direction needs a direction, a count of 2 to 256 and a nonzero spacing within one million mm.");
    }
    public PatternSecondDirection Resize(int count)
    {
        if(count<2||count>256)throw CadMessage.Failure("Db.FeaturePatternSecondDirectionInvalid","The second direction needs a direction, a count of 2 to 256 and a nonzero spacing within one million mm.");
        return this with{Count=count,CopyIds=Enumerable.Range(0,count).Select(i=>i<CopyIds.Length?CopyIds[i]:Guid.NewGuid()).ToImmutableArray()};
    }
    public bool SameAs(PatternSecondDirection? other)=>other is not null&&Direction==other.Direction&&Count==other.Count&&Spacing==other.Spacing&&
        CopyIds.SequenceEqual(other.CopyIds)&&Symmetric==other.Symmetric&&SeedOnly==other.SeedOnly;
}

/// <summary>A point of a sketch that takes a copy, named by the sketch entity it comes from, in the coordinates of the part.</summary>
public readonly record struct PatternSite(Guid Id,Vector3d Position);

/// <summary>The sketch that drives a pattern; its points are kept as of the sketch's revision and follow it at every recompute.</summary>
public sealed record PatternSketchSource(SketchId Sketch,Guid Revision,PatternSketchSites Use,RigidTransform3d Plane,ImmutableArray<PatternSite> Sites)
{
    public const int MaximumSites=1024;
    public static PatternSketchSource From(CadSketch sketch,PatternSketchSites use)=>new(sketch.Id,sketch.Revision,use,sketch.Plane,SitesOf(sketch,use));
    /// <summary>
    /// The points of the sketch that take a copy: points that are no end or centre of a curve, and the centres of circles and arcs, in the
    /// order the sketch holds them.
    /// </summary>
    public static ImmutableArray<PatternSite> SitesOf(CadSketch sketch,PatternSketchSites use)
    {
        if(!Enum.IsDefined(use))throw CadMessage.Failure("Db.FeaturePatternSketchInvalid","The sketch of a pattern is missing, belongs to another part or has no points to put copies at.");
        var sites=ImmutableArray.CreateBuilder<PatternSite>();
        var points=sketch.Points.ToDictionary(p=>p.Id);
        Vector3d At(Point2d p)=>sketch.Plane.Apply(new(p.X,p.Y,0));
        if(use is PatternSketchSites.Points or PatternSketchSites.Both)
        {
            var used=SketchPointUsage.Referenced(sketch);
            foreach(var point in sketch.Points.Where(p=>!used.Contains(p.Id)))sites.Add(new(point.Id.Value,At(point.Position)));
        }
        if(use is PatternSketchSites.Centres or PatternSketchSites.Both)
        {
            foreach(var circle in sketch.Circles)if(points.TryGetValue(circle.Center,out var centre))sites.Add(new(circle.Id.Value,At(centre.Position)));
            foreach(var arc in sketch.Arcs)
                if(points.TryGetValue(arc.Start,out var a)&&points.TryGetValue(arc.Middle,out var m)&&points.TryGetValue(arc.End,out var b))
                    sites.Add(new(arc.Id.Value,At(SketchArcGeometry.Through(a.Position,m.Position,b.Position).Center)));
        }
        return sites.ToImmutable();
    }
    public PatternSketchSource Refresh(DocumentSnapshot doc,DefinitionId part)
    {
        if(!doc.Sketches.TryGetValue(Sketch,out var sketch)||sketch.PartId!=part)
            throw CadMessage.Failure("Db.FeaturePatternSketchInvalid","The sketch of a pattern is missing, belongs to another part or has no points to put copies at.");
        return From(sketch,Use);
    }
    public void Validate()
    {
        CadGuard.Id(Sketch);Plane.Validate();
        if(Revision==Guid.Empty||!Enum.IsDefined(Use)||Sites.IsDefault||Sites.Length>MaximumSites||Sites.Select(s=>s.Id).Distinct().Count()!=Sites.Length||Sites.Any(s=>s.Id==Guid.Empty))
            throw CadMessage.Failure("Db.FeaturePatternSketchInvalid","The sketch of a pattern is missing, belongs to another part or has no points to put copies at.");
        foreach(var site in Sites)site.Position.Validate();
    }
    public bool SameAs(PatternSketchSource? other)=>other is not null&&Sketch==other.Sketch&&Revision==other.Revision&&Use==other.Use&&
        DatumPlanes.SameFrame(Plane,other.Plane)&&Sites.SequenceEqual(other.Sites);
}

/// <summary>A row of a table-driven pattern: X and Y in the table's frame, and a turn about its Z through the copy's reference point.</summary>
public sealed record PatternTableRow(Guid Id,double X,double Y,double AngleRadians=0);

/// <summary>
/// The rows of a table-driven pattern and the frame their X and Y are measured in: a datum plane's frame, a sketch's plane, or a fixed
/// frame. A copy's reference point goes to (X,Y) in that frame, at the seed's own height above it.
/// </summary>
public sealed record PatternTable(RigidTransform3d Frame,ImmutableArray<PatternTableRow> Rows,Guid? Datum=null,Guid? DatumRevision=null,SketchId? Sketch=null,Guid? SketchRevision=null)
{
    public void Validate()
    {
        Frame.Validate();
        if(Rows.IsDefault||Rows.Length<1||Rows.Length>FeaturePatternRecipe.MaximumInstances||Rows.Select(r=>r.Id).Distinct().Count()!=Rows.Length||Rows.Any(r=>r.Id==Guid.Empty)||
            (Datum is null)!=(DatumRevision is null)||Datum==Guid.Empty||DatumRevision==Guid.Empty||(Sketch is null)!=(SketchRevision is null)||SketchRevision==Guid.Empty||
            Datum is not null&&Sketch is not null)
            throw CadMessage.Failure("Db.FeaturePatternTableInvalid","A table-driven pattern needs 1 to 1024 rows of finite X, Y and angle, in the frame of one datum plane, one sketch or a fixed frame.");
        foreach(var row in Rows)
        {
            CadGuard.Finite(row.X,row.Y,row.AngleRadians);
            if(Math.Abs(row.X)>1_000_000||Math.Abs(row.Y)>1_000_000||Math.Abs(row.AngleRadians)>Math.Tau+1e-9)
                throw CadMessage.Failure("Db.FeaturePatternTableInvalid","A table-driven pattern needs 1 to 1024 rows of finite X, Y and angle, in the frame of one datum plane, one sketch or a fixed frame.");
        }
    }
    public PatternTable Refresh(DocumentSnapshot doc,DefinitionId part)
    {
        if(Datum is {} datum)return this with{Frame=DatumConstructions.InputFrame(doc,part,datum),DatumRevision=DatumConstructions.Revision(doc.Datums,datum)};
        if(Sketch is {} id)
        {
            if(!doc.Sketches.TryGetValue(id,out var sketch)||sketch.PartId!=part)
                throw CadMessage.Failure("Db.FeaturePatternSketchInvalid","The sketch of a pattern is missing, belongs to another part or has no points to put copies at.");
            return this with{Frame=sketch.Plane,SketchRevision=sketch.Revision};
        }
        return this;
    }
    public bool SameAs(PatternTable? other)=>other is not null&&DatumPlanes.SameFrame(Frame,other.Frame)&&Rows.SequenceEqual(other.Rows)&&Datum==other.Datum&&
        DatumRevision==other.DatumRevision&&Sketch==other.Sketch&&SketchRevision==other.SketchRevision;
}

/// <summary>
/// A fill pattern: copies on a square, staggered or circular grid over a planar face of the body (found again at every recompute on its
/// plane, through the point it was picked at) or over a closed region of a sketch. A copy whose footprint, seen along the plane's normal,
/// crosses the boundary or comes nearer to it than the margin is left out. Size is a circle's diameter, a square's side, or the diameter
/// of the circle through a polygon's corners.
/// </summary>
public sealed record PatternFill(PatternFillGrid Grid,double Spacing,double Margin,double AngleRadians,PatternFillShape Shape,double Size,int Sides,
    Guid IdBase,RigidTransform3d Plane,Vector3d Inside,SketchProfileReference? Region=null,SketchProfile? Profile=null)
{
    public const int MaximumCandidates=20000;
    public void Validate()
    {
        Plane.Validate();Inside.Validate();CadGuard.Finite(Spacing,Margin,AngleRadians,Size);
        if(!Enum.IsDefined(Grid)||!Enum.IsDefined(Shape)||IdBase==Guid.Empty||Spacing<1e-3||Spacing>1_000_000||Margin<0||Margin>1_000_000||
            Math.Abs(AngleRadians)>Math.Tau+1e-9||(Region is null)!=(Profile is null)||
            Shape!=PatternFillShape.Seeds&&(Size<1e-3||Size>1_000_000)||Shape==PatternFillShape.Polygon&&(Sides<3||Sides>64))
            throw CadMessage.Failure("Db.FeaturePatternFillInvalid","A fill pattern needs a spacing of at least 0.001 mm, a margin of 0 or more, a shape size above 0.001 mm and 3 to 64 polygon sides.");
        Profile?.Validate();
    }
    public PatternFill Refresh(DocumentSnapshot doc,DefinitionId part)
    {
        if(Region is not {} region)return this;
        var resolved=(ExtrudeRecipe)region.Resolve(doc,part,new ExtrudeRecipe(Profile!,1,Plane),refresh:true);
        return this with{Region=region with{Revision=doc.Sketches[region.SketchId].Revision},Profile=resolved.Profile,Plane=resolved.Placement,Inside=resolved.Placement.Translation};
    }
    public bool SameAs(PatternFill? other)=>other is not null&&Grid==other.Grid&&Spacing==other.Spacing&&Margin==other.Margin&&AngleRadians==other.AngleRadians&&
        Shape==other.Shape&&Size==other.Size&&Sides==other.Sides&&IdBase==other.IdBase&&DatumPlanes.SameFrame(Plane,other.Plane)&&Inside==other.Inside&&
        (Region is null?other.Region is null:other.Region is not null&&Region.SketchId==other.Region.SketchId&&Region.Revision==other.Region.Revision)&&
        (Profile is null?other.Profile is null:other.Profile is not null&&SketchProfileReference.SameProfile(Profile,other.Profile));
    /// <summary>
    /// The grid positions within reach of the grid's origin, in the grid's own axes (turned by the grid angle in the plane), each with an
    /// identity made from <see cref="IdBase"/> and its place in the grid, so that a copy left out by hand stays left out as the region changes.
    /// </summary>
    public IReadOnlyList<(Guid Id,double U,double V)> Lattice(double reach)
    {
        Validate();
        if(!(reach>=0)||!double.IsFinite(reach))throw CadMessage.Failure("Db.FeaturePatternFillInvalid","A fill pattern needs a spacing of at least 0.001 mm, a margin of 0 or more, a shape size above 0.001 mm and 3 to 64 polygon sides.");
        var list=new List<(Guid,double,double)>();
        void Add(int a,int b,double u,double v)
        {
            if(list.Count>=MaximumCandidates)throw CadMessage.Failure("Db.FeaturePatternTooManyCopies","The pattern would make more than 1024 copies, or its fill grid more than 20000 positions; make the spacing larger or the region smaller.");
            list.Add((PatternIds.Lattice(IdBase,a,b),u,v));
        }
        double s=Spacing;
        if((reach/s+2)*(reach/s+2)*4>MaximumCandidates*4)throw CadMessage.Failure("Db.FeaturePatternTooManyCopies","The pattern would make more than 1024 copies, or its fill grid more than 20000 positions; make the spacing larger or the region smaller.");
        switch(Grid)
        {
            case PatternFillGrid.Square:
            {
                int n=(int)Math.Ceiling(reach/s)+1;
                for(int j=-n;j<=n;j++)for(int i=-n;i<=n;i++)if(Math.Sqrt(i*(double)i+j*(double)j)*s<=reach+s)Add(i,j,i*s,j*s);
                break;
            }
            case PatternFillGrid.Staggered:
            {
                double row=s*Math.Sqrt(3)/2;int m=(int)Math.Ceiling(reach/row)+1,n=(int)Math.Ceiling(reach/s)+2;
                for(int j=-m;j<=m;j++)for(int i=-n;i<=n;i++)
                {
                    double u=i*s+((j&1)!=0?s/2:0),v=j*row;
                    if(Math.Sqrt(u*u+v*v)<=reach+s)Add(i,j,u,v);
                }
                break;
            }
            default:
            {
                Add(0,0,0,0);int rings=(int)Math.Ceiling(reach/s)+1;
                for(int k=1;k<=rings;k++)
                {
                    int count=Math.Max(1,(int)Math.Floor(Math.Tau*k));
                    for(int m=0;m<count;m++){double a=Math.Tau*m/count;Add(k,m+1,k*s*Math.Cos(a),k*s*Math.Sin(a));}
                }
                break;
            }
        }
        return list;
    }
}

/// <summary>A copy of a feature pattern: its identity and the motion that carries the seeds there; a mirrored copy is the reflection in the layout's plane.</summary>
public readonly record struct PatternInstance(Guid Id,RigidTransform3d Motion,bool Mirror=false);

/// <summary>Identities of copies made from the identities a pattern keeps: stable as long as those are.</summary>
public static class PatternIds
{
    private static readonly Guid OppositeSalt=new("6c1f3e0a-9d52-4b7e-a1c8-2f4d8e9b7a31");
    public static Guid Mix(Guid a,Guid b)
    {
        Span<byte> x=stackalloc byte[16];Span<byte> y=stackalloc byte[16];a.TryWriteBytes(x);b.TryWriteBytes(y);
        for(int i=0;i<16;i++)x[i]^=y[i];
        return new Guid(x);
    }
    public static Guid Opposite(Guid id)=>Mix(id,OppositeSalt);
    public static Guid Lattice(Guid seed,int a,int b)
    {
        Span<byte> x=stackalloc byte[16];seed.TryWriteBytes(x);
        Span<byte> y=stackalloc byte[16];y.Clear();
        BitConverter.TryWriteBytes(y[..4],a);BitConverter.TryWriteBytes(y.Slice(4,4),b);
        for(int i=0;i<8;i++)x[i]^=y[i];
        return new Guid(x);
    }
}

/// <summary>
/// Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09): a pattern of features. The add or cut tool of each seed feature (an
/// extrusion, a revolution or a hole added to or cut from a body, or a Boolean with a tool body: a primitive, sweep or loft used as an add
/// or a cut) is repeated on the body, not the whole body. The copies are laid out in one or two directions, around an axis, in a mirror
/// plane, at the points of a sketch, at the rows of a table, or over a face or sketch region. Copies are named by stable identities, and
/// those left out by hand are kept by identity, so a changed count keeps the choice where it can. Fill patterns may also cut standard
/// shapes without seed features. <see cref="Source"/> is the current result of the body the pattern is applied to (its feature is the
/// first input); the seeds' recipes and results are kept as of the last recompute.
/// </summary>
public sealed record FeaturePatternRecipe(GeometryAssetRef Source,FeaturePatternKind Kind,ImmutableArray<FeatureId> Seeds,
    ImmutableArray<GeometryRecipe> Templates,ImmutableArray<GeometryAssetRef> SeedResults):GeometryRecipe
{
    public const int MaximumInstances=1024;
    public const int MaximumSeeds=16;
    /// <summary>Linear, circular and mirror layouts: the frame, count, spacing, copy identities and datum, as a body repetition has them.</summary>
    public RepetitionRecipe? Layout {get;init;}
    public PatternSecondDirection? Second {get;init;}
    public PatternSketchSource? Sketch {get;init;}
    public PatternTable? Table {get;init;}
    public PatternFill? Fill {get;init;}
    public PatternReferenceKind Reference {get;init;}
    /// <summary>The picked reference point, in the frame of the first seed (so it follows the seed); used when <see cref="Reference"/> is Vertex.</summary>
    public Vector3d? ReferencePoint {get;init;}
    /// <summary>Identities of the copies left out by hand; identities of copies the layout no longer makes are kept for when it makes them again.</summary>
    public ImmutableArray<Guid> Skipped {get;init;}=[];

    public override IEnumerable<GeometryAssetRef> AssetInputs=>new[]{Source}.Concat(SeedResults).Concat(Templates.SelectMany(t=>t.AssetInputs));
    [JsonIgnore] public bool UsesSeeds=>Kind!=FeaturePatternKind.Fill||Fill?.Shape==PatternFillShape.Seeds;

    public override void Validate()
    {
        Source.Validate();
        if(!Enum.IsDefined(Kind)||!Enum.IsDefined(Reference)||Seeds.IsDefault||Templates.IsDefault||SeedResults.IsDefault||Skipped.IsDefault||
            Seeds.Length!=Templates.Length||Seeds.Length!=SeedResults.Length||Seeds.Length>MaximumSeeds||Seeds.Distinct().Count()!=Seeds.Length||
            Skipped.Length>4*MaximumInstances||Skipped.Any(id=>id==Guid.Empty)||Skipped.Distinct().Count()!=Skipped.Length||
            Reference==PatternReferenceKind.Vertex&&ReferencePoint is null)
            throw CadMessage.Failure("Db.FeaturePatternInvalid","Invalid feature pattern: its seeds, copies left out or reference point do not agree.");
        foreach(var seed in Seeds)CadGuard.Id(seed);
        foreach(var result in SeedResults)result.Validate();
        ReferencePoint?.Validate();
        if(UsesSeeds?Seeds.Length==0:Seeds.Length!=0)
            throw CadMessage.Failure("Db.FeaturePatternNeedsSeeds","Choose one or more features to repeat; only a fill pattern of standard shapes has none.");
        foreach(var template in Templates){RequireRepeatable(template);template.Validate();}
        bool frameKind=Kind is FeaturePatternKind.Linear or FeaturePatternKind.Circular or FeaturePatternKind.Mirror;
        if(frameKind!=(Layout is not null)||Kind!=FeaturePatternKind.Sketch&&Sketch is not null||Kind==FeaturePatternKind.Sketch&&Sketch is null||
            Kind!=FeaturePatternKind.Table&&Table is not null||Kind==FeaturePatternKind.Table&&Table is null||
            Kind!=FeaturePatternKind.Fill&&Fill is not null||Kind==FeaturePatternKind.Fill&&Fill is null||Second is not null&&Kind!=FeaturePatternKind.Linear)
            throw CadMessage.Failure("Db.FeaturePatternInvalid","Invalid feature pattern: its seeds, copies left out or reference point do not agree.");
        if(Layout is {} layout)
        {
            layout.Validate();
            if(LayoutKind(Kind)!=layout.Kind||layout.Source!=Source||!layout.IncludeSource||
                layout.Output!=RepetitionOutput.Fused||layout.StylePolicy!=RepetitionStylePolicy.VerifiedInheritance)
                throw CadMessage.Failure("Db.FeaturePatternInvalid","Invalid feature pattern: its seeds, copies left out or reference point do not agree.");
        }
        Second?.Validate();Sketch?.Validate();Table?.Validate();Fill?.Validate();
        if(Kind!=FeaturePatternKind.Fill)
        {
            int count=Kind switch
            {
                FeaturePatternKind.Linear=>Layout!.Count*(Second is {} s?(s.Symmetric?2*s.Count-1:s.Count):1),
                FeaturePatternKind.Sketch=>Sketch!.Sites.Length,FeaturePatternKind.Table=>Table!.Rows.Length,_=>Layout!.Count
            };
            if(count>MaximumInstances+1)throw CadMessage.Failure("Db.FeaturePatternTooManyCopies","The pattern would make more than 1024 copies, or its fill grid more than 20000 positions; make the spacing larger or the region smaller.");
        }
    }

    /// <summary>The kind of a pattern as a body repetition names it: Linear, Circular and Mirror only.</summary>
    public static RepetitionKind LayoutKind(FeaturePatternKind kind)=>kind switch
    {
        FeaturePatternKind.Linear=>RepetitionKind.Linear,FeaturePatternKind.Circular=>RepetitionKind.Circular,FeaturePatternKind.Mirror=>RepetitionKind.Mirror,
        _=>throw CadMessage.Failure("Db.FeaturePatternInvalid","Invalid feature pattern: its seeds, copies left out or reference point do not agree.")
    };

    /// <summary>Whether a seed adds material to its body or cuts it away; null when the feature has no tool that can be repeated.</summary>
    public static ExtrusionOperation? OperationOf(GeometryRecipe recipe)=>recipe switch
    {
        ExtrudeRecipe {Options:{Operation:ExtrusionOperation.Fuse or ExtrusionOperation.Cut,Source:not null,Termination:not ExtrusionTermination.FiniteSurface} options}=>options.Operation,
        RevolveRecipe {Operation:ExtrusionOperation.Fuse or ExtrusionOperation.Cut,Source:not null} revolve=>revolve.Operation,
        HoleRecipe=>ExtrusionOperation.Cut,
        BooleanRecipe {Operation:BooleanOperation.Fuse,Inputs.Length:>=2}=>ExtrusionOperation.Fuse,
        BooleanRecipe {Operation:BooleanOperation.Cut,Inputs.Length:>=2}=>ExtrusionOperation.Cut,
        _=>null
    };
    /// <summary>
    /// Refuses a feature that cannot be a seed: a fillet, chamfer, shell, draft or other change made on the faces or edges it was made on
    /// has no tool of its own to repeat, and a feature that makes a body of its own is not added to or cut from one.
    /// </summary>
    public static void RequireRepeatable(GeometryRecipe recipe)
    {
        if(OperationOf(recipe) is not null)return;
        if(recipe is HistoryFilletRecipe or HistoryChamferRecipe or LocalFeatureRecipe or ContourLocalRecipe or ShellRecipe or DraftRecipe or SideDraftRecipe or
            ThinWallRecipe or PlanarPushPullRecipe or DefeatureRecipe or FaceOffsetRecipe or SolidOffsetRecipe or ThickenRecipe)
            throw CadMessage.Failure("Db.FeaturePatternLocalFeature","A fillet, chamfer, shell, draft or other change of existing faces cannot be repeated exactly: it has no tool of its own. Repeat the features it was made on, then apply it to the copies.");
        throw CadMessage.Failure("Db.FeaturePatternUnsupportedSeed","Only an extrusion, revolution or hole added to or cut from a body, or a Boolean with a tool body, can be repeated as a feature.");
    }
    /// <summary>The frame of a seed that a picked reference point is kept in, so that the point follows the seed.</summary>
    public static RigidTransform3d SeedFrame(GeometryRecipe template)=>template switch
    {
        ExtrudeRecipe e=>e.Placement,RevolveRecipe r=>r.Placement,HoleRecipe h=>h.Frame,_=>RigidTransform3d.Identity
    };
    /// <summary>The picked reference point in the part's coordinates.</summary>
    [JsonIgnore] public Vector3d? ReferenceWorld=>ReferencePoint is {} p&&Templates.Length>0?SeedFrame(Templates[0]).Apply(p):null;

    /// <summary>
    /// A point of the seeds for picking copies in the view and for the editor; the kernel uses the exact centroid of the material the seeds add
    /// or cut. Null for a fill of standard shapes.
    /// </summary>
    public Vector3d? ApproximateAnchor()
    {
        if(ReferenceWorld is {} picked)return picked;
        if(Templates.Length==0)return null;
        var points=Templates.Select(t=>t switch
        {
            HoleRecipe h=>h.Frame.Apply(new(h.Position.X,h.Position.Y,0)),
            ExtrudeRecipe e=>e.Placement.Apply(ProfileCentre(e.Profile)),
            RevolveRecipe r=>r.Placement.Apply(ProfileCentre(r.Profile)),
            BooleanRecipe b=>Centre(b.Inputs[1].Bounds),
            _=>Vector3d.Zero
        }).ToArray();
        return points.Aggregate(Vector3d.Zero,(a,b)=>a+b)/points.Length;
    }
    private static Vector3d Centre(Bounds3d b)=>(b.Min+b.Max)/2;
    private static Vector3d ProfileCentre(SketchProfile profile)
    {
        if(profile.Circle is {} c)return new(c.Center.X,c.Center.Y,0);
        if(profile.Points.Length>0)return new(profile.Points.Average(p=>p.X),profile.Points.Average(p=>p.Y),0);
        return Vector3d.Zero;
    }

    /// <summary>
    /// The copies of a linear, circular, mirror, sketch or table pattern (the seeds themselves excluded), with the copies left out by hand
    /// still listed; <paramref name="anchor"/> is the seeds' reference point. A fill pattern's copies depend on its region and are found by the kernel.
    /// </summary>
    public IReadOnlyList<PatternInstance> Instances(Vector3d anchor)
    {
        var list=new List<PatternInstance>();
        void Add(Guid id,RigidTransform3d motion)
        {
            if(motion.Translation.Length<1e-7&&Math.Abs(Math.Abs(motion.Rotation.W)-1)<1e-12)return;
            list.Add(new(id,motion));
        }
        switch(Kind)
        {
            case FeaturePatternKind.Linear:
            {
                var layout=Layout!;var u=layout.Frame.Rotation.Rotate(new(1,0,0));
                int n2=Second?.Count??1,from=Second is {Symmetric:true}?-(n2-1):0;
                for(int j=from;j<n2;j++)for(int i=0;i<layout.Count;i++)
                {
                    if(i==0&&j==0||Second is {SeedOnly:true}&&i!=0&&j!=0)continue;
                    var offset=u*(i*layout.Step);Guid id=layout.CopyIds[i];
                    if(j!=0)
                    {
                        var second=Second!;var row=j>0?second.CopyIds[j]:PatternIds.Opposite(second.CopyIds[-j]);
                        offset+=second.Direction*(j*second.Spacing);id=i==0?row:PatternIds.Mix(layout.CopyIds[i],row);
                    }
                    list.Add(new(id,new(offset,Quaterniond.Identity)));
                }
                break;
            }
            case FeaturePatternKind.Circular:
            {
                var layout=Layout!;var axis=layout.Frame.Rotation.Rotate(Vector3d.UnitZ);
                for(int i=1;i<layout.Count;i++)
                {
                    var rotation=Quaterniond.FromAxisAngle(axis,i*(layout.FullCircle?Math.Tau/layout.Count:layout.Step));
                    list.Add(new(layout.CopyIds[i],new(layout.Frame.Translation-rotation.Rotate(layout.Frame.Translation),rotation)));
                }
                break;
            }
            case FeaturePatternKind.Mirror:list.Add(new(Layout!.CopyIds[^1],RigidTransform3d.Identity,true));break;
            case FeaturePatternKind.Sketch:
            {
                var sketch=Sketch!;var normal=sketch.Plane.Rotation.Rotate(Vector3d.UnitZ);
                var projected=anchor-normal*(anchor-sketch.Plane.Translation).Dot(normal);
                foreach(var site in sketch.Sites)Add(site.Id,new(site.Position-projected,Quaterniond.Identity));
                break;
            }
            case FeaturePatternKind.Table:
            {
                var table=Table!;var local=table.Frame.Inverse().Apply(anchor);var axis=table.Frame.Rotation.Rotate(Vector3d.UnitZ);
                foreach(var row in table.Rows)
                {
                    var target=table.Frame.Apply(new(row.X,row.Y,local.Z));var rotation=Quaterniond.FromAxisAngle(axis,row.AngleRadians);
                    Add(row.Id,new(target-rotation.Rotate(anchor),rotation));
                }
                break;
            }
            default:throw CadMessage.Failure("Db.FeaturePatternInvalid","Invalid feature pattern: its seeds, copies left out or reference point do not agree.");
        }
        if(list.Select(i=>i.Id).Distinct().Count()!=list.Count)throw CadMessage.Failure("Db.FeaturePatternInvalid","Invalid feature pattern: its seeds, copies left out or reference point do not agree.");
        return list;
    }

    /// <summary>The sketches the pattern follows: the driving sketch, the table's sketch and the fill region's sketch.</summary>
    public IEnumerable<SketchId> Sketches()=>new[]{Sketch?.Sketch,Table?.Sketch,Fill?.Region?.SketchId}.OfType<SketchId>().Distinct();
    /// <summary>The datums the pattern follows, with the kind of reference each is ('A' axis, 'P' plane).</summary>
    public IEnumerable<(Guid Datum,char Kind)> Datums(DocumentSnapshot doc)
    {
        if(Layout is {Datum:{} datum} layout)yield return (datum,doc.Datums.Axes.ContainsKey(datum)&&layout.Kind!=RepetitionKind.Mirror?'A':'P');
        if(Table is {Datum:{} plane})yield return (plane,'P');
    }

    /// <summary>The pattern with its body, seeds, layout datum, sketch, table frame and fill region as they are now in the document.</summary>
    public FeaturePatternRecipe Refresh(DocumentSnapshot doc,FeatureDefinition feature)
    {
        if(feature.Inputs.Length<1||!doc.Features.TryGetValue(feature.Inputs[0],out var target)||target.PartId!=feature.PartId)
            throw CadMessage.Failure("Db.FeaturePatternTargetMissing","The body a feature pattern is applied to is missing or belongs to another part.");
        if(target.IsStale||target.IsSuppressed)throw new DatumSourceUnavailableException();
        var templates=ImmutableArray.CreateBuilder<GeometryRecipe>();var results=ImmutableArray.CreateBuilder<GeometryAssetRef>();
        foreach(var id in Seeds)
        {
            if(!doc.Features.TryGetValue(id,out var seed)||seed.PartId!=feature.PartId)
                throw CadMessage.Failure("Db.FeaturePatternSeedMissing","A feature the pattern repeats is missing or belongs to another part.");
            if(seed.IsStale||seed.IsSuppressed)throw new DatumSourceUnavailableException();
            RequireRepeatable(seed.Recipe);templates.Add(seed.Recipe);results.Add(seed.Result);
        }
        return this with{Source=target.Result,Templates=templates.ToImmutable(),SeedResults=results.ToImmutable(),
            Layout=Layout is null?null:(Layout with{Source=target.Result}).Refresh(doc,feature.PartId),
            Sketch=Sketch?.Refresh(doc,feature.PartId),Table=Table?.Refresh(doc,feature.PartId),Fill=Fill?.Refresh(doc,feature.PartId)};
    }

    /// <summary>The inputs a pattern's feature has: the body's feature first, then each seed that is not it.</summary>
    public static ImmutableArray<FeatureId> InputsFor(FeatureId target,IEnumerable<FeatureId> seeds)=>[target,..seeds.Where(s=>s!=target).Distinct()];

    public void ValidateApplied(DocumentSnapshot doc,FeatureDefinition feature)
    {
        Validate();
        if(feature.Inputs.Length<1||feature.SketchSource is not null||!feature.Inputs.SequenceEqual(InputsFor(feature.Inputs[0],Seeds))||
            !doc.Features.TryGetValue(feature.Inputs[0],out var target)||target.PartId!=feature.PartId)
            throw CadMessage.Failure("Db.FeaturePatternInputsDiffer","A feature pattern's inputs differ from the body and the seeds it repeats.");
        foreach(var id in Seeds)
            if(!doc.Features.TryGetValue(id,out var seed)||seed.PartId!=feature.PartId)
                throw CadMessage.Failure("Db.FeaturePatternSeedMissing","A feature the pattern repeats is missing or belongs to another part.");
        foreach(var id in Sketches())
            if(!doc.Sketches.TryGetValue(id,out var sketch)||sketch.PartId!=feature.PartId)
                throw CadMessage.Failure("Db.FeaturePatternSketchInvalid","The sketch of a pattern is missing, belongs to another part or has no points to put copies at.");
        if(feature.IsStale)return;
        if(target.Result!=Source||target.IsStale||target.IsSuppressed)
            throw CadMessage.Failure("Db.FeaturePatternCacheStale","A feature pattern's body, seeds, sketch, table frame or region is not as it was at its last recompute.");
        for(int i=0;i<Seeds.Length;i++)
        {
            var seed=doc.Features[Seeds[i]];
            if(seed.Result!=SeedResults[i]||!SameTemplate(Templates[i],seed.Recipe))
                throw CadMessage.Failure("Db.FeaturePatternCacheStale","A feature pattern's body, seeds, sketch, table frame or region is not as it was at its last recompute.");
        }
        var refreshed=this with{Layout=Layout?.Refresh(doc,feature.PartId),Sketch=Sketch?.Refresh(doc,feature.PartId),Table=Table?.Refresh(doc,feature.PartId),Fill=Fill?.Refresh(doc,feature.PartId)};
        if(Layout is {} layout&&(refreshed.Layout!.DatumRevision!=layout.DatumRevision||!DatumPlanes.SameFrame(refreshed.Layout.Frame,layout.Frame))||
            Sketch is not null&&!Sketch.SameAs(refreshed.Sketch)||Table is not null&&!Table.SameAs(refreshed.Table)||Fill is not null&&!Fill.SameAs(refreshed.Fill))
            throw CadMessage.Failure("Db.FeaturePatternCacheStale","A feature pattern's body, seeds, sketch, table frame or region is not as it was at its last recompute.");
    }

    /// <summary>Whether two seed recipes are the same by value (recipes hold arrays, which records compare by reference).</summary>
    public static bool SameTemplate(GeometryRecipe a,GeometryRecipe b)=>(a,b) switch
    {
        (ExtrudeRecipe x,ExtrudeRecipe y)=>x.Distance==y.Distance&&x.Placement==y.Placement&&x.Options==y.Options&&SketchProfileReference.SameProfile(x.Profile,y.Profile),
        (RevolveRecipe x,RevolveRecipe y)=>x.AngleRadians==y.AngleRadians&&x.Placement==y.Placement&&x.Axis==y.Axis&&x.Operation==y.Operation&&x.Source==y.Source&&
            SketchProfileReference.SameProfile(x.Profile,y.Profile),
        (HoleRecipe x,HoleRecipe y)=>x==y,
        (BooleanRecipe x,BooleanRecipe y)=>x.Operation==y.Operation&&x.Inputs.SequenceEqual(y.Inputs),
        _=>false
    };
    /// <summary>Whether two patterns are the same by value.</summary>
    public bool SameAs(FeaturePatternRecipe other)=>Source==other.Source&&Kind==other.Kind&&Seeds.SequenceEqual(other.Seeds)&&Templates.Length==other.Templates.Length&&
        Templates.Zip(other.Templates).All(p=>SameTemplate(p.First,p.Second))&&SeedResults.SequenceEqual(other.SeedResults)&&
        (Layout is null?other.Layout is null:other.Layout is not null&&Layout with{CopyIds=[]}==other.Layout with{CopyIds=[]}&&Layout.CopyIds.SequenceEqual(other.Layout.CopyIds))&&
        (Second is null?other.Second is null:Second.SameAs(other.Second))&&(Sketch is null?other.Sketch is null:Sketch.SameAs(other.Sketch))&&
        (Table is null?other.Table is null:Table.SameAs(other.Table))&&(Fill is null?other.Fill is null:Fill.SameAs(other.Fill))&&
        Reference==other.Reference&&ReferencePoint==other.ReferencePoint&&Skipped.SequenceEqual(other.Skipped);
}
