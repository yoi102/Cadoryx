using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;

namespace Cadoryx.Commands.Drawings;

public static class TechnicalDrawingCommands
{
    public static ICadDocumentCommand AddSheet(TechnicalDrawingSheet sheet)=>
        new EditDocumentCommand(CommandText.Of("DrawingAddSheetStep","Create drawing sheet"),document=>
        {
            sheet.Validate(document.Id);
            if(document.DrawingSheets.ContainsKey(sheet.Id))throw CadMessage.Failure("Commands.DrawingSheetIDExists","Drawing sheet ID already exists.");
            return document with{DrawingSheets=document.DrawingSheets.Add(sheet.Id,sheet)};
        });

    public static ICadDocumentCommand EditSheet(Guid id,string name,double widthMm,double heightMm,
        LengthUnit unit,string title,string? author,DrawingStandard? standard=null,
        DrawingSheetTemplate? template=null,bool useLegacyTemplate=false)=>new EditDocumentCommand(CommandText.Of("DrawingEditSheetStep","Edit drawing sheet"),document=>
    {
        var current=document.DrawingSheets[id];var updated=current with
            {Name=name,WidthMm=widthMm,HeightMm=heightMm,Unit=unit,Title=title,Author=author,
                Standard=standard??current.Standard,Template=useLegacyTemplate?null:template??current.Template};
        updated.Validate(document.Id);
        return document with{DrawingSheets=document.DrawingSheets.SetItem(id,updated)};
    });

    public static ICadDocumentCommand DeleteSheet(Guid id)=>new EditDocumentCommand(CommandText.Of("DrawingDeleteSheetStep","Delete drawing sheet"),document=>
        document with{DrawingSheets=document.DrawingSheets.Remove(id)});

    public static ICadDocumentCommand AddView(Guid sheetId,Guid viewId,string name,DrawingViewKind kind,
        Point2d centerMm,double scale,OccurrencePath? sourcePath=null,Guid? parentView=null,
        Vector3d? sectionNormal=null,double sectionOffsetMm=0,Point2d? detailCenter=null,double detailRadius=0,
        DrawingSectionHatching? hatching=null,IReadOnlyList<Point2d>? breakBoundary=null,TechnicalDrawingView? sourceFrom=null)=>
        new AddDrawingViewCommand(sheetId,viewId,name,kind,centerMm,scale,sourcePath,parentView,sectionNormal,sectionOffsetMm,
            detailCenter,detailRadius,hatching,breakBoundary,sourceFrom);

