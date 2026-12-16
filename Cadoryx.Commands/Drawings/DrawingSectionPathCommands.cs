using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.Commands.Drawings;

/// <summary>
/// 2026-12-10: stepped and aligned sections (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): a section cut along a line of several
/// segments drawn on its parent, and the cutting line of a section redrawn in place, each one undo step. A redrawn section keeps its
/// name, place, scale, hatching and the sizes and annotations that still find their geometry; the others are marked stale.
/// </summary>
public static class DrawingSectionPathCommands
{
    /// <summary>
    /// A stepped or aligned section of <paramref name="parentId"/> cut along <paramref name="cornersPage"/> (page points, one per
    /// corner), placed at <paramref name="placePage"/> and seen from that side of the first segment.
    /// </summary>
    public static ICadDocumentCommand AddSection(Guid sheetId,Guid parentId,DrawingSectionPathKind kind,IReadOnlyList<Point2d> cornersPage,Point2d placePage)=>
        new AddCommand(sheetId,parentId,kind,[..cornersPage],placePage);

    /// <summary>
    /// The cutting line of the section <paramref name="viewId"/> drawn again on its parent: straight (two corners, no
    /// <paramref name="kind"/>), stepped or aligned, seen from the side of <paramref name="sidePage"/>.
    /// </summary>
    public static ICadDocumentCommand RedrawLine(Guid sheetId,Guid viewId,DrawingSectionPathKind? kind,IReadOnlyList<Point2d> cornersPage,Point2d sidePage)=>
        new RedrawCommand(sheetId,viewId,kind,[..cornersPage],sidePage);

    /// <summary>Refuses, with the reason, a line that cannot cut exactly (its shape, its steps, its angle, a side on the line itself) before any work.</summary>
    public static void CheckLine(TechnicalDrawingView parent,DrawingSectionPathKind? kind,IReadOnlyList<Point2d> cornersPage,Point2d sidePage)=>
        Cut(parent,kind,[..cornersPage],sidePage);

    private static TechnicalDrawingSheet Sheet(DocumentSnapshot document,Guid sheetId)=>document.DrawingSheets.GetValueOrDefault(sheetId)??
        throw CadMessage.Failure("Commands.DrawingSheetMissing","The drawing sheet is missing.");

