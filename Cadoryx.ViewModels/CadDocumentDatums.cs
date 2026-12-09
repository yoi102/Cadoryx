using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Rendering;

namespace Cadoryx.ViewModels;

/// <summary>
/// The datum tool of a document and the datums drawn in its view (2026-12-09, step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, how datums
/// attach): Plane, Axis and Point keep a state of their own while they run, as Insert component does.
/// </summary>
public partial class CadDocumentViewModel
{
    private DatumToolViewModel? datumTool;
    /// <summary>Plane, Axis and Point: made when first asked for.</summary>
    public DatumToolViewModel DatumTool=>datumTool??=new(this);
    /// <summary>The datum tool runs: the Properties panel shows its references and values instead of the selection.</summary>
    public bool IsDatumToolActive=>datumTool?.IsActive==true;
    internal void RaiseDatumTool()=>OnPropertyChanged(nameof(IsDatumToolActive));

    /// <summary>The datums of the document as the view draws them, at each instance of their part.</summary>
    public ImmutableArray<DatumGlyph> DatumGlyphs=>[..Cadoryx.ViewModels.DatumGlyphs.Of(Session.DisplaySnapshot,null,DatumGlyphState.Current)];

    /// <summary>The vertex, edge or face of a pick read exactly, as a datum's reference, in the coordinates of its part.</summary>
    public async Task<ExactDatumGeometry> ResolveDatumReferenceAsync(ModelPick pick,CancellationToken token=default)
    {
        if(IsDetached)throw new ObjectDisposedException(nameof(CadDocumentViewModel));
        var resolver=kernel as IDatumReferenceResolver??throw CadMessage.Failure("Ui.DatumReferenceResolverUnavailable","This kernel cannot read model vertices, edges and faces as datum references.");
        using var capture=Session.Capture();var current=capture.Snapshot;
        var result=await resolver.ResolveDatumReferenceAsync(current,pick.Path,pick.Body,pick.Index,pick.Fingerprint,Session.Assets,token);
        token.ThrowIfCancellationRequested();
        if(IsDetached||Session.Snapshot.StateId!=current.StateId)throw new StaleDocumentException();
        return result;
    }
    /// <summary>A construction on freeform or bounded model topology with the point and direction the kernel finds for it; others as they are.</summary>
    public async Task<DatumConstruction> CompleteDatumConstructionAsync(DatumConstruction construction,CancellationToken token=default)
    {
        if(!DatumReferences.NeedsNative(construction))return construction;
        var resolver=kernel as IDatumReferenceResolver??throw CadMessage.Failure("Ui.DatumReferenceResolverUnavailable","This kernel cannot read model vertices, edges and faces as datum references.");
        var native=await resolver.EvaluateDatumConstructionAsync(construction with{Native=null},Session.Assets,token);
        return construction with{Native=native};
    }
}

/// <summary>How the datums of a document are drawn: planes as squares, axes as lines, points as marks, at every instance of their part.</summary>
public static class DatumGlyphs
{
    private const int Most=2000;
    /// <param name="only">The datums to draw; null for all of them.</param>
    public static IEnumerable<DatumGlyph> Of(DocumentSnapshot snapshot,IReadOnlySet<Guid>? only,DatumGlyphState state)
    {
        var book=snapshot.Datums;int drawn=0;
        if(book.Planes.Count+book.Axes.Count+book.Points.Count==0)yield break;
        var occurrences=snapshot.EnumerateOccurrences().GroupBy(o=>o.DefinitionId).ToDictionary(g=>g.Key,g=>g.Select(o=>o.WorldTransform).ToArray());
        var sizes=new Dictionary<DefinitionId,double>();
        double SizeOf(DefinitionId part)
        {
            if(sizes.TryGetValue(part,out var known))return known;
            double extent=0;
            if(snapshot.Definitions.TryGetValue(part,out var definition)&&definition is PartDefinition p)
                foreach(var id in p.Bodies)
                    if(snapshot.Bodies.TryGetValue(id,out var body)&&body.Geometry.Kind!=BodyKind.Empty){var b=body.Geometry.Bounds;extent=Math.Max(extent,(b.Max-b.Min).Length);}
            return sizes[part]=extent>0?Math.Clamp(extent*.6,5,5000):40;
        }
        DatumGlyphState StateOf(bool stale)=>state==DatumGlyphState.Preview?state:stale?DatumGlyphState.Stale:DatumGlyphState.Current;
        foreach(var plane in book.Planes.Values.OrderBy(p=>p.Name))
        {
            if(only is not null&&!only.Contains(plane.Id)||!occurrences.TryGetValue(plane.PartId,out var places))continue;
            foreach(var world in places){if(drawn++>=Most)yield break;yield return new(DatumGlyphKind.Plane,world*plane.Frame,SizeOf(plane.PartId),StateOf(plane.IsStale));}
        }
        foreach(var axis in book.Axes.Values.OrderBy(a=>a.Name))
        {
            if(only is not null&&!only.Contains(axis.Id)||!occurrences.TryGetValue(axis.PartId,out var places))continue;
            foreach(var world in places){if(drawn++>=Most)yield break;yield return new(DatumGlyphKind.Axis,world*axis.Frame,SizeOf(axis.PartId)*1.2,StateOf(axis.IsStale));}
        }
        foreach(var point in book.Points.Values.OrderBy(p=>p.Name))
        {
            if(only is not null&&!only.Contains(point.Id)||!occurrences.TryGetValue(point.PartId,out var places))continue;
            var at=point.Position;
            foreach(var world in places){if(drawn++>=Most)yield break;yield return new(DatumGlyphKind.Point,world*RigidTransform3d.Translate(at.X,at.Y,at.Z),1,StateOf(point.IsStale));}
        }
    }
}