    public static ICadDocumentCommand EditView(Guid sheetId,Guid viewId,Point2d centerMm,double scale)=>
        new EditDocumentCommand(CommandText.Of("DrawingEditViewStep","Edit drawing view"),document=>
        {
            var sheet=document.DrawingSheets[sheetId];int index=sheet.Views.FindIndex(v=>v.Id==viewId);
            if(index<0)throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            var old=sheet.Views[index];
            if(!double.IsFinite(scale)||scale is <.0001 or >10000||
               !double.IsFinite(centerMm.X)||!double.IsFinite(centerMm.Y))
                throw CadMessage.Failure("Commands.InvalidDrawingViewPlacement","Invalid drawing view placement.");
            var views=sheet.Views.ToBuilder();
            views[index]=old with{CenterMm=centerMm,Scale=scale,
                StaleReason=old.Kind==DrawingViewKind.Section&&scale!=old.Scale?"Refresh requested":old.StaleReason};
            void MoveChildren(Guid parent,Point2d previous,Point2d next,double ratio)
            {
                for(int i=0;i<views.Count;i++)
                {
                    var child=views[i];if(child.ParentView!=parent)continue;
                    var translated=new Point2d(next.X+(child.CenterMm.X-previous.X)*ratio,
                        next.Y+(child.CenterMm.Y-previous.Y)*ratio);
                    var resized=child.Scale*ratio;
                    views[i]=child with{CenterMm=translated,Scale=resized};
                    MoveChildren(child.Id,child.CenterMm,translated,ratio);
                }
            }
            MoveChildren(viewId,old.CenterMm,centerMm,scale/old.Scale);
            // 2026-12-09: a view lined up with its parent moves only along its row or column and keeps the parent's scale.
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,
                DrawingSheetNotes.FollowViews(sheet,DrawingViewAlignment.Align(sheet with{Views=views.ToImmutable()})))};
        });

    public static ICadDocumentCommand ReselectView(Guid sheetId,Guid viewId,OccurrencePath? sourcePath)=>
        new ReselectDrawingViewCommand(sheetId,viewId,sourcePath);

    /// <summary>
    /// Changes where a broken-out view breaks: along a polygon outline, or (with no outline) the circle of <paramref name="center"/>
    /// and <paramref name="radius"/>. The view is marked for refresh; nothing changes when the break is the same.
    /// </summary>
    public static ICadDocumentCommand EditBreakOutline(Guid sheetId,Guid viewId,IReadOnlyList<Point2d>? outline,Point2d center,double radius)=>
        new EditDocumentCommand(CommandText.Of("DrawingBreakOutlineStep","Edit broken-out outline"),document=>
        {
            var sheet=document.DrawingSheets[sheetId];var index=sheet.Views.FindIndex(v=>v.Id==viewId);
            if(index<0)throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            var old=sheet.Views[index];
            if(old.Kind!=DrawingViewKind.BrokenOut)throw CadMessage.Failure("Commands.BrokenOutViewBreak","Only a broken-out view has a break outline.");
            TechnicalDrawingView next;
            if(outline is {Count:>0})
            {
                TechnicalDrawingView.ValidateBreakBoundary(outline);var (focus,reach)=TechnicalDrawingView.BreakExtent(outline);
                next=old with{BreakBoundary=[..outline],DetailCenter=focus,DetailRadius=reach};
            }
            else next=old with{BreakBoundary=[],DetailCenter=center,DetailRadius=radius};
            if(next.BreakBoundary.SequenceEqual(old.BreakBoundary)&&next.DetailCenter==old.DetailCenter&&next.DetailRadius==old.DetailRadius)return document;
            next=next with{StaleReason="Refresh requested"};next.Validate(document.Id);
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,sheet with{Views=sheet.Views.SetItem(index,next)})};
        });

    /// <summary>Edits complete view author data without changing its kind, parent or selected sources.</summary>
    public static ICadDocumentCommand EditViewAuthor(Guid sheetId,Guid viewId,string name,Point2d centerMm,double scale,
        Vector3d? sectionNormal,double sectionOffsetMm,Point2d? detailCenter,double detailRadius,DrawingSectionHatching? hatching)=>
        new EditDocumentCommand(CommandText.Of("DrawingEditViewStep","Edit drawing view"),document=>
        {
            var sheet=document.DrawingSheets[sheetId];var index=sheet.Views.FindIndex(v=>v.Id==viewId);
            if(index<0)throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            var old=sheet.Views[index];var next=old with{Name=name,CenterMm=centerMm,Scale=scale,SectionNormal=sectionNormal,
                SectionOffsetMm=sectionOffsetMm,DetailCenter=detailCenter,DetailRadius=detailRadius,Hatching=hatching};
            // A polygon break outline fixes the extent it stores in the circle fields.
            if(!old.BreakBoundary.IsEmpty)next=next with{DetailCenter=old.DetailCenter,DetailRadius=old.DetailRadius};
            next.Validate(document.Id);
            if(hatching is not null&&hatching.Materials.Any(rule=>!document.Materials.ContainsKey(rule.Material)))
                throw CadMessage.Failure("Commands.HatchMaterialMissing","Hatch material is missing.");
            if(next==old)return document;
            bool projectionChanged=scale!=old.Scale&&old.Kind==DrawingViewKind.Section||sectionNormal!=old.SectionNormal||
                sectionOffsetMm!=old.SectionOffsetMm||hatching!=old.Hatching||
                old.Kind==DrawingViewKind.BrokenOut&&(next.DetailCenter!=old.DetailCenter||next.DetailRadius!=old.DetailRadius);
            var views=sheet.Views.ToBuilder();views[index]=projectionChanged?next with{StaleReason="Refresh requested"}:next;
            void MoveChildren(Guid parent,Point2d previous,Point2d current,double ratio)
            {
                for(int i=0;i<views.Count;i++)
                {
                    var child=views[i];if(child.ParentView!=parent)continue;
                    var position=new Point2d(current.X+(child.CenterMm.X-previous.X)*ratio,current.Y+(child.CenterMm.Y-previous.Y)*ratio);
                    views[i]=child with{CenterMm=position,Scale=child.Scale*ratio};
                    MoveChildren(child.Id,child.CenterMm,position,ratio);
                }
            }
            MoveChildren(viewId,old.CenterMm,centerMm,scale/old.Scale);
            var updated=DrawingSheetNotes.FollowViews(sheet,DrawingViewAlignment.Align(sheet with{Views=views.ToImmutable()}));updated.Validate(document.Id);
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)};
        });

    public static ICadDocumentCommand DeleteView(Guid sheetId,Guid viewId)=>
        new EditDocumentCommand(CommandText.Of("DrawingDeleteViewStep","Delete drawing view"),document=>
        {
            var sheet=document.DrawingSheets[sheetId];
            if(sheet.Views.Any(v=>v.ParentView==viewId))throw CadMessage.Failure("Commands.DeleteDependentViews","Delete dependent views first.");
            var removedDatums=sheet.DatumSymbols.Where(d=>d.ViewId==viewId).Select(d=>d.Id).ToHashSet();
            if(sheet.ControlFrames.Any(f=>f.ViewId!=viewId&&f.ReferencedDatumIds.Any(removedDatums.Contains)))
                throw CadMessage.Failure("Commands.DeleteControlFramesConsume","Delete control frames that consume datums on this view first.");
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,DrawingSheetNotes.WithoutView(sheet with
            {Views=[..sheet.Views.Where(v=>v.Id!=viewId)],Dimensions=[..sheet.Dimensions.Where(d=>d.ViewId!=viewId)],
                DatumSymbols=[..sheet.DatumSymbols.Where(d=>d.ViewId!=viewId)],
                ControlFrames=[..sheet.ControlFrames.Where(f=>f.ViewId!=viewId)],Balloons=[..sheet.Balloons.Where(b=>b.ViewId!=viewId)],
                HoleTables=[..sheet.HoleTables.Where(t=>t.ViewId!=viewId)],WeldSymbols=[..sheet.WeldSymbols.Where(w=>w.ViewId!=viewId)],
                SurfaceFinishSymbols=[..sheet.SurfaceFinishSymbols.Where(f=>f.ViewId!=viewId)],CentreMarks=[..sheet.CentreMarks.Where(c=>c.ViewId!=viewId)],
                ModelItems=[..sheet.ModelItems.Where(m=>m.ViewId!=viewId)],
                BendTables=[..sheet.BendTables.Where(t=>t.ViewId!=viewId)],FlatSizes=[..sheet.FlatSizes.Where(s=>s.ViewId!=viewId)]},viewId))};
        });

    public static ICadDocumentCommand AddDimension(Guid sheetId,TechnicalDrawingDimension dimension)=>
        new AddDrawingDimensionCommand(sheetId,dimension);

    public static ICadDocumentCommand ReselectDimension(Guid sheetId,TechnicalDrawingDimension dimension)=>
        new AddDrawingDimensionCommand(sheetId,dimension,true);

    public static ICadDocumentCommand DeleteDimension(Guid sheetId,Guid dimensionId)=>
        new EditDocumentCommand(CommandText.Of("DrawingDeleteDimensionStep","Delete drawing dimension"),document=>
        {
            var sheet=document.DrawingSheets[sheetId];
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,sheet with
                {Dimensions=[..sheet.Dimensions.Where(d=>d.Id!=dimensionId)]})};
        });

    public static ICadDocumentCommand MoveDimension(Guid sheetId,Guid dimensionId,Point2d textPosition,uint? argb=null)=>
        new EditDocumentCommand(CommandText.Of("DrawingMoveDimensionStep","Move drawing dimension"),document=>
        {
            var sheet=document.DrawingSheets[sheetId];
            var index=sheet.Dimensions.FindIndex(d=>d.Id==dimensionId);
            if(index<0)throw CadMessage.Failure("Commands.DrawingDimensionMissing","Drawing dimension is missing.");
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,sheet with
                {Dimensions=sheet.Dimensions.SetItem(index,sheet.Dimensions[index] with
                    {TextPositionMm=textPosition,Argb=argb??sheet.Dimensions[index].Argb})})};
        });

    public static ICadDocumentCommand SetDimensionTolerance(Guid sheetId,Guid dimensionId,double upper,double lower)=>
        new EditDocumentCommand(CommandText.Of("DrawingToleranceStep","Edit drawing tolerance"),document=>
        {
            var sheet=document.DrawingSheets[sheetId];
            var index=sheet.Dimensions.FindIndex(d=>d.Id==dimensionId);
            if(index<0)throw CadMessage.Failure("Commands.DrawingDimensionMissing","Drawing dimension is missing.");
            var dimension=sheet.Dimensions[index] with{UpperTolerance=upper,LowerTolerance=lower,Fit=null};
            dimension.Validate(document.Id);
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,sheet with
                {Dimensions=sheet.Dimensions.SetItem(index,dimension)})};
        });

    /// <summary>An ISO 286 class or fit on a size (null removes it); it replaces plain tolerances.</summary>
    public static ICadDocumentCommand SetDimensionFit(Guid sheetId,Guid dimensionId,string? fit)=>
        new EditDocumentCommand(CommandText.Of("DrawingFitStep","Edit drawing fit"),document=>
        {
            var sheet=document.DrawingSheets[sheetId];var index=sheet.Dimensions.FindIndex(d=>d.Id==dimensionId);
            if(index<0)throw CadMessage.Failure("Commands.DrawingDimensionMissing","Drawing dimension is missing.");
            var dimension=sheet.Dimensions[index];
            dimension=string.IsNullOrWhiteSpace(fit)?dimension with{Fit=null}:dimension with{Fit=fit.Trim(),UpperTolerance=0,LowerTolerance=0};
            dimension.Validate(document.Id);
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,sheet with{Dimensions=sheet.Dimensions.SetItem(index,dimension)})};
        });

    /// <summary>Leaves stretches of a view out of the drawing, or (empty) draws all of it again. Its projection and sizes do not change.</summary>
    public static ICadDocumentCommand SetViewGaps(Guid sheetId,Guid viewId,IReadOnlyList<DrawingViewGap> gaps)=>
        new EditDocumentCommand(CommandText.Of("DrawingViewGapsStep","Edit view gaps"),document=>
        {
            var sheet=document.DrawingSheets[sheetId];var index=sheet.Views.FindIndex(v=>v.Id==viewId);
            if(index<0)throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            var next=sheet with{Views=sheet.Views.SetItem(index,sheet.Views[index] with{Gaps=[..gaps]})};next.Validate(document.Id);
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,next)};
        });

    /// <summary>The distance between stacked baseline dimensions on paper.</summary>
    public const double BaselineStepMm=8;
    /// <summary>
    /// The next dimension of a baseline or ordinate set: from the same first datum, in the same direction, to another datum. A baseline dimension
    /// stands one step further out than the set so far; an ordinate stands on the line of the others.
    /// </summary>
    public static TechnicalDrawingDimension NextInSet(TechnicalDrawingSheet sheet,TechnicalDrawingDimension member,AssemblyDatumReference second,double along)
    {
        if(!DrawingLinearDimensions.IsDirectional(member.Kind))throw CadMessage.Failure("Commands.ChooseHorizontalVerticalOrdinate","Choose a horizontal, vertical or ordinate dimension to continue from.");
        bool alongX=DrawingLinearDimensions.IsAlongX(member.Kind);var set=sheet.Dimensions.Where(d=>d.ViewId==member.ViewId&&d.Kind==member.Kind&&d.First==member.First).ToArray();
        double Across(TechnicalDrawingDimension d)=>alongX?d.TextPositionMm.Y:d.TextPositionMm.X;
        double level=Across(member);
        if(!DrawingLinearDimensions.IsOrdinate(member.Kind))
        {
            double centre=alongX?sheet.Views.Single(v=>v.Id==member.ViewId).CenterMm.Y:sheet.Views.Single(v=>v.Id==member.ViewId).CenterMm.X;
            level=level>=centre?set.Max(Across)+BaselineStepMm:set.Min(Across)-BaselineStepMm;
        }
        return new(Guid.NewGuid(),member.ViewId,member.Kind,member.First,second,alongX?new(along,level):new(level,along),0,member.Argb);
    }

    public static ICadDocumentCommand Refresh()=>new EditDocumentCommand(CommandText.Of("DrawingRefresh","Refresh projections"),document=>
        document with{DrawingSheets=document.DrawingSheets.ToImmutableDictionary(pair=>pair.Key,pair=>pair.Value with
            {Views=[..pair.Value.Views.Select(v=>v with{StaleReason="Refresh requested"})]})});

    /// <summary>
    /// 2026-12-14: brings the drawings up to date without projecting the current views again: the views that are not current (deferred,
    /// refresh requested, failed) are projected again and every size, annotation and table is checked against the model, as after any edit.
    /// One undo step; used when the drawing window closes with updates deferred and before drawings are delivered.
    /// </summary>
    public static ICadDocumentCommand RefreshStale()=>new EditDocumentCommand(CommandText.Of("DrawingRefresh","Refresh projections"),document=>
    {
        // A new set of the same sheets: the update that follows any edit of the drawings does the rest (a stale view is projected again).
        var sheets=ImmutableDictionary.CreateBuilder<Guid,TechnicalDrawingSheet>();sheets.AddRange(document.DrawingSheets);
        return document with{DrawingSheets=sheets.ToImmutable()};
    });

    public static ICadDocumentCommand SetSectionHatching(Guid sheetId,Guid viewId,DrawingSectionHatching settings)=>
        new EditDocumentCommand(CommandText.Of("DrawingHatchingStep","Edit section hatching"),document=>
        {
            settings.Validate();
            if(settings.Materials.Any(rule=>!document.Materials.ContainsKey(rule.Material)))
                throw CadMessage.Failure("Commands.HatchRuleReferencesMissing","A hatch rule references a missing material.");
            var sheet=document.DrawingSheets[sheetId];var index=sheet.Views.FindIndex(v=>v.Id==viewId);
            if(index<0||sheet.Views[index].Kind!=DrawingViewKind.Section)
                throw CadMessage.Failure("Commands.SelectBaseSectionView","Select the base section view to edit its hatch rules.");
            var view=sheet.Views[index] with{Hatching=settings,StaleReason="Refresh requested"};
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,
                sheet with{Views=sheet.Views.SetItem(index,view)})};
        });

    private sealed class ReselectDrawingViewCommand(Guid sheetId,Guid viewId,OccurrencePath? path):ICadDocumentCommand
    {
        public string Name=>CommandText.Of("DrawingReselectViewStep","Reselect drawing view source");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var doc=context.Snapshot;var sheet=doc.DrawingSheets[sheetId];
            var index=sheet.Views.FindIndex(v=>v.Id==viewId);
            if(index<0)throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            // 2026-12-10: a flat-pattern view shows the one sheet-metal body under the occurrence.
            if(sheet.Views[index].Kind==DrawingViewKind.FlatPattern)return await SheetMetalFlatViewCommands.ReselectBody(sheetId,viewId,path,null).PrepareAsync(context,token).ConfigureAwait(false);
            var existing=sheet.Views[index];var inputs=DrawingInputs.Capture(doc,path);
            if(existing.Kind==DrawingViewKind.Detail)
                throw CadMessage.Failure("Commands.ReselectParentProjectionDetail","Reselect the parent projection of a detail view.");
            var projection=await DrawingInputs.ProjectAsync(context,doc,inputs,existing,existing.Scale,token).ConfigureAwait(false);
            var view=existing with{Sources=[..inputs.Select(i=>DrawingInputs.Source(doc,i))],
                Strokes=projection.Strokes,StaleReason=null};
            var dimensions=sheet.Dimensions.Select(d=>d.ViewId==viewId?d with
                {StaleReason="View source changed; reselect dimension datums."}:d).ToImmutableArray();
            return new((doc with{DrawingSheets=doc.DrawingSheets.SetItem(sheetId,sheet with
                {Views=sheet.Views.SetItem(index,view),Dimensions=dimensions})}).WithNewState());
        }
    }

    private sealed class AddDrawingViewCommand(Guid sheetId,Guid viewId,string name,DrawingViewKind kind,
        Point2d center,double scale,OccurrencePath? sourcePath,Guid? parentView,
        Vector3d? normal,double offset,Point2d? detailCenter,double detailRadius,DrawingSectionHatching? hatching,IReadOnlyList<Point2d>? breakBoundary=null,TechnicalDrawingView? sourceFrom=null):ICadDocumentCommand
    {
        public string Name=>CommandText.Of("DrawingAddViewStep","Create drawing view");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;var sheet=document.DrawingSheets[sheetId];
            if(sheet.Views.Any(v=>v.Id==viewId))throw CadMessage.Failure("Commands.DrawingViewIDExists","Drawing view ID already exists.");
            // 2026-12-10: a flat-pattern view develops the one sheet-metal body under the occurrence; no view hangs on one.
            if(kind==DrawingViewKind.FlatPattern)
                return await SheetMetalFlatViewCommands.AddView(sheetId,viewId,name,center,scale,sourcePath,null).PrepareAsync(context,token).ConfigureAwait(false);
            if(sheet.Views.FirstOrDefault(v=>v.Id==parentView)?.Kind==DrawingViewKind.FlatPattern)
                throw CadMessage.Failure("Commands.FlatPatternViewNoChildren","A flat-pattern view has no section, detail or projected views; add them from a view of the folded body.");
            if(hatching is not null)
            {
                hatching.Validate();
                if(kind is not (DrawingViewKind.Section or DrawingViewKind.BrokenOut)||hatching.Materials.Any(rule=>!document.Materials.ContainsKey(rule.Material)))
                    throw CadMessage.Failure("Commands.InvalidSectionHatchOwner","Invalid section hatch owner or material.");
            }
            TechnicalDrawingView view;
            if(kind==DrawingViewKind.Detail)
            {
                var parent=sheet.Views.SingleOrDefault(v=>v.Id==parentView)??
                    throw CadMessage.Failure("Commands.SelectParentProjectionDetail","Select a parent projection for the detail view.");
                if(parent.Kind==DrawingViewKind.Detail||parent.StaleReason is not null)
                    throw CadMessage.Failure("Commands.DetailViewsRequireCurrent","Detail views require a current base projection.");
                var detailStrokes=await DrawingInputs.DetailStrokesAsync(context,document,parent,scale,token).ConfigureAwait(false);
                view=new(viewId,name,kind,parentView,center,scale,parent.Sources,detailStrokes,null)
                    {DetailCenter=detailCenter,DetailRadius=detailRadius};
            }
            else
            {
                // 2026-12-09: a view cut from a line on its parent draws what the parent draws.
                var inputs=sourceFrom is null?DrawingInputs.Capture(document,sourcePath):DrawingInputs.Current(document,sourceFrom);
                if(!double.IsFinite(scale)||scale is <.0001 or >10000)
                    throw CadMessage.Failure("Commands.InvalidDrawingViewScale","Invalid drawing view scale.");
                view=new(viewId,name,kind,parentView,center,scale,
                    [..inputs.Select(i=>DrawingInputs.Source(document,i))],[],null,normal,offset){Hatching=hatching};
                if(kind==DrawingViewKind.BrokenOut)view=view with{DetailCenter=detailCenter,DetailRadius=detailRadius};
                if(breakBoundary is {Count:>0})
                {
                    if(kind!=DrawingViewKind.BrokenOut)throw CadMessage.Failure("Commands.BrokenOutViewBreak","Only a broken-out view has a break outline.");
                    TechnicalDrawingView.ValidateBreakBoundary(breakBoundary);var (focus,reach)=TechnicalDrawingView.BreakExtent(breakBoundary);
                    view=view with{BreakBoundary=[..breakBoundary],DetailCenter=focus,DetailRadius=reach};
                }
                view.Validate(document.Id);
                var projection=await DrawingInputs.ProjectAsync(context,document,inputs,view,scale,token).ConfigureAwait(false);
                view=view with{Strokes=projection.Strokes};
            }
            var updated=sheet with{Views=sheet.Views.Add(view)};updated.Validate(document.Id);
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)}).WithNewState());
        }
    }

    private sealed class AddDrawingDimensionCommand(Guid sheetId,TechnicalDrawingDimension dimension,bool replace=false):ICadDocumentCommand
    {
        public string Name=>replace?CommandText.Of("DrawingReselectDimensionStep","Reselect drawing dimension"):CommandText.Of("DrawingAddDimensionStep","Add drawing dimension");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;var sheet=document.DrawingSheets[sheetId];
            dimension.Validate(document.Id);
            var view=sheet.Views.Single(v=>v.Id==dimension.ViewId);
            var index=sheet.Dimensions.FindIndex(d=>d.Id==dimension.Id);
            if(replace?index<0:index>=0)throw CadMessage.Failure("Commands.DrawingDimensionIdentityMatch","Drawing dimension identity does not match the edit.");
            await DrawingInputs.VerifyDatumAsync(context,dimension.First,view,token).ConfigureAwait(false);
            if(dimension.Second is {} second)
                await DrawingInputs.VerifyDatumAsync(context,second,view,token).ConfigureAwait(false);
            var value=await DrawingInputs.ValueAsync(context,document,dimension,sheet,token).ConfigureAwait(false);
            // A reselected dimension keeps what it was: a hole callout is proved again on the newly picked wall, a chamfer keeps its length.
            var previous=replace?sheet.Dimensions[index]:null;
            var verified=dimension with{Value=value,StaleReason=null,
                Hole=dimension.Hole is {} hole?await DrawingInputs.VerifyHoleAsync(context,hole,token).ConfigureAwait(false):
                    previous?.Hole is not null&&dimension.Kind==DrawingMeasureKind.Diameter?await DrawingInputs.HoleAtAsync(context,dimension.First,token).ConfigureAwait(false):null,
                Chamfer=dimension.Chamfer||previous?.Chamfer==true&&dimension.Kind==DrawingMeasureKind.Angle};
            // The tolerances stay with the dimension too, when its kind can still have them.
            if(previous is not null&&dimension is {UpperTolerance:0,LowerTolerance:0,Fit:null})
                verified=verified with{UpperTolerance=previous.UpperTolerance,LowerTolerance=previous.LowerTolerance,
                    Fit=previous.Fit is not null&&dimension.Kind is DrawingMeasureKind.Diameter or DrawingMeasureKind.Length or DrawingMeasureKind.Horizontal or DrawingMeasureKind.Vertical?previous.Fit:null};
            var updated=sheet with{Dimensions=replace?sheet.Dimensions.SetItem(index,verified):sheet.Dimensions.Add(verified)};
            updated.Validate(document.Id);
            // 2026-12-09: a chamfer asked for by hand (or reselected) gives its legs, measured on the drawn view, or is refused.
            if(verified.Chamfer&&!DrawingChamfers.ShowsLegs(updated,view,verified))
                throw CadMessage.Failure("Commands.ChamferNotDrawn","Pick the face beside the chamfer, then the chamfer, both seen edge-on as lines with the chamfer drawn between them.");
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)}).WithNewState());
        }
    }
}

