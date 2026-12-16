using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Drawings;

namespace Cadoryx.Commands.Drawings;

/// <summary>
/// Centre lines for every complete cylinder of a view whose axis lies in the page or square to it. A cylinder the kernel cannot prove complete
/// (interrupted, partial) gets none; several cylinders on one line share it.
/// </summary>
public static class DrawingAutoCentreLines
{
    public static ICadDocumentCommand AddAll(Guid sheetId,Guid viewId)=>new Command(sheetId,viewId);

    private sealed class Command(Guid sheetId,Guid viewId):ICadDocumentCommand
    {
        public string Name=>CommandText.Of("DrawingAutoCentreLinesStep","Add centre lines");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;var sheet=document.DrawingSheets[sheetId];var view=sheet.Views.SingleOrDefault(v=>v.Id==viewId)??throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            if(view.StaleReason is not null)throw CadMessage.Failure("Commands.RefreshViewFirst","Refresh the view first.");
            if(view.Kind==DrawingViewKind.FlatPattern)throw CadMessage.Failure("Db.FlatPatternViewTools","A flat-pattern view takes only its bend table and sizes picked on its blank.");
            if(view.Kind is DrawingViewKind.Isometric or DrawingViewKind.Detail)throw CadMessage.Failure("Commands.AutomaticCentreLinesFlat","Automatic centre lines are for flat views; a detail view takes picked ones.");
            var datums=context.Kernel as IDatumGeometryResolver??throw new NotSupportedException("The kernel cannot list faces.");
            var topology=context.Kernel as IDrawingTopologyResolver??throw new NotSupportedException("Exact drawing attachment resolver unavailable.");
            var sizes=context.Kernel as IDrawingSizeResolver??throw new NotSupportedException("Original cylindrical size resolver unavailable.");
            // The drawn line of a mark: direction and where it lies, or the point of a cross.
            (bool Cross,double A,double B,double C) Key(DrawingSource source,DrawingCylinderSizeEvidence size)
            {
                var p=DrawingPageLayout.ProjectDatum(view,source.WorldTransform.Apply(size.Origin));var q=DrawingPageLayout.ProjectDatum(view,source.WorldTransform.Apply(size.Origin+size.Direction*size.LengthMm));
                double dx=q.X-p.X,dy=q.Y-p.Y,length=double.Hypot(dx,dy);
                static double Round(double v)=>Math.Round(v,6)+0;
                if(length<1e-6*Math.Max(1,size.LengthMm))return(true,Round(p.X),Round(p.Y),0);
                dx/=length;dy/=length;if(dx<-1e-9||Math.Abs(dx)<=1e-9&&dy<0){dx=-dx;dy=-dy;}
                return(false,Round(dx),Round(dy),Round(p.X*dy-p.Y*dx));
            }
            var existing=new HashSet<(bool,double,double,double)>();
            foreach(var mark in sheet.CentreMarks.Where(m=>m.ViewId==viewId&&m.Size is not null))
                if(view.Sources.FirstOrDefault(s=>s.Path.Equals(mark.Source.Path)&&s.Body==mark.Source.BodyId) is {} source)existing.Add(Key(source,mark.Size!));
            var added=new List<(DrawingCentreMark Mark,(bool Cross,double,double,double) Key,double Reach)>();
            foreach(var source in view.Sources)
            {
                if(source.Feature is not {} producer)continue;
                int total=int.MaxValue;
                for(int offset=0;offset<total&&offset<2000;offset+=50)
                {
                    token.ThrowIfCancellationRequested();
                    var page=await datums.InspectDatumSourcesAsync(document,producer,source.Revision,context.Assets,offset,50,token).ConfigureAwait(false);total=page.Total;
                    foreach(var slot in page.Items)
                    {
                        if(slot.Selection is not {Kind:HistoryShapeKind.Face} selection)continue;
                        DrawingCylinderSizeEvidence size;
                        try
                        {
                            var reference=await topology.ResolveDrawingTopologyAsync(document,source.Path,source.Body,selection.FullTopologyIndex,selection.Fingerprint,context.Assets,token).ConfigureAwait(false);
                            if(reference.Geometry!=DrawingAttachmentGeometry.CylinderFace)continue;
                            size=await sizes.ResolveDrawingCylinderSizeAsync(document,reference,context.Assets,token).ConfigureAwait(false);
                        }
                        catch(CadValidationException){continue;}
                        // 2026-12-10: nothing is marked on the turned part of an aligned section.
                        if(DrawingSectionPaths.IsTurned(view,source.WorldTransform.Apply(size.Source.LocalPoint)))continue;
                        var key=Key(source,size);
                        var direction=source.WorldTransform.Rotation.Rotate(size.Direction);var flat=DrawingPageLayout.ProjectDatum(view,direction);var zero=DrawingPageLayout.ProjectDatum(view,Vector3d.Zero);
                        double inPage=double.Hypot(flat.X-zero.X,flat.Y-zero.Y);
                        if(!key.Cross&&Math.Abs(inPage-1)>1e-9||existing.Contains(key))continue;
                        // Of several on one line keep the longest (a cross: the widest).
                        double reach=key.Cross?size.DiameterMm:size.LengthMm;int same=added.FindIndex(a=>a.Key==key);
                        var mark=new DrawingCentreMark(Guid.NewGuid(),viewId,size.Source,size);
                        if(same<0)added.Add((mark,key,reach));else if(added[same].Reach<reach)added[same]=(mark,key,reach);
                    }
                }
            }
            if(added.Count==0)throw CadMessage.Failure("Commands.FurtherCompleteCylindersMark","No further complete cylinders to mark in this view.");
            var next=sheet with{CentreMarks=sheet.CentreMarks.AddRange(added.Select(a=>a.Mark))};next.Validate(document.Id);
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,next)}).WithNewState());
        }
    }
}
