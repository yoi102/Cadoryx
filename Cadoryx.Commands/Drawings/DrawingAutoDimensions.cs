using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.Commands.Drawings;

/// <summary>
/// Auto-dimension, as other CAD drawings offer: for one view, the overall size between the outermost parallel faces seen
/// edge-on in each direction square to the page; the diameter of every round face seen end-on (a hole callout when it is the
/// wall of a hole: through or depth, counterbore, countersink, thread) and the position of its axis from the left and bottom
/// reference faces; and the angle of each inclined face (chamfer, bevel) to its neighbouring main face, with the chamfer's
/// length along that face. Each is an ordinary exact dimension (stale and reselected like one placed by hand). Dimensions the view already has are not added twice.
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
            // The main directions run square across the page or span a size between two parallel faces (a turned part, the flats
            // of a hexagon); a lone face in any other direction (a chamfer, a bevel) gets an angle instead.
            Point2d? Across(Vector3d normal)
            {
                var across=DrawingPageLayout.ProjectDatum(view,normal);double length=double.Hypot(across.X,across.Y);
                return length<1e-9?null:new Point2d(across.X/length,across.Y/length);
            }
            bool Square(Vector3d normal)=>Across(normal) is {} t&&(Math.Abs(t.X)<1e-6||Math.Abs(t.Y)<1e-6);
            // Each main direction points right or up on the page, so its low end (the reference face) is the left or bottom face.
            Vector3d Canonical(Vector3d normal){var t=Across(normal)!.Value;return(Math.Abs(t.X)>Math.Abs(t.Y)?t.X:t.Y)<0?normal*-1:normal;}
            bool Spans(List<(AssemblyDatumReference Datum,Vector3d Point,Vector3d Axis)> group)=>
                group.Max(f=>f.Point.Dot(group[0].Axis))-group.Min(f=>f.Point.Dot(group[0].Axis))>=1e-6;
            var main=groups.Where(g=>Across(g[0].Axis) is not null&&(Square(g[0].Axis)||Spans(g))).ToList();
            foreach(var group in main)
            {
                var normal=Canonical(group[0].Axis);var ordered=group.OrderBy(f=>f.Point.Dot(normal)).ToArray();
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
            // Chamfers and bevels: each inclined face seen edge-on gets its angle to the nearest face of the main direction closest
            // to it, measured on the side where the two meet (the outward normals lean the same way, so the angle is acute).
            foreach(var face in groups.Except(main).SelectMany(g=>g))
            {
                var partner=main.Select(g=>g.Where(f=>f.Axis.Dot(face.Axis)>1e-6))
                    .Where(g=>g.Any()).OrderByDescending(g=>g.First().Axis.Dot(face.Axis))
                    .FirstOrDefault()?.OrderBy(f=>(f.Point-face.Point).Length).First();
                if(partner is not {} near||Exists(face.Datum,near.Datum)||Exists(near.Datum,face.Datum))continue;
                var at=DrawingPageLayout.ProjectDatum(view,face.Point);
                var outward=Across(face.Axis)??new Point2d(1,0);double reach=10/view.Scale;
                added.Add(Dimension(DrawingMeasureKind.Angle,near.Datum,face.Datum,Page(new(at.X+outward.X*reach,at.Y+outward.Y*reach))) with{Chamfer=true});
            }
            // Round faces seen end-on, once for each size and axis: the diameter, and (once for each axis) the position of the
            // axis from the reference face of each main direction (the face at the low end, where the overall size starts).
            // A round face that is the wall of a hole gets a hole callout (through or depth, counterbore, countersink, thread) in
            // place of its bare diameter; the other walls of that hole (its counterbore or countersink) get nothing of their own.
            var endOn=faces.Where(f=>f.Datum.Geometry==AssemblyDatumGeometry.CylinderFace&&Math.Abs(Math.Abs(f.Axis.Dot(direction))-1)<1e-6).ToList();
            var holes=new Dictionary<AssemblyDatumReference,DrawingHoleEvidence>(ReferenceEqualityComparer.Instance);
            foreach(var face in endOn)
                if(await DrawingInputs.HoleAtAsync(context,face.Datum,token).ConfigureAwait(false) is {} hole)holes[face.Datum]=hole;
            bool PartOfAnotherHole(AssemblyDatumReference datum)=>holes.Any(h=>!ReferenceEquals(h.Key,datum)&&h.Key.Path.Equals(datum.Path)&&
                h.Key.BodyId==datum.BodyId&&h.Value.ProvenFaceIndices.Contains(datum.FullTopologyIndex));
            var seen=new List<(double Radius,Point2d Center)>();var placed=new List<Point2d>();
            foreach(var face in endOn)
            {
                var center=DrawingPageLayout.ProjectDatum(view,face.Point);
                if(!holes.ContainsKey(face.Datum)&&PartOfAnotherHole(face.Datum))continue;
                if(seen.Any(s=>Math.Abs(s.Radius-face.Datum.RadiusMm)<1e-6&&double.Hypot(s.Center.X-center.X,s.Center.Y-center.Y)<1e-6))continue;
                seen.Add((face.Datum.RadiusMm,center));
                double offset=(face.Datum.RadiusMm+6/view.Scale)/Math.Sqrt(2);
                if(!Exists(face.Datum,null))
                    added.Add(Dimension(DrawingMeasureKind.Diameter,face.Datum,null,Page(new(center.X+offset,center.Y+offset)))
                        with{Hole=holes.GetValueOrDefault(face.Datum)});
                if(placed.Any(p=>double.Hypot(p.X-center.X,p.Y-center.Y)<1e-6))continue;
                placed.Add(center);
                foreach(var group in main)
                {
                    var normal=Canonical(group[0].Axis);var reference=group.OrderBy(f=>f.Point.Dot(normal)).First();
                    double distance=(face.Point-reference.Point).Dot(normal);
                    if(Math.Abs(distance)<1e-6||Exists(reference.Datum,face.Datum))continue;
                    // Text halfway between the reference face and the axis, a little to the side of the axis line.
                    var t=Across(normal)!.Value;var side=new Point2d(-t.Y,t.X);double lift=face.Datum.RadiusMm+4/view.Scale;
                    var text=new Point2d(center.X-t.X*distance/2+side.X*lift,center.Y-t.Y*distance/2+side.Y*lift);
                    added.Add(Dimension(DrawingMeasureKind.Length,reference.Datum,face.Datum,Page(text)));
                }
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
