using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.Commands.Drawings;

/// <summary>
/// Auto-dimension, as other CAD drawings offer: for one view, the overall size between the outermost parallel faces seen
/// edge-on in each direction and the diameter of every round face seen end-on, each an ordinary exact dimension (stale and
/// reselected like one placed by hand). Dimensions the view already has are not added twice.
/// </summary>
public static class DrawingAutoDimensions
{
    public static ICadDocumentCommand AutoDimension(Guid sheetId,Guid viewId)=>new AutoDimensionCommand(sheetId,viewId);

    private sealed class AutoDimensionCommand(Guid sheetId,Guid viewId) : ICadDocumentCommand
    {
        public string Name=>Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("AutoDimension",Cadoryx.Lang.Strings.Strings.Culture)??"Auto dimension";
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;
            if(!document.DrawingSheets.TryGetValue(sheetId,out var sheet)||sheet.Views.SingleOrDefault(v=>v.Id==viewId) is not {} view)
                throw new CadValidationException("The drawing view is missing.");
            if(view.StaleReason is not null||view.Strokes.IsDefaultOrEmpty)throw new CadValidationException("Update the drawing view before dimensioning it.");
            if(view.Kind is DrawingViewKind.Isometric or DrawingViewKind.Detail)
                throw new CadValidationException("Auto-dimension works on front, top, side, section, auxiliary and broken-out views.");
            var datums=context.Kernel as IDatumGeometryResolver??throw new NotSupportedException("Datum source inspection unavailable.");
            var resolver=context.Kernel as IAssemblyDatumResolver??throw new NotSupportedException("Analytic datum resolver unavailable.");
            var direction=Direction(view);
            var faces=new List<(AssemblyDatumReference Datum,Vector3d Point,Vector3d Axis)>();
            foreach(var source in view.Sources)
            {
                token.ThrowIfCancellationRequested();
                if(!document.Bodies.TryGetValue(source.Body,out var body)||body.Producer is not {} producer)continue;
                for(int offset=0,total=1;offset<total;offset+=50)
                {
                    var page=await datums.InspectDatumSourcesAsync(document,producer,body.Geometry.Revision,context.Assets,offset,50,token).ConfigureAwait(false);
                    total=Math.Min(page.Total,2000);
                    foreach(var slot in page.Items)
                    {
                        if(slot.Selection is not {Kind:HistoryShapeKind.Face} selection)continue;
                        AssemblyDatumReference datum;
                        try{datum=await resolver.ResolveAssemblyDatumAsync(document,source.Path,source.Body,selection.FullTopologyIndex,selection.Fingerprint,context.Assets,token).ConfigureAwait(false);}
                        catch(CadValidationException){continue;} // Not a plane or cylinder.
                        faces.Add((datum,source.WorldTransform.Apply(datum.LocalPoint),source.WorldTransform.Rotation.Rotate(datum.LocalAxis).Normalized()));
                    }
                }
            }
            var all=view.Strokes.SelectMany(s=>s.Points).ToArray();
            var origin=new Point2d((all.Min(p=>p.X)+all.Max(p=>p.X))/2,(all.Min(p=>p.Y)+all.Max(p=>p.Y))/2);
            double halfX=(all.Max(p=>p.X)-all.Min(p=>p.X))/2,halfY=(all.Max(p=>p.Y)-all.Min(p=>p.Y))/2;
            Point2d Page(Point2d p)=>new(view.CenterMm.X+(p.X-origin.X)*view.Scale,view.CenterMm.Y-(p.Y-origin.Y)*view.Scale);
            var added=new List<TechnicalDrawingDimension>();
            bool Exists(AssemblyDatumReference first,AssemblyDatumReference? second)=>sheet.Dimensions.Concat(added).Any(d=>d.ViewId==viewId&&
                (Same(d.First,first)&&Same(d.Second,second)||Same(d.First,second)&&Same(d.Second,first)));

