using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Drawings;

namespace Cadoryx.Commands.Drawings;

/// <summary>A sheet-metal body a flat-pattern view or the flat DXF can show: the occurrence it is seen in and its name.</summary>
public sealed record SheetMetalBodyChoice(OccurrencePath Path,BodyId Body,string Name);

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): flat-pattern views of sheet-metal bodies, their bend tables and the
/// sizes measured on their developed blank. A view is developed by the kernel from the body's sheet-metal feature (or its Unfold)
/// without changing the folded model; it follows the body when the model changes, and goes stale with the reason when the body is
/// no longer sheet metal or its blank cannot be made.
/// </summary>
public static class SheetMetalFlatViewCommands
{
    /// <summary>Whether <paramref name="body"/> is made by a sheet-metal feature or by the surface Unfold operation.</summary>
    public static bool IsSheetMetal(DocumentSnapshot document,BodyId body)=>
        document.Bodies.TryGetValue(body,out var value)&&value.Producer is {} producer&&document.Features.TryGetValue(producer,out var feature)&&
        feature.Recipe is SheetMetalRecipe or ISheetMetalFeatureRecipe or SurfaceEditRecipe{Operation:SurfaceEditOperation.Unfold};

    /// <summary>The sheet-metal bodies of the document, each in every occurrence it is seen in (all of them under <paramref name="under"/>).</summary>
    public static ImmutableArray<SheetMetalBodyChoice> SheetMetalBodies(DocumentSnapshot document,OccurrencePath? under=null)
    {
        var result=ImmutableArray.CreateBuilder<SheetMetalBodyChoice>();
        foreach(var occurrence in document.EnumerateOccurrences())
        {
            if(under is not null&&!occurrence.Path.Equals(under)&&!occurrence.Path.Slots.Take(under.Slots.Length).SequenceEqual(under.Slots))continue;
            if(document.Definitions[occurrence.DefinitionId] is not PartDefinition part)continue;
            foreach(var id in part.Bodies)
                if(IsSheetMetal(document,id)&&document.Bodies[id].Geometry.Kind!=BodyKind.Empty)result.Add(new(occurrence.Path,id,document.Bodies[id].Name));
        }
        return result.ToImmutable();
    }

    /// <summary>The one sheet-metal body chosen: <paramref name="body"/> (in <paramref name="path"/> when given), else the only one under <paramref name="path"/>.</summary>
    public static GeometryInstance Choose(DocumentSnapshot document,OccurrencePath? path,BodyId? body)
    {
        var all=SheetMetalBodies(document);
        if(all.IsEmpty)throw CadMessage.Failure("Commands.FlatViewNoSheetMetal","There is no sheet-metal body to develop; make one with the sheet-metal tool or with Unfold.");
        var chosen=body is {} id?all.Where(c=>c.Body==id&&(path is null||c.Path.Equals(path))).Take(1).ToArray():
            all.Where(c=>path is null||c.Path.Equals(path)||c.Path.Slots.Take(path.Slots.Length).SequenceEqual(path.Slots)).ToArray();
        if(chosen.Length!=1)
            throw body is not null&&!IsSheetMetal(document,body.Value)?CadMessage.Failure("Kernel.FlatPatternNotSheetMetal","The body is not sheet metal: it is made neither by a sheet-metal feature nor by Unfold."):
                CadMessage.Failure("Commands.FlatViewChooseBody","Choose the one sheet-metal body the flat pattern shows.");
        var occurrence=document.EnumerateOccurrences().First(o=>o.Path.Equals(chosen[0].Path));
        return new(chosen[0].Path,chosen[0].Body,document.Bodies[chosen[0].Body].Geometry,occurrence.WorldTransform);
    }

    /// <summary>Adds a flat-pattern view of the chosen sheet-metal body (see <see cref="Choose"/>), centred at <paramref name="center"/> on paper.</summary>
    public static ICadDocumentCommand AddView(Guid sheetId,Guid viewId,string name,Point2d center,double scale,OccurrencePath? path,BodyId? body,
        FlatPatternOrientation orientation=default)=>new AddFlatViewCommand(sheetId,viewId,name,center,scale,path,body,orientation);

    /// <summary>Shows another sheet-metal body in the view; its sizes are picked again.</summary>
    public static ICadDocumentCommand ReselectBody(Guid sheetId,Guid viewId,OccurrencePath? path,BodyId? body)=>new ReselectFlatViewCommand(sheetId,viewId,path,body);