internal static class DrawingInputs
{
    /// <summary>
    /// 2026-12-09: the value of a dimension: an arc length from the sweep the kernel reads on the BRep (refused for a whole circle,
    /// which has a diameter instead), every other kind from its datums as <see cref="Measure"/> measures it.
    /// </summary>
    internal static async Task<double> ValueAsync(DocumentCommandContext context,DocumentSnapshot document,TechnicalDrawingDimension dimension,
        TechnicalDrawingSheet sheet,CancellationToken token)
    {
        DrawingSectionPathChecks.CheckDimension(document,sheet,dimension);
        if(dimension.Kind!=DrawingMeasureKind.ArcLength)return Measure(document,dimension,sheet);
        var arcs=context.Kernel as IDrawingArcResolver??throw new NotSupportedException("Drawing arc resolver unavailable.");
        double sweep=await arcs.ResolveArcSweepAsync(document,dimension.First,context.Assets,token).ConfigureAwait(false);
        if(sweep>=Math.Tau-1e-9)throw CadMessage.Failure("Commands.ArcLengthWholeCircle","A whole circle has no arc length; give its diameter.");
        return dimension.First.RadiusMm*sweep;
    }

    /// <summary>Projects <paramref name="view"/>'s kind: a broken-out view through its own kernel call, every other kind as before.</summary>
    internal static Task<DrawingProjectionResult> ProjectAsync(DocumentCommandContext context,DocumentSnapshot document,
        IReadOnlyList<GeometryInstance> inputs,TechnicalDrawingView view,double scale,CancellationToken token)
    {
        var patterns=HatchPatterns(document,inputs,view,scale);
        if(view.Kind==DrawingViewKind.BrokenOut)
        {
            var brokenOut=context.Kernel as IBrokenOutDrawingKernel??throw new NotSupportedException("Broken-out drawing kernel unavailable.");
            return brokenOut.ProjectBrokenOutAsync(inputs,view.SectionNormal!.Value,view.SectionOffsetMm,view.DetailCenter!.Value,view.DetailRadius,
                context.Assets,token,patterns,view.BreakBoundary.IsEmpty?null:view.BreakBoundary);
        }
        // 2026-12-10: a stepped or aligned section through its own kernel call.
        if(view.SectionPath is {} path)
        {
            var paths=context.Kernel as ISectionPathDrawingKernel??throw new NotSupportedException("Stepped and aligned section kernel unavailable.");
            return paths.ProjectSectionPathAsync(inputs,path,view.SectionNormal!.Value,view.SectionOffsetMm,context.Assets,token,patterns);
        }
        var kernel=context.Kernel as ITechnicalDrawingKernel??throw new NotSupportedException("Drawing kernel unavailable.");
        return kernel.ProjectAsync(inputs,view.Kind,view.SectionNormal,view.SectionOffsetMm,context.Assets,token,sectionHatchPatterns:patterns);
    }
    internal static SectionHatchPattern[] HatchPatterns(DocumentSnapshot document,IReadOnlyList<GeometryInstance> inputs,
        TechnicalDrawingView section,double scale)
    {
        var settings=section.Hatching??DrawingSectionHatching.Automatic;
        settings.Validate();
        return inputs.Select((input,index)=>
        {
            var style=settings.ForSource(document.Bodies[input.BodyId].MaterialId,index);
            return new SectionHatchPattern(style.AngleDegrees,style.SpacingMm/scale,style.Enabled);
        }).ToArray();
    }

