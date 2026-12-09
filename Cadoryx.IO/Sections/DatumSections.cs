using System.Collections.Immutable;
using Cadoryx.Db;
using MessagePack;
using Cadoryx.Db.History;

namespace Cadoryx.IO.Sections;

[MessagePackObject]
public sealed record PackDatumBook([property:Key(0)] PackDatumPlane[] Planes,[property:Key(1)] PackSketchDatum[] SketchBindings,[property:Key(2)] PackWorkPlaneDatum? WorkPlane,
    [property:Key(3)] PackDatumAxis[]? Axes=null,[property:Key(4)] PackDatumPoint[]? Points=null);
[MessagePackObject]
public sealed record PackDatumPlane([property:Key(0)] Guid Id,[property:Key(1)] Guid Part,[property:Key(2)] string Name,[property:Key(3)] int Kind,
    [property:Key(4)] PackDatumSource Primary,[property:Key(5)] PackDatumSource? Secondary,[property:Key(6)] double Value,[property:Key(7)] int Hinge,
    [property:Key(8)] Guid Revision,[property:Key(9)] PackTransform Frame,[property:Key(10)] Guid[] SourceRevisions,
    [property:Key(11)] bool Stale=false,[property:Key(12)] Guid? HingeAxis=null);
[MessagePackObject]
public sealed record PackDatumSource([property:Key(0)] int Kind,[property:Key(1)] int Basis,[property:Key(2)] Guid? Datum,[property:Key(3)] Guid? Feature,[property:Key(4)] int? Boundary,
    [property:Key(5)] PackExactDatum? Exact=null,[property:Key(6)] PackTransform? Authored=null,[property:Key(7)] Guid? Point=null,
    [property:Key(8)] PackDatumConstruction? Construction=null);
[MessagePackObject]
public sealed record PackDatumVector([property:Key(0)] double X,[property:Key(1)] double Y,[property:Key(2)] double Z);
[MessagePackObject]
public sealed record PackExactDatum([property:Key(0)] PackExactTopologySelection Selection,[property:Key(1)] PackGeometry Source,
    [property:Key(2)] int Kind,[property:Key(3)] PackDatumVector Point,[property:Key(4)] PackDatumVector Direction,[property:Key(5)] double Radius,
    [property:Key(6)] bool Reference=false,[property:Key(7)] PackDatumVector? Start=null,[property:Key(8)] double Length=0,[property:Key(9)] double Angle=0);
/// <summary>2026-12-09: a datum built from references (see <see cref="DatumConstruction"/>).</summary>
[MessagePackObject]
public sealed record PackDatumConstruction([property:Key(0)] int Kind,[property:Key(1)] PackDatumRef[] References,[property:Key(2)] double Value,[property:Key(3)] int Position,
    [property:Key(4)] bool Reverse,[property:Key(5)] bool Alternate,[property:Key(6)] PackDatumVector? NativePoint=null,[property:Key(7)] PackDatumVector? NativeDirection=null);
[MessagePackObject]
public sealed record PackDatumRef([property:Key(0)] int Kind,[property:Key(1)] Guid? Datum,[property:Key(2)] int Basis,[property:Key(3)] Guid? Sketch,[property:Key(4)] Guid? Entity,
    [property:Key(5)] PackExactDatum? Model,[property:Key(6)] PackDatumVector Fixed);
[MessagePackObject]
public sealed record PackDatumAxis([property:Key(0)] Guid Id,[property:Key(1)] Guid Part,[property:Key(2)] string Name,[property:Key(3)] int Kind,
    [property:Key(4)] Guid? First,[property:Key(5)] Guid? Second,[property:Key(6)] PackExactDatum? Exact,[property:Key(7)] int Basis,[property:Key(8)] bool Reverse,
    [property:Key(9)] PackDatumVector Origin,[property:Key(10)] PackDatumVector Direction,[property:Key(11)] double Offset,
    [property:Key(12)] Guid Revision,[property:Key(13)] PackTransform Frame,[property:Key(14)] Guid[] SourceRevisions,[property:Key(15)] bool Stale,[property:Key(16)] PackDatumConstruction? Construction=null);