    /// <summary>Turns or flips the blank in the view; its sizes are measured again in the new directions.</summary>
    public static ICadDocumentCommand SetOrientation(Guid sheetId,Guid viewId,FlatPatternOrientation orientation)=>
        new EditDocumentCommand(CommandText.Of("DrawingTurnFlatPatternStep","Turn flat pattern"),document=>
        {
            orientation.Validate();
            var (sheet,index,view)=FlatView(document,sheetId,viewId);
            if(view.FlatOrientation==orientation)return document;
            var turned=view with{FlatOrientation=orientation,Strokes=view.FlatPattern is {} blank?SheetMetalFlatViews.Strokes(blank.Oriented(orientation)):view.Strokes};
            var updated=sheet with{Views=sheet.Views.SetItem(index,turned)};
            updated=updated with{FlatSizes=[..updated.FlatSizes.Select(s=>s.ViewId==viewId?SheetMetalFlatViews.Remeasure(turned,s):s)]};
            updated.Validate(document.Id);
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)};
        });

    /// <summary>Places a bend table of a flat-pattern view, or moves and renames it with <paramref name="replace"/>.</summary>
    public static ICadDocumentCommand PutBendTable(Guid sheetId,DrawingBendTable table,bool replace=false)=>
        new EditDocumentCommand(replace?CommandText.Of("DrawingEditBendTableStep","Edit bend table"):CommandText.Of("DrawingAddBendTableStep","Add bend table"),document=>
        {
            table.Validate();
            var sheet=document.DrawingSheets.GetValueOrDefault(sheetId)??throw CadMessage.Failure("Commands.DrawingSheetMissing","Drawing sheet is missing.");
            _=FlatView(document,sheetId,table.ViewId);
            int index=sheet.BendTables.FindIndex(t=>t.Id==table.Id);
            if(replace?index<0:index>=0)throw CadMessage.Failure("Commands.BendTableIdentity","The bend table to change is missing, or its ID is taken.");
            if(!replace&&sheet.BendTables.Any(t=>t.ViewId==table.ViewId))throw CadMessage.Failure("Db.OneBendTablePerView","A flat-pattern view has one bend table.");
            var updated=sheet with{BendTables=replace?sheet.BendTables.SetItem(index,table):sheet.BendTables.Add(table)};
            SheetMetalFlatViews.CheckPlace(updated,table);updated.Validate(document.Id);
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)};
        });

    public static ICadDocumentCommand DeleteBendTable(Guid sheetId,Guid tableId)=>new EditDocumentCommand(CommandText.Of("DrawingBendTableDelete","Delete bend table"),document=>
    {
        var sheet=document.DrawingSheets.GetValueOrDefault(sheetId)??throw CadMessage.Failure("Commands.DrawingSheetMissing","Drawing sheet is missing.");
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,sheet with{BendTables=[..sheet.BendTables.Where(t=>t.Id!=tableId)]})};
    });

    /// <summary>Moves an existing bend table on the sheet.</summary>
    public static ICadDocumentCommand MoveBendTable(Guid sheetId,Guid tableId,Point2d position)=>new EditDocumentCommand(CommandText.Of("DrawingMoveBendTableStep","Move bend table"),document=>
    {
        var sheet=document.DrawingSheets.GetValueOrDefault(sheetId)??throw CadMessage.Failure("Commands.DrawingSheetMissing","Drawing sheet is missing.");
        int index=sheet.BendTables.FindIndex(t=>t.Id==tableId);
        if(index<0)throw CadMessage.Failure("Commands.BendTableIdentity","The bend table to change is missing, or its ID is taken.");
        var updated=sheet with{BendTables=sheet.BendTables.SetItem(index,sheet.BendTables[index] with{PositionMm=position})};
        SheetMetalFlatViews.CheckPlace(updated,updated.BendTables[index]);updated.Validate(document.Id);
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)};
    });

    /// <summary>Adds a size measured on the developed blank; refused when the picked lines give no exact value.</summary>
    public static ICadDocumentCommand AddSize(Guid sheetId,DrawingFlatSize size)=>new EditDocumentCommand(CommandText.Of("DrawingAddFlatSizeStep","Add flat pattern size"),document=>
    {
        size.Validate();
        var (sheet,_,view)=FlatView(document,sheetId,size.ViewId);
        if(view.StaleReason is not null||SheetMetalFlatViews.Shown(view) is not {} shown)
            throw CadMessage.Failure("Commands.FlatViewStale","Refresh the flat-pattern view before adding sizes to it.");
        if(sheet.FlatSizes.Any(s=>s.Id==size.Id))throw CadMessage.Failure("Db.DuplicateFlatPatternItem","Duplicate bend table or flat size ID.");
        var measured=size with{Value=SheetMetalFlatViews.Measure(shown,size),StaleReason=null};
        var updated=sheet with{FlatSizes=sheet.FlatSizes.Add(measured)};updated.Validate(document.Id);
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)};
    });

    /// <summary>The overall width and height of the blank, beside the view (below it and to its left).</summary>
    public static ICadDocumentCommand AddOverallSizes(Guid sheetId,Guid viewId)=>new EditDocumentCommand(CommandText.Of("DrawingAddFlatOverallSizeStep","Add overall flat pattern size"),document=>
    {
        var (sheet,_,view)=FlatView(document,sheetId,viewId);
        if(view.StaleReason is not null||SheetMetalFlatViews.Shown(view) is not {} shown||DrawingViewMap.Create(view) is not {} map)
            throw CadMessage.Failure("Commands.FlatViewStale","Refresh the flat-pattern view before adding sizes to it.");
        var (min,max)=shown.Extent();var low=map.ToPage(min);var high=map.ToPage(max);
        var width=new DrawingFlatSize(Guid.NewGuid(),viewId,DrawingFlatSizeKind.OverallWidth,null,null,new((low.X+high.X)/2-4,Math.Max(low.Y,high.Y)+7),0);
        var height=new DrawingFlatSize(Guid.NewGuid(),viewId,DrawingFlatSizeKind.OverallHeight,null,null,new(Math.Min(low.X,high.X)-14,(low.Y+high.Y)/2),0);
        var updated=sheet with{FlatSizes=sheet.FlatSizes.AddRange(new[]{width,height}.Select(s=>s with{Value=SheetMetalFlatViews.Measure(shown,s)}))};
        updated.Validate(document.Id);
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)};
    });

    public static ICadDocumentCommand MoveSize(Guid sheetId,Guid sizeId,Point2d textPosition)=>new EditDocumentCommand(CommandText.Of("DrawingMoveFlatSizeStep","Move flat pattern size"),document=>
    {
        var sheet=document.DrawingSheets.GetValueOrDefault(sheetId)??throw CadMessage.Failure("Commands.DrawingSheetMissing","Drawing sheet is missing.");
        int index=sheet.FlatSizes.FindIndex(s=>s.Id==sizeId);if(index<0)throw CadMessage.Failure("Commands.FlatSizeMissing","The flat pattern size is missing.");
        var updated=sheet with{FlatSizes=sheet.FlatSizes.SetItem(index,sheet.FlatSizes[index] with{TextPositionMm=textPosition})};updated.Validate(document.Id);
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)};
    });

    public static ICadDocumentCommand DeleteSize(Guid sheetId,Guid sizeId)=>new EditDocumentCommand(CommandText.Of("DrawingDeleteFlatSizeStep","Delete flat pattern size"),document=>
    {
        var sheet=document.DrawingSheets.GetValueOrDefault(sheetId)??throw CadMessage.Failure("Commands.DrawingSheetMissing","Drawing sheet is missing.");
        return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,sheet with{FlatSizes=[..sheet.FlatSizes.Where(s=>s.Id!=sizeId)]})};
    });

    /// <summary>The kind of flat size a size tool of <paramref name="kind"/> makes; refused for kinds the blank does not give.</summary>
    public static DrawingFlatSizeKind SizeKind(DrawingMeasureKind kind)=>kind switch
    {
        DrawingMeasureKind.Length=>DrawingFlatSizeKind.Length,DrawingMeasureKind.Horizontal=>DrawingFlatSizeKind.Horizontal,
        DrawingMeasureKind.Vertical=>DrawingFlatSizeKind.Vertical,DrawingMeasureKind.Radius=>DrawingFlatSizeKind.Radius,
        DrawingMeasureKind.Diameter=>DrawingFlatSizeKind.Diameter,
        _=>throw CadMessage.Failure("Commands.FlatSizeKindUnsupported","On a flat pattern choose a length, horizontal, vertical, radius or diameter size.")
    };

    private static (TechnicalDrawingSheet Sheet,int Index,TechnicalDrawingView View) FlatView(DocumentSnapshot document,Guid sheetId,Guid viewId)
    {
        var sheet=document.DrawingSheets.GetValueOrDefault(sheetId)??throw CadMessage.Failure("Commands.DrawingSheetMissing","Drawing sheet is missing.");
        int index=sheet.Views.FindIndex(v=>v.Id==viewId);
        if(index<0)throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
        if(sheet.Views[index].Kind!=DrawingViewKind.FlatPattern)throw CadMessage.Failure("Commands.ChooseFlatPatternView","Choose a flat-pattern view.");
        return(sheet,index,sheet.Views[index]);
    }

    /// <summary>The view with its blank developed again from <paramref name="input"/>.</summary>
    internal static async Task<TechnicalDrawingView> DevelopAsync(DocumentCommandContext context,DocumentSnapshot document,TechnicalDrawingView view,
        GeometryInstance input,CancellationToken token)
    {
        var kernel=context.Kernel as ISheetMetalFlatPatternKernel??throw new NotSupportedException("Flat pattern kernel unavailable.");
        var blank=await kernel.DevelopFlatPatternAsync(document,input.BodyId,context.Assets,token).ConfigureAwait(false);
        blank.Validate();
        return view with{Sources=[DrawingInputs.Source(document,input)],FlatPattern=blank,Strokes=SheetMetalFlatViews.Strokes(blank.Oriented(view.FlatOrientation)),StaleReason=null};
    }

    /// <summary>
    /// A flat-pattern view after a model edit: developed again when its body changed (or the view was stale), kept otherwise; stale with
    /// the reason when the body is gone, is no longer sheet metal or its blank cannot be made. The last blank is kept meanwhile.
    /// </summary>
    internal static async Task<TechnicalDrawingView> UpdateAsync(DocumentCommandContext context,DocumentSnapshot next,TechnicalDrawingView view,CancellationToken token)
    {
        var source=view.Sources[0];
        var occurrence=next.EnumerateOccurrences().FirstOrDefault(o=>o.Path.Equals(source.Path));
        if(occurrence is null||next.Definitions[occurrence.DefinitionId] is not PartDefinition part||!part.Bodies.Contains(source.Body)||
           !next.Bodies.TryGetValue(source.Body,out var body)||body.Geometry.Kind==BodyKind.Empty)
            return view with{StaleReason=source.Feature is {} producer&&next.Features.TryGetValue(producer,out var feature)&&feature.IsSuppressed?
                CadMessage.Failure("Commands.FlatViewFeatureSuppressed","The sheet-metal feature of the flat-pattern view is suppressed; restore it to show the blank again.").Message:
                CadMessage.Failure("Commands.FlatViewBodyMissing","The sheet-metal body of the flat-pattern view is gone; choose it again.").Message};
        var input=new GeometryInstance(source.Path,source.Body,body.Geometry,occurrence.WorldTransform);
        bool changed=view.StaleReason is not null||view.FlatPattern is null||body.Geometry.AssetId!=source.Asset||
            body.Geometry.Revision!=source.Revision||body.Producer!=source.Feature;
        if(!changed)return input.WorldTransform==source.WorldTransform?view:view with{Sources=[DrawingInputs.Source(next,input)]};
        try{return await DevelopAsync(context,next,view,input,token).ConfigureAwait(false);}
        catch(Exception error) when(error is not OperationCanceledException){return view with{StaleReason=error.Message};}
    }

    private sealed class AddFlatViewCommand(Guid sheetId,Guid viewId,string name,Point2d center,double scale,OccurrencePath? path,BodyId? body,
        FlatPatternOrientation orientation):ICadDocumentCommand
    {
        public string Name=>CommandText.Of("DrawingAddFlatViewStep","Create flat-pattern view");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;
            var sheet=document.DrawingSheets.GetValueOrDefault(sheetId)??throw CadMessage.Failure("Commands.DrawingSheetMissing","Drawing sheet is missing.");
            if(sheet.Views.Any(v=>v.Id==viewId))throw CadMessage.Failure("Commands.DrawingViewIDExists","Drawing view ID already exists.");
            if(!double.IsFinite(scale)||scale is <.0001 or >10000)throw CadMessage.Failure("Commands.InvalidDrawingViewScale","Invalid drawing view scale.");
            orientation.Validate();
            var input=Choose(document,path,body);
            var view=new TechnicalDrawingView(viewId,name,DrawingViewKind.FlatPattern,null,center,scale,[DrawingInputs.Source(document,input)],[]){FlatOrientation=orientation};
            view=await DevelopAsync(context,document,view,input,token).ConfigureAwait(false);
            var updated=sheet with{Views=sheet.Views.Add(view)};updated.Validate(document.Id);
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)}).WithNewState());
        }
    }

    private sealed class ReselectFlatViewCommand(Guid sheetId,Guid viewId,OccurrencePath? path,BodyId? body):ICadDocumentCommand
    {
        public string Name=>CommandText.Of("DrawingReselectFlatBodyStep","Reselect flat-pattern body");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;var (sheet,index,view)=FlatView(document,sheetId,viewId);
            var input=Choose(document,path,body);
            var developed=await DevelopAsync(context,document,view,input,token).ConfigureAwait(false);
            var updated=sheet with{Views=sheet.Views.SetItem(index,developed)};
            // The same body is measured again; another body has other lines, so its sizes are picked again.
            bool same=input.Path.Equals(view.Sources[0].Path)&&input.BodyId==view.Sources[0].Body;
            updated=same?SheetMetalFlatViews.Refresh(sheet,updated):updated with{FlatSizes=[..updated.FlatSizes.Select(s=>s.ViewId!=viewId?s:
                s with{StaleReason=CadMessage.Failure("Commands.FlatSizeBodyChanged","The flat pattern shows another body; pick the size again.").Message})]};
            updated.Validate(document.Id);
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)}).WithNewState());
        }
    }
}