    internal static async Task<ImmutableArray<DrawingStroke>> DetailStrokesAsync(DocumentCommandContext context,
        DocumentSnapshot document,TechnicalDrawingView parent,double scale,CancellationToken token)
    {
        if(!double.IsFinite(scale)||scale is <.0001 or >10000)
            throw CadMessage.Failure("Commands.InvalidDrawingViewScale","Invalid drawing view scale.");
        if(parent.Kind!=DrawingViewKind.Section)return parent.Strokes;
        var inputs=new List<GeometryInstance>();
        foreach(var source in parent.Sources)
        {
            if(!Resolve(document,source,out var input)||input is null)
                throw CadMessage.Failure("Commands.DetailSectionSourceMissing","A detail section source is missing or stale.");
            inputs.Add(input);
        }
        if(parent.SectionPath is not null)return (await ProjectAsync(context,document,inputs,parent,scale,token).ConfigureAwait(false)).Strokes;
        var kernel=context.Kernel as ITechnicalDrawingKernel??throw new NotSupportedException("Drawing kernel unavailable.");
        var projection=await kernel.ProjectAsync(inputs,parent.Kind,parent.SectionNormal,parent.SectionOffsetMm,
            context.Assets,token,sectionHatchPatterns:HatchPatterns(document,inputs,parent,scale)).ConfigureAwait(false);
        return projection.Strokes;
    }