    private static (Vector3d Normal,double Offset,DrawingSectionPath? Path) Cut(TechnicalDrawingView parent,DrawingSectionPathKind? kind,
        ImmutableArray<Point2d> cornersPage,Point2d sidePage)
    {
        if(parent.StaleReason is not null||DrawingViewMap.Create(parent) is not {} map)
            throw CadMessage.Failure("Commands.ProjectedViewNeedsCurrentParent","Refresh the parent view before projecting from it.");
        if(cornersPage.Length is <2 or >DrawingSectionPath.MaximumPoints||cornersPage.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Y))||
           !double.IsFinite(sidePage.X)||!double.IsFinite(sidePage.Y))
            throw CadMessage.Failure("Db.InvalidSectionPath","Invalid stepped or aligned cutting line.");
        var corners=cornersPage.Select(map.ToView).ToArray();var at=map.ToView(sidePage);var a=corners[0];var b=corners[1];
        // A place on the first segment's line has no side to be seen from.
        double side=(b.X-a.X)*(at.Y-a.Y)-(b.Y-a.Y)*(at.X-a.X);
        if(Math.Abs(side)<1e-9*Math.Max(1,double.Hypot(b.X-a.X,b.Y-a.Y)*double.Hypot(at.X-a.X,at.Y-a.Y)))
            throw CadMessage.Failure("Commands.CutViewPlaceBeside","Place the view beside the line, on the side it is seen from.");
        var viewer=new Point2d(at.X-a.X,at.Y-a.Y);
        if(kind is not {} pathKind)
        {
            if(corners.Length!=2)throw CadMessage.Failure("Commands.StraightSectionTwoPoints","A straight cutting line has two ends; choose a stepped or an aligned section for more.");
            var (normal,offset)=DrawingSectionLines.Plane(parent,a,b,viewer);return(normal,offset,null);
        }
        var cut=DrawingSectionPaths.Create(parent,pathKind,corners,viewer);
        return(cut.Normal,cut.OffsetMm,cut.Path);
    }

    private sealed class AddCommand(Guid sheetId,Guid parentId,DrawingSectionPathKind kind,ImmutableArray<Point2d> cornersPage,Point2d placePage):ICadDocumentCommand
    {
        public string Name=>kind==DrawingSectionPathKind.Aligned?CommandText.Of("DrawingAlignedSectionStep","Add aligned section"):CommandText.Of("DrawingSteppedSectionStep","Add stepped section");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;var sheet=Sheet(document,sheetId);
            var parent=sheet.Views.FirstOrDefault(v=>v.Id==parentId)??throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            var (normal,offset,path)=Cut(parent,kind,cornersPage,placePage);
            // A section draws what its parent draws.
            var inputs=DrawingInputs.Current(document,parent);
            var view=new TechnicalDrawingView(Guid.NewGuid(),DrawingSectionLines.NextName(sheet),DrawingViewKind.Section,parent.Id,placePage,parent.Scale,
                [..inputs.Select(i=>DrawingInputs.Source(document,i))],[],null,normal,offset){SectionPath=path};
            view.Validate(document.Id);
            var projection=await DrawingInputs.ProjectAsync(context,document,inputs,view,view.Scale,token).ConfigureAwait(false);
            var updated=sheet with{Views=sheet.Views.Add(view with{Strokes=projection.Strokes})};updated.Validate(document.Id);
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)}).WithNewState());
        }
    }

    private sealed class RedrawCommand(Guid sheetId,Guid viewId,DrawingSectionPathKind? kind,ImmutableArray<Point2d> cornersPage,Point2d sidePage):ICadDocumentCommand
    {
        public string Name=>CommandText.Of("DrawingRedrawSectionLine","Redraw cutting line");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;var sheet=Sheet(document,sheetId);
            int index=sheet.Views.FindIndex(v=>v.Id==viewId);
            if(index<0)throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            var old=sheet.Views[index];
            if(old.Kind!=DrawingViewKind.Section||old.ParentView is not {} parentId)
                throw CadMessage.Failure("Commands.RedrawLineNeedsSection","Only a section cut from a parent view has a cutting line to redraw.");
            var parent=sheet.Views.FirstOrDefault(v=>v.Id==parentId)??throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            var (normal,offset,path)=Cut(parent,kind,cornersPage,sidePage);
            var inputs=DrawingInputs.Current(document,old);
            var view=old with{SectionNormal=normal,SectionOffsetMm=offset,SectionPath=path,StaleReason=null,
                Sources=[..inputs.Select(i=>DrawingInputs.Source(document,i))]};
            view.Validate(document.Id);
            view=view with{Strokes=(await DrawingInputs.ProjectAsync(context,document,inputs,view,view.Scale,token).ConfigureAwait(false)).Strokes};
            var views=sheet.Views.SetItem(index,view).ToBuilder();var drawn=new HashSet<Guid>{view.Id};
            // Its details show the new cut.
            for(int i=0;i<views.Count;i++)
            {
                if(views[i].Kind!=DrawingViewKind.Detail||views[i].ParentView!=view.Id)continue;
                drawn.Add(views[i].Id);
                try{views[i]=views[i] with{Sources=view.Sources,StaleReason=null,
                    Strokes=await DrawingInputs.DetailStrokesAsync(context,document,view,views[i].Scale,token).ConfigureAwait(false)};}
                catch(Exception error) when(error is not OperationCanceledException)
                {views[i]=views[i] with{StaleReason="Detail section projection failed: "+error.Message};}
            }
            var next=sheet with{Views=views.ToImmutable()};
            var redrawn=document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,next)};
            var current=new DocumentCommandContext(redrawn,context.Generation,context.Assets,context.Kernel);
            // Sizes are measured again where the new cut draws them; one that no longer can be is marked stale.
            var dimensions=next.Dimensions.ToBuilder();
            for(int i=0;i<dimensions.Count;i++)
            {
                var dimension=dimensions[i];if(!drawn.Contains(dimension.ViewId))continue;
                var on=next.Views.First(v=>v.Id==dimension.ViewId);
                try
                {
                    await DrawingInputs.VerifyDatumAsync(current,dimension.First,on,token).ConfigureAwait(false);
                    if(dimension.Second is {} second)await DrawingInputs.VerifyDatumAsync(current,second,on,token).ConfigureAwait(false);
                    dimensions[i]=dimension with{Value=await DrawingInputs.ValueAsync(current,redrawn,dimension,next,token).ConfigureAwait(false),StaleReason=null};
                }
                catch(Exception error) when(error is not OperationCanceledException)
                {dimensions[i]=dimension with{StaleReason="Dimension reference is stale: "+error.Message};}
            }
            next=next with{Dimensions=dimensions.ToImmutable(),ModelItems=DrawingModelItems.Refresh(redrawn,next)};
            next=await UpdateDrawingAnnotations.PrepareAsync(current,next,token).ConfigureAwait(false);
            next=await DrawingHoleTableCommands.UpdateAsync(current,next,token).ConfigureAwait(false);
            next.Validate(document.Id);
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,next)}).WithNewState());
        }
    }
}

