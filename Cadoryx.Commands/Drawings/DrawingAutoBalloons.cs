using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Drawings;
using Cadoryx.Kernel.Abstractions.Drawings;

namespace Cadoryx.Commands.Drawings;

/// <summary>
/// 2026-12-09: automatic balloons, as other CAD drawings make them (comparison D4): one balloon for each part of the parts list
/// drawn in a view that has none there yet, numbered from the list. Its leader ends on an exact edge or face of the part where
/// the view draws a visible line (the point nearest the viewer that does), and it stands outside the view, away from the other
/// balloons. A part with no such point is left out and named in the refusal when none could be placed.
/// </summary>
public static class DrawingAutoBalloons
{
    public const int TopologyLimit=2000;
    public static ICadDocumentCommand AutoBalloon(Guid sheetId,Guid viewId)=>new AutoBalloonCommand(sheetId,viewId);

    private sealed class AutoBalloonCommand(Guid sheetId,Guid viewId):ICadDocumentCommand
    {
        public string Name=>CommandText.Of("DrawingAutoBalloonStep","Add automatic balloons");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;
            var sheet=document.DrawingSheets.GetValueOrDefault(sheetId)??throw CadMessage.Failure("Commands.DrawingSheetMissing","The drawing sheet is missing.");
            if(sheet.PartsList.IsEmpty)throw CadMessage.Failure("Commands.AutoBalloonNeedsPartsList","Insert the parts list first: automatic balloons take their numbers from it.");
            var view=sheet.Views.FirstOrDefault(v=>v.Id==viewId)??throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            if(view.Kind==DrawingViewKind.FlatPattern)throw CadMessage.Failure("Db.FlatPatternViewTools","A flat-pattern view takes only its bend table and sizes picked on its blank.");
            if(view.Kind==DrawingViewKind.Detail)throw CadMessage.Failure("Commands.AutoBalloonDetailView","Put balloons on the view the detail is taken from.");
            if(view.StaleReason is not null||DrawingViewMap.Create(view) is not {} map)
                throw CadMessage.Failure("Commands.ProjectedViewNeedsCurrentParent","Refresh the parent view before projecting from it.");
            var resolver=context.Kernel as IDrawingTopologyResolver??throw new NotSupportedException("Exact drawing attachment resolver unavailable.");
            var axes=DrawingProjectionAxes.Of(view);
            var occurrences=document.EnumerateOccurrences().ToDictionary(o=>o.Path,o=>o.DefinitionId);
            var listed=sheet.PartsList.ToDictionary(r=>r.Definition,r=>r.ItemNumber);
            var done=sheet.Balloons.Where(b=>b.ViewId==viewId).Select(b=>b.Source.DefinitionId).ToHashSet();
            var visible=view.Strokes.Where(s=>!s.Hidden&&s.Kind!=DrawingLineKind.SectionHatch).ToArray();
            double size=Math.Max(map.Maximum.X-map.Minimum.X,map.Maximum.Y-map.Minimum.Y),near=Math.Max(1e-6,size*2e-3);
            var added=new List<DrawingAssemblyBalloon>();
            foreach(var source in view.Sources)
            {
                token.ThrowIfCancellationRequested();
                if(!occurrences.TryGetValue(source.Path,out var definition)||!listed.TryGetValue(definition,out var number)||!done.Add(definition))continue;
                DrawingTopologyReference? best=null;double bestDepth=double.NegativeInfinity;
                for(int offset=0;offset<TopologyLimit;offset+=50)
                {
                    var page=await resolver.InspectDrawingTopologyAsync(document,source.Path,source.Body,source.Revision,context.Assets,offset,50,token).ConfigureAwait(false);
                    foreach(var slot in page.Items)
                    {
                        if(slot.Reference is not {} reference)continue;
                        var world=source.WorldTransform.Apply(reference.LocalPoint);double depth=world.Dot(axes.Direction);
                        if(depth<=bestDepth||DrawingSectionPaths.IsTurned(DrawingSectionPathChecks.Projection(document,view),world)||!OnStroke(visible,axes.Project(world),near))continue;
                        best=reference;bestDepth=depth;
                    }
                    if(offset+50>=page.Total)break;
                }
                if(best is null)continue;
                await DrawingAnnotationCommands.VerifyAsync(context,view,best,token).ConfigureAwait(false);
                var anchor=map.ToPage(axes.Project(source.WorldTransform.Apply(best.LocalPoint)));
                added.Add(new(Guid.NewGuid(),viewId,best,Place(sheet,view,map,anchor,sheet.Balloons.Select(b=>b.PositionMm).Concat(added.Select(b=>b.PositionMm))),number)
                    {Quantity=DrawingAssemblyParts.Quantity(document,sheet,definition),PartName=document.Definitions[definition].Name});
            }
            if(added.Count==0)throw CadMessage.Failure("Commands.AutoBalloonNothingToAdd","Every part drawn in this view already has a balloon, or none shows a visible edge to attach one to.");
            var updated=sheet with{Balloons=sheet.Balloons.AddRange(added)};updated.Validate(document.Id);
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)}).WithNewState());
        }
    }

    private static bool OnStroke(IEnumerable<DrawingStroke> strokes,Point2d p,double near)
    {
        foreach(var stroke in strokes)
            for(int i=1;i<=stroke.Points.Length;i++)
            {
                if(i==stroke.Points.Length&&!stroke.Closed)break;
                var a=stroke.Points[i-1];var b=stroke.Points[i%stroke.Points.Length];
                double dx=b.X-a.X,dy=b.Y-a.Y,length=dx*dx+dy*dy;
                double t=length<1e-24?0:Math.Clamp(((p.X-a.X)*dx+(p.Y-a.Y)*dy)/length,0,1);
                if(double.Hypot(a.X+dx*t-p.X,a.Y+dy*t-p.Y)<=near)return true;
            }
        return false;
    }

    /// <summary>
    /// Where a balloon on <paramref name="anchor"/> stands: out from the view's middle through the anchor, 10 mm past the view's
    /// box, turned in steps of 15° until it keeps clear of the other balloons, and kept on the sheet.
    /// </summary>
    public static Point2d Place(TechnicalDrawingSheet sheet,TechnicalDrawingView view,DrawingViewMap map,Point2d anchor,IEnumerable<Point2d> others)
    {
        var a=map.ToPage(map.Minimum);var b=map.ToPage(map.Maximum);
        double left=Math.Min(a.X,b.X)-10,right=Math.Max(a.X,b.X)+10,top=Math.Min(a.Y,b.Y)-10,bottom=Math.Max(a.Y,b.Y)+10;
        var middle=new Point2d((left+right)/2,(top+bottom)/2);
        double dx=anchor.X-middle.X,dy=anchor.Y-middle.Y;if(double.Hypot(dx,dy)<1e-9)(dx,dy)=(1,-1);
        double angle=Math.Atan2(dy,dx);var taken=others.ToArray();Point2d first=default;
        for(int step=0;step<24;step++)
        {
            double turn=angle+(step%2==0?1:-1)*((step+1)/2)*Math.PI/12,ux=Math.Cos(turn),uy=Math.Sin(turn);
            // From the middle out to the edge of the box around the view.
            double reach=Math.Min(Math.Abs(ux)<1e-12?double.MaxValue:(ux>0?right-middle.X:left-middle.X)/ux,
                Math.Abs(uy)<1e-12?double.MaxValue:(uy>0?bottom-middle.Y:top-middle.Y)/uy);
            var at=new Point2d(Math.Clamp(middle.X+ux*reach,6,sheet.WidthMm-6),Math.Clamp(middle.Y+uy*reach,6,sheet.HeightMm-6));
            if(step==0)first=at;
            if(taken.All(p=>double.Hypot(p.X-at.X,p.Y-at.Y)>=9))return at;
        }
        return first;
    }
}