    public static ImmutableArray<GeometryInstance> Capture(DocumentSnapshot document,OccurrencePath? path)
    {
        if(path is not null&&path.DocumentId!=document.Id)throw CadMessage.Failure("Commands.DrawingSourceBelongsAnother","Drawing source belongs to another document.");
        var inputs=ImmutableArray.CreateBuilder<GeometryInstance>();
        foreach(var occurrence in document.EnumerateOccurrences())
        {
            if(path is not null&&!occurrence.Path.Equals(path)&&!occurrence.Path.Slots.Take(path.Slots.Length).SequenceEqual(path.Slots))continue;
            if(document.Definitions[occurrence.DefinitionId] is not PartDefinition part)continue;
            foreach(var id in part.Bodies)
            {
                var body=document.Bodies[id];if(body.Geometry.Kind==BodyKind.Empty||body.Producer is {} producer&&document.Features[producer].IsStale)continue;
                inputs.Add(new(occurrence.Path,id,body.Geometry,occurrence.WorldTransform));
                if(inputs.Count>256)throw CadMessage.Failure("Commands.DrawingViewSupportsMost","A drawing view supports at most 256 body instances.");
            }
        }
        if(inputs.Count==0)throw CadMessage.Failure("Commands.DrawingSourceModelGeometry","Drawing source has no model geometry.");
        GeometryInstanceGuard.Validate(document,inputs.ToArray());return inputs.ToImmutable();
    }