/// <summary>
/// 2026-12-10: sizes and annotations on an aligned section (see <see cref="DrawingSectionPaths"/>). A size is measured where the view
/// draws its faces, so on the turned part it is true; a face on the bend, and a chamfer on the turned part, are refused. Annotations and
/// hole tables are kept off the turned part.
/// </summary>
internal static class DrawingSectionPathChecks
{
    /// <summary>The view whose projection <paramref name="view"/> draws: a detail view draws its parent's.</summary>
    internal static TechnicalDrawingView Projection(DocumentSnapshot document,TechnicalDrawingView view)=>
        view.Kind==DrawingViewKind.Detail&&view.ParentView is {} parent&&
        document.DrawingSheets.Values.SelectMany(s=>s.Views).FirstOrDefault(v=>v.Id==parent) is {} found?found:view;

    internal static TechnicalDrawingView Projection(TechnicalDrawingSheet sheet,TechnicalDrawingView view)=>
        view.Kind==DrawingViewKind.Detail&&sheet.Views.FirstOrDefault(v=>v.Id==view.ParentView) is {} found?found:view;

    internal static void CheckDimension(DocumentSnapshot document,TechnicalDrawingSheet sheet,TechnicalDrawingDimension dimension)
    {
        if(sheet.Views.FirstOrDefault(v=>v.Id==dimension.ViewId) is not {} view)return;
        var projection=Projection(sheet,view);
        if(DrawingSectionPaths.TurnOf(projection) is not {} turn)return;
        var worlds=document.EnumerateOccurrences().ToDictionary(o=>o.Path,o=>o.WorldTransform);
        bool turned=false;
        foreach(var datum in new[]{dimension.First,dimension.Second})
        {
            if(datum is null||!worlds.TryGetValue(datum.Path,out var world))continue;
            DrawingSectionPaths.Placement(projection,datum,world);
            turned|=DrawingSectionPaths.Side(turn,datum,world)==DrawingTurnSide.Turned;
        }
        if(dimension.Chamfer&&turned)
            throw CadMessage.Failure("Commands.ChamferOnTurnedPart","A chamfer is not sized on the turned part of an aligned section; size it in another view.");
    }

    internal static void CheckAttachment(DocumentSnapshot document,TechnicalDrawingView view,DrawingTopologyReference reference)
    {
        var projection=Projection(document,view);
        if(DrawingSectionPaths.TurnOf(projection) is null)return;
        var source=view.Sources.FirstOrDefault(s=>s.Path.Equals(reference.Path)&&s.Body==reference.BodyId);
        if(source is not null&&DrawingSectionPaths.IsTurned(projection,source.WorldTransform.Apply(reference.LocalPoint)))
            throw CadMessage.Failure("Commands.AttachmentOnTurnedPart","Annotations are not attached on the turned part of an aligned section; attach it on the part kept in place or in another view.");
    }
}