[MessagePackObject]
public sealed record PackDatumPoint([property:Key(0)] Guid Id,[property:Key(1)] Guid Part,[property:Key(2)] string Name,[property:Key(3)] int Kind,
    [property:Key(4)] PackDatumVector Value,[property:Key(5)] Guid? First,[property:Key(6)] Guid? Second,[property:Key(7)] Guid? Third,[property:Key(8)] PackExactDatum? Exact,
    [property:Key(9)] Guid Revision,[property:Key(10)] PackDatumVector Position,[property:Key(11)] Guid[] SourceRevisions,[property:Key(12)] bool Stale,[property:Key(13)] PackDatumConstruction? Construction=null);
[MessagePackObject]
public sealed record PackSketchDatum([property:Key(0)] Guid Sketch,[property:Key(1)] Guid Datum,[property:Key(2)] Guid Revision);
[MessagePackObject]
public sealed record PackWorkPlaneDatum([property:Key(0)] Guid Datum,[property:Key(1)] Guid[] Slots,[property:Key(2)] Guid Revision,[property:Key(3)] PackTransform Transform);

internal static partial class MessagePackSections
{
    private static PackDatumVector DV(Vector3d p)=>new(p.X,p.Y,p.Z);
    private static Vector3d DV(PackDatumVector p)=>p is null?throw new CadMessage("IO.MissingDatumCoordinate","Missing datum coordinate.").Corrupt():new(p.X,p.Y,p.Z);
    private static PackExactDatum DE(ExactDatumGeometry p)=>new(PackExact(p.Selection),G(p.Source),(int)p.Kind,DV(p.Point),DV(p.Direction),p.Radius,
        p.Reference,p.Reference?DV(p.Start):null,p.Length,p.Angle);
    private static ExactDatumGeometry DE(PackExactDatum p)=>new(p.Reference?UnpackReference(p.Selection):UnpackExact(p.Selection),G(p.Source),(ExactDatumKind)p.Kind,DV(p.Point),DV(p.Direction),p.Radius)
        {Reference=p.Reference,Start=p.Start is {} start?DV(start):p.Reference?throw new CadMessage("IO.MissingDatumCoordinate","Missing datum coordinate.").Corrupt():Vector3d.Zero,Length=p.Length,Angle=p.Angle};
    private static ExactTopologySelection UnpackReference(PackExactTopologySelection s)
    {
        var value=new ExactTopologySelection(new(s.Document),new(s.Feature),new(s.Revision),new(s.Asset),s.Fingerprint,s.Index,(HistoryShapeKind)s.Kind,s.Adapter,s.Version);
        value.ValidateReference();return value;
    }
    private static PackDatumConstruction DC(DatumConstruction c)=>new((int)c.Kind,c.References.Select(r=>new PackDatumRef((int)r.Kind,r.Datum,(int)r.Basis,r.Sketch?.Value,r.Entity?.Value,
        r.Model is {} m?DE(m):null,DV(r.Fixed))).ToArray(),c.Value,(int)c.Position,c.Reverse,c.Alternate,c.Native is {} n?DV(n.Point):null,c.Native is {} d?DV(d.Direction):null);
    private static DatumConstruction DC(PackDatumConstruction c,Func<ExactDatumGeometry?,ExactDatumGeometry?> evidence)
    {
        if(c.References is null||(c.NativePoint is null)!=(c.NativeDirection is null))throw new CadMessage("IO.MalformedDatumConstruction","Malformed datum construction.").Corrupt();
        return new((DatumConstructionKind)c.Kind,[..c.References.Select(r=>r is null?throw new CadMessage("IO.MalformedDatumConstruction","Malformed datum construction.").Corrupt():
            new DatumGeometryRef((DatumRefKind)r.Kind,r.Datum,(DocumentWorkPlaneKind)r.Basis,r.Sketch is {} s?new SketchId(s):null,r.Entity is {} e?new Cadoryx.Db.Sketches.SketchEntityId(e):null,
                evidence(r.Model is {} m?DE(m):null),DV(r.Fixed)))],c.Value,(DatumCurvePosition)c.Position,c.Reverse,c.Alternate)
            {Native=c.NativePoint is {} point?new DatumNativeEvaluation(DV(point),DV(c.NativeDirection!)):null};
    }
    private static PackDatumSource DS(DatumPlaneSource s)=>new((int)s.Kind,(int)s.Basis,s.Datum,s.Feature?.Value,s.Boundary is {} b?(int)b:null,s.Exact is {} e?DE(e):null,s.AuthoredFrame is {} a?T(a):null,s.Point,s.Construction is {} c?DC(c):null);
    private static DatumPlaneSource DS(PackDatumSource s)=>new((DatumSourceKind)s.Kind,(DocumentWorkPlaneKind)s.Basis,s.Datum,s.Feature is {} f?new FeatureId(f):null,s.Boundary is {} b?(BoxBoundary)b:null,s.Exact is {} e?DE(e):null,s.Authored is {} a?T(a):null,s.Point);
    public static byte[] EncodeDatums(DatumBook book)=>Serialize(new PackDatumBook(
        book.Planes.Values.OrderBy(p=>p.Id).Select(p=>new PackDatumPlane(p.Id,p.PartId.Value,p.Name,(int)p.Kind,DS(p.Primary),p.Secondary is {} s?DS(s):null,
            p.Value,(int)p.Hinge,p.Revision,T(p.Frame),p.SourceRevisions.ToArray(),p.IsStale,p.HingeAxis)).ToArray(),
        book.SketchBindings.Values.OrderBy(b=>b.Sketch.Value).Select(b=>new PackSketchDatum(b.Sketch.Value,b.Datum,b.Revision)).ToArray(),
        book.WorkPlane is {} w?new(w.Datum,w.Occurrence.Slots.Select(s=>s.Value).ToArray(),w.Revision,T(w.OccurrenceTransform)):null,
        book.Axes.Values.OrderBy(a=>a.Id).Select(a=>new PackDatumAxis(a.Id,a.PartId.Value,a.Name,(int)a.Kind,a.First,a.Second,a.Exact is {} e?DE(e):null,(int)a.Basis,a.Reverse,
            DV(a.Origin),DV(a.Direction),a.Offset,a.Revision,T(a.Frame),a.SourceRevisions.ToArray(),a.IsStale,a.Construction is {} ac?DC(ac):null)).ToArray(),
        book.Points.Values.OrderBy(p=>p.Id).Select(p=>new PackDatumPoint(p.Id,p.PartId.Value,p.Name,(int)p.Kind,DV(p.Value),p.First,p.Second,p.Third,p.Exact is {} e?DE(e):null,
            p.Revision,DV(p.Position),p.SourceRevisions.ToArray(),p.IsStale,p.Construction is {} pc?DC(pc):null)).ToArray()));
    public static DatumBook DecodeDatums(ReadOnlyMemory<byte> bytes,DocumentId document,IReadOnlyDictionary<AssetId,AssetFormat>? formats=null)
    {
        var book=Read<PackDatumBook>(bytes);
        if(book.Planes is null||book.SketchBindings is null||book.Planes.Length+(book.Axes?.Length??0)+(book.Points?.Length??0)>256||book.SketchBindings.Length>4096||book.WorkPlane?.Slots is {Length:>128})
            throw new CadMessage("IO.InvalidOversizedDatumBook","Invalid or oversized datum book.").Corrupt();
        ExactDatumGeometry? Evidence(ExactDatumGeometry? e)
        {
            if(e is null||formats is null)return e;
            if(!formats.TryGetValue(e.Source.AssetId,out var format))throw new CadMessage("IO.MissingExactDatumAsset","Missing exact datum asset.").Corrupt();
            var source=e.Source.Source;
            if(source is not null){if(!formats.TryGetValue(source.ContextAssetId,out var context))throw new CadMessage("IO.MissingExactDatumXDEContext","Missing exact datum XDE context.").Corrupt();source=source with{Format=context};}
            return e with{Source=AttachReferenceFormat(e.Source with{Format=format,Source=source},formats)};
        }
        DatumPlaneSource Source(PackDatumSource s){var value=DS(s);return value with{Exact=Evidence(value.Exact),Construction=s.Construction is {} c?DC(c,Evidence):null};}
        return new DatumBook(book.Planes.Select(p=>new CadDatumPlane(p.Id,new(p.Part),p.Name,(DatumPlaneKind)p.Kind,Source(p.Primary),p.Secondary is {} s?Source(s):null,p.Value,(DatumHinge)p.Hinge)
            {Revision=p.Revision,Frame=T(p.Frame),SourceRevisions=p.SourceRevisions.ToImmutableArray(),IsStale=p.Stale,HingeAxis=p.HingeAxis}).ToImmutableDictionary(p=>p.Id),
            book.SketchBindings.Select(b=>new SketchDatumBinding(new(b.Sketch),b.Datum,b.Revision)).ToImmutableDictionary(b=>b.Sketch),
            book.WorkPlane is {} w?new(w.Datum,new(document,w.Slots.Select(s=>new ComponentSlotId(s))),w.Revision,T(w.Transform)):null)
        {Axes=(book.Axes??[]).Select(a=>new CadDatumAxis(a.Id,new(a.Part),a.Name,(DatumAxisKind)a.Kind,a.First,a.Second,a.Exact is {} e?Evidence(DE(e)):null,(DatumBasisAxis)a.Basis,a.Reverse,DV(a.Origin),DV(a.Direction),a.Offset)
            {Revision=a.Revision,Frame=T(a.Frame),SourceRevisions=a.SourceRevisions.ToImmutableArray(),IsStale=a.Stale,Construction=a.Construction is {} ac?DC(ac,Evidence):null}).ToImmutableDictionary(a=>a.Id),
         Points=(book.Points??[]).Select(p=>new CadDatumPoint(p.Id,new(p.Part),p.Name,(DatumPointKind)p.Kind,DV(p.Value),p.First,p.Second,p.Third,p.Exact is {} e?Evidence(DE(e)):null)
            {Revision=p.Revision,Position=DV(p.Position),SourceRevisions=p.SourceRevisions.ToImmutableArray(),IsStale=p.Stale,Construction=p.Construction is {} pc?DC(pc,Evidence):null}).ToImmutableDictionary(p=>p.Id)};
    }
    internal static IEnumerable<PackGeometry> PackedDatumGeometries(ReadOnlyMemory<byte> bytes)
    {
        var b=Read<PackDatumBook>(bytes);
        return b.Planes.SelectMany(p=>new[]{p.Primary.Exact,p.Secondary?.Exact}).Concat((b.Axes??[]).Select(a=>a.Exact)).Concat((b.Points??[]).Select(p=>p.Exact))
            .Concat(new[]{b.Planes.Select(p=>p.Primary.Construction),(b.Axes??[]).Select(a=>a.Construction),(b.Points??[]).Select(p=>p.Construction)}.SelectMany(c=>c)
                .OfType<PackDatumConstruction>().SelectMany(c=>c.References??[]).Select(r=>r?.Model)).OfType<PackExactDatum>().Select(e=>e.Source);
    }
    internal static byte[] EmptyLegacyDatums()=>Serialize(new PackDatumBook([],[],null));
    internal static ReadOnlyMemory<byte> UpgradeExtendedDatums(ReadOnlyMemory<byte> bytes)
    {
        var b=Read<PackDatumBook>(bytes);
        static bool Extended(PackDatumSource s)=>s.Kind>2||s.Exact is not null||s.Authored is not null||s.Point is not null;
        if(b.Axes is not null||b.Points is not null||b.Planes is null||b.Planes.Any(p=>p.Stale||p.HingeAxis is not null||Extended(p.Primary)||p.Secondary is {} s&&Extended(s)))
            throw new CadMessage("IO.ExtendedDatumDataLegacySchema","Extended datum data in legacy schema.").Corrupt();
        return bytes;
    }
}