    /// <summary>2026-12-09: the current instances of what <paramref name="view"/> draws, refused when one of them has gone.</summary>
    public static ImmutableArray<GeometryInstance> Current(DocumentSnapshot document,TechnicalDrawingView view)
    {
        var inputs=ImmutableArray.CreateBuilder<GeometryInstance>(view.Sources.Length);
        foreach(var source in view.Sources)
            inputs.Add(Resolve(document,source,out var input)&&input is not null?input:
                throw CadMessage.Failure("Commands.ProjectedViewNeedsCurrentParent","Refresh the parent view before projecting from it."));
        return inputs.MoveToImmutable();
    }

    public static DrawingSource Source(DocumentSnapshot document,GeometryInstance input)=>new(input.Path,input.BodyId,
        document.Bodies[input.BodyId].Producer,input.Geometry.Revision,input.Geometry.AssetId,input.WorldTransform);

    public static bool Resolve(DocumentSnapshot document,DrawingSource source,out GeometryInstance? input)
    {
        input=null;
        var occurrence=document.EnumerateOccurrences().FirstOrDefault(o=>o.Path.Equals(source.Path));
        if(occurrence is null||document.Definitions[occurrence.DefinitionId] is not PartDefinition part||
           !part.Bodies.Contains(source.Body)||!document.Bodies.TryGetValue(source.Body,out var body)||
           body.Producer!=source.Feature||
           body.Geometry.Kind==BodyKind.Empty||body.Producer is {} producer&&document.Features[producer].IsStale)return false;
        input=new(source.Path,source.Body,body.Geometry,occurrence.WorldTransform);return true;
    }