            // Overall sizes: planes seen edge-on, grouped by direction; the two outermost of each group.
            var edgeOn=faces.Where(f=>f.Datum.Geometry==AssemblyDatumGeometry.PlaneFace&&Math.Abs(f.Axis.Dot(direction))<1e-6).ToList();
            var groups=new List<List<(AssemblyDatumReference Datum,Vector3d Point,Vector3d Axis)>>();
            foreach(var face in edgeOn)
            {
                var group=groups.FirstOrDefault(g=>Math.Abs(g[0].Axis.Dot(face.Axis))>1-1e-9);
                if(group is null)groups.Add([face]);else group.Add(face);
            }
            foreach(var group in groups)
            {
                var normal=group[0].Axis;var ordered=group.OrderBy(f=>f.Point.Dot(normal)).ToArray();
                var (low,high)=(ordered[0],ordered[^1]);
                if(high.Point.Dot(normal)-low.Point.Dot(normal)<1e-6||Exists(low.Datum,high.Datum))continue;
                // Text outside the view, beside the middle of the measured span.
                var a=DrawingPageLayout.ProjectDatum(view,low.Point);var b=DrawingPageLayout.ProjectDatum(view,high.Point);
                var across=DrawingPageLayout.ProjectDatum(view,normal);// Projection is linear: the image of the normal is the measured direction.
                double length=double.Hypot(across.X,across.Y);if(length<1e-9)continue;
                var side=new Point2d(-across.Y/length,across.X/length);
                var middle=new Point2d((a.X+b.X)/2,(a.Y+b.Y)/2);
                double reach=Math.Abs(side.X)*halfX+Math.Abs(side.Y)*halfY+8/view.Scale;
                var t=new Point2d(across.X/length,across.Y/length);double along=(middle.X-origin.X)*t.X+(middle.Y-origin.Y)*t.Y;
                var text=new Point2d(origin.X+t.X*along+side.X*reach,origin.Y+t.Y*along+side.Y*reach);
                added.Add(Dimension(DrawingMeasureKind.Length,low.Datum,high.Datum,Page(text)));
            }
            // Diameters of round faces seen end-on, once for each size and axis.
            var seen=new List<(double Radius,Point2d Center)>();
            foreach(var face in faces.Where(f=>f.Datum.Geometry==AssemblyDatumGeometry.CylinderFace&&Math.Abs(Math.Abs(f.Axis.Dot(direction))-1)<1e-6))
            {
                var center=DrawingPageLayout.ProjectDatum(view,face.Point);
                if(seen.Any(s=>Math.Abs(s.Radius-face.Datum.RadiusMm)<1e-6&&double.Hypot(s.Center.X-center.X,s.Center.Y-center.Y)<1e-6)||Exists(face.Datum,null))continue;
                seen.Add((face.Datum.RadiusMm,center));
                double offset=(face.Datum.RadiusMm+6/view.Scale)/Math.Sqrt(2);
                added.Add(Dimension(DrawingMeasureKind.Diameter,face.Datum,null,Page(new(center.X+offset,center.Y+offset))));
            }
            if(added.Count==0)throw new CadValidationException("Nothing new to dimension in this view.");
            var dimensions=added.Select(d=>d with{Value=DrawingInputs.Measure(document,d)});
            var updated=sheet with{Dimensions=sheet.Dimensions.AddRange(dimensions)};updated.Validate(document.Id);
            return new((document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)}).WithNewState());
            TechnicalDrawingDimension Dimension(DrawingMeasureKind kind,AssemblyDatumReference first,AssemblyDatumReference? second,Point2d text)=>
                new(Guid.NewGuid(),viewId,kind,first,second,text,0);
        }
        private static bool Same(AssemblyDatumReference? a,AssemblyDatumReference? b)=>
            a is null?b is null:b is not null&&a.Path.Equals(b.Path)&&a.BodyId==b.BodyId&&a.FullTopologyIndex==b.FullTopologyIndex&&a.Revision==b.Revision;
        // The direction the view looks along (towards the viewer), as its projection uses.
        private static Vector3d Direction(TechnicalDrawingView view)
        {
            var o=DrawingPageLayout.ProjectDatum(view,Vector3d.Zero);
            var x=DrawingPageLayout.ProjectDatum(view,new Vector3d(1,0,0));var y=DrawingPageLayout.ProjectDatum(view,new Vector3d(0,1,0));var z=DrawingPageLayout.ProjectDatum(view,Vector3d.UnitZ);
            var right=new Vector3d(x.X-o.X,y.X-o.X,z.X-o.X);var up=new Vector3d(x.Y-o.Y,y.Y-o.Y,z.Y-o.Y);
            return right.Cross(up).Normalized();
        }
    }
}
