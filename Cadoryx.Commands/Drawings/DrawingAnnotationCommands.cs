using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;

namespace Cadoryx.Commands.Drawings;

public static class DrawingAnnotationCommands
{
    public static ICadDocumentCommand PutDatum(Guid sheet,DrawingDatumSymbol value,bool replace=false)=>
        new PutAnnotationCommand(sheet,value,replace);
    public static ICadDocumentCommand PutControlFrame(Guid sheet,DrawingFeatureControlFrame value,bool replace=false)=>
        new PutAnnotationCommand(sheet,value,replace);
    public static ICadDocumentCommand PutBalloon(Guid sheet,DrawingAssemblyBalloon value,bool replace=false)=>
        new PutAnnotationCommand(sheet,value,replace);
    /// <summary>Attaches an ISO 2553 fillet weld symbol to a weld bead; the leg is read from the weld feature.</summary>
    public static ICadDocumentCommand PutWeldSymbol(Guid sheet,DrawingWeldSymbol value,bool replace=false)=>
        new PutAnnotationCommand(sheet,value,replace);
    /// <summary>Attaches an ISO 1302 surface texture symbol (Ra) to a face.</summary>
    public static ICadDocumentCommand PutSurfaceFinish(Guid sheet,DrawingSurfaceFinishSymbol value,bool replace=false)=>
        new PutAnnotationCommand(sheet,value,replace);
    /// <summary>Attaches a centre line to a complete cylinder; its axis and length are proved by the kernel.</summary>
    public static ICadDocumentCommand PutCentreMark(Guid sheet,DrawingCentreMark value,bool replace=false)=>new PutAnnotationCommand(sheet,value,replace);
    /// <summary>The revision table: its rows and its place (null hides it).</summary>
    public static ICadDocumentCommand SetRevisions(Guid sheetId,IReadOnlyList<DrawingRevision> rows,Point2d? position)=>new EditDocumentCommand(CommandText.Of("DrawingRevisionTableStep","Edit revision table"),document=>
    {
        var sheet=document.DrawingSheets[sheetId] with{Revisions=[..rows],RevisionTablePositionMm=position};sheet.Validate(document.Id);
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,sheet)};
    });
    /// <summary>The weld leg of the bead a reference lands on, or an error when it is not a fillet weld.</summary>
    internal static double WeldLeg(DocumentSnapshot document,DrawingTopologyReference source)=>
        document.Bodies.TryGetValue(source.BodyId,out var body)&&body.Producer is {} producer&&document.Features.TryGetValue(producer,out var feature)&&
        feature.Recipe is FilletWeldRecipe weld?weld.Leg:throw CadMessage.Failure("Commands.AttachWeldSymbolsFillet","Attach weld symbols to a fillet weld bead.");
    public static ICadDocumentCommand Delete(Guid sheetId,Guid id)=>new EditDocumentCommand(CommandText.Of("DrawingDeleteAnnotationStep","Delete manufacturing annotation"),document=>
    {
        var sheet=document.DrawingSheets[sheetId];
        if(sheet.ControlFrames.Any(f=>f.ReferencedDatumIds.Contains(id)))throw CadMessage.Failure("Commands.DeleteDependentControlFrames","Delete dependent control frames before deleting their datum.");
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,sheet with
        {DatumSymbols=[..sheet.DatumSymbols.Where(d=>d.Id!=id)],ControlFrames=[..sheet.ControlFrames.Where(f=>f.Id!=id)],Balloons=[..sheet.Balloons.Where(b=>b.Id!=id)],WeldSymbols=[..sheet.WeldSymbols.Where(w=>w.Id!=id)],
            SurfaceFinishSymbols=[..sheet.SurfaceFinishSymbols.Where(f=>f.Id!=id)],CentreMarks=[..sheet.CentreMarks.Where(m=>m.Id!=id)]})};
    });
    public static ICadDocumentCommand Move(Guid sheetId,Guid id,Point2d position)=>new EditDocumentCommand(CommandText.Of("DrawingMoveAnnotationStep","Move manufacturing annotation"),document=>
    {
        var sheet=document.DrawingSheets[sheetId];
        if(!sheet.DatumSymbols.Any(d=>d.Id==id)&&!sheet.ControlFrames.Any(f=>f.Id==id)&&!sheet.Balloons.Any(b=>b.Id==id)&&!sheet.WeldSymbols.Any(w=>w.Id==id)&&!sheet.SurfaceFinishSymbols.Any(f=>f.Id==id))
            throw CadMessage.Failure("Commands.ManufacturingAnnotationMissing","Manufacturing annotation is missing.");
        var next=sheet with{DatumSymbols=[..sheet.DatumSymbols.Select(d=>d.Id==id?d with{PositionMm=position}:d)],
            ControlFrames=[..sheet.ControlFrames.Select(f=>f.Id==id?f with{PositionMm=position}:f)],
            Balloons=[..sheet.Balloons.Select(b=>b.Id==id?b with{PositionMm=position}:b)],
            WeldSymbols=[..sheet.WeldSymbols.Select(w=>w.Id==id?w with{PositionMm=position}:w)],
            SurfaceFinishSymbols=[..sheet.SurfaceFinishSymbols.Select(f=>f.Id==id?f with{PositionMm=position}:f)]};next.Validate(document.Id);
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,next)};
    });
    public static ICadDocumentCommand RenameDatum(Guid sheetId,Guid id,string name)=>new EditDocumentCommand(CommandText.Of("DrawingRenameDatumStep","Rename drawing datum"),document=>
    {
        var sheet=document.DrawingSheets[sheetId];var index=sheet.DatumSymbols.FindIndex(d=>d.Id==id);
        if(index<0)throw CadMessage.Failure("Commands.DrawingDatumMissing","Drawing datum is missing.");
        var next=sheet with{DatumSymbols=sheet.DatumSymbols.SetItem(index,sheet.DatumSymbols[index] with{Name=name})};next.Validate(document.Id);
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,next)};
    });
    /// <summary>Places, moves or (null) removes the parts table; removing it removes a parts list from the bill of materials too.</summary>
    public static ICadDocumentCommand SetPartsTable(Guid sheetId,Point2d? position)=>new EditDocumentCommand(
        position is null?CommandText.Of("DrawingRemovePartsTable","Remove parts table"):CommandText.Of("DrawingPlacePartsTable","Place parts table"),document=>
    {
        var sheet=document.DrawingSheets[sheetId] with{PartsTablePositionMm=position};
        if(position is null)sheet=sheet with{PartsList=[]};
        sheet.Validate(document.Id);
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,sheet)};
    });
    /// <summary>
    /// 2026-12-09: the parts list from the bill of materials, as other CAD drawings insert one: a row for each part drawn on the
    /// sheet, numbered in the order of the bill of materials, placed at <paramref name="position"/> (top left); the sheet's balloons
    /// take their numbers from it. Placed again, it is moved and made anew.
    /// </summary>
    public static ICadDocumentCommand InsertPartsList(Guid sheetId,Point2d position)=>new EditDocumentCommand(CommandText.Of("DrawingInsertPartsList","Insert parts list"),document=>
    {
        var sheet=document.DrawingSheets[sheetId];
        if(sheet.Views.IsEmpty)throw CadMessage.Failure("Commands.PartsListNeedsViews","Add a view first: the parts list lists the parts drawn on the sheet.");
        var rows=DrawingPartsLists.FromBom(document,sheet);
        if(rows.IsEmpty)throw CadMessage.Failure("Commands.PartsListNoParts","The sheet's views show no parts to list.");
        var next=DrawingPartsLists.With(sheet with{PartsTablePositionMm=position},rows);next.Validate(document.Id);
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,next)};
    });

    internal static async Task VerifyAsync(DocumentCommandContext context,TechnicalDrawingView view,DrawingTopologyReference reference,CancellationToken token)
    {
        if(view.StaleReason is not null||!reference.IsCurrent(context.Snapshot)||
           !view.Sources.Any(s=>s.Path.Equals(reference.Path)&&s.Body==reference.BodyId&&s.Asset==reference.Asset&&s.Revision==reference.Revision))
            throw CadMessage.Failure("Commands.AttachmentStaleBelongCurrent","Attachment is stale or does not belong to the current drawing view.");
        DrawingSectionPathChecks.CheckAttachment(context.Snapshot,view,reference);
        var resolver=context.Kernel as IDrawingTopologyResolver??throw new NotSupportedException("Exact drawing attachment resolver unavailable.");
        DrawingTopologyReference? actual;
        if(reference.HistoryOrigin is {} author)
        {
            var history=context.Kernel as IDrawingTopologyHistoryResolver??throw new NotSupportedException("Manufacturing attachment history resolver unavailable.");
            var result=await history.ResolveDrawingHistoryAsync(context.Snapshot,author,view.Sources.Single(s=>s.Path.Equals(reference.Path)&&s.Body==reference.BodyId),context.Assets,token).ConfigureAwait(false);
            actual=result.Current is {} current?current with{HistoryOrigin=author}:null;
        }
        else actual=await resolver.ResolveDrawingTopologyAsync(context.Snapshot,reference.Path,reference.BodyId,
            reference.FullTopologyIndex,reference.Fingerprint,context.Assets,token).ConfigureAwait(false);
        if(actual!=reference)throw CadMessage.Failure("Commands.AttachmentDiffersOriginalBRep","Attachment differs from the original BRep evidence.");
    }
    internal static async Task<DrawingCylinderSizeEvidence> SizeAsync(DocumentCommandContext context,DrawingTopologyReference source,
        DrawingCylinderSizeEvidence? expected,CancellationToken token)
    {
        var resolver=context.Kernel as IDrawingSizeResolver??throw new NotSupportedException("Original cylindrical size resolver unavailable.");
        var actual=await resolver.ResolveDrawingCylinderSizeAsync(context.Snapshot,source,context.Assets,token).ConfigureAwait(false);
        if(expected is not null&&!expected.SameProof(actual))throw CadMessage.Failure("Commands.SizeDimensionsOriginalTopology","Size dimensions or original topology proof differ from the current solid.");
        return expected??actual;
    }
    internal static async Task<DrawingPlanarSizeEvidence> PlanarSizeAsync(DocumentCommandContext context,TechnicalDrawingView view,
        DrawingTopologyReference source,DrawingTopologyReference opposite,bool internalWidth,DrawingPlanarSizeEvidence? expected,CancellationToken token)
    {
        await VerifyAsync(context,view,opposite,token).ConfigureAwait(false);
        var resolver=context.Kernel as IDrawingPlanarSizeResolver??throw new NotSupportedException("Original planar size resolver unavailable.");
        var actual=await resolver.ResolveDrawingPlanarSizeAsync(context.Snapshot,source,opposite,internalWidth,context.Assets,token).ConfigureAwait(false);
        if(expected is not null&&!expected.SameProof(actual))throw CadMessage.Failure("Commands.PlanarWidthEitherOriginal","Planar width or either original finite domain differs from the current solid.");
        return expected??actual;
    }
    private sealed class PutAnnotationCommand(Guid sheetId,object value,bool replace):ICadDocumentCommand
    {
        public string Name=>replace?CommandText.Of("DrawingEditAnnotationStep","Edit manufacturing annotation"):CommandText.Of("DrawingAddAnnotationStep","Add manufacturing annotation");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;var sheet=document.DrawingSheets[sheetId];
            var (id,owner,reference)=value switch
            {
                DrawingDatumSymbol d=>(d.Id,d.ViewId,d.Source),DrawingFeatureControlFrame f=>(f.Id,f.ViewId,f.Source),
                DrawingAssemblyBalloon b=>(b.Id,b.ViewId,b.Source),DrawingWeldSymbol w=>(w.Id,w.ViewId,w.Source),
                DrawingSurfaceFinishSymbol s=>(s.Id,s.ViewId,s.Source),DrawingCentreMark c=>(c.Id,c.ViewId,c.Source),_=>throw new NotSupportedException()
            };
            bool exists=value switch{DrawingDatumSymbol=>sheet.DatumSymbols.Any(d=>d.Id==id),
                DrawingFeatureControlFrame=>sheet.ControlFrames.Any(f=>f.Id==id),DrawingWeldSymbol=>sheet.WeldSymbols.Any(w=>w.Id==id),
                DrawingSurfaceFinishSymbol=>sheet.SurfaceFinishSymbols.Any(f=>f.Id==id),DrawingCentreMark=>sheet.CentreMarks.Any(c=>c.Id==id),_=>sheet.Balloons.Any(b=>b.Id==id)};
            if(exists!=replace)throw CadMessage.Failure("Commands.AnnotationIdentityMatchRequested","Annotation identity does not match the requested edit.");
            var view=sheet.Views.SingleOrDefault(v=>v.Id==owner)??throw CadMessage.Failure("Commands.AnnotationDrawingViewMissing","Annotation drawing view is missing.");
            await VerifyAsync(context,view,reference,token).ConfigureAwait(false);
            object verified=value switch
            {
                DrawingDatumSymbol {FeatureType:DrawingDatumFeatureType.CylinderSizeAxis} d=>d with{SizeEvidence=await SizeAsync(context,d.Source,d.SizeEvidence,token).ConfigureAwait(false)},
                DrawingFeatureControlFrame {Target:DrawingToleranceTarget.Axis} f=>f with{SizeEvidence=await SizeAsync(context,f.Source,f.SizeEvidence,token).ConfigureAwait(false)},
                DrawingDatumSymbol {FeatureType:DrawingDatumFeatureType.PlanarSizeMedianPlane} d=>d with{PlanarSizeEvidence=await Planar(d.PlanarSizeEvidence).ConfigureAwait(false)},
                DrawingFeatureControlFrame {Target:DrawingToleranceTarget.MedianPlane} f=>f with{PlanarSizeEvidence=await Planar(f.PlanarSizeEvidence).ConfigureAwait(false)},
                DrawingCentreMark c=>c with{Size=await SizeAsync(context,c.Source,c.Size,token).ConfigureAwait(false)},
                _=>value
            };
            Task<DrawingPlanarSizeEvidence> Planar(DrawingPlanarSizeEvidence? proof)=>proof is not null?
                PlanarSizeAsync(context,view,reference,proof.OppositeSource,proof.Internal,proof,token):
                throw CadMessage.Failure("Commands.ExplicitlySelectVerifyBoth","Explicitly select and verify both original planar size faces.");
            if(verified is DrawingFeatureControlFrame bound)
            {
                var bindings=DrawingManufacturingRules.Bind(sheet,bound);
                if(!bound.DatumBindings.IsEmpty&&!bound.DatumBindings.SequenceEqual(bindings))
                    throw CadMessage.Failure("Commands.ExplicitlyReselectChangedDatum","Explicitly reselect the changed datum system before confirming this frame.");
                verified=bound with{DatumBindings=bindings};
            }
            var next=verified switch
            {
                DrawingDatumSymbol d=>sheet with{DatumSymbols=replace?sheet.DatumSymbols.SetItem(sheet.DatumSymbols.FindIndex(x=>x.Id==id),d with{StaleReason=null}):sheet.DatumSymbols.Add(d with{StaleReason=null})},
                DrawingFeatureControlFrame f=>sheet with{ControlFrames=replace?sheet.ControlFrames.SetItem(sheet.ControlFrames.FindIndex(x=>x.Id==id),f with{StaleReason=null}):sheet.ControlFrames.Add(f with{StaleReason=null})},
                DrawingAssemblyBalloon b=>sheet with{Balloons=replace?sheet.Balloons.SetItem(sheet.Balloons.FindIndex(x=>x.Id==id),Balloon(b)):sheet.Balloons.Add(Balloon(b))},
                DrawingWeldSymbol w=>sheet with{WeldSymbols=replace?sheet.WeldSymbols.SetItem(sheet.WeldSymbols.FindIndex(x=>x.Id==id),Weld(w)):sheet.WeldSymbols.Add(Weld(w))},
                DrawingSurfaceFinishSymbol s=>sheet with{SurfaceFinishSymbols=replace?sheet.SurfaceFinishSymbols.SetItem(sheet.SurfaceFinishSymbols.FindIndex(x=>x.Id==id),s with{StaleReason=null}):
                    sheet.SurfaceFinishSymbols.Add(s with{StaleReason=null})},
                DrawingCentreMark c=>sheet with{CentreMarks=replace?sheet.CentreMarks.SetItem(sheet.CentreMarks.FindIndex(x=>x.Id==id),c with{StaleReason=null}):sheet.CentreMarks.Add(c with{StaleReason=null})},
                _=>throw new NotSupportedException()
            };
            if(verified is DrawingDatumSymbol changed&&replace)
            {
                var old=sheet.DatumSymbols.Single(d=>d.Id==id);
                if(old.Source.AuthorSelection()!=changed.Source.AuthorSelection()||old.FeatureType!=changed.FeatureType||
                    old.PlanarSizeEvidence?.OppositeSource.AuthorSelection()!=changed.PlanarSizeEvidence?.OppositeSource.AuthorSelection())
                    next=next with{ControlFrames=[..next.ControlFrames.Select(f=>f.ReferencedDatumIds.Contains(id)?
                        f with{StaleReason="A datum feature was reselected; explicitly confirm the control frame."}:f)]};
            }
            next.Validate(document.Id);
            if(value is DrawingFeatureControlFrame frame&&frame.ReferencedDatumIds.Any(d=>sheet.DatumSymbols.Single(x=>x.Id==d).StaleReason is not null))
                throw CadMessage.Failure("Commands.ReselectStaleDatumSymbols","Reselect stale datum symbols before using them in a control frame.");
            token.ThrowIfCancellationRequested();
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,next)}).WithNewState());
            DrawingWeldSymbol Weld(DrawingWeldSymbol w)=>w with{StaleReason=null,LegMm=w.IsFillet?WeldLeg(document,w.Source):w.LegMm};
            // 2026-12-09: with a parts list from the bill of materials the balloon's number is the part's row there, not a typed one.
            DrawingAssemblyBalloon Balloon(DrawingAssemblyBalloon b)=>b with{StaleReason=null,ItemNumber=DrawingPartsLists.ItemNumber(sheet,b.Source.DefinitionId)??b.ItemNumber,
                Quantity=DrawingAssemblyParts.Quantity(document,sheet,b.Source.DefinitionId),PartName=document.Definitions[b.Source.DefinitionId].Name};
        }
    }
}