    public static async Task VerifyDatumAsync(DocumentCommandContext context,AssemblyDatumReference datum,
        TechnicalDrawingView view,CancellationToken token)
    {
        if(!view.Sources.Any(s=>s.Path.Equals(datum.Path)&&s.Body==datum.BodyId))
            throw CadMessage.Failure("Commands.DimensionDatumBelongDrawing","Dimension datum does not belong to its drawing view.");
        var resolver=context.Kernel as IAssemblyDatumResolver??throw new NotSupportedException("Analytic datum resolver unavailable.");
        var actual=await resolver.ResolveAssemblyDatumAsync(context.Snapshot,datum.Path,datum.BodyId,
            datum.FullTopologyIndex,datum.Fingerprint,context.Assets,token).ConfigureAwait(false);
        if(actual!=datum)throw CadMessage.Failure("Commands.DrawingDimensionDatumDiffers","Drawing dimension datum differs from the original BRep.");
    }

    /// <summary>The hole of a hole callout proved again on the current solid: the same hole wall and sizes, with the current
    /// specification of the hole feature (a changed thread or standard follows the feature).</summary>
    public static async Task<DrawingHoleEvidence> VerifyHoleAsync(DocumentCommandContext context,DrawingHoleEvidence hole,CancellationToken token)
    {
        var resolver=context.Kernel as IDrawingHoleResolver??throw new NotSupportedException("Current manufacturing hole inspection unavailable.");
        var actual=await resolver.ResolveDrawingHoleAsync(context.Snapshot,hole.Source,context.Assets,token).ConfigureAwait(false);
        if(!hole.SameProof(actual with{SpecificationSource=hole.SpecificationSource,AuthoredFeature=hole.AuthoredFeature,Standard=hole.Standard,Thread=hole.Thread}))
            throw CadMessage.Failure("Commands.HoleCalloutChangedReselect","The hole of the callout changed; reselect it.");
        return hole.SameProof(actual)?hole:actual;
    }

    /// <summary>The hole whose wall is this round face, proved on the current solid; null when the face is not the wall of a hole
    /// (a boss, or the counterbore or countersink of a hole) or the kernel cannot inspect holes.</summary>
    public static async Task<DrawingHoleEvidence?> HoleAtAsync(DocumentCommandContext context,AssemblyDatumReference wall,CancellationToken token)
    {
        if(wall.Geometry!=AssemblyDatumGeometry.CylinderFace||context.Kernel is not IDrawingTopologyResolver topology||
           context.Kernel is not IDrawingHoleResolver holes)return null;
        try
        {
            var reference=await topology.ResolveDrawingTopologyAsync(context.Snapshot,wall.Path,wall.BodyId,wall.FullTopologyIndex,
                wall.Fingerprint,context.Assets,token).ConfigureAwait(false);
            var hole=await holes.ResolveDrawingHoleAsync(context.Snapshot,reference,context.Assets,token).ConfigureAwait(false);
            return hole.Source.FullTopologyIndex==wall.FullTopologyIndex&&hole.Source.Revision==wall.Revision&&
                Math.Abs(hole.DiameterMm-2*wall.RadiusMm)<=1e-6?hole:null;
        }
        catch(Exception error) when(error is not OperationCanceledException){return null;}
    }

    /// <summary>Between two parallel planar faces the distance is measured square to them, as in other CAD drawings; otherwise point to point.</summary>
    private static double Distance(RigidTransform3d a,AssemblyDatumReference first,RigidTransform3d b,AssemblyDatumReference second)
    {
        var between=b.Apply(second.LocalPoint)-a.Apply(first.LocalPoint);
        var u=a.Rotation.Rotate(first.LocalAxis);var v=b.Rotation.Rotate(second.LocalAxis);
        bool planeA=first.Geometry==AssemblyDatumGeometry.PlaneFace,planeB=second.Geometry==AssemblyDatumGeometry.PlaneFace;
        bool axisA=first.Geometry==AssemblyDatumGeometry.CylinderFace,axisB=second.Geometry==AssemblyDatumGeometry.CylinderFace;
        // Parallel planes: the gap between them.
        if(planeA&&planeB&&Math.Abs(u.Dot(v))>1-1e-9)return Math.Abs(between.Dot(u));
        // A plane and a round face whose axis runs along it: from the plane to the axis (a hole's position).
        if(planeA&&axisB&&Math.Abs(u.Dot(v))<1e-9)return Math.Abs(between.Dot(u));
        if(axisA&&planeB&&Math.Abs(u.Dot(v))<1e-9)return Math.Abs(between.Dot(v));
        // A plane and a sphere: from the plane to the sphere's centre.
        if(planeA&&second.Geometry==AssemblyDatumGeometry.SphereFace)return Math.Abs(between.Dot(u));
        if(planeB&&first.Geometry==AssemblyDatumGeometry.SphereFace)return Math.Abs(between.Dot(v));
        // Two parallel axes: the distance between them (hole spacing).
        if(axisA&&axisB&&Math.Abs(u.Dot(v))>1-1e-9)return(between-u*between.Dot(u)).Length;
        return between.Length;
    }
    public static double Measure(DocumentSnapshot document,TechnicalDrawingDimension dimension,TechnicalDrawingSheet sheet)
    {
        if(DrawingLinearDimensions.IsDirectional(dimension.Kind))
        {
            var worlds=document.EnumerateOccurrences().ToDictionary(o=>o.Path,o=>o.WorldTransform);
            var view=sheet.Views.Single(v=>v.Id==dimension.ViewId);var projection=view.Kind==DrawingViewKind.Detail?sheet.Views.Single(v=>v.Id==view.ParentView):view;
            var direction=DrawingLinearDimensions.Axis(projection,DrawingLinearDimensions.IsAlongX(dimension.Kind));
            double At(AssemblyDatumReference datum)=>worlds.TryGetValue(datum.Path,out var world)?DrawingLinearDimensions.Coordinate(datum,DrawingSectionPaths.Placement(projection,datum,world),direction):
                throw CadMessage.Failure("Commands.DrawingDatumInstanceMissing","Drawing datum instance is missing.");
            double difference=At(dimension.Second!)-At(dimension.First);
            return DrawingLinearDimensions.IsOrdinate(dimension.Kind)?difference:Math.Abs(difference);
        }
        var positions=document.EnumerateOccurrences().ToDictionary(o=>o.Path,o=>o.WorldTransform);
        var first=dimension.First;
        if(!positions.TryGetValue(first.Path,out var a))throw CadMessage.Failure("Commands.DrawingDatumInstanceMissing","Drawing datum instance is missing.");
        // 2026-12-10: on an aligned section each face is measured where the view draws it.
        var drawnIn=DrawingSectionPathChecks.Projection(sheet,sheet.Views.Single(v=>v.Id==dimension.ViewId));
        RigidTransform3d Placed(AssemblyDatumReference datum,RigidTransform3d world)=>DrawingSectionPaths.Placement(drawnIn,datum,world);
        return dimension.Kind switch
        {
            DrawingMeasureKind.Radius=>first.RadiusMm,
            DrawingMeasureKind.Diameter=>first.RadiusMm*2,
            DrawingMeasureKind.Length when dimension.Second is {} second=>Distance(Placed(first,a),first,Placed(second,positions[second.Path]),second),
            DrawingMeasureKind.Angle when dimension.Second is {} second=>
                Math.Acos(Math.Clamp(Placed(first,a).Rotation.Rotate(first.LocalAxis).Dot(
                    Placed(second,positions[second.Path]).Rotation.Rotate(second.LocalAxis)),-1,1))*180/Math.PI,
            _=>throw new CadValidationException("Unsupported drawing measure.")
        };
    }
}
